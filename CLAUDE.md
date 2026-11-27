# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Что это

Программа в трее Windows (.NET 8, WPF + WinForms). Пользователь вводит тикер, и окна TWS (Interactive Brokers), сцепленные в Display Group, переключаются на эту акцию через официальный TWS API. Заявки программа не выставляет, работает с TWS в режиме Read-Only API. Тексты для пользователя (сообщения, окна, `UserText`) на русском, новые тоже пишутся по-русски.

## Команды

```powershell
dotnet build TickerLauncher.sln -c Release
dotnet test TickerLauncher.sln -c Release
dotnet test tests\TickerLauncher.Ib.Tests -c Release
dotnet test tests\TickerLauncher.Core.Tests -c Release --filter "FullyQualifiedName~Parses_tickers_and_group_prefix"
dotnet run --project src\TickerLauncher.App
```

- Смоук-тест, как в CI: после сборки `src\TickerLauncher.App\bin\Release\net8.0-windows\TickerLauncher.exe --smoke-test` должен завершиться с кодом 0 за 20 секунд. В журнале должны быть `tray created`, `popup shown`, `exe icon embedded=True` и не должно быть ` ERROR `.
- `TL_SCREENSHOT_DIR` — папка, куда тесты `TickerLauncher.App.Tests` сохраняют скриншоты окон. CI выкладывает их артефактом и падает, если скриншотов нет.
- Self-contained сборка: `dotnet publish src\TickerLauncher.App\TickerLauncher.App.csproj -c Release -r win-x64 --self-contained true`.
- Установщик и проверку обновления делает `.github/scripts/velopack.ps1` (vpk 1.2.161): упаковывает, ставит, затем обновляет копию через локальный канал `lab-feed`, заданный в `TICKERLAUNCHER_UPDATE_URL`. Подпись и выкладка релиза работают только при наличии секретов CI.
- Линтера и форматтера нет. Тесты Core и Ib не используют WPF и идут и на Linux; App собирается и тестируется только на Windows.

## Архитектура

Зависимости идут в одну сторону: `App → Ib → IBApi`, `App → Core`, `Ib → Core`.

- **TickerLauncher.Core** — логика без UI и без IB. Разбор строки (`TickerParser`: `2 AAPL` / `2:AAPL` выбирают группу 1–7, `BRK.B` превращается в `BRK B`). Выбор контракта (`StockContractSelector`: только STK/USD, приоритет NASDAQ → NYSE → ARCA → …, затем меньший conId). Строка группы `conId@SMART`. Настройки (`JsonSettingsStore` + `SettingsValidator.Normalize`), история, горячие клавиши, журнал, правила канала обновлений, палитра.
- **IBApi** — собирает вендоренный официальный C#-клиент TWS из `third_party/twsapi/client` (10.50.02, GPL). Эти исходники не правятся; тест сверяет версию API и сигнатуры `updateDisplayGroup` / `reqContractDetails`.
- **TickerLauncher.Ib** — `TwConnection`. Цикл переподключения (`RunAsync` + `ReconnectBackoff`) на каждое соединение создаёт `LiveLink : DefaultEWrapper` с `EClientSocket`, `EReader` и потоком-насосом `TickerLauncher.TwsPump`. Запросы — `TaskCompletionSource` по reqId. Запуск тикера: разбор → ожидание соединения → `reqContractDetails` (STK/SMART/USD) → выбор → `subscribeToGroupEvents` (один раз на группу) → `updateDisplayGroup`. Ответа об успехе у API нет, поэтому подтверждением считается следующий `displayGroupUpdated` с нужным conId.
- **TickerLauncher.App** — свой `Main` в `App.xaml.cs`: первым вызывается `VelopackApp.Build().Run()`. Одна копия: именованный мьютекс плюс событие, вторая копия просит первую открыть настройки. Трей — WinForms `NotifyIcon` (`TrayController`). Горячая клавиша — скрытое `HwndSource` + `RegisterHotKey`. `AppHost` держит общее состояние и применяет настройки (`Apply` возвращает `SettingsApplyResult`). `AppUpdate` — Velopack `GithubSource`; токен хранится зашифрованным DPAPI (`TokenVault`).

### Потоки

Колбэки TWS приходят в потоке-насосе. События `TwConnection` (`StateChanged`, `DisplayGroupsChanged`, `ApiTrace`) вызываются в фоновых потоках, подписчики в UI переходят в UI-поток через `Dispatcher.BeginInvoke`. Необработанное исключение в насосе завершает процесс (`EReader.processMsgs` своих обработчиков не имеет), поэтому код, вызываемый оттуда, включая `RollingFileLog`, не должен бросать исключений. Общие коллекции `LiveLink` (например, подписки на группы) читаются и пишутся под блокировкой.

### Инварианты, которые проверяют тесты

- Ни заявок, ни маркет-даты: `Application_sources_do_not_place_orders` падает, если в `src` есть `placeOrder(`, `reqGlobalCancel(`, `exerciseOptions(` или `reqMktData(`. Фейковый сервер падает, если по сокету уйдёт placeOrder.
- Открываются только акции США (STK, USD); опционы, варранты и прочее отбрасываются.
- Токен обновлений не пишется в журнал (`UpdateFeed.Redact`) и не хранится открытым текстом. Канал обновлений — только https без логина в адресе или локальная папка: Velopack ставит пакеты без проверки подписи.
- Пары цветов кнопок и текста в `UiPalette` проверяются на контраст WCAG AA (4.5:1). Цвета ресурсов задаёт `ThemeManager` в App; тест контраста видит только то, что есть в `UiPalette`.

### Тесты TWS

`tests/TickerLauncher.Ib.Tests/FakeTwsServer.cs` — фейковый TWS в процессе теста, говорит настоящим протоколом (версия сервера `Constants.MaxVersion`) и записывает запросы, подписки и обновления групп. Тесты соединения используют его и короткие таймауты из `ConnectionTests.Connection(port)`.

## Окружение во время работы

- Настройки и история: `%AppData%\TickerLauncher\settings.json`, `history.json`.
- Журнал: `%LOCALAPPDATA%\TickerLauncher\logs\ticker-launcher.log`. Туда пишется каждый шаг запуска и любое исключение.
- Установленная копия: `%LocalAppData%\TickerLauncherApp`.
- Порты TWS по умолчанию: 7497 (paper) и 7496 (live), clientId 77.
- Версии CI: `1.0.0-ci.<номер запуска>`; тег `v*` публикует релиз в этом же приватном репозитории.
