using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Windows;
using EveryPlayer.Core;
using Microsoft.Win32;
using Windows.ApplicationModel;
using Forms = System.Windows.Forms;

namespace EveryPlayer;

/// <summary>The notification-area icon: left click opens the playlist, right click the menu.</summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private readonly System.Drawing.Icon? _image;

    public TrayIcon(App app)
    {
        _image = LoadIcon();
        _icon = new Forms.NotifyIcon
        {
            Icon = _image ?? System.Drawing.SystemIcons.Application,
            Text = S.AppName,
            Visible = true,
        };
        _icon.MouseUp += (_, e) =>
        {
            switch (e.Button)
            {
                case Forms.MouseButtons.Left:
                    app.TogglePlayer();
                    break;
                case Forms.MouseButtons.Right:
                    app.ShowMenu();
                    break;
                case Forms.MouseButtons.Middle:
                    app.Player.TogglePlayPause();
                    break;
            }
        };
    }

    public void SetText(string text)
    {
        // The shell limits tooltips to 127 characters.
        _icon.Text = text.Length > 120 ? text[..119] + "…" : text;
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _image?.Dispose();
    }

    private static System.Drawing.Icon? LoadIcon()
    {
        try
        {
            var resource = Application.GetResourceStream(new Uri("Assets/app.ico", UriKind.Relative));
            if (resource is null)
            {
                return null;
            }

            using var stream = resource.Stream;
            return new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize);
        }
        catch (Exception e)
        {
            Log.Error("tray icon", e);
            return null;
        }
    }
}

/// <summary>
/// One player per user session. A second launch (for example "Open with" on a music file) hands its command
/// line to the running instance and exits.
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    private const string MutexName = @"Local\EveryPlayer.Instance.v1";
    private const string PipeName = "EveryPlayer.Commands.v1";

    private readonly Mutex _mutex;
    private readonly CancellationTokenSource _stop = new();

    private SingleInstance(Mutex mutex)
    {
        _mutex = mutex;
    }

    public static SingleInstance? TryAcquire()
    {
        var mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        if (createdNew)
        {
            return new SingleInstance(mutex);
        }

        mutex.Dispose();
        return null;
    }

    /// <summary>Sends the command line to the running instance. File arguments are made absolute first.</summary>
    public static bool Send(string[] args, string to = PipeName)
    {
        try
        {
            var absolute = args.Select(a => a.StartsWith("--", StringComparison.Ordinal) || WebMedia.IsWeb(a) ? a : Path.GetFullPath(a)).ToArray();
            using var pipe = new NamedPipeClientStream(".", to, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(3000);
            var payload = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(absolute));
            pipe.Write(payload, 0, payload.Length);
            pipe.Flush();
            return true;
        }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>
    /// Asks the running player to exit and waits until its process is gone, so that whoever called us (the
    /// installer) can replace the files right away.
    /// </summary>
    public static void StopRunning()
    {
        using var self = Process.GetCurrentProcess();
        var others = Process.GetProcessesByName(self.ProcessName)
            .Where(p => p.Id != self.Id && p.SessionId == self.SessionId)
            .ToList();
        if (others.Count == 0 || !Send(["--exit"]))
        {
            return;
        }

        var clock = Stopwatch.StartNew();
        foreach (var process in others)
        {
            try
            {
                process.WaitForExit(Math.Max(0, 10_000 - (int)clock.ElapsedMilliseconds));
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                // Already gone, or not ours to wait for.
            }
        }
    }

    /// <summary>The app was called TaskPlayer up to 1.1.1. Side by side, the two would lie on top of each other on the taskbar.</summary>
    public static void StopFormerName()
    {
        if (Mutex.TryOpenExisting(@"Local\TaskPlayer.Instance.v1", out var running))
        {
            running.Dispose();
            Send(["--exit"], "TaskPlayer.Commands.v1");
        }
    }

    /// <summary>Starts receiving command lines from later launches. The callback runs on a background thread.</summary>
    public void Listen(Action<string[]> onArgs)
    {
        _ = Task.Run(async () =>
        {
            while (!_stop.IsCancellationRequested)
            {
                try
                {
                    await using var pipe = new NamedPipeServerStream(PipeName, PipeDirection.In, 1,
                        PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await pipe.WaitForConnectionAsync(_stop.Token);
                    using var buffer = new MemoryStream();
                    await pipe.CopyToAsync(buffer, _stop.Token);
                    var args = JsonSerializer.Deserialize<string[]>(buffer.ToArray());
                    if (args is { Length: > 0 })
                    {
                        onArgs(args);
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception e)
                {
                    Log.Error("command pipe", e);
                    await Task.Delay(500);
                }
            }
        });
    }

    public void Dispose()
    {
        _stop.Cancel();
        try
        {
            _mutex.ReleaseMutex();
        }
        catch (ApplicationException)
        {
            // Not owned by this thread any more; disposing releases the handle either way.
        }

        _mutex.Dispose();
    }
}

/// <summary>Whether this is the Microsoft Store (MSIX) version, which runs with a package identity.</summary>
internal static class StorePackage
{
    private const int AppModelErrorNoPackage = 15700;

    public static bool IsPackaged { get; } = Detect();

    private static bool Detect()
    {
        var length = 0;
        return Interop.Native.GetCurrentPackageFullName(ref length, IntPtr.Zero) != AppModelErrorNoPackage;
    }
}

/// <summary>
/// "Start with Windows". The Store version uses the startup task declared in its manifest (its registry writes
/// are private to the package, so Windows would never see a Run entry); the others use the per-user Run key.
/// </summary>
internal static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "EveryPlayer";

    /// <summary>Must match the TaskId in store\AppxManifest.xml.</summary>
    private const string StartupTaskId = "EveryPlayerStartup";

    public static bool IsEnabled
    {
        get
        {
            try
            {
                if (StorePackage.IsPackaged)
                {
                    return GetTask().State is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy;
                }

                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue(ValueName) is string command
                       && Environment.ProcessPath is { } exe
                       && command.Contains(exe, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception e)
            {
                Log.Error("read autostart", e);
                return false;
            }
        }
    }

    /// <summary>Removes the entry, but only if it starts this copy of the program.</summary>
    public static void Remove()
    {
        if (IsEnabled)
        {
            Set(false);
        }
    }

    public static void Set(bool enabled)
    {
        if (StorePackage.IsPackaged)
        {
            SetTask(enabled);
            return;
        }

        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled && Environment.ProcessPath is { } exe)
        {
            key.SetValue(ValueName, $"\"{exe}\"");
        }
        else
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }

    private static void SetTask(bool enabled)
    {
        var task = GetTask();
        if (!enabled)
        {
            task.Disable();
            return;
        }

        var state = Wait(() => task.RequestEnableAsync().AsTask());
        if (state == StartupTaskState.DisabledByUser)
        {
            // Turned off in Windows Settings: only the user can turn it back on, so show them where.
            Process.Start(new ProcessStartInfo("ms-settings:startupapps") { UseShellExecute = true });
        }
    }

    private static StartupTask GetTask() => Wait(() => StartupTask.GetAsync(StartupTaskId).AsTask());

    /// <summary>Runs on the pool so that waiting on the UI thread cannot deadlock. These calls take milliseconds.</summary>
    private static T Wait<T>(Func<Task<T>> work) => Task.Run(work).GetAwaiter().GetResult();
}

/// <summary>A small log file next to the settings, for the errors a windowless app cannot show.</summary>
internal static class Log
{
    private const long MaxBytes = 512 * 1024;
    private static readonly object Gate = new();
    private static string? _path;

    public static void Init(string directory) => _path = Path.Combine(directory, "everyplayer.log");

    public static void Error(string what, Exception e) => Write($"ERROR {what}: {e}");

    public static void Info(string message) => Write("INFO  " + message);

    private static void Write(string line)
    {
        if (_path is null)
        {
            return;
        }

        try
        {
            lock (Gate)
            {
                var file = new FileInfo(_path);
                if (file.Exists && file.Length > MaxBytes)
                {
                    File.Move(_path, _path + ".old", overwrite: true);
                }

                File.AppendAllText(_path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}");
            }
        }
        catch (Exception)
        {
            // Logging must never take the player down.
        }
    }
}
