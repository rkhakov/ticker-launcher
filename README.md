# Ticker Launcher

A Windows tray app for Trader Workstation (TWS), the Interactive Brokers trading platform. Press a hotkey and type a ticker, and the TWS windows in the selected group switch to that stock.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/popup-dark.png">
  <img src="docs/images/popup-light.png" width="600" alt="The ticker popup: the letter A is typed, and the list suggests AMZN, AMD and AAPL from the history">
</picture>

The app works through the official TWS API. It does not emulate key presses, does not touch other programs, and does not place or cancel orders. You can leave TWS in Read-Only API mode.

The app's interface is in Russian. This document quotes its labels as they appear on screen, with a translation in parentheses.

## Installation

You need 64-bit Windows and an installed TWS.

1. Download `TickerLauncherApp-win-Setup.exe` from the latest [release](https://github.com/rkhakov/ticker-launcher/releases/latest).
2. Run Setup. You do not need administrator rights or .NET. **Ticker Launcher** will appear in the Start menu.

Install a new version over the old one: your settings, history and log are kept. The installed version is shown in the settings, in the «О программе» (About) section. If its number is the same as Setup's, Setup will offer Repair instead of an update.

**If Windows won't let you download or run the installer.** The installer is not signed yet, so Windows may show a warning. Warnings can have different causes:

- **SmartScreen: "Windows protected your PC"** («Система Windows защитила ваш компьютер»). If the file comes from a release in this repository, click **More info → Run anyway** («Подробнее» → «Выполнить в любом случае»).
- **Defender found a threat (Virus detected).** Do not turn off protection or restore the file from quarantine. Update the Defender definitions and download the file again. If that does not help, do not run the file until the cause is known.
- **Smart App Control blocked the file.** It has no "Run anyway" button. Do not turn off protection; wait for a signed build.

## Setting up TWS

Check everything on **paper** first. Connect to live only after completing the [checks below](#checks-before-going-live).

1. Log in to TWS. Version 10.50.02 or later is recommended.
2. Open **Global Configuration → API → Settings** (Глобальная конфигурация → API → Настройки):
   - turn on **Enable ActiveX and Socket Clients** and **Allow connections from localhost only**;
   - **Socket port**: `7497` for paper, `7496` for live. Select the same account in the app: **Настройки → Подключение** (Settings → Connection);
   - add `127.0.0.1` to **Trusted IPs** so that TWS does not ask for confirmation;
   - you can leave **Read-Only API** on.
3. If you changed the port, restart TWS or log in again.
4. In each TWS window that should switch together with the others, click the chain icon in the title bar and choose the same group. TWS shows the group's number and color. By default the app uses group 1. Windows without the chain do not switch.

Tray icon: green means connected, yellow means connecting, red means not connected.

## How to use it

Press **Ctrl+Space** or click the tray icon, type a ticker and press Enter. Focus returns to the previous window. If Windows does not allow this, click the window you need yourself. The popup shows the result. A tray notification appears only if the ticker did not open and the popup was already closed.

| Input or key | What happens |
| --- | --- |
| `AAPL` | Opens in the default group; case does not matter |
| `2 MSFT` or `2:MSFT` | Opens in group 2 (you can specify 1 to 7) |
| `BRK.B` | Opens class B: IB lists it as `BRK B` |
| ↑ / ↓ | Select a ticker from the history |
| Tab | Fill in the selected ticker |
| Esc | Close the window |

Only US stocks in dollars can be opened. If a ticker is listed on several exchanges, the app chooses in this order: NASDAQ, NYSE, ARCA, AMEX, BATS, IEX.

Changes in the settings apply immediately. Text fields apply on Enter, when you move to another field or when you close the window.

## Updates

The app checks the releases of this repository about 20 seconds after startup and then every 4 hours. It downloads the new version and offers to restart. If you decline, the update is installed the next time the app starts. To check manually, choose **Проверить обновления** (Check for updates) in the tray menu.

## Troubleshooting

Log: `%LOCALAPPDATA%\TickerLauncher\logs\ticker-launcher.log`. A button in the «О программе» (About) section opens its folder. The settings and history (`settings.json`, `history.json`) are in `%AppData%\TickerLauncher`.

| Problem | What to do |
| --- | --- |
| No connection, connection refused, code 502 | Check that TWS is running, the API is enabled and the port matches: 7497 for paper, 7496 for live. After TWS restarts, the app reconnects on its own |
| clientId is in use, code 326 | Enter a different number: **Подключение → Дополнительно** (Connection → Advanced). The default is 77. No restart is needed |
| The ticker popup does not open with Ctrl+Space | Something else may be using the key combination, such as the input language switch. Click the tray icon or set a different combination: **Основное → Горячая клавиша** (General → Hotkey) |
| No tray icon | Check the log. A second instance does not start: launching the app again opens the settings of the one already running |
| Ticker not found, code 200 | Check that it is a US stock in dollars. Options, futures and currencies are not supported |
| No error, but the windows did not switch | Check that the windows have the right group selected. TWS does not report a successful switch, so there may be no error. **Подключение → Проверить соединение** (Connection → Check connection) shows the available groups |
| «Не удалось проверить обновления» (Could not check for updates) | Check that this computer can open github.com. The log has the reason |

## Checks before going live

Complete every item on paper:

1. The tray icon is green. **Проверить соединение** (Check connection) finds AAPL as a stock and shows the groups, and the ticker in the TWS windows does not change.
2. Ctrl+Space opens the ticker popup in the center of the active monitor, with the cursor already in it. The TWS windows do not change while you type.
3. `AAPL` and `QqQ` change all the windows in group 1. Windows in other groups and other programs do not change, and focus returns.
4. `BRK.B` opens the BRK B stock, not an option.
5. `2 MSFT` changes only group 2.
6. `ZZZZZ` shows an error and the windows do not change.
7. Esc closes the popup and returns focus. The arrow keys and Tab work with the history.
8. A new hotkey works immediately, and the old one no longer works.
9. With a wrong port, the icon turns red and the «Подключение» (Connection) section shows an error. With the right port, it turns green again without a restart.
10. If another program is using the clientId, the status and the log show it. With a free clientId, the connection is restored.
11. When TWS is closed, the icon is red. After TWS starts, the app connects on its own within about half a minute.
12. With autostart on, the app starts when you sign in to Windows.

## Development

You need Windows and the .NET 10 SDK. Run these commands from the repository root:

```powershell
dotnet test TickerLauncher.sln -c Release
dotnet run --project src\TickerLauncher.App
```

The tests open windows and take over Ctrl+Alt+F11 and Ctrl+Alt+F12 while they run. They use a fake TWS server, so you do not need TWS. Before `dotnet run`, close the installed app through its tray menu.

These documents have more detail, for people and for Claude Code:

- [how to run the tests](.claude/skills/running-tests/SKILL.md);
- [how to build the app and the installer](.claude/skills/building-installer/SKILL.md);
- [the architecture and the rules that the tests check](CLAUDE.md).

On commits to `main` and PRs, CI runs only the tests. A `v*` tag runs the tests, builds the installer and publishes a release. Maintainers can build the installer without a release through **Actions → ci → Run workflow**. It appears in the **TickerLauncher-Setup** artifact and is kept for 7 days. Its version, `1.0.0-ci.N`, is lower than the release versions, so do not install it over a release.

## Contributing

Report bugs and suggest changes in [Issues](https://github.com/rkhakov/ticker-launcher/issues). For a bug, add the app version, the TWS version and the lines from the [log](#troubleshooting) around the error. Read the lines before you post them and remove anything private.

Before you open a pull request:

- Open an issue first if the change is large.
- Run the tests.
- Write documentation, code comments and the pull request in English. Text that the user sees in the app is in Russian.
- Do not add calls that place orders or request market data. A test fails if you do.

By contributing, you agree to license your work under the license of this project.

## License

Copyright (C) 2026 Ruslan Khakov.

Ticker Launcher is free software under the [GNU General Public License](LICENSE), version 3 or (at your option) any later version. It comes with no warranty.

The official Interactive Brokers C# client for TWS API 10.50.02 is in `third_party/twsapi`, unmodified, under the same license. The client has methods for orders, but the app does not call them. A test checks this. The licenses of the other components are in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).

This project is not affiliated with Interactive Brokers and is not endorsed by it. Your use of TWS and the TWS API is subject to your agreements with Interactive Brokers.
