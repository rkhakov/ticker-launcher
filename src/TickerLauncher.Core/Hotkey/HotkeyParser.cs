namespace TickerLauncher.Core.Hotkey;

public static class HotkeyParser
{
    private static readonly HashSet<string> Keys = BuildKeys();

    public static bool TryParse(string? text, out HotkeyChord chord, out string error)
    {
        chord = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            error = "empty";
            return false;
        }

        var control = false;
        var alt = false;
        var shift = false;
        var win = false;
        string? key = null;

        foreach (var piece in text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var token = piece.ToUpperInvariant();
            switch (token)
            {
                case "CTRL":
                case "CONTROL":
                    control = true;
                    break;
                case "ALT":
                    alt = true;
                    break;
                case "SHIFT":
                    shift = true;
                    break;
                case "WIN":
                case "WINDOWS":
                case "META":
                    win = true;
                    break;
                default:
                    if (key != null || !Keys.Contains(token))
                    {
                        error = "key";
                        return false;
                    }

                    key = token == "SPACE" ? "Space" : token.Length == 1 ? token : token;
                    break;
            }
        }

        if (key == null)
        {
            error = "key";
            return false;
        }

        chord = new HotkeyChord(control, alt, shift, win, key);
        if (!chord.HasModifier)
        {
            error = "modifier";
            return false;
        }

        error = "";
        return true;
    }

    public static string Format(HotkeyChord chord)
    {
        var parts = new List<string>();
        if (chord.Control) parts.Add("Ctrl");
        if (chord.Alt) parts.Add("Alt");
        if (chord.Shift) parts.Add("Shift");
        if (chord.Win) parts.Add("Win");
        parts.Add(chord.Key);
        return string.Join('+', parts);
    }

    private static HashSet<string> BuildKeys()
    {
        var keys = new HashSet<string>(StringComparer.Ordinal) { "SPACE" };
        for (var letter = 'A'; letter <= 'Z'; letter++)
            keys.Add(letter.ToString());
        for (var digit = '0'; digit <= '9'; digit++)
            keys.Add(digit.ToString());
        for (var function = 1; function <= 12; function++)
            keys.Add("F" + function);
        return keys;
    }
}
