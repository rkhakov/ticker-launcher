# Ticker Launcher UI redesign in the Windows 11 style

Date: 2026-11-27. Status: draft for approval.

## Why

Ticker Launcher is a tray app. In the middle of trading, a trader presses a hotkey, types a ticker, presses Enter, and the linked TWS windows switch to that stock.

The owner does not like the current UI:

- It looks like a program from the 2010s.
- The settings are hard to manage. Everything is on one long scrolling page of five cards: connection, TWS group, hotkey, behavior, updates. Some settings are needed every day and others only once ever, but they are all mixed together. Every change has to be confirmed with the «Сохранить» (Save) button.

The ticker popup is opened dozens of times a day and in a hurry. Speed and clarity matter more than decoration.

## Goals

1. Both windows (the ticker popup and the settings) look like native Windows 11 apps: Fluent style, Mica background, the Segoe UI Variable font, system icons, and dark, light and "same as Windows" themes. The reference is the "option A" mockup that the owner chose.
2. The settings are split into sections with a menu on the left. Everyday settings are separated from one-time ones.
3. Settings changes apply immediately, without a «Сохранить» button.
4. The ticker popup shows more context: the company name and exchange for recent tickers, the TWS connection status, and key hints.

## Non-goals

- New trading features. The app does not place or cancel orders and does not request market data, and this does not change.
- Moving to .NET 10. This is a separate task.
- A new app or tray icon, or a new tray menu.
- Other interface languages. All text stays in Russian, in the same tone as now.

## Anti-goals (a failure even if everything works)

- The ticker popup opens more slowly than now or needs more key presses.
- The familiar workflow changes: hotkey → ticker → Enter, arrow keys, Tab, Esc, clicking a row, the `2 AAPL` / `2:AAPL` group prefix.
- The group colors no longer match the chain colors in TWS.
- The result is "almost Windows": new controls mixed with old styles.
- Text contrast is below WCAG AA (4.5:1) in any theme.
- Applying settings immediately disturbs TWS: for example, it reconnects on every digit while a person is typing the port.

## Constraints

- **Platform.** WPF, currently `net8.0-windows`. The project will soon move to .NET 10 (a separate task), and everything must work on both versions.
- **Library.** WPF-UI 4.3.0 (lepoco/wpfui, MIT). It supports net8.0-windows, net9.0-windows and net10.0-windows. Versions 4.2.0 and older are marked on NuGet as having critical bugs; do not use them.
- **Windows 10.** The main system is Windows 11. Windows 10 has no Mica: the windows must look fine on a solid background.
- **Ticker popup behavior to preserve** (currently in `Windows/LauncherWindow.xaml.cs`):
  - the window is always on top and does not appear in the taskbar or in Alt+Tab (`WS_EX_TOOLWINDOW`);
  - it opens in the center of the active monitor, taking DPI into account;
  - it closes when it loses focus, but not in the first 200 ms after opening;
  - after closing, it returns focus to the window that was active before it was called up;
  - autocomplete and selection from the history through `SuggestionSession`, the group badge through `TickerParser.PeekGroup`.
- **CI smoke test.** `TickerLauncher.exe --smoke-test` looks for the lines `tray created`, `popup shown` and `exe icon embedded=True` in the log. `App.RunSmokeUi` opens the ticker popup and the settings window and checks that both are visible on screen. This must keep working.
- **UI tests.** `tests/TickerLauncher.App.Tests/StaStartupTests.cs` takes the screenshots `popup-dark.png`, `popup-light.png`, `settings-dark.png`, `settings-dark-hover.png`, `settings-light.png`, `settings-light-hover.png` and `tray-icon.png`. It looks for the «Проверить соединение» (Check connection) button, and for the `Input` field through `FindName`. CI uploads the screenshots as an artifact and fails if the files are missing. The tests must be updated for the new UI while keeping the same set of screenshots: the owner uses them to review the result.
- **Palette and contrast.** `Core/Theme/UiPalette.cs` and the tests in `CoreLogicTests` check AA contrast for buttons, text and group badges. The new palette goes through the same tests.
- **Applying settings.** All changes go through `AppHost.Apply`. After the fixes on the `fix/review-findings` branch, it returns `SettingsApplyResult(Saved, Warning)`: if the file could not be written, nothing changes. Values are validated by `SettingsValidator` and stored by `JsonSettingsStore` (`%AppData%\TickerLauncher\settings.json`).
- **Order of work.** First the fixes from the `fix/review-findings` branch are merged into `main`, and the redesign is built on top of them: the fixes change the same files (`AppHost.cs`, `SettingsWindow.xaml.cs`, `App.xaml.cs`). If they have not been merged by the time work starts, branch the redesign off `fix/review-findings` and rebase it onto `main` after the merge.

## Approaches

1. **The WPF-UI library** (chosen by the owner). Ready-made Windows 11 controls: `FluentWindow` with `TitleBar`, `NavigationView`, `Card` / `CardExpander`, `ToggleSwitch`, `NumberBox`, `SymbolIcon`, `ApplicationThemeManager` and `SystemThemeWatcher`.
   - Pros: the fastest option and the closest to mockup A.
   - Cons: a third-party dependency; its styles replace `Theme/Controls.xaml` and most of `ThemeManager`.
2. **The built-in Fluent theme in WPF** (`ThemeMode`).
   - Pros: no third-party libraries.
   - Cons: needs .NET 9+; in .NET 10 the API is still experimental (WPF0001); there is no section menu, cards or toggle switch, so we would have to draw them ourselves.
3. **Custom styles in the current XAML.**
   - Pros: no dependencies, full control.
   - Cons: the most work and the risk of "almost like Windows".

The first one was chosen: it provides exactly the controls in mockup A, proven on Windows 11, and the second one comes down to the third anyway.

## What has been decided

The owner chose the "option A, like Windows 11" direction and the WPF-UI library. Everything else below is my proposal. It was shown in the mockups, but the owner approved it only together with this document.

### Reference

- **What there is.** The chosen mockup is next to this document: [2026-11-27-ui-redesign-mockup-a.html](2026-11-27-ui-redesign-mockup-a.html). It shows the ticker popup and the «Основное» (General) section in the dark theme.
- **What the mockup does not show.** The «Подключение» (Connection), «Обновления» (Updates) and «О программе» (About) sections and the light theme are built from the same elements (row cards with an icon, a label and a control on the right; expandable cards) following the description below.
- **How to accept the result.** The windows look like the mockup and the description, and where the mockup says nothing, like standard WPF-UI Fluent. A pixel-perfect match is not required.

### Accent color: fixed

- **Color.** The accent is not taken from the Windows settings. It is the fixed standard Windows 11 blue: #60CDFF in the dark theme (as in the mockup) and #005FB8 in the light theme.
- **Why.** This way the contrast tests check exactly the colors the user sees, the CI screenshots are the same on any machine, and for most people the app still looks like the system.
- **Where it is set.** The accent colors and the other brushes that override WPF-UI are set in `UiPalette`. The contrast tests check them and `ThemeManager` takes them from there, so that what is checked and what is shown do not drift apart.

### Contrast

- **Primary and secondary text** (hints, labels): at least 4.5:1 in both themes. Where the standard WPF-UI brushes are weaker (tertiary text in the light theme is about 3.3:1), we override them.
- **Disabled elements** look pale, as in standard Fluent. WCAG does not require contrast for inactive elements. The tests that currently require 4.5:1 for the `*-disabled` states are switched to this rule.

### Ticker popup

```
┌──────────────────────────────────────────────────────────┐
│ 🔍  A|                                     [ Группа 1 ]  │
├──────────────────────────────────────────────────────────┤
│ Недавние                                                 │
│▌AAPL   Apple Inc.                              NASDAQ    │
│ AMD    Advanced Micro Devices                  NASDAQ    │
│ AMZN   Amazon.com Inc.                         NASDAQ    │
├──────────────────────────────────────────────────────────┤
│ ● TWS подключена · paper        ↑↓ выбрать  Tab  Enter   │
└──────────────────────────────────────────────────────────┘
```

- **Size.** About 600 px wide instead of the current 720. The field font is 22–24 px instead of 36.
- **Appearance.** A window in the style of Windows 11 search: rounded corners, a system shadow, and a Mica or Acrylic background where available.
- **Field.** A search icon on the left and, on the right, the group badge in the group's color. The badge changes while a prefix is typed, as now.
- **List.**
  - The «Недавние» (Recent) heading when the field is empty, and matches from the history when something has been typed.
  - Each row has the ticker, company name and exchange.
  - The selected row has a background and an accent bar on the left.
  - Up to 8 rows, as now.
- **Bottom bar.**
  - On the left, a status dot and text: «TWS подключена · paper» (TWS connected · paper), «Подключение к TWS…» (Connecting to TWS…) or «Нет соединения с TWS» (No connection to TWS).
  - `paper` if the port is 7497, `live` if it is 7496, otherwise «порт N» (port N).
  - Key hints on the right.
- **Keys and clicks** work exactly as now.
- **Error** («Акция не найдена в TWS» (Stock not found in TWS) and others): a line below the field in the error color. The field gets a red border.
- **Success.** A short confirmation; the window closes after 600 ms, as now.
- **Company name and exchange.**
  - They are taken from the TWS response on a successful switch (`ContractDetails.LongName`, `PrimaryExch`) and stored in the history.
  - The `history.json` format changes: a list of entries (ticker, name, exchange) instead of a list of strings. The old format can still be read; its entries are shown without a name.
  - Until the name is known, the row shows only the ticker. We do not make separate TWS requests just to get names.

### Settings window

```
┌ Ticker Launcher — настройки        (● Подключено · paper 7497)   – ✕ ┐
│ ▌Основное       Основное                                            │
│  Подключение    ┌ Группа по умолчанию       ● ● ● ● ● ● ●          ┐│
│  Обновления     │ Горячая клавиша          [Ctrl][Alt][Space]  ✎  ││
│  О программе    │ Тема                     [Как в Windows ▾]      ││
│                 │ Запускать вместе с Windows          Вкл. (●)    ││
│                 │ Помнить тикеров                     [ 30 ⇕ ]    │┘
└─────────────────────────────────────────────────────────────────────┘
```

- **Window.** A `FluentWindow` with Mica and a `TitleBar`: a title and the minimize and close buttons.
  - The title bar has a connection status badge in the color of the state (green, yellow, red), for example «Подключено · paper 7497» (Connected · paper 7497).
  - The window can be resized and has a minimum size.
- **Section menu** (`NavigationView`) on the left, with four sections.

**«Основное» (General)**
- **«Группа по умолчанию» (Default group).** Seven circles in the TWS colors, with a ring around the selected one, labeled «Куда уходит тикер без цифры» (Where a ticker without a digit goes). Below them is an expandable card, «Сейчас в TWS» (Now in TWS): a list of the groups and the tickers in them (what the «Сейчас в TWS» block shows now). Clicking a row selects that group.
- **«Горячая клавиша» (Hotkey).** The combination is shown as keys, with an «Изменить» (Change) button next to it.
  - Pressing the button starts recording: «Нажмите сочетание» (Press a key combination); Esc cancels.
  - After recording, the combination is registered immediately. If Windows refuses it, an error is shown and the old combination stays.
  - Hint: Ctrl+Space is often taken by the input language switch.
- **«Тема» (Theme).** A drop-down list: «Тёмная» (Dark), «Светлая» (Light), «Как в Windows» (Same as Windows).
- **«Запускать вместе с Windows» (Start with Windows).** A toggle switch.
- **«Помнить тикеров» (Tickers to remember).** A field with ± buttons (1–200).

**«Подключение» (Connection)**
- **Status card.** The state, the address and port, and the last error in plain language (from `LastConnectError` / `LastConnectDetail` through `UserText`). The buttons are «Проверить соединение» (Check connection; as now: AAPL and the list of groups, without changing the group) and «Переподключить» (Reconnect).
- **«Счёт» (Account).** A «Paper (7497)» / «Live (7496)» / «Другой порт» (Other port) selector with a field for the number.
  - Live only with a warning in the card: «Сначала проверьте всё на paper» (Check everything on paper first). This is what the README recommends.
- **«Дополнительно» (Advanced)** (an expandable card): the address and clientId with the current hints.

**«Обновления» (Updates)**
- The current version and status: «Обновлений нет» (No updates), «Скачана версия X — перезапустить» (Version X downloaded — restart) with a button, «Токен не задан» (Token not set).
- A «Проверить обновления» (Check for updates) button.
- **GitHub token.**
  - A password field and the buttons «Сохранить токен» (Save token), «Проверить доступ» (Check access) and «Удалить токен» (Delete token).
  - The hints and error descriptions are the same as now (`GitHubFeed.Describe`).
  - The token is saved only by the button, not when the field loses focus.
- **«Канал обновлений» (Update channel)** is in the «Дополнительно» (Advanced) expandable card.

**«О программе» (About)**
- The version and the line «Только TWS. Заявки не отправляются» (TWS only. No orders are sent).
- An «Открыть папку журнала» (Open log folder) button (`%LOCALAPPDATA%\TickerLauncher\logs`).
- A link to the README in the repository.

### How settings are applied

- **Immediately:** the group circles, the toggles, the theme, «Помнить тикеров».
- **Text fields** (port, address, clientId, update channel): after losing focus or on Enter. While the field has focus, we leave TWS alone.
- **An invalid value** is highlighted, and error text appears below the field (with the same wording as now in `SettingsWindow.TryRead`). It is not written to the file, and the previous value stays in memory.
- **Hotkey:** after the combination is recorded. **Token:** by its own button.
- **The result** of each change:
  - a quiet «Сохранено» (Saved) at the bottom of the window for a couple of seconds;
  - if `SettingsApplyResult.Saved == false` or there is a `Warning`, a notification with the text.
- There are no more «Сохранить» (Save) and «Отмена» (Cancel) buttons.
- Launching the app again brings up the settings window that is already open and does not reset what the person is changing in it (currently `OpenSettings` calls `LoadFrom` and overwrites the fields).

### Theme

- **A new `theme` value, `system`** («Как в Windows»): the app follows the system theme through `SystemThemeWatcher`.
  - `SettingsValidator` accepts `dark`, `light` and `system`.
  - People who have already set up the app keep their value. New installations default to `system`.
- **The group colors** stay as in `UiPalette.GroupFill` and `GroupText`.
- **Contrast.** The button and text colors in `UiPalette` are brought in line with the new palette; the contrast tests stay.

## What is left to the implementer

- Exact sizes, margins and animations. Follow the WPF-UI and Fluent defaults and compare with the mockup.
- **How to build the ticker popup:** a `FluentWindow` or a regular window with a Mica/Acrylic background. The condition is to preserve all the behavior from "Constraints" and not to slow down opening. If Mica behaves badly on a popup window (flicker, delay), a solid background is fine.
- **Icons:** from `SymbolRegular` in WPF-UI.
- **Code structure.** Code-behind can stay; moving to MVVM is not required.
- How exactly to rework `ThemeManager`: move it entirely to `ApplicationThemeManager` or keep a thin wrapper.
- How to update the screenshot tests: which elements to look for and what counts as the hover state.
- Leave the tray menu (the WinForms `ContextMenuStrip`) alone.

## How to verify

- The build succeeds and all tests are green, including contrast and screenshots.
- `--smoke-test` passes, and the log contains `tray created`, `popup shown`, `exe icon embedded=True`.
- The screenshots of both themes show the windows as in mockup A.
- Manually, on paper:
  - hotkey → ticker → Enter switches the group, and focus returns;
  - changing the port in the settings reconnects once, after leaving the field;
  - the «Как в Windows» theme follows a Windows theme change without a restart.
