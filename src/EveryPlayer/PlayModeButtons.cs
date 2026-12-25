using System.Windows.Controls;
using EveryPlayer.Core;

namespace EveryPlayer;

/// <summary>
/// Shuffle and repeat as on a phone: a press goes on to the next state, and what is on has the accent colour and a dot.
/// </summary>
internal static class PlayModeButtons
{
    public static void Update(Button shuffle, Button repeat, Playlist playlist)
    {
        shuffle.Tag = playlist.Shuffle ? "True" : null;
        shuffle.ToolTip = playlist.Shuffle ? S.ShuffleOn : S.ShuffleOff;
        repeat.Content = playlist.Repeat == RepeatMode.One ? "\uE8ED" : "\uE8EE"; // the first has a 1 in it
        repeat.Tag = playlist.Repeat == RepeatMode.Off ? null : "True";
        repeat.ToolTip = playlist.Repeat switch
        {
            RepeatMode.All => S.RepeatAll,
            RepeatMode.One => S.RepeatOne,
            _ => S.RepeatOff,
        };
    }
}
