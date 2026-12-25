using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using EveryPlayer.Core;

namespace EveryPlayer;

/// <summary>What helps to play along: the speed, and a part of the track over and over.</summary>
public sealed partial class PlayerWindow
{
    private const double ThumbWidth = 16;
    private static readonly double[] Speeds = [0.5, 0.6, 0.7, 0.75, 0.8, 0.9, 1, 1.1, 1.25, 1.5, 2];

    internal static string SpeedText(double speed) => speed.ToString("0.##", CultureInfo.CurrentCulture) + "×";

    private void Speed_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = SpeedButton, Placement = PlacementMode.Bottom };
        foreach (var speed in Speeds)
        {
            var item = new MenuItem { Header = SpeedText(speed), IsChecked = Math.Abs(Player.Speed - speed) < 0.001 };
            item.Click += (_, _) => Player.Speed = speed;
            menu.Items.Add(item);
        }

        menu.IsOpen = true;
    }

    private void Speed_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        Player.Speed += Math.Sign(e.Delta) * 0.05;
    }

    private void Loop_Click(object sender, RoutedEventArgs e) => Player.NextLoopStep();

    private void Loop_RightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        Player.ClearLoop();
    }

    private void UpdatePractice()
    {
        var usable = Player.Current is not null and not { IsLive: true };
        SpeedButton.IsEnabled = LoopButton.IsEnabled = usable;
        SpeedButton.Content = SpeedText(Player.Speed);
        SpeedButton.Tag = Player.Speed == 1 ? null : "True";
        LoopButton.Content = Player.LoopStart is null ? "A-B" : Player.LoopEnd is null ? "A-…" : "A-B";
        LoopButton.Tag = Player.LoopStart is null ? null : "True";
        LoopButton.ToolTip = Player.LoopStart is not { } a ? S.LoopOff
            : Player.LoopEnd is not { } b ? S.LoopA(TimeFormat.Short(a))
            : S.LoopOn(TimeFormat.Short(a), TimeFormat.Short(b));
        PlaceLoopMarks();
    }

    /// <summary>The part between A and B, on the seek bar.</summary>
    private void PlaceLoopMarks()
    {
        var total = Player.Duration.TotalSeconds;
        var room = SeekSlider.ActualWidth - ThumbWidth;
        if (Player.LoopStart is not { } a || total <= 0 || room <= 0)
        {
            LoopMarks.Visibility = Visibility.Collapsed;
            return;
        }

        double At(TimeSpan t) => ThumbWidth / 2 + Math.Clamp(t.TotalSeconds / total, 0, 1) * room;
        LoopMarks.Visibility = Visibility.Visible;
        LoopMarks.Margin = new Thickness(At(a) - 1, 0, 0, 0);
        LoopMarks.Width = Player.LoopEnd is { } b ? Math.Max(4, At(b) - At(a) + 2) : 2;
    }

    /// <summary>The keys PotPlayer uses for the same things.</summary>
    private bool OnPracticeKey(Key key)
    {
        if (Keyboard.Modifiers != ModifierKeys.None || Player.Current is null or { IsLive: true })
        {
            return false;
        }

        switch (key)
        {
            case Key.OemOpenBrackets:
                Player.SetLoopStart();
                return true;
            case Key.OemCloseBrackets:
                Player.SetLoopEnd();
                return true;
            case Key.Oem5: // the backslash, which is the won sign on Korean keyboards
                Player.ClearLoop();
                return true;
            case Key.X:
                Player.Speed -= 0.05;
                return true;
            case Key.C:
                Player.Speed += 0.05;
                return true;
            case Key.Z:
                Player.Speed = 1;
                return true;
            default:
                return false;
        }
    }
}
