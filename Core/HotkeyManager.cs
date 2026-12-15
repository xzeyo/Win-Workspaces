using System.Windows.Interop;

namespace Workspaces.Core;

public sealed class HotkeyManager : IDisposable
{
    private readonly HwndSource _source;
    private readonly Dictionary<int, Action> _callbacks = [];
    private int _nextId = 1;

    public event Action? DisplayChanged;

    public HotkeyManager()
    {
        var parameters = new HwndSourceParameters("WorkspacesHotkeyHost")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0
        };
        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);
    }

    public bool Register(uint modifiers, uint virtualKey, Action callback)
    {
        int id = _nextId++;
        if (!NativeMethods.RegisterHotKey(_source.Handle, id, modifiers | NativeMethods.MOD_NOREPEAT, virtualKey))
            return false;

        _callbacks[id] = callback;
        return true;
    }

    public void UnregisterAll()
    {
        foreach (var id in _callbacks.Keys)
            NativeMethods.UnregisterHotKey(_source.Handle, id);

        _callbacks.Clear();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        try
        {
            if (msg == NativeMethods.WM_HOTKEY && _callbacks.TryGetValue(wParam.ToInt32(), out var action))
            {
                handled = true;
                action();
            }
            else if (msg == NativeMethods.WM_DISPLAYCHANGE)
            {
                DisplayChanged?.Invoke();
            }
        }
        catch (Exception ex)
        {
            CrashLogger.Log("HotkeyManager.WndProc", ex);
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        UnregisterAll();
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }
}
