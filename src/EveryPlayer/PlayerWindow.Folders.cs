using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using EveryPlayer.Core;

namespace EveryPlayer;

/// <summary>What a line of the folder tree shows.</summary>
internal sealed class FolderRow(Place place, int depth) : INotifyPropertyChanged
{
    private bool _isExpanded;
    private bool _isPlaying;

    public Place Place { get; } = place;
    public int Depth { get; } = depth;
    public Thickness Indent => new(Depth * 12, 0, 0, 0);
    public bool HasFolders => Place.HasFolders;
    public string Chevron => IsExpanded ? "\uE70D" : "\uE76C";
    public string Tip => Place.Path;

    public string Icon => Place.Kind switch
    {
        PlaceKind.Music => "\uE8D6",
        PlaceKind.Videos => "\uE714",
        PlaceKind.Downloads => "\uE896",
        PlaceKind.Desktop => "\uE7F4",
        PlaceKind.Drive => "\uEDA2",
        _ => "\uE8B7",
    };

    public string Name => S.PlaceName(Place);

    /// <summary>What a track calls it, for the list where both are.</summary>
    public string DisplayTitle => Name;

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            _isExpanded = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
        }
    }

    /// <summary>The music comes from here.</summary>
    public bool IsPlaying
    {
        get => _isPlaying;
        set
        {
            if (_isPlaying != value)
            {
                _isPlaying = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsPlaying)));
            }
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public void Retranslate() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
}

/// <summary>
/// The folder tab: the folders of this PC, whatever is in the playlists. As in Explorer there is a tree on the left and on
/// the right what is in the chosen folder, first the folders and then the music. A narrow window has only the right part;
/// it is enough to get everywhere. Playing goes on within the folder.
/// </summary>
public sealed partial class PlayerWindow
{
    private readonly ObservableCollection<FolderRow> _folders = [];
    private IReadOnlyList<Place> _places = [];
    private bool _fillingFolders;
    private NamedList? _filesOf;
    private string? _lastFolder;
    private ContextMenu _trackMenu = null!;
    private ContextMenu _folderMenu = null!;

    private bool TreeFits => FolderPanel.ActualWidth >= SideBySideFrom;

    private void InitFolders()
    {
        FolderList.ItemsSource = _folders;
        FileList.ContextMenuOpening += (_, e) => e.Handled = FileList.SelectedItem is null;
        FolderPanel.SizeChanged += (_, _) => ArrangeFolders();
        _app.FolderChanged += OnFolderChanged;
        FillFiles();
    }

    private void CreateMenus()
    {
        TrackList.ContextMenu = CreateTrackMenu();
        ListsList.ContextMenu = CreateListMenu();
        _trackMenu = CreateTrackMenu();
        _folderMenu = CreateFolderMenu();
        FileList.ContextMenu = FileList.SelectedItem is FolderRow ? _folderMenu : _trackMenu;
    }

    /// <summary>Reads where the tree begins; again each time the tab is opened, because drives come and go.</summary>
    internal async Task LoadPlacesAsync()
    {
        try
        {
            var places = await App.ReadDiskAsync(_app.Places);
            if (!places.Select(p => p.Path).SequenceEqual(_places.Select(p => p.Path)))
            {
                _places = places;
                _fillingFolders = true;
                _folders.Clear();
                foreach (var place in places)
                {
                    _folders.Add(new FolderRow(place, 0));
                }

                _fillingFolders = false;
                if (_app.Folder is null)
                {
                    FillFiles();
                }
            }

            await RevealAsync();
        }
        catch (Exception e)
        {
            Log.Error("read folders", e);
        }
    }

    private async void OnFolderChanged()
    {
        try
        {
            var from = _lastFolder;
            _lastFolder = _app.Folder?.Path;
            FileSearch.Clear();
            var hadFocus = FileList.IsKeyboardFocusWithin;
            FillFiles();

            // After going up, the folder one came from is chosen; so it is easy to go to the next one.
            var last = from is null ? null : FileList.Items.OfType<FolderRow>().FirstOrDefault(r => FolderBrowser.IsSame(r.Place.Path, from));
            if ((last ?? (hadFocus && FileList.Items.Count > 0 ? FileList.Items[0] : null)) is { } item)
            {
                FileList.SelectedItem = item;
                FileList.ScrollIntoView(item);
                if (hadFocus)
                {
                    FileList.UpdateLayout();
                    (FileList.ItemContainerGenerator.ContainerFromItem(item) as ListBoxItem)?.Focus();
                }
            }

            QueueSummary();
            await RevealAsync();
        }
        catch (Exception e)
        {
            Log.Error("show folder", e);
        }
    }

    /// <summary>Fills the right part: the folders, then the music.</summary>
    private void FillFiles()
    {
        var folder = _app.Folder;
        var query = FileSearch.Text.Trim();
        List<object> items =
        [
            .. (folder is null ? _places : _app.FolderInside).Select(p => new FolderRow(p, 0))
                .Where(r => r.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)),
            .. folder?.Items.Tracks.Where(t => query.Length == 0 || t.Matches(query)) ?? [],
        ];
        FileList.ItemsSource = items;
        if (!ReferenceEquals(_filesOf, folder))
        {
            _filesOf = folder;
            if (items.Count > 0)
            {
                FileList.ScrollIntoView(items[0]);
            }
        }

        FilesHint.Text = query.Length > 0 ? S.NoMatches : S.NoMusicHere;
        FilesHint.Visibility = items.Count == 0 && (folder is not null || query.Length > 0) ? Visibility.Visible : Visibility.Collapsed;
        var known = folder is null ? null : _places.FirstOrDefault(p => FolderBrowser.IsSame(p.Path, folder.Path!));
        FolderName.Text = folder is null ? S.ThisPc : known is null ? folder.Name : S.PlaceName(known);
        FolderName.ToolTip = folder?.Path;
        UpButton.IsEnabled = AddHereButton.IsEnabled = folder is not null;
        SelectShownFolder();
    }

    private async Task RevealAsync()
    {
        if (FolderPane.Visibility != Visibility.Visible)
        {
            return; // done when there is room for it
        }

        if (_app.Folder?.Path is not { } path || _folders.Any(r => FolderBrowser.IsSame(r.Place.Path, path)))
        {
            SelectShownFolder();
            return;
        }

        // The closest place the folder is in, then down from there.
        var row = _folders.Where(r => FolderBrowser.IsWithin(path, r.Place.Path)).MaxBy(r => r.Place.Path.Length);
        while (row is not null && !FolderBrowser.IsSame(row.Place.Path, path))
        {
            await ExpandAsync(row);
            var index = _folders.IndexOf(row);
            row = _folders.Skip(index + 1).TakeWhile(r => r.Depth > row.Depth).FirstOrDefault(r => FolderBrowser.IsWithin(path, r.Place.Path));
        }

        SelectShownFolder();
        if (FolderList.SelectedItem is { } selected)
        {
            FolderList.ScrollIntoView(selected);
        }
    }

    private async Task ExpandAsync(FolderRow row)
    {
        if (row.IsExpanded || !row.HasFolders)
        {
            return;
        }

        row.IsExpanded = true;
        var inside = await App.ReadDiskAsync(() => FolderBrowser.Inside(row.Place.Path));
        var index = _folders.IndexOf(row);
        if (index < 0 || !row.IsExpanded || (index + 1 < _folders.Count && _folders[index + 1].Depth > row.Depth))
        {
            return; // closed, or opened twice, in the meantime
        }

        foreach (var place in inside)
        {
            _folders.Insert(++index, new FolderRow(place, row.Depth + 1));
        }

        SelectShownFolder();
    }

    private void Collapse(FolderRow row)
    {
        row.IsExpanded = false;
        _fillingFolders = true; // the chosen folder may be among those that go; it stays the one that is shown
        var index = _folders.IndexOf(row) + 1;
        while (index < _folders.Count && _folders[index].Depth > row.Depth)
        {
            _folders.RemoveAt(index);
        }

        _fillingFolders = false;
    }

    private void SelectShownFolder()
    {
        _fillingFolders = true;
        var path = _app.Folder?.Path;
        if (path is null)
        {
            FolderList.SelectedItem = null;
        }
        else if (FolderList.SelectedItem is not FolderRow chosen || !FolderBrowser.IsSame(chosen.Place.Path, path))
        {
            FolderList.SelectedItem = _folders.FirstOrDefault(r => FolderBrowser.IsSame(r.Place.Path, path));
        }

        var playing = Player.Current is null ? null : _app.Library.Of(Player.Playlist)?.Path;
        foreach (var row in _folders.Concat(FileList.Items.OfType<FolderRow>()))
        {
            row.IsPlaying = playing is not null && FolderBrowser.IsSame(row.Place.Path, playing);
        }

        _fillingFolders = false;
    }

    private void ArrangeFolders()
    {
        var before = FolderPane.Visibility;
        FolderPane.Visibility = TreeFits ? Visibility.Visible : Visibility.Collapsed;
        FolderColumn.Width = TreeFits ? new GridLength(Math.Clamp(FolderPanel.ActualWidth * 0.38, 170, 300)) : new GridLength(0);
        if (TreeFits && before != Visibility.Visible)
        {
            _ = LoadPlacesAsync(); // it has not followed while it was hidden
        }
    }

    private void Folder_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_fillingFolders && FolderList.SelectedItem is FolderRow row)
        {
            _ = _app.ShowFolderAsync(row.Place.Path);
        }
    }

    /// <summary>A click on a folder also opens it in the tree.</summary>
    private void Folder_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (ItemAt(e) is FolderRow row)
        {
            _ = ExpandAsync(row);
        }
    }

    private void Folder_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && ItemAt(e) is FolderRow row && _app.Folder?.Path is { } path && FolderBrowser.IsSame(path, row.Place.Path))
        {
            PlayFirst();
        }
    }

    /// <summary>What is under the mouse, unless it is on a button there.</summary>
    private static object? ItemAt(MouseButtonEventArgs e)
    {
        for (var at = e.OriginalSource as DependencyObject; at is Visual and not ListBox; at = VisualTreeHelper.GetParent(at))
        {
            if (at is Button)
            {
                return null;
            }

            if (at is ListBoxItem row)
            {
                return row.DataContext;
            }
        }

        return null;
    }

    private void Chevron_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: FolderRow row })
        {
            Toggle(row);
        }
    }

    internal void Toggle(FolderRow row)
    {
        if (row.IsExpanded)
        {
            Collapse(row);
        }
        else
        {
            _ = ExpandAsync(row);
        }
    }

    // ---- the right part -------------------------------------------------------------------------------

    private void Files_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        FileList.ContextMenu = FileList.SelectedItem is FolderRow ? _folderMenu : _trackMenu;

    private void Files_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && ItemAt(e) is { } item)
        {
            OpenItem(item);
        }
    }

    /// <summary>Goes into a folder or plays a track.</summary>
    internal void OpenItem(object item)
    {
        if (item is FolderRow row)
        {
            _ = _app.ShowFolderAsync(row.Place.Path);
        }
        else if (item is Track track)
        {
            PlayShown(track);
        }
    }

    private void Up_Click(object sender, RoutedEventArgs e) => FolderUp();

    /// <summary>To the folder around this one; from a drive to the list of all places.</summary>
    private void FolderUp()
    {
        if (_app.Folder?.Path is { } path)
        {
            _ = _app.ShowFolderAsync(System.IO.Path.GetDirectoryName(System.IO.Path.TrimEndingDirectorySeparator(path)));
        }
    }

    private void AddHere_Click(object sender, RoutedEventArgs e)
    {
        if (_app.Folder?.Path is { } path)
        {
            _app.AddPaths([path], AddMode.Append);
        }
    }

    private void FileSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        FileSearchHint.Visibility = FileSearch.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        FileSearchClear.Visibility = FileSearch.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        FillFiles();
    }

    private void FileSearchClear_Click(object sender, RoutedEventArgs e)
    {
        FileSearch.Clear();
        FileSearch.Focus();
    }

    private ContextMenu CreateFolderMenu()
    {
        return new ContextMenu
        {
            Items =
            {
                Item(S.OpenFolder, OpenItem),
                Item(S.AddToPlaylist, _ => _app.AddPaths(FileList.SelectedItems.OfType<FolderRow>().Select(r => r.Place.Path).ToList(), AddMode.Append)),
                new Separator(),
                Item(S.ShowInExplorer, row => System.Diagnostics.Process.Start("explorer.exe", $"\"{row.Place.Path}\"")?.Dispose()),
            },
        };

        MenuItem Item(string header, Action<FolderRow> action)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) =>
            {
                try
                {
                    if (FileList.SelectedItem is FolderRow row)
                    {
                        action(row);
                    }
                }
                catch (Exception e)
                {
                    Log.Error("folder menu: " + header, e);
                }
            };
            return item;
        }
    }

    /// <summary>Keys while the tree has the focus. Up and down are its own.</summary>
    private bool OnFolderKey(Key key)
    {
        var row = FolderList.SelectedItem as FolderRow;
        switch (key)
        {
            case Key.Right when row is { IsExpanded: false, HasFolders: true }:
                _ = ExpandAsync(row);
                return true;
            case Key.Left when row is { IsExpanded: true }:
                Collapse(row);
                return true;
            case Key.Left or Key.Right:
                return true;
            default:
                return OnSideKey(key);
        }
    }
}
