using System.Runtime.InteropServices;

namespace OWHudVisualizer.Services;

public class HotkeyService : IDisposable
{
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    public const int WM_HOTKEY = 0x0312;
    private const uint MOD_ALT = 0x0001;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_NOREPEAT = 0x4000;

    public const int HK_TOGGLE_OVERLAY = 2001;
    public const int HK_TOGGLE_LOCK = 2002;
    public const int HK_PLAY_PAUSE = 2003;
    public const int HK_NEXT = 2004;
    public const int HK_PREV = 2005;

    private readonly IntPtr _hwnd;
    private readonly List<int> _registered = new();

    public HotkeyService(IntPtr hwnd)
    {
        _hwnd = hwnd;
        TryRegister(HK_TOGGLE_OVERLAY, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, (uint)Keys.O);
        TryRegister(HK_TOGGLE_LOCK, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, (uint)Keys.L);
        TryRegister(HK_PLAY_PAUSE, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, (uint)Keys.Space);
        TryRegister(HK_NEXT, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, (uint)Keys.Right);
        TryRegister(HK_PREV, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, (uint)Keys.Left);
    }

    private void TryRegister(int id, uint mods, uint vk)
    {
        if (RegisterHotKey(_hwnd, id, mods, vk))
            _registered.Add(id);
    }

    public void Dispose()
    {
        foreach (var id in _registered)
            UnregisterHotKey(_hwnd, id);
        _registered.Clear();
    }
}
