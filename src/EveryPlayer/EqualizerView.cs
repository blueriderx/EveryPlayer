using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using EveryPlayer.Core;

namespace EveryPlayer;

/// <summary>The equalizer: ready-made curves and a slider for each of the ten bands, shown inside the player window.</summary>
internal sealed class EqualizerView : UserControl
{
    private readonly App _app;
    private readonly CheckBox _on = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly List<(RadioButton Button, double[] Gains)> _presets = [];
    private readonly Slider[] _sliders;
    private readonly TextBlock[] _values;
    private readonly FrameworkElement _bands;
    private bool _refreshing;

    public EqualizerView(App app)
    {
        _app = app;
        Focusable = false;
        var back = new Button { Content = "\uE72B", ToolTip = S.Back, Margin = new Thickness(-6, 0, 4, 0) }.With(StyleProperty, "IconButton");
        back.Click += (_, _) => Closed?.Invoke();
        _on.SetResourceReference(StyleProperty, "Switch");
        AutomationProperties.SetName(_on, S.Equalizer);
        _on.Click += (_, _) => _app.SetEqualizer(_on.IsChecked == true, _app.Settings.EqualizerGains);
        DockPanel.SetDock(_on, Dock.Right);
        var title = new DockPanel
        {
            Margin = new Thickness(0, 0, 10, 10),
            Children =
            {
                _on, back,
                new TextBlock { Text = S.Equalizer, FontSize = 18, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center },
            },
        };

        var presets = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        foreach (var (name, gains) in Equalizer.Presets)
        {
            var button = new RadioButton { Content = S.EqualizerPreset(name), GroupName = "equalizer", Margin = new Thickness(0, 0, 6, 6) }.With(StyleProperty, "Chip");
            button.Click += (_, _) => _app.SetEqualizer(true, gains);
            _presets.Add((button, gains));
            presets.Children.Add(button);
        }

        var count = Equalizer.Frequencies.Count;
        _sliders = new Slider[count];
        _values = new TextBlock[count];
        var bands = new Grid { MinHeight = 190, MaxHeight = 380 };
        bands.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        bands.RowDefinitions.Add(new RowDefinition());
        bands.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var i = 0; i < count; i++)
        {
            var band = i;
            bands.ColumnDefinitions.Add(new ColumnDefinition());
            var frequency = Equalizer.Frequencies[i];
            var slider = _sliders[i] = new Slider
            {
                Orientation = Orientation.Vertical, Minimum = -Equalizer.MaxGain, Maximum = Equalizer.MaxGain, SmallChange = 1, LargeChange = 3,
                TickFrequency = 0.5, IsSnapToTickEnabled = true, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 6),
            }.With(StyleProperty, "GainSlider");
            AutomationProperties.SetName(slider, frequency < 1000 ? $"{frequency} Hz" : $"{frequency / 1000} kHz");
            slider.ValueChanged += (_, e) => Change(band, e.NewValue);
            slider.MouseDoubleClick += (_, _) => Change(band, 0);
            slider.MouseWheel += (_, e) =>
            {
                e.Handled = true;
                slider.Value += Math.Sign(e.Delta);
            };
            Add(_values[i] = new TextBlock { FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center }, 0);
            Add(slider, 1);
            Add(new TextBlock { Text = frequency < 1000 ? $"{frequency}" : $"{frequency / 1000}k", FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center }
                .With(TextBlock.ForegroundProperty, "FgDim"), 2);

            void Add(UIElement element, int row)
            {
                Grid.SetColumn(element, band);
                Grid.SetRow(element, row);
                bands.Children.Add(element);
            }
        }

        _bands = bands;
        var help = new TextBlock { Text = S.EqualizerHelp, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 10, 0, 0) }
            .With(TextBlock.ForegroundProperty, "FgDim");
        var card = new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Padding = new Thickness(8, 14, 8, 12), Child = bands }
            .With(Border.BackgroundProperty, "CardBg").With(Border.BorderBrushProperty, "Stroke");

        var root = new DockPanel();
        foreach (var top in new FrameworkElement[] { title, presets })
        {
            DockPanel.SetDock(top, Dock.Top);
            root.Children.Add(top);
        }

        DockPanel.SetDock(help, Dock.Bottom);
        root.Children.Add(help);
        root.Children.Add(card);
        Content = root;
        Refresh();
    }

    public event Action? Closed;

    public void Refresh()
    {
        _refreshing = true;
        var (on, gains) = (_app.Settings.EqualizerOn, Equalizer.Clean(_app.Settings.EqualizerGains));
        _on.IsChecked = on;
        _bands.Opacity = on ? 1 : 0.55;
        foreach (var (button, preset) in _presets)
        {
            button.IsChecked = on && preset.SequenceEqual(gains);
        }

        for (var i = 0; i < _sliders.Length; i++)
        {
            _sliders[i].Value = gains[i];
            _values[i].Text = gains[i] == 0 ? "0" : gains[i].ToString("+0.#;-0.#", System.Globalization.CultureInfo.CurrentCulture);
        }

        _refreshing = false;
    }

    /// <summary>Whoever moves a slider wants to hear it, so that switches the equalizer on.</summary>
    private void Change(int band, double gain)
    {
        if (!_refreshing)
        {
            var gains = Equalizer.Clean(_app.Settings.EqualizerGains);
            gains[band] = gain;
            _app.SetEqualizer(true, gains);
        }
    }
}
