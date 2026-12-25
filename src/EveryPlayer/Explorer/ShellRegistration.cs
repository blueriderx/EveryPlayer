using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Win32;
using EveryPlayer.Core;

namespace EveryPlayer.Explorer;

/// <summary>
/// Tells Windows about the player, for the current user only: file types ("Open with", default apps) and the
/// Explorer right-click entries on media files and folders. The Store version declares the same things in
/// store\AppxManifest.xml instead, because its registry writes are private to the package.
/// It never makes itself the default player; only the user can do that, in Windows Settings.
/// </summary>
internal sealed class ShellRegistration(RegistryKey root, string exe, string iconDirectory)
{
    internal const string AppName = "EveryPlayer";
    private const string Classes = @"Software\Classes\";
    private const string AppKey = Classes + @"Applications\EveryPlayer.exe";
    private const string Capabilities = @"Software\EveryPlayer\Capabilities";
    private const string RegisteredApplications = @"Software\RegisteredApplications";

    private const string CreatedKeys = "CreatedKeys";

    private readonly record struct Entry(string Key, string Name, string Value);

    private readonly record struct Verb(string Id, string Label, string Switch, Guid Command);

    /// <summary>Explorer lists the entries by key name, hence the numbers.</summary>
    private static Verb[] Verbs =>
    [
        new("EveryPlayer.1Play", S.ExplorerPlay, "", ExplorerCommands.Play),
        new("EveryPlayer.2Next", S.ExplorerPlayNext, PlayerCommand.PlayNext + " ", ExplorerCommands.PlayNext),
        new("EveryPlayer.3Add", S.ExplorerAdd, PlayerCommand.Add + " ", ExplorerCommands.Add),
    ];

    /// <summary>The places the right-click entries go: every supported file type, and folders.</summary>
    private static IEnumerable<string> VerbHosts =>
        MediaFiles.Extensions.Select(e => Classes + @"SystemFileAssociations\" + e + @"\shell")
            .Append(Classes + @"Directory\shell");

    public static ShellRegistration ForThisCopy(string dataDirectory) =>
        new(Registry.CurrentUser, Environment.ProcessPath!, Path.Combine(dataDirectory, "icons"));

    /// <summary>True when everything is registered, for this copy of the program and in this language.</summary>
    public bool IsCurrent() => Entries().All(e =>
    {
        using var key = root.OpenSubKey(e.Key);
        return key?.GetValue(e.Name) as string == e.Value;
    }) && MediaFiles.Extensions.All(e => File.Exists(IconPath(e)));

    /// <summary>True when the registered program is this copy (another copy may have registered itself since).</summary>
    public bool IsOurs()
    {
        using var key = root.OpenSubKey(ServerKey(ExplorerCommands.Play));
        return string.Equals(key?.GetValue("") as string, Quote(exe), StringComparison.OrdinalIgnoreCase);
    }

    public void Register()
    {
        WriteIcons();
        FormerName.RemoveRegistration(root);
        RememberMissingContainers();
        foreach (var entry in Entries())
        {
            using var key = root.CreateSubKey(entry.Key);
            key.SetValue(entry.Name, entry.Value);
        }

        NotifyShell();
    }

    public void Unregister()
    {
        string[] created;
        using (var key = root.OpenSubKey(Capabilities))
        {
            created = key?.GetValue(CreatedKeys) as string[] ?? [];
        }

        foreach (var tree in OwnedKeys())
        {
            root.DeleteSubKeyTree(tree, throwOnMissingSubKey: false);
        }

        using (var key = root.OpenSubKey(RegisteredApplications, writable: true))
        {
            key?.DeleteValue(AppName, throwOnMissingValue: false);
        }

        foreach (var extension in MediaFiles.Extensions)
        {
            using var key = root.OpenSubKey(OpenWithKey(extension), writable: true);
            key?.DeleteValue(ProgId(extension), throwOnMissingValue: false);
        }

        // Innermost first. Only keys that Register had to create, and only if nobody else has used them since.
        foreach (var path in Containers().Intersect(created).OrderByDescending(p => p.Length))
        {
            DeleteIfEmpty(path);
        }

        DeleteIcons();
        NotifyShell();
    }

    private static string ProgId(string extension) => AppName + extension;

    private static string OpenWithKey(string extension) => Classes + extension + @"\OpenWithProgids";

    private static string ServerKey(Guid command) => Classes + @"CLSID\" + command.ToString("B") + @"\LocalServer32";

    private static string Quote(string path) => $"\"{path}\"";

    private string IconPath(string extension) => Path.Combine(iconDirectory, extension.TrimStart('.') + ".ico");

    private IEnumerable<Entry> Entries()
    {
        // Explorer hands the whole selection to these in one call, see ExplorerCommands.
        foreach (var verb in Verbs)
        {
            yield return new(Classes + @"CLSID\" + verb.Command.ToString("B"), "", AppName + " " + verb.Id);
            yield return new(ServerKey(verb.Command), "", Quote(exe));
        }

        foreach (var host in VerbHosts)
        {
            foreach (var verb in Verbs)
            {
                var key = host + @"\" + verb.Id;
                yield return new(key, "MUIVerb", verb.Label);
                yield return new(key, "Icon", Quote(exe) + ",0");
                yield return new(key, "MultiSelectModel", "Player");
                foreach (var e in Command(key, verb.Switch, verb.Command))
                {
                    yield return e;
                }
            }
        }

        yield return new(AppKey, "FriendlyAppName", S.AppName);
        foreach (var e in Open(AppKey))
        {
            yield return e;
        }

        yield return new(Capabilities, "ApplicationName", S.AppName);
        yield return new(Capabilities, "ApplicationDescription", S.AppDescription);
        yield return new(Capabilities, "ApplicationIcon", Quote(exe) + ",0");
        yield return new(RegisteredApplications, AppName, Capabilities);

        foreach (var extension in MediaFiles.Extensions)
        {
            // No type name of our own: Explorer then keeps calling the files "MP3 File" and so on.
            var progId = ProgId(extension);
            yield return new(Classes + progId + @"\DefaultIcon", "", IconPath(extension));
            foreach (var e in Open(Classes + progId))
            {
                yield return e;
            }

            yield return new(OpenWithKey(extension), progId, "");
            yield return new(AppKey + @"\SupportedTypes", extension, "");
            yield return new(Capabilities + @"\FileAssociations", extension, progId);
        }
    }

    private IEnumerable<Entry> Open(string key)
    {
        var verb = key + @"\shell\open";
        yield return new(verb, "MultiSelectModel", "Player");
        foreach (var e in Command(verb, "", ExplorerCommands.Play))
        {
            yield return e;
        }
    }

    /// <summary>The plain command line is only for programs that read it themselves; Windows uses DelegateExecute.</summary>
    private IEnumerable<Entry> Command(string verbKey, string option, Guid command)
    {
        yield return new(verbKey + @"\command", "", $"{Quote(exe)} {option}\"%1\"");
        yield return new(verbKey + @"\command", "DelegateExecute", command.ToString("B"));
    }

    private static IEnumerable<string> OwnedKeys() =>
    [
        AppKey,
        Capabilities,
        .. Verbs.Select(v => Classes + @"CLSID\" + v.Command.ToString("B")),
        .. MediaFiles.Extensions.Select(e => Classes + ProgId(e)),
        .. VerbHosts.SelectMany(host => Verbs.Select(v => host + @"\" + v.Id)),
    ];

    /// <summary>The shared keys our entries live in; other programs use them too.</summary>
    private static IEnumerable<string> Containers() =>
    [
        RegisteredApplications,
        Classes + "Applications",
        Classes + "CLSID",
        Classes + "Directory",
        Classes + "SystemFileAssociations",
        .. VerbHosts,
        .. MediaFiles.Extensions.SelectMany(e => (string[])
            [Classes + e, OpenWithKey(e), Classes + @"SystemFileAssociations\" + e]),
    ];

    /// <summary>Notes which shared keys do not exist yet, so that Unregister takes back exactly those.</summary>
    private void RememberMissingContainers()
    {
        var missing = Containers().Where(path =>
        {
            using var key = root.OpenSubKey(path);
            return key is null;
        }).ToList();

        using var own = root.CreateSubKey(Capabilities);
        own.SetValue(CreatedKeys, missing.Union(own.GetValue(CreatedKeys) as string[] ?? []).ToArray());
    }

    private void DeleteIfEmpty(string path) => DeleteIfEmpty(root, path);

    internal static void DeleteIfEmpty(RegistryKey root, string path)
    {
        using (var key = root.OpenSubKey(path))
        {
            if (key is null || key.SubKeyCount > 0 || key.ValueCount > 0)
            {
                return;
            }
        }

        root.DeleteSubKey(path, throwOnMissingSubKey: false);
    }

    /// <summary>The icons are files because the program is a single .exe, which can only carry its own icon.</summary>
    private void WriteIcons()
    {
        Directory.CreateDirectory(iconDirectory);
        foreach (var extension in MediaFiles.Extensions)
        {
            var name = extension.TrimStart('.');
            var resource = Application.GetResourceStream(new Uri($"/EveryPlayer;component/Assets/FileIcons/{name}.ico", UriKind.Relative))
                           ?? throw new FileNotFoundException("missing file icon", name);
            using var source = resource.Stream;
            using var target = File.Create(IconPath(extension));
            source.CopyTo(target);
        }
    }

    private void DeleteIcons()
    {
        try
        {
            foreach (var extension in MediaFiles.Extensions)
            {
                File.Delete(IconPath(extension));
            }

            // The data folder goes too when the player was never used and has nothing in it.
            foreach (var directory in new[] { iconDirectory, Path.GetDirectoryName(iconDirectory)! })
            {
                if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
                {
                    Directory.Delete(directory);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error("remove file icons", e);
        }
    }

    private static void NotifyShell()
    {
        const int assocChanged = 0x08000000;
        SHChangeNotify(assocChanged, 0, IntPtr.Zero, IntPtr.Zero);
    }

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);
}
