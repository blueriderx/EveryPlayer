using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EveryPlayer.Core;

namespace EveryPlayer.Tests;

/// <summary>
/// Draws the real XAML (bar, flyout, context menu) into bitmaps, in the light and the dark theme, without
/// putting anything on screen. It catches broken templates and missing resources, and the PNGs it leaves in
/// %TEMP%\EveryPlayerTests\render (or EVERYPLAYER_RENDER_DIR) can be looked at.
/// </summary>
[Collection("language")]
public class RenderTests
{
    private static readonly string OutDir =
        Environment.GetEnvironmentVariable("EVERYPLAYER_RENDER_DIR")
        ?? Path.Combine(Path.GetTempPath(), "EveryPlayerTests", "render");

    [Fact]
    public void Bar_Flyout_AndMenu_Render_InBothThemes_AndLanguages()
    {
        Exception? failure = null;
        var results = new List<(string Name, int Colors)>();
        var thread = new Thread(() =>
        {
            try
            {
                // As in the running app: what is awaited on this thread comes back to it.
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                RenderAll(results);
            }
            catch (Exception e)
            {
                failure = e;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.True(failure is null, failure?.ToString());
        Assert.Equal(80, results.Count);
        Assert.All(results, r => Assert.True(r.Colors > 40, $"{r.Name} looks blank ({r.Colors} colours)"));
    }

    [Theory]
    [InlineData("ko-KR", true)]
    [InlineData("ko", true)]
    [InlineData("en-US", false)]
    [InlineData("ja-JP", false)]
    [InlineData("", false)]
    public void Language_IsKoreanOnlyOnKoreanWindows(string culture, bool korean) =>
        Assert.Equal(korean, S.IsKorean(System.Globalization.CultureInfo.GetCultureInfo(culture)));

    private static void RenderAll(List<(string, int)> results)
    {
        CheckTexts();
        Directory.CreateDirectory(OutDir);

        App.Headless = true; // resources only: no tray icon, no bar on the real taskbar, no single-instance handshake
        var app = new App();
        app.InitializeComponent();

        var player = new PlayerController(new FakeEngine(), new Playlist(new Random(1)), new FakeMetadata());
        app.Player = player;
        app.Sleep = new SleepTimer(player);
        player.AddPaths(
        [
            @"C:\music\새벽 산책.mp3",
            @"C:\music\A very long song title that has to be trimmed with an ellipsis somewhere.flac",
            @"C:\music\notags 03.mp3",
            @"C:\music\broken.ape",
            .. Enumerable.Range(5, 12).Select(i => $@"C:\music\track {i:00}.mp3"),
        ], play: false);
        player.Playlist.Tracks[3].Failed = true;
        player.Playlist.Tracks[0].Artist = "푸른 창가";
        player.Playlist.Repeat = RepeatMode.All;
        player.Playlist.Shuffle = true;
        player.Volume = 0.6;
        player.Play(player.Playlist.Tracks[0]);
        var size = new Size(400, 680);

        foreach (var (light, korean) in new[] { (true, true), (false, true), (true, false), (false, false) })
        {
            S.Korean = korean;
            var name = (light ? "light" : "dark") + (korean ? "-ko" : "-en");
            Theme.Apply(light, Color.FromRgb(0x00, 0x78, 0xD4));
            var taskbar = new SolidColorBrush(light ? Color.FromRgb(0xDD, 0xE6, 0xF0) : Color.FromRgb(0x1C, 0x20, 0x26));
            if (korean)
            {
                app.SetArt(null, Art.ColorsFor(player.Current!));
            }
            else
            {
                var cover = StoreScreenshots.MakeCover();
                app.SetArt(cover, Art.ColorsOf(cover));
            }

            var bar = new BarWindow(app);
            bar.UpdateState();
            results.Add(Save((FrameworkElement)bar.Content, 300, 48, taskbar, $"bar-{name}"));
            CheckWheelChangesVolume(player, (UIElement)bar.Content);
            app.Settings.BarCompact = true;
            bar.UpdateState();
            Assert.Equal(Visibility.Collapsed, ((UIElement)bar.FindName("ShuffleButton")).Visibility);
            Assert.Equal(Visibility.Collapsed, ((UIElement)bar.FindName("RepeatButton")).Visibility);
            results.Add(Save((FrameworkElement)bar.Content, app.Settings.ShownBarWidth, 48, taskbar, $"bar-small-{name}"));
            Assert.Equal(Visibility.Visible, ((UIElement)bar.FindName("OpenButton")).Visibility);
            CheckFlowingTitle(app, bar, taskbar, name);
            var effects = (SpectrumView)bar.FindName("Effects");
            var plain = Path.Combine(OutDir, $"bar-small-{name}.png");
            foreach (var effect in Enum.GetValues<CoverEffect>().Skip(1))
            {
                app.Settings.CoverEffect = effect;
                bar.UpdateState();
                effects.Show([.. Enumerable.Range(0, Spectrum.Bands).Select(i => 0.55 + 0.4 * Math.Sin(i * 0.6))], [.. Enumerable.Range(0, Spectrum.WavePoints).Select(i => Math.Sin(i * 0.2))]);
                Assert.Equal(Visibility.Visible, effects.Visibility);
                Save((FrameworkElement)bar.Content, app.Settings.ShownBarWidth, 48, taskbar, $"bar-{effect}-{name}");
                Assert.NotEqual(File.ReadAllBytes(plain), File.ReadAllBytes(Path.Combine(OutDir, $"bar-{effect}-{name}.png")));
            }

            app.Settings.CoverEffect = CoverEffect.Cover;
            app.Settings.BarCompact = false;
            bar.UpdateState();
            Assert.Equal(Visibility.Collapsed, effects.Visibility);

            var window = new PlayerWindow(app);
            var content = (FrameworkElement)window.Content;
            window.UpdateState();
            void Shot(string what) => results.Add(Save(content, size.Width, size.Height, window.Background, $"{what}-{name}"));
            Shot("small");

            var search = (TextBox)window.FindName("SearchBox");
            var list = (ListBox)window.FindName("TrackList");
            var view = TrackDrag.Find<ScrollViewer>(list)!;
            var row = Assert.IsType<ListBoxItem>(list.ItemContainerGenerator.ContainerFromIndex(0));
            row.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); // as the list does for rows out of view
            Assert.Equal(view.ViewportWidth, row.DesiredSize.Width, 1); // no title may make the rows wider than the list
            search.Text = "no 03";
            Assert.Equal("notags 03", Assert.IsType<Track>(Assert.Single(list.Items)).Title);
            Shot("search");
            search.Text = "";
            Assert.Equal(16, list.Items.Count);
            CheckFolders(app, window, player, list, what => results.Add(Save(content, what.Contains("wide") ? 1280 : size.Width, 760, window.Background, $"{what}-{name}")));
            if (light && korean)
            {
                CheckDragging(window, list, () => Save(content, size.Width, size.Height, window.Background, "drag-" + name));
            }

            if (korean)
            {
                CheckLists(app, window, (width, height, what) => Save(content, width, height, window.Background, $"{what}-{name}"));
                CheckEffectsAndEqualizer(app, window, (width, height, what) => Save(content, width, height, window.Background, $"{what}-{name}"));
            }

            if (korean)
            {
                CheckLanguage(app, window, (height, what) => Save(content, size.Width, height, window.Background, $"{what}-{name}"));
            }

            window.ShowPage(PlayerPage.Streaming);
            window.ShowStations([.. Enumerable.Range(1, 12).Select(i => new RadioStation($"Station {i}", $"http://s{i}.example", "Korea", "jazz, pop", "MP3", 128))]);
            Shot("stream");

            window.ShowPage(PlayerPage.Lyrics);
            window.SetLyrics(Lyrics.Parse(string.Join('\n', Enumerable.Range(0, 40).Select(i =>
                $"[00:{i:00}.00]" + (i % 5 == 4 ? "" : korean ? $"새벽 공기를 마시며 걷는 {i}번째 줄" : $"Line {i} of a quiet morning walk")))));
            Save(content, size.Width, size.Height, window.Background, $"lyrics-{name}"); // lays the lines out
            window.HighlightLyric(TimeSpan.FromSeconds(20.5));
            var scroll = (ScrollViewer)window.FindName("LyricsScroll");
            Shot("lyrics");
            Assert.InRange(scroll.VerticalOffset, 300, 800); // line 20 of 40 is brought to the middle

            window.ShowSettings(true);
            Shot("settings");
            window.ShowSettings(false);

            results.Add(Save(content, 1280, 760, window.Background, $"full-lyrics-{name}"));
            window.ShowPage(PlayerPage.Tracks);
            results.Add(Save(content, 1280, 760, window.Background, $"full-{name}"));
            foreach (var width in new[] { 760, 1000, 1100, 1280 })
            {
                var shot = Save(content, width, 520, window.Background, $"full-min-{name}");
                if (width == 760)
                {
                    results.Add(shot);
                }

                var repeat = (FrameworkElement)window.FindName("RepeatModeButton");
                var volume = (FrameworkElement)window.FindName("VolumeBox");
                Assert.True(repeat.TranslatePoint(new Point(repeat.ActualWidth, 0), content).X <= volume.TranslatePoint(default, content).X,
                    $"the volume covers the repeat button at {width}");
            }

            window.ShowSettings(true);
            results.Add(Save(content, 1280, 760, window.Background, $"full-settings-{name}"));
            window.ShowSettings(false);

            foreach (var width in new[] { window.MinWidth, 380, 400, 460 })
            {
                Save(content, width, 600, window.Background, $"tabs-{width}-{name}");
                var rail = (FrameworkElement)window.FindName("TabRail");
                var volume = (FrameworkElement)window.FindName("VolumeBox");
                Assert.True(rail.TranslatePoint(new Point(rail.ActualWidth, 0), content).X <= volume.TranslatePoint(default, content).X,
                    $"the volume covers the tabs at {width} in {name}");
            }

            // The lowest and narrowest it may be: something of the list is still there.
            results.Add(Save(content, window.MinWidth, window.MinHeight, window.Background, $"smallest-{name}"));
            Assert.InRange(list.ActualHeight, 90, 400);

            // And back again: everything has to return to its place.
            Shot("small-again");
            Assert.Equal(File.ReadAllBytes(Path.Combine(OutDir, $"small-{name}.png")), File.ReadAllBytes(Path.Combine(OutDir, $"small-again-{name}.png")));

            var menu = new ContextMenu();
            menu.Items.Add(new MenuItem { Header = S.Pause });
            menu.Items.Add(new MenuItem { Header = S.Next });
            menu.Items.Add(new Separator());
            menu.Items.Add(new MenuItem { Header = S.Shuffle, IsChecked = true });
            menu.Items.Add(new MenuItem { Header = S.OpenSettings, IsEnabled = false });
            menu.Items.Add(new Separator());
            menu.Items.Add(new MenuItem { Header = S.Exit });
            results.Add(Save(menu, double.NaN, double.NaN, taskbar, $"menu-{name}"));
        }

        player.Clear();
        app.SetArt(null, null);
        var empty = new PlayerWindow(app);
        empty.UpdateState();
        Save((FrameworkElement)empty.Content, 400, 680, empty.Background, "empty");

        if (Environment.GetEnvironmentVariable("EVERYPLAYER_STORE_DIR") is { Length: > 0 } store)
        {
            StoreScreenshots.Render(app, store);
        }
    }

    /// <summary>Choosing a folder, moving and removing in it, in a narrow and a wide window.</summary>
    private static void CheckFolders(App app, PlayerWindow window, PlayerController player, ListBox list, Action<string> shot)
    {
        using var temp = new TempFolder();
        foreach (var file in new[] { @"기타\연주곡\02 바람.mp3", @"기타\연주곡\10 새벽.flac", @"기타\연주곡\읽어보기.txt", @"기타\MR\하나.mp3", @"기타\처음.mp3", @"비어 있음\메모.txt" })
        {
            var path = Path.Combine(temp.Path, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "");
        }

        app.Places = () => [new Place(PlaceKind.Music, temp.Path, "x", true), new Place(PlaceKind.Drive, @"Q:\", "자료 (Q:)", true)];
        var folders = (ListBox)window.FindName("FolderList");
        var files = (ListBox)window.FindName("FileList");
        var pane = (UIElement)window.FindName("FolderPane");
        var up = (Button)window.FindName("UpButton");
        var before = player.Playlist.Tracks.ToList();
        var main = app.Shown;
        app.ShowFolderAsync(null).Wait();

        // Narrow: only the right part, and it is enough to get everywhere.
        window.ShowPage(PlayerPage.Folders);
        shot("folders-small");
        Assert.Equal(Visibility.Collapsed, pane.Visibility);
        Assert.False(up.IsEnabled);
        Assert.Equal(["\uE8D6", "\uEDA2"], files.Items.Cast<FolderRow>().Select(r => r.Icon));
        window.OpenItem(files.Items[0]);
        Assert.Equal(["기타", "비어 있음"], Names());
        window.OpenItem(files.Items[0]);
        Assert.Equal(["MR", "연주곡", "처음"], Names());
        window.UpdateSummary();
        shot("folder-chosen-small");
        window.OpenItem(files.Items[1]);
        Assert.Equal(["02 바람", "10 새벽"], Names());
        Click("UpButton");
        Assert.Equal("연주곡", Assert.IsType<FolderRow>(files.SelectedItem).Name); // where one came from
        var search = (TextBox)window.FindName("FileSearch");
        search.Text = "처";
        Assert.Equal(["처음"], Names());
        search.Text = "";
        window.OpenItem(files.Items[1]);

        // Wide: the tree appears, opened down to the folder.
        shot("folders-wide");
        Assert.Equal(Visibility.Visible, pane.Visibility);
        Assert.Equal(["기타", "MR", "연주곡", "비어 있음"], Rows().Skip(1).Take(4).Select(r => r.Name));
        Assert.Equal([0, 1, 2, 2, 1, 0], Rows().Select(r => r.Depth));
        Assert.Equal("연주곡", Assert.IsType<FolderRow>(folders.SelectedItem).Name);
        Assert.Equal(before, player.Playlist.Tracks); // the playlist has nothing to do with it
        Assert.Same(main, app.Shown);
        Assert.True(app.Settings.ShowFolderTab);

        var shown = app.Folder;
        window.Toggle(Rows()[1]); // closing the tree above the folder does not change what is shown
        Assert.Equal([0, 1, 1, 0], Rows().Select(r => r.Depth));
        Assert.Same(shown, app.Folder);
        folders.SelectedIndex = 2;
        Assert.True(files.Items.IsEmpty);
        shot("folder-empty-wide");
        Click("UpButton");
        Assert.Equal(["기타", "비어 있음"], Names());

        // Playing goes on in the folder, the playlist stays as it is.
        window.OpenItem(files.Items[0]);
        window.OpenItem(files.Items[2]);
        Assert.Equal("처음", Path.GetFileNameWithoutExtension(player.Current!.Path));
        Assert.Same(app.Folder!.Items, player.Playlist);
        window.UpdateSummary();
        Assert.True(Rows().Single(r => r.Name == "기타").IsPlaying);
        player.Play(before[0], main.Items);

        app.ShowFolderAsync(null).Wait();
        window.ShowPage(PlayerPage.Tracks);
        window.UpdateSummary();
        Assert.False(app.Settings.ShowFolderTab);
        Assert.Null(folders.SelectedItem);
        Assert.Equal(before, list.Items.Cast<Track>());

        // The playlists have their own list of names, in a narrow window in the place of the tracks.
        shot("lists-small-closed");
        Click("ListsButton");
        shot("lists-small");
        Assert.Equal(Visibility.Visible, ((UIElement)window.FindName("ListsPane")).Visibility);
        Assert.Equal(Visibility.Collapsed, list.Visibility);
        Click("ListsButton");

        List<string> Names() => [.. files.Items.Cast<object>().Select(o => o is FolderRow r ? r.Name : Path.GetFileNameWithoutExtension(((Track)o).Path))];
        List<FolderRow> Rows() => [.. folders.Items.Cast<FolderRow>()];
        void Click(string name) => ((Button)window.FindName(name)).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
    }

    private static void CheckFlowingTitle(App app, BarWindow bar, Brush taskbar, string name)
    {
        var current = app.Player.Current!;
        var before = current.Title;
        var content = (FrameworkElement)bar.Content;
        var title = (TextBlock)bar.FindName("TitleText");
        var width = app.Settings.ShownBarWidth;
        bar.ClearNotice();
        Assert.Equal(0, bar.Flow); // it fits
        Assert.Equal(FontWeights.Normal, title.FontWeight);

        current.Title = "아주 긴 제목이라서 작업표시줄에 한 번에 다 들어가지 않는 노래";
        bar.UpdateState();
        Save(content, width, 48, taskbar, $"bar-flow-{name}");
        Assert.True(bar.Flow > 50, $"{bar.Flow}");
        Assert.Equal(double.PositiveInfinity, title.MaxWidth);
        Assert.StartsWith(current.Title, (string)((FrameworkElement)bar.FindName("InfoArea")).ToolTip);

        app.Settings.BarFlowingTitle = false;
        bar.UpdateState();
        Save(content, width, 48, taskbar, $"bar-cut-{name}");
        Assert.Equal(0, bar.Flow);
        Assert.True(title.ActualWidth <= width, $"{title.ActualWidth}");
        app.Settings.BarFlowingTitle = true;
        current.Title = before;
        bar.UpdateState();
    }

    /// <summary>Playlists, favourites, speed and the part from A to B, as they look and work in the window.</summary>
    private static void CheckLists(App app, PlayerWindow window, Action<double, double, string> shot)
    {
        var player = app.Player;
        var library = app.Library;
        var tracks = (ListBox)window.FindName("TrackList");
        var lists = (ListBox)window.FindName("ListsList");
        var main = player.Playlist;
        player.Speed = 0.75;
        player.Seek(TimeSpan.FromSeconds(20));
        library.SetFavorite([main.Tracks[0], main.Tracks[2]], true);
        window.UpdateState();
        window.UpdateSummary();
        shot(1100, 760, "lists-wide");
        Assert.Equal(["\uE8D6", "\uEB52"], lists.Items.Cast<ListRow>().Select(r => r.Icon));
        Assert.Equal(["16", "2"], lists.Items.Cast<ListRow>().Select(r => r.Count));
        Assert.True(((ListRow)lists.Items[0]).IsPlaying);
        Assert.Equal("0.75×", ((Button)window.FindName("SpeedButton")).Content);

        player.SetLoopStart();
        player.Seek(TimeSpan.FromSeconds(45));
        player.SetLoopEnd();
        window.UpdateState();
        Assert.True(player.IsLooping);
        shot(1100, 760, "loop-wide");
        shot(400, 680, "loop-small");

        var tags = new TagValues { Title = "새벽 산책", Artist = "푸른 창가", Album = "Album", Genre = "Rock", Year = 2024, Number = 3 };
        window.OpenTags([]);
        var view = (TagView)((ContentControl)window.FindName("SettingsHost")).Content;
        view.Fill([tags]);
        Assert.Equal(new TagValues(), view.Changes());
        shot(400, 760, "tags-small");
        view.Fill([tags, tags with { Title = "x", Artist = "y", Year = 1999 }]);
        shot(1100, 760, "tags-several-wide");
        window.OpenLicenses();
        shot(400, 680, "licenses-small");
        shot(1100, 760, "licenses-wide");
        window.OpenSettings();
        window.ShowSettings(false);

        var before = main.Tracks[0].DisplayTitle;
        app.SetShowFileNames(true);
        window.UpdateState();
        Assert.Equal(Path.GetFileNameWithoutExtension(main.Tracks[0].Path), main.Tracks[0].DisplayTitle);
        Assert.Equal(main.Tracks[0].DisplayTitle, ((TextBlock)window.FindName("TitleText")).Text);
        Assert.Equal("Song", new Track("https://youtu.be/dQw4w9WgXcQ") { Title = "Song" }.DisplayTitle);
        shot(1100, 760, "filenames-wide");
        app.SetShowFileNames(false);
        Assert.Equal(before, main.Tracks[0].DisplayTitle);
        window.UpdateState();

        lists.SelectedIndex = 1;
        Assert.Equal(library.Favorites, app.Shown);
        Assert.Equal(2, tracks.Items.Count);
        Assert.Same(main, player.Playlist); // looking does not disturb
        shot(400, 680, "favorites-small");

        var own = library.Create("기타 연습_곡");
        app.ShowList(own);
        window.UpdateSummary();
        Assert.True(tracks.Items.IsEmpty);
        shot(1100, 760, "list-empty-wide");
        shot(400, 680, "list-empty-small");
        ((ListRow)lists.Items[2]).IsEditing = true;
        shot(1100, 760, "list-rename-wide");
        ((ListRow)lists.Items[2]).IsEditing = false;
        app.DeleteList(own);
        Assert.Equal(library.Main, app.Shown);
        Assert.Equal(16, tracks.Items.Count);

        library.Favorites.Items.Clear();
        player.Speed = 1;
        player.ClearLoop();
        window.UpdateState();
        window.UpdateSummary();
    }

    private static void CheckEffectsAndEqualizer(App app, PlayerWindow window, Action<double, double, string> shot)
    {
        var view = (SpectrumView)window.FindName("Effects");
        var levels = Enumerable.Range(0, Spectrum.Bands).Select(i => Math.Clamp(0.95 - i * 0.012 + 0.3 * Math.Sin(i * 1.3), 0.03, 1)).ToArray();
        var wave = Enumerable.Range(0, Spectrum.WavePoints).Select(i => 0.7 * Math.Sin(i * 0.2) + 0.3 * Math.Sin(i * 0.71)).ToArray();
        foreach (var effect in Enum.GetValues<CoverEffect>().Skip(1))
        {
            app.SetCoverEffect(effect);
            view.Show(levels, wave);
            Assert.Equal(Visibility.Visible, view.Visibility);
            shot(400, 680, $"effect-{effect}-small");
            shot(1000, 640, $"effect-{effect}-wide");
        }

        // In front of a real cover and of the hardest one, which is white.
        var white = new WriteableBitmap(BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgr24, null, new byte[] { 0xFF, 0xFF, 0xFF }, 3));
        white.Freeze();
        foreach (var (cover, what) in new[] { ((BitmapSource)StoreScreenshots.MakeCover(), "cover"), (white, "white") })
        {
            app.SetArt(cover, Art.ColorsOf(cover));
            foreach (var effect in Enum.GetValues<CoverEffect>().Skip(1))
            {
                app.SetCoverEffect(effect);
                window.UpdateState();
                view.Show(levels, wave);
                shot(400, 680, $"effect-{effect}-{what}");
            }
        }

        app.SetArt(null, Art.ColorsFor(app.Player.Current!));
        window.UpdateState();
        // With the cover as a picture, the music is behind the titles.
        var behind = (SpectrumView)window.FindName("TitleEffects");
        Assert.Equal(Visibility.Collapsed, behind.Visibility);
        app.SetCoverEffect(CoverEffect.Cover);
        window.UpdateState();
        Assert.Equal(Visibility.Collapsed, view.Visibility);
        Assert.Equal(Visibility.Visible, behind.Visibility);
        behind.Show(levels, wave);
        var button = (Button)window.FindName("TitleEffectButton");
        var title = (FrameworkElement)window.FindName("TitleText");
        foreach (var next in new[] { CoverEffect.Bars, CoverEffect.Led, CoverEffect.Wave, CoverEffect.Cover })
        {
            Assert.Equal(next, app.Settings.TitleEffect);
            Assert.Equal(Visibility.Visible, button.Visibility); // also when it is off, or it could not be turned on again
            Assert.Equal(next == CoverEffect.Cover ? Visibility.Collapsed : Visibility.Visible, behind.Visibility);
            behind.Show(levels, wave);
            shot(1000, 640, $"behind-{next}-wide");
            shot(400, 680, $"behind-{next}-small");
            Assert.True(button.TranslatePoint(new Point(0, button.ActualHeight), title).Y <= 1, "the button covers the title");
            button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            window.UpdateState();
        }

        app.SetCoverEffect(CoverEffect.Bars);
        window.UpdateState();
        Assert.Equal(Visibility.Collapsed, button.Visibility);
        app.SetCoverEffect(CoverEffect.Cover);
        window.UpdateState();
        behind.Show(new double[Spectrum.Bands], wave);

        app.SetEqualizer(true, [.. Equalizer.Presets.First(p => p.Name == "Rock").Gains]);
        window.OpenEqualizer();
        shot(400, 680, "equalizer-small");
        shot(window.MinWidth, window.MinHeight, "equalizer-smallest");
        shot(1100, 640, "equalizer-wide");
        var sliders = Find<Slider>((DependencyObject)window.FindName("SettingsHost")).ToList();
        Assert.Equal(10, sliders.Count);
        Assert.Equal([4, 3, 2, 0, -1, -1, 1, 2, 3, 4], sliders.Select(s => s.Value));
        sliders[3].Value = 7;
        Assert.Equal([4, 3, 2, 7, -1, -1, 1, 2, 3, 4], app.Settings.EqualizerGains!);
        app.SetEqualizer(false, null);
        window.RefreshEqualizer();
        Assert.All(sliders, s => Assert.Equal(0, s.Value));
        window.OpenSettings();
        window.ShowSettings(false);

        static IEnumerable<T> Find<T>(DependencyObject parent)
            where T : DependencyObject
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T found)
                {
                    yield return found;
                }

                foreach (var below in Find<T>(child))
                {
                    yield return below;
                }
            }
        }
    }

    /// <summary>Drags the first two rows below the fourth, the way the mouse does.</summary>
    private static void CheckDragging(PlayerWindow window, ListBox list, Action draw)
    {
        var host = (UIElement)window.FindName("ListPanel");
        var before = list.Items.Cast<Track>().ToList();
        draw(); // the rows only exist after a layout
        var start = Point(0);
        list.SelectedItems.Clear();
        list.SelectedItems.Add(before[0]);
        list.SelectedItems.Add(before[1]);

        window.Drag.Press(before[0], start);
        window.Drag.DragTo(new Point(start.X, start.Y + 2)); // not far enough to mean it
        Assert.False(window.Drag.IsDragging);
        window.Drag.DragTo(new Point(start.X, Point(3).Y + 10));
        Assert.True(window.Drag.IsDragging);
        draw();
        window.Drag.Release();

        Assert.Equal([before[2], before[3], before[0], before[1], .. before.Skip(4)], list.Items.Cast<Track>());
        Assert.Equal([before[0], before[1]], list.SelectedItems.Cast<Track>());
        Assert.False(window.Drag.IsDragging);

        host.UpdateLayout();
        window.Drag.Press(before[2], Point(0));
        window.Drag.DragTo(Point(3));
        window.Drag.Cancel();
        window.Drag.Release();
        Assert.Same(before[2], list.Items[0]);
        Assert.Equal([before[2]], list.SelectedItems.Cast<Track>());
        ((App)Application.Current).Player.Playlist.MoveTo([before[0], before[1]], 0);
        list.SelectedItems.Clear();

        Point Point(int index)
        {
            var row = (FrameworkElement)list.ItemContainerGenerator.ContainerFromIndex(index);
            return row.TranslatePoint(new Point(60, row.ActualHeight / 2), host);
        }
    }

    /// <summary>No Korean may be left in the English texts, and nothing may be untranslated.</summary>
    /// <summary>Another language reaches everything that is already on screen, and back again.</summary>
    private static void CheckLanguage(App app, PlayerWindow window, Action<double, string> shot)
    {
        app.LanguageChanged += window.Retranslate;
        window.ShowPage(PlayerPage.Tracks);
        window.OpenSettings();
        shot(2400, "language-before");
        var korean = Texts();
        app.SetLanguage(Language.English);
        shot(2400, "language-settings");
        Assert.True(((UIElement)window.FindName("SettingsHost")).IsVisible || ((UIElement)window.FindName("SettingsHost")).Visibility == Visibility.Visible);
        var allowed = new[] { "한국어", "새벽", "푸른", "창가" };
        Check();
        window.ShowSettings(false);
        foreach (var page in new[] { PlayerPage.Tracks, PlayerPage.Folders, PlayerPage.Streaming })
        {
            window.ShowPage(page);
            shot(680, $"language-{page}");
            Check();
        }

        foreach (var list in new[] { "TrackList", "FileList", "ListsList" })
        {
            Assert.All(((ListBox)window.FindName(list)).ContextMenu!.Items.OfType<MenuItem>(), m => Assert.False(HasHangul(m.Header.ToString()!), m.Header.ToString()));
        }

        app.SetLanguage(Language.Korean);
        window.ShowPage(PlayerPage.Tracks);
        window.OpenSettings();
        shot(2400, "language-after");
        Assert.Equal(korean, Texts());
        window.ShowSettings(false);
        app.LanguageChanged -= window.Retranslate;
        app.Settings.Language = Language.Auto;

        static bool HasHangul(string text) => text.Any(c => c is >= '\uAC00' and <= '\uD7A3');
        void Check() => Assert.All(Texts(), t => Assert.True(!HasHangul(t) || allowed.Any(t.Contains) || t.Contains("(Q:)"), t));
        List<string> Texts() => [.. Walk((DependencyObject)window.Content)];
        static IEnumerable<string> Walk(DependencyObject parent)
        {
            if (parent is FrameworkElement { ToolTip: string tip })
            {
                yield return tip;
            }

            if (parent is TextBlock { Text.Length: > 0 } text)
            {
                yield return text.Text;
            }

            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                if (VisualTreeHelper.GetChild(parent, i) is not UIElement { Visibility: not Visibility.Visible } and { } child)
                {
                    foreach (var below in Walk(child))
                    {
                        yield return below;
                    }
                }
            }
        }
    }

    private static void CheckTexts()
    {
        static bool HasHangul(string text) => text.Any(c => c is >= '\uAC00' and <= '\uD7A3');
        static List<string> All() =>
        [
            .. typeof(S).GetProperties().Where(p => p.PropertyType == typeof(string)).Select(p => (string)p.GetValue(null)!),
            S.Volume(0.5), S.TrackCount(1), S.TrackCount(2), S.TracksAdded(1), S.TracksAdded(2),
            S.TracksQueued(1), S.TracksQueued(2), S.SleepIn(30), S.Minutes(15), S.Pixels(300), S.ExplorerIntegrationHelp(60),
        ];

        S.Korean = false;
        Assert.All(All(), t => Assert.False(t.Length == 0 || HasHangul(t), t));
        S.Korean = true;
        Assert.All(All(), t => Assert.True(HasHangul(t), t));
        Assert.True(All().Count > 35);
    }

    /// <summary>A wheel event anywhere on the bar must reach the window and step the volume by 5%.</summary>
    private static void CheckWheelChangesVolume(PlayerController player, UIElement content)
    {
        void Wheel(int delta) => content.RaiseEvent(
            new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, delta)
            {
                RoutedEvent = UIElement.MouseWheelEvent,
            });

        player.Volume = 0.6;
        Wheel(120);
        Assert.Equal(0.65, player.Volume, 3);
        Wheel(-120);
        Wheel(-120);
        Assert.Equal(0.55, player.Volume, 3);
        player.Volume = 0.6;
    }

    private static (string Name, int Colors) Save(FrameworkElement element, double width, double height, Brush background, string name)
    {
        var available = double.IsNaN(width) ? new Size(double.PositiveInfinity, double.PositiveInfinity) : new Size(width, height);
        element.Measure(available);
        var size = double.IsNaN(width) ? element.DesiredSize : available;
        element.Arrange(new Rect(size));
        element.UpdateLayout();

        // Let data bindings and item containers settle, then lay out once more.
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        element.Measure(available);
        element.Arrange(new Rect(size));
        element.UpdateLayout();

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(background, null, new Rect(size));
            dc.DrawRectangle(new VisualBrush(element) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(size) }, null, new Rect(size));
        }

        const double scale = 2;
        var bitmap = new RenderTargetBitmap(
            (int)Math.Ceiling(size.Width * scale), (int)Math.Ceiling(size.Height * scale), 96 * scale, 96 * scale,
            PixelFormats.Pbgra32);
        bitmap.Render(visual);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create(Path.Combine(OutDir, name + ".png")))
        {
            encoder.Save(file);
        }

        var pixels = new int[bitmap.PixelWidth * bitmap.PixelHeight];
        bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
        return (name, pixels.Distinct().Count());
    }
}
