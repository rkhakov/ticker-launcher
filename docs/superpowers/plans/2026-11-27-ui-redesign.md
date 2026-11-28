# Редизайн интерфейса в стиле Windows 11: план реализации

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Цель:** перерисовать строку ввода тикера и окно настроек в стиле Windows 11 на WPF-UI, с меню разделов и мгновенным применением настроек, не меняя поведения программы.

**Архитектура:**
- **Тема.** WPF-UI даёт стили, окно `FluentWindow` и элементы управления. Наши цвета (акцент, вторичный текст, цвета групп) задаются в `Core/Theme/UiPalette.cs`, где их проверяют тесты контраста, а `ThemeManager` накладывает их поверх кистей WPF-UI.
- **Логика без WPF.** Всё, что можно проверить без окон, живёт в Core: история с названиями компаний, тексты статуса соединения, проверка полей настроек.
- **Окна.** Окна остаются на code-behind. Каждый раздел настроек — отдельный `UserControl`.

**Стек:** .NET 8 (`net8.0-windows`, должно собираться и на `net10.0-windows`), WPF, WPF-UI 4.3.0, xUnit.

**Спецификация:** `docs/superpowers/specs/2026-11-27-ui-redesign-design.md`, образец — `docs/superpowers/specs/2026-11-27-ui-redesign-mockup-a.html`.

## Общие ограничения

- Пакет `WPF-UI` версии ровно `4.3.0`. Версии 4.2.0 и старше не брать (на NuGet помечены как содержащие критические ошибки).
- Акцент фиксированный: тёмная тема `#60CDFF`, светлая `#005FB8`. Акцент Windows не подхватывается.
- Контраст обычного и вторичного текста, кнопок и плашек групп ≥ 4.5:1 в обеих темах. Неактивные (disabled) состояния от требования освобождены.
- Цвета групп без изменений: `UiPalette.GroupFill` / `GroupText`.
- Весь текст интерфейса на русском, формулировки ошибок и подсказок берутся из текущего кода, где они есть.
- Поведение строки ввода из раздела «Ограничения» спецификации сохраняется полностью: topmost, `WS_EX_TOOLWINDOW`, активный монитор с DPI, закрытие при потере фокуса не раньше 200 мс, возврат фокуса, клавиши ↑↓ Tab Enter Esc, клик по строке, префикс `2 AAPL` / `2:AAPL`.
- Журнал по-прежнему пишет `tray created`, `popup shown`, `exe icon embedded=True`. `--smoke-test` проходит.
- Скриншоты `popup-dark.png`, `popup-light.png`, `settings-dark.png`, `settings-dark-hover.png`, `settings-light.png`, `settings-light-hover.png`, `tray-icon.png` создаются тестом, каждый файл не меньше 8000 байт (`tray-icon.png` не меньше 80).
- Меню трея (`Tray/TrayController.cs`) не меняется.
- Ветка `feature/ui-redesign` (уже создана от `fix/review-findings`), рабочая копия `.claude/worktrees/ui-redesign`. Каждая задача заканчивается коммитом без строк соавторства (`Co-Authored-By` не добавлять). Push только по просьбе владельца.
- Команда полной проверки: `TL_SCREENSHOT_DIR=<временная папка> dotnet test TickerLauncher.sln -c Release`. Смоук: `src/TickerLauncher.App/bin/Release/net8.0-windows/TickerLauncher.exe --smoke-test`, код выхода 0, в `%LOCALAPPDATA%\TickerLauncher\logs\ticker-launcher.log` есть три строки выше.

## На что смотреть при ревью

1. **Окно настроек закрывают, пока курсор ещё в поле порта** (значение набрано, фокус не уходил). Ожидание: набранное значение применяется при закрытии, а если неверное — не применяется и ничего не ломает. Тест: задача 7.
2. **Тема «Как в Windows», и пользователь переключает тему Windows**, пока строка ввода скрыта. Ожидание: при следующем открытии строка в новой теме, без перезапуска. Тест на чистую функцию выбора темы: задача 2. Само переключение проверяется вручную в задаче 10.
3. **Сочетание горячей клавиши занято другой программой.** Ожидание: старое сочетание продолжает работать, под полем ошибка, в файл новое сочетание не записывается. Тест: задача 6.
4. **`history.json` в старом формате (список строк) или битый.** Ожидание: старый читается без названий, битый даёт пустую историю, программа запускается. Тест: задача 3.
5. **Повторный запуск exe при открытых настройках с ненабранными до конца полями.** Ожидание: окно активируется, введённое не затирается. Тест: задача 5.

---

### Task 1: палитра Fluent и тема «Как в Windows» в Core

**Файлы:**
- Изменить: `src/TickerLauncher.Core/Theme/UiPalette.cs`
- Изменить: `src/TickerLauncher.Core/Settings/AppSettings.cs` (значение по умолчанию `Theme`)
- Изменить: `src/TickerLauncher.Core/Settings/SettingsValidator.cs` (`Normalize`, `Problems`)
- Тест: `tests/TickerLauncher.Core.Tests/CoreLogicTests.cs`

**Интерфейсы:**
- Даёт:
  - `UiPalette.Accent(bool light) : string` → `"#005FB8"` / `"#60CDFF"`;
  - `UiPalette.OnAccent(bool light) : string` — текст на акценте;
  - `UiPalette.Surfaces(bool light) : IReadOnlyDictionary<string,string>` — ключи `Background`, `Card`, `CardHover`, `Text`, `TextSecondary`, `TextTertiary`, `Danger`, `Success`, `Warning`, `Divider`;
  - `UiPalette.DisabledStates(bool light) : IReadOnlyList<Pair>`;
  - `ButtonStates` и `SurfaceText` остаются, но без `*-disabled`;
  - `AppSettings.Theme` по умолчанию `"system"`, `Normalize` принимает `dark`, `light`, `system`, всё остальное превращает в `system`.

- [ ] **Шаг 1. Тесты.** Заменить `Button_states_meet_wcag_aa_contrast` и дописать проверки:

```csharp
[Fact]
public void Fluent_palette_meets_wcag_aa_except_disabled()
{
    foreach (var light in new[] { false, true })
    {
        var s = UiPalette.Surfaces(light);
        var pairs = UiPalette.ButtonStates(light).Concat(UiPalette.SurfaceText(light)).Concat(UiPalette.GroupChips())
            .Append(new UiPalette.Pair("accent", UiPalette.Accent(light), UiPalette.OnAccent(light)));
        foreach (var bg in new[] { s["Background"], s["Card"], s["CardHover"] })
            foreach (var fg in new[] { "Text", "TextSecondary", "TextTertiary", "Danger" })
                pairs = pairs.Append(new UiPalette.Pair(fg + " on " + bg, bg, s[fg]));
        foreach (var pair in pairs)
            Assert.True(UiPalette.Contrast(pair.Background, pair.Foreground) >= UiPalette.MinimumContrast, $"{(light ? "light" : "dark")} {pair.State}");
        Assert.DoesNotContain(UiPalette.ButtonStates(light), p => p.State.EndsWith("-disabled"));
        Assert.NotEmpty(UiPalette.DisabledStates(light));
    }
    Assert.Equal("#60CDFF", UiPalette.Accent(false));
    Assert.Equal("#005FB8", UiPalette.Accent(true));
}
```

  В существующем тесте с невалидными настройками (`Theme = "blue"`) ожидание `"dark"` → `"system"`. Добавить:

```csharp
[Theory]
[InlineData("system", "system")] [InlineData("SYSTEM", "system")] [InlineData("light", "light")] [InlineData("dark", "dark")] [InlineData("", "system")]
public void Theme_accepts_system(string raw, string expected) =>
    Assert.Equal(expected, SettingsValidator.Normalize(new AppSettings { Theme = raw }).Theme);

[Fact]
public void New_settings_follow_windows_theme() => Assert.Equal("system", new AppSettings().Theme);
```

- [ ] **Шаг 2.** Запустить `dotnet test tests/TickerLauncher.Core.Tests -c Release`. Ожидание: новые тесты падают на компиляции (`Accent`, `Surfaces` не определены).
- [ ] **Шаг 3. Реализация.**
  - Цвета тёмной темы: `Background #202020`, `Card #2B2B2B`, `CardHover #323232`, `Text #FFFFFF`, `TextSecondary #C5C5C5`, `TextTertiary #9D9D9D`, `Danger #FF99A4`, `Success #6CCB5F`, `Warning #FCE100`, `Divider #3A3A3A`, `OnAccent #000000`.
  - Светлой: `Background #F3F3F3`, `Card #FFFFFF`, `CardHover #F6F6F6`, `Text #1A1A1A`, `TextSecondary #5D5D5D`, `TextTertiary #6B6B6B`, `Danger #C42B1C`, `Success #0F7B0F`, `Warning #9D5D00`, `Divider #E5E5E5`, `OnAccent #FFFFFF`.
  - `ButtonStates`: primary — акцент; secondary — `Card` / `CardHover` с `Text`.
  - `Problems` больше не считает `system` ошибкой.
  - Если какой-то цвет не проходит тест, затемнить или осветлить его до ≥ 4.5:1 и записать новое значение в этот план.
- [ ] **Шаг 4.** Тот же запуск. Ожидание: все тесты Core зелёные.
- [ ] **Шаг 5.** Коммит `Add Fluent palette and system theme setting`.

### Task 2: WPF-UI в приложении и новый ThemeManager

**Файлы:**
- Изменить: `src/TickerLauncher.App/TickerLauncher.App.csproj` (`<PackageReference Include="WPF-UI" Version="4.3.0" />`)
- Изменить: `src/TickerLauncher.App/App.xaml`
- Изменить: `src/TickerLauncher.App/Theme/ThemeManager.cs`
- Изменить: `src/TickerLauncher.App/Theme/Controls.xaml` (оставить только ключи, которые ещё нужны старым окнам до задач 4–9: `Card`, `Text`, `Muted`, `Danger`, `Ok`, `Accent`, `Row*`, `Group*`, стили кнопок)
- Тест: `tests/TickerLauncher.App.Tests/ThemeTests.cs` (создать), `tests/TickerLauncher.App.Tests/StaStartupTests.cs`

**Интерфейсы:**
- Потребляет: `UiPalette.Accent`, `OnAccent`, `Surfaces`, `GroupFill`, `GroupText` (задача 1).
- Даёт:
  - `ThemeManager.Resolve(string? theme, bool systemIsDark) : bool light` — чистая функция;
  - `ThemeManager.Apply(string? theme)` — та же сигнатура, что сейчас;
  - `ThemeManager.EnsureResources(System.Windows.Application app)` — добавляет словари WPF-UI и наши ключи, если их нет;
  - слежение за темой Windows на уровне приложения (решение R7, после ревью): `Apply` при первом вызове один раз подписывается на смену темы Windows. Пока выбранная тема `system`, при смене он заново применяет тему через диспетчер приложения (с проверкой, что `Application.Current` не `null`). Окна ничего не вызывают. Смена, случившаяся, пока ни одно окно не открыто, тоже применяется. Отдельного `Watch(Window)` нет;
  - ключи ресурсов `Group1..Group7`, `Group1Text..Group7Text`, `AppAccent`, `AppTextSecondary`, `AppTextTertiary`, `AppDanger`, `AppSuccess`, `AppWarning` (кисти);
  - старые ключи, на которых держатся нынешние окна до задач 5–9 (`Card`, `Section`, `CardBorder`, `Text`, `Muted`, `Accent`, `Input`, `InputBorder`, `Row`, `RowHover`, `RowSelected`, `Danger`, `Ok`, `FocusRing`, `Scroll*`, `Primary*`, `Secondary*`), `Apply` продолжает выставлять для обеих тем, беря значения из `UiPalette`. Удаляет их задача 10.

- [ ] **Шаг 1. Тест** `ThemeTests`:

```csharp
[Theory]
[InlineData("light", true, true)] [InlineData("light", false, true)]
[InlineData("dark", false, false)] [InlineData("dark", true, false)]
[InlineData("system", false, true)] [InlineData("system", true, false)] [InlineData(null, true, false)]
public void Resolves_theme(string? theme, bool systemIsDark, bool expectedLight) =>
    Assert.Equal(expectedLight, ThemeManager.Resolve(theme, systemIsDark));
```

  В `StaStartupTests` заменить ручное подключение `Controls.xaml` на `ThemeManager.EnsureResources(app)`.
- [ ] **Шаг 2.** `dotnet test tests/TickerLauncher.App.Tests -c Release`. Ожидание: падает на компиляции (`Resolve`, `EnsureResources`).
- [ ] **Шаг 3. Реализация.**
  - `App.xaml` подключает `<ui:ThemesDictionary Theme="Dark"/>` и `<ui:ControlsDictionary/>` (`xmlns:ui="http://schemas.lepo.co/wpfui/2022/xaml"`), затем `Theme/Controls.xaml`.
  - `Apply`: `ApplicationThemeManager.Apply(light ? ApplicationTheme.Light : ApplicationTheme.Dark, WindowBackdropType.Mica, updateAccent: false)`, затем фиксированный акцент через `ApplicationAccentColorManager.Apply(color, theme)`, затем перезапись `TextFillColorSecondaryBrush`, `TextFillColorTertiaryBrush` и наших ключей значениями из `UiPalette`.
  - Для `system` тема Windows читается через `ApplicationThemeManager.GetSystemTheme()`, а `Watch` использует `SystemThemeWatcher.Watch(window, WindowBackdropType.Mica, updateAccents: false)` и после смены снова вызывает `Apply`, чтобы вернуть фиксированный акцент.
  - Точные имена этих API сверить с WPF-UI 4.3.0, при расхождении взять ближайшие и записать в этот план.
  - На Windows 10 Mica нет: WPF-UI сам рисует сплошной фон. Ничего дополнительно не делать, но не задавать прозрачный фон окна, который без Mica станет пустым.
  - `App.Start` вызывает `ThemeManager.Apply(settings.Theme)` как сейчас.
- [ ] **Шаг 4.** Полная проверка и смоук. Ожидание: всё зелёное, старые окна собираются и открываются (пока со старыми стилями).
- [ ] **Шаг 5.** Коммит `Add WPF-UI 4.3.0 and Fluent theme manager`.

**Фактические API WPF-UI 4.3.0 (сверено по Wpf.Ui.xml):** имена совпали с планом: `ApplicationThemeManager.Apply(ApplicationTheme, WindowBackdropType, bool updateAccent)`, `ApplicationAccentColorManager.Apply(Color, ApplicationTheme, ...)`, `ApplicationThemeManager.GetSystemTheme()` (возвращает `SystemTheme`), `ThemesDictionary`, `ControlsDictionary` (`Wpf.Ui.Markup`). Отличие: `Watch` не использует `SystemThemeWatcher.Watch`, потому что он перекрывает явный выбор dark/light и фиксированный акцент; вместо него `SystemEvents.UserPreferenceChanged` и повторный `Apply`, когда тема `system`. `Controls.xaml` не менялся: в нём уже только ключи, нужные старым окнам.

### Task 3: история с названием компании и биржей

**Файлы:**
- Изменить: `src/TickerLauncher.Core/History/TickerHistory.cs`
- Изменить: `src/TickerLauncher.Ib/TwConnection.cs` (`LaunchResult`, `LaunchAsync`)
- Изменить: `src/TickerLauncher.App/AppHost.cs` (`LaunchAsync`)
- Тест: `tests/TickerLauncher.Core.Tests/CoreLogicTests.cs`, `tests/TickerLauncher.Ib.Tests/ConnectionTests.cs`

**Интерфейсы:**
- Даёт:
  - `public sealed record HistoryEntry(string Symbol, string Name, string Exchange)` в `TickerLauncher.Core.History`;
  - `TickerHistory.Remember(string symbol, string? name = null, string? exchange = null)` — пустые `name` / `exchange` не затирают уже известные;
  - `TickerHistory.Find(string symbol) : HistoryEntry?`;
  - `Items` и `Suggest` по-прежнему возвращают тикеры (`IReadOnlyList<string>`), `SuggestionSession` не меняется;
  - `LaunchResult` получает свойства `LongName` и `PrimaryExchange` (`string`, по умолчанию `""`) последними необязательными параметрами.

- [ ] **Шаг 1. Тесты.**

```csharp
[Fact]
public void History_keeps_company_name_and_reads_legacy_file()
{
    var dir = Path.Combine(Path.GetTempPath(), "tl-hist-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(dir);
    var path = Path.Combine(dir, "history.json");
    File.WriteAllText(path, "[\"MSFT\",\"brk.b\"]");
    var history = new TickerHistory(10, path);
    Assert.Equal(["MSFT", "BRK B"], history.Items);
    Assert.Equal(new HistoryEntry("MSFT", "", ""), history.Find("msft"));

    history.Remember("AAPL", "Apple Inc.", "NASDAQ");
    history.Remember("aapl");
    Assert.Equal(new HistoryEntry("AAPL", "Apple Inc.", "NASDAQ"), new TickerHistory(10, path).Find("AAPL"));
}

[Fact]
public void Corrupt_history_starts_empty()
{
    var path = Path.Combine(Path.GetTempPath(), "tl-bad-" + Guid.NewGuid().ToString("N") + ".json");
    File.WriteAllText(path, "{ not json");
    Assert.Empty(new TickerHistory(10, path).Items);
}
```

  В `ConnectionTests`, в существующем успешном запуске AAPL, дописать проверку названия и биржи. Значения взять из инструмента AAPL в `FakeTwsServer`, например `Assert.Equal("Apple Inc.", result.LongName)` и `Assert.Equal("NASDAQ", result.PrimaryExchange)`.
- [ ] **Шаг 2.** `dotnet test tests/TickerLauncher.Core.Tests tests/TickerLauncher.Ib.Tests -c Release`. Ожидание: падает на компиляции.
- [ ] **Шаг 3. Реализация.**
  - Файл истории — массив объектов `{"symbol","name","exchange"}`.
  - При загрузке элемент-строка — это старый формат: тикер без названия.
  - `LaunchAsync` заполняет `LongName` / `PrimaryExchange` из `selection.Contract`. `AppHost.LaunchAsync` передаёт их в `Remember`.
- [ ] **Шаг 4.** Тот же запуск, затем полная проверка. Ожидание: всё зелёное.
- [ ] **Шаг 5.** Коммит `Remember company name and exchange in history`.

### Task 4: тексты статуса и проверка полей настроек

**Файлы:**
- Создать: `src/TickerLauncher.Core/Text/ConnectionText.cs`
- Создать: `src/TickerLauncher.Core/Settings/SettingsFields.cs`
- Тест: `tests/TickerLauncher.Core.Tests/CoreLogicTests.cs`

**Интерфейсы:**
- `ConnectionText`. Состояние соединения передаётся как `bool connected, bool connecting`, потому что Core не знает про `LinkState` из Ib.
  - `ConnectionText.Account(int port) : string` → `7497` = `"paper"`, `7496` = `"live"`, иначе `"порт N"`.
  - `ConnectionText.Footer(bool connected, bool connecting, int port) : string` → `"TWS подключена · paper"` / `"Подключение к TWS…"` / `"Нет соединения с TWS"`.
  - `ConnectionText.TitlePill(bool connected, bool connecting, int port) : string` → `"Подключено · paper 7497"` (при другом порту `"Подключено · порт 4002"`) / `"Подключение…"` / `"Нет соединения"`.
- `SettingsFields`: `static bool TryPort(string? text, out int value, out string error)`, `TryClientId`, `TryHost(string?, out string, out string)`, `TryHistorySize`, `TryUpdateUrl`. Тексты ошибок берутся из `SettingsWindow.TryRead`:
  - порт не число — «Порт должен быть числом. Для paper обычно 7497, для live — 7496.», вне диапазона — «Порт должен быть от 1 до 65535.»;
  - clientId не число — «clientId должен быть числом, по умолчанию 77.», вне диапазона — «clientId должен быть от 0 до 999999.»;
  - пустой адрес — «Укажите адрес, обычно 127.0.0.1.»;
  - размер истории — «Размер истории — число от 1 до 200.»;
  - канал обновлений — «Канал обновлений — адрес https:// без логина и пароля в ссылке.» (через `UpdateFeed.IsAcceptableFeed`, пусто — допустимо).

- [ ] **Шаг 1. Тесты:** `[Theory]` на `Account` (7497, 7496, 4002); на `Footer` и `TitlePill` для трёх состояний с портом 7497 и одного с 4002. `[Theory]` на каждую `Try*`:
  - `TryPort`: «7497» → 7497 без ошибки; «abc» — первая ошибка; «0» и «70000» — вторая ошибка; « 7496 » принимается (пробелы срезаются).
  - `TryClientId`: «77» → 77; «-1» — ошибка диапазона.
  - `TryHost`: «» — ошибка; « 127.0.0.1 » → «127.0.0.1».
  - `TryHistorySize`: «0» и «201» — ошибка.
  - `TryUpdateUrl`: «http://x» — ошибка; «» → «».
- [ ] **Шаг 2.** `dotnet test tests/TickerLauncher.Core.Tests -c Release`. Ожидание: падает на компиляции.
- [ ] **Шаг 3. Реализация.** В `SettingsWindow.TryRead` заменить разбор полей на вызовы `SettingsFields`, чтобы тексты жили в одном месте. Старое окно ещё работает до задачи 5.
- [ ] **Шаг 4.** Полная проверка. Ожидание: всё зелёное.
- [ ] **Шаг 5.** Коммит `Move settings field checks and status texts to Core`.

### Task 5: новая строка ввода тикера

**Файлы:**
- Изменить: `src/TickerLauncher.App/Windows/LauncherWindow.xaml`, `LauncherWindow.xaml.cs`
- Изменить: `tests/TickerLauncher.App.Tests/StaStartupTests.cs` (`Capture` для popup)

**Интерфейсы:**
- Потребляет: `TickerHistory.Find` (задача 3), `ConnectionText.Footer` (задача 4), ключи `Group*`, `AppAccent` (задача 2).
- Сохраняет:
  - `LauncherWindow(AppHost host)`, `Open(IntPtr previousForeground)`;
  - имя поля `Input` (для `FindName`);
  - журнальные строки `popup show attempt`, `popup shown`.
- Строка списка: `private sealed record SuggestionRow(string Text, string Name, string Exchange, bool Selected)`. `Text` — тикер с префиксом группы, если он набран, как сейчас.

- [ ] **Шаг 1. Тест.** В `StaStartupTests` история заполняется через `host.History.Remember("AAPL", "Apple Inc.", "NASDAQ")` и `host.History.Remember("AMD")`. После `input.Text = "A"` проверить:
  - видимый текст «Apple Inc.» (через обход дерева, как `FindButtonOrNull`, но по `TextBlock.Text`);
  - текст «Нет соединения с TWS» внизу (порт 1 в тесте — соединения нет).
- [ ] **Шаг 2.** `dotnet test tests/TickerLauncher.App.Tests -c Release`. Ожидание: FAIL, «Apple Inc.» не найден.
- [ ] **Шаг 3. Реализация** по макету А и разделу «Строка ввода тикера» спецификации.
  - Ширина 600, шрифт поля 22.
  - Иконка `SymbolRegular.Search24`, плашка группы, заголовок «Недавние» при пустом поле.
  - Строки: тикер, название, биржа; выделенная строка — фон и полоска `AppAccent` слева.
  - Нижняя полоса: точка `AppSuccess` / `AppWarning` / `AppDanger`, текст `ConnectionText.Footer`, подсказки «↑↓ выбрать», «Tab дополнить», «Enter открыть».
  - Ошибка — строка `AppDanger` под полем и красная рамка поля, как сейчас делает `SetError`.
  - Фон: Mica или Acrylic, если WPF-UI даёт его для окна без рамки без задержки показа; иначе сплошной `Background`. Решение записать в этот план.
  - Логику клавиш, позиционирования, `OnDeactivated`, `ClosePopup` не трогать.
- [ ] **Шаг 4.** Полная проверка и смоук. Открыть `popup-dark.png` и `popup-light.png` и сравнить с макетом. Ожидание: всё зелёное, скриншоты похожи на макет.
- [ ] **Шаг 5.** Коммит `Redesign ticker popup in Windows 11 style`.

**Фон строки ввода (решение по шагу 3): сплошной, без Mica и Acrylic.** Окно залито `ApplicationBackgroundBrush` из WPF-UI (тёмная тема #202020, светлая #FAFAFA), нижняя полоса — `SolidBackgroundFillColorSecondaryBrush`. Скруглённые углы и тень рисует само окно, как раньше. Почему не Mica и не Acrylic:
- DWM рисует системный фон только у обычного окна, а строка ввода — прозрачное окно (`AllowsTransparency`, то есть `WS_EX_LAYERED`): на нём держатся скруглённые углы, тень и плавное появление. Для Mica пришлось бы менять сам способ показа окна, а это риск задержки и мигания при каждом открытии.
- Mica у DWM рисуется только у активного окна. Если Windows не отдаст строке ввода фокус сразу, фон будет сплошным или перескочит при активации.
- Скриншоты для CI снимаются через `RenderTargetBitmap`, системный фон на них не попадает: `popup-*.png` показывали бы пустое окно.
- На Windows 10 Mica нет, сплошной фон выглядит одинаково на обеих системах.

### Task 6: каркас окна настроек и мгновенное применение

**Файлы:**
- Изменить: `src/TickerLauncher.App/Windows/SettingsWindow.xaml`, `SettingsWindow.xaml.cs` (переписать)
- Создать: `src/TickerLauncher.App/Windows/Settings/SettingsPage.cs` (enum)
- Изменить: `src/TickerLauncher.App/AppHost.cs` (метод `Update`)
- Изменить: `src/TickerLauncher.App/App.xaml.cs` (`OpenSettings`, `RunSmokeUi`)
- Тест: `tests/TickerLauncher.App.Tests/StaStartupTests.cs`, `tests/TickerLauncher.App.Tests/SettingsWindowTests.cs` (создать)

**Интерфейсы:**
- Потребляет: `ConnectionText.TitlePill` (задача 4). За темой Windows приложение следит само (задача 2, решение R7), окну ничего вызывать не нужно.
- Даёт:
  - `public enum SettingsPage { General, Connection, Updates, About }`;
  - `SettingsWindow(AppHost host)` — `ui:FluentWindow` с `ui:TitleBar`, плашкой статуса `ConnectionText.TitlePill` и `ui:NavigationView` с четырьмя пунктами («Основное», «Подключение», «Обновления», «О программе»);
  - `SettingsWindow.ShowPage(SettingsPage page)`;
  - `SettingsWindow.CurrentPage : SettingsPage`;
  - `SettingsWindow.Report(SettingsApplyResult result)` показывает «Сохранено» на 2 секунды или текст ошибки / предупреждения. Через `ui:Snackbar` или строку внизу окна — на выбор исполнителя;
  - `AppHost.Update(Action<AppSettings> change, string? tokenChange = null) : SettingsApplyResult` клонирует `Settings`, применяет `change`, вызывает `Apply`;
  - `public interface ISettingsPage { void CommitPendingEdits(); }` в `Windows/Settings/SettingsPage.cs`. `SettingsWindow` в `Closing` вызывает его у каждого раздела;
  - `SettingsWindow.Reactivate()`: `Show`, если окно скрыто, и `Activate`, без перезагрузки полей. `App.OpenSettings` вызывает его для уже открытого окна;
  - окно меняет размер, `MinWidth = 720`, `MinHeight = 520`, первоначальный размер 860×640;
  - разделы — `UserControl : ISettingsPage` с конструктором `(AppHost host, SettingsWindow owner)`, их создают задачи 7–9. В этой задаче вместо каждого раздела заглушка с заголовком.
- Навигация:
  - `NavigationView` с готовыми экземплярами разделов: через провайдер страниц WPF-UI 4.3.0, если он принимает готовые экземпляры;
  - иначе по клику пункта меню подменять содержимое `ContentPresenter`. Что выбрано, записать в план.
- Кнопок «Сохранить» и «Отмена» нет. `OnSave`, `TryRead`, `LoadFrom` удаляются. `App.OpenSettings` для уже открытого окна вызывает только `Show` / `Activate`.

- [ ] **Шаг 1. Тесты** (`SettingsWindowTests`, на STA-потоке по образцу `StaStartupTests`):
  - `ShowPage(SettingsPage.Updates)` → `CurrentPage == Updates`;
  - `host.Update(s => s.DisplayGroup = 3)` → `host.Settings.DisplayGroup == 3`, файл `settings.json` содержит `"displayGroup": 3`;
  - повторное открытие: `ShowPage(SettingsPage.Updates)`, запомнить объект содержимого раздела, затем `window.Reactivate()` → `CurrentPage` по-прежнему `Updates`, содержимое — тот же объект (разделы не пересоздаются, значит, введённое в них не теряется).
  - `StaStartupTests.Capture`: после этой задачи старой кнопки нет. `settings-<theme>.png` снимается на «Основном», `settings-<theme>-hover.png` — после `ShowPage(SettingsPage.Connection)`. Подсветка кнопки «Проверить соединение» включается, только если кнопка найдена (`FindButtonOrNull`). Задача 8 снова делает поиск строгим.
  - Занятая горячая клавиша:
    - первый `GlobalHotkey` на своём `HwndSource` регистрирует `Ctrl+Alt+F11`;
    - второй, принадлежащий `host`, зарегистрирован на `Ctrl+Alt+F12`;
    - `host.Update(s => s.Hotkey = "Ctrl+Alt+F11")` → `Warning` содержит «горячая клавиша не включилась», а второй `GlobalHotkey` по-прежнему держит `Ctrl+Alt+F12`, потому что `TryApply` восстанавливает прежнее сочетание.
    - Сохранение в файл в этом случае задача 7 перенесёт в обработчик записи сочетания: сначала `TryApply`, потом `Update`.
- [ ] **Шаг 2.** `dotnet test tests/TickerLauncher.App.Tests -c Release`. Ожидание: FAIL.
- [ ] **Шаг 3.** Реализация по интерфейсам выше. `RunSmokeUi` не меняется: `new SettingsWindow(_host)`, `Show`, проверка видимости.
- [ ] **Шаг 4.** Полная проверка и смоук. Ожидание: всё зелёное.
- [ ] **Шаг 5.** Коммит `Settings window shell with navigation and instant apply`.

**Навигация (решение по шагу 3): провайдер страниц WPF-UI с готовыми экземплярами.** Окно создаёт четыре раздела один раз и отдаёт их `NavigationView` через `SetPageProviderService` (`INavigationViewPageProvider.GetPage(Type)` возвращает уже созданный экземпляр). Проверено по WPF-UI 4.3.0 (сборка и исходники тега `4.3.0`):
- Провайдер ищет раздел по типу, поэтому у каждого раздела свой класс. Пункты меню в XAML задают только `TargetPageTag`, а `TargetPageType` окно ставит в коде по типу экземпляра. `ShowPage` переходит по тегу (`Navigate(string)`): словарь «тип → пункт» `NavigationView` заполняет раньше, при инициализации, и в нём типов из кода нет.
- Вариант «по клику подменять `ContentPresenter`» не подходит: клик по `NavigationViewItem` всегда вызывает внутреннюю навигацию, а она бросает `InvalidOperationException`, если у пункта нет `TargetPageType`. Использовать `NavigationView` только как меню нельзя.
- Раздел показывается во `NavigationViewContentPresenter`, а это `Frame`. Отсюда три следствия:
  - навигация завершается асинхронно (приоритет `Background`) и проигрывает переход `FadeInWithSlide` 200 мс. Тесты ждут через `SettingsWindowTests.WaitForSection`;
  - `Frame` не передаёт содержимому цвет текста и шрифт окна. Окно само ставит каждому разделу `Foreground = TextFillColorPrimaryBrush` и `FontFamily = UiFont`;
  - переходить можно только после `Loaded` у `NavigationView`. `ShowPage` до этого лишь запоминает `CurrentPage`, а `Loaded` открывает его.
- Заглушки разделов лежат в `Windows/Settings/PlaceholderPages.cs` под окончательными именами `GeneralPage`, `ConnectionPage`, `UpdatesPage`, `AboutPage` с конструктором `(AppHost host, SettingsWindow owner)`. Задачи 7–9 удаляют оттуда свой класс (рядом с новым `GeneralPage.xaml` он не скомпилируется), задача 9 удаляет файл. `SettingsWindow` менять не нужно.

**Остальное, что решено в задаче 6:**
- **`Report`** — внизу области раздела (`NavigationView.ContentOverlay`). Успех: тихая плашка «Сохранено» на 2 секунды. `Warning` при `Saved == true`: `ui:InfoBar` «Сохранено, но не всё применилось» с текстом предупреждения. `Saved == false`: `InfoBar` «Не сохранено» с текстом ошибки. `InfoBar` остаётся, пока его не закроют или пока следующее изменение не сохранится без замечаний.
- **Фон.** `WindowBackdropType="Mica"`, свой `Background` окно не задаёт: на Windows 11 WPF-UI убирает фон ради Mica, на Windows 10 остаётся сплошной `ApplicationBackgroundBrush` из стиля `FluentWindow`. Область разделов без отдельной подложки, как в макете А (`NavigationViewContentBackground` прозрачный).
- **Смена темы при открытом окне.** WPF-UI перекрашивает Mica и рамку только у главного окна приложения (это строка ввода). Окно настроек подписано на `ApplicationThemeManager.Changed` и вызывает `WindowBackgroundManager.UpdateBackground` для себя, иначе после переключения темы в задаче 7 светлый текст оказался бы на тёмной Mica. Тест: `Window_frame_follows_the_app_theme`.
- **Скриншоты.** Mica рисует DWM, в `RenderTargetBitmap` её нет, поэтому `StaStartupTests.Save` подкладывает под `FluentWindow` сплошной `ApplicationBackgroundBrush` — так окно выглядит на Windows 10.
- **Тесты не трогают автозапуск.** `AppHost.ApplyAutostart` (internal, `init`) по умолчанию `Autostart.Apply`. `SettingsWindowTests.NewHost` подменяет его, чтобы `Update` в тестах не менял ключ `Run` у того, кто их запускает.
- **`ThemeManager.EnsureResources`** больше не добавляет второй словарь темы после `Apply`: WPF-UI подменяет `ThemesDictionary` обычным словарём с тем же `Source`, и второй тёмный словарь закреплял тёмную тему (светлые скриншоты выходили тёмными).

### Task 7: раздел «Основное»

**Файлы:**
- Создать: `src/TickerLauncher.App/Windows/Settings/GeneralPage.xaml`, `GeneralPage.xaml.cs`
- Тест: `tests/TickerLauncher.App.Tests/SettingsWindowTests.cs`

**Интерфейсы:**
- Потребляет: `AppHost.Update`, `SettingsWindow.Report` (задача 6), `HotkeyParser`, `GlobalHotkey`, `TwConnection.DisplayGroups` / `DisplayGroupsChanged`.
- Состав раздела по спецификации:
  - семь кружков группы (`AutomationProperties.Name` = «Группа N»);
  - раскрывающаяся карточка «Сейчас в TWS»: строки как в нынешнем `LiveRow`, клик выбирает группу;
  - горячая клавиша: клавиши, кнопка «Изменить» и запись сочетания. Логика `OnHotkeyPreview` переезжает сюда без изменений. Подсказка «Ctrl+Space часто занят переключением языка. Попробуйте Ctrl+Alt+Space.»;
  - тема (`ComboBox`: «Тёмная», «Светлая», «Как в Windows» → `dark` / `light` / `system`);
  - `ui:ToggleSwitch` «Запускать вместе с Windows»;
  - `ui:NumberBox` «Помнить тикеров» (1–200). `Minimum` / `Maximum` у `NumberBox` не задавать: он сам подрезал бы 250 до 200. Диапазон проверяет `SettingsFields.TryHistorySize`, который показывает ошибку.

- [ ] **Шаг 1. Тесты:**
  - клик по кружку «Группа 4» (через `RaiseEvent` на кнопке) → `host.Settings.DisplayGroup == 4`;
  - выбор «Как в Windows» → `host.Settings.Theme == "system"`;
  - `NumberBox` = 250 → `host.Settings.HistorySize` не меняется и показана ошибка «Размер истории — число от 1 до 200.»;
  - запись сочетания при занятом `Ctrl+Alt+F11` (как в задаче 6) → `host.Settings.Hotkey` прежний.
- [ ] **Шаг 2.** Запуск тестов App. Ожидание: FAIL.
- [ ] **Шаг 3.** Реализация. Каждое изменение идёт через `host.Update(...)` и `owner.Report(...)`. Горячая клавиша: сначала `GlobalHotkey.TryApply`, при успехе `host.Update(s => s.Hotkey = …)`.
- [ ] **Шаг 4.** Полная проверка. Ожидание: всё зелёное.
- [ ] **Шаг 5.** Коммит `Settings: general page`.

### Task 8: раздел «Подключение»

**Файлы:**
- Создать: `src/TickerLauncher.App/Windows/Settings/ConnectionPage.xaml`, `ConnectionPage.xaml.cs`
- Тест: `tests/TickerLauncher.App.Tests/SettingsWindowTests.cs`, `StaStartupTests.cs`

**Интерфейсы:**
- Потребляет: `SettingsFields.TryPort` / `TryHost` / `TryClientId`, `ConnectionText` (задача 4), `TwConnection.SelfTestAsync`, `ReconnectNow`, `StateChanged`, `LastConnectError`, `LastConnectDetail`, `UserText.For`.
- Состав раздела по спецификации:
  - **карточка статуса** с кнопками «Проверить соединение» (текст кнопки ровно такой, тест скриншотов ищет его) и «Переподключить». Результат проверки форматируется как нынешний `SettingsWindow.Format(SelfTestReport)`, перенести без изменений;
  - **«Счёт»**: `RadioButton` «Paper (7497)», «Live (7496)», «Другой порт» с `TextBox`. При выборе Live — `ui:InfoBar` с предупреждением «Сначала проверьте всё на paper.»;
  - **`ui:CardExpander` «Дополнительно»**: поля «Адрес» и «clientId» с подсказкой «TWS на этом компьютере. 7497 — paper, 7496 — live.».
- Применение текстовых полей:
  - по `LostKeyboardFocus` или Enter, а также из `SettingsWindow.Closing` (через `public void CommitPendingEdits()`, который `SettingsWindow` вызывает у каждого раздела);
  - неверное значение — текст ошибки под полем, `Update` не вызывается.
- Скриншоты: `StaStartupTests.Capture` снимает `settings-<theme>.png` на разделе «Основное», а `settings-<theme>-hover.png` — на разделе «Подключение» с подсвеченной кнопкой «Проверить соединение» (как сейчас, через кисти hover WPF-UI).

- [ ] **Шаг 1. Тесты:**
  - ввод «7496» в поле «Другой порт» без ухода фокуса, затем `window.Close()` → `host.Settings.Port == 7496`;
  - ввод «abc» и `Close()` → порт прежний, исключения нет;
  - выбор Live → `InfoBar.IsOpen == true`, `host.Settings.Port == 7496`.
- [ ] **Шаг 2.** Запуск тестов App. Ожидание: FAIL.
- [ ] **Шаг 3.** Реализация.
- [ ] **Шаг 4.** Полная проверка, открыть `settings-*-hover.png`. Ожидание: всё зелёное, на hover-скриншотах раздел «Подключение».
- [ ] **Шаг 5.** Коммит `Settings: connection page`.

### Task 9: разделы «Обновления» и «О программе»

**Файлы:**
- Создать: `src/TickerLauncher.App/Windows/Settings/UpdatesPage.xaml(.cs)`, `AboutPage.xaml(.cs)`
- Изменить: `src/TickerLauncher.App/Updates/AppUpdate.cs` (только чтение состояния для показа)
- Тест: `tests/TickerLauncher.App.Tests/SettingsWindowTests.cs`

**Интерфейсы:**
- Потребляет:
  - `AppHost.Update(change, tokenChange)`, `AppHost.RequestUpdateCheck()`;
  - `GitHubFeed.ProbeAsync` / `Describe`, `TokenVault.Unprotect`, `UpdateFeed.Resolve` / `Redact`, `SettingsFields.TryUpdateUrl`;
  - `AppVersion.Display`, `LogLocation.DirectoryPath()`.
- Даёт:
  - `AppHost.UpdateState : string` — строка состояния обновлений: «Обновлений нет», «Скачана версия X — перезапустить» или текст `GitHubFeed.Describe(FeedAccess.NoToken)`;
  - событие `AppHost.UpdateStateChanged`. `App` обновляет их из `AppUpdate.Ready`, `PendingCleared` и `Note`.
- **«Обновления»:**
  - версия и состояние, кнопка «Проверить обновления»;
  - токен: `PasswordBox` и кнопки «Сохранить токен», «Проверить доступ», «Удалить токен». Логику перенести из нынешних `OnProbeFeed` / `OnClearToken`. Подсказки — из `RefreshTokenHint`;
  - «Дополнительно»: поле «Канал обновлений» с подсказкой «Пусто — приватный репозиторий rkhakov/ticker-launcher. Сборки наружу не публикуются.».
- **«О программе»:**
  - версия, «Только TWS. Заявки не отправляются.»;
  - кнопка «Открыть папку журнала» (`Process.Start("explorer.exe", LogLocation.DirectoryPath())`);
  - ссылка «README» на `https://github.com/rkhakov/ticker-launcher#readme`.

- [ ] **Шаг 1. Тесты:**
  - «Сохранить токен» со строкой «short» → ошибка «Токен не похож на ключ GitHub.», `UpdateTokenProtected` пуст;
  - с валидной строкой из 40 символов → `UpdateTokenProtected` не пуст, `PasswordBox` очищен;
  - «Удалить токен» → `UpdateTokenProtected == ""`;
  - канал `http://x` → ошибка, `UpdateUrl` прежний.
- [ ] **Шаг 2.** Запуск тестов App. Ожидание: FAIL.
- [ ] **Шаг 3.** Реализация.
- [ ] **Шаг 4.** Полная проверка. Ожидание: всё зелёное.
- [ ] **Шаг 5.** Коммит `Settings: updates and about pages`.

### Task 10: уборка, README и итоговая проверка

**Файлы:**
- Изменить: `src/TickerLauncher.App/Theme/Controls.xaml` (удалить всё, что больше никто не использует; если пусто — удалить файл и ссылку в `App.xaml`)
- Изменить: `src/TickerLauncher.App/Theme/ThemeManager.cs` (перестать выставлять старые ключи, которые задача 2 оставила для нынешних окон, если их больше никто не использует)
- Изменить: `README.md` (раздел «Настройки»: разделы окна, мгновенное применение, тема «Как в Windows»)
- Тест: `tests/TickerLauncher.App.Tests/ThemeTests.cs`

**Закрепить акцент (решение R9).** WPF-UI выводит оттенки акцента из базового цвета. Поэтому сейчас в тёмной теме заливки становятся `#D3F1FF`, ссылки белыми, а отмеченные переключатели — `#ADE5FF` вместо `#60CDFF`. `ThemeManager.Apply` должен после смены темы перезаписывать кисти акцента WPF-UI, которыми пользуются элементы управления: `AccentFillColorDefaultBrush` и соседние состояния, `AccentTextFillColor*Brush`, `SystemAccentColor*`. Имена сверить с 4.3.0. Видимый акцент должен быть ровно `UiPalette.Accent(light)` в обеих темах, а текст на акцентной заливке — `UiPalette.OnAccent(light)`.

- [ ] **Шаг 0. Тест R9:** после `Apply("dark")` цвет кисти `AccentFillColorDefaultBrush` равен `#60CDFF`, после `Apply("light")` — `#005FB8`. Ресурсная кисть текста-акцента (ссылки) в тёмной теме — тоже `#60CDFF`. Сначала тест падает, затем реализация, затем тест проходит.
- [ ] **Шаг 1.** Найти неиспользуемые ключи: `rg -o 'x:Key="[^"]+"' src/TickerLauncher.App/Theme/Controls.xaml`, по каждому `rg` в `src` и `tests`. Удалить неиспользуемые.
- [ ] **Шаг 2.** Обновить README.
- [ ] **Шаг 3.** Полная проверка и смоук. Ожидание: всё зелёное, три строки в журнале.
  - Удаление неявных стилей из `Controls.xaml` (`TextBox`, `PasswordBox`, `ComboBox`, `ScrollViewer`, `CheckBox`) меняет вид разделов, которые их переопределяли, и строки ввода. После удаления посмотреть все скриншоты и, при необходимости, временные снимки «Обновлений» и «О программе» в обеих темах.
  - Переопределения стилей внутри разделов, которые были нужны только против старых неявных стилей, убрать.
- [ ] **Шаг 4. Ручная проверка** (решение R10). Исполнитель делает то, что можно сделать автоматически: обычный запуск exe без `--smoke-test`, в журнале `hotkey registration success`, затем корректное завершение. Остальное — фокус, мониторы, скорость на глаз, смена темы Windows, TWS paper — он выписывает в отчёт как список проверок для владельца, отмечая, что не проверено:
  - запуск `bin/Release/.../TickerLauncher.exe`; горячая клавиша открывает строку на мониторе с активным окном, Esc возвращает фокус;
  - тема «Как в Windows»: смена темы в «Параметры → Персонализация → Цвета» перекрашивает открытое окно настроек и следующую строку ввода;
  - строка ввода открывается так же быстро, как до редизайна (на глаз, 10 раз подряд);
  - на paper — если TWS доступна; если нет, так и написать.
- [ ] **Шаг 5.** Коммит `Remove legacy styles and document new settings`.
