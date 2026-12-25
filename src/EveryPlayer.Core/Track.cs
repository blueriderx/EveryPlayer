using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace EveryPlayer.Core;

/// <summary>One playlist entry. Identity is the file path; tag data arrives later, in the background.</summary>
public sealed class Track : INotifyPropertyChanged
{
    private string _title;
    private string _artist = "";
    private string _album = "";
    private TimeSpan _duration;
    private bool _isCurrent;
    private bool _failed;
    private bool _isFavorite;

    public Track(string path)
    {
        Path = path;
        _title = FallbackTitle(path);
    }

    public string Path { get; }

    /// <summary>The file on this PC the music is in, or null for something from the internet.</summary>
    public string? File => IsWeb ? null : CueSheet.IsTrackPath(Path) ? CueSheet.Find(Path)?.Track.File : Path;

    public bool IsWeb => WebMedia.IsWeb(Path);

    public bool IsYouTube => WebMedia.IsYouTube(Path);

    /// <summary>Radio: no length, no seeking, and going on after a pause means going back on air.</summary>
    public bool IsLive => IsWeb && !IsYouTube && _duration <= TimeSpan.Zero;

    /// <summary>"FLAC", "RADIO" and so on, for display.</summary>
    public string Format => IsYouTube ? "YOUTUBE" : IsWeb ? "STREAM"
        : System.IO.Path.GetExtension(CueSheet.IsTrackPath(Path) ? Path[..Path.LastIndexOf('?')] : Path).TrimStart('.').ToUpperInvariant();

    /// <summary>True once tags were read (or restored from the saved playlist), so they are not read again.</summary>
    public bool MetadataLoaded { get; set; }

    public string Title
    {
        get => _title;
        set
        {
            if (Set(ref _title, string.IsNullOrWhiteSpace(value) ? FallbackTitle(Path) : value.Trim()))
            {
                OnPropertyChanged(nameof(DisplayTitle));
            }
        }
    }

    /// <summary>The user wants to see file names instead of titles. Call <see cref="NameChanged"/> on what is shown after a change.</summary>
    public static bool ShowFileNames { get; set; }

    /// <summary>
    /// What to call the track on screen. Tracks of a cue sheet share one file and streams have none, so they keep their title.
    /// </summary>
    public string DisplayTitle => ShowFileNames && !IsWeb && !CueSheet.IsTrackPath(Path) ? FallbackTitle(Path) : Title;

    public void NameChanged() => OnPropertyChanged(nameof(DisplayTitle));

    public string Artist
    {
        get => _artist;
        set => Set(ref _artist, value?.Trim() ?? "");
    }

    public string Album
    {
        get => _album;
        set => Set(ref _album, value?.Trim() ?? "");
    }

    public TimeSpan Duration
    {
        get => _duration;
        set
        {
            if (Set(ref _duration, Finite(value)))
            {
                OnPropertyChanged(nameof(DurationText));
                OnPropertyChanged(nameof(IsLive));
            }
        }
    }

    /// <summary>A station on air is reported as endless (about 29,000 years); here that is "no length", which is zero.</summary>
    internal static TimeSpan Finite(TimeSpan duration) =>
        duration < TimeSpan.Zero || duration > TimeSpan.FromDays(365) ? TimeSpan.Zero : duration;

    public string DurationText => _duration > TimeSpan.Zero ? TimeFormat.Short(_duration) : IsLive ? "LIVE" : "";

    /// <summary>Maintained by <see cref="Playlist"/>.</summary>
    public bool IsCurrent
    {
        get => _isCurrent;
        internal set => Set(ref _isCurrent, value);
    }

    /// <summary>Maintained by <see cref="PlaylistLibrary"/>.</summary>
    public bool IsFavorite
    {
        get => _isFavorite;
        internal set => Set(ref _isFavorite, value);
    }

    /// <summary>For another entry with the same path: takes over what is already known, instead of reading the file again.</summary>
    public void TakeTagsFrom(Track other)
    {
        if (!ReferenceEquals(this, other) && !MetadataLoaded)
        {
            (Title, Artist, Album, Duration, Failed, MetadataLoaded) = (other.Title, other.Artist, other.Album, other.Duration, other.Failed, other.MetadataLoaded);
        }
    }

    /// <summary>Set when the file could not be opened or decoded.</summary>
    public bool Failed
    {
        get => _failed;
        set => Set(ref _failed, value);
    }

    /// <summary>True when every word of the query occurs in the title, artist, album or file name.</summary>
    public bool Matches(string query) => query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).All(word =>
        Contains(_title, word) || Contains(_artist, word) || Contains(_album, word)
        || Contains(System.IO.Path.GetFileName(Path), word));

    private static bool Contains(string text, string word) => text.Contains(word, StringComparison.CurrentCultureIgnoreCase);

    public event PropertyChangedEventHandler? PropertyChanged;

    private static string FallbackTitle(string path)
    {
        if (WebMedia.IsWeb(path))
        {
            return WebMedia.FallbackTitle(path);
        }

        var name = System.IO.Path.GetFileNameWithoutExtension(path);
        return string.IsNullOrEmpty(name) ? path : name;
    }

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(name);
        return true;
    }

    private void OnPropertyChanged(string? name) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public static class TimeFormat
{
    /// <summary>"3:07", or "1:02:03" from one hour up. Negative values show as zero.</summary>
    public static string Short(TimeSpan t)
    {
        if (t < TimeSpan.Zero)
        {
            t = TimeSpan.Zero;
        }

        var total = (long)t.TotalSeconds;
        var h = total / 3600;
        var m = total % 3600 / 60;
        var s = total % 60;
        return h > 0 ? $"{h}:{m:00}:{s:00}" : $"{m}:{s:00}";
    }
}
