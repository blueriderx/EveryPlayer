using System.Runtime.InteropServices.WindowsRuntime;
using FFmpegInteropX;
using Windows.Storage;
using Windows.Storage.FileProperties;

namespace EveryPlayer.Core;

/// <summary>Names, durations and covers for anything that can be in the playlist.</summary>
public sealed class MetadataReader(WebClient web) : IMetadataReader
{
    private readonly WindowsMetadataReader _windows = new();

    public async Task<TrackMetadata?> ReadAsync(string path)
    {
        if (WebMedia.IsWeb(path))
        {
            return WebMedia.IsYouTube(path) ? await web.DescribeYouTubeAsync(path).ConfigureAwait(false) : null;
        }

        if (CueSheet.IsTrackPath(path))
        {
            if (CueSheet.Find(path) is not ({ } sheet, { } track))
            {
                return null;
            }

            var end = track.End ?? (await ReadFileAsync(track.File).ConfigureAwait(false))?.Duration ?? track.Start;
            return new TrackMetadata(track.Title, track.Performer, sheet.Album, end - track.Start);
        }

        return await ReadFileAsync(path).ConfigureAwait(false);
    }

    public async Task<byte[]?> ReadCoverAsync(string path, int size)
    {
        if (WebMedia.IsWeb(path))
        {
            return await web.YouTubeCoverAsync(path).ConfigureAwait(false);
        }

        if (CueSheet.IsTrackPath(path))
        {
            if (CueSheet.Find(path)?.Track.File is not { } file)
            {
                return null;
            }

            path = file;
        }

        return await _windows.ReadCoverAsync(path, size).ConfigureAwait(false)
               ?? (MediaFiles.PrefersWindows(path) ? null : await FFmpegCoverAsync(path).ConfigureAwait(false));
    }

    private async Task<TrackMetadata?> ReadFileAsync(string path)
    {
        var known = await _windows.ReadAsync(path).ConfigureAwait(false);
        if (known is { Duration.Ticks: > 0, Title.Length: > 0 } || (known is { Duration.Ticks: > 0 } && MediaFiles.PrefersWindows(path) && !path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)))
        {
            return known;
        }

        // Windows is choosy about the tags of wav files.
        if (known is { Duration.Ticks: > 0 } && Path.GetExtension(path).Equals(".wav", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var tags = await Task.Run(() => TagEditor.Read(path)).ConfigureAwait(false);
                return known with { Title = tags.Title, Artist = First(known.Artist, tags.Artist), Album = First(known.Album, tags.Album) };
            }
            catch (Exception)
            {
                return known;
            }
        }

        // Windows knows nothing about most of the rarer formats.
        try
        {
            using var source = await FFmpegMediaSource.CreateFromFileAsync(path).AsTask().ConfigureAwait(false);
            var tags = source.MetadataTags;
            string? Tag(string name) => tags.FirstOrDefault(t => t.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value?.FirstOrDefault();
            return new TrackMetadata(
                First(Tag("title"), known?.Title), First(Tag("artist"), known?.Artist), First(Tag("album"), known?.Album),
                source.Duration > TimeSpan.Zero ? source.Duration : known?.Duration ?? TimeSpan.Zero);
        }
        catch (Exception)
        {
            return known;
        }
    }

    private static string? First(string? a, string? b) => string.IsNullOrWhiteSpace(a) ? b : a;

    private static async Task<byte[]?> FFmpegCoverAsync(string path)
    {
        try
        {
            using var source = await FFmpegMediaSource.CreateFromFileAsync(path).AsTask().ConfigureAwait(false);
            return source.HasThumbnail && source.ExtractThumbnail() is { } picture ? picture.Buffer.ToArray() : null;
        }
        catch (Exception)
        {
            return null;
        }
    }
}

/// <summary>Tags and cover art through the Windows property system (works for every format Windows indexes).</summary>
internal sealed class WindowsMetadataReader : IMetadataReader
{
    public async Task<TrackMetadata?> ReadAsync(string path)
    {
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path).AsTask().ConfigureAwait(false);
            var music = await file.Properties.GetMusicPropertiesAsync().AsTask().ConfigureAwait(false);
            return new TrackMetadata(music.Title, music.Artist, music.Album, music.Duration);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public async Task<byte[]?> ReadCoverAsync(string path, int size)
    {
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path).AsTask().ConfigureAwait(false);
            using var thumbnail = await file.GetThumbnailAsync(ThumbnailMode.MusicView, (uint)Math.Clamp(size, 32, 1024))
                .AsTask().ConfigureAwait(false);
            if (thumbnail is not { Type: ThumbnailType.Image } || thumbnail.Size == 0)
            {
                return null;
            }

            using var input = thumbnail.AsStreamForRead();
            using var buffer = new MemoryStream();
            await input.CopyToAsync(buffer).ConfigureAwait(false);
            return buffer.ToArray();
        }
        catch (Exception)
        {
            return null;
        }
    }
}
