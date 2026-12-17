# Ticker Launcher

A Windows tray app: type a ticker, and the TWS windows in the selected group switch to that stock. It works through the official TWS API. It does not emulate key presses, does not touch other programs, and does not place or cancel orders. You can leave TWS in Read-Only API mode.

The app's interface is in Russian. This document quotes its labels as they appear on screen, with a translation in parentheses.

## Installation

1. Download `TickerLauncherApp-win-Setup.exe` from the latest [release](https://github.com/rkhakov/ticker-launcher/releases/latest). The repository is private, so you need to be signed in to GitHub.
2. Run Setup. You do not need administrator rights or .NET. **Ticker Launcher** will appear in the Start menu.

Install a new version over the old one: your settings, history and log are kept. The installed version is shown in the settings, in the «О программе» (About) section. If its number is the same as Setup's, Setup will offer Repair instead of an update.

**If Windows won't let you download or run the installer.** Warnings are possible when the installer is unsigned, but they can have different causes:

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

Changes in the settings apply immediately. Text fields apply on Enter, when you move to another field or when you close the window. The GitHub token is saved only by the «Сохранить токен» (Save token) button.

## Updates

The app checks for updates only if a GitHub token is saved: about 20 seconds after startup and then every 4 hours. It downloads the new version and offers to restart. If you decline, the update is installed the next time the app starts. To check manually, choose **Проверить обновления** (Check for updates) in the tray menu.

1. In GitHub, open **Settings → Developer settings → Personal access tokens → Fine-grained tokens → Generate new token**.
2. Choose **Only select repositories → ticker-launcher** and grant only the **Contents: Read-only** permission.
3. In the app, open **Настройки → Обновления** (Settings → Updates), paste the token, click **Сохранить токен** (Save token), then **Проверить доступ** (Check access).

The token is stored encrypted for your Windows user and is not written to the log. To turn off update checks, click **Удалить токен** (Delete token).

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
| No access to updates | «Токен не принят» (Token not accepted): create a new one. «Нет доступа» (No access): check the repository and the Contents: Read-only permission |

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

You need Windows and the .NET 10 SDK. Step-by-step instructions for people and Claude Code:

- [how to run the tests](.claude/skills/running-tests/SKILL.md);
- [how to build the app and the installer](.claude/skills/building-installer/SKILL.md).

On commits to `main` and PRs, CI runs only the tests. A `v*` tag runs the tests, builds the installer and publishes a release. To build the installer without a release, open **Actions → ci → Run workflow**. It appears in the **TickerLauncher-Setup** artifact and is kept for 7 days. Its version, `1.0.0-ci.N`, is lower than the release versions, so do not install it over a release.

The project structure is described in [CLAUDE.md](CLAUDE.md).

## TWS API license

The official Interactive Brokers C# client for TWS API 10.50.02 is in `third_party/twsapi`, unmodified, under the GPL-3.0 license. Keep the repository private. The client has methods for orders, but the app does not call them; tests check this.
