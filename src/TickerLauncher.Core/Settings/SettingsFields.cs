using System.Globalization;
using TickerLauncher.Core.Updates;

namespace TickerLauncher.Core.Settings;

public static class SettingsFields
{
    public static bool TryPort(string? text, out int value, out string error)
    {
        if (!TryNumber(text, out value))
        {
            error = "Порт должен быть числом. Для paper обычно 7497, для live — 7496.";
            return false;
        }

        if (value is < 1 or > 65535)
        {
            value = 0;
            error = "Порт должен быть от 1 до 65535.";
            return false;
        }

        error = "";
        return true;
    }

    public static bool TryClientId(string? text, out int value, out string error)
    {
        if (!TryNumber(text, out value))
        {
            error = "clientId должен быть числом, по умолчанию 77.";
            return false;
        }

        if (value is < 0 or > 999999)
        {
            value = 0;
            error = "clientId должен быть от 0 до 999999.";
            return false;
        }

        error = "";
        return true;
    }

    public static bool TryHost(string? text, out string value, out string error)
    {
        value = text?.Trim() ?? "";
        if (value.Length == 0)
        {
            error = "Укажите адрес, обычно 127.0.0.1.";
            return false;
        }

        error = "";
        return true;
    }

    public static bool TryHistorySize(string? text, out int value, out string error)
    {
        if (!TryNumber(text, out value) || value is < 1 or > 200)
        {
            value = 0;
            error = "Размер истории — число от 1 до 200.";
            return false;
        }

        error = "";
        return true;
    }

    public static bool TryUpdateUrl(string? text, out string value, out string error)
    {
        value = text?.Trim() ?? "";
        if (!UpdateFeed.IsAcceptableFeed(value))
        {
            value = "";
            error = "Канал обновлений — адрес https:// без логина и пароля в ссылке.";
            return false;
        }

        error = "";
        return true;
    }

    private static bool TryNumber(string? text, out int value) =>
        int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out value);
}
