namespace EveryPlayer.Interop;

/// <summary>
/// Keeps one window level with another at every step of its movement, such as the taskbar sliding in and out when it
/// hides itself. Needs the message loop of the thread that creates it.
/// </summary>
internal sealed class WindowFollower : IDisposable
{
    private readonly IntPtr _follower;
    private readonly IntPtr _leader;
    private readonly Native.WinEventProc _moved; // held here: Windows keeps only a raw pointer to it
    private IntPtr _hook;

    public WindowFollower(IntPtr follower, IntPtr leader)
    {
        _follower = follower;
        _leader = leader;
        _moved = (_, _, hwnd, objectId, _, _, _) =>
        {
            if (hwnd == _leader && objectId == Native.OBJID_WINDOW)
            {
                Follow();
            }
        };

        var thread = Native.GetWindowThreadProcessId(leader, out var process);
        _hook = Native.SetWinEventHook(Native.EVENT_OBJECT_LOCATIONCHANGE, Native.EVENT_OBJECT_LOCATIONCHANGE,
            IntPtr.Zero, _moved, process, thread, Native.WINEVENT_OUTOFCONTEXT);
    }

    private void Follow()
    {
        if (Native.GetWindowRect(_leader, out var to) && Native.GetWindowRect(_follower, out var at) && at.Top != to.Top)
        {
            Native.SetWindowPos(_follower, IntPtr.Zero, at.Left, to.Top, 0, 0,
                Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER);
        }
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero)
        {
            Native.UnhookWinEvent(_hook);
            _hook = IntPtr.Zero;
        }
    }
}
