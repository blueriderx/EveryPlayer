using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using EveryPlayer.Core;

namespace EveryPlayer;

/// <summary>All options in one place, shown inside the player window. Every change takes effect at once.</summary>
internal sealed class SettingsView : UserControl
{
    private readonly App _app;
    private readonly List<Action> _refresh = [];
    private bool _refreshing;
    private int _group;

    public SettingsView(App app)
    {
        _app = app;
        Focusable = false;
        var player = app.Player;

        var page = new StackPanel { Margin = new Thickness(0, 0, 10, 8) };
        Section(page, S.SectionPlayback,
            Row(S.Shuffle, null, Switch(() => player.Playlist.Shuffle, on => app.SetPlayMode(p => p.Shuffle = on))),
            Row(S.Repeat, null, Choice(
                [(S.Off, () => player.Playlist.Repeat == RepeatMode.Off, () => app.SetPlayMode(p => p.Repeat = RepeatMode.Off)),
                 (S.All, () => player.Playlist.Repeat == RepeatMode.All, () => app.SetPlayMode(p => p.Repeat = RepeatMode.All)),
                 (S.One, () => player.Playlist.Repeat == RepeatMode.One, () => app.SetPlayMode(p => p.Repeat = RepeatMode.One))])),
            Row(S.SkipSilence, S.SkipSilenceHelp, Switch(() => app.Settings.SkipSilence, app.SetSkipSilence)),
            Row(S.Levelling, S.LevellingHelp, Switch(() => app.Settings.Levelling, app.SetLevelling)),
            Tall(S.Crossfade, () => app.Settings.CrossfadeSeconds > 0 ? S.CrossfadeFor(app.Settings.CrossfadeSeconds) : S.CrossfadeHelp,
                Slider(0, AppSettings.MaxCrossfade, () => app.Settings.CrossfadeSeconds, app.SetCrossfade, 1)),
            Row(S.Equalizer, null, Command(S.OpenIt, app.ShowEqualizer)),
            Tall(S.SleepTimer, SleepState, Choice(
                [(S.Off, () => app.Sleep is { Minutes: null, AtEndOfTrack: false }, app.Sleep.Off),
                 .. new[] { 15, 30, 60 }.Select(m => ((string, Func<bool>, Action))(S.Minutes(m), () => app.Sleep.Minutes == m, () => app.Sleep.Set(m))),
                 (S.EndOfTrack, () => app.Sleep.AtEndOfTrack, app.Sleep.SetEndOfTrack)])));

        Section(page, S.SectionLook,
            Tall(S.LanguageTitle, () => "", Choice(
                [(S.LanguageAuto, () => app.Settings.Language == Core.Language.Auto, () => app.SetLanguage(Core.Language.Auto)),
                 ("한국어", () => app.Settings.Language == Core.Language.Korean, () => app.SetLanguage(Core.Language.Korean)),
                 ("English", () => app.Settings.Language == Core.Language.English, () => app.SetLanguage(Core.Language.English))])),
            Row(S.ShowFileNames, S.ShowFileNamesHelp, Switch(() => app.Settings.ShowFileNames, app.SetShowFileNames)),
            Row(S.CoverColors, S.CoverColorsHelp, Switch(() => app.Settings.CoverColors, app.SetCoverColors)),
            Tall(S.CoverScreen, () => S.CoverHint, Choice([.. Enum.GetValues<CoverEffect>().Select(e =>
                ((string, Func<bool>, Action))(S.EffectName(e), () => app.Settings.CoverEffect == e, () => app.SetCoverEffect(e)))])));

        Section(page, S.SectionTaskbar,
            Row(S.ShowBar, null, Switch(() => app.Settings.BarVisible, app.SetBarVisible)),
            Row(S.FlowingTitle, S.FlowingTitleHelp, Switch(() => app.Settings.BarFlowingTitle, app.SetBarFlowingTitle)),
            Row(S.BarSize, null, Choice(
                [(S.BarLarge, () => !app.Settings.BarCompact, () => app.SetBarCompact(false)),
                 (S.BarSmall, () => app.Settings.BarCompact, () => app.SetBarCompact(true))])),
            Tall(S.BarWidth, () => S.Pixels((int)app.Settings.BarWidth), Slider(200, 500, () => app.Settings.BarWidth, app.SetBarWidth)),
            Row(S.ResetBar, S.ResetBarHelp, Command(S.Reset, app.ResetBarPosition, () => true)));

        var windows = new List<UIElement> { Row(S.Autostart, null, Switch(() => !App.Headless && Autostart.IsEnabled, Autostart.Set)) };
        if (!StorePackage.IsPackaged)
        {
            // The Store version is registered by Windows itself, from its manifest.
            windows.Add(Row(S.ExplorerIntegration, S.ExplorerIntegrationHelp(MediaFiles.Extensions.Count),
                Switch(() => app.ExplorerIntegration, app.SetExplorerIntegration)));
        }

        windows.Add(Row(S.SetDefault, S.SetDefaultHelp, Command(S.Choose, app.OpenDefaultApps)));
        Section(page, "Windows", [.. windows]);

        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3);
        Section(page, S.SectionAbout, Row($"{S.AppName} {version}", S.Credits, null),
            Row(S.AboutPage, null, Command(S.OpenPage, () => App.OpenPage(""))),
            Row(S.PrivacyPage, null, Command(S.OpenPage, () => App.OpenPage("privacy.html"))),
            Row(S.Licenses, S.LicensesHelp, Command(S.OpenPage, () => LicensesWanted?.Invoke())),
            S.Korean
                ? Tall(S.Coffee, () => S.CoffeeHelp, new StackPanel { Orientation = Orientation.Horizontal, Children = { Code(S.KakaoPay, "kakao"), Code(S.Toss, "toss") } })
                : Row(S.Coffee, S.CoffeeHelp, Command("Buy me a coffee", () => App.OpenAddress("https://buymeacoffee.com/blueriderxm"))));

        var viewer = Viewer = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = page };
        viewer.Resources.Add(typeof(System.Windows.Controls.Primitives.ScrollBar),
            new Style(typeof(System.Windows.Controls.Primitives.ScrollBar), (Style)Application.Current.Resources["ThinScrollBar"]));

        var back = new Button { Content = "\uE72B", ToolTip = S.Back, Margin = new Thickness(-6, 0, 4, 0) };
        back.SetResourceReference(StyleProperty, "IconButton");
        back.Click += (_, _) => Closed?.Invoke();
        var title = new DockPanel { Margin = new Thickness(0, 0, 0, 4), LastChildFill = true };
        title.Children.Add(back);
        title.Children.Add(new TextBlock { Text = S.Settings, FontSize = 18, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });

        var root = new DockPanel();
        DockPanel.SetDock(title, Dock.Top);
        root.Children.Add(title);
        root.Children.Add(viewer);
        Content = root;

        app.StateChanged += RefreshIfVisible;
    }

    public event Action? Closed;

    public event Action? LicensesWanted;

    internal ScrollViewer Viewer { get; }

    /// <summary>Another view takes its place.</summary>
    internal void Detach() => _app.StateChanged -= RefreshIfVisible;

    /// <summary>Shows what the settings really are; some of them can change elsewhere.</summary>
    public void Refresh()
    {
        _refreshing = true;
        try
        {
            foreach (var action in _refresh)
            {
                action();
            }
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void RefreshIfVisible()
    {
        if (IsVisible && !_refreshing)
        {
            Refresh();
        }
    }

    private string SleepState() => _app.Sleep.Remaining is { } left ? S.SleepIn((int)Math.Ceiling(left.TotalMinutes))
        : _app.Sleep.AtEndOfTrack ? S.SleepAtEnd
        : S.SleepHelp;

    /// <summary>Runs what the user chose. A setting that cannot be changed is shown as it is again.</summary>
    private void Apply(Action action)
    {
        if (_refreshing)
        {
            return;
        }

        try
        {
            action();
        }
        catch (Exception e)
        {
            Log.Error("change setting", e);
        }

        Refresh();
    }

    // ---- building blocks ------------------------------------------------------------------------------

    private static void Section(Panel page, string title, params UIElement[] rows)
    {
        page.Children.Add(new TextBlock { Text = title, FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(4, 12, 0, 6) }
            .With(TextBlock.ForegroundProperty, "Accent"));
        var stack = new StackPanel();
        for (var i = 0; i < rows.Length; i++)
        {
            if (i > 0)
            {
                stack.Children.Add(new Border { Height = 1, Margin = new Thickness(14, 0, 14, 0) }.With(Border.BackgroundProperty, "Stroke"));
            }

            stack.Children.Add(rows[i]);
        }

        page.Children.Add(new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Child = stack }
            .With(Border.BackgroundProperty, "CardBg").With(Border.BorderBrushProperty, "Stroke"));
    }

    /// <summary>A code to scan with a phone.</summary>
    private static StackPanel Code(string name, string file)
    {
        var picture = new Image
        {
            Source = new System.Windows.Media.Imaging.BitmapImage(new Uri($"pack://application:,,,/EveryPlayer;component/Assets/{file}.jpg")),
            Width = 130,
            Height = 130,
        };
        AutomationProperties.SetName(picture, name);
        return new StackPanel
        {
            Margin = new Thickness(0, 0, 18, 0),
            Children = { picture, new TextBlock { Text = name, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) } },
        };
    }

    private static StackPanel Label(string title, out TextBlock help)
    {
        help = new TextBlock { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) }.With(TextBlock.ForegroundProperty, "FgDim");
        return new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children = { new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap }, help },
        };
    }

    private static Grid Row(string title, string? help, FrameworkElement? control)
    {
        var grid = new Grid { MinHeight = 48, Margin = new Thickness(14, 7, 12, 7) };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var label = Label(title, out var helpText);
        helpText.Text = help ?? "";
        helpText.Visibility = help is null ? Visibility.Collapsed : Visibility.Visible;
        grid.Children.Add(label);
        if (control is not null)
        {
            AutomationProperties.SetName(control, title);
            control.Margin = new Thickness(12, 0, 0, 0);
            control.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(control, 1);
            grid.Children.Add(control);
        }

        return grid;
    }

    /// <summary>For controls that need the whole width; the line below the title follows the value.</summary>
    private StackPanel Tall(string title, Func<string> state, FrameworkElement control)
    {
        var label = Label(title, out var help);
        _refresh.Add(() => help.Text = state());
        AutomationProperties.SetName(control, title);
        control.Margin = new Thickness(0, 9, 0, 0);
        return new StackPanel { Margin = new Thickness(14, 10, 12, 12), Children = { label, control } };
    }

    private CheckBox Switch(Func<bool> read, Action<bool> write)
    {
        var box = new CheckBox();
        box.SetResourceReference(StyleProperty, "Switch");
        _refresh.Add(() => box.IsChecked = read());
        box.Click += (_, _) => Apply(() => write(box.IsChecked == true));
        return box;
    }

    private Border Choice((string Text, Func<bool> IsChosen, Action Choose)[] options)
    {
        var group = $"settings{_group++}";
        var stack = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (text, isChosen, choose) in options)
        {
            var button = new RadioButton { Content = text, GroupName = group };
            button.SetResourceReference(StyleProperty, "Segment");
            _refresh.Add(() => button.IsChecked = isChosen());
            button.Checked += (_, _) => Apply(choose);
            stack.Children.Add(button);
        }

        var rail = new Border { Child = stack, HorizontalAlignment = HorizontalAlignment.Left };
        rail.SetResourceReference(StyleProperty, "SegmentRail");
        return rail;
    }

    private Slider Slider(double min, double max, Func<double> read, Action<double> write, double step = 10)
    {
        var slider = new Slider { Minimum = min, Maximum = max, SmallChange = step, LargeChange = step * 2, TickFrequency = step, IsSnapToTickEnabled = true };
        slider.SetResourceReference(StyleProperty, "FlatSlider");
        _refresh.Add(() => slider.Value = read());
        slider.ValueChanged += (_, e) => Apply(() => write(e.NewValue));
        return slider;
    }

    private Button Command(string text, Action action, Func<bool>? enabled = null)
    {
        var button = new Button { Content = text };
        button.SetResourceReference(StyleProperty, "PillButton");
        button.Click += (_, _) => Apply(action);
        if (enabled is not null)
        {
            _refresh.Add(() => button.IsEnabled = enabled());
        }

        return button;
    }
}

internal static class ResourceExtensions
{
    /// <summary>Follows a theme colour, like {DynamicResource} in XAML.</summary>
    public static T With<T>(this T element, DependencyProperty property, string resource)
        where T : FrameworkElement
    {
        element.SetResourceReference(property, resource);
        return element;
    }
}
