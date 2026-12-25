using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace EveryPlayer.Core;

/// <summary>Reads the playlist formats other players write. Entries that do not exist any more are left out.</summary>
public static class PlaylistFiles
{
    private const int MaxBytes = 8 * 1024 * 1024;

    public static List<MediaEntry> Read(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length > MaxBytes)
        {
            return [];
        }

        if (Path.GetExtension(path).Equals(".cue", StringComparison.OrdinalIgnoreCase))
        {
            return CueSheet.Load(path)?.Tracks
                .Where(t => File.Exists(t.File))
                .Select(t => new MediaEntry(CueSheet.TrackPath(path, t.Number), t.Title, t.Performer))
                .ToList() ?? [];
        }

        // One level only: a list inside a list is not followed, so a list that names itself cannot loop.
        return Parse(LyricsReader.Decode(File.ReadAllBytes(path)), Path.GetExtension(path), Path.GetDirectoryName(path)!)
            .Where(e => WebMedia.IsWeb(e.Path) || (!MediaFiles.IsPlaylist(e.Path) && MediaFiles.IsSupported(e.Path) && File.Exists(e.Path)))
            .ToList();
    }

    /// <summary><paramref name="folder"/> is what relative entries are relative to; null for lists from the web.</summary>
    internal static IEnumerable<MediaEntry> Parse(string text, string extension, string? folder)
    {
        var entries = extension.ToLowerInvariant() switch
        {
            ".pls" => Pls(text),
            ".xspf" => Xml(text, "track", t => (Child(t, "location"), Child(t, "title"), Child(t, "creator"))),
            ".wpl" => Xml(text, "media", m => (m.Attribute("src")?.Value, null, null)),
            _ => M3u(text),
        };
        return entries.Select(e => Resolve(e.Path, folder) is { } full ? e with { Path = full } : null).OfType<MediaEntry>();
    }

    private static IEnumerable<MediaEntry> M3u(string text)
    {
        string? title = null;
        foreach (var raw in Lines(text))
        {
            var line = raw.Trim('\uFEFF', ' ', '\t');
            if (line.StartsWith("#EXTINF:", StringComparison.OrdinalIgnoreCase))
            {
                // "#EXTINF:123 key="a, b",Title": the title is behind the first comma outside quotes.
                var quoted = false;
                var at = 0;
                while (at < line.Length && (quoted || line[at] != ','))
                {
                    quoted ^= line[at++] == '"';
                }

                title = at + 1 < line.Length ? line[(at + 1)..].Trim() : null;
            }
            else if (line.Length > 0 && line[0] != '#')
            {
                yield return new MediaEntry(line, title);
                title = null;
            }
        }
    }

    private static IEnumerable<MediaEntry> Pls(string text)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in Lines(text))
        {
            var equals = line.IndexOf('=');
            if (equals > 0)
            {
                values[line[..equals].Trim()] = line[(equals + 1)..].Trim();
            }
        }

        return values.Keys.Where(k => k.StartsWith("File", StringComparison.OrdinalIgnoreCase))
            .Select(k => int.TryParse(k.AsSpan(4), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : -1)
            .Where(n => n >= 0).Order()
            .Select(n => new MediaEntry(values[$"File{n}"], values.GetValueOrDefault($"Title{n}")));
    }

    private static List<MediaEntry> Xml(string text, string element, Func<XElement, (string?, string?, string?)> read)
    {
        try
        {
            using var reader = XmlReader.Create(new StringReader(text.TrimStart('\uFEFF', ' ', '\r', '\n')),
                new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
            return XDocument.Load(reader).Descendants().Where(e => e.Name.LocalName == element).Select(read)
                .Where(e => !string.IsNullOrWhiteSpace(e.Item1))
                .Select(e => new MediaEntry(e.Item1!.Trim(), e.Item2, e.Item3)).ToList();
        }
        catch (XmlException)
        {
            return [];
        }
    }

    private static string? Child(XElement parent, string name) =>
        parent.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim();

    private static string? Resolve(string entry, string? folder)
    {
        if (WebMedia.IsWeb(entry))
        {
            return WebMedia.Normalize(entry);
        }

        if (folder is null)
        {
            return null;
        }

        try
        {
            if (entry.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            {
                return new Uri(entry).LocalPath;
            }

            var full = Path.GetFullPath(entry.Replace('/', '\\'), folder);
            return File.Exists(full) ? full : Path.GetFullPath(Uri.UnescapeDataString(entry).Replace('/', '\\'), folder);
        }
        catch (Exception e) when (e is ArgumentException or UriFormatException or NotSupportedException or IOException)
        {
            return null;
        }
    }

    internal static string[] Lines(string text) => text.ReplaceLineEndings("\n").Split('\n');
}

/// <summary>One track of a CUE sheet: a stretch of a longer file. <see cref="End"/> is null for "to the end".</summary>
public sealed record CueTrack(int Number, string File, string? Title, string? Performer, TimeSpan Start, TimeSpan? End);

/// <summary>
/// An album ripped into one file, with a list of where the tracks begin. A track is addressed as
/// "album.cue?3"; a question mark cannot be part of a Windows file name.
/// </summary>
public sealed partial record CueSheet(string? Album, IReadOnlyList<CueTrack> Tracks)
{
    public static string TrackPath(string cue, int number) => cue + "?" + number.ToString(CultureInfo.InvariantCulture);

    public static bool IsTrackPath(string path) => path.Contains(".cue?", StringComparison.OrdinalIgnoreCase) && !WebMedia.IsWeb(path);

    /// <summary>The track behind such an address, or null when the sheet or the track is gone.</summary>
    public static (CueSheet Sheet, CueTrack Track)? Find(string trackPath)
    {
        var mark = trackPath.LastIndexOf('?');
        if (mark < 0 || !int.TryParse(trackPath.AsSpan(mark + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                     || Load(trackPath[..mark]) is not { } sheet)
        {
            return null;
        }

        return sheet.Tracks.FirstOrDefault(t => t.Number == number) is { } track ? (sheet, track) : null;
    }

    public static CueSheet? Load(string path)
    {
        try
        {
            return Parse(LyricsReader.Decode(System.IO.File.ReadAllBytes(path)), Path.GetDirectoryName(Path.GetFullPath(path))!);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    internal static CueSheet Parse(string text, string folder)
    {
        string? album = null, artist = null, file = null, title = null, performer = null;
        var number = 0;
        var tracks = new List<CueTrack>();
        foreach (var line in PlaylistFiles.Lines(text))
        {
            var m = Command().Match(line);
            if (!m.Success)
            {
                continue;
            }

            var value = m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value;
            switch (m.Groups[1].Value.ToUpperInvariant())
            {
                case "TITLE" when number == 0:
                    album = value;
                    break;
                case "TITLE":
                    title = value;
                    break;
                case "PERFORMER" when number == 0:
                    artist = value;
                    break;
                case "PERFORMER":
                    performer = value;
                    break;
                case "FILE":
                    file = FindFile(value, folder);
                    break;
                case "TRACK" when int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var n):
                    number = n;
                    title = performer = null;
                    break;
                case "INDEX" when value == "01" && file is not null && number > 0 && Time().Match(m.Groups[4].Value) is { Success: true } t:
                    int Part(int i) => int.Parse(t.Groups[i].Value, CultureInfo.InvariantCulture);
                    var start = TimeSpan.FromSeconds(Part(1) * 60 + Part(2) + Part(3) / 75.0); // 75 frames per second, as on a CD
                    if (tracks.Count > 0 && tracks[^1].File == file)
                    {
                        tracks[^1] = tracks[^1] with { End = start };
                    }

                    tracks.Add(new CueTrack(number, file, title, performer ?? artist, start, null));
                    break;
            }
        }

        return new CueSheet(album, tracks);
    }

    /// <summary>Rippers name the WAV they read, and many people convert it afterwards: then take the file of the same name.</summary>
    private static string FindFile(string name, string folder)
    {
        var path = Path.GetFullPath(name, folder);
        if (!System.IO.File.Exists(path))
        {
            foreach (var extension in MediaFiles.Audio)
            {
                var other = Path.ChangeExtension(path, extension);
                if (System.IO.File.Exists(other))
                {
                    return other;
                }
            }
        }

        return path;
    }

    [GeneratedRegex("""^\s*([A-Za-z]+)\s+(?:"([^"]*)"|(\S+))\s*(.*?)\s*$""")]
    private static partial Regex Command();

    [GeneratedRegex(@"^(\d{1,4}):(\d{1,2}):(\d{1,2})")]
    private static partial Regex Time();
}
