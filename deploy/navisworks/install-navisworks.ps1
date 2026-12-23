<#
.SYNOPSIS
  Manual per-user install of only the BIMRadar MCP Navisworks bundle. The Setup wizard and install.ps1 do this too.

.DESCRIPTION
  Run from the unzipped release. Puts BIMRadar.Mcp.bundle, with the chosen years (default: all found), in
  %APPDATA%\Autodesk\ApplicationPlugins and binds each year's plugin to the Navisworks API version installed on this PC
  (the server exe does both). Run again after a Navisworks update. Close Navisworks first. -Uninstall removes the bundle.
#>
param(
    [string]$ServerExe = (Join-Path $PSScriptRoot '..\server\BIMRadar.Mcp.Server.exe'),
    [int[]]$Years,
    [switch]$Uninstall
)

$ErrorActionPreference = 'Stop'
$target = Join-Path $env:APPDATA 'Autodesk\ApplicationPlugins\BIMRadar.Mcp.bundle'

if (Get-Process -Name 'Roamer' -ErrorAction SilentlyContinue) { throw 'Navisworks is running. Save your work, close Navisworks and run this again.' }
if ($Uninstall) {
    if (Test-Path $target) { Remove-Item $target -Recurse -Force }
    "Removed $target"
    return
}

$source = Join-Path $PSScriptRoot 'BIMRadar.Mcp.bundle'
if (-not (Test-Path $source)) { throw "Bundle not found: $source" }
if (-not (Test-Path $ServerExe)) { throw "Server exe not found: $ServerExe" }
$found = @(& (Join-Path $PSScriptRoot '..\navisworks-detect.ps1'))
if ($Years) { $found = @($found | Where-Object { $Years -contains $_.Year }) }
if ($found.Count -eq 0) { throw 'No matching Navisworks (2022-2027) found on this PC.' }

$arguments = @('--install-navisworks', '--source', "`"$source`"", '--target', "`"$target`"")
foreach ($n in $found) { $arguments += @('--year', "`"$($n.Year)=$($n.Dir)`"") }
# Start-Process -Wait gives a reliable exit code.
$p = Start-Process -FilePath $ServerExe -ArgumentList $arguments -Wait -PassThru -NoNewWindow
if ($p.ExitCode -ne 0) { throw "Installing the Navisworks bundle failed (exit $($p.ExitCode)); the lines above say why." }
