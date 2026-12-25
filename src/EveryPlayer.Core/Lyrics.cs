using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace EveryPlayer.Core;

/// <summary>A line of lyrics; <see cref="Time"/> is null when the lyrics carry no timing.</summary>
public sealed record LyricLine(TimeSpan? Time, string Text);

/// <summary>Lyrics of one track: either plain text or timed lines (LRC), in singing order.</summary>
public sealed partial class Lyrics
{
    private Lyrics(IReadOnlyList<LyricLine> lines, bool synced)
    {
        Lines = lines;
        IsSynced = synced;
    }

    public IReadOnlyList<LyricLine> Lines { get; }

    public bool IsSynced { get; }

    /// <summary>Reads LRC or plain text. Returns null when there is nothing to show.</summary>
    public static Lyrics? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var timed = new List<LyricLine>();
        var plain = new List<LyricLine>();
        var offset = TimeSpan.Zero;
        foreach (var raw in text.ReplaceLineEndings("\n").Split('\n'))
        {
            var line = raw.Trim('\0', '\uFEFF', ' ', '\t');
            var rest = line;
            var times = new List<TimeSpan>();
            while (Stamp().Match(rest) is { Success: true } m)
            {
                var fraction = m.Groups[3].Success ? double.Parse("0." + m.Groups[3].Value, CultureInfo.InvariantCulture) : 0;
                times.Add(TimeSpan.FromSeconds(
                    int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * 60
                    + int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) + fraction));
                rest = rest[m.Length..].TrimStart();
            }

            if (times.Count > 0)
            {
                var words = WordStamp().Replace(rest, "").Trim();
                timed.AddRange(times.Select(t => new LyricLine(t, words)));
            }
            else if (Tag().Match(line) is { Success: true } tag)
            {
                if (tag.Groups[1].Value.Equals("offset", StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(tag.Groups[2].Value, NumberStyles.AllowLeadingSign | NumberStyles.AllowLeadingWhite,
                        CultureInfo.InvariantCulture, out var ms))
                {
                    offset = TimeSpan.FromMilliseconds(ms); // positive: the lyrics come earlier
                }
            }
            else
            {
                plain.Add(new LyricLine(null, line));
            }
        }

        if (timed.Count > 0)
        {
            return new Lyrics(
                timed.Select(l => l with { Time = l.Time > offset ? l.Time - offset : TimeSpan.Zero }).OrderBy(l => l.Time).ToList(),
                synced: true);
        }

        var first = plain.FindIndex(l => l.Text.Length > 0);
        var last = plain.FindLastIndex(l => l.Text.Length > 0);
        return first < 0 ? null : new Lyrics(plain.GetRange(first, last - first + 1), synced: false);
    }

    /// <summary>The line being sung at <paramref name="position"/>, or -1 before the first one.</summary>
    public int IndexAt(TimeSpan position)
    {
        if (!IsSynced)
        {
            return -1;
        }

        int low = 0, high = Lines.Count - 1, found = -1;
        while (low <= high)
        {
            var middle = (low + high) / 2;
            if (Lines[middle].Time <= position)
            {
                found = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return found;
    }

    [GeneratedRegex(@"^\[(\d{1,3}):(\d{1,2})(?:[.:](\d{1,3}))?\]")]
    private static partial Regex Stamp();

    [GeneratedRegex(@"<\d{1,3}:\d{1,2}(?:[.:]\d{1,3})?>")]
    private static partial Regex WordStamp();

    [GeneratedRegex(@"^\[([A-Za-z#]+):(.*)\]$")]
    private static partial Regex Tag();
}

/// <summary>
/// Finds the lyrics of a file on this PC: an .lrc file of the same name next to it, else the lyrics stored in
/// the file itself (MP3 and FLAC). Nothing is looked up on the internet.
/// </summary>
public static class LyricsReader
{
    private const int MaxTagBytes = 64 * 1024 * 1024;
    private const int MaxLrcBytes = 2 * 1024 * 1024;

    public static Lyrics? Read(string audioPath)
    {
        try
        {
            var lrc = new FileInfo(Path.ChangeExtension(audioPath, ".lrc"));
            if (lrc.Exists && lrc.Length <= MaxLrcBytes && Lyrics.Parse(Decode(File.ReadAllBytes(lrc.FullName))) is { } found)
            {
                return found;
            }

            using var file = new FileStream(audioPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return FromTags(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>The lyrics stored in the audio file; null when there are none or the tag is damaged.</summary>
    internal static Lyrics? FromTags(Stream file)
    {
        try
        {
            var head = new byte[10];
            if (file.ReadAtLeast(head, 10, throwOnEndOfStream: false) < 10)
            {
                return null;
            }

            if (head.AsSpan(0, 3).SequenceEqual("ID3"u8))
            {
                return FromId3(file, head);
            }

            file.Position = 4;
            return head.AsSpan(0, 4).SequenceEqual("fLaC"u8) ? FromFlac(file) : null;
        }
        catch (Exception e) when (e is IOException or ArgumentException or IndexOutOfRangeException or OverflowException)
        {
            return null;
        }
    }

    /// <summary>LRC files have no declared encoding: UTF-8 or UTF-16 when it fits, else the Korean code page.</summary>
    internal static string Decode(byte[] bytes)
    {
        if (bytes is [0xFF, 0xFE, ..])
        {
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        }

        if (bytes is [0xFE, 0xFF, ..])
        {
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        }

        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return CodePagesEncodingProvider.Instance.GetEncoding(949)!.GetString(bytes);
        }
    }

    private static Lyrics? FromId3(Stream file, byte[] head)
    {
        var version = head[3];
        var size = SyncSafe(head, 6);
        if (version is not (3 or 4) || size > MaxTagBytes)
        {
            return null;
        }

        var tag = new byte[size];
        size = file.ReadAtLeast(tag, size, throwOnEndOfStream: false);
        if ((head[5] & 0x80) != 0 && version == 3)
        {
            size = RemoveUnsynchronisation(tag, size);
        }

        var at = 0;
        if ((head[5] & 0x40) != 0)
        {
            at = version == 4 ? SyncSafe(tag, 0) : BigEndian(tag, 0) + 4;
        }

        Lyrics? plain = null;
        while (at >= 0 && at + 10 <= size && tag[at] != 0)
        {
            var length = version == 4 ? SyncSafe(tag, at + 4) : BigEndian(tag, at + 4);
            if (length <= 0 || length > size - at - 10)
            {
                break;
            }

            var id = Encoding.ASCII.GetString(tag, at, 4);
            var body = tag.AsSpan(at + 10, length);
            if (id == "SYLT" && FromSylt(body) is { } synced)
            {
                return synced;
            }

            if (id == "USLT" && length > 4)
            {
                ReadOnlySpan<byte> text = body[4..];
                ReadText(body[0], ref text); // the description
                var lyrics = Lyrics.Parse(ReadText(body[0], ref text));
                if (lyrics is { IsSynced: true })
                {
                    return lyrics;
                }

                plain ??= lyrics;
            }

            at += 10 + length;
        }

        return plain;
    }

    /// <summary>Timed lyrics: text and a time in milliseconds, repeated. Turned into LRC to share one parser.</summary>
    private static Lyrics? FromSylt(ReadOnlySpan<byte> body)
    {
        const byte milliseconds = 2;
        const byte lyricsContent = 1;
        if (body.Length < 7 || body[4] != milliseconds || body[5] != lyricsContent)
        {
            return null;
        }

        var rest = body[6..];
        ReadText(body[0], ref rest);
        var lrc = new StringBuilder();
        while (rest.Length > 4)
        {
            var text = ReadText(body[0], ref rest);
            if (rest.Length < 4)
            {
                break;
            }

            var time = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(rest);
            rest = rest[4..];
            lrc.Append(CultureInfo.InvariantCulture, $"[{time / 60000 % 1000}:{time / 1000 % 60:00}.{time % 1000:000}]")
                .Append(text.ReplaceLineEndings(" ")).Append('\n');
        }

        return Lyrics.Parse(lrc.ToString());
    }

    /// <summary>Reads up to the terminator (or the end) and moves <paramref name="data"/> behind it.</summary>
    private static string ReadText(byte encoding, ref ReadOnlySpan<byte> data)
    {
        var wide = encoding is 1 or 2;
        var end = data.Length;
        var next = data.Length;
        for (var i = 0; i < data.Length; i += wide ? 2 : 1)
        {
            if (data[i] == 0 && (!wide || (i + 1 < data.Length && data[i + 1] == 0)))
            {
                end = i;
                next = i + (wide ? 2 : 1);
                break;
            }
        }

        var bytes = data[..end].ToArray();
        data = data[next..];
        return encoding switch
        {
            1 => Decode(bytes is [0xFF, 0xFE, ..] or [0xFE, 0xFF, ..] ? bytes : [0xFF, 0xFE, .. bytes]),
            2 => Encoding.BigEndianUnicode.GetString(bytes),
            _ => Decode(bytes), // "Latin-1" in old Korean files is really the local code page
        };
    }

    private static Lyrics? FromFlac(Stream file)
    {
        const int comments = 4;
        var head = new byte[4];
        while (file.ReadAtLeast(head, 4, throwOnEndOfStream: false) == 4)
        {
            var length = (head[1] << 16) | (head[2] << 8) | head[3];
            if ((head[0] & 0x7F) == comments)
            {
                var block = new byte[length];
                file.ReadExactly(block);
                return FromVorbisComments(block);
            }

            if ((head[0] & 0x80) != 0)
            {
                break; // that was the last block
            }

            file.Position += length;
        }

        return null;
    }

    private static Lyrics? FromVorbisComments(byte[] block)
    {
        var at = 4 + BitConverter.ToInt32(block, 0);
        var count = BitConverter.ToInt32(block, at);
        at += 4;
        Lyrics? plain = null;
        for (var i = 0; i < count; i++)
        {
            var length = BitConverter.ToInt32(block, at);
            var comment = Encoding.UTF8.GetString(block, at + 4, length);
            at += 4 + length;
            var equals = comment.IndexOf('=');
            if (equals > 0 && comment[..equals].ToUpperInvariant() is "LYRICS" or "SYNCEDLYRICS" or "UNSYNCEDLYRICS")
            {
                var lyrics = Lyrics.Parse(comment[(equals + 1)..]);
                if (lyrics is { IsSynced: true })
                {
                    return lyrics;
                }

                plain ??= lyrics;
            }
        }

        return plain;
    }

    private static int SyncSafe(byte[] b, int at) =>
        ((b[at] & 0x7F) << 21) | ((b[at + 1] & 0x7F) << 14) | ((b[at + 2] & 0x7F) << 7) | (b[at + 3] & 0x7F);

    private static int BigEndian(byte[] b, int at) => (b[at] << 24) | (b[at + 1] << 16) | (b[at + 2] << 8) | b[at + 3];

    private static int RemoveUnsynchronisation(byte[] data, int size)
    {
        var to = 0;
        for (var from = 0; from < size; from++)
        {
            data[to++] = data[from];
            if (data[from] == 0xFF && from + 1 < size && data[from + 1] == 0)
            {
                from++;
            }
        }

        return to;
    }
}
