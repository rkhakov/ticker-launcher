using TickerLauncher.Core.Ticker;

namespace TickerLauncher.Core.Text;

public enum LaunchError
{
    None = 0,
    Empty,
    Invalid,
    InvalidGroup,
    NotFound,
    NotAStock,
    NotConnected,
    ConnectionRefused,
    ClientIdInUse,
    Timeout,
    Api
}

public static class UserText
{
    public static string For(TickerError error) => error switch
    {
        TickerError.Empty => "Введите тикер",
        TickerError.InvalidGroup => "Группа должна быть от 1 до 7",
        TickerError.Invalid => "Некорректный тикер. Пример: AAPL или 2 MSFT",
        _ => ""
    };

    public static string For(LaunchError error, string? detail = null) => error switch
    {
        LaunchError.Empty => For(TickerError.Empty),
        LaunchError.Invalid => For(TickerError.Invalid),
        LaunchError.InvalidGroup => For(TickerError.InvalidGroup),
        LaunchError.NotFound => "Акция не найдена в TWS",
        LaunchError.NotAStock => "Это не акция США (STK, USD). Опционы и другие инструменты не открываются.",
        LaunchError.NotConnected => "Нет соединения с TWS",
        LaunchError.ConnectionRefused => "TWS не отвечает. Проверьте, что API включён и порт верный.",
        LaunchError.ClientIdInUse => "Этот clientId уже занят. Укажите другой в настройках.",
        LaunchError.Timeout => "TWS не ответил вовремя",
        LaunchError.Api => string.IsNullOrWhiteSpace(detail) ? "TWS вернул ошибку" : detail!,
        _ => ""
    };

    public static LaunchError FromTicker(TickerError error) => error switch
    {
        TickerError.Empty => LaunchError.Empty,
        TickerError.InvalidGroup => LaunchError.InvalidGroup,
        TickerError.Invalid => LaunchError.Invalid,
        _ => LaunchError.None
    };
}
