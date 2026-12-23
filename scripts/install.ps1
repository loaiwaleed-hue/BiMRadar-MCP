<#
.SYNOPSIS
  Silent / scripted install of BIMRadar MCP (for IT and repeatable setups). Most people should use
  BIMRadar-MCP-Setup-<version>.exe instead.

.DESCRIPTION
  Run it from the unzipped release (BIMRadar-MCP-<version>.zip). Per user, no admin needed.
    - copies the server to %LOCALAPPDATA%\BIMRadar\Mcp\server (a versioned sub folder when the exe is in use)
    - installs the Revit add-in for every detected Revit year 2022-2027 (or the years in -Years)
    - installs the pyRevit extension when pyRevit is found
    - installs the Navisworks plugin for every detected Navisworks Manage / Simulate year 2022-2027 (or the years in -Navisworks)
    - connects BIMRadar to Claude Desktop by running  BIMRadar.Mcp.Server.exe --register-claude
      (adds only mcpServers.bimradar, keeps every other setting, makes a timestamped backup first, reads the file back to
      check it; the standard config location plus every Store location is always written, even when Claude is not installed yet)
    - creates settings.json with every switch on when it does not exist yet (an existing file is kept)
    - writes %LOCALAPPDATA%\BIMRadar\Mcp\install.log
  Running it again repairs everything. It does NOT close anything: Revit, Navisworks and Claude Desktop must be closed first.
  With -Silent it stops with exit code 3 and a log line when one of them is running; without -Silent it asks you to close it and press Enter to retry.
  Exit codes: 0 done, 2 the Claude connection failed (see the message and the log), 3 Revit, Navisworks or Claude Desktop is
  running, 4 the Navisworks plugin could not be installed.
  Without -Silent it asks before each step. -Uninstall removes the add-in, the Navisworks bundle, the extension and only the
  bimradar entry of the Claude config; settings and routines stay unless -RemoveData is given.

.PARAMETER Silent       No questions; do everything that applies.
.PARAMETER Uninstall    Remove BIMRadar MCP.
.PARAMETER Years        Revit years to install for (default: all detected).
.PARAMETER Navisworks   Navisworks years to install for (default: all detected; -Navisworks @() for none).
.PARAMETER PyRevit      Install the pyRevit extension even if pyRevit was not detected.
.PARAMETER NoPyRevit    Never install the pyRevit extension.
.PARAMETER NoClaude     Do not touch the Claude Desktop config.
.PARAMETER RemoveData   With -Uninstall: also delete settings, routines, logs and audit files.

.EXAMPLE
  .\install.ps1 -Silent
  .\install.ps1 -Silent -Years 2024,2025 -NoPyRevit
  .\install.ps1 -Uninstall -Silent
#>
[CmdletBinding()]
param(
    [switch]$Silent,
    [switch]$Uninstall,
    [int[]]$Years,
    [int[]]$Navisworks,
    [switch]$PyRevit,
    [switch]$NoPyRevit,
    [switch]$NoClaude,
    [switch]$RemoveData
)

$ErrorActionPreference = 'Stop'

$Here = $PSScriptRoot
$InstallLog = Join-Path $env:LOCALAPPDATA 'BIMRadar\Mcp\install.log'
function Write-InstallLog($text) {
    try {
        New-Item -ItemType Directory -Force -Path (Split-Path $InstallLog) | Out-Null
        Add-Content -Path $InstallLog -Value ((Get-Date -Format 'yyyy-MM-dd HH:mm:ss') + '  [install.ps1] ' + $text) -Encoding UTF8
    } catch { }
}
$DataRoot = Join-Path $env:LOCALAPPDATA 'BIMRadar\Mcp'
$ServerRoot = Join-Path $DataRoot 'server'
$ExeName = 'BIMRadar.Mcp.Server.exe'
$DllName = 'BIMRadar.Mcp.Revit.dll'
$AddinName = 'BIMRadar.Mcp.addin'
$AddinsRoot = Join-Path $env:APPDATA 'Autodesk\Revit\Addins'
$ExtensionDir = Join-Path $env:APPDATA 'pyRevit\Extensions\BIMRadar-MCP.extension'
$AllYears = 2022..2027
$BundleDir = Join-Path $env:APPDATA 'Autodesk\ApplicationPlugins\BIMRadar.Mcp.bundle'

function Say($text) { Write-Host $text; Write-InstallLog $text }

function Ask($question) {
    if ($Silent) { return $true }
    $a = Read-Host ($question + ' [Y/n]')
    return ($a -eq '' -or $a -match '^[yY]')
}

function Test-ClaudeDesktopRunning {
    $helper = Join-Path $Here 'claude-desktop.ps1'
    if (-not (Test-Path $helper)) { return $false }
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $helper -Action Running
    return ($LASTEXITCODE -eq 0)
}

# Decision of the owner: Setup never closes Revit or Claude Desktop. Silent: stop with exit code 3. Interactive: ask, then check again.
function Wait-AppsClosed([string]$verb) {
    while ($true) {
        $revit = [bool](Get-Process -Name Revit -ErrorAction SilentlyContinue)
        $navis = [bool](Get-Process -Name Roamer -ErrorAction SilentlyContinue)
        $claude = Test-ClaudeDesktopRunning
        if (-not $revit -and -not $navis -and -not $claude) { return }
        $names = @(); if ($revit) { $names += 'Revit' }; if ($navis) { $names += 'Navisworks' }; if ($claude) { $names += 'Claude Desktop' }
        Write-InstallLog ('Cannot continue: ' + ($names -join ', ') + ' running.')
        if ($Silent) {
            Say ('Revit/Navisworks/Claude running: ' + ($names -join ', ') + '. Close it and run this script again (exit code 3).')
            exit 3
        }
        Say ("Please close $($names -join ' and ') before $verb. Running now: $($names -join ', ').")
        if ($revit) { Say 'Save your work and close Revit.' }
        if ($navis) { Say 'Save your work and close Navisworks.' }
        if ($claude) {
            Say 'Claude Desktop is still running in the background. Closing its window is not enough. To close it fully:'
            Say "  1. Right-click the Claude icon next to the clock (taskbar, bottom right; click ^ if you don't see it) and choose Quit / Exit."
            Say '  - or -'
            Say '  2. Press Ctrl+Shift+Esc to open Task Manager, select Claude, and click End task.'
        }
        $a = Read-Host 'Press Enter to retry, or type C to cancel'
        if ($a -match '^[cC]') { Say 'Cancelled.'; exit 3 }
    }
}

function Test-RevitInstalled([int]$year) {
    foreach ($pf in @($env:ProgramFiles, ${env:ProgramFiles(x86)})) {
        if ($pf -and (Test-Path (Join-Path $pf "Autodesk\Revit $year\Revit.exe"))) { return $true }
    }
    $key = 'HKLM:\SOFTWARE\Autodesk\Revit'
    if (Test-Path $key) {
        foreach ($k in @(Get-ChildItem $key -ErrorAction SilentlyContinue)) {
            if ($k.PSChildName -eq "$year" -or $k.PSChildName -like "*Revit $year*") { return $true }
        }
    }
    return $false
}

function Test-PyRevitFound {
    foreach ($d in @((Join-Path $env:APPDATA 'pyRevit-Master'), (Join-Path $env:APPDATA 'pyRevit'))) {
        if (Test-Path $d) { return $true }
    }
    if (Get-Command pyrevit -ErrorAction SilentlyContinue) { return $true }
    foreach ($pf in @($env:ProgramFiles, ${env:ProgramFiles(x86)})) {
        if ($pf -and (Test-Path (Join-Path $pf 'pyRevit CLI\pyrevit.exe'))) { return $true }
    }
    return $false
}

function Test-ClaudeDesktopFound {
    if (Test-Path (Join-Path $env:APPDATA 'Claude')) { return $true }
    if (Test-Path (Join-Path $env:LOCALAPPDATA 'AnthropicClaude')) { return $true }
    $pk = Join-Path $env:LOCALAPPDATA 'Packages'
    if (Test-Path $pk) {
        if (@(Get-ChildItem $pk -Filter 'Claude_*' -Directory -ErrorAction SilentlyContinue).Count -gt 0) { return $true }
    }
    return $false
}

function Find-InstalledServerExe {
    $plain = Join-Path $ServerRoot $ExeName
    $candidates = @()
    if (Test-Path $plain) { $candidates += Get-Item $plain }
    if (Test-Path $ServerRoot) {
        $candidates += @(Get-ChildItem $ServerRoot -Recurse -Filter $ExeName -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -ne $plain } | Sort-Object LastWriteTime -Descending)
    }
    if ($candidates.Count -gt 0) { return $candidates[0].FullName }
    return $null
}

function Remove-QuietlyDir($path) {
    if (Test-Path $path) {
        try { Remove-Item $path -Recurse -Force -ErrorAction Stop } catch { Say "  could not remove $path (in use?): $($_.Exception.Message)" }
    }
}

# ------------------------------------------------------------------ uninstall
if ($Uninstall) {
    Wait-AppsClosed 'uninstalling'
    Say 'Uninstalling BIMRadar MCP...'
    $exe = Find-InstalledServerExe
    if ($exe -and -not $NoClaude) {
        & $exe --unregister-claude
        if ($LASTEXITCODE -ne 0) { Say "  Claude config could not be edited automatically (exit $LASTEXITCODE); see the message above." }
    } elseif (-not $NoClaude) {
        Say '  Server exe not found, Claude config not touched. Remove the "bimradar" entry in Claude Desktop > Settings > Developer > Edit Config if it is still there.'
    }
    foreach ($y in $AllYears) {
        $y = [int]$y
        Remove-QuietlyDir (Join-Path $AddinsRoot "$y\BIMRadar.Mcp")
        $manifest = Join-Path $AddinsRoot "$y\$AddinName"
        if (Test-Path $manifest) { Remove-Item $manifest -Force -ErrorAction SilentlyContinue; Say "  removed add-in for Revit $y" }
    }
    if (Test-Path $BundleDir) { Remove-QuietlyDir $BundleDir; Say '  removed Navisworks plugin bundle' }
    Remove-QuietlyDir (Join-Path $DataRoot 'navisworks')
    if (Test-Path $ExtensionDir) { Remove-QuietlyDir $ExtensionDir; Say '  removed pyRevit extension' }
    Remove-QuietlyDir $ServerRoot
    if ($RemoveData) {
        Remove-QuietlyDir (Join-Path $env:APPDATA 'BIMRadar\Mcp')
        Remove-QuietlyDir $DataRoot
        Say '  removed settings, routines, logs and audit files'
    } else {
        Say "  kept your settings and routines (settings: $env:APPDATA\BIMRadar\Mcp). Use -RemoveData to delete them too."
    }
    Say 'Done. Restart Claude Desktop (quit it fully from the tray), Revit and Navisworks.'
    exit 0
}

# ------------------------------------------------------------------ install
$serverSrc = Join-Path $Here "server\$ExeName"
if (-not (Test-Path $serverSrc)) { throw "Run this script from the unzipped release: $serverSrc not found." }
$version = 'unknown'
$vf = Join-Path $Here 'version.txt'
if (Test-Path $vf) { $version = (Get-Content $vf -Raw).Trim() }
Wait-AppsClosed 'installing'
Say "Installing BIMRadar MCP $version"

# Revit years
$detected = @($AllYears | Where-Object { Test-RevitInstalled $_ })
if ($Years) { $selectedYears = @($Years | Where-Object { $AllYears -contains $_ }) } else { $selectedYears = $detected }
Say ('Revit years found: ' + $(if ($detected.Count) { $detected -join ', ' } else { 'none' }))

$doPyRevit = $false
if (-not $NoPyRevit) {
    if ($PyRevit) { $doPyRevit = $true }
    elseif (Test-PyRevitFound) { $doPyRevit = Ask 'pyRevit found. Install the BIMRadar pyRevit extension?' }
}
# "Connect" is never skipped because Claude was not detected: the config is written to the standard location anyway.
$doClaude = -not $NoClaude
if ($doClaude -and -not (Test-ClaudeDesktopFound)) { Say 'Claude Desktop was not detected; the connection is still written to its standard location, ready for when you install Claude.' }

# server: plain folder, or a versioned one when the exe is locked (Claude Desktop is running it)
function Copy-Server {
    New-Item -ItemType Directory -Force -Path $ServerRoot | Out-Null
    $safe = $version -replace '[^0-9A-Za-z\.\-]', '_'
    $targets = @($ServerRoot, (Join-Path $ServerRoot "v$safe"), (Join-Path $ServerRoot ("v$safe-" + (Get-Date -Format 'HHmmss'))))
    foreach ($dir in $targets) {
        try {
            New-Item -ItemType Directory -Force -Path $dir | Out-Null
            Copy-Item $serverSrc (Join-Path $dir $ExeName) -Force -ErrorAction Stop
            return (Join-Path $dir $ExeName)
        } catch {
            Say "  $dir\$ExeName is in use (Claude Desktop is probably running it); trying a new versioned folder."
        }
    }
    throw 'Could not copy the server exe to any folder.'
}
$serverExe = Copy-Server
Say "Server: $serverExe"
# tidy older versioned folders that are no longer in use
Get-ChildItem $ServerRoot -Directory -Filter 'v*' -ErrorAction SilentlyContinue |
    Where-Object { (Join-Path $_.FullName $ExeName) -ne $serverExe } |
    ForEach-Object { Remove-Item $_.FullName -Recurse -Force -ErrorAction SilentlyContinue }

# Revit add-in
foreach ($y in $selectedYears) {
    $yy = $y.ToString().Substring(2)
    $dir = Join-Path $AddinsRoot "$y"
    $dllDir = Join-Path $dir 'BIMRadar.Mcp'
    try {
        New-Item -ItemType Directory -Force -Path $dllDir | Out-Null
        # every DLL of that year (the add-in, the code engine's compiler and Roslyn sit in one folder)
        Copy-Item (Join-Path $Here "addin\R$yy\*.dll") $dllDir -Force -ErrorAction Stop
        # Revit 2027 has its own manifest (add-in dependency isolation); it is installed under the same name
        $manifestSrc = if ($y -ge 2027) { "addin\BIMRadar.Mcp.R27.addin" } else { "addin\$AddinName" }
        Copy-Item (Join-Path $Here $manifestSrc) (Join-Path $dir $AddinName) -Force -ErrorAction Stop
        Say "Revit $y add-in installed"
    } catch {
        Say "Revit $y add-in NOT installed ($($_.Exception.Message)). Close Revit and run again."
    }
}

# pyRevit extension
if ($doPyRevit) {
    try {
        Remove-QuietlyDir $ExtensionDir
        New-Item -ItemType Directory -Force -Path $ExtensionDir | Out-Null
        Copy-Item (Join-Path $Here 'pyrevit\BIMRadar-MCP.extension\*') $ExtensionDir -Recurse -Force -ErrorAction Stop
        Say 'pyRevit extension installed (reload pyRevit or restart Revit)'
    } catch {
        Say "pyRevit extension NOT installed ($($_.Exception.Message))."
    }
}

# Navisworks plugin: the server exe copies the chosen years and binds them to the installed API
$exit = 0
$nwDetected = @()
try { $nwDetected = @(& (Join-Path $Here 'navisworks-detect.ps1')) } catch { Say "Navisworks detection failed: $($_.Exception.Message)" }
Say ('Navisworks years found: ' + $(if ($nwDetected.Count) { ($nwDetected | ForEach-Object { "$($_.Year) ($($_.Product))" }) -join ', ' } else { 'none' }))
$nwSelected = $nwDetected
if ($PSBoundParameters.ContainsKey('Navisworks')) {
    $nwSelected = @($nwDetected | Where-Object { $Navisworks -contains $_.Year })
    foreach ($y in $Navisworks) {
        if (@($nwDetected | Where-Object { $_.Year -eq $y }).Count -eq 0) { Say "  Navisworks $y not found; skipped." }
    }
}
if ($nwSelected.Count -gt 0) {
    $nwOut = Join-Path $env:TEMP ('bimradar-navisworks-' + [guid]::NewGuid().ToString('N') + '.txt')
    $nwArgs = @('--install-navisworks', '--quiet', '--source', "`"$(Join-Path $Here 'navisworks\BIMRadar.Mcp.bundle')`"",
        '--target', "`"$BundleDir`"", '--out', "`"$nwOut`"")
    foreach ($n in $nwSelected) { $nwArgs += @('--year', "`"$($n.Year)=$($n.Dir)`"") }
    $p = Start-Process -FilePath $serverExe -ArgumentList $nwArgs -Wait -PassThru -NoNewWindow
    if (Test-Path $nwOut) { Get-Content $nwOut | ForEach-Object { Say "  $_" }; Remove-Item $nwOut -Force -ErrorAction SilentlyContinue }
    if ($p.ExitCode -ne 0) {
        $exit = 4
        Say "FAILED: the Navisworks plugin was not (fully) installed (exit $($p.ExitCode)). The lines above say why. Log: $InstallLog"
    }
}

# Claude Desktop
# settings.json: created with every switch on when missing; an existing file is kept
$settingsOut = Join-Path $env:TEMP ('bimradar-settings-' + [guid]::NewGuid().ToString('N') + '.txt')
& $serverExe --ensure-settings --quiet --out $settingsOut
if (Test-Path $settingsOut) { Get-Content $settingsOut | ForEach-Object { Say "  $_" }; Remove-Item $settingsOut -Force -ErrorAction SilentlyContinue }

if ($doClaude) {
    $regOut = Join-Path $env:TEMP ('bimradar-claude-' + [guid]::NewGuid().ToString('N') + '.txt')
    & $serverExe --register-claude --quiet --exe $serverExe --out $regOut
    $rc = $LASTEXITCODE
    if (Test-Path $regOut) { Get-Content $regOut | ForEach-Object { Say "  $_" }; Remove-Item $regOut -Force -ErrorAction SilentlyContinue }
    if ($rc -eq 0) {
        & $serverExe --verify-claude --quiet --exe $serverExe
        $rc = $LASTEXITCODE
    }
    if ($rc -ne 0) {
        $exit = 2
        Say "FAILED: BIMRadar is not connected to Claude (exit $rc). The lines above say why. Log: $InstallLog"
        Say 'Close Claude Desktop completely and run this script again.'
    } else {
        Say 'Connected to Claude (read back and checked). Start Claude Desktop to load BIMRadar; if it is already open, quit it fully from the tray first.'
    }
}

Say 'Revit asks once about an unsigned add-in: choose Always Load.'
Say 'If BIMRadar does not appear in Claude, run this script (or the Setup) again.'
Write-InstallLog "Finished with exit code $exit"
exit $exit
