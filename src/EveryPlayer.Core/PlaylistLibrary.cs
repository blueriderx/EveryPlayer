using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace EveryPlayer.Core;

public enum ListKind
{
    /// <summary>The one that is always there and that files are added to at first.</summary>
    Main,

    Favorites,

    Custom,

    /// <summary>What is in a folder of this PC. Not one of the playlists, and not saved.</summary>
    Folder,
}

/// <summary>A playlist with a name. The first two get theirs from the window, in the user's language.</summary>
public sealed class NamedList(ListKind kind, string name, Playlist items) : INotifyPropertyChanged
{
    private string _name = name;

    public ListKind Kind { get; } = kind;

    public Playlist Items { get; } = items;

    /// <summary>The folder, for that kind.</summary>
    public string? Path { get; init; }

    public string Name
    {
        get => _name;
        internal set
        {
            _name = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>
/// All playlists: the main one, the favourites and those the user has made. A track is in a list by its path; each list
/// has its own <see cref="Track"/> for it. The heart of a track means that its path is among the favourites.
/// </summary>
public sealed class PlaylistLibrary
{
    private readonly HashSet<string> _favorites = new(StringComparer.OrdinalIgnoreCase);

    public PlaylistLibrary(Playlist main)
    {
        Main = Add(new NamedList(ListKind.Main, "", main));
        Favorites = Add(new NamedList(ListKind.Favorites, "", new Playlist()));
    }

    public ObservableCollection<NamedList> All { get; } = [];

    public NamedList Main { get; }

    public NamedList Favorites { get; }

    /// <summary>Anything worth saving has changed, in any of the lists.</summary>
    public event Action? Changed;

    private readonly List<NamedList> _folders = [];

    /// <summary>The playlists and the folders that are shown or played.</summary>
    public IEnumerable<NamedList> Everything => All.Concat(_folders);

    /// <summary>
    /// The music in a folder as a list. One that is still in use is brought up to date instead of made anew.
    /// </summary>
    /// <param name="inUse">The folders that are shown or played; the others are forgotten.</param>
    public NamedList OpenFolder(string path, IReadOnlyList<string> files, params NamedList?[] inUse)
    {
        _folders.RemoveAll(l => !inUse.Contains(l));
        if (_folders.Find(l => FolderBrowser.IsSame(l.Path!, path)) is { } open)
        {
            var there = files.ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var gone in open.Items.Tracks.Where(t => !t.IsCurrent && !there.Contains(t.Path)).ToList())
            {
                open.Items.Remove(gone);
            }

            open.Items.Add(files);
            return open;
        }

        var list = new NamedList(ListKind.Folder, FolderBrowser.NameOf(path), new Playlist()) { Path = path };
        list.Items.Add(files);
        foreach (var track in list.Items.Tracks)
        {
            if (Everywhere(track.Path).FirstOrDefault(t => t.MetadataLoaded) is { } known)
            {
                track.TakeTagsFrom(known);
            }
        }

        _folders.Add(list);
        return Wire(list);
    }

    public NamedList? Of(Playlist items) => Everything.FirstOrDefault(l => ReferenceEquals(l.Items, items));

    /// <summary>A new, empty list. A name that is taken gets a number.</summary>
    public NamedList Create(string name)
    {
        var list = Add(new NamedList(ListKind.Custom, Unused(name, null), new Playlist()));
        Changed?.Invoke();
        return list;
    }

    public void Rename(NamedList list, string name)
    {
        name = name.Trim();
        if (list.Kind == ListKind.Custom && name.Length > 0 && name != list.Name)
        {
            list.Name = Unused(name, list);
            Changed?.Invoke();
        }
    }

    /// <summary>Only lists of the user can be deleted. The files stay where they are.</summary>
    public bool Delete(NamedList list)
    {
        if (list.Kind != ListKind.Custom || !All.Remove(list))
        {
            return false;
        }

        Changed?.Invoke();
        return true;
    }

    /// <summary>Puts tracks into another list, with all that is known about them. Returns how many are new there.</summary>
    public int CopyTo(NamedList list, IEnumerable<Track> tracks)
    {
        var sources = tracks.DistinctBy(t => t.Path, StringComparer.OrdinalIgnoreCase).ToList();
        var before = list.Items.Tracks.Count;
        foreach (var (source, copy) in sources.Zip(list.Items.Add(sources.Select(t => t.Path))))
        {
            copy.TakeTagsFrom(source);
        }

        return list.Items.Tracks.Count - before;
    }

    public void SetFavorite(IReadOnlyCollection<Track> tracks, bool favorite)
    {
        if (favorite)
        {
            CopyTo(Favorites, tracks);
            return;
        }

        var paths = tracks.Select(t => t.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var track in Favorites.Items.Tracks.Where(t => paths.Contains(t.Path)).ToList())
        {
            Favorites.Items.Remove(track);
        }
    }

    /// <summary>Every entry for a file, in whichever list.</summary>
    public IEnumerable<Track> Everywhere(string path) =>
        Everything.SelectMany(l => l.Items.Tracks).Where(t => t.Path.Equals(path, StringComparison.OrdinalIgnoreCase));

    private NamedList Add(NamedList list)
    {
        All.Add(list);
        return Wire(list);
    }

    private NamedList Wire(NamedList list)
    {
        list.Items.Changed += (_, _) => Changed?.Invoke();
        list.Items.Tracks.CollectionChanged += (_, e) =>
        {
            if (list.Kind == ListKind.Favorites)
            {
                _favorites.Clear();
                _favorites.UnionWith(list.Items.Tracks.Select(t => t.Path));
                foreach (var track in Everything.SelectMany(l => l.Items.Tracks))
                {
                    track.IsFavorite = _favorites.Contains(track.Path);
                }
            }
            else if (e.Action == NotifyCollectionChangedAction.Add)
            {
                foreach (Track track in e.NewItems!)
                {
                    track.IsFavorite = _favorites.Contains(track.Path);
                }
            }
        };
        foreach (var track in list.Items.Tracks)
        {
            track.IsFavorite = _favorites.Contains(track.Path);
        }

        return list;
    }

    private string Unused(string name, NamedList? except)
    {
        var result = name;
        for (var i = 2; All.Any(l => l != except && l.Name.Equals(result, StringComparison.CurrentCultureIgnoreCase)); i++)
        {
            result = $"{name} {i}";
        }

        return result;
    }
}
