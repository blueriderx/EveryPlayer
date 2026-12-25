using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EveryPlayer.Core;

namespace EveryPlayer.Tests;

/// <summary>
/// Makes the Microsoft Store screenshots: the real windows, drawn on a plain desktop with made-up songs, so that
/// nothing from anybody's PC is in them. Called by <see cref="RenderTests"/> when EVERYPLAYER_STORE_DIR is set.
/// </summary>
internal static class StoreScreenshots
{
    private const double Width = 1280, Height = 720, Scale = 1.5; // 1920 x 1080 pixels
    private const double Taskbar = 48;

    public static void Render(App app, string directory)
    {
        Directory.CreateDirectory(directory);
        var cover = MakeCover();
        app.SetArt(cover, Art.ColorsOf(cover));

        foreach (var korean in new[] { true, false })
        {
            S.Korean = korean;
            app.Player = MakePlayer(korean);
            app.SetCoverEffect(CoverEffect.Cover);
            app.Settings.TitleEffect = CoverEffect.Bars;
            var language = korean ? "ko" : "en";
            Shot(app, light: false, equalizer: false, Path.Combine(directory, $"{language}-1-playlist-dark.png"));
            Shot(app, light: true, equalizer: false, Path.Combine(directory, $"{language}-2-playlist-light.png"));
            Shot(app, light: false, equalizer: true, Path.Combine(directory, $"{language}-3-equalizer.png"));
        }
    }

    private static PlayerController MakePlayer(bool korean)
    {
        (string Title, string Artist, int Seconds)[] songs = korean
            ? [("새벽 산책", "푸른 창가", 222), ("비 오는 골목", "작은 오후", 198), ("Slow Tide", "Paper Harbor", 251), ("별이 머무는 자리", "푸른 창가", 235),
               ("Northern Line", "Quiet Atlas", 187), ("여름의 끝", "작은 오후", 264), ("Glass Garden", "Paper Harbor", 209), ("돌아오는 길", "푸른 창가", 243)]
            : [("Morning Walk", "Blue Window", 222), ("Rainy Alley", "Small Afternoon", 198), ("Slow Tide", "Paper Harbor", 251), ("Where Stars Stay", "Blue Window", 235),
               ("Northern Line", "Quiet Atlas", 187), ("End of Summer", "Small Afternoon", 264), ("Glass Garden", "Paper Harbor", 209), ("The Way Back", "Blue Window", 243)];

        var engine = new FakeEngine();
        var player = new PlayerController(engine, new Playlist(new Random(1)), new FakeMetadata());
        player.AddPaths(songs.Select((_, i) => $@"C:\music\{i}.mp3"), play: false);
        for (var i = 0; i < songs.Length; i++)
        {
            var track = player.Playlist.Tracks[i];
            track.Title = songs[i].Title;
            track.Artist = songs[i].Artist;
            track.Album = korean ? "창밖의 계절" : "Seasons Outside";
            track.Duration = TimeSpan.FromSeconds(songs[i].Seconds);
        }

        player.Playlist.Repeat = RepeatMode.All;
        player.Volume = 0.6;
        player.Play(player.Playlist.Tracks[0]);
        engine.CompleteOpen(TimeSpan.FromSeconds(songs[0].Seconds));
        engine.Position = TimeSpan.FromSeconds(84);
        return player;
    }

    private static void Shot(App app, bool light, bool equalizer, string path)
    {
        Theme.Apply(light, Color.FromRgb(0x00, 0x78, 0xD4));
        var bar = new BarWindow(app);
        bar.UpdateState();
        var barImage = Draw((FrameworkElement)bar.Content, new Size(300, Taskbar), null);

        var flyout = new PlayerWindow(app);
        flyout.UpdateState();

        // A window that is not on screen does not follow the position, so set what it would show.
        flyout.SeekSlider.Maximum = app.Player.Duration.TotalSeconds;
        flyout.SeekSlider.Value = app.Player.Position.TotalSeconds;
        flyout.PositionText.Text = TimeFormat.Short(app.Player.Position);
        flyout.DurationText.Text = TimeFormat.Short(app.Player.Duration);
        if (equalizer)
        {
            flyout.OpenEqualizer();
        }

        var popup = (FrameworkElement)flyout.Content;
        var size = new Size(400, 620);
        Draw(popup, size, flyout.Background);
        ((SpectrumView)flyout.FindName("TitleEffects")).Show(
            [.. Enumerable.Range(0, Spectrum.Bands).Select(i => (0.75 - 0.45 * i / Spectrum.Bands) * (0.65 + 0.35 * Math.Sin(i * 1.7)))],
            new double[Spectrum.WavePoints]);
        var popupImage = Draw(popup, size, flyout.Background);
        const double barLeft = 860;
        var popupLeft = barLeft - 40;
        var popupTop = Height - Taskbar - 12 - popupImage.Height;

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var desktop = light
                ? new LinearGradientBrush(Color.FromRgb(0xCF, 0xE4, 0xFA), Color.FromRgb(0xE9, 0xDD, 0xFB), 35)
                : new LinearGradientBrush(Color.FromRgb(0x14, 0x24, 0x4A), Color.FromRgb(0x3B, 0x1F, 0x5E), 35);
            dc.DrawRectangle(desktop, null, new Rect(0, 0, Width, Height));
            var strip = new SolidColorBrush(light ? Color.FromRgb(0xEE, 0xF3, 0xF9) : Color.FromRgb(0x1C, 0x20, 0x26));
            dc.DrawRectangle(strip, null, new Rect(0, Height - Taskbar, Width, Taskbar));

            for (var i = 6; i > 0; i--) // soft shadow
            {
                var r = new Rect(popupLeft - i * 2, popupTop - i * 2 + 4, popupImage.Width + i * 4, popupImage.Height + i * 4);
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(10, 0, 0, 0)), null, r, 10 + i, 10 + i);
            }

            var popupRect = new Rect(popupLeft, popupTop, popupImage.Width, popupImage.Height);
            dc.PushClip(new RectangleGeometry(popupRect, 8, 8));
            dc.DrawImage(popupImage, popupRect);
            dc.Pop();
            dc.DrawImage(barImage, new Rect(barLeft, Height - Taskbar, 300, Taskbar));

            var (headline, line) = (equalizer, light) switch
            {
                (true, _) => S.Korean ? ("내 귀에\n맞는 소리", "이퀄라이저, 재생 속도, 구간 반복, 크로스페이드") : ("Sound the way\nyou like it", "Equalizer, playback speed, A-B repeat and crossfade"),
                (_, true) => S.Korean ? ("앨범 커버 색으로\n물드는 화면", "재생목록, 폴더, 가사, 스트리밍을 한 창에서") : ("Takes on the colors\nof the album cover", "Playlists, folders, lyrics and streaming in one window"),
                _ => S.Korean ? ("작업표시줄에서\n바로 재생", "음악, 영상, 라디오, 유튜브까지") : ("Play it all,\nright on the taskbar", "Music, videos, radio and YouTube"),
            };
            var ink = light ? Color.FromRgb(0x1B, 0x23, 0x3A) : Colors.White;
            dc.DrawText(Text(headline, 50, FontWeights.SemiBold, ink), new Point(84, 232));
            dc.DrawText(Text(line, 21, FontWeights.Normal, Color.FromArgb(0xC8, ink.R, ink.G, ink.B)), new Point(86, 392));
        }

        Write(visual, new Size(Width, Height), path);
    }

    private static FormattedText Text(string text, double size, FontWeight weight, Color color) => new(
        text, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
        new Typeface(new FontFamily(S.Korean ? "Malgun Gothic" : "Segoe UI"), FontStyles.Normal, weight, FontStretches.Normal),
        size, new SolidColorBrush(color), Scale);

    private static BitmapSource Draw(FrameworkElement element, Size available, Brush? background)
    {
        var size = available;
        for (var pass = 0; pass < 2; pass++)
        {
            element.Measure(available);
            size = double.IsInfinity(available.Width) ? element.DesiredSize : available;
            element.Arrange(new Rect(size));
            element.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        }

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(background, null, new Rect(size));
            dc.DrawRectangle(new VisualBrush(element) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(size) }, null, new Rect(size));
        }

        return ToBitmap(visual, size);
    }

    private static RenderTargetBitmap ToBitmap(Visual visual, Size size)
    {
        var bitmap = new RenderTargetBitmap(
            (int)Math.Round(size.Width * Scale), (int)Math.Round(size.Height * Scale), 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        return bitmap;
    }

    private static void Write(Visual visual, Size size, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(ToBitmap(visual, size)));
        using var file = File.Create(path);
        encoder.Save(file);
    }

    internal static BitmapSource MakeCover()
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0xFF, 0x9A, 0x6B), Color.FromRgb(0x5B, 0x4B, 0xC4), 80), null, new Rect(0, 0, 160, 160));
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0xFF, 0xE3, 0xB0)), null, new Point(104, 62), 24, 24);
            dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(0x2E, 0x2A, 0x6B)), null, Geometry.Parse("M0,118 C40,84 70,112 100,98 S150,92 160,104 L160,160 L0,160 Z"));
        }

        return ToBitmap(visual, new Size(160, 160));
    }
}
