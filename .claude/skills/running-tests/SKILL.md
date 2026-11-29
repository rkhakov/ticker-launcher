---
name: running-tests
description: Use when running, filtering or checking Ticker Launcher tests locally ("run the tests", "check that nothing is broken"), when UI screenshots of its windows are needed, or when a test run fails with "No test matches" or "is not free on this machine".
---

# Running the Ticker Launcher tests

You need Windows and the .NET 10 SDK. The commands are for PowerShell 5.1, run from the root of the working copy. Exit code 0 alone does not mean that any tests ran: check the number of tests too.

The `App` tests take about 25 seconds. They open windows and temporarily take over Ctrl+Alt+F11 and Ctrl+Alt+F12. Warn the user about this before you start. The installed app does not need to be closed.

## What to run

| Task | Command |
|---|---|
| All tests | `dotnet test TickerLauncher.sln -c Release --logger "console;verbosity=minimal"` |
| One project | `dotnet test tests\TickerLauncher.Core.Tests -c Release` (or `Ib.Tests`, `App.Tests`) |
| One class or test | `dotnet test tests\TickerLauncher.App.Tests -c Release --filter "FullyQualifiedName~SettingsWindowTests"` |

Print the exit code right after each command: `"exit=$LASTEXITCODE"`.

Add `--no-build` only if the code has not changed since the last Release build.

## As in CI, with screenshots

This is the test command from the `test` job in `.github/workflows/ci.yml`. The folder is new each time, so that old screenshots are not mistaken for new ones.

```powershell
$shots = Join-Path $env:TEMP ("tl-shots-" + [guid]::NewGuid().ToString("N"))
$old = $env:TL_SCREENSHOT_DIR
try {
    $env:TL_SCREENSHOT_DIR = $shots
    dotnet test TickerLauncher.sln --configuration Release --logger "console;verbosity=minimal"
    "exit=$LASTEXITCODE"
} finally { $env:TL_SCREENSHOT_DIR = $old }
Get-ChildItem $shots -Filter *.png | Select-Object FullName, Length
```

There must be 7 files: `popup-dark`, `popup-light`, `settings-dark`, `settings-dark-hover`, `settings-light`, `settings-light-hover`, `tray-icon` (all `.png`). If screenshots or a visual check were requested, open each file and describe what it shows. Do not delete the folder; give its path in the report. `settings-dark` and `settings-light` show the «Основное» (General) page, and `settings-*-hover` show «Подключение» (Connection) with the hover state. If the test opens the ticker popup with `Show()` instead of `Open()`, the popup in `popup-*` is shifted down by 12 px and cut off at the bottom: the animation in `Open()` is what removes the shift. This is a defect of the screenshot, not of the app; mention it in the report.

`StaStartupTests` takes the screenshots, so a run filtered to another class does not produce any.

## When a run is successful

- The exit code is 0 and `Failed: 0`.
- A run of the whole solution has three summary lines: `Core.Tests`, `Ib.Tests` and `App.Tests`. On Windows, `Skipped: 0`.
- A filtered run has a summary line with `Total` greater than 0. If the output says `No test matches the given testcase filter`, nothing ran, even though **the exit code is also 0**. Fix the filter.

## If something fails

| Symptom | What to do |
|---|---|
| `Ctrl+Alt+F11 is not free on this machine` (or F12) | Another program is using the key combination. The run has failed: ask the user to free the combination, then run again |
| A file in `bin` is locked | Find the copy of the app running from this folder: `Get-Process TickerLauncher \| Select-Object Id, Path`. Ask the user to close it; do not end it yourself |
| Another error | Show the test name and the error text. If you ran it again, report both results |

## What to report

The exit code, the number of passed tests for each project, the result of any filtered run separately, and the folder and number of screenshots if any were taken. State what was not checked: the tests do not cover the smoke test, the installer, updating or working with a real TWS.
