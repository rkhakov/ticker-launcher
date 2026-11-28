# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Что это

Программа в трее Windows (.NET 10, WPF с WPF-UI 4.3.0 + WinForms). Пользователь вводит тикер, и окна TWS (Interactive Brokers), сцепленные в Display Group, переключаются на эту акцию через официальный TWS API. Заявки программа не выставляет, работает с TWS в режиме Read-Only API. Тексты для пользователя (сообщения, окна, `UserText`) на русском, новые тоже пишутся по-русски.

## Команды

```powershell
dotnet build TickerLauncher.sln -c Release
dotnet test TickerLauncher.sln -c Release
dotnet test tests\TickerLauncher.Ib.Tests -c Release
dotnet test tests\TickerLauncher.Core.Tests -c Release --filter "FullyQualifiedName~Parses_tickers_and_group_prefix"
dotnet run --project src\TickerLauncher.App
```

- Нужен .NET 10 SDK, CI ставит `10.0.x`.
- Смоук-тест, как в CI: после сборки `src\TickerLauncher.App\bin\Release\net10.0-windows\TickerLauncher.exe --smoke-test` должен завершиться с кодом 0 за 20 секунд. В журнале должны быть `tray created`, `popup shown`, `exe icon embedded=True` и не должно быть ` ERROR `. CI удаляет журнал перед запуском, а локально он дописывается, поэтому смотрите только новые строки. Если программа уже запущена, смоук-копия только подаёт сигнал первой и выходит без `tray created`. Смоук-прогон не трогает автозапуск в реестре.
- `TL_SCREENSHOT_DIR` — папка, куда тесты `TickerLauncher.App.Tests` сохраняют скриншоты окон. CI падает, если скриншотов нет, и выкладывает их артефактом на 7 дней. Ошибка самой выкладки, например из-за квоты хранилища, CI не роняет.
- Self-contained сборка: `dotnet publish src\TickerLauncher.App\TickerLauncher.App.csproj -c Release -r win-x64 --self-contained true`.
- Установщик и проверку обновления делает `.github/scripts/velopack.ps1` (vpk 1.2.161): упаковывает, ставит, затем обновляет копию через локальный канал `lab-feed`, заданный в `TICKERLAUNCHER_UPDATE_URL`. Подпись и выкладка релиза работают только при наличии секретов CI.
- Линтера и форматтера нет. Тесты Core и Ib не используют WPF и идут и на Linux; App собирается и тестируется только на Windows. Тесты Core, которым нужны блокировка файлов или права доступа Windows, помечены `[WindowsFact]` и на других системах пропускаются. Тесты App, которые трогают `System.Windows.Application`, выполняются через `WpfThread.Run`: это один общий STA-поток, потому что `Application` в процессе одно и привязано к потоку.
- Дизайн и план редизайна окон лежат в `docs/superpowers/specs` и `docs/superpowers/plans`.
- Иконку рисует код: `dotnet run tools\make-icon.cs` пересобирает `assets\app.ico` и `assets\icon-1024.png`, а `dotnet run tools\make-icon.cs -- <папка>` ещё кладёт туда `preview.png` со всеми размерами и точкой статуса трея. Сами файлы иконки руками не правятся. Размеры до 48 px выровнены по пикселям, а до 32 px включительно рисуются упрощённо, без лупы.

## Архитектура

Зависимости идут в одну сторону: `App → Ib → IBApi`, `App → Core`, `Ib → Core`.

- **TickerLauncher.Core** — логика без UI и без IB. Разбор строки (`TickerParser`: `2 AAPL` / `2:AAPL` выбирают группу 1–7, `BRK.B` превращается в `BRK B`). Выбор контракта (`StockContractSelector`: только STK/USD, приоритет NASDAQ → NYSE → ARCA → …, затем меньший conId). Строка группы `conId@SMART`. Настройки (`JsonSettingsStore` + `SettingsValidator.Normalize`). Проверка полей окна настроек и тексты ошибок (`SettingsFields`), тексты состояния соединения (`ConnectionText`). История (`TickerHistory` хранит `HistoryEntry`: тикер, название компании, биржа; старый `history.json` со списком строк тоже читается). Горячие клавиши, журнал, правила канала обновлений, палитра `UiPalette`.
- **IBApi** — собирает вендоренный официальный C#-клиент TWS из `third_party/twsapi/client` (10.50.02, GPL). Эти исходники не правятся; тест сверяет версию API и сигнатуры `updateDisplayGroup` / `reqContractDetails`.
- **TickerLauncher.Ib** — `TwConnection`. Цикл переподключения (`RunAsync` + `ReconnectBackoff`) на каждое соединение создаёт `LiveLink : DefaultEWrapper` с `EClientSocket`, `EReader` и потоком-насосом `TickerLauncher.TwsPump`. Запросы — `TaskCompletionSource` по reqId. Запуск тикера: разбор → ожидание соединения → `reqContractDetails` (STK/SMART/USD) → выбор → `subscribeToGroupEvents` (один раз на группу) → `updateDisplayGroup`. Ответа об успехе у API нет, поэтому подтверждением считается следующий `displayGroupUpdated` с нужным conId. Запуски идут по одному (`SemaphoreSlim` в `TwConnection.LaunchAsync`): у группы один reqId подписки, и наложившиеся запуски забирали бы чужое подтверждение. Новый запуск из строки тикера отменяет ещё не дошедший до TWS прежний, поэтому в TWS остаётся тикер, введённый последним; уже отправленный дожидается своего подтверждения. Результат запуска несёт название компании и основную биржу, они попадают в историю.
- **TickerLauncher.App** — свой `Main` в `App.xaml.cs`: первым вызывается `VelopackApp.Build().Run()`. Одна копия: именованный мьютекс плюс событие, вторая копия просит первую открыть настройки. Трей — WinForms `NotifyIcon` (`TrayController`). Горячая клавиша — скрытое `HwndSource` + `RegisterHotKey`. `AppHost` держит общее состояние, применяет настройки и хранит строку состояния обновлений (`UpdateState`). `AppUpdate` — Velopack `GithubSource` за интерфейсом `IUpdateClient` (тесты подставляют свой); токен хранится зашифрованным DPAPI (`TokenVault`). Velopack ставит скачанный пакет при следующем запуске, какими бы ни стали канал и токен, поэтому их смена скачанное обновление не отменяет. Что предлагается к перезапуску, берётся у Velopack (`UpdatePendingRestart`) после каждой проверки: его загрузка удаляет другие пакеты, даже когда сама не удалась.

### Окно настроек

`SettingsWindow` (`ui:FluentWindow`) с четырьмя разделами из `Windows/Settings`: `GeneralPage`, `ConnectionPage`, `UpdatesPage`, `AboutPage`. Каждый раздел — `UserControl` с интерфейсом `ISettingsPage`. Кнопки «Сохранить» нет. Каждое изменение идёт через `AppHost.Update(change)` → `Apply`. `Apply` сохраняет файл и повторяет только те шаги, чьё значение изменилось (тема, автозапуск, горячая клавиша, размер истории). Если файл не записался, ничего не меняется и `SettingsApplyResult.Saved` равно false; сбой отдельного шага становится предупреждением. `ChangeHotkey` сначала регистрирует сочетание и только потом сохраняет его. Текстовые поля применяются по Enter, при переходе фокуса внутри окна (`FieldFocus.MovedWithinWindow`) и при закрытии окна (`CommitPendingEdits`). Уход в TWS или Alt+Tab недописанное значение не применяет. Токен сохраняется только кнопкой «Сохранить токен».

### Тема

WPF-UI подключается в `App.xaml` (`ThemesDictionary` + `ControlsDictionary`). `ThemeManager.Apply` (App) понимает `dark`, `light` и `system` (по умолчанию). `system` следует за Windows через одну подписку на `SystemEvents.UserPreferenceChanged` и меняет словари, только когда Windows переключилась между светлой и тёмной темой. `ApplicationThemeManager.GetSystemTheme()` отдаёт кэш WPF-UI, который обновляет только его `Apply`, поэтому `ThemeManager.SystemIsDark` сначала обновляет кэш. `SystemThemeWatcher` не используется: он работает на одно окно и перебивает явный выбор темы и акцент. Акцент постоянный (`UiPalette.Accent`) и от акцента Windows не зависит: `ThemeManager` закрепляет его до смены словаря темы. Свои цвета окна берут из ресурсов `App*` и `Group1`…`Group7`, которые `ThemeManager` заполняет из `UiPalette`.

### Потоки

Колбэки TWS приходят в потоке-насосе. События `TwConnection` (`StateChanged`, `DisplayGroupsChanged`, `ApiTrace`) вызываются в фоновых потоках, подписчики в UI переходят в UI-поток через `Dispatcher.BeginInvoke`. Необработанное исключение в насосе завершает процесс (`EReader.processMsgs` своих обработчиков не имеет), поэтому код, вызываемый оттуда, включая `RollingFileLog`, не должен бросать исключений. Исключение из колбэка ловит `TwConnection.Drain`: оно уходит в журнал ошибкой (`ApiError`), а насос будится ещё раз, чтобы сообщения, стоящие в очереди за ним, не ждали следующего от TWS. Общие коллекции `LiveLink` (например, подписки на группы) читаются и пишутся под блокировкой.

### Инварианты, которые проверяют тесты

- Ни заявок, ни маркет-даты: `Application_sources_do_not_place_orders` падает, если в `src` есть `placeOrder(`, `reqGlobalCancel(`, `exerciseOptions(` или `reqMktData(`. Фейковый сервер падает, если по сокету уйдёт placeOrder.
- Открываются только акции США (STK, USD); опционы, варранты и прочее отбрасываются.
- Токен обновлений не пишется в журнал (`UpdateFeed.Redact`) и не хранится открытым текстом. Канал обновлений — только https без логина в адресе или папка на локальном диске (на Windows только вид `X:\…` на диске этого компьютера; сетевые пути и подключённые сетевые диски не принимаются, `file://` превращается в путь): Velopack ставит пакеты без проверки подписи.
- Пары цветов в `UiPalette` (кнопки, текст на поверхностях, плашки групп) проверяются на контраст WCAG AA (4.5:1), неактивные состояния исключены. Тест видит только `UiPalette`, поэтому цвет, заданный прямо в XAML, он не проверит.

### Тесты TWS

`tests/TickerLauncher.Ib.Tests/FakeTwsServer.cs` — фейковый TWS в процессе теста, говорит настоящим протоколом (версия сервера `Constants.MaxVersion`) и записывает запросы, подписки и обновления групп. Тесты соединения используют его и короткие таймауты из `ConnectionTests.Connection(port)`.

## Окружение во время работы

- Настройки и история: `%AppData%\TickerLauncher\settings.json`, `history.json`.
- Журнал: `%LOCALAPPDATA%\TickerLauncher\logs\ticker-launcher.log`. Туда пишется каждый шаг запуска и любое исключение.
- Установленная копия: `%LocalAppData%\TickerLauncherApp`.
- Порты TWS по умолчанию: 7497 (paper) и 7496 (live), clientId 77.
- На коммиты в `main` и PR CI запускает только тесты (задание `test`). Публикация, смоук-тест и установщик (задание `package`) идут по тегу `v*` или вручную через Run workflow. Перед релизом, если менялись упаковка, запуск или обновление, запустите `package` вручную.
- Версии ручных сборок CI: `1.0.0-ci.<номер запуска>`; тег `v*` публикует релиз в этом же приватном репозитории.
