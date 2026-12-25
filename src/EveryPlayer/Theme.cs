using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using EveryPlayer.Core;

namespace EveryPlayer;

/// <summary>
/// Colours for everything we draw. They follow the Windows mode (the one the taskbar uses), not the app mode,
/// because the mini player sits on the taskbar and has to be readable against it.
/// </summary>
internal static class Theme
{
    private static bool? _isLight;
    private static Color _accent;

    public static bool IsLight => _isLight ?? true;

    /// <summary>Re-reads the system theme; returns true when the brushes were replaced.</summary>
    public static bool Refresh()
    {
        var light = ReadSystemUsesLightTheme();
        var accent = SystemParameters.WindowGlassColor;
        if (_isLight == light && _accent == accent)
        {
            return false;
        }

        Apply(light, accent);
        return true;
    }

    private static bool ReadSystemUsesLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("SystemUsesLightTheme") is not int value || value != 0;
        }
        catch (Exception)
        {
            return true;
        }
    }

    /// <summary>Replaces the theme brushes (also used directly by the render tests to pick a theme).</summary>
    internal static void Apply(bool light, Color accent)
    {
        _isLight = light;
        _accent = accent;
        var ink = light ? Colors.Black : Colors.White;

        Set("Fg", WithAlpha(ink, light ? 0xE4 : 0xFF));
        Set("FgDim", WithAlpha(ink, light ? 0x9E : 0xC5));
        Set("Hover", WithAlpha(ink, light ? 0x12 : 0x18));
        Set("Pressed", WithAlpha(ink, light ? 0x0A : 0x0E));
        Set("Rail", WithAlpha(ink, light ? 0x30 : 0x40));
        Set("Stroke", WithAlpha(ink, light ? 0x1A : 0x24));
        Set("FlyoutBg", light ? Color.FromRgb(0xF3, 0xF3, 0xF3) : Color.FromRgb(0x2C, 0x2C, 0x2C));
        Set("CardBg", light ? Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x0D, 0xFF, 0xFF, 0xFF));

        // Keep the accent readable: darker on light surfaces, lighter on dark ones.
        var tuned = light ? Blend(accent, Colors.Black, 0.15) : Blend(accent, Colors.White, 0.45);
        tuned.A = 0xFF;
        Set("Accent", tuned);
        Set("AccentFill", tuned);
        Set("AccentSoft", WithAlpha(tuned, light ? 0x1C : 0x2C));
        Application.Current.Resources["AccentGlow"] = tuned;
        Set("OnAccent", light ? Colors.White : Colors.Black);
        Set("GlowLeft", Colors.Transparent);
        Set("GlowRight", Colors.Transparent);
    }

    /// <summary>Colours that a cover replaces. Texts, lines and hover plates stay those of the Windows theme.</summary>
    private static readonly string[] CoverKeys =
        ["FlyoutBg", "GlowLeft", "GlowRight", "Accent", "AccentFill", "AccentSoft", "AccentGlow", "OnAccent"];

    /// <summary>
    /// Gives one window the colours of a cover, or back those of Windows when there is none. The window's own
    /// resources win over the application's, so the menus and the other window are not touched.
    /// </summary>
    internal static void Paint(ResourceDictionary target, CoverColors? cover)
    {
        if (cover is not { } colors)
        {
            foreach (var key in CoverKeys)
            {
                target.Remove(key);
            }

            return;
        }

        var theme = CoverTheme.Create(colors, IsLight);
        var accent = ToColor(theme.Accent);
        target["FlyoutBg"] = Frozen(new SolidColorBrush(ToColor(theme.Background)));
        target["GlowLeft"] = Glow(theme.GlowLeft, new Point(0, 0));
        target["GlowRight"] = Glow(theme.GlowRight, new Point(1, 0));
        target["Accent"] = Frozen(new SolidColorBrush(accent));
        target["AccentFill"] = Frozen(new LinearGradientBrush(ToColor(theme.AccentEnd), accent, 0));
        target["AccentSoft"] = Frozen(new SolidColorBrush(WithAlpha(accent, IsLight ? 0x1C : 0x2C)));
        target["AccentGlow"] = accent;
        target["OnAccent"] = Frozen(new SolidColorBrush(ToColor(theme.OnAccent)));

        static Brush Glow(Rgb color, Point corner) => Frozen(new RadialGradientBrush(ToColor(color), WithAlpha(ToColor(color), 0))
        {
            Center = corner,
            GradientOrigin = corner,
            RadiusX = 1.15,
            RadiusY = 0.72,
        });
    }

    internal static Color ToColor(Rgb c) => Color.FromRgb(c.R, c.G, c.B);

    private static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }

    private static void Set(string key, Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        Application.Current.Resources[key] = brush;
    }

    private static Color WithAlpha(Color c, int alpha) => Color.FromArgb((byte)alpha, c.R, c.G, c.B);

    private static Color Blend(Color a, Color b, double amount) => Color.FromRgb(
        (byte)Math.Round(a.R + (b.R - a.R) * amount),
        (byte)Math.Round(a.G + (b.G - a.G) * amount),
        (byte)Math.Round(a.B + (b.B - a.B) * amount));
}
