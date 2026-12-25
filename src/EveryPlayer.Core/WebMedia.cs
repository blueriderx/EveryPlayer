using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EveryPlayer.Core;

/// <summary>Addresses on the internet as playlist entries: YouTube videos and lists, and radio stations.</summary>
public static partial class WebMedia
{
    private const string Watch = "https://www.youtube.com/watch?v=";
    private const string List = "https://www.youtube.com/playlist?list=";

    public static bool IsWeb(string path) =>
        path.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || path.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    public static bool IsYouTube(string path) => YouTube(path) is not null;

    /// <summary>The video or, failing that, the playlist an address points to.</summary>
    public static (string? Video, string? List)? YouTube(string path)
    {
        if (!IsWeb(path) || !Uri.TryCreate(path, UriKind.Absolute, out var uri))
        {
            return null;
        }

        var host = uri.Host.ToLowerInvariant();
        var query = uri.Query.TrimStart('?').Split('&').Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
            .GroupBy(p => p[0]).ToDictionary(g => g.Key, g => Uri.UnescapeDataString(g.First()[1]));
        string? video;
        if (host is "youtu.be")
        {
            video = uri.AbsolutePath.Trim('/');
        }
        else if (host is "youtube.com" || host.EndsWith(".youtube.com", StringComparison.Ordinal)
                                       || host is "www.youtube-nocookie.com")
        {
            video = query.GetValueOrDefault("v") ?? PathVideo().Match(uri.AbsolutePath) switch
            {
                { Success: true } m => m.Groups[1].Value,
                _ => null,
            };
        }
        else
        {
            return null;
        }

        if (video is not null && VideoId().IsMatch(video))
        {
            return (video, null);
        }

        return query.GetValueOrDefault("list") is { } list && ListId().IsMatch(list) ? (null, list) : null;
    }

    /// <summary>One spelling per video, so the same one is not in the playlist twice.</summary>
    public static string Normalize(string path)
    {
        var trimmed = path.Trim();
        return YouTube(trimmed) switch
        {
            ({ } video, _) => Watch + video,
            (_, { } list) => List + list,
            _ => trimmed,
        };
    }

    /// <summary>What the user typed, as an address; "youtu.be/..." without the https is fine too. Null when it is not one.</summary>
    public static string? FromInput(string text)
    {
        text = text.Trim();
        if (text.Length == 0 || text.Any(char.IsWhiteSpace))
        {
            return null;
        }

        if (!IsWeb(text))
        {
            text = "https://" + text;
            if (!Uri.TryCreate(text, UriKind.Absolute, out var guess) || (!IsYouTube(text) && (!guess.Host.Contains('.') || guess.AbsolutePath.Length < 2)))
            {
                return null;
            }
        }

        return Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Host.Length > 0 ? Normalize(text) : null;
    }

    /// <summary>A name to show until (or unless) a better one is known.</summary>
    public static string FallbackTitle(string path) => YouTube(path) switch
    {
        ({ } video, _) => "YouTube · " + video,
        (_, { }) => "YouTube playlist",
        _ => Uri.TryCreate(path, UriKind.Absolute, out var uri) ? uri.Host : path,
    };

    [GeneratedRegex("^[A-Za-z0-9_-]{11}$")]
    private static partial Regex VideoId();

    [GeneratedRegex("^[A-Za-z0-9_-]{10,64}$")]
    private static partial Regex ListId();

    [GeneratedRegex("^/(?:shorts|live|embed|v)/([A-Za-z0-9_-]{11})(?:/|$)")]
    private static partial Regex PathVideo();
}

public sealed record RadioStation(string Name, string Url, string Country, string Tags, string Codec, int Bitrate)
{
    public string Details => string.Join(" · ", new[] { Country, Codec.Length > 0 && Bitrate > 0 ? $"{Codec} {Bitrate}k" : Codec, Tags }
        .Where(s => s.Length > 0));
}

/// <summary>The few things the player asks the internet for, all of them only after the user did something that needs it.</summary>
public sealed class WebClient : IDisposable
{
    /// <summary>The community station directory: free, no key, no account. The name resolves to all of its servers.</summary>
    private static readonly string[] Directories =
        ["https://all.api.radio-browser.info", "https://de1.api.radio-browser.info", "https://de2.api.radio-browser.info"];

    private const int MaxListBytes = 512 * 1024;

    private readonly HttpClient _http;

    public WebClient(HttpMessageHandler? handler = null)
    {
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = TimeSpan.FromSeconds(10);
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("MusicPlayer", "1.0"));
    }

    /// <summary>Stations by name; without a query the most listened ones, of <paramref name="country"/> (two letters) if given.</summary>
    public async Task<IReadOnlyList<RadioStation>> FindStationsAsync(string query, string? country, CancellationToken cancel)
    {
        var path = "/json/stations/search?hidebroken=true&order=clickcount&reverse=true&limit=60"
                   + (query.Length > 0 ? "&name=" + Uri.EscapeDataString(query) : country is null ? "" : "&countrycode=" + country);
        for (var i = 0; ; i++)
        {
            try
            {
                using var response = await _http.GetAsync(Directories[i] + path, cancel).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                return ParseStations(await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false));
            }
            catch (Exception e) when (i + 1 < Directories.Length && !cancel.IsCancellationRequested
                                                                 && e is HttpRequestException or TaskCanceledException or JsonException)
            {
                // The next server has the same stations.
            }
        }
    }

    internal static IReadOnlyList<RadioStation> ParseStations(string json)
    {
        using var document = JsonDocument.Parse(json);
        var stations = new List<RadioStation>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in document.RootElement.EnumerateArray())
        {
            string Text(string name) => s.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : "";

            // The published address, not the one the directory found behind it: that one often expires within hours.
            var url = Text("url") is { Length: > 0 } published ? published : Text("url_resolved");
            if (Text("name") is { Length: > 0 } name && WebMedia.IsWeb(url) && seen.Add(url))
            {
                var codec = Text("codec") is "UNKNOWN" ? "" : Text("codec");
                var bitrate = s.TryGetProperty("bitrate", out var b) && b.TryGetInt32(out var n) ? n : 0;
                stations.Add(new RadioStation(name, url, Text("country"),
                    string.Join(", ", Text("tags").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(3)),
                    codec, bitrate));
            }
        }

        return stations;
    }

    /// <summary>
    /// Many stations publish a small list with the real address in it, sometimes without saying so in the name.
    /// HLS streams are lists as well (.m3u8), but those are played as they are.
    /// </summary>
    public async Task<MediaEntry> ResolveAsync(string url, CancellationToken cancel)
    {
        if (WebMedia.IsYouTube(url) || Extension(url) is ".m3u8")
        {
            return new MediaEntry(url);
        }

        try
        {
            using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var kind = response.Content.Headers.ContentType?.MediaType?.ToLowerInvariant() switch
            {
                "audio/x-scpls" or "application/pls+xml" => ".pls",
                "application/xspf+xml" => ".xspf",
                "audio/x-mpegurl" or "audio/mpegurl" or "application/x-mpegurl" or "application/vnd.apple.mpegurl" => ".m3u",
                _ => Extension(url),
            };
            if (kind is not (".pls" or ".m3u" or ".xspf"))
            {
                return new MediaEntry(url); // the music itself
            }

            await using var body = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
            var buffer = new byte[MaxListBytes];
            var length = await body.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancel).ConfigureAwait(false);
            var text = LyricsReader.Decode(buffer[..length]);
            return (text.Contains("#EXT-X-", StringComparison.Ordinal) ? null : PlaylistFiles.Parse(text, kind, folder: null).FirstOrDefault())
                   ?? new MediaEntry(url);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or TaskCanceledException && !cancel.IsCancellationRequested)
        {
            return new MediaEntry(url); // let the player try, and report what is wrong
        }

        static string Extension(string url) => Path.GetExtension(new Uri(url).AbsolutePath).ToLowerInvariant();
    }

    /// <summary>Title and channel of a video, from YouTube's public description of it.</summary>
    public async Task<TrackMetadata?> DescribeYouTubeAsync(string url)
    {
        try
        {
            var json = await _http.GetStringAsync("https://www.youtube.com/oembed?format=json&url=" + Uri.EscapeDataString(url)).ConfigureAwait(false);
            using var document = JsonDocument.Parse(json);
            string? Text(string name) => document.RootElement.TryGetProperty(name, out var v) ? v.GetString() : null;
            return new TrackMetadata(Text("title"), Text("author_name"), "YouTube", TimeSpan.Zero);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    public async Task<byte[]?> YouTubeCoverAsync(string url)
    {
        if (WebMedia.YouTube(url) is not ({ } video, _))
        {
            return null;
        }

        try
        {
            return await _http.GetByteArrayAsync(string.Create(CultureInfo.InvariantCulture, $"https://i.ytimg.com/vi/{video}/mqdefault.jpg")).ConfigureAwait(false);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return null;
        }
    }

    public void Dispose() => _http.Dispose();
}
