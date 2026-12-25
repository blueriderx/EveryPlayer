namespace EveryPlayer.Core;

/// <summary>
/// The audio back end as the controller sees it. Events may arrive on any thread. Every <see cref="Open"/>
/// returns a token and the media events carry it, so a late event from a track that was already replaced
/// can be told apart and ignored.
/// </summary>
public interface IAudioEngine : IDisposable
{
    /// <summary>Starts loading a file; returns immediately. Playback begins once loaded when <paramref name="autoPlay"/>.</summary>
    int Open(string path, bool autoPlay, TimeSpan startAt);

    void Play();

    void Pause();

    /// <summary>Unloads the current file.</summary>
    void Close();

    /// <summary>What the user asked for: true from Play until Pause, the end of the track, or a failure.</summary>
    bool IsPlaying { get; }

    /// <summary>True once the file is loaded and position/duration are real.</summary>
    bool HasMedia { get; }

    TimeSpan Position { get; set; }

    TimeSpan Duration { get; }

    /// <summary>0..1.</summary>
    double Volume { get; set; }

    bool IsMuted { get; set; }

    /// <summary>1 is normal; the pitch stays the same. Kept from track to track, without effect on live streams.</summary>
    double Speed { get; set; }

    event Action? StateChanged;

    event Action<int>? MediaOpened;

    event Action<int>? MediaEnded;

    event Action<int, string>? MediaFailed;

    /// <summary>The system's media controls (keyboard media keys, the Windows media flyout) asked for next/previous.</summary>
    event Action? NextRequested;

    event Action? PreviousRequested;
}

public sealed record TrackMetadata(string? Title, string? Artist, string? Album, TimeSpan Duration);

public interface IMetadataReader
{
    /// <summary>Tag data for a file, or null when it cannot be read.</summary>
    Task<TrackMetadata?> ReadAsync(string path);

    /// <summary>Encoded image bytes of the embedded cover art, or null when there is none.</summary>
    Task<byte[]?> ReadCoverAsync(string path, int size);
}
