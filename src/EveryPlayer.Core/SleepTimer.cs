namespace EveryPlayer.Core;

/// <summary>Stops the music after a while or at the end of the track. Never saved: it is for tonight only.</summary>
public sealed class SleepTimer(PlayerController player, Func<DateTime>? now = null)
{
    private readonly Func<DateTime> _now = now ?? (() => DateTime.UtcNow);
    private DateTime _due;

    /// <summary>The number of minutes that was chosen, or null when no time is set.</summary>
    public int? Minutes { get; private set; }

    /// <summary>Time left, or null when no time is set.</summary>
    public TimeSpan? Remaining => Minutes is null ? null : _due > _now() ? _due - _now() : TimeSpan.Zero;

    public bool AtEndOfTrack => player.StopAfterCurrent;

    public void Off()
    {
        Minutes = null;
        player.StopAfterCurrent = false;
    }

    /// <summary>Stops the music in so many minutes from now.</summary>
    public void Set(int minutes)
    {
        Off();
        Minutes = minutes;
        _due = _now().AddMinutes(minutes);
    }

    public void SetEndOfTrack()
    {
        Off();
        player.StopAfterCurrent = true;
    }

    /// <summary>Call regularly. Returns true at the moment the time is up; the music is then paused.</summary>
    public bool Check()
    {
        if (Minutes is null || _now() < _due)
        {
            return false;
        }

        Minutes = null;
        if (player.IsPlaying)
        {
            player.TogglePlayPause();
        }

        return true;
    }
}
