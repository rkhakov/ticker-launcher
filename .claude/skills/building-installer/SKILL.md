---
name: building-installer
description: Use when building Ticker Launcher or its Setup.exe locally ("build the app", "build the installer"), choosing a version for a local build, checking a built copy, or when Setup offers Repair instead of an update, or when considering running velopack.ps1 on a developer PC.
---

# Building the Ticker Launcher app and installer

A local build only creates files in `publish\`, which is in `.gitignore`. The commands are for PowerShell 5.1, run from the root of the working copy. You need Windows and the .NET 10 SDK.

**On a work computer, do not run `.github/scripts/velopack.ps1` or the smoke test step from `ci.yml`.** They close a running Ticker Launcher and delete its log. `velopack.ps1` also installs and removes copies with the same `packId` as the installed app. They are meant for a clean CI machine.

## What to build

| Task | What to do |
|---|---|
| Check that the code builds | `dotnet build TickerLauncher.sln -c Release` |
| Run from source | Close a running Ticker Launcher through its tray menu, then `dotnet run --project src\TickerLauncher.App`. This is a normal run: it reads the real settings and may connect to TWS |
| The app without the installer | Steps 1–2 without the `vpk` lines |
| The installer | Steps 1–4 |
| The installer with installation and update checks | CI only: Actions → **ci** → **Run workflow**. Start it only with the user's permission. CI uses its own version, `1.0.0-ci.N`, which is lower than the release versions, so do not install that build over a release |
| A release | A `v*` tag, only when explicitly asked. Do not upload a local file to a Release |

## 1. Commit and version

If asked to build `main`, make sure that `HEAD` matches an up-to-date `origin/main`. Do not discard other people's changes.

```powershell
git fetch origin --tags
if ($LASTEXITCODE -ne 0) { throw "git fetch failed: origin/main may be stale" }
git status --short
git rev-parse HEAD origin/main
git tag --list "v*" --sort=-v:refname | Select-Object -First 1
$sq = "$env:LOCALAPPDATA\TickerLauncherApp\current\sq.version"
if (Test-Path $sq) { (Select-String -Path $sq -Pattern "<version>").Line.Trim() }
# installers already built in any of the working copies
git worktree list --porcelain | Select-String "^worktree (.+)$" | ForEach-Object {
    Get-ChildItem (Join-Path $_.Matches[0].Groups[1].Value "publish") -Recurse -Filter "TickerLauncherApp-*-full.nupkg" -ErrorAction SilentlyContinue
} | Select-Object FullName, LastWriteTime | Format-List
```

Take the higher of two versions: the latest tag and the installed one. If it is `X.Y.Z`, the build version is `X.Y.(Z+1)-local.1`: after `2.0.0` it is `2.0.1-local.1`. That is higher than `2.0.0` but lower than the future `2.0.1`. If it is already `X.Y.Z-local.N`, use `X.Y.Z-local.(N+1)`. If the command found a build with that number, increase `N`. The files cannot tell you whether that build was given to anyone. If the user has not mentioned it, do not ask in advance; instead, say in the report that if it was, the build must be redone with the next `N`.

If the build version is the same as the installed one, Setup offers Repair instead of an update.

## 2. Build

Run the tests first. **REQUIRED SUB-SKILL:** running-tests. If the tests fail, do not build the installer.

`vpk` is downloaded from nuget.org. If the user asked you to build the installer, that already gives permission for the download. Its version must be the same as in `velopack.ps1`. Compare the `vpk pack` parameters with that script too: if they differ, use the ones from the script.

```powershell
$ErrorActionPreference = "Stop"
function Assert-Exit { if ($LASTEXITCODE -ne 0) { throw "exit $LASTEXITCODE" } }
$v = "2.0.1-local.1"   # the version from step 1
$out = "$PWD\publish\$v"
$tools = "$PWD\publish\tools"
if (Test-Path $out) { throw "$out already exists: increase N" }

dotnet publish src\TickerLauncher.App\TickerLauncher.App.csproj -c Release -r win-x64 --self-contained true "-p:Version=$v" "-p:InformationalVersion=$v" -p:IncludeSourceRevisionInInformationalVersion=false -o "$out\app"
Assert-Exit

if (-not (Test-Path "$tools\vpk.exe")) { dotnet tool install vpk --tool-path $tools --version 1.2.161; Assert-Exit }
& "$tools\vpk.exe" --yes --skip-updates pack --packId TickerLauncherApp --packVersion $v --packDir "$out\app" --mainExe TickerLauncher.exe --packTitle "Ticker Launcher" --packAuthors "Ruslan Khakov" --icon "$PWD\assets\app.ico" --runtime win-x64 --shortcuts StartMenuRoot --instLocation PerUser --noPortable --outputDir "$out\installer"
Assert-Exit
```

## 3. Check the files

```powershell
$v = "2.0.1-local.1"   # the version from step 1
$out = "$PWD\publish\$v"
(Get-Item "$out\app\TickerLauncher.exe").VersionInfo.ProductVersion   # must match $v
Get-ChildItem "$out\installer" | Select-Object Name, Length
$setup = "$out\installer\TickerLauncherApp-win-Setup.exe"
(Get-FileHash $setup).Hash
(Get-AuthenticodeSignature $setup).Status
```

The folder must contain non-empty `TickerLauncherApp-win-Setup.exe`, `TickerLauncherApp-<version>-full.nupkg` and `releases.win.json` files. Without the Azure secrets the signature status is `NotSigned`, and SmartScreen may show a warning.

Do not run Setup yourself on a work computer: it would update the installed app.

If Defender finds a threat, stop and report its name and the file. Do not turn off protection, add exclusions or restore the file from quarantine.

## 4. Smoke test the built app

If Ticker Launcher is running, a second instance only signals the first one and exits with code 0: **this is not a check**. Do not end the process yourself. Ask the user to close the app through its tray menu, or report "smoke test not run".

The smoke test briefly opens windows, reads the real settings and writes to the regular log. It does not connect to TWS or change autostart.

```powershell
$v = "2.0.1-local.1"   # the version from step 1
$exe = "$PWD\publish\$v\app\TickerLauncher.exe"
if (Get-Process TickerLauncher -ErrorAction SilentlyContinue) { throw "Ticker Launcher is running: smoke test not run" }
$log = "$env:LOCALAPPDATA\TickerLauncher\logs\ticker-launcher.log"
$p = Start-Process $exe -ArgumentList "--smoke-test" -PassThru
$null = $p.Handle   # without this, ExitCode may be empty in PowerShell 5.1
if (-not $p.WaitForExit(20000)) { Stop-Process -Id $p.Id -Force; throw "smoke test timed out" }
"exit=$($p.ExitCode)"
$lines = @(Get-Content $log -Encoding UTF8)
$hit = $lines | Select-String -SimpleMatch "startup begin pid=$($p.Id) smoke" | Select-Object -Last 1
if (-not $hit) { throw "smoke run is not in the log" }
$new = $lines[($hit.LineNumber - 1)..($lines.Count - 1)]
foreach ($t in "version $v", "tray created", "popup shown", "exe icon embedded=True", " ERROR ") {
    "{0}: {1}" -f $t, [bool]($new | Select-String -SimpleMatch -CaseSensitive $t)
}
```

Success: the exit code is 0, the first four lines are `True`, and ` ERROR ` is `False`. Only log lines from the start of this run are checked.

## What to report

- The commit and whether there were uncommitted changes.
- The version and how it was chosen.
- The full paths to the app folder and Setup, the size and SHA-256 of Setup, and the signature status.
- The results of the tests and the smoke test: passed, failed or not run.
- Any other installers found: they all have the same `Setup.exe` name. Give the full path to the right one; do not delete the old ones.
- **Installation and updating were not checked locally.**
- If the build is in a git worktree folder, warn that it may be deleted together with the worktree, and offer to copy Setup elsewhere.
