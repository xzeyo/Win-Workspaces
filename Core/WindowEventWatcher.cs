namespace Workspaces.Core;

/// <summary>
/// Lightweight Win32 SetWinEventHook watcher that notifies Workspaces in real time
/// when external top-level windows open, unhide, uncloak, or take foreground focus
/// (e.g., launched from the Start Menu, taskbar, tray, or deep links).
/// </summary>
public sealed class WindowEventWatcher : IDisposable
{
    private readonly NativeMethods.WinEventDelegate _callback;
    private readonly List<IntPtr> _hooks = [];
    private bool _disposed;

    public event Action<IntPtr, uint>? WindowEvent;

    public WindowEventWatcher()
    {
        // Keep delegate rooted on this instance so GC never collects the native callback
        _callback = OnWinEvent;

        const uint flags = NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS;

        AddHook(NativeMethods.EVENT_SYSTEM_FOREGROUND, NativeMethods.EVENT_SYSTEM_FOREGROUND, flags);
        AddHook(NativeMethods.EVENT_OBJECT_SHOW, NativeMethods.EVENT_OBJECT_SHOW, flags);
        AddHook(NativeMethods.EVENT_OBJECT_UNCLOAKED, NativeMethods.EVENT_OBJECT_UNCLOAKED, flags);
    }

    private void AddHook(uint minEvent, uint maxEvent, uint flags)
    {
        IntPtr hook = NativeMethods.SetWinEventHook(minEvent, maxEvent, IntPtr.Zero, _callback, 0, 0, flags);
        if (hook != IntPtr.Zero)
            _hooks.Add(hook);
    }

    private void OnWinEvent(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (_disposed || hwnd == IntPtr.Zero)
            return;

        if (idObject != NativeMethods.OBJID_WINDOW || idChild != NativeMethods.CHILDID_SELF)
            return;

        WindowEvent?.Invoke(hwnd, eventType);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        foreach (var hook in _hooks)
        {
            if (hook != IntPtr.Zero)
                NativeMethods.UnhookWinEvent(hook);
        }
        _hooks.Clear();
    }
}
