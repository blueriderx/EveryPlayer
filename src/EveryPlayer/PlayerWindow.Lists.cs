using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using EveryPlayer.Core;

namespace EveryPlayer;

/// <summary>What a line of the list of playlists shows.</summary>
internal sealed class ListRow(NamedList list) : INotifyPropertyChanged
{
    private bool _isEditing;

    public NamedList List { get; } = list;
    public string Icon => List.Kind switch { ListKind.Main => "\uE8D6", ListKind.Favorites => "\uEB52", _ => "\uE90B" };
    public string Name => S.ListName(List);
    public string Count => List.Items.Tracks.Count.ToString(System.Globalization.CultureInfo.CurrentCulture);
    public string Tip => List.Kind == ListKind.Custom ? $"{Name}\n{S.ListHelp}" : Name;

    /// <summary>The music comes from here.</summary>
    public bool IsPlaying { get; private set; }

    public bool IsEditing
    {
        get => _isEditing;
        set
        {
            _isEditing = value;
            Raise(nameof(IsEditing));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public void Refresh(bool isPlaying)
    {
        IsPlaying = isPlaying;
        Raise(null);
    }

    private void Raise(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>
/// The playlists. One of them is shown, and that may be another one than the music comes from: looking
/// around does not disturb it. Playing a track makes its list the one that goes on.
/// </summary>
public sealed partial class PlayerWindow
{
    private ListCollectionView _view = null!;
    private Playlist? _attached;
    private bool _fillingLists;

    private Playlist Shown => _app.Shown.Items;

    /// <summary>The list on screen: that of the folder tab or that of the playlists.</summary>
    private ListBox ActiveList => _page == PlayerPage.Folders ? FileList : TrackList;

    private Playlist ActiveItems => _page == PlayerPage.Folders ? _app.Folder?.Items ?? NoTracks : Shown;

    private static readonly Playlist NoTracks = new();

    private void InitLists()
    {
        ListPanel.SizeChanged += (_, _) => ArrangeLists();
        ListsList.ContextMenuOpening += (_, e) => e.Handled = ListsList.SelectedItem is null;
        _app.Library.All.CollectionChanged += (_, _) => UpdateLists();
        _app.Library.Changed += QueueSummary;
        AttachList();
    }

    /// <summary>Connects the track list with the playlist that is to be shown.</summary>
    internal void AttachList()
    {
        if (ReferenceEquals(_attached, Shown))
        {
            UpdateLists();
            return;
        }

        if (_attached is not null)
        {
            _attached.Tracks.CollectionChanged -= OnTracksChanged;
        }

        _attached = Shown;
        _attached.Tracks.CollectionChanged += OnTracksChanged;

        // A view of its own: the shared default view would carry the search filter to everything else bound to the list.
        _view = new ListCollectionView(_attached.Tracks);
        TrackList.ItemsSource = _view;
        ApplyFilter();
        UpdateLists();
        UpdateSummary();
        if (_attached.Current is { } current)
        {
            TrackList.ScrollIntoView(current);
        }
    }

    private void OnTracksChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        QueueSummary();
    }

    private void UpdateLists()
    {
        _fillingLists = true;
        var rows = (ListsList.ItemsSource as List<ListRow>) ?? [];
        if (!rows.Select(r => r.List).SequenceEqual(_app.Library.All))
        {
            rows = [.. _app.Library.All.Select(l => rows.Find(r => r.List == l) ?? new ListRow(l))];
            ListsList.ItemsSource = rows;
        }

        foreach (var row in rows)
        {
            row.Refresh(ReferenceEquals(row.List.Items, Player.Playlist) && Player.Current is not null);
        }

        ListsList.SelectedIndex = rows.FindIndex(r => r.List == _app.Shown);
        _fillingLists = false;
        SelectShownFolder();
    }

    /// <summary>Plays a track of the list on screen; the music then goes on in that list.</summary>
    private void PlayShown(Track track) => Player.Play(track, ActiveItems);

    private void PlayNext(List<Track> tracks)
    {
        foreach (var queued in Player.PlayNext(tracks.Select(t => t.Path).ToList()))
        {
            if (tracks.Find(t => t.Path.Equals(queued.Path, StringComparison.OrdinalIgnoreCase)) is { } source)
            {
                queued.TakeTagsFrom(source);
            }
        }
    }

    private void Lists_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_fillingLists && ListsList.SelectedItem is ListRow row)
        {
            _app.ShowList(row.List);
        }
    }

    private void Lists_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(ListsList, source) is ListBoxItem { DataContext: ListRow { IsEditing: false } })
        {
            CloseLists();
        }
    }

    private void Lists_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && e.OriginalSource is DependencyObject source
            && ItemsControl.ContainerFromElement(ListsList, source) is ListBoxItem { DataContext: ListRow { IsEditing: false } })
        {
            PlayFirst();
        }
    }

    private void NewList_Click(object sender, RoutedEventArgs e) => EditName(_app.Library.Create(S.NewList));

    /// <summary>Lets the user type the name right in the list.</summary>
    private void EditName(NamedList list)
    {
        _app.ShowList(list);
        ShowPage(PlayerPage.Tracks);
        if (!ListsFit)
        {
            _listsOpen = true;
        }
        else if (!_app.Settings.ShowLists)
        {
            _app.SetShowLists(true);
        }

        ArrangeLists();
        if (ListsList.Items.Cast<ListRow>().FirstOrDefault(r => r.List == list) is { List.Kind: ListKind.Custom } row)
        {
            ListsList.ScrollIntoView(row);
            row.IsEditing = true;
        }
    }

    private void ListName_VisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is TextBox { IsVisible: true, DataContext: ListRow row } box)
        {
            box.Text = row.Name;
            Dispatcher.BeginInvoke(() =>
            {
                box.Focus();
                box.SelectAll();
            }, System.Windows.Threading.DispatcherPriority.Input);
        }
    }

    private void ListName_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Escape && sender is TextBox { DataContext: ListRow row } box)
        {
            e.Handled = true;
            if (e.Key == Key.Escape)
            {
                box.Text = row.Name;
            }

            EndEdit(box, row);
            ListsList.Focus();
        }
    }

    private void ListName_LostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox { DataContext: ListRow row } box)
        {
            EndEdit(box, row);
        }
    }

    private void EndEdit(TextBox box, ListRow row)
    {
        if (row.IsEditing)
        {
            row.IsEditing = false;
            _app.Library.Rename(row.List, box.Text);
        }
    }

    /// <summary>Keys while the list of playlists has the focus. The arrows are its own.</summary>
    private bool OnListsKey(Key key)
    {
        switch (key)
        {
            case Key.F2 when _app.Shown.Kind == ListKind.Custom:
                EditName(_app.Shown);
                return true;
            case Key.Delete:
                DeleteList(_app.Shown);
                return true;
            default:
                return OnSideKey(key);
        }
    }

    private void DeleteList(NamedList list)
    {
        if (list.Kind == ListKind.Custom && (list.Items.Tracks.Count == 0
            || MessageBox.Show(this, S.DeleteListAsk(list.Name), S.AppName, MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK))
        {
            _app.DeleteList(list);
        }
    }

    private ContextMenu CreateListMenu()
    {
        var play = new MenuItem { Header = S.Play };
        var rename = new MenuItem { Header = S.Rename };
        var delete = new MenuItem { Header = S.DeleteList };
        play.Click += (_, _) => PlayFirst();
        rename.Click += (_, _) => EditName(_app.Shown);
        delete.Click += (_, _) => DeleteList(_app.Shown);
        var menu = new ContextMenu { Items = { play, rename, delete } };
        menu.Opened += (_, _) =>
        {
            play.IsEnabled = Shown.Tracks.Count > 0;
            rename.IsEnabled = delete.IsEnabled = _app.Shown.Kind == ListKind.Custom;
        };
        return menu;
    }

    /// <summary>The part of the track menu that puts the selection into other lists.</summary>
    private void FillAddTo(MenuItem addTo)
    {
        addTo.Items.Clear();
        foreach (var list in _app.Library.All.Where(l => _page == PlayerPage.Folders || l != _app.Shown))
        {
            // Text rather than a string: an underscore in a name is not an access key.
            var item = new MenuItem { Header = new TextBlock { Text = S.ListName(list) } };
            item.Click += (_, _) => _app.Library.CopyTo(list, Selected());
            addTo.Items.Add(item);
        }

        addTo.Items.Add(new Separator());
        var create = new MenuItem { Header = S.NewList + "…" };
        create.Click += (_, _) =>
        {
            var tracks = Selected();
            var list = _app.Library.Create(S.NewList);
            _app.Library.CopyTo(list, tracks);
            EditName(list);
        };
        addTo.Items.Add(create);
    }

    // ---- the names of the playlists, beside the tracks or in their place ----------------------------------

    private const double SideBySideFrom = 470; // width of the card from which two parts fit side by side

    private bool _listsOpen; // in the place of the tracks

    private bool ListsFit => ListPanel.ActualWidth >= SideBySideFrom;

    /// <summary>The order on screen is that of the list, and the user's to change.</summary>
    private bool CanReorder => _page == PlayerPage.Tracks && SearchBox.Text.Trim().Length == 0;

    private void ApplyFilter()
    {
        var query = SearchBox.Text.Trim();
        _view.Filter = query.Length == 0 ? null : item => ((Track)item).Matches(query);
    }

    private void ArrangeLists()
    {
        var any = Shown.Tracks.Count > 0;
        var beside = ListsFit && _app.Settings.ShowLists;
        var instead = !ListsFit && _listsOpen;
        ListsPane.Visibility = beside || instead ? Visibility.Visible : Visibility.Collapsed;
        ListsPane.BorderThickness = new Thickness(0, 0, beside ? 1 : 0, 0);
        ListsColumn.Width = beside ? new GridLength(Math.Clamp(ListPanel.ActualWidth * 0.32, 150, 230)) : new GridLength(0);
        Grid.SetColumnSpan(ListsPane, instead ? 2 : 1);
        TrackList.Visibility = any && !instead ? Visibility.Visible : Visibility.Collapsed;
        NoMatches.Visibility = any && !instead && _view.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
        Grid.SetColumn(EmptyHint, beside ? 1 : 0);
        Grid.SetColumnSpan(EmptyHint, beside ? 1 : 2);
        EmptyHint.Visibility = any || instead ? Visibility.Collapsed : Visibility.Visible;
        var isMain = _app.Shown.Kind == ListKind.Main;
        ListsButton.Tag = beside || instead || !isMain ? "True" : null;
        ListsButton.ToolTip = isMain ? S.ChooseList : $"{S.ChooseList}: {S.ListName(_app.Shown)}";
        SearchHint.Text = isMain ? S.Search : S.SearchIn(S.ListName(_app.Shown));
    }

    private void ListsButton_Click(object sender, RoutedEventArgs e)
    {
        if (ListsFit)
        {
            _app.SetShowLists(!_app.Settings.ShowLists);
        }
        else
        {
            _listsOpen = !_listsOpen;
        }

        ArrangeLists();
    }

    private void CloseLists()
    {
        if (_listsOpen)
        {
            _listsOpen = false;
            ArrangeLists();
        }
    }

    private void PlayFirst()
    {
        if (ActiveList.Items.OfType<Track>().FirstOrDefault() is { } track)
        {
            PlayShown(track);
        }
    }

    /// <summary>Keys while the playlists or the folder tree have the focus.</summary>
    private bool OnSideKey(Key key)
    {
        switch (key)
        {
            case Key.Enter:
                CloseLists();
                PlayFirst();
                return true;
            case Key.Escape:
                CloseLists();
                ActiveList.Focus();
                return true;
            case Key.Space:
                Player.TogglePlayPause();
                return true;
            default:
                return false;
        }
    }

    /// <summary>Empties the playlist on screen.</summary>
    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        if (!ReferenceEquals(Shown, Player.Playlist))
        {
            Shown.Clear();
        }
        else
        {
            Player.Clear();
        }
    }

    // ---- favourites -----------------------------------------------------------------------------------

    private void RowHeart_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: Track track })
        {
            _app.Library.SetFavorite([track], !track.IsFavorite);
        }
    }

    private void Heart_Click(object sender, RoutedEventArgs e) => ToggleFavorite();

    private void ToggleFavorite()
    {
        if (Player.Current is { } track)
        {
            _app.Library.SetFavorite([track], !track.IsFavorite);
            UpdateHeart();
        }
    }

    private void UpdateHeart()
    {
        var on = Player.Current is { IsFavorite: true };
        HeartButton.Content = on ? "\uEB52" : "\uEB51";
        HeartButton.SetResourceReference(ForegroundProperty, on ? "Accent" : "FgDim");
        HeartButton.ToolTip = on ? S.FavoriteRemove : S.FavoriteAdd;
    }
}
