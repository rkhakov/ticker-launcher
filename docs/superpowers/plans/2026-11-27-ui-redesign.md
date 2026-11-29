# Windows 11 style UI redesign: implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** redraw the ticker popup and the settings window in the Windows 11 style with WPF-UI, with a section menu and settings that apply immediately, without changing how the app behaves.

**Architecture:**
- **Theme.** WPF-UI provides the styles, the `FluentWindow` window and the controls. Our colors (accent, secondary text, group colors) are set in `Core/Theme/UiPalette.cs`, where the contrast tests check them, and `ThemeManager` applies them on top of the WPF-UI brushes.
- **Logic without WPF.** Everything that can be checked without windows lives in Core: the history with company names, the connection status texts, the settings field validation.
- **Windows.** The windows stay on code-behind. Each settings section is a separate `UserControl`.

**Stack:** .NET 8 (`net8.0-windows`, must also build on `net10.0-windows`), WPF, WPF-UI 4.3.0, xUnit.

**Specification:** `docs/superpowers/specs/2026-11-27-ui-redesign-design.md`, reference mockup — `docs/superpowers/specs/2026-11-27-ui-redesign-mockup-a.html`.

## General constraints

- The `WPF-UI` package, version exactly `4.3.0`. Do not use versions 4.2.0 and older (marked on NuGet as having critical bugs).
- The accent is fixed: `#60CDFF` in the dark theme, `#005FB8` in the light theme. The Windows accent is not picked up.
- The contrast of primary and secondary text, buttons and group badges is ≥ 4.5:1 in both themes. Disabled states are exempt from this requirement.
- The group colors are unchanged: `UiPalette.GroupFill` / `GroupText`.
- All interface text is in Russian. The wording of errors and hints is taken from the current code where it exists there.
- The ticker popup behavior from the "Constraints" section of the specification is fully preserved: topmost, `WS_EX_TOOLWINDOW`, the active monitor with DPI, closing on focus loss no earlier than 200 ms, returning focus, the ↑↓ Tab Enter Esc keys, clicking a row, the `2 AAPL` / `2:AAPL` prefix.
- The log still gets `tray created`, `popup shown`, `exe icon embedded=True`. `--smoke-test` passes.
- The test creates the screenshots `popup-dark.png`, `popup-light.png`, `settings-dark.png`, `settings-dark-hover.png`, `settings-light.png`, `settings-light-hover.png`, `tray-icon.png`; each file is at least 8000 bytes (`tray-icon.png` at least 80).
- The tray menu (`Tray/TrayController.cs`) does not change.
- The branch is `feature/ui-redesign` (already created from `fix/review-findings`), the working copy is `.claude/worktrees/ui-redesign`. Each task ends with a commit without co-author lines (do not add `Co-Authored-By`). Push only when the owner asks.
- Full check command: `TL_SCREENSHOT_DIR=<temporary folder> dotnet test TickerLauncher.sln -c Release`. Smoke test: `src/TickerLauncher.App/bin/Release/net8.0-windows/TickerLauncher.exe --smoke-test`, exit code 0, and `%LOCALAPPDATA%\TickerLauncher\logs\ticker-launcher.log` contains the three lines above.

## What to look for in review

1. **The settings window is closed while the cursor is still in the port field** (a value has been typed, focus has not left). Expected: the typed value is applied on closing; if it is invalid, it is not applied and breaks nothing. Test: task 7.
2. **The «Как в Windows» (Same as Windows) theme is selected and the user switches the Windows theme** while the ticker popup is hidden. Expected: the next time the popup opens, it has the new theme, without a restart. The test for the pure theme selection function is in task 2. The switch itself is checked manually in task 10.
3. **Another program is using the hotkey combination.** Expected: the old combination keeps working, there is an error below the field, and the new combination is not written to the file. Test: task 6.
4. **`history.json` is in the old format (a list of strings) or corrupt.** Expected: the old one is read without names, a corrupt one gives an empty history, and the app starts. Test: task 3.
5. **The exe is launched again while the settings are open with half-typed fields.** Expected: the window is activated and the input is not overwritten. Test: task 5.

---

### Task 1: Fluent palette and the «Как в Windows» theme in Core

**Files:**
- Change: `src/TickerLauncher.Core/Theme/UiPalette.cs`
- Change: `src/TickerLauncher.Core/Settings/AppSettings.cs` (the default value of `Theme`)
- Change: `src/TickerLauncher.Core/Settings/SettingsValidator.cs` (`Normalize`, `Problems`)
- Test: `tests/TickerLauncher.Core.Tests/CoreLogicTests.cs`

**Interfaces:**
- Provides:
  - `UiPalette.Accent(bool light) : string` → `"#005FB8"` / `"#60CDFF"`;
  - `UiPalette.OnAccent(bool light) : string` — text on the accent;
  - `UiPalette.Surfaces(bool light) : IReadOnlyDictionary<string,string>` — keys `Background`, `Card`, `CardHover`, `Text`, `TextSecondary`, `TextTertiary`, `Danger`, `Success`, `Warning`, `Divider`;
  - `UiPalette.DisabledStates(bool light) : IReadOnlyList<Pair>`;
  - `ButtonStates` and `SurfaceText` stay, but without `*-disabled`;
  - `AppSettings.Theme` defaults to `"system"`; `Normalize` accepts `dark`, `light`, `system` and turns everything else into `system`.

- [ ] **Step 1. Tests.** Replace `Button_states_meet_wcag_aa_contrast` and add checks:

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

  In the existing test with invalid settings (`Theme = "blue"`), change the expected value `"dark"` → `"system"`. Add:

```csharp
[Theory]
[InlineData("system", "system")] [InlineData("SYSTEM", "system")] [InlineData("light", "light")] [InlineData("dark", "dark")] [InlineData("", "system")]
public void Theme_accepts_system(string raw, string expected) =>
    Assert.Equal(expected, SettingsValidator.Normalize(new AppSettings { Theme = raw }).Theme);

[Fact]
public void New_settings_follow_windows_theme() => Assert.Equal("system", new AppSettings().Theme);
```

- [ ] **Step 2.** Run `dotnet test tests/TickerLauncher.Core.Tests -c Release`. Expected: the new tests fail to compile (`Accent` and `Surfaces` are not defined).
- [ ] **Step 3. Implementation.**
  - Dark theme colors: `Background #202020`, `Card #2B2B2B`, `CardHover #323232`, `Text #FFFFFF`, `TextSecondary #C5C5C5`, `TextTertiary #9D9D9D`, `Danger #FF99A4`, `Success #6CCB5F`, `Warning #FCE100`, `Divider #3A3A3A`, `OnAccent #000000`.
  - Light theme colors: `Background #F3F3F3`, `Card #FFFFFF`, `CardHover #F6F6F6`, `Text #1A1A1A`, `TextSecondary #5D5D5D`, `TextTertiary #6B6B6B`, `Danger #C42B1C`, `Success #0F7B0F`, `Warning #9D5D00`, `Divider #E5E5E5`, `OnAccent #FFFFFF`.
  - `ButtonStates`: primary — the accent; secondary — `Card` / `CardHover` with `Text`.
  - `Problems` no longer treats `system` as an error.
  - If a color fails the test, darken or lighten it until it reaches ≥ 4.5:1 and write the new value in this plan.
- [ ] **Step 4.** Run the same command. Expected: all Core tests are green.
- [ ] **Step 5.** Commit `Add Fluent palette and system theme setting`.

### Task 2: WPF-UI in the app and the new ThemeManager

**Files:**
- Change: `src/TickerLauncher.App/TickerLauncher.App.csproj` (`<PackageReference Include="WPF-UI" Version="4.3.0" />`)
- Change: `src/TickerLauncher.App/App.xaml`
- Change: `src/TickerLauncher.App/Theme/ThemeManager.cs`
- Change: `src/TickerLauncher.App/Theme/Controls.xaml` (keep only the keys that the old windows still need until tasks 4–9: `Card`, `Text`, `Muted`, `Danger`, `Ok`, `Accent`, `Row*`, `Group*`, the button styles)
- Test: `tests/TickerLauncher.App.Tests/ThemeTests.cs` (create), `tests/TickerLauncher.App.Tests/StaStartupTests.cs`

**Interfaces:**
- Uses: `UiPalette.Accent`, `OnAccent`, `Surfaces`, `GroupFill`, `GroupText` (task 1).
- Provides:
  - `ThemeManager.Resolve(string? theme, bool systemIsDark) : bool light` — a pure function;
  - `ThemeManager.Apply(string? theme)` — the same signature as now;
  - `ThemeManager.EnsureResources(System.Windows.Application app)` — adds the WPF-UI dictionaries and our keys if they are missing;
  - tracking the Windows theme at the app level (decision R7, after review): on its first call, `Apply` subscribes once to Windows theme changes. While the selected theme is `system`, it reapplies the theme on a change through the app's dispatcher (checking that `Application.Current` is not `null`). The windows do not call anything. A change that happens while no window is open is also applied. There is no separate `Watch(Window)`;
  - the resource keys `Group1..Group7`, `Group1Text..Group7Text`, `AppAccent`, `AppTextSecondary`, `AppTextTertiary`, `AppDanger`, `AppSuccess`, `AppWarning` (brushes);
  - the old keys that the current windows depend on until tasks 5–9 (`Card`, `Section`, `CardBorder`, `Text`, `Muted`, `Accent`, `Input`, `InputBorder`, `Row`, `RowHover`, `RowSelected`, `Danger`, `Ok`, `FocusRing`, `Scroll*`, `Primary*`, `Secondary*`): `Apply` keeps setting them for both themes, taking the values from `UiPalette`. Task 10 removes them.

- [ ] **Step 1. Test** `ThemeTests`:

```csharp
[Theory]
[InlineData("light", true, true)] [InlineData("light", false, true)]
[InlineData("dark", false, false)] [InlineData("dark", true, false)]
[InlineData("system", false, true)] [InlineData("system", true, false)] [InlineData(null, true, false)]
public void Resolves_theme(string? theme, bool systemIsDark, bool expectedLight) =>
    Assert.Equal(expectedLight, ThemeManager.Resolve(theme, systemIsDark));
```

  In `StaStartupTests`, replace the manual loading of `Controls.xaml` with `ThemeManager.EnsureResources(app)`.
- [ ] **Step 2.** `dotnet test tests/TickerLauncher.App.Tests -c Release`. Expected: it fails to compile (`Resolve`, `EnsureResources`).
- [ ] **Step 3. Implementation.**
  - `App.xaml` includes `<ui:ThemesDictionary Theme="Dark"/>` and `<ui:ControlsDictionary/>` (`xmlns:ui="http://schemas.lepo.co/wpfui/2022/xaml"`), then `Theme/Controls.xaml`.
  - `Apply`: `ApplicationThemeManager.Apply(light ? ApplicationTheme.Light : ApplicationTheme.Dark, WindowBackdropType.Mica, updateAccent: false)`, then the fixed accent through `ApplicationAccentColorManager.Apply(color, theme)`, then overwrite `TextFillColorSecondaryBrush`, `TextFillColorTertiaryBrush` and our keys with the values from `UiPalette`.
  - For `system`, the Windows theme is read through `ApplicationThemeManager.GetSystemTheme()`, and `Watch` uses `SystemThemeWatcher.Watch(window, WindowBackdropType.Mica, updateAccents: false)` and calls `Apply` again after a change to restore the fixed accent.
  - Check the exact names of these APIs against WPF-UI 4.3.0; if they differ, use the closest ones and write them in this plan.
  - Windows 10 has no Mica: WPF-UI draws a solid background itself. Do nothing extra, but do not set a transparent window background, which would be empty without Mica.
  - `App.Start` calls `ThemeManager.Apply(settings.Theme)` as now.
- [ ] **Step 4.** Full check and smoke test. Expected: everything is green, and the old windows build and open (still with the old styles).
- [ ] **Step 5.** Commit `Add WPF-UI 4.3.0 and Fluent theme manager`.

**Actual WPF-UI 4.3.0 APIs (checked against Wpf.Ui.xml):** the names match the plan: `ApplicationThemeManager.Apply(ApplicationTheme, WindowBackdropType, bool updateAccent)`, `ApplicationAccentColorManager.Apply(Color, ApplicationTheme, ...)`, `ApplicationThemeManager.GetSystemTheme()` (returns `SystemTheme`), `ThemesDictionary`, `ControlsDictionary` (`Wpf.Ui.Markup`). One difference: `Watch` does not use `SystemThemeWatcher.Watch`, because that overrides an explicit dark/light choice and the fixed accent; instead, it uses `SystemEvents.UserPreferenceChanged` and calls `Apply` again when the theme is `system`. `Controls.xaml` was not changed: it already contains only the keys the old windows need.

### Task 3: history with the company name and exchange

**Files:**
- Change: `src/TickerLauncher.Core/History/TickerHistory.cs`
- Change: `src/TickerLauncher.Ib/TwConnection.cs` (`LaunchResult`, `LaunchAsync`)
- Change: `src/TickerLauncher.App/AppHost.cs` (`LaunchAsync`)
- Test: `tests/TickerLauncher.Core.Tests/CoreLogicTests.cs`, `tests/TickerLauncher.Ib.Tests/ConnectionTests.cs`

**Interfaces:**
- Provides:
  - `public sealed record HistoryEntry(string Symbol, string Name, string Exchange)` in `TickerLauncher.Core.History`;
  - `TickerHistory.Remember(string symbol, string? name = null, string? exchange = null)` — an empty `name` / `exchange` does not overwrite a known one;
  - `TickerHistory.Find(string symbol) : HistoryEntry?`;
  - `Items` and `Suggest` still return tickers (`IReadOnlyList<string>`); `SuggestionSession` does not change;
  - `LaunchResult` gets the `LongName` and `PrimaryExchange` properties (`string`, default `""`) as its last optional parameters.

- [ ] **Step 1. Tests.**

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

  In `ConnectionTests`, add a check of the name and exchange to the existing successful AAPL launch. Take the values from the AAPL instrument in `FakeTwsServer`, for example `Assert.Equal("Apple Inc.", result.LongName)` and `Assert.Equal("NASDAQ", result.PrimaryExchange)`.
- [ ] **Step 2.** `dotnet test tests/TickerLauncher.Core.Tests tests/TickerLauncher.Ib.Tests -c Release`. Expected: it fails to compile.
- [ ] **Step 3. Implementation.**
  - The history file is an array of `{"symbol","name","exchange"}` objects.
  - When loading, a string element is the old format: a ticker without a name.
  - `LaunchAsync` fills `LongName` / `PrimaryExchange` from `selection.Contract`. `AppHost.LaunchAsync` passes them to `Remember`.
- [ ] **Step 4.** Run the same command, then the full check. Expected: everything is green.
- [ ] **Step 5.** Commit `Remember company name and exchange in history`.

### Task 4: status texts and settings field validation

**Files:**
- Create: `src/TickerLauncher.Core/Text/ConnectionText.cs`
- Create: `src/TickerLauncher.Core/Settings/SettingsFields.cs`
- Test: `tests/TickerLauncher.Core.Tests/CoreLogicTests.cs`

**Interfaces:**
- `ConnectionText`. The connection state is passed as `bool connected, bool connecting`, because Core does not know about `LinkState` from Ib.
  - `ConnectionText.Account(int port) : string` → `7497` = `"paper"`, `7496` = `"live"`, otherwise `"порт N"`.
  - `ConnectionText.Footer(bool connected, bool connecting, int port) : string` → `"TWS подключена · paper"` / `"Подключение к TWS…"` / `"Нет соединения с TWS"`.
  - `ConnectionText.TitlePill(bool connected, bool connecting, int port) : string` → `"Подключено · paper 7497"` (with another port, `"Подключено · порт 4002"`) / `"Подключение…"` / `"Нет соединения"`.
- `SettingsFields`: `static bool TryPort(string? text, out int value, out string error)`, `TryClientId`, `TryHost(string?, out string, out string)`, `TryHistorySize`, `TryUpdateUrl`. The error texts are taken from `SettingsWindow.TryRead`:
  - the port is not a number — «Порт должен быть числом. Для paper обычно 7497, для live — 7496.», out of range — «Порт должен быть от 1 до 65535.»;
  - the clientId is not a number — «clientId должен быть числом, по умолчанию 77.», out of range — «clientId должен быть от 0 до 999999.»;
  - an empty address — «Укажите адрес, обычно 127.0.0.1.»;
  - the history size — «Размер истории — число от 1 до 200.»;
  - the update channel — «Канал обновлений — адрес https:// без логина и пароля в ссылке.» (through `UpdateFeed.IsAcceptableFeed`; empty is allowed).

- [ ] **Step 1. Tests:** a `[Theory]` for `Account` (7497, 7496, 4002); for `Footer` and `TitlePill`, three states with port 7497 and one with 4002. A `[Theory]` for each `Try*`:
  - `TryPort`: "7497" → 7497 with no error; "abc" — the first error; "0" and "70000" — the second error; " 7496 " is accepted (spaces are trimmed).
  - `TryClientId`: "77" → 77; "-1" — the range error.
  - `TryHost`: "" — an error; " 127.0.0.1 " → "127.0.0.1".
  - `TryHistorySize`: "0" and "201" — an error.
  - `TryUpdateUrl`: "http://x" — an error; "" → "".
- [ ] **Step 2.** `dotnet test tests/TickerLauncher.Core.Tests -c Release`. Expected: it fails to compile.
- [ ] **Step 3. Implementation.** In `SettingsWindow.TryRead`, replace the field parsing with calls to `SettingsFields` so that the texts live in one place. The old window keeps working until task 5.
- [ ] **Step 4.** Full check. Expected: everything is green.
- [ ] **Step 5.** Commit `Move settings field checks and status texts to Core`.

### Task 5: the new ticker popup

**Files:**
- Change: `src/TickerLauncher.App/Windows/LauncherWindow.xaml`, `LauncherWindow.xaml.cs`
- Change: `tests/TickerLauncher.App.Tests/StaStartupTests.cs` (`Capture` for the popup)

**Interfaces:**
- Uses: `TickerHistory.Find` (task 3), `ConnectionText.Footer` (task 4), the `Group*` and `AppAccent` keys (task 2).
- Keeps:
  - `LauncherWindow(AppHost host)`, `Open(IntPtr previousForeground)`;
  - the field name `Input` (for `FindName`);
  - the log lines `popup show attempt`, `popup shown`.
- List row: `private sealed record SuggestionRow(string Text, string Name, string Exchange, bool Selected)`. `Text` is the ticker with the group prefix if one has been typed, as now.

- [ ] **Step 1. Test.** In `StaStartupTests`, the history is filled with `host.History.Remember("AAPL", "Apple Inc.", "NASDAQ")` and `host.History.Remember("AMD")`. After `input.Text = "A"`, check:
  - the visible text "Apple Inc." (by walking the tree, as in `FindButtonOrNull`, but by `TextBlock.Text`);
  - the text «Нет соединения с TWS» (No connection to TWS) at the bottom (port 1 in the test, so there is no connection).
- [ ] **Step 2.** `dotnet test tests/TickerLauncher.App.Tests -c Release`. Expected: FAIL, "Apple Inc." is not found.
- [ ] **Step 3. Implementation** based on mockup A and the "Ticker popup" section of the specification.
  - Width 600, field font 22.
  - The `SymbolRegular.Search24` icon, the group badge, and the «Недавние» (Recent) heading when the field is empty.
  - Rows: ticker, name, exchange; the selected row has a background and an `AppAccent` bar on the left.
  - Bottom bar: an `AppSuccess` / `AppWarning` / `AppDanger` dot, the `ConnectionText.Footer` text, and the hints «↑↓ выбрать» (select), «Tab дополнить» (complete), «Enter открыть» (open).
  - Error: an `AppDanger` line below the field and a red field border, as `SetError` does now.
  - Background: Mica or Acrylic if WPF-UI provides it for a borderless window without delaying its appearance; otherwise a solid `Background`. Write the decision in this plan.
  - Do not touch the logic for keys, positioning, `OnDeactivated` and `ClosePopup`.
- [ ] **Step 4.** Full check and smoke test. Open `popup-dark.png` and `popup-light.png` and compare them with the mockup. Expected: everything is green, and the screenshots look like the mockup.
- [ ] **Step 5.** Commit `Redesign ticker popup in Windows 11 style`.

**Ticker popup background (decision for step 3): solid, without Mica or Acrylic.** The window is filled with `ApplicationBackgroundBrush` from WPF-UI (#202020 in the dark theme, #FAFAFA in the light theme), and the bottom bar with `SolidBackgroundFillColorSecondaryBrush`. The window itself draws the rounded corners and shadow, as before. Why not Mica or Acrylic:
- DWM draws the system backdrop only for a regular window, but the ticker popup is a transparent window (`AllowsTransparency`, that is, `WS_EX_LAYERED`): its rounded corners, shadow and fade-in depend on this. Mica would require changing the way the window itself is shown, which risks a delay and flicker on every opening.
- DWM draws Mica only for the active window. If Windows does not give the ticker popup focus right away, the background will be solid or will jump on activation.
- The CI screenshots are taken with `RenderTargetBitmap`, which does not capture the system backdrop: `popup-*.png` would show an empty window.
- Windows 10 has no Mica; a solid background looks the same on both systems.

### Task 6: the settings window shell and immediate apply

**Files:**
- Change: `src/TickerLauncher.App/Windows/SettingsWindow.xaml`, `SettingsWindow.xaml.cs` (rewrite)
- Create: `src/TickerLauncher.App/Windows/Settings/SettingsPage.cs` (enum)
- Change: `src/TickerLauncher.App/AppHost.cs` (the `Update` method)
- Change: `src/TickerLauncher.App/App.xaml.cs` (`OpenSettings`, `RunSmokeUi`)
- Test: `tests/TickerLauncher.App.Tests/StaStartupTests.cs`, `tests/TickerLauncher.App.Tests/SettingsWindowTests.cs` (create)

**Interfaces:**
- Uses: `ConnectionText.TitlePill` (task 4). The app tracks the Windows theme itself (task 2, decision R7); the window does not need to call anything.
- Provides:
  - `public enum SettingsPage { General, Connection, Updates, About }`;
  - `SettingsWindow(AppHost host)` — a `ui:FluentWindow` with a `ui:TitleBar`, a `ConnectionText.TitlePill` status badge and a `ui:NavigationView` with four items: «Основное» (General), «Подключение» (Connection), «Обновления» (Updates), «О программе» (About);
  - `SettingsWindow.ShowPage(SettingsPage page)`;
  - `SettingsWindow.CurrentPage : SettingsPage`;
  - `SettingsWindow.Report(SettingsApplyResult result)` shows «Сохранено» (Saved) for 2 seconds, or the error / warning text. It uses `ui:Snackbar` or a line at the bottom of the window, at the implementer's choice;
  - `AppHost.Update(Action<AppSettings> change, string? tokenChange = null) : SettingsApplyResult` clones `Settings`, applies `change` and calls `Apply`;
  - `public interface ISettingsPage { void CommitPendingEdits(); }` in `Windows/Settings/SettingsPage.cs`. `SettingsWindow` calls it for each section in `Closing`;
  - `SettingsWindow.Reactivate()`: `Show` if the window is hidden, and `Activate`, without reloading the fields. `App.OpenSettings` calls it for a window that is already open;
  - the window can be resized, `MinWidth = 720`, `MinHeight = 520`, initial size 860×640;
  - the sections are `UserControl : ISettingsPage` with the constructor `(AppHost host, SettingsWindow owner)`; tasks 7–9 create them. In this task, each section is replaced by a placeholder with a heading.
- Navigation:
  - `NavigationView` with ready-made section instances: through the WPF-UI 4.3.0 page provider, if it accepts ready-made instances;
  - otherwise, replace the content of a `ContentPresenter` when a menu item is clicked. Write in the plan which option was chosen.
- There are no «Сохранить» (Save) and «Отмена» (Cancel) buttons. `OnSave`, `TryRead` and `LoadFrom` are removed. For a window that is already open, `App.OpenSettings` only calls `Show` / `Activate`.

- [ ] **Step 1. Tests** (`SettingsWindowTests`, on an STA thread, modeled on `StaStartupTests`):
  - `ShowPage(SettingsPage.Updates)` → `CurrentPage == Updates`;
  - `host.Update(s => s.DisplayGroup = 3)` → `host.Settings.DisplayGroup == 3`, and the `settings.json` file contains `"displayGroup": 3`;
  - opening again: `ShowPage(SettingsPage.Updates)`, remember the section's content object, then `window.Reactivate()` → `CurrentPage` is still `Updates`, and the content is the same object (the sections are not recreated, so the input in them is not lost).
  - `StaStartupTests.Capture`: after this task, the old button is gone. `settings-<theme>.png` is taken on «Основное», and `settings-<theme>-hover.png` after `ShowPage(SettingsPage.Connection)`. The «Проверить соединение» (Check connection) button is highlighted only if it is found (`FindButtonOrNull`). Task 8 makes the search strict again.
  - A hotkey that is in use:
    - the first `GlobalHotkey`, on its own `HwndSource`, registers `Ctrl+Alt+F11`;
    - the second one, which belongs to `host`, is registered for `Ctrl+Alt+F12`;
    - `host.Update(s => s.Hotkey = "Ctrl+Alt+F11")` → `Warning` contains «горячая клавиша не включилась» (the hotkey was not enabled), and the second `GlobalHotkey` still holds `Ctrl+Alt+F12`, because `TryApply` restores the previous combination.
    - Task 7 will move saving to the file in this case to the combination recording handler: `TryApply` first, then `Update`.
- [ ] **Step 2.** `dotnet test tests/TickerLauncher.App.Tests -c Release`. Expected: FAIL.
- [ ] **Step 3.** Implementation according to the interfaces above. `RunSmokeUi` does not change: `new SettingsWindow(_host)`, `Show`, a visibility check.
- [ ] **Step 4.** Full check and smoke test. Expected: everything is green.
- [ ] **Step 5.** Commit `Settings window shell with navigation and instant apply`.

**Navigation (decision for step 3): the WPF-UI page provider with ready-made instances.** The window creates the four sections once and gives them to `NavigationView` through `SetPageProviderService` (`INavigationViewPageProvider.GetPage(Type)` returns the instance already created). Checked against WPF-UI 4.3.0 (the assembly and the sources of the `4.3.0` tag):
- The provider looks up a section by type, so each section has its own class. The menu items in XAML set only `TargetPageTag`; the window sets `TargetPageType` in code from the instance type. `ShowPage` navigates by tag (`Navigate(string)`): `NavigationView` fills its "type → item" dictionary earlier, during initialization, so it does not contain the types set in code.
- The "replace the `ContentPresenter` content on click" option does not work: clicking a `NavigationViewItem` always triggers internal navigation, which throws `InvalidOperationException` if the item has no `TargetPageType`. `NavigationView` cannot be used only as a menu.
- A section is shown in `NavigationViewContentPresenter`, which is a `Frame`. This has three consequences:
  - navigation completes asynchronously (`Background` priority) and plays a 200 ms `FadeInWithSlide` transition. The tests wait with `SettingsWindowTests.WaitForSection`;
  - `Frame` does not pass the window's text color and font to its content. The window itself sets `Foreground = TextFillColorPrimaryBrush` and `FontFamily = UiFont` for each section;
  - navigation is possible only after `Loaded` on `NavigationView`. Before that, `ShowPage` only remembers `CurrentPage`, and `Loaded` opens it.
- The section placeholders are in `Windows/Settings/PlaceholderPages.cs` under their final names, `GeneralPage`, `ConnectionPage`, `UpdatesPage` and `AboutPage`, with the constructor `(AppHost host, SettingsWindow owner)`. Tasks 7–9 remove their own class from there (it will not compile next to the new `GeneralPage.xaml`), and task 9 deletes the file. `SettingsWindow` does not need to change.

**Other decisions made in task 6:**
- **`Report`** is at the bottom of the section area (`NavigationView.ContentOverlay`). Success: a quiet «Сохранено» (Saved) badge for 2 seconds. `Warning` with `Saved == true`: a `ui:InfoBar` «Сохранено, но не всё применилось» (Saved, but not everything was applied) with the warning text. `Saved == false`: an `InfoBar` «Не сохранено» (Not saved) with the error text. The `InfoBar` stays until it is closed or until the next change is saved without warnings.
- **Background.** `WindowBackdropType="Mica"`; the window does not set its own `Background`: on Windows 11, WPF-UI removes the background for Mica; on Windows 10, the solid `ApplicationBackgroundBrush` from the `FluentWindow` style stays. The section area has no separate backing, as in mockup A (`NavigationViewContentBackground` is transparent).
- **Changing the theme while the window is open.** WPF-UI recolors Mica and the border only for the app's main window (which is the ticker popup). The settings window subscribes to `ApplicationThemeManager.Changed` and calls `WindowBackgroundManager.UpdateBackground` for itself; otherwise, after the theme is switched in task 7, light text would end up on dark Mica. Test: `Window_frame_follows_the_app_theme`.
- **Screenshots.** DWM draws Mica, and it does not appear in `RenderTargetBitmap`, so `StaStartupTests.Save` puts a solid `ApplicationBackgroundBrush` under the `FluentWindow`, which is how the window looks on Windows 10.
- **The tests do not touch autostart.** `AppHost.ApplyAutostart` (internal, `init`) is `Autostart.Apply` by default. `SettingsWindowTests.NewHost` replaces it so that `Update` in the tests does not change the `Run` key of whoever runs them.
- **`ThemeManager.EnsureResources`** no longer adds a second theme dictionary after `Apply`: WPF-UI replaces `ThemesDictionary` with a regular dictionary with the same `Source`, and the second, dark dictionary locked in the dark theme (the light screenshots came out dark).

### Task 7: the «Основное» (General) section

**Files:**
- Create: `src/TickerLauncher.App/Windows/Settings/GeneralPage.xaml`, `GeneralPage.xaml.cs`
- Test: `tests/TickerLauncher.App.Tests/SettingsWindowTests.cs`

**Interfaces:**
- Uses: `AppHost.Update`, `SettingsWindow.Report` (task 6), `HotkeyParser`, `GlobalHotkey`, `TwConnection.DisplayGroups` / `DisplayGroupsChanged`.
- The section contents, following the specification:
  - seven group circles (`AutomationProperties.Name` = «Группа N» (Group N));
  - the «Сейчас в TWS» (Now in TWS) expandable card: rows as in the current `LiveRow`; a click selects the group;
  - the hotkey: the keys, the «Изменить» (Change) button and combination recording. The `OnHotkeyPreview` logic moves here unchanged. Hint: «Ctrl+Space часто занят переключением языка. Попробуйте Ctrl+Alt+Space.»;
  - the theme (a `ComboBox`: «Тёмная», «Светлая», «Как в Windows» → `dark` / `light` / `system`);
  - a `ui:ToggleSwitch`, «Запускать вместе с Windows» (Start with Windows);
  - a `ui:NumberBox`, «Помнить тикеров» (Tickers to remember) (1–200). Do not set `Minimum` / `Maximum` on `NumberBox`: it would clamp 250 to 200 by itself. `SettingsFields.TryHistorySize` checks the range and shows the error.

- [ ] **Step 1. Tests:**
  - clicking the «Группа 4» circle (through `RaiseEvent` on the button) → `host.Settings.DisplayGroup == 4`;
  - selecting «Как в Windows» → `host.Settings.Theme == "system"`;
  - `NumberBox` = 250 → `host.Settings.HistorySize` does not change, and the error «Размер истории — число от 1 до 200.» is shown;
  - recording a combination when `Ctrl+Alt+F11` is in use (as in task 6) → `host.Settings.Hotkey` is unchanged.
- [ ] **Step 2.** Run the App tests. Expected: FAIL.
- [ ] **Step 3.** Implementation. Every change goes through `host.Update(...)` and `owner.Report(...)`. Hotkey: `GlobalHotkey.TryApply` first and, if it succeeds, `host.Update(s => s.Hotkey = …)`.
- [ ] **Step 4.** Full check. Expected: everything is green.
- [ ] **Step 5.** Commit `Settings: general page`.

### Task 8: the «Подключение» (Connection) section

**Files:**
- Create: `src/TickerLauncher.App/Windows/Settings/ConnectionPage.xaml`, `ConnectionPage.xaml.cs`
- Test: `tests/TickerLauncher.App.Tests/SettingsWindowTests.cs`, `StaStartupTests.cs`

**Interfaces:**
- Uses: `SettingsFields.TryPort` / `TryHost` / `TryClientId`, `ConnectionText` (task 4), `TwConnection.SelfTestAsync`, `ReconnectNow`, `StateChanged`, `LastConnectError`, `LastConnectDetail`, `UserText.For`.
- The section contents, following the specification:
  - **the status card** with the «Проверить соединение» (Check connection) button (the button text must be exactly this, because the screenshot test looks for it) and the «Переподключить» (Reconnect) button. The check result is formatted as in the current `SettingsWindow.Format(SelfTestReport)`; move that unchanged;
  - **«Счёт» (Account)**: the `RadioButton`s «Paper (7497)», «Live (7496)» and «Другой порт» (Other port) with a `TextBox`. When Live is selected, a `ui:InfoBar` with the warning «Сначала проверьте всё на paper.» (Check everything on paper first.);
  - **a `ui:CardExpander`, «Дополнительно» (Advanced)**: the «Адрес» (Address) and «clientId» fields with the hint «TWS на этом компьютере. 7497 — paper, 7496 — live.».
- Applying the text fields:
  - on `LostKeyboardFocus` or Enter, and also from `SettingsWindow.Closing` (through `public void CommitPendingEdits()`, which `SettingsWindow` calls for each section);
  - an invalid value shows error text below the field, and `Update` is not called.
- Screenshots: `StaStartupTests.Capture` takes `settings-<theme>.png` on the «Основное» section and `settings-<theme>-hover.png` on the «Подключение» section with the «Проверить соединение» button highlighted (as now, through the WPF-UI hover brushes).

- [ ] **Step 1. Tests:**
  - typing "7496" in the «Другой порт» field without moving focus, then `window.Close()` → `host.Settings.Port == 7496`;
  - typing "abc" and `Close()` → the port is unchanged and there is no exception;
  - selecting Live → `InfoBar.IsOpen == true`, `host.Settings.Port == 7496`.
- [ ] **Step 2.** Run the App tests. Expected: FAIL.
- [ ] **Step 3.** Implementation.
- [ ] **Step 4.** Full check; open `settings-*-hover.png`. Expected: everything is green, and the hover screenshots show the «Подключение» section.
- [ ] **Step 5.** Commit `Settings: connection page`.

### Task 9: the «Обновления» (Updates) and «О программе» (About) sections

**Files:**
- Create: `src/TickerLauncher.App/Windows/Settings/UpdatesPage.xaml(.cs)`, `AboutPage.xaml(.cs)`
- Change: `src/TickerLauncher.App/Updates/AppUpdate.cs` (only reading the state for display)
- Test: `tests/TickerLauncher.App.Tests/SettingsWindowTests.cs`

**Interfaces:**
- Uses:
  - `AppHost.Update(change, tokenChange)`, `AppHost.RequestUpdateCheck()`;
  - `GitHubFeed.ProbeAsync` / `Describe`, `TokenVault.Unprotect`, `UpdateFeed.Resolve` / `Redact`, `SettingsFields.TryUpdateUrl`;
  - `AppVersion.Display`, `LogLocation.DirectoryPath()`.
- Provides:
  - `AppHost.UpdateState : string` — the update status line: «Обновлений нет» (No updates), «Скачана версия X — перезапустить» (Version X downloaded — restart) or the text of `GitHubFeed.Describe(FeedAccess.NoToken)`;
  - the `AppHost.UpdateStateChanged` event. `App` updates them from `AppUpdate.Ready`, `PendingCleared` and `Note`.
- **«Обновления»:**
  - the version and status, the «Проверить обновления» (Check for updates) button;
  - the token: a `PasswordBox` and the buttons «Сохранить токен» (Save token), «Проверить доступ» (Check access) and «Удалить токен» (Delete token). Move the logic from the current `OnProbeFeed` / `OnClearToken`. The hints come from `RefreshTokenHint`;
  - «Дополнительно» (Advanced): the «Канал обновлений» (Update channel) field with the hint «Пусто — приватный репозиторий rkhakov/ticker-launcher. Сборки наружу не публикуются.».
- **«О программе»:**
  - the version, «Только TWS. Заявки не отправляются.» (TWS only. No orders are sent.);
  - the «Открыть папку журнала» (Open log folder) button (`Process.Start("explorer.exe", LogLocation.DirectoryPath())`);
  - a "README" link to `https://github.com/rkhakov/ticker-launcher#readme`.

- [ ] **Step 1. Tests:**
  - «Сохранить токен» with the string "short" → the error «Токен не похож на ключ GitHub.» (The token does not look like a GitHub key.), and `UpdateTokenProtected` is empty;
  - with a valid 40-character string → `UpdateTokenProtected` is not empty, and the `PasswordBox` is cleared;
  - «Удалить токен» → `UpdateTokenProtected == ""`;
  - the channel `http://x` → an error, and `UpdateUrl` is unchanged.
- [ ] **Step 2.** Run the App tests. Expected: FAIL.
- [ ] **Step 3.** Implementation.
- [ ] **Step 4.** Full check. Expected: everything is green.
- [ ] **Step 5.** Commit `Settings: updates and about pages`.

### Task 10: cleanup, README and final check

**Files:**
- Change: `src/TickerLauncher.App/Theme/Controls.xaml` (remove everything that is no longer used; if it is empty, delete the file and its reference in `App.xaml`)
- Change: `src/TickerLauncher.App/Theme/ThemeManager.cs` (stop setting the old keys that task 2 kept for the current windows, if nothing uses them anymore)
- Change: `README.md` (the «Настройки» (Settings) section: the window sections, immediate apply, the «Как в Windows» theme)
- Test: `tests/TickerLauncher.App.Tests/ThemeTests.cs`

**Pin the accent (decision R9).** WPF-UI derives the accent shades from the base color. As a result, in the dark theme the fills currently become `#D3F1FF`, links become white, and checked toggles become `#ADE5FF` instead of `#60CDFF`. After changing the theme, `ThemeManager.Apply` must overwrite the WPF-UI accent brushes that the controls use: `AccentFillColorDefaultBrush` and the neighboring states, `AccentTextFillColor*Brush`, `SystemAccentColor*`. Check the names against 4.3.0. The visible accent must be exactly `UiPalette.Accent(light)` in both themes, and the text on an accent fill must be `UiPalette.OnAccent(light)`.

- [ ] **Step 0. R9 test:** after `Apply("dark")`, the color of the `AccentFillColorDefaultBrush` brush is `#60CDFF`; after `Apply("light")`, it is `#005FB8`. The resource brush for accent text (links) in the dark theme is also `#60CDFF`. First the test fails, then comes the implementation, then the test passes.
- [ ] **Step 1.** Find unused keys: `rg -o 'x:Key="[^"]+"' src/TickerLauncher.App/Theme/Controls.xaml`, then `rg` for each one in `src` and `tests`. Remove the unused ones.
- [ ] **Step 2.** Update the README.
- [ ] **Step 3.** Full check and smoke test. Expected: everything is green, and the three lines are in the log.
  - Removing the implicit styles from `Controls.xaml` (`TextBox`, `PasswordBox`, `ComboBox`, `ScrollViewer`, `CheckBox`) changes how the sections that overrode them look, and the ticker popup too. After removing them, look at all the screenshots and, if needed, temporary captures of «Обновления» and «О программе» in both themes.
  - Remove the style overrides inside the sections that were needed only to counter the old implicit styles.
- [ ] **Step 4. Manual check** (decision R10). The implementer does what can be done automatically: a normal run of the exe without `--smoke-test`, `hotkey registration success` in the log, then a clean exit. The rest (focus, monitors, speed judged by eye, changing the Windows theme, TWS paper) goes in the report as a list of checks for the owner, marked as not checked:
  - run `bin/Release/.../TickerLauncher.exe`; the hotkey opens the popup on the monitor with the active window, and Esc returns focus;
  - the «Как в Windows» theme: changing the theme in Settings → Personalization → Colors in Windows recolors the open settings window and the next ticker popup;
  - the ticker popup opens as fast as before the redesign (judged by eye, 10 times in a row);
  - on paper, if TWS is available; if not, say so.
- [ ] **Step 5.** Commit `Remove legacy styles and document new settings`.
