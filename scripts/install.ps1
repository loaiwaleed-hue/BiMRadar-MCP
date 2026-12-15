<#
.SYNOPSIS
  Silent / scripted install of BIMRadar MCP (for IT and repeatable setups). Most people should use
  BIMRadar-MCP-Setup-<version>.exe instead.

.DESCRIPTION
  Run it from the unzipped release (BIMRadar-MCP-<version>.zip). Per user, no admin needed.
    - copies the server to %LOCALAPPDATA%\BIMRadar\Mcp\server (a versioned sub folder when the exe is in use)
    - installs the Revit add-in for every detected Revit year 2022-2027 (or the years in -Years)
    - installs the pyRevit extension when pyRevit is found
    - connects BIMRadar to Claude Desktop by running  BIMRadar.Mcp.Server.exe --register-claude
      (adds only mcpServers.bimradar, keeps every other setting, makes a timestamped backup first)
  Without -Silent it asks before each step. -Uninstall removes the add-in, the extension and only the
  bimradar entry of the Claude config; settings and routines stay unless -RemoveData is given.

.PARAMETER Silent       No questions; do everything that applies.
.PARAMETER Uninstall    Remove BIMRadar MCP.
.PARAMETER Years        Revit years to install for (default: all detected).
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
    [switch]$PyRevit,
    [switch]$NoPyRevit,
    [switch]$NoClaude,
    [switch]$RemoveData
)

$ErrorActionPreference = 'Stop'

$Here = $PSScriptRoot
$DataRoot = Join-Path $env:LOCALAPPDATA 'BIMRadar\Mcp'
$ServerRoot = Join-Path $DataRoot 'server'
$ExeName = 'BIMRadar.Mcp.Server.exe'
$DllName = 'BIMRadar.Mcp.Revit.dll'
$AddinName = 'BIMRadar.Mcp.addin'
$AddinsRoot = Join-Path $env:APPDATA 'Autodesk\Revit\Addins'
$ExtensionDir = Join-Path $env:APPDATA 'pyRevit\Extensions\BIMRadar-MCP.extension'
$AllYears = 2022..2027

function Say($text) { Write-Host $text }

function Ask($question) {
    if ($Silent) { return $true }
    $a = Read-Host ($question + ' [Y/n]')
    return ($a -eq '' -or $a -match '^[yY]')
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
    if (Test-Path $ExtensionDir) { Remove-QuietlyDir $ExtensionDir; Say '  removed pyRevit extension' }
    Remove-QuietlyDir $ServerRoot
    if ($RemoveData) {
        Remove-QuietlyDir (Join-Path $env:APPDATA 'BIMRadar\Mcp')
        Remove-QuietlyDir $DataRoot
        Say '  removed settings, routines, logs and audit files'
    } else {
        Say "  kept your settings and routines (settings: $env:APPDATA\BIMRadar\Mcp). Use -RemoveData to delete them too."
    }
    Say 'Done. Restart Claude Desktop (quit it fully from the tray) and Revit.'
    exit 0
}

# ------------------------------------------------------------------ install
$serverSrc = Join-Path $Here "server\$ExeName"
if (-not (Test-Path $serverSrc)) { throw "Run this script from the unzipped release: $serverSrc not found." }
$version = 'unknown'
$vf = Join-Path $Here 'version.txt'
if (Test-Path $vf) { $version = (Get-Content $vf -Raw).Trim() }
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
$doClaude = $false
if (-not $NoClaude) {
    if (Test-ClaudeDesktopFound) { $doClaude = Ask 'Connect BIMRadar to Claude (needs the Claude desktop app)?' }
    else { Say 'Claude Desktop not found: skipping the Claude connection. Install it, then run: BIMRadar.Mcp.Server.exe --register-claude' }
}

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

# Claude Desktop
$exit = 0
if ($doClaude) {
    & $serverExe --register-claude --exe $serverExe
    if ($LASTEXITCODE -ne 0) {
        $exit = 2
        Say "Could not connect Claude automatically (exit $LASTEXITCODE). The message above says why; your config was not changed."
    } else {
        Say 'Restart Claude Desktop (quit it fully from the tray, then start it) to finish connecting.'
    }
}

if (Get-Process -Name Revit -ErrorAction SilentlyContinue) {
    Say 'Revit is running: restart Revit to load the add-in.'
}
exit $exit
