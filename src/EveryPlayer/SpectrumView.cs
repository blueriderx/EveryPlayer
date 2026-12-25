using System.Windows;
using System.Windows.Media;
using EveryPlayer.Core;

namespace EveryPlayer;

/// <summary>The sound for all effects on screen: it is taken in and worked out once, however many there are.</summary>
internal static class SoundMeter
{
    private static readonly Spectrum Spectrum = new();
    private static readonly double[] Bands = new double[Spectrum.Bands];
    private static readonly double[] Wave = new double[Spectrum.WavePoints];
    private static SoundCapture? _capture;
    private static int _listeners;
    private static TimeSpan _read;

    public static void Start()
    {
        if (++_listeners == 1)
        {
            _capture = new SoundCapture(Spectrum.Add);
        }
    }

    public static void Stop()
    {
        if (--_listeners == 0 && _capture is { } capture)
        {
            _capture = null;
            Task.Run(capture.Dispose);
        }
    }

    /// <summary>The levels at this time. Whoever asks shortly after another gets the same.</summary>
    public static void Read(TimeSpan now, double[] bands, double[] wave)
    {
        if (Math.Abs((now - _read).TotalMilliseconds) > 18)
        {
            _read = now;
            Spectrum.Read(Bands, Wave);
        }

        Bands.CopyTo(bands, 0);
        Wave.CopyTo(wave, 0);
    }
}

/// <summary>
/// The effects in front of the cover, which stays visible behind them: they move with what is really being played. Nothing is listened to or
/// drawn unless it can be seen and music is playing.
/// </summary>
public sealed class SpectrumView : FrameworkElement
{
    private const double FramesPerSecond = 40;
    /// <summary>Dims the cover just enough for the effect to stand out; darker below, where most of it is.</summary>
    private static readonly Brush Veil = Freeze(new LinearGradientBrush(Color.FromArgb(0x48, 0x0C, 0x0C, 0x10), Color.FromArgb(0x88, 0x0C, 0x0C, 0x10), 90));

    /// <summary>Around everything bright, so that it can also be seen in front of a white cover.</summary>
    private static readonly Brush Edge = Freeze(new SolidColorBrush(Color.FromArgb(0x78, 0x0C, 0x0C, 0x10)));

    /// <summary>Lets a test without the rest of the app hear the music.</summary>
    internal static bool ListenInTests { get; set; }

    /// <summary>In the taskbar player: fewer and simpler parts, or nothing could be made out.</summary>
    private bool IsTiny => ActualHeight < 60;

    /// <summary>Behind the titles instead of in front of the cover: faint bars and no ground of its own, so that the text stays easy to read.</summary>
    public bool IsBackdrop { get; set; }

    /// <summary>How high the effect stands right now, for tests.</summary>
    internal double Level => _levels.Max();

    private readonly double[] _target = new double[Spectrum.Bands];
    private readonly double[] _levels = new double[Spectrum.Bands];
    private readonly double[] _peaks = new double[Spectrum.Bands];
    private readonly double[] _wave = new double[Spectrum.WavePoints];
    private bool _listening;
    private bool _drawing;
    private bool _playing;
    private CoverEffect _effect;
    private Brush? _art;
    private TimeSpan _last;

    public SpectrumView()
    {
        IsHitTestVisible = false;
        IsVisibleChanged += (_, _) => Update();
    }

    /// <summary>What to show and whether anything is playing.</summary>
    internal void Set(CoverEffect effect, bool playing, Brush? art)
    {
        if (effect == _effect && playing == _playing && ReferenceEquals(art, _art))
        {
            return;
        }

        (_effect, _playing, _art) = (effect, playing, art);
        Visibility = effect == CoverEffect.Cover ? Visibility.Collapsed : Visibility.Visible;
        Update();
        InvalidateVisual();
    }

    private void Update()
    {
        var listen = _playing && IsVisible && (!App.Headless || ListenInTests);
        if (listen != _listening)
        {
            _listening = listen;
            if (listen)
            {
                SoundMeter.Start();
            }
            else
            {
                SoundMeter.Stop();
            }
        }

        if (listen && !_drawing)
        {
            _drawing = true;
            CompositionTarget.Rendering += OnRendering;
        }
        else if (!IsVisible)
        {
            StopDrawing();
        }
    }

    private void StopDrawing()
    {
        if (_drawing)
        {
            _drawing = false;
            CompositionTarget.Rendering -= OnRendering;
        }
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        var seconds = (now - _last).TotalSeconds;
        if (seconds < 1 / (IsTiny ? 25 : FramesPerSecond) - 0.004)
        {
            return;
        }

        _last = now;
        SoundMeter.Read(now, _target, _wave);
        if (!Advance(Math.Min(seconds, 0.1)) && !_playing)
        {
            StopDrawing(); // everything has come to rest
        }

        InvalidateVisual();
    }

    /// <summary>Quick to rise and slow to fall, as the eye expects it. False when nothing moves any more.</summary>
    private bool Advance(double seconds)
    {
        var moving = false;
        for (var i = 0; i < _levels.Length; i++)
        {
            _levels[i] = _target[i] > _levels[i]
                ? _levels[i] + (_target[i] - _levels[i]) * Math.Min(1, seconds * 28)
                : Math.Max(_target[i], _levels[i] - seconds * 1.7);
            _peaks[i] = Math.Max(_levels[i], _peaks[i] - seconds * 0.45);
            moving |= _peaks[i] > 0.002;
        }

        return moving;
    }

    /// <summary>For the tests: one still picture.</summary>
    internal void Show(IReadOnlyList<double> levels, IReadOnlyList<double> wave)
    {
        for (var i = 0; i < _levels.Length; i++)
        {
            _levels[i] = levels[i];
            _peaks[i] = Math.Min(1, levels[i] + 0.06);
        }

        for (var i = 0; i < _wave.Length; i++)
        {
            _wave[i] = wave[i];
        }

        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        var (width, height) = (ActualWidth, ActualHeight);
        if (_effect == CoverEffect.Cover || width < 20 || height < 20)
        {
            return;
        }

        if (IsBackdrop)
        {
            DrawBackdrop(drawing, width, height);
            return;
        }

        drawing.DrawRoundedRectangle(Veil, null, new Rect(0, 0, width, height), IsTiny ? 4 : 14, IsTiny ? 4 : 14);
        var accent = Lighten((TryFindResource("Accent") as SolidColorBrush)?.Color ?? Colors.White);
        var margin = IsTiny ? 3 : Math.Clamp(Math.Min(width, height) * 0.09, 9, 40);
        var area = new Rect(margin, margin, width - 2 * margin, height - 2 * margin);
        switch (_effect)
        {
            case CoverEffect.Bars:
                DrawBars(drawing, area, accent);
                break;
            case CoverEffect.Led:
                DrawLed(drawing, area, accent);
                break;
            case CoverEffect.Wave:
                DrawWave(drawing, area, accent);
                break;
            case CoverEffect.Ring:
                DrawRing(drawing, new Point(width / 2, height / 2), Math.Min(area.Width, area.Height) / 2, accent);
                break;
        }
    }

    private void DrawBackdrop(DrawingContext drawing, double width, double height)
    {
        var accent = (TryFindResource("Accent") as SolidColorBrush)?.Color ?? Colors.White;
        Color Faint(byte alpha) => Color.FromArgb(alpha, accent.R, accent.G, accent.B);
        if (_effect == CoverEffect.Wave)
        {
            foreach (var side in new[] { -1, 1 })
            {
                var pen = new Pen(Freeze(new SolidColorBrush(Faint((byte)(side < 0 ? 0x38 : 0x68)))), 2.5) { LineJoin = PenLineJoin.Round };
                pen.Freeze();
                drawing.DrawGeometry(null, pen, WaveLine(new Rect(0, 0, width, height), side * height * 0.42));
            }

            return;
        }

        var fill = Freeze(new LinearGradientBrush(Faint(0x1C), Faint(0x58), new Point(0, 0), new Point(0, height)) { MappingMode = BrushMappingMode.Absolute });
        var led = _effect == CoverEffect.Led;
        var count = Count(width / (led ? 13 : 9), led ? 12 : 16);
        var step = width / count;
        var rows = Math.Max(6, (int)(height / 8));
        var stepY = height / rows;
        for (var i = 0; i < count; i++)
        {
            var level = Group(_levels, i, count) * height;
            if (led)
            {
                for (var row = 0; row < (int)Math.Round(level / stepY); row++)
                {
                    drawing.DrawRectangle(fill, null, new Rect(i * step + step * 0.1, height - (row + 1) * stepY + stepY * 0.16, step * 0.8, stepY * 0.68));
                }
            }
            else if (level > 1)
            {
                drawing.DrawRoundedRectangle(fill, null, new Rect(i * step + step * 0.14, height - level, step * 0.72, level), 2, 2);
            }
        }
    }

    private void DrawBars(DrawingContext drawing, Rect area, Color accent)
    {
        var count = IsTiny ? 5 : Count(area.Width / 10, 12);
        var step = area.Width / count;
        var bar = step * 0.68;
        var fill = Freeze(new LinearGradientBrush(Colors.White, accent, new Point(0, area.Top), new Point(0, area.Bottom)) { MappingMode = BrushMappingMode.Absolute });
        var cap = Freeze(new SolidColorBrush(Color.FromArgb(0xD0, 0xFF, 0xFF, 0xFF)));
        for (var i = 0; i < count; i++)
        {
            var x = area.Left + i * step + (step - bar) / 2;
            var height = Math.Max(2, Group(_levels, i, count) * (area.Height - 5));
            drawing.DrawRoundedRectangle(Edge, null, new Rect(x - 1, area.Bottom - height - 1, bar + 2, height + 2), Math.Min(bar / 2, 4), Math.Min(bar / 2, 4));
            drawing.DrawRoundedRectangle(fill, null, new Rect(x, area.Bottom - height, bar, height), Math.Min(bar / 2, 3), Math.Min(bar / 2, 3));
            var peak = Group(_peaks, i, count) * (area.Height - 5);
            if (peak > 3)
            {
                drawing.DrawRectangle(Edge, null, new Rect(x - 1, area.Bottom - peak - 5, bar + 2, 3.5));
                drawing.DrawRectangle(cap, null, new Rect(x, area.Bottom - peak - 4, bar, 1.5));
            }
        }
    }

    private void DrawLed(DrawingContext drawing, Rect area, Color accent)
    {
        var count = IsTiny ? 5 : Count(area.Width / 13, 10);
        var rows = IsTiny ? 6 : Math.Clamp((int)(area.Height / 8), 8, 26);
        var (stepX, stepY) = (area.Width / count, area.Height / rows);
        var off = Freeze(new SolidColorBrush(Color.FromArgb(0x58, 0x0C, 0x0C, 0x10)));
        var on = Freeze(new SolidColorBrush(accent));
        var high = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0xC8, 0x3D)));
        var top = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0x5A, 0x52)));
        for (var i = 0; i < count; i++)
        {
            var lit = (int)Math.Round(Group(_levels, i, count) * rows);
            var peak = (int)Math.Round(Group(_peaks, i, count) * rows);
            for (var row = 0; row < rows; row++)
            {
                var brush = row >= lit && !(row == peak - 1 && peak > 1) ? off : row >= rows * 0.88 ? top : row >= rows * 0.68 ? high : on;
                var cell = new Rect(area.Left + i * stepX + stepX * 0.1, area.Bottom - (row + 1) * stepY + stepY * 0.16, stepX * 0.8, stepY * 0.68);
                if (brush != off && !IsTiny)
                {
                    drawing.DrawRectangle(Edge, null, Rect.Inflate(cell, 1, 1));
                }

                drawing.DrawRectangle(brush, null, cell);
            }
        }
    }

    private StreamGeometry WaveLine(Rect area, double size)
    {
        var line = new StreamGeometry();
        using (var context = line.Open())
        {
            for (var i = 0; i < _wave.Length; i++)
            {
                // Calm at both ends, so that the line does not break off at the edge.
                var calm = Math.Sin(Math.PI * i / (_wave.Length - 1));
                var point = new Point(area.Left + area.Width * i / (_wave.Length - 1), area.Top + area.Height / 2 - _wave[i] * calm * size);
                if (i == 0)
                {
                    context.BeginFigure(point, false, false);
                }
                else
                {
                    context.LineTo(point, true, true);
                }
            }
        }

        line.Freeze();
        return line;
    }

    private void DrawWave(DrawingContext drawing, Rect area, Color accent)
    {
        for (var layer = IsTiny ? 1 : 2; layer >= 0; layer--)
        {
            var size = (1 - layer * 0.3) * area.Height * 0.46;
            var line = WaveLine(area, size * (layer == 1 ? -1 : 1));
            var color = layer == 0 ? Colors.White : accent;
            var pen = new Pen(Freeze(new SolidColorBrush(Color.FromArgb((byte)(0xF0 - layer * 0x48), color.R, color.G, color.B))), Math.Clamp(area.Width / 110, 1.5, 3.5))
            {
                LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round,
            };
            pen.Freeze();
            var edge = new Pen(Edge, pen.Thickness + 2.5) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            edge.Freeze();
            drawing.DrawGeometry(null, edge, line);
            drawing.DrawGeometry(null, pen, line);
        }
    }

    private void DrawRing(DrawingContext drawing, Point centre, double radius, Color accent)
    {
        var inner = radius * 0.56;
        var beat = 1 + 0.06 * _levels.Take(8).Average(); // the cover breathes with the bass
        drawing.DrawEllipse(_art ?? Freeze(new SolidColorBrush(accent)), null, centre, inner * 0.9 * beat, inner * 0.9 * beat);
        var count = IsTiny ? 9 : Count(radius * Math.PI / 6, 20);
        var pen = new Pen(Freeze(new SolidColorBrush(accent)), Math.Clamp(inner * Math.PI / count * 0.6, 1.5, 7)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        var edge = new Pen(Edge, pen.Thickness + 2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        edge.Freeze();

        // Low notes at the bottom, high ones at the top, the same on both sides.
        for (var i = 0; i < count; i++)
        {
            var length = Math.Max(1, Group(_levels, i, count) * (radius - inner * 1.08));
            foreach (var side in new[] { -1, 1 })
            {
                var angle = Math.PI / 2 + side * Math.PI * (i + 0.5) / count;
                var direction = new Vector(Math.Cos(angle), Math.Sin(angle));
                var (from, to) = (centre + direction * inner * 1.08, centre + direction * (inner * 1.08 + length));
                drawing.DrawLine(edge, from, to);
                drawing.DrawLine(pen, from, to);
            }
        }
    }

    private static int Count(double fits, int least) => Math.Clamp((int)fits, least, Spectrum.Bands);

    private static double Group(double[] bands, int index, int count)
    {
        var (from, to) = (index * bands.Length / count, Math.Max(index * bands.Length / count + 1, (index + 1) * bands.Length / count));
        var most = 0.0;
        for (var i = from; i < to; i++)
        {
            most = Math.Max(most, bands[i]);
        }

        return most;
    }

    /// <summary>The ground is dark in both themes, so a dark accent has to be made lighter.</summary>
    private static Color Lighten(Color c)
    {
        var light = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255;
        var add = Math.Max(0, 0.8 - light);
        byte Up(byte v) => (byte)(v + (255 - v) * add);
        return Color.FromRgb(Up(c.R), Up(c.G), Up(c.B));
    }

    private static Brush Freeze(Brush brush)
    {
        brush.Freeze();
        return brush;
    }
}
