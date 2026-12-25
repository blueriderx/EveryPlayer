using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using EveryPlayer.Core;

namespace EveryPlayer;

/// <summary>Covers: decoding, their colours, and the drawn ones for music that has none.</summary>
internal static class Art
{
    public static BitmapSource? Decode(byte[] bytes, int width)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = width;
            image.StreamSource = new MemoryStream(bytes);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static CoverColors ColorsOf(BitmapSource image)
    {
        const int side = 40; // plenty for a palette
        var small = new TransformedBitmap(image, new ScaleTransform((double)side / image.PixelWidth, (double)side / image.PixelHeight));
        var pixels = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
        var bytes = new byte[pixels.PixelWidth * pixels.PixelHeight * 4];
        pixels.CopyPixels(bytes, pixels.PixelWidth * 4, 0);
        return CoverColors.FromPixels(bytes);
    }

    public static CoverColors ColorsFor(Track track) => CoverColors.ForName(Path.GetFileName(track.Path));

    /// <summary>The picture for music without a cover: a gradient that belongs to the file.</summary>
    public static Brush Placeholder(CoverColors colors)
    {
        var bounds = new RectangleGeometry(new Rect(0, 0, 100, 100));
        var glow = Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF);
        var brush = new DrawingBrush(new DrawingGroup
        {
            ClipGeometry = bounds,
            Children =
            {
                new GeometryDrawing(new LinearGradientBrush(Theme.ToColor(colors.Primary), Theme.ToColor(colors.Secondary), 55), null, bounds),
                new GeometryDrawing(new RadialGradientBrush(glow, Color.FromArgb(0, 0xFF, 0xFF, 0xFF)), null,
                    new EllipseGeometry(new Point(22, 14), 62, 62)),
                new GeometryDrawing(new SolidColorBrush(Color.FromArgb(0x1C, 0, 0, 0)), null,
                    new EllipseGeometry(new Point(92, 104), 58, 58)),
            },
        });
        brush.Freeze();
        return brush;
    }

    public static Brush Picture(ImageSource image)
    {
        var brush = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
        brush.Freeze();
        return brush;
    }
}

/// <summary>Small covers for the track list. They are read one at a time, and only for rows that are on screen.</summary>
internal sealed class Thumbnails(IMetadataReader reader)
{
    private const int Pixels = 88;
    private const int Capacity = 400;

    private readonly Dictionary<string, ImageSource?> _known = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _gate = new(1);

    public bool TryGet(string path, out ImageSource? image) => _known.TryGetValue(path, out image);

    /// <summary>The file has another cover now.</summary>
    public void Forget(string path) => _known.Remove(path);

    /// <summary>Call on the UI thread. <paramref name="stillWanted"/> is asked again when it is this file's turn.</summary>
    public async Task<ImageSource?> LoadAsync(string path, Func<bool> stillWanted)
    {
        await _gate.WaitAsync();
        try
        {
            if (_known.TryGetValue(path, out var known) || !stillWanted())
            {
                return known;
            }

            var bytes = await reader.ReadCoverAsync(path, Pixels);
            var image = bytes is null ? null : await Task.Run(() => Art.Decode(bytes, Pixels));
            if (_known.Count >= Capacity)
            {
                _known.Clear();
            }

            _known[path] = image;
            return image;
        }
        finally
        {
            _gate.Release();
        }
    }
}

/// <summary>The cover in a row of the track list.</summary>
public sealed class TrackThumb : Border
{
    public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(
        nameof(Track), typeof(Track), typeof(TrackThumb), new PropertyMetadata(null, (d, _) => ((TrackThumb)d).Load()));

    private readonly TextBlock _note = new()
    {
        Text = "\uEC4F",
        Foreground = Brushes.White,
        Opacity = 0.9,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
    };

    public TrackThumb()
    {
        _note.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        Child = _note;
    }

    /// <summary>Set by the app. Without it (tests) every row gets the drawn cover.</summary>
    internal static Thumbnails? Source { get; set; }

    public Track? Track
    {
        get => (Track?)GetValue(TrackProperty);
        set => SetValue(TrackProperty, value);
    }

    private async void Load()
    {
        if (Track is not { } track)
        {
            return;
        }

        try
        {
            if (Source is null || !Source.TryGet(track.Path, out var image))
            {
                Show(track, null); // right away; the real one follows
                image = Source is null ? null : await Source.LoadAsync(track.Path, () => ReferenceEquals(Track, track));
            }

            if (ReferenceEquals(Track, track))
            {
                Show(track, image);
            }
        }
        catch (Exception e)
        {
            Log.Error("thumbnail", e);
        }
    }

    private void Show(Track track, ImageSource? image)
    {
        _note.Visibility = image is null ? Visibility.Visible : Visibility.Collapsed;
        _note.FontSize = Width > 0 ? Width * 0.4 : 15;
        Background = image is null ? Art.Placeholder(Art.ColorsFor(track)) : Art.Picture(image);
    }
}

/// <summary>Three bars that dance while the music plays. They stand still when it is paused, hidden, or not wanted.</summary>
public sealed class PlayingBars : FrameworkElement
{
    public static readonly DependencyProperty IsPlayingProperty = DependencyProperty.Register(
        nameof(IsPlaying), typeof(bool), typeof(PlayingBars), new PropertyMetadata(false, (d, _) => ((PlayingBars)d).Update()));

    private const double Bar = 3, Gap = 2;
    private static readonly double[] Rest = [0.45, 0.8, 0.6];
    private static readonly double[] Seconds = [0.42, 0.56, 0.48];

    private readonly ScaleTransform[] _scales = [new(1, Rest[0]), new(1, Rest[1]), new(1, Rest[2])];
    private bool _running;

    public PlayingBars()
    {
        Width = 3 * Bar + 2 * Gap;
        Height = 14;
        foreach (var scale in _scales)
        {
            scale.CenterY = Height;
        }

        IsVisibleChanged += (_, _) => Update();
    }

    public bool IsPlaying
    {
        get => (bool)GetValue(IsPlayingProperty);
        set => SetValue(IsPlayingProperty, value);
    }

    protected override void OnRender(DrawingContext drawing)
    {
        for (var i = 0; i < _scales.Length; i++)
        {
            drawing.PushTransform(_scales[i]);
            drawing.DrawRoundedRectangle(Brushes.White, null, new Rect(i * (Bar + Gap), 0, Bar, Height), 1, 1);
            drawing.Pop();
        }
    }

    private void Update()
    {
        var run = IsPlaying && IsVisible && SystemParameters.ClientAreaAnimation;
        if (run == _running)
        {
            return;
        }

        _running = run;
        for (var i = 0; i < _scales.Length; i++)
        {
            _scales[i].BeginAnimation(ScaleTransform.ScaleYProperty, run
                ? new DoubleAnimation(0.25, 1, TimeSpan.FromSeconds(Seconds[i]))
                {
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever,
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
                }
                : null);
        }
    }
}
