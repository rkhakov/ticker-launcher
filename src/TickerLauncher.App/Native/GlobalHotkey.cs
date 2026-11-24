using System.Runtime.InteropServices;
using System.Windows.Interop;
using TickerLauncher.Core.Hotkey;

namespace TickerLauncher.App.Native;

public sealed class GlobalHotkey : IDisposable
{
    private const int HotkeyId = 0x5410;
    private HwndSource? _source;
    private HotkeyChord? _current;

    public event Action? Pressed;

    public void Attach(HwndSource source)
    {
        _source = source;
        source.AddHook(WndProc);
    }

    public bool TryApply(HotkeyChord chord, out string error) => TryApply(chord, restorePrevious: true, out error);

    private bool TryApply(HotkeyChord chord, bool restorePrevious, out string error)
    {
        if (_source == null)
        {
            error = "Окно горячей клавиши ещё не готово";
            return false;
        }

        var previous = _current;
        Unregister();
        var mods = NativeWin.ModNorepeat;
        if (chord.Alt) mods |= NativeWin.ModAlt;
        if (chord.Control) mods |= NativeWin.ModControl;
        if (chord.Shift) mods |= NativeWin.ModShift;
        if (chord.Win) mods |= NativeWin.ModWin;

        if (!NativeWin.RegisterHotKey(_source.Handle, HotkeyId, mods, VirtualKey(chord.Key)))
        {
            var win32 = Marshal.GetLastWin32Error();
            if (restorePrevious && previous is HotkeyChord restore)
                TryApply(restore, restorePrevious: false, out _);
            error = "не зарегистрирована, win32=" + win32;
            return false;
        }

        _current = chord;
        error = "";
        return true;
    }

    public void Dispose()
    {
        Unregister();
        if (_source != null)
        {
            _source.RemoveHook(WndProc);
            _source.Dispose();
            _source = null;
        }
    }

    private void Unregister()
    {
        if (_source != null)
            NativeWin.UnregisterHotKey(_source.Handle, HotkeyId);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeWin.WmHotkey && wParam.ToInt32() == HotkeyId)
        {
            handled = true;
            Pressed?.Invoke();
        }

        return IntPtr.Zero;
    }

    private static uint VirtualKey(string key)
    {
        if (string.Equals(key, "Space", StringComparison.OrdinalIgnoreCase))
            return 0x20;
        if (key.Length == 1 && key[0] is >= 'A' and <= 'Z')
            return key[0];
        if (key.Length == 1 && key[0] is >= '0' and <= '9')
            return key[0];
        if (key.Length is 2 or 3 && key[0] == 'F' && int.TryParse(key.AsSpan(1), out var function) && function is >= 1 and <= 12)
            return (uint)(0x70 + function - 1);
        return 0;
    }
}
