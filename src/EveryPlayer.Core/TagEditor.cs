using System.Text;

namespace EveryPlayer.Core;

/// <summary>What is written in a music file about itself. Null means unknown when read, and "leave as it is" when written.</summary>
public sealed record TagValues
{
    public string? Title { get; init; }
    public string? Artist { get; init; }
    public string? Album { get; init; }
    public string? AlbumArtist { get; init; }
    public string? Genre { get; init; }

    /// <summary>Zero for none.</summary>
    public uint? Year { get; init; }

    public uint? Number { get; init; }

    /// <summary>The picture file as it is; empty for none.</summary>
    public byte[]? Cover { get; init; }
}

/// <summary>
/// Reads and writes tags. A file is never changed in place: a copy gets the new tags, is checked, and only then takes the
/// place of the original, so that nothing that happens on the way can damage the music.
/// </summary>
public static class TagEditor
{
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".flac", ".m4a", ".m4b", ".mp4", ".m4v", ".ogg", ".oga", ".opus", ".wma", ".wmv", ".asf", ".wav", ".aif", ".aiff", ".ape", ".wv", ".mpc", ".tta",
    };

    static TagEditor()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        TagLib.Id3v2.Tag.UseNumericGenres = false; // "Rock" rather than "(17)"
    }

    /// <summary>Not for the internet, for parts of a cue sheet, and for formats that have no tags.</summary>
    public static bool CanEdit(Track track) =>
        !track.IsWeb && !CueSheet.IsTrackPath(track.Path) && Extensions.Contains(Path.GetExtension(track.Path));

    public static TagValues Read(string path)
    {
        using var file = TagLib.File.Create(new SharedFile(path), TagLib.ReadStyle.None);
        return Read(file);
    }

    private static TagValues Read(TagLib.File file)
    {
        var tag = file.Tag;
        var (title, performers, albumArtists, album, genres) = (tag.Title, tag.Performers, tag.AlbumArtists, tag.Album, tag.Genres);
        if (WaveInfo(file) is { } info && !HasRealTag(file.Name))
        {
            // The library misreads the names of the fields as well as the letters.
            string? Of(string id) => info.GetValues(id).FirstOrDefault() is { } value ? Utf8OrAnsi(value.Data).TrimEnd('\0') : null;
            (title, performers, albumArtists, album, genres) = (Of("INAM"), One(Of("IART")), [], Of("IPRD"), One(Of("IGNR")));
            static string[] One(string? text) => string.IsNullOrEmpty(text) ? [] : [text];
        }
        else if (file is TagLib.Riff.File && file.GetTag(TagLib.TagTypes.Id3v2, false) is { } real)
        {
            albumArtists = real.AlbumArtists; // rather than what the older tag seems to say
        }

        var several = Separator(file);
        var (name, author) = file is TagLib.Aiff.File ? AiffNames(file, retire: false) : default;
        return new TagValues
        {
            Title = Text(Blank(title) ?? name), Artist = Text(Blank(string.Join(several, performers)) ?? author), Album = Text(album),
            AlbumArtist = Text(string.Join(several, albumArtists)), Genre = Text(string.Join(several, genres)),
            Year = tag.Year, Number = tag.Track,
            Cover = (tag.Pictures.FirstOrDefault(p => p.Type == TagLib.PictureType.FrontCover) ?? tag.Pictures.FirstOrDefault(p => p.Type != TagLib.PictureType.NotAPicture))
                ?.Data.Data ?? [],
        };
    }

    /// <summary>
    /// Until ID3v2.4 several names were separated by a slash. The library therefore takes AC/DC for two; put together
    /// the same way, they are what the file says.
    /// </summary>
    private static string Separator(TagLib.File file) =>
        file.GetTag(TagLib.TagTypes.Id3v2, false) is TagLib.Id3v2.Tag { Version: < 4 } ? "/" : "; ";

    private static bool HasRealTag(string wave)
    {
        using var stream = new SharedFile(wave).ReadStream;
        Span<byte> head = stackalloc byte[8];
        for (long at = 12; at + 8 <= stream.Length;)
        {
            stream.Position = at;
            stream.ReadExactly(head);
            if (Encoding.ASCII.GetString(head[..4]).Equals("id3 ", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            var size = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(head[4..]);
            at += 8 + size + (size & 1);
        }

        return false;
    }

    private static TagLib.Riff.InfoTag? WaveInfo(TagLib.File file) =>
        file is TagLib.Riff.File ? file.GetTag(TagLib.TagTypes.RiffInfo, false) as TagLib.Riff.InfoTag : null;

    /// <summary>Writes everything that is not null. Throws when that is not possible; the file is then as it was.</summary>
    public static void Write(string path, TagValues change)
    {
        var info = new FileInfo(path);
        if (info.IsReadOnly)
        {
            throw new UnauthorizedAccessException(path);
        }

        var copy = Path.Combine(info.DirectoryName!, $".everyplayer-{Guid.NewGuid():N}{info.Extension}");
        try
        {
            File.Copy(path, copy);
            Apply(copy, change);
            Check(path, copy, change);
            Swap(copy, path);
        }
        finally
        {
            File.Delete(copy); // nothing happens when it has become the original
        }
    }

    private static void Apply(string path, TagValues change)
    {
        using var file = TagLib.File.Create(path);

        // What stays has to be readable afterwards too, so it is written again along with what is new.
        var old = Read(file);
        var tag = file.Tag;
        var several = Separator(file);
        if (file.GetTag(TagLib.TagTypes.Id3v2, false) is TagLib.Id3v2.Tag { Version: 2 } outdated)
        {
            // Windows does not read version 2 everywhere. The few fields that have no successor would make the rest unreadable.
            outdated.Version = 4;
            foreach (var frame in outdated.GetFrames().Where(f => f is TagLib.Id3v2.UnknownFrame or TagLib.Id3v2.RelativeVolumeFrame).ToList())
            {
                outdated.RemoveFrame(frame);
            }
        }

        tag.Title = Blank(change.Title ?? old.Title);
        tag.Performers = Several(several, change.Artist, old.Artist, tag.Performers);
        tag.Album = Blank(change.Album ?? old.Album);
        tag.AlbumArtists = Several(several, change.AlbumArtist, old.AlbumArtist, tag.AlbumArtists);

        tag.Genres = Several(several, change.Genre, old.Genre, tag.Genres);
        tag.Year = change.Year ?? old.Year ?? 0;
        tag.Track = change.Number ?? old.Number ?? 0;
        if (file is TagLib.Riff.File)
        {
            // The library adds two kinds of tags of its own accord that nobody else puts into wav files, and writes
            // the older of the real ones in a way that Windows does not read. That one follows below.
            file.RemoveTags(TagLib.TagTypes.MovieId | TagLib.TagTypes.DivX | TagLib.TagTypes.RiffInfo);
            tag.Performers = Several(several, change.Artist ?? old.Artist, null, []);
            tag.AlbumArtists = Several(several, change.AlbumArtist ?? old.AlbumArtist, null, []);
        }

        if (change.Cover is { } cover)
        {
            // Other pictures (the back, the booklet) stay.
            var others = tag.Pictures.Where(p => p.Type is not (TagLib.PictureType.FrontCover or TagLib.PictureType.Other)).ToList();
            tag.Pictures = cover.Length == 0 ? [.. others]
                : [new TagLib.Picture(new TagLib.ByteVector(cover)) { Type = TagLib.PictureType.FrontCover, Description = "" }, .. others];
        }

        // The old tag at the end of an mp3 holds 30 letters without any Korean; it would only contradict the real one.
        if (file is TagLib.Mpeg.AudioFile)
        {
            file.RemoveTags(TagLib.TagTypes.Id3v1);
        }

        file.Save();
        if (file is TagLib.Aiff.File)
        {
            AiffNames(file, retire: true);
        }
        else if (file is TagLib.Riff.File && Path.GetExtension(path).Equals(".wav", StringComparison.OrdinalIgnoreCase))
        {
            AppendWaveInfo(path, [("INAM", tag.Title), ("IART", string.Join("; ", tag.Performers)), ("IPRD", tag.Album),
                ("ICRD", tag.Year > 0 ? tag.Year.ToString(System.Globalization.CultureInfo.InvariantCulture) : null),
                ("IPRT", tag.Track > 0 ? tag.Track.ToString(System.Globalization.CultureInfo.InvariantCulture) : null),
                ("IGNR", string.Join("; ", tag.Genres))]);
        }
    }

    /// <summary>
    /// The only tag Windows reads in wav files: behind the sound, in the code page of the system. What that cannot
    /// express is left out here; it is in the ID3 tag.
    /// </summary>
    private static void AppendWaveInfo(string path, (string Id, string? Value)[] values)
    {
        var encoding = Encoding.GetEncoding(AnsiCodePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        using var list = new MemoryStream();
        list.Write("INFO"u8);
        foreach (var (id, value) in values)
        {
            try
            {
                if (Blank(value) is { } text)
                {
                    WriteChunk(list, id, encoding.GetBytes(text + '\0'));
                }
            }
            catch (EncoderFallbackException)
            {
                // left out
            }
        }

        using var stream = File.Open(path, FileMode.Open, FileAccess.ReadWrite);
        stream.Position = stream.Length;
        if ((stream.Length & 1) == 1)
        {
            stream.WriteByte(0);
        }

        if (list.Length > 4)
        {
            WriteChunk(stream, "LIST", list.ToArray());
        }

        Span<byte> size = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(size, (uint)(stream.Length - 8));
        stream.Position = 4;
        stream.Write(size);

        static void WriteChunk(Stream to, string id, byte[] data)
        {
            Span<byte> size = stackalloc byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(size, (uint)data.Length);
            to.Write(Encoding.ASCII.GetBytes(id));
            to.Write(size);
            to.Write(data);
            if ((data.Length & 1) == 1)
            {
                to.WriteByte(0);
            }
        }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern int GetACP();

    private static int AnsiCodePage { get; } = GetACP();

    /// <summary>
    /// AIFF has a title and an author of its own, which Windows prefers and the library does not know. They are read here
    /// and, once the real tag holds them, given a name that every reader skips, so that they do not contradict it.
    /// </summary>
    private static (string? Name, string? Author) AiffNames(TagLib.File file, bool retire)
    {
        using var stream = retire ? File.Open(file.Name, FileMode.Open, FileAccess.ReadWrite) : new SharedFile(file.Name).ReadStream;
        string? name = null, author = null;
        Span<byte> head = stackalloc byte[8];
        for (long at = 12; at + 8 <= stream.Length;)
        {
            stream.Position = at;
            stream.ReadExactly(head);
            var size = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(head[4..]);
            var id = Encoding.ASCII.GetString(head[..4]);
            if (id is "NAME" or "AUTH" && size < 10_000 && at + 8 + size <= stream.Length)
            {
                var text = new byte[size];
                stream.ReadExactly(text);
                var read = Utf8OrAnsi(text).TrimEnd('\0');
                (name, author) = id == "NAME" ? (read, author) : (name, read);
                if (retire)
                {
                    stream.Position = at;
                    stream.Write("JUNK"u8);
                }
            }

            at += 8 + size + (size & 1);
        }

        if (retire)
        {
            // The library forgets to say that the file has grown by its new tag.
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(head, (uint)(stream.Length - 8));
            stream.Position = 4;
            stream.Write(head[..4]);
        }

        return (name, author);
    }

    private static string Utf8OrAnsi(byte[] text)
    {
        try
        {
            return new UTF8Encoding(false, true).GetString(text);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.GetEncoding(AnsiCodePage).GetString(text);
        }
    }

    private static void Check(string original, string copy, TagValues change)
    {
        using var before = TagLib.File.Create(new SharedFile(original), TagLib.ReadStyle.Average);
        using var after = TagLib.File.Create(copy, TagLib.ReadStyle.Average);
        if (after.PossiblyCorrupt && !before.PossiblyCorrupt
            || (before.Properties.Duration - after.Properties.Duration).Duration() > TimeSpan.FromSeconds(1))
        {
            throw new InvalidDataException("The file with the new tags does not have the same length.");
        }

        // Everything has to be there: what is new, and what was there before.
        var (old, now) = (Read(before), Read(after));
        if (!Same(change.Title ?? old.Title, now.Title) || !Same(change.Artist ?? old.Artist, now.Artist) || !Same(change.Album ?? old.Album, now.Album)
            || !Same(change.AlbumArtist ?? old.AlbumArtist, now.AlbumArtist) || !Same(change.Genre ?? old.Genre, now.Genre)
            || (change.Year ?? old.Year) != now.Year || (change.Number ?? old.Number) != now.Number
            || !(change.Cover ?? old.Cover ?? []).AsSpan().SequenceEqual(now.Cover ?? []))
        {
            throw new InvalidDataException("The new tags cannot be read back.");
        }

        // Several names may be separated in another way than before.
        static bool Same(string? a, string? b) => Plain(a) == Plain(b);
        static string Plain(string? text) => string.Concat((text ?? "").Where(c => !char.IsWhiteSpace(c) && c is not (';' or '/')));
    }

    /// <summary>The player may need a moment to let go of the file.</summary>
    private static void Swap(string copy, string path)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                File.Replace(copy, path, null, ignoreMetadataErrors: true);
                return;
            }
            catch (IOException) when (attempt < 20)
            {
                Thread.Sleep(100);
            }
        }
    }

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    /// <summary>Untouched, several names stay several; typed, they are separated by semicolons.</summary>
    private static string[] Several(string separator, string? change, string? old, string[] now) =>
        change is null && string.Join(separator, now) == (old ?? "") ? now
            : (change ?? (separator == "/" ? old?.Replace('/', ';') : old) ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>
    /// Many older Korean files hold their text in the code page of Windows without saying so, and it comes out as "¾Æ¸®¶û".
    /// If all of it reads as Korean in that code page, that is what was meant.
    /// </summary>
    internal static string? Text(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.All(c => c < 0x80) || text.Any(c => c > 0xFF))
        {
            return text;
        }

        try
        {
            var korean = Encoding.GetEncoding(949, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback).GetString(Encoding.Latin1.GetBytes(text));
            return korean.All(c => c < 0x80 || c is >= '가' and <= '힣') ? korean : text;
        }
        catch (DecoderFallbackException)
        {
            return text;
        }
    }

    /// <summary>Reads while the player, or anybody else, has the file open.</summary>
    private sealed class SharedFile(string path) : TagLib.File.IFileAbstraction
    {
        public string Name => path;

        public Stream ReadStream => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

        public Stream WriteStream => throw new NotSupportedException();

        public void CloseStream(Stream stream) => stream.Dispose();
    }
}
