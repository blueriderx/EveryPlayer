using System.IO;
using EveryPlayer.Explorer;
using Microsoft.Win32;

namespace EveryPlayer;

/// <summary>
/// Until version 1.1.1 the program was called TaskPlayer. This takes over what that version left behind: the
/// playlist and settings, "start with Windows", and its entries in Explorer.
/// </summary>
internal static class FormerName
{
    private const string Name = "TaskPlayer";
    private const string Classes = @"Software\Classes\";
    private const string Capabilities = @"Software\TaskPlayer\Capabilities";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private static readonly string[] Extensions = [".mp3", ".flac", ".wav", ".m4a", ".aac", ".wma", ".ogg", ".opus"];
    private static readonly string[] Verbs = ["TaskPlayer.1Play", "TaskPlayer.2Next", "TaskPlayer.3Add"];

    /// <summary>Copies the settings when there are none under the new name yet. The old ones stay as they are.</summary>
    public static void AdoptSettings(string perUserDirectory)
    {
        try
        {
            var target = Path.Combine(perUserDirectory, "settings.json");
            var source = Path.Combine(Path.GetDirectoryName(perUserDirectory)!, Name, "settings.json");
            if (!File.Exists(target) && File.Exists(source))
            {
                Directory.CreateDirectory(perUserDirectory);
                File.Copy(source, target);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Then the player starts empty, as on a new PC.
        }
    }

    /// <summary>True when the old version was set to start with Windows and is gone; its entry is removed then.</summary>
    public static bool TakeAutostart(RegistryKey root)
    {
        using var key = root.OpenSubKey(RunKey, writable: true);
        if (key?.GetValue(Name) is not string command || File.Exists(command.Trim('"')))
        {
            return false;
        }

        key.DeleteValue(Name, throwOnMissingValue: false);
        return true;
    }

    /// <summary>The new entries answer to the same COM objects, so the old ones would only show everything twice.</summary>
    public static void RemoveRegistration(RegistryKey root)
    {
        string[] created;
        using (var key = root.OpenSubKey(Capabilities))
        {
            if (key is null)
            {
                return;
            }

            created = key.GetValue("CreatedKeys") as string[] ?? [];
        }

        var hosts = Extensions.Select(e => Classes + @"SystemFileAssociations\" + e + @"\shell").Append(Classes + @"Directory\shell");
        string[] owned =
        [
            Classes + @"Applications\TaskPlayer.exe",
            .. Extensions.Select(e => Classes + Name + e),
            .. hosts.SelectMany(host => Verbs.Select(verb => host + @"\" + verb)),
            Capabilities,
        ];
        foreach (var tree in owned)
        {
            root.DeleteSubKeyTree(tree, throwOnMissingSubKey: false);
        }

        using (var key = root.OpenSubKey(@"Software\RegisteredApplications", writable: true))
        {
            key?.DeleteValue(Name, throwOnMissingValue: false);
        }

        foreach (var extension in Extensions)
        {
            using var key = root.OpenSubKey(Classes + extension + @"\OpenWithProgids", writable: true);
            key?.DeleteValue(Name + extension, throwOnMissingValue: false);
        }

        // Shared keys the old version had to create; those still in use by anyone stay.
        foreach (var path in created.Where(p => p.StartsWith(@"Software\", StringComparison.OrdinalIgnoreCase)).OrderByDescending(p => p.Length))
        {
            ShellRegistration.DeleteIfEmpty(root, path);
        }

        ShellRegistration.DeleteIfEmpty(root, @"Software\TaskPlayer");
    }
}
