# Packages Ticker Launcher with Velopack, installs it, and checks an update.
# Signing and the public release upload run only when their secrets are present.
$ErrorActionPreference = "Stop"

$repoRoot = Resolve-Path (Join-Path $PSScriptRoot "..\..")
$publish = Join-Path $repoRoot "publish"
$releases = Join-Path $repoRoot "releases"
$tools = Join-Path $repoRoot ".tools"
New-Item -ItemType Directory -Force -Path $releases | Out-Null

if (-not [string]::IsNullOrWhiteSpace($env:PACK_VERSION)) {
    $version = $env:PACK_VERSION.Trim()
} elseif ($env:GITHUB_REF -like "refs/tags/v*") {
    $version = $env:GITHUB_REF.Substring("refs/tags/v".Length)
} else {
    $run = if ([string]::IsNullOrWhiteSpace($env:GITHUB_RUN_NUMBER)) { "0" } else { $env:GITHUB_RUN_NUMBER }
    $version = "1.0.0-ci.$run"
}
if ($version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$') {
    throw "Pack version must be SemVer2. Got '$version'."
}
Write-Host "Pack version $version"
$icon = Join-Path $repoRoot "assets\app.ico"
if (-not (Test-Path $icon)) { throw "assets\app.ico is missing" }

dotnet tool install vpk --tool-path $tools --version 1.2.161
$vpk = Join-Path $tools "vpk.exe"

function Invoke-Vpk([string[]]$arguments) {
    Write-Host ("vpk " + ($arguments -join " "))
    & $vpk @arguments
    if ($LASTEXITCODE -ne 0) { throw "vpk failed: $($arguments -join ' ')" }
}

$signFile = Join-Path $repoRoot "sign-metadata.json"
$signArgs = @()
$canSign = -not [string]::IsNullOrWhiteSpace($env:AZURE_CLIENT_ID) `
    -and -not [string]::IsNullOrWhiteSpace($env:AZURE_TENANT_ID) `
    -and -not [string]::IsNullOrWhiteSpace($env:AZURE_CLIENT_SECRET) `
    -and -not [string]::IsNullOrWhiteSpace($env:AZURE_CODESIGN_ENDPOINT) `
    -and -not [string]::IsNullOrWhiteSpace($env:AZURE_CODESIGN_ACCOUNT) `
    -and -not [string]::IsNullOrWhiteSpace($env:AZURE_CODESIGN_PROFILE)
if ($canSign) {
    Write-Host "Azure Artifact Signing secrets are present. The package will be signed."
    @{
        Endpoint = $env:AZURE_CODESIGN_ENDPOINT
        CodeSigningAccountName = $env:AZURE_CODESIGN_ACCOUNT
        CertificateProfileName = $env:AZURE_CODESIGN_PROFILE
    } | ConvertTo-Json | Set-Content -Path $signFile -Encoding utf8
    $signArgs = @("--azureTrustedSignFile", $signFile)
} else {
    Write-Host "Signing secrets are absent. Packaging unsigned. SmartScreen will warn until a certificate is configured."
}

$repoUrl = "https://github.com/rkhakov/ticker-launcher"
if ($env:GITHUB_REF -like "refs/tags/v*") {
    if ([string]::IsNullOrWhiteSpace($env:GITHUB_TOKEN)) { throw "GITHUB_TOKEN is missing." }
    $env:VPK_TOKEN = $env:GITHUB_TOKEN
    Write-Host "Downloading the previous private release so a delta can be built."
    & $vpk download github --repoUrl $repoUrl --outputDir $releases
    if ($LASTEXITCODE -ne 0) {
        Write-Host "No previous release yet. Packing a full package only."
    }
}

$pack = @(
    "--yes", "--skip-updates", "pack",
    "--packId", "TickerLauncherApp",
    "--packVersion", $version,
    "--packDir", $publish,
    "--mainExe", "TickerLauncher.exe",
    "--packTitle", "Ticker Launcher",
    "--packAuthors", "Ruslan Khakov",
    "--icon", $icon,
    "--runtime", "win-x64",
    "--shortcuts", "StartMenuRoot",
    "--instLocation", "PerUser",
    "--noPortable",
    "--outputDir", $releases
) + $signArgs
Invoke-Vpk $pack

$setup = Get-ChildItem $releases -Filter "*-Setup.exe" | Select-Object -First 1
if (-not $setup) { throw "Setup.exe was not produced in $releases" }
Write-Host "Setup: $($setup.FullName) ($($setup.Length) bytes)"
if (-not (Test-Path (Join-Path $releases "releases.win.json"))) { throw "releases.win.json was not produced" }

function Install-And-Smoke([string]$setupPath, [string]$destination, [string]$label) {
    if (Test-Path $destination) { Remove-Item $destination -Recurse -Force }
    $log = Join-Path $env:TEMP ("tl-setup-" + [guid]::NewGuid().ToString("N") + ".log")
    $process = Start-Process -FilePath $setupPath -ArgumentList @("--silent", "--installto", $destination, "--log", $log) -PassThru -Wait
    if ($process.ExitCode -ne 0) {
        if (Test-Path $log) { Get-Content $log -Raw | Write-Host }
        throw "$label installer exited $($process.ExitCode)"
    }
    $exe = Get-ChildItem $destination -Recurse -Filter "TickerLauncher.exe" | Select-Object -First 1
    if (-not $exe) {
        Get-ChildItem $destination -Recurse | Select-Object FullName | Write-Host
        throw "$label did not install TickerLauncher.exe"
    }
    Write-Host "$label installed at $($exe.FullName)"
    $appLog = Join-Path $env:LOCALAPPDATA "TickerLauncher\logs\ticker-launcher.log"
    if (Test-Path $appLog) { Remove-Item $appLog -Force }
    Get-Process TickerLauncher -ErrorAction SilentlyContinue | Stop-Process -Force
    $run = Start-Process -FilePath $exe.FullName -ArgumentList "--smoke-test" -PassThru
    if (-not $run.WaitForExit(30000)) {
        Stop-Process -Id $run.Id -Force -ErrorAction SilentlyContinue
        if (Test-Path $appLog) { Get-Content $appLog -Raw | Write-Host }
        throw "$label smoke test timed out"
    }
    if ($run.ExitCode -ne 0) {
        if (Test-Path $appLog) { Get-Content $appLog -Raw | Write-Host }
        throw "$label smoke test exited $($run.ExitCode)"
    }
    $text = Get-Content $appLog -Raw
    Write-Host $text
    if ($text -notmatch "tray created") { throw "$label log has no tray" }
    if ($text -notmatch "popup shown") { throw "$label log has no popup" }
    if ($text -notmatch "exe icon embedded=True") { throw "$label log does not confirm the embedded exe icon" }
    if ($text -match " ERROR ") { throw "$label log contains an exception" }
    return $exe.FullName
}

Install-And-Smoke $setup.FullName (Join-Path $env:TEMP "tl-shipping") "shipping" | Out-Null
$shipLog = Join-Path $env:LOCALAPPDATA "TickerLauncher\logs\ticker-launcher.log"
$shipText = Get-Content $shipLog -Raw
if ($shipText -notmatch [regex]::Escape("version $version")) {
    throw "Installed app did not log version $version"
}

function Uninstall-App([string]$root) {
    Get-Process TickerLauncher, Update -ErrorAction SilentlyContinue | Stop-Process -Force
    $updater = Get-ChildItem $root -Recurse -Filter "Update.exe" -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($updater) {
        & $updater.FullName --uninstall
        Write-Host "Uninstall exit $LASTEXITCODE"
    }
    if (Test-Path $root) { Remove-Item $root -Recurse -Force -ErrorAction SilentlyContinue }
}

function Read-InstalledVersion([string]$root) {
    $sq = Get-ChildItem $root -Recurse -Filter "sq.version" -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($sq) {
        $raw = Get-Content $sq.FullName -Raw
        if ($raw -match '<version>([^<]+)</version>') { return $Matches[1].Trim() }
        $plain = ($raw -replace '\s', '')
        if ($plain -match '^\d+\.\d+\.\d+') { return $plain }
    }
    $pkgs = @(Get-ChildItem $root -Recurse -Filter "*-full.nupkg" -ErrorAction SilentlyContinue)
    foreach ($pkg in $pkgs) {
        if ($pkg.Name -match '-(\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?)-full\.nupkg$') {
            return $Matches[1]
        }
    }
    Get-ChildItem $root -Recurse -File | Select-Object -ExpandProperty FullName | Write-Host
    throw "Installed version was not found under $root"
}

function Install-Over([string]$setupPath, [string]$destination) {
    Get-Process TickerLauncher, Update -ErrorAction SilentlyContinue | Stop-Process -Force
    $log = Join-Path $env:TEMP ("tl-setup-" + [guid]::NewGuid().ToString("N") + ".log")
    $process = Start-Process -FilePath $setupPath -ArgumentList @("--silent", "--installto", $destination, "--log", $log) -PassThru -Wait
    if (Test-Path $log) { Get-Content $log -Raw | Write-Host }
    if ($process.ExitCode -ne 0) { throw "Setup exited $($process.ExitCode): $setupPath" }
    return $log
}

# Velopack Setup offers Repair when the package version equals the installed one,
# and an update when the package version is newer (SemVer). 1.0.0-ci.2 > 1.0.0-ci.1.
Uninstall-App (Join-Path $env:TEMP "tl-shipping")
$upgradeRoot = Join-Path $env:TEMP "tl-upgrade"
$fromOut = Join-Path $repoRoot "upgrade-from"
$toOut = Join-Path $repoRoot "upgrade-to"
foreach ($dir in @($upgradeRoot, $fromOut, $toOut)) {
    if (Test-Path $dir) { Remove-Item $dir -Recurse -Force }
}
Invoke-Vpk @(
    "--yes", "--skip-updates", "pack",
    "--packId", "TickerLauncherApp",
    "--packVersion", "1.0.0-ci.1",
    "--packDir", $publish,
    "--mainExe", "TickerLauncher.exe",
    "--packTitle", "Ticker Launcher",
    "--packAuthors", "Ruslan Khakov",
    "--icon", $icon,
    "--runtime", "win-x64",
    "--shortcuts", "None",
    "--instLocation", "PerUser",
    "--noPortable",
    "--outputDir", $fromOut
)
$setupFrom = Get-ChildItem $fromOut -Filter "*-Setup.exe" | Select-Object -First 1
Install-Over $setupFrom.FullName $upgradeRoot | Out-Null
$before = Read-InstalledVersion $upgradeRoot
if ($before -ne "1.0.0-ci.1") { throw "First install is $before, expected 1.0.0-ci.1" }
Invoke-Vpk @(
    "--yes", "--skip-updates", "pack",
    "--packId", "TickerLauncherApp",
    "--packVersion", "1.0.0-ci.2",
    "--packDir", $publish,
    "--mainExe", "TickerLauncher.exe",
    "--packTitle", "Ticker Launcher",
    "--packAuthors", "Ruslan Khakov",
    "--icon", $icon,
    "--runtime", "win-x64",
    "--shortcuts", "None",
    "--instLocation", "PerUser",
    "--noPortable",
    "--outputDir", $toOut
)
$setupTo = Get-ChildItem $toOut -Filter "*-Setup.exe" | Select-Object -First 1
$upgradeLog = Install-Over $setupTo.FullName $upgradeRoot
$after = Read-InstalledVersion $upgradeRoot
if ($after -eq $before) { throw "Setup left the installed version at $before" }
if ($after -ne "1.0.0-ci.2") { throw "Upgrade installed $after, expected 1.0.0-ci.2" }
$upgradeText = Get-Content $upgradeLog -Raw
if ($upgradeText -match '(?i)\brepair\b' -and $upgradeText -notmatch '(?i)updat') {
    throw "Setup treated 1.0.0-ci.2 over 1.0.0-ci.1 as a repair"
}
Write-Host "Setup upgraded $before -> $after"
Uninstall-App $upgradeRoot

$labPublish = Join-Path $repoRoot "publish-lab"
$labNext = Join-Path $repoRoot "publish-next"
$labFeed = Join-Path $repoRoot "lab-feed"
if (Test-Path $labPublish) { Remove-Item $labPublish -Recurse -Force }
if (Test-Path $labNext) { Remove-Item $labNext -Recurse -Force }
if (Test-Path $labFeed) { Remove-Item $labFeed -Recurse -Force }
Copy-Item $publish $labPublish -Recurse
Copy-Item $publish $labNext -Recurse
Set-Content -Path (Join-Path $labNext "update-marker.txt") -Value "1.0.1"
Invoke-Vpk @(
    "--yes", "--skip-updates", "pack",
    "--packId", "TickerLauncherApp",
    "--packVersion", "1.0.0",
    "--packDir", $labPublish,
    "--mainExe", "TickerLauncher.exe",
    "--packTitle", "Ticker Launcher",
    "--packAuthors", "Ruslan Khakov",
    "--icon", $icon,
    "--runtime", "win-x64",
    "--shortcuts", "None",
    "--instLocation", "PerUser",
    "--noPortable",
    "--outputDir", $labFeed
)
$labSetup = Get-ChildItem $labFeed -Filter "*-Setup.exe" | Select-Object -First 1
$labExe = Install-And-Smoke $labSetup.FullName (Join-Path $env:TEMP "tl-lab") "lab 1.0.0"
Invoke-Vpk @(
    "--yes", "--skip-updates", "pack",
    "--packId", "TickerLauncherApp",
    "--packVersion", "1.0.1",
    "--packDir", $labNext,
    "--mainExe", "TickerLauncher.exe",
    "--packTitle", "Ticker Launcher",
    "--packAuthors", "Ruslan Khakov",
    "--icon", $icon,
    "--runtime", "win-x64",
    "--shortcuts", "None",
    "--instLocation", "PerUser",
    "--noPortable",
    "--outputDir", $labFeed
)
$delta = Get-ChildItem $labFeed -Filter "*-delta.nupkg"
if (-not $delta) { throw "Delta nupkg was not produced for 1.0.0 -> 1.0.1" }
Write-Host "Delta: $($delta.Name)"

$appLog = Join-Path $env:LOCALAPPDATA "TickerLauncher\logs\ticker-launcher.log"
if (Test-Path $appLog) { Remove-Item $appLog -Force }
$env:TICKERLAUNCHER_UPDATE_URL = $labFeed
Remove-Item Env:TICKERLAUNCHER_UPDATE_TOKEN -ErrorAction SilentlyContinue
Get-Process TickerLauncher -ErrorAction SilentlyContinue | Stop-Process -Force
$update = Start-Process -FilePath $labExe -ArgumentList "--update-smoke" -PassThru
if (-not $update.WaitForExit(60000)) {
    Stop-Process -Id $update.Id -Force -ErrorAction SilentlyContinue
    if (Test-Path $appLog) { Get-Content $appLog -Raw | Write-Host }
    throw "update smoke timed out"
}
if ($update.ExitCode -ne 0) {
    if (Test-Path $appLog) { Get-Content $appLog -Raw | Write-Host }
    throw "update smoke exited $($update.ExitCode)"
}
$updateText = Get-Content $appLog -Raw
Write-Host $updateText
if ($updateText -notmatch "update downloaded 1.0.1") { throw "update was not downloaded" }
if ($updateText -match " ERROR ") { throw "update log contains an exception" }

if (Test-Path $signFile) { Remove-Item $signFile -Force }

if ($env:GITHUB_REF -like "refs/tags/v*") {
    if ([string]::IsNullOrWhiteSpace($env:GITHUB_TOKEN)) { throw "GITHUB_TOKEN is missing." }
    $env:VPK_TOKEN = $env:GITHUB_TOKEN
    Write-Host "Publishing the release to the private repository."
    Invoke-Vpk @(
        "--yes", "--skip-updates", "upload", "github",
        "--outputDir", $releases,
        "--repoUrl", $repoUrl,
        "--publish",
        "--merge",
        "--tag", "v$version",
        "--releaseName", "Ticker Launcher $version"
    )
}

Get-Process TickerLauncher, Update -ErrorAction SilentlyContinue | Stop-Process -Force
Write-Host "Velopack pack, install, and update check finished."
