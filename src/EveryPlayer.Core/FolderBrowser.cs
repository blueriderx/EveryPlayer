using System.Runtime.InteropServices;

namespace EveryPlayer.Core;

public enum PlaceKind
{
    Folder,
    Music,
    Videos,
    Downloads,
    Desktop,
    Drive,
}

/// <summary>A folder of this PC. The name of the usual places comes from the window, in the user's language.</summary>
public sealed record Place(PlaceKind Kind, string Path, string Name, bool HasFolders);

/// <summary>The folders of this PC, whatever is in the playlists. Everything here reads the disk: not for the UI thread.</summary>
public static class FolderBrowser
{
    private static readonly EnumerationOptions Visible = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
    };

    /// <summary>Where to begin: the usual places, then the drives.</summary>
    public static IReadOnlyList<Place> Places()
    {
        var result = new List<Place>();
        Usual(PlaceKind.Music, Environment.GetFolderPath(Environment.SpecialFolder.MyMusic));
        Usual(PlaceKind.Videos, Environment.GetFolderPath(Environment.SpecialFolder.MyVideos));
        Usual(PlaceKind.Downloads, Downloads());
        Usual(PlaceKind.Desktop, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.IsReady)
                {
                    var letter = drive.Name.TrimEnd('\\');
                    result.Add(new Place(PlaceKind.Drive, drive.Name, drive.VolumeLabel is { Length: > 0 } label ? $"{label} ({letter})" : letter, HasFolders(drive.Name)));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // A drive that does not answer is left out.
            }
        }

        return result;

        void Usual(PlaceKind kind, string path)
        {
            if (path.Length > 0 && Directory.Exists(path))
            {
                result.Add(new Place(kind, path, NameOf(path), HasFolders(path)));
            }
        }
    }

    /// <summary>The folders directly inside, in natural order.</summary>
    public static IReadOnlyList<Place> Inside(string path)
    {
        try
        {
            var folders = Directory.EnumerateDirectories(path, "*", Visible).ToList();
            folders.Sort(NaturalComparer.Instance);
            return [.. folders.Select(f => new Place(PlaceKind.Folder, f, NameOf(f), HasFolders(f)))];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>The music and videos directly in a folder, or null when it cannot be read (any more).</summary>
    public static IReadOnlyList<string>? Files(string path)
    {
        try
        {
            if (!Directory.Exists(path))
            {
                return null;
            }

            var files = Directory.EnumerateFiles(path, "*", Visible).Where(MediaFiles.IsInFolders).ToList();
            files.Sort(NaturalComparer.Instance);
            return files;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static string NameOf(string path) => Path.GetFileName(Path.TrimEndingDirectorySeparator(path)) is { Length: > 0 } name ? name : path;

    public static bool IsSame(string a, string b) =>
        Path.TrimEndingDirectorySeparator(a).Equals(Path.TrimEndingDirectorySeparator(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether a folder is the other one or somewhere inside it.</summary>
    public static bool IsWithin(string path, string outer) =>
        IsSame(path, outer) || path.StartsWith(Path.TrimEndingDirectorySeparator(outer) + '\\', StringComparison.OrdinalIgnoreCase)
        || (Path.EndsInDirectorySeparator(outer) && path.StartsWith(outer, StringComparison.OrdinalIgnoreCase));

    private static bool HasFolders(string path)
    {
        try
        {
            return Directory.EnumerateDirectories(path, "*", Visible).Any();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Wherever the user has moved it to.</summary>
    private static string Downloads()
    {
        var id = new Guid("374DE290-123F-4565-9164-39C4925E467B");
        if (SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out var text) != 0)
        {
            return "";
        }

        var path = Marshal.PtrToStringUni(text) ?? "";
        Marshal.FreeCoTaskMem(text);
        return path;
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);
}
