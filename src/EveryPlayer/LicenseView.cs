using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace EveryPlayer;

/// <summary>The app's own license and those of its components, in full. They are part of the program, so every version brings them along.</summary>
internal sealed class LicenseView : UserControl
{
    private readonly TextBox _text = new()
    {
        IsReadOnly = true,
        IsUndoEnabled = false,
        TextWrapping = TextWrapping.Wrap,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        BorderThickness = new Thickness(0),
        Background = System.Windows.Media.Brushes.Transparent,
        FontSize = 12,
    };

    public LicenseView()
    {
        Focusable = false;
        var back = new Button { Content = "\uE72B", ToolTip = S.Back, Margin = new Thickness(-6, 0, 4, 0) }.With(StyleProperty, "IconButton");
        back.Click += (_, _) => Closed?.Invoke();
        var title = new DockPanel
        {
            Margin = new Thickness(0, 0, 0, 10),
            Children = { back, new TextBlock { Text = S.Licenses, FontSize = 18, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center } },
        };

        _text.With(ForegroundProperty, "Fg");
        _text.Resources.Add(typeof(ScrollBar), new Style(typeof(ScrollBar), (Style)Application.Current.Resources["ThinScrollBar"]));
        AutomationProperties.SetName(_text, S.Licenses);

        DockPanel.SetDock(title, Dock.Top);
        Content = new DockPanel { Children = { title, _text } };
    }

    public event Action? Closed;

    /// <summary>Reads the texts the first time they are wanted.</summary>
    internal void Open()
    {
        if (_text.Text.Length == 0)
        {
            _text.Text = Read("LICENSE.txt") + "\n\n\n" + Read("THIRD-PARTY-NOTICES.txt");
        }

        _text.ScrollToHome();
    }

    internal static string Read(string name)
    {
        using var stream = typeof(LicenseView).Assembly.GetManifestResourceStream(name) ?? throw new FileNotFoundException(name);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Trim();
    }
}
