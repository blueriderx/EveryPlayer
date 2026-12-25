using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using EveryPlayer.Core;

namespace EveryPlayer;

/// <summary>Changes the tags of one or several files, inside the player window. Only fields that are changed are written.</summary>
internal sealed class TagView : UserControl
{
    private const long LargestPicture = 20_000_000;

    private readonly App _app;
    private readonly TextBlock _files = new() { FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(2, 0, 0, 10) };
    private readonly TextBlock _status = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
    private readonly Border _cover = new() { Width = 104, Height = 104, CornerRadius = new CornerRadius(12) };
    private readonly TextBlock _coverText = new() { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(8), VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _noCover;
    private readonly Button _save;
    private readonly List<Field> _fields = [];
    private readonly Field _title, _artist, _album, _albumArtist, _genre, _year, _number;
    private List<Track> _tracks = [];
    private byte[]? _newCover; // null: as it is

    private sealed record Field(TextBox Box, TextBlock Hint, FrameworkElement Whole)
    {
        public string Before { get; set; } = "";

        /// <summary>The new text, or null when it was left alone.</summary>
        public string? Change => Box.Text == Before ? null : Box.Text;
    }

    public TagView(App app)
    {
        _app = app;
        Focusable = false;
        var back = new Button { Content = "\uE72B", ToolTip = S.Back, Margin = new Thickness(-6, 0, 4, 0) }.With(StyleProperty, "IconButton");
        back.Click += (_, _) => Closed?.Invoke();
        var title = new DockPanel
        {
            Margin = new Thickness(0, 0, 10, 4),
            Children = { back, new TextBlock { Text = S.EditTags, FontSize = 18, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center } },
        };
        _files.SetResourceReference(TextBlock.ForegroundProperty, "FgDim");
        _coverText.SetResourceReference(TextBlock.ForegroundProperty, "FgDim");
        _cover.SetResourceReference(Border.BackgroundProperty, "Hover");
        _cover.Child = _coverText;

        var choose = Pill(S.ChooseCover, ChooseCover);
        _noCover = Pill(S.RemoveCover, () => SetCover([]));
        _noCover.Margin = new Thickness(0, 8, 0, 0);
        var picture = new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12),
            Children = { _cover, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0), Children = { choose, _noCover } } },
        };

        _title = Add(S.TagTitle);
        _artist = Add(S.TagArtist);
        _album = Add(S.TagAlbum);
        _albumArtist = Add(S.TagAlbumArtist);
        _genre = Add(S.TagGenre);
        _year = Add(S.TagYear, 4);
        _number = Add(S.TagNumber, 3);
        var pair = new Grid { ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = new GridLength(10) }, new ColumnDefinition() } };
        Grid.SetColumn(_number.Whole, 2);
        pair.Children.Add(_year.Whole);
        pair.Children.Add(_number.Whole);
        var form = new StackPanel { Margin = new Thickness(0, 0, 12, 0), Children = { _files, picture, _title.Whole, _artist.Whole, _album.Whole, _albumArtist.Whole, _genre.Whole, pair } };
        var viewer = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = form };
        viewer.Resources.Add(typeof(System.Windows.Controls.Primitives.ScrollBar),
            new Style(typeof(System.Windows.Controls.Primitives.ScrollBar), (Style)Application.Current.Resources["ThinScrollBar"]));

        _save = Pill(S.SaveTags, Save);
        _save.SetResourceReference(BackgroundProperty, "Accent");
        _save.SetResourceReference(ForegroundProperty, "OnAccent");
        var bottom = new DockPanel { Margin = new Thickness(0, 10, 0, 0), Children = { _save, _status } };

        var root = new DockPanel();
        DockPanel.SetDock(title, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(title);
        root.Children.Add(bottom);
        root.Children.Add(viewer);
        Content = root;
    }

    public event Action? Closed;

    /// <summary>Shows what is in the files.</summary>
    public async void Edit(IReadOnlyList<Track> tracks)
    {
        _tracks = [.. tracks];
        _status.Text = "";
        _save.IsEnabled = false;
        _files.Text = tracks.Count == 1 ? Path.GetFileName(tracks[0].Path) : S.TrackCount(tracks.Count);
        _files.ToolTip = string.Join("\n", tracks.Take(20).Select(t => t.Path));
        if (_tracks.Count == 0)
        {
            return;
        }

        try
        {
            var wanted = _tracks;
            var values = await Task.Run(() => wanted.Select(t => TagEditor.Read(t.Path)).ToList());
            if (ReferenceEquals(wanted, _tracks))
            {
                Fill(values);
            }
        }
        catch (Exception e)
        {
            Log.Error("read tags", e);
            Fill([new TagValues()]);
            _save.IsEnabled = false;
            _status.Text = S.TagsUnreadable;
        }
    }

    internal void Fill(IReadOnlyList<TagValues> values)
    {
        foreach (var (field, read) in new (Field, Func<TagValues, string?>)[]
        {
            (_title, v => v.Title), (_artist, v => v.Artist), (_album, v => v.Album), (_albumArtist, v => v.AlbumArtist), (_genre, v => v.Genre),
            (_year, v => Number(v.Year)), (_number, v => Number(v.Number)),
        })
        {
            var texts = values.Select(v => read(v) ?? "").Distinct().ToList();
            field.Before = texts.Count == 1 ? texts[0] : "";
            field.Box.Text = field.Before;
            field.Hint.Text = texts.Count == 1 ? "" : S.SeveralValues;
        }

        // Each file has its own name and number.
        _title.Whole.IsEnabled = _number.Whole.IsEnabled = values.Count == 1;
        _title.Whole.Opacity = _number.Whole.Opacity = values.Count == 1 ? 1 : 0.5;
        _newCover = null;
        var first = values[0].Cover ?? [];
        var same = values.All(v => (v.Cover ?? []).AsSpan().SequenceEqual(first));
        ShowCover(same ? first : [], same ? S.NoCover : S.SeveralValues);
        _noCover.IsEnabled = !same || first.Length > 0;
        _save.IsEnabled = true;

        static string? Number(uint? n) => n is null or 0 ? null : n.Value.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Everything that was changed, or null when a number is not one.</summary>
    internal TagValues? Changes()
    {
        if (!TryNumber(_year, out var year) || !TryNumber(_number, out var number))
        {
            return null;
        }

        return new TagValues
        {
            Title = _title.Change, Artist = _artist.Change, Album = _album.Change, AlbumArtist = _albumArtist.Change, Genre = _genre.Change,
            Year = year, Number = number, Cover = _newCover,
        };

        static bool TryNumber(Field field, out uint? value)
        {
            value = null;
            if (field.Change is not { } text)
            {
                return true;
            }

            var ok = uint.TryParse(text.Trim().Length == 0 ? "0" : text, NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out var n);
            value = n;
            return ok;
        }
    }

    private async void Save()
    {
        if (Changes() is not { } change)
        {
            _status.Text = S.TagsNumber;
            return;
        }

        if (change == new TagValues())
        {
            _status.Text = S.TagsNothing;
            return;
        }

        _save.IsEnabled = false;
        _status.Text = S.TagsSaving;
        var tracks = _tracks;
        var failed = await _app.WriteTagsAsync(tracks, change);
        if (!ReferenceEquals(tracks, _tracks))
        {
            return; // others are being edited by now
        }

        if (failed.Count < tracks.Count)
        {
            Edit(tracks);
        }

        _save.IsEnabled = true;
        _status.Text = failed.Count == 0 ? S.TagsSaved(tracks.Count) : S.TagsFailed(failed.Count, Path.GetFileName(failed[0]));
    }

    private void ChooseCover()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = S.ChooseCover, Filter = S.Pictures + "|*.jpg;*.jpeg;*.png" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true)
        {
            return;
        }

        try
        {
            var bytes = new FileInfo(dialog.FileName).Length <= LargestPicture ? File.ReadAllBytes(dialog.FileName) : [];
            if (bytes.Length == 0 || Art.Decode(bytes, 200) is null)
            {
                _status.Text = S.PictureUnusable;
                return;
            }

            SetCover(bytes);
            _status.Text = "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _status.Text = S.PictureUnusable;
        }
    }

    internal void SetCover(byte[] picture)
    {
        _newCover = picture;
        ShowCover(picture, S.NoCover);
        _noCover.IsEnabled = picture.Length > 0;
    }

    private void ShowCover(byte[] picture, string otherwise)
    {
        var image = picture.Length == 0 ? null : Art.Decode(picture, 220);
        _coverText.Text = image is null ? otherwise : "";
        if (image is null)
        {
            _cover.SetResourceReference(Border.BackgroundProperty, "Hover");
        }
        else
        {
            _cover.Background = Art.Picture(image);
        }
    }

    private Field Add(string name, int length = 0)
    {
        var box = new TextBox { BorderThickness = default, Background = Brushes.Transparent, Padding = new Thickness(8, 5, 8, 6), FontSize = 13, MaxLength = length }
            .With(ForegroundProperty, "Fg").With(System.Windows.Controls.Primitives.TextBoxBase.CaretBrushProperty, "Fg")
            .With(System.Windows.Controls.Primitives.TextBoxBase.SelectionBrushProperty, "Accent");
        box.Template = PlainTemplate;
        AutomationProperties.SetName(box, name);
        var hint = new TextBlock { IsHitTestVisible = false, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, FontSize = 12.5 }
            .With(TextBlock.ForegroundProperty, "FgDim");
        box.TextChanged += (_, _) => hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && _save.IsEnabled)
            {
                e.Handled = true;
                Save();
            }
        };
        var plate = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Child = new Grid { Children = { hint, box } } }
            .With(Border.BackgroundProperty, "CardBg").With(Border.BorderBrushProperty, "Stroke");
        box.GotKeyboardFocus += (_, _) => plate.SetResourceReference(Border.BorderBrushProperty, "Accent");
        box.LostKeyboardFocus += (_, _) => plate.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        var whole = new StackPanel
        {
            Margin = new Thickness(0, 0, 0, 9),
            Children = { new TextBlock { Text = name, FontSize = 11.5, Margin = new Thickness(2, 0, 0, 3) }.With(TextBlock.ForegroundProperty, "FgDim"), plate },
        };
        var field = new Field(box, hint, whole);
        _fields.Add(field);
        return field;
    }

    /// <summary>Only the text; the frame around it is drawn by the field.</summary>
    private static readonly ControlTemplate PlainTemplate = CreatePlainTemplate();

    private static ControlTemplate CreatePlainTemplate()
    {
        var host = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
        host.SetValue(FocusableProperty, false);
        return new ControlTemplate(typeof(TextBox)) { VisualTree = host };
    }

    private static Button Pill(string text, Action action)
    {
        var button = new Button { Content = text, Padding = new Thickness(14, 0, 14, 0) }.With(StyleProperty, "PillButton");
        button.Click += (_, _) => action();
        return button;
    }
}
