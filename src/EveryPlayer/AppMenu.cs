using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using EveryPlayer.Core;
using EveryPlayer.Interop;

namespace EveryPlayer;

/// <summary>The right-click menu shared by the tray icon and the taskbar bar.</summary>
internal sealed class AppMenu
{
    private readonly App _app;
    private readonly ContextMenu _menu = new();
    private readonly MenuItem _play;
    private readonly MenuItem _barSize;
    private Window? _host;

    public AppMenu(App app)
    {
        _app = app;
        var player = app.Player;

        _play = Item(S.Play, player.TogglePlayPause);
        _menu.Items.Add(_play);
        _menu.Items.Add(Item(S.Next, player.Next));
        _menu.Items.Add(Item(S.Previous, player.Previous));
        _menu.Items.Add(new Separator());
        _menu.Items.Add(Item(S.OpenPlayer, app.ShowPlayer));
        _menu.Items.Add(Item(S.OpenFiles + "…", app.OpenFiles));
        _menu.Items.Add(Item(S.AddFiles + "…", app.BrowseFiles));
        _menu.Items.Add(Item(S.AddFolder + "…", app.BrowseFolders));
        _menu.Items.Add(new Separator());
        _barSize = Item(S.MakeBarSmall, () => app.SetBarCompact(!app.Settings.BarCompact));
        _menu.Items.Add(_barSize);
        _menu.Items.Add(Item(S.OpenSettings, app.ShowSettings));
        _menu.Items.Add(Item(S.Exit, app.ExitApp));

        _menu.Closed += (_, _) => _host?.Hide();
    }

    public void Show()
    {
        Refresh();

        // A menu only closes on an outside click when its process owns the foreground window, and neither the
        // tray icon nor the (never activated) bar gives us one. A 1x1 invisible window does.
        _host ??= CreateHost();
        if (Native.GetCursorPos(out var cursor))
        {
            var scale = _app.CurrentScale;
            _host.Left = cursor.X / scale;
            _host.Top = cursor.Y / scale;
        }

        _host.Show();
        Native.SetForegroundWindow(new WindowInteropHelper(_host).Handle);

        _menu.Placement = PlacementMode.MousePoint;
        _menu.IsOpen = true;
    }

    internal void Refresh()
    {
        var player = _app.Player;
        _play.Header = player.IsPlaying ? S.Pause : S.Play;
        _barSize.Header = _app.Settings.BarCompact ? S.MakeBarLarge : S.MakeBarSmall;
        _barSize.Visibility = _app.Settings.BarVisible ? Visibility.Visible : Visibility.Collapsed;
        _play.IsEnabled = player.Playlist.Tracks.Count > 0;
    }

    private static MenuItem Item(string header, Action action)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) =>
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                Log.Error("menu: " + header, e);
            }
        };
        return item;
    }

    private static Window CreateHost()
    {
        var host = new Window
        {
            Width = 1,
            Height = 1,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ShowInTaskbar = false,
            Topmost = true,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Title = S.AppName,
        };
        var hwnd = new WindowInteropHelper(host).EnsureHandle();
        Native.AddExStyle(hwnd, Native.WS_EX_TOOLWINDOW);
        return host;
    }
}
