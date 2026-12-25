namespace EveryPlayer.Core;

/// <summary>What to do with files handed to the player.</summary>
public enum AddMode
{
    /// <summary>Add; the first one starts only when nothing is playing (drag and drop, the file dialogs).</summary>
    Auto,

    /// <summary>Add and play the first one right away ("Open with", double-click).</summary>
    Play,

    /// <summary>Queue right after the current track.</summary>
    Next,

    /// <summary>Add to the end and leave playback alone.</summary>
    Append,
}

/// <summary>A parsed command line: the switches in order, and the files with what to do with them.</summary>
public sealed record PlayerCommand(IReadOnlyList<string> Switches, IReadOnlyList<string> Paths, AddMode Mode)
{
    public const string PlayNext = "--play-next";
    public const string Add = "--add";

    public static PlayerCommand Parse(IEnumerable<string> args)
    {
        var switches = new List<string>();
        var paths = new List<string>();
        var mode = AddMode.Play;
        foreach (var arg in args)
        {
            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                if (!string.IsNullOrWhiteSpace(arg))
                {
                    paths.Add(arg);
                }

                continue;
            }

            switch (arg.ToLowerInvariant())
            {
                case PlayNext:
                    mode = AddMode.Next;
                    break;
                case Add:
                    mode = AddMode.Append;
                    break;
                case var other:
                    switches.Add(other);
                    break;
            }
        }

        return new PlayerCommand(switches, paths, mode);
    }
}
