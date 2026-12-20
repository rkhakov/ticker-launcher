# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this is

A Windows tray app (.NET 10, WPF with WPF-UI 4.3.0 + WinForms). The user types a ticker, and the TWS (Interactive Brokers) windows linked in a Display Group switch to that stock through the official TWS API. The app places no orders and works with TWS in Read-Only API mode.

## Language

- Always write documentation (`README.md`, `CLAUDE.md`, everything in `docs`), skills and code comments in English, even when the conversation is in another language.
- User-facing text (messages, windows, `UserText`) is in Russian; write new text in Russian too. Docs and comments may quote it as is.

## Pull requests

Write the PR title and description in English. The description is a brief summary of what changed, with no long text.

## Commands

You need Windows and the .NET 10 SDK. The project skills describe the steps:

- tests and window screenshots: `running-tests` (`.claude/skills/running-tests/SKILL.md`);
- the app, the installer, the version and the smoke test: `building-installer` (`.claude/skills/building-installer/SKILL.md`).

On a work computer, do not run `.github/scripts/velopack.ps1` or the smoke test step from `ci.yml`: they close the app and delete its log, and the script also installs and removes copies with the same `packId` as the installed app.

- There is no linter or formatter. The Core and Ib tests do not use WPF and also run on Linux; App builds and is tested only on Windows. Core tests that need Windows file locking or permissions are marked `[WindowsFact]` and are skipped on other systems. App tests that touch `System.Windows.Application` run through `WpfThread.Run`: this is one shared STA thread, because a process has only one `Application` and it is tied to its thread.
- The design and plan of the window redesign are in `docs/superpowers/specs` and `docs/superpowers/plans`.
- The icon is drawn by code: `dotnet run tools\make-icon.cs` rebuilds `assets\app.ico` and `assets\icon-1024.png`, and `dotnet run tools\make-icon.cs -- <folder>` also puts a `preview.png` there with all sizes and the tray status dot. Do not edit the icon files by hand. Sizes up to 48 px are pixel-aligned, and sizes up to and including 32 px are drawn simplified, without the magnifying glass.

## Architecture

Dependencies go one way: `App → Ib → IBApi`, `App → Core`, `Ib → Core`.

- **TickerLauncher.Core** — logic without UI or IB. Input parsing (`TickerParser`: `2 AAPL` / `2:AAPL` select group 1–7, `BRK.B` becomes `BRK B`). Contract selection (`StockContractSelector`: only STK/USD, priority NASDAQ → NYSE → ARCA → …, then the lower conId). The group string `conId@SMART`. Settings (`JsonSettingsStore` + `SettingsValidator.Normalize`). Validation of the settings window fields and the error texts (`SettingsFields`), connection status texts (`ConnectionText`). History (`TickerHistory` stores `HistoryEntry`: ticker, company name, exchange; the old `history.json` with a list of strings can still be read). Hotkeys, the log, the update channel rules, the `UiPalette` palette.
- **IBApi** — builds the vendored official C# TWS client from `third_party/twsapi/client` (10.50.02, GPL). Do not edit these sources; a test checks the API version and the signatures of `updateDisplayGroup` / `reqContractDetails`.
- **TickerLauncher.Ib** — `TwConnection`. For each connection, the reconnect loop (`RunAsync` + `ReconnectBackoff`) creates a `LiveLink : DefaultEWrapper` with an `EClientSocket`, an `EReader` and a `TickerLauncher.TwsPump` pump thread. Requests are `TaskCompletionSource`s keyed by reqId. Launching a ticker: parse → wait for the connection → `reqContractDetails` (STK/SMART/USD) → select → `subscribeToGroupEvents` (once per group) → `updateDisplayGroup`. The API sends no success response, so the next `displayGroupUpdated` with the right conId counts as confirmation. Launches run one at a time (`SemaphoreSlim` in `TwConnection.LaunchAsync`): a group has a single subscription reqId, so overlapping launches would take each other's confirmation. A new launch from the ticker popup cancels the previous one if it has not reached TWS yet, so TWS ends up with the last ticker entered; a launch that has already been sent waits for its own confirmation. The launch result carries the company name and the primary exchange, which go into the history.
- **TickerLauncher.App** — its own `Main` in `App.xaml.cs`: `VelopackApp.Build().Run()` is called first. Single instance: a named mutex plus an event; a second instance asks the first one to open the settings. The tray is a WinForms `NotifyIcon` (`TrayController`). The hotkey is a hidden `HwndSource` + `RegisterHotKey`. `AppHost` holds the shared state, applies settings and stores the update status line (`UpdateState`). `AppUpdate` is a Velopack `GithubSource` behind the `IUpdateClient` interface (tests substitute their own). It reads the public releases without a token. Velopack installs a downloaded package on the next start whatever the channel is by then, so changing it does not cancel a downloaded update. The version offered for restart is taken from Velopack (`UpdatePendingRestart`) after every check: its download deletes other packages even when the download itself fails.

### Settings window

`SettingsWindow` (`ui:FluentWindow`) has four sections from `Windows/Settings`: `GeneralPage`, `ConnectionPage`, `UpdatesPage`, `AboutPage`. Each section is a `UserControl` that implements `ISettingsPage`. There is no «Сохранить» (Save) button. Every change goes through `AppHost.Update(change)` → `Apply`. `Apply` saves the file and repeats only the steps whose value changed (theme, autostart, hotkey, history size). If the file could not be written, nothing changes and `SettingsApplyResult.Saved` is false; a failure of a single step becomes a warning. `ChangeHotkey` registers the key combination first and only then saves it. Text fields are applied on Enter, when focus moves within the window (`FieldFocus.MovedWithinWindow`) and when the window closes (`CommitPendingEdits`). Switching to TWS or pressing Alt+Tab does not apply an unfinished value.

### Theme

WPF-UI is wired up in `App.xaml` (`ThemesDictionary` + `ControlsDictionary`). `ThemeManager.Apply` (App) understands `dark`, `light` and `system` (the default). `system` follows Windows through a single `SystemEvents.UserPreferenceChanged` subscription and changes the dictionaries only when Windows has switched between the light and dark themes. `ApplicationThemeManager.GetSystemTheme()` returns the WPF-UI cache, which only its own `Apply` updates, so `ThemeManager.SystemIsDark` refreshes the cache first. `SystemThemeWatcher` is not used: it works per window and overrides the explicit theme choice and the accent. The accent is fixed (`UiPalette.Accent`) and does not depend on the Windows accent: `ThemeManager` pins it before changing the theme dictionary. The windows take their custom colors from the `App*` and `Group1`…`Group7` resources, which `ThemeManager` fills from `UiPalette`.

### Threads

TWS callbacks arrive on the pump thread. The `TwConnection` events (`StateChanged`, `DisplayGroupsChanged`, `ApiTrace`) are raised on background threads; UI subscribers switch to the UI thread with `Dispatcher.BeginInvoke`. An unhandled exception in the pump ends the process (`EReader.processMsgs` has no handlers of its own), so code called from there, including `RollingFileLog`, must not throw. `TwConnection.Drain` catches an exception from a callback: it is logged as an error (`ApiError`), and the pump is woken once more so that the messages queued behind it do not wait for the next one from TWS. Shared `LiveLink` collections (for example, group subscriptions) are read and written under a lock.

### Invariants checked by tests

- No orders and no market data: `Application_sources_do_not_place_orders` fails if `src` contains `placeOrder(`, `reqGlobalCancel(`, `exerciseOptions(` or `reqMktData(`. The fake server fails if a placeOrder is sent over the socket.
- Only US stocks (STK, USD) can be opened; options, warrants and everything else are rejected.
- The update channel is either https with no login in the address, or a folder on a local disk (on Windows, only of the form `X:\…` on a disk of this computer; network paths and mapped network drives are not accepted, and `file://` is converted to a path): Velopack installs packages without checking their signature.
- The color pairs in `UiPalette` (buttons, text on surfaces, group badges) are checked for WCAG AA contrast (4.5:1); disabled states are excluded. The test sees only `UiPalette`, so it does not check a color set directly in XAML.

### TWS tests

`tests/TickerLauncher.Ib.Tests/FakeTwsServer.cs` is a fake in-process TWS. It speaks the real protocol (server version `Constants.MaxVersion`) and records requests, subscriptions and group updates. The connection tests use it together with the short timeouts from `ConnectionTests.Connection(port)`.

## Runtime environment

- Settings and history: `%AppData%\TickerLauncher\settings.json`, `history.json`.
- Log: `%LOCALAPPDATA%\TickerLauncher\logs\ticker-launcher.log`. Every launch step and every exception is written there.
- Installed copy: `%LocalAppData%\TickerLauncherApp`.
- Default TWS ports: 7497 (paper) and 7496 (live), clientId 77.

## CI

- Commits to `main` and PRs run only the tests (the `test` job). CI fails if the tests did not save the screenshots. A screenshot upload error, for example because of a quota, does not fail it.
- The `package` job builds the installer and checks installation and updating (`velopack.ps1`). It runs after the tests on a `v*` tag or manually through Run workflow. Run it manually before a release if packaging, startup or updating has changed. Signing is enabled only if the Azure secrets are set.
- A `v*` tag publishes a release in this repository. Manual build versions are `1.0.0-ci.<run number>`. Artifacts are kept for 7 days.

## License

The project is under GPL-3.0-or-later because it links the Interactive Brokers client, which has that license. A new dependency must have a license compatible with GPLv3. When you add, remove or update a dependency, update `THIRD-PARTY-NOTICES.txt`: it ships with the app, together with `LICENSE`.

## TWS API documentation

- [TWS API](https://www.interactivebrokers.com/campus/ibkr-api-page/twsapi-doc/), [Display groups](https://interactivebrokers.github.io/tws-api/display_groups.html), [`updateDisplayGroup` format](https://www.interactivebrokers.com/docs/tws-api/doc/tws-ui-display-groups/update-display-group.md).
- Codes: 502 — the port is closed or the API is disabled, 326 — the clientId is in use, 200 — no such contract. Market data farm messages (2104, 2106 and similar) are not treated as errors.
