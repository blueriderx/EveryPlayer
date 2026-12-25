using System.Collections.ObjectModel;

namespace EveryPlayer.Core;

public enum RepeatMode
{
    Off,
    All,
    One,
}

/// <summary>
/// The track list plus the "what plays next" rules (shuffle, repeat). No audio, no UI: everything here is
/// deterministic given the injected <see cref="Random"/>, so it is unit-tested directly.
/// </summary>
public sealed class Playlist
{
    private readonly Random _rng;
    private readonly List<Track> _shuffled = [];
    private Track? _current;
    private bool _shuffle;
    private RepeatMode _repeat;

    public Playlist(Random? rng = null)
    {
        _rng = rng ?? new Random();
    }

    public ObservableCollection<Track> Tracks { get; } = [];

    public Track? Current => _current;

    public int CurrentIndex => _current is null ? -1 : Tracks.IndexOf(_current);

    /// <summary>Raised when <see cref="Current"/> becomes a different track (or none).</summary>
    public event EventHandler? CurrentChanged;

    /// <summary>Raised on any change worth persisting: content, current track, shuffle, repeat.</summary>
    public event EventHandler? Changed;

    public bool Shuffle
    {
        get => _shuffle;
        set
        {
            if (_shuffle == value)
            {
                return;
            }

            _shuffle = value;
            if (value)
            {
                Reshuffle();
            }
            else
            {
                _shuffled.Clear();
            }

            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public RepeatMode Repeat
    {
        get => _repeat;
        set
        {
            if (_repeat == value)
            {
                return;
            }

            _repeat = value;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>The order tracks play in: the list itself, or the shuffled permutation.</summary>
    private IList<Track> Order => _shuffle ? _shuffled : Tracks;

    /// <summary>
    /// Appends the paths that are not in the list yet. Returns one track per given path, in the given order
    /// (the existing track when the path was already present), so the caller can play "the first one I added".
    /// </summary>
    public IReadOnlyList<Track> Add(IEnumerable<string> paths)
    {
        var byPath = new Dictionary<string, Track>(Tracks.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var t in Tracks)
        {
            byPath.TryAdd(t.Path, t);
        }

        var result = new List<Track>();
        var added = false;
        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                continue;
            }

            if (!byPath.TryGetValue(path, out var track))
            {
                track = new Track(path);
                byPath.Add(path, track);
                Tracks.Add(track);
                if (_shuffle)
                {
                    // Somewhere after the current track, so new music is still reached in this pass.
                    var after = _current is null ? 0 : _shuffled.IndexOf(_current) + 1;
                    _shuffled.Insert(_rng.Next(after, _shuffled.Count + 1), track);
                }

                added = true;
            }

            result.Add(track);
        }

        if (added)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return result;
    }

    /// <summary>
    /// Puts the paths right after the current track, in the given order; tracks already in the list are moved
    /// there. The current track itself stays where it is. Returns the queued tracks.
    /// </summary>
    public IReadOnlyList<Track> QueueNext(IEnumerable<string> paths)
    {
        var queued = Add(paths).Distinct().Where(t => !ReferenceEquals(t, _current)).ToList();
        if (queued.Count == 0)
        {
            return queued;
        }

        var previous = _current;
        foreach (var track in queued)
        {
            var from = Tracks.IndexOf(track);
            var after = previous is null ? -1 : Tracks.IndexOf(previous);
            var to = from < after ? after : after + 1;
            if (from != to)
            {
                Tracks.Move(from, to);
            }

            if (_shuffle)
            {
                _shuffled.Remove(track);
                _shuffled.Insert(previous is null ? 0 : _shuffled.IndexOf(previous) + 1, track);
            }

            previous = track;
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return queued;
    }

    /// <summary>
    /// Moves the given tracks one place up or down in the list, keeping their order; at the edge they stop.
    /// Returns true when anything moved. A running shuffle keeps its own order.
    /// </summary>
    public bool Shift(IEnumerable<Track> tracks, bool up)
    {
        var step = up ? -1 : 1;
        var indexes = tracks.Select(Tracks.IndexOf).Where(i => i >= 0).Distinct().OrderBy(i => i * -step).ToList();
        var edge = up ? 0 : Tracks.Count - 1;
        var moved = false;
        foreach (var i in indexes)
        {
            if (i == edge)
            {
                edge -= step; // blocked: the next one can only come up behind it
                continue;
            }

            Tracks.Move(i, i + step);
            moved = true;
        }

        if (moved)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return moved;
    }

    /// <summary>
    /// Moves the given tracks, in list order, to the gap before <paramref name="index"/> (the number of tracks means
    /// the end). Returns true when anything moved. A running shuffle keeps its own order.
    /// </summary>
    public bool MoveTo(IEnumerable<Track> tracks, int index)
    {
        var moving = tracks.Distinct().Where(Tracks.Contains).OrderBy(Tracks.IndexOf).ToList();
        var gap = Math.Clamp(index, 0, Tracks.Count);
        while (gap > 0 && moving.Contains(Tracks[gap - 1]))
        {
            gap--; // inside the block that is being moved: the same place as in front of it
        }

        var moved = false;
        foreach (var track in moving)
        {
            var from = Tracks.IndexOf(track);
            var to = from < gap ? gap - 1 : gap;
            if (from != to)
            {
                Tracks.Move(from, to);
                moved = true;
            }

            gap = to + 1;
        }

        if (moved)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return moved;
    }

    /// <summary>Appends an already built track (restoring a saved playlist). Duplicates by path are skipped.</summary>
    public void Restore(IEnumerable<Track> tracks)
    {
        var seen = new HashSet<string>(Tracks.Select(t => t.Path), StringComparer.OrdinalIgnoreCase);
        foreach (var t in tracks)
        {
            if (seen.Add(t.Path))
            {
                Tracks.Add(t);
            }
        }

        if (_shuffle)
        {
            Reshuffle();
        }
    }

    /// <summary>Removes a track. Returns true when it was the current one; the successor becomes current.</summary>
    public bool Remove(Track track)
    {
        var index = Tracks.IndexOf(track);
        if (index < 0)
        {
            return false;
        }

        var wasCurrent = ReferenceEquals(track, _current);
        Track? successor = null;
        if (wasCurrent)
        {
            var order = Order;
            var i = order.IndexOf(track);
            successor = i + 1 < order.Count ? order[i + 1] : i > 0 ? order[i - 1] : null;
        }

        Tracks.RemoveAt(index);
        _shuffled.Remove(track);
        track.IsCurrent = false;
        if (wasCurrent)
        {
            SetCurrent(successor);
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return wasCurrent;
    }

    public void Clear()
    {
        if (Tracks.Count == 0)
        {
            return;
        }

        Tracks.Clear();
        _shuffled.Clear();
        SetCurrent(null);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public bool Select(Track track)
    {
        if (!Tracks.Contains(track))
        {
            return false;
        }

        SetCurrent(track);
        return true;
    }

    /// <summary>
    /// Advances to the next track. <paramref name="userInitiated"/> is the Next button: it ignores "repeat one"
    /// and wraps around at the end. Otherwise this is the automatic advance when a track finishes, which honours
    /// the repeat mode. Returns false when there is nothing left to play.
    /// </summary>
    /// <summary>
    /// What follows by itself when the current track ends. Null when nothing does, and also when that is only decided
    /// then: after the last track of a shuffled list the order is drawn anew.
    /// </summary>
    public Track? PeekNext()
    {
        var order = Order;
        if (_current is null || _repeat == RepeatMode.One)
        {
            return _current;
        }

        var i = order.IndexOf(_current) + 1;
        return i < order.Count ? order[i] : _repeat == RepeatMode.All && !_shuffle ? order[0] : null;
    }

    public bool MoveNext(bool userInitiated) =>
        Advance(wrap: userInitiated || _repeat == RepeatMode.All, honorRepeatOne: !userInitiated);

    /// <summary>The advance used after an unplayable track: never stays on it, wraps only for "repeat all".</summary>
    public bool MoveNextAfterFailure() => Advance(wrap: _repeat == RepeatMode.All, honorRepeatOne: false);

    public bool MovePrevious()
    {
        var order = Order;
        if (order.Count == 0)
        {
            return false;
        }

        if (_current is null)
        {
            SetCurrent(order[0]);
            return true;
        }

        var i = order.IndexOf(_current);
        if (i > 0)
        {
            SetCurrent(order[i - 1]);
        }
        else if (_repeat == RepeatMode.All)
        {
            SetCurrent(order[^1]);
        }

        return true;
    }

    /// <summary>The music goes on in another list.</summary>
    internal void Deselect() => SetCurrent(null);

    /// <summary>Back to the first track of the play order (after the list played through).</summary>
    public bool MoveToStart()
    {
        if (Tracks.Count == 0)
        {
            return false;
        }

        if (_shuffle)
        {
            Reshuffle(keepCurrentFirst: false);
        }

        SetCurrent(Order[0]);
        return true;
    }

    private bool Advance(bool wrap, bool honorRepeatOne)
    {
        var order = Order;
        if (order.Count == 0)
        {
            return false;
        }

        if (_current is null)
        {
            SetCurrent(order[0]);
            return true;
        }

        if (honorRepeatOne && _repeat == RepeatMode.One)
        {
            return true;
        }

        var i = order.IndexOf(_current);
        if (i + 1 < order.Count)
        {
            SetCurrent(order[i + 1]);
            return true;
        }

        if (!wrap)
        {
            return false;
        }

        if (_shuffle && order.Count > 1)
        {
            // A fresh permutation for the next pass, but never the same track twice in a row.
            var last = _current;
            Reshuffle(keepCurrentFirst: false);
            if (ReferenceEquals(_shuffled[0], last))
            {
                var swap = _rng.Next(1, _shuffled.Count);
                (_shuffled[0], _shuffled[swap]) = (_shuffled[swap], _shuffled[0]);
            }
        }

        SetCurrent(Order[0]);
        return true;
    }

    private void Reshuffle(bool keepCurrentFirst = true)
    {
        _shuffled.Clear();
        _shuffled.AddRange(Tracks);
        for (var i = _shuffled.Count - 1; i > 0; i--)
        {
            var j = _rng.Next(i + 1);
            (_shuffled[i], _shuffled[j]) = (_shuffled[j], _shuffled[i]);
        }

        if (keepCurrentFirst && _current is not null)
        {
            var i = _shuffled.IndexOf(_current);
            if (i > 0)
            {
                (_shuffled[0], _shuffled[i]) = (_shuffled[i], _shuffled[0]);
            }
        }
    }

    private void SetCurrent(Track? track)
    {
        if (ReferenceEquals(track, _current))
        {
            return;
        }

        if (_current is not null)
        {
            _current.IsCurrent = false;
        }

        _current = track;
        if (track is not null)
        {
            track.IsCurrent = true;
        }

        CurrentChanged?.Invoke(this, EventArgs.Empty);
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
