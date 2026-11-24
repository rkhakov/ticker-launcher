namespace TickerLauncher.Core.Hotkey;

public readonly record struct HotkeyChord(bool Control, bool Alt, bool Shift, bool Win, string Key)
{
    public bool HasModifier => Control || Alt || Shift || Win;
}
