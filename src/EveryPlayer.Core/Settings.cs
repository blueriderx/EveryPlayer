using System.Text.Json;
using System.Text.Json.Serialization;

namespace EveryPlayer.Core;

public sealed class SavedTrack
{
    public string Path { get; set; } = "";
    public string? Title { get; set; }
    public string? Artist { get; set; }
    public string? Album { get; set; }
    public double DurationSeconds { get; set; }
    public bool MetadataLoaded { get; set; }

    /// <summary>In LUFS, when it has been measured.</summary>
    public double? Loudness { get; set; }
}

/// <summary>A playlist the user has made.</summary>
public sealed class SavedList
{
    public string Name { get; set; } = "";
    public List<SavedTrack> Tracks { get; set; } = [];
}

/// <summary>What is shown in the place of the cover.</summary>
public enum CoverEffect
{
    Cover,
    Bars,
    Led,
    Wave,
    Ring,
}

/// <summary>The place of a window that is not maximised, in device-independent pixels.</summary>
public sealed class SavedWindow
{
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public bool Maximized { get; set; }
}

/// <summary>What the player is displayed in.</summary>
public enum Language
{
    /// <summary>Like Windows.</summary>
    Auto,
    Korean,
    English,
}

public sealed class AppSettings
{
    public const double MinBarWidth = 160;
    public const double MaxBarWidth = 800;

    public double Volume { get; set; } = 0.7;
    public bool Muted { get; set; }
    public bool Shuffle { get; set; }
    public RepeatMode Repeat { get; set; }

    public List<SavedTrack> Tracks { get; set; } = [];

    public List<SavedTrack> Favorites { get; set; } = [];

    public List<SavedList> Lists { get; set; } = [];

    /// <summary>Which list is played and which is shown: 0 the main one, 1 the favourites, then the user's own.</summary>
    public int PlayingList { get; set; }

    public int ShownList { get; set; }

    /// <summary>The folder of this PC that is open in the folder tab, and the one that is played.</summary>
    public string? ShownFolder { get; set; }

    public string? PlayingFolder { get; set; }

    /// <summary>The current track, when it is played from a folder.</summary>
    public string? PlayingFile { get; set; }

    /// <summary>In the list that is played.</summary>
    public int CurrentIndex { get; set; } = -1;
    public double PositionSeconds { get; set; }

    /// <summary>Show the mini player on the taskbar (the tray icon is always there).</summary>
    public bool BarVisible { get; set; } = true;

    /// <summary>Width of the mini player, in device-independent pixels.</summary>
    public double BarWidth { get; set; } = 300;

    /// <summary>The small form of the taskbar player, half as wide.</summary>
    public bool BarCompact { get; set; }

    /// <summary>A title that is too long for the bar moves, so that all of it can be read.</summary>
    public bool BarFlowingTitle { get; set; } = true;

    /// <summary>The width it has right now. Below the minimum the three buttons would no longer fit beside the cover.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public double ShownBarWidth => BarCompact ? Math.Max(140, BarWidth / 2) : BarWidth;

    /// <summary>
    /// Gap between the mini player's right edge and the notification area, in device-independent pixels.
    /// Null means "right next to it". Stored as a gap so the position survives resolution changes.
    /// </summary>
    public double? BarOffset { get; set; }

    /// <summary>The player takes on the colours of the cover instead of the Windows accent colour.</summary>
    public bool CoverColors { get; set; } = true;

    /// <summary>Where the player window was last time, and how large. Null until it has been open.</summary>
    public SavedWindow? Window { get; set; }

    public CoverEffect CoverEffect { get; set; }

    /// <summary>What moves behind the titles while the cover is a picture. Cover stands for nothing.</summary>
    public CoverEffect TitleEffect { get; set; } = CoverEffect.Bars;

    /// <summary>Leave out the silence at the beginning and the end of the tracks.</summary>
    public bool SkipSilence { get; set; }

    /// <summary>File names instead of titles.</summary>
    public bool ShowFileNames { get; set; }

    /// <summary>Play all files equally loud.</summary>
    public bool Levelling { get; set; }

    /// <summary>Seconds in which one track blends into the next; 0 for not at all.</summary>
    public double CrossfadeSeconds { get; set; }

    public const double MaxCrossfade = 12;

    public bool EqualizerOn { get; set; }

    /// <summary>Ten gains in decibels, from the lowest band to the highest.</summary>
    public double[]? EqualizerGains { get; set; }

    /// <summary>The names of the playlists are shown beside the tracks when there is room.</summary>
    public bool ShowLists { get; set; } = true;

    /// <summary>The folders of this PC are open instead of the playlists.</summary>
    public bool ShowFolderTab { get; set; }

    /// <summary>The playlist window shows the lyrics instead of the track list.</summary>
    public bool ShowLyrics { get; set; }

    public Language Language { get; set; }

    /// <summary>
    /// File types and the Explorer right-click entries. Null until the user decides: on for an installed copy,
    /// off for the portable one, which should not leave traces in Windows unasked.
    /// </summary>
    public bool? ExplorerIntegration { get; set; }

    public AppSettings Sanitized()
    {
        Volume = double.IsFinite(Volume) ? Math.Clamp(Volume, 0, 1) : 0.7;
        BarWidth = double.IsFinite(BarWidth) ? Math.Clamp(BarWidth, MinBarWidth, MaxBarWidth) : 300;
        if (BarOffset is { } o && (!double.IsFinite(o) || o < 0))
        {
            BarOffset = null;
        }

        EqualizerGains = EqualizerGains is null ? null : Equalizer.Clean(EqualizerGains);
        Language = Enum.IsDefined(Language) ? Language : Language.Auto;
        TitleEffect = TitleEffect is CoverEffect.Cover or CoverEffect.Led or CoverEffect.Wave ? TitleEffect : CoverEffect.Bars;
        CoverEffect = Enum.IsDefined(CoverEffect) ? CoverEffect : CoverEffect.Cover;
        if (Window is { } w && (!double.IsFinite(w.Left + w.Top + w.Width + w.Height) || w.Width <= 0 || w.Height <= 0))
        {
            Window = null;
        }

        if (!double.IsFinite(PositionSeconds) || PositionSeconds < 0)
        {
            PositionSeconds = 0;
        }

        if (!Enum.IsDefined(Repeat))
        {
            Repeat = RepeatMode.Off;
        }

        CrossfadeSeconds = double.IsFinite(CrossfadeSeconds) ? Math.Clamp(CrossfadeSeconds, 0, MaxCrossfade) : 0;
        Lists = [.. (Lists ?? []).Where(l => l is not null && !string.IsNullOrWhiteSpace(l.Name))];
        Tracks = Usable(Tracks);
        Favorites = Usable(Favorites);
        foreach (var list in Lists)
        {
            list.Tracks = Usable(list.Tracks);
        }

        var count = Lists.Count + 2;
        PlayingList = PlayingList >= 0 && PlayingList < count ? PlayingList : 0;
        ShownList = ShownList >= 0 && ShownList < count ? ShownList : 0;
        var playing = PlayingList switch { 0 => Tracks, 1 => Favorites, var n => Lists[n - 2].Tracks };
        if (CurrentIndex < -1 || CurrentIndex >= playing.Count)
        {
            CurrentIndex = playing.Count > 0 ? 0 : -1;
        }

        return this;

        static List<SavedTrack> Usable(List<SavedTrack>? tracks) => [.. (tracks ?? []).Where(t => !string.IsNullOrWhiteSpace(t?.Path))];
    }
}

/// <summary>Loads and saves <see cref="AppSettings"/> as JSON. A damaged file never stops the app from starting.</summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly object _writeLock = new();

    public SettingsStore(string directory)
    {
        Directory = directory;
        FilePath = Path.Combine(directory, "settings.json");
    }

    public string Directory { get; }

    public string FilePath { get; }

    /// <summary>The installer puts this file next to the executable; the portable build does not have it.</summary>
    public const string InstalledMarker = "installed.marker";

    /// <summary>
    /// Installed copies keep their data in the per-user folder, so upgrades and uninstalls never touch it.
    /// Otherwise portable when possible: next to the executable if that folder is writable.
    /// </summary>
    public static string ResolveDirectory(string appDirectory, string perUserDirectory)
    {
        if (File.Exists(Path.Combine(appDirectory, InstalledMarker)))
        {
            return perUserDirectory;
        }

        try
        {
            var probe = Path.Combine(appDirectory, $".write-test-{Guid.NewGuid():N}");
            File.WriteAllBytes(probe, []);
            File.Delete(probe);
            return appDirectory;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return perUserDirectory;
        }
    }

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                return new AppSettings();
            }

            var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Json);
            return (settings ?? new AppSettings()).Sanitized();
        }
        catch (JsonException)
        {
            // Keep the damaged file for inspection and start fresh.
            try
            {
                File.Move(FilePath, FilePath + ".bad", overwrite: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }

            return new AppSettings();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new AppSettings();
        }
    }

    public static string Serialize(AppSettings settings) => JsonSerializer.Serialize(settings, Json);

    public void Save(AppSettings settings) => SaveText(Serialize(settings));

    /// <summary>Writes to a temporary file and swaps it in, so a crash mid-write cannot truncate the settings.</summary>
    public void SaveText(string json)
    {
        lock (_writeLock)
        {
            System.IO.Directory.CreateDirectory(Directory);
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, FilePath, overwrite: true);
        }
    }
}
