namespace EveryPlayer.Core;

/// <summary>Something to put in the playlist. The names are only known for entries of playlist files and web media.</summary>
public sealed record MediaEntry(string Path, string? Title = null, string? Artist = null);

/// <summary>The files the player opens, and how folders and playlist files turn into tracks.</summary>
public static class MediaFiles
{
    public static readonly IReadOnlyList<string> Audio =
    [
        ".mp3", ".flac", ".wav", ".m4a", ".aac", ".wma", ".ogg", ".opus", ".oga", ".spx", ".m4b", ".m4r", ".mka", ".weba",
        ".ape", ".wv", ".tta", ".tak", ".mpc", ".shn", ".dsf", ".dff", ".aiff", ".aif", ".aifc", ".caf", ".au", ".snd",
        ".w64", ".rf64", ".voc", ".mp2", ".mpga", ".ac3", ".eac3", ".dts", ".amr", ".3ga", ".ra",
    ];

    public static readonly IReadOnlyList<string> Video =
    [
        ".mp4", ".m4v", ".mkv", ".webm", ".avi", ".mov", ".wmv", ".asf", ".flv", ".f4v", ".m2ts", ".mpg", ".mpeg", ".vob",
        ".3gp", ".3g2", ".ogv", ".rm", ".rmvb", ".divx",
    ];

    public static readonly IReadOnlyList<string> Playlists = [".m3u", ".m3u8", ".pls", ".cue", ".xspf", ".wpl"];

    /// <summary>
    /// Video as well, but also the extension of TypeScript sources: opened when the user picks them, never collected
    /// from folders or claimed in Windows.
    /// </summary>
    private static readonly string[] Ambiguous = [".ts", ".mts"];

    /// <summary>Everything Windows is told the player opens.</summary>
    public static readonly IReadOnlyList<string> Extensions = [.. Audio, .. Video, .. Playlists];

    private static readonly HashSet<string> TrackSet = Set([.. Audio, .. Video, .. Ambiguous]);
    private static readonly HashSet<string> FolderSet = Set([.. Audio, .. Video]);
    private static readonly HashSet<string> PlaylistSet = Set(Playlists);
    private static readonly HashSet<string> VideoSet = Set([.. Video, .. Ambiguous]);

    /// <summary>What Windows decodes well by itself. FFmpeg gets the first try at everything else.</summary>
    private static readonly HashSet<string> WindowsSet = Set(
    [
        ".mp3", ".mp2", ".mpga", ".flac", ".wav", ".m4a", ".m4b", ".m4r", ".aac", ".wma", ".3ga", ".amr",
        ".mp4", ".m4v", ".mov", ".3gp", ".3g2",
    ]);

    public static bool IsPlaylist(string path) => Has(PlaylistSet, path);

    public static bool IsVideo(string path) => Has(VideoSet, path);

    public static bool IsSupported(string path) => Has(TrackSet, path) || IsPlaylist(path);

    internal static bool IsInFolders(string path) => Has(FolderSet, path);

    internal static bool PrefersWindows(string path) => Has(WindowsSet, path);

    /// <summary>
    /// Turns a mix of files, folders and playlist files into tracks. Folders are searched recursively and come out
    /// in natural order ("2" before "10"); playlist files inside them are left alone, because they would only
    /// repeat the music next to them. Whatever cannot be read is skipped rather than failing the lot.
    /// </summary>
    public static List<MediaEntry> Expand(IEnumerable<string> paths)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.System,
        };

        var result = new List<MediaEntry>();
        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                continue;
            }

            if (WebMedia.IsWeb(path))
            {
                result.Add(new MediaEntry(WebMedia.Normalize(path)));
                continue;
            }

            try
            {
                if (Directory.Exists(path))
                {
                    var files = Directory.EnumerateFiles(path, "*", options).Where(f => Has(FolderSet, f)).ToList();
                    files.Sort(NaturalComparer.Instance);
                    result.AddRange(files.Select(f => new MediaEntry(f)));
                }
                else if (File.Exists(path))
                {
                    var full = Path.GetFullPath(path);
                    if (IsPlaylist(full))
                    {
                        result.AddRange(PlaylistFiles.Read(full));
                    }
                    else if (IsSupported(full))
                    {
                        result.Add(new MediaEntry(full));
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
                                          or NotSupportedException or System.Security.SecurityException)
            {
                // A path we cannot read contributes nothing.
            }
        }

        return result;
    }

    private static HashSet<string> Set(IEnumerable<string> extensions) => new(extensions, StringComparer.OrdinalIgnoreCase);

    private static bool Has(HashSet<string> set, string path)
    {
        try
        {
            return set.Contains(Path.GetExtension(path));
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
