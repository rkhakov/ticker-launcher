---
name: building-installer
description: Use when building Ticker Launcher or its Setup.exe locally ("собери приложение", "собери установщик"), choosing a version for a local build, checking a built copy, or when Setup offers Repair instead of an update, or when considering running velopack.ps1 on a developer PC.
---

# Сборка приложения и установщика Ticker Launcher

Локальная сборка только создаёт файлы в `publish\`, эта папка в `.gitignore`. Команды для PowerShell 5.1, из корня рабочей копии. Нужны Windows и .NET 10 SDK.

**На рабочем компьютере не запускайте `.github/scripts/velopack.ps1` и шаг смоук-теста из `ci.yml`.** Они закрывают запущенный Ticker Launcher и удаляют его журнал. `velopack.ps1` ещё ставит и удаляет копии с тем же `packId`, что у установленной программы. Они рассчитаны на чистую машину CI.

## Что нужно собрать

| Задача | Что делать |
|---|---|
| Проверить, что код собирается | `dotnet build TickerLauncher.sln -c Release` |
| Запустить из исходников | Закрыть запущенный Ticker Launcher через меню в трее, затем `dotnet run --project src\TickerLauncher.App`. Это обычный запуск: он читает настоящие настройки и может подключиться к TWS |
| Приложение без установщика | Шаги 1–2 без строк про `vpk` |
| Установщик | Шаги 1–4 |
| Установщик с проверкой установки и обновления | Только CI: Actions → **ci** → **Run workflow**. Запускайте с разрешения пользователя. Там своя версия `1.0.0-ci.N`: она старше релизов, поверх них её не ставить |
| Релиз | Тег `v*`, только по прямой просьбе. Локальный файл в Release не загружайте |

## 1. Коммит и версия

Если просили собрать `main`, убедитесь, что `HEAD` совпадает со свежим `origin/main`. Чужие изменения не сбрасывайте.

```powershell
git fetch origin --tags
if ($LASTEXITCODE -ne 0) { throw "git fetch failed: origin/main may be stale" }
git status --short
git rev-parse HEAD origin/main
git tag --list "v*" --sort=-v:refname | Select-Object -First 1
$sq = "$env:LOCALAPPDATA\TickerLauncherApp\current\sq.version"
if (Test-Path $sq) { (Select-String -Path $sq -Pattern "<version>").Line.Trim() }
# уже собранные установщики во всех рабочих копиях
git worktree list --porcelain | Select-String "^worktree (.+)$" | ForEach-Object {
    Get-ChildItem (Join-Path $_.Matches[0].Groups[1].Value "publish") -Recurse -Filter "TickerLauncherApp-*-full.nupkg" -ErrorAction SilentlyContinue
} | Select-Object FullName, LastWriteTime | Format-List
```

Возьмите большую из двух версий: последнего тега и установленной. Если это `X.Y.Z`, версия сборки — `X.Y.(Z+1)-local.1`: после `2.0.0` это `2.0.1-local.1`. Она новее `2.0.0`, но старше будущей `2.0.1`. Если это уже `X.Y.Z-local.N`, берите `X.Y.Z-local.(N+1)`. Если команда нашла сборку с таким номером, увеличьте `N`. Отдавали ли её кому-то, по файлам не узнать. Если пользователь об этом не говорил, не спрашивайте заранее, а напишите в отчёте, что в таком случае нужно пересобрать со следующим `N`.

С тем же номером Setup предложит Repair, а не обновление.

## 2. Сборка

Сначала прогоните тесты. **REQUIRED SUB-SKILL:** running-tests. Если тесты упали, установщик не собирайте.

`vpk` скачивается с nuget.org. Если пользователь просил собрать установщик, это уже разрешение на него. Версия должна быть такой же, как в `velopack.ps1`. Параметры `vpk pack` тоже сверьте с ним: если они разошлись, берите их оттуда.

```powershell
$ErrorActionPreference = "Stop"
function Assert-Exit { if ($LASTEXITCODE -ne 0) { throw "exit $LASTEXITCODE" } }
$v = "2.0.1-local.1"   # версия из шага 1
$out = "$PWD\publish\$v"
$tools = "$PWD\publish\tools"
if (Test-Path $out) { throw "$out already exists: increase N" }

dotnet publish src\TickerLauncher.App\TickerLauncher.App.csproj -c Release -r win-x64 --self-contained true "-p:Version=$v" "-p:InformationalVersion=$v" -p:IncludeSourceRevisionInInformationalVersion=false -o "$out\app"
Assert-Exit

if (-not (Test-Path "$tools\vpk.exe")) { dotnet tool install vpk --tool-path $tools --version 1.2.161; Assert-Exit }
& "$tools\vpk.exe" --yes --skip-updates pack --packId TickerLauncherApp --packVersion $v --packDir "$out\app" --mainExe TickerLauncher.exe --packTitle "Ticker Launcher" --packAuthors "Ruslan Khakov" --icon "$PWD\assets\app.ico" --runtime win-x64 --shortcuts StartMenuRoot --instLocation PerUser --noPortable --outputDir "$out\installer"
Assert-Exit
```

## 3. Проверка файлов

```powershell
$v = "2.0.1-local.1"   # версия из шага 1
$out = "$PWD\publish\$v"
(Get-Item "$out\app\TickerLauncher.exe").VersionInfo.ProductVersion   # должно совпасть с $v
Get-ChildItem "$out\installer" | Select-Object Name, Length
$setup = "$out\installer\TickerLauncherApp-win-Setup.exe"
(Get-FileHash $setup).Hash
(Get-AuthenticodeSignature $setup).Status
```

В папке должны быть непустые `TickerLauncherApp-win-Setup.exe`, `TickerLauncherApp-<версия>-full.nupkg` и `releases.win.json`. Без секретов Azure статус подписи — `NotSigned`, и SmartScreen может показать предупреждение.

Setup на рабочем компьютере сами не запускайте: он обновит установленную программу.

Если Defender нашёл угрозу, остановитесь и сообщите её название и файл. Защиту не отключайте, исключения не добавляйте, файл из карантина не восстанавливайте.

## 4. Смоук-тест собранной программы

Если Ticker Launcher запущен, вторая копия только подаст сигнал первой и выйдет с кодом 0: **это не проверка**. Сами процесс не завершайте. Попросите закрыть программу через меню в трее или напишите «смоук-тест не выполнен».

Смоук-тест ненадолго открывает окна, читает настоящие настройки и пишет в обычный журнал. К TWS он не подключается и автозапуск не меняет.

```powershell
$v = "2.0.1-local.1"   # версия из шага 1
$exe = "$PWD\publish\$v\app\TickerLauncher.exe"
if (Get-Process TickerLauncher -ErrorAction SilentlyContinue) { throw "Ticker Launcher is running: smoke test not run" }
$log = "$env:LOCALAPPDATA\TickerLauncher\logs\ticker-launcher.log"
$p = Start-Process $exe -ArgumentList "--smoke-test" -PassThru
$null = $p.Handle   # без этого ExitCode в PowerShell 5.1 может быть пустым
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

Успех: код 0, первые четыре строки `True`, а ` ERROR ` — `False`. Проверяются только строки журнала, начиная с этого запуска.

## Что написать в отчёте

- Коммит и были ли незакоммиченные изменения.
- Версия и как она выбрана.
- Полные пути к папке приложения и к Setup, размер и SHA-256 Setup, статус подписи.
- Итог тестов и смоук-теста: прошёл, не прошёл или не выполнялся.
- Другие найденные установщики, если они есть: имя `Setup.exe` у всех одинаковое. Назовите полный путь к нужному, старые не удаляйте.
- **Установка и обновление локально не проверены.**
- Если сборка в папке git worktree, предупредите, что она может удалиться вместе с ней, и предложите скопировать Setup.
