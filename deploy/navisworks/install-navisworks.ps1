<#
.SYNOPSIS
  Manual per-user install of the BIMRadar MCP Navisworks bundle (the Setup wizard does not do this yet).

.DESCRIPTION
  Run from the unzipped release. Copies BIMRadar.Mcp.bundle to %APPDATA%\Autodesk\ApplicationPlugins and binds each
  year's plugin to the exact Navisworks API version installed on this PC. Run again after a Navisworks update.
  Close Navisworks first. -Uninstall removes the bundle.
#>
param(
    [string]$ServerExe = (Join-Path $PSScriptRoot '..\server\BIMRadar.Mcp.Server.exe'),
    [switch]$Uninstall
)

$ErrorActionPreference = 'Stop'
$target = Join-Path $env:APPDATA 'Autodesk\ApplicationPlugins\BIMRadar.Mcp.bundle'

if (Get-Process -Name 'Roamer' -ErrorAction SilentlyContinue) { throw 'Navisworks is running. Close it and run this again.' }
if (Test-Path $target) { Remove-Item $target -Recurse -Force }
if ($Uninstall) { "Removed $target"; return }

$source = Join-Path $PSScriptRoot 'BIMRadar.Mcp.bundle'
if (-not (Test-Path $source)) { throw "Bundle not found: $source" }
if (-not (Test-Path $ServerExe)) { throw "Server exe not found: $ServerExe" }
New-Item -ItemType Directory -Force -Path (Split-Path $target) | Out-Null
Copy-Item $source $target -Recurse
Get-ChildItem $target -Recurse -File | Unblock-File

foreach ($year in 2022..2027) {
    $major = $year - 2003
    $install = @('Manage', 'Simulate') |
        ForEach-Object { Join-Path $env:ProgramFiles "Autodesk\Navisworks $_ $year" } |
        Where-Object { Test-Path (Join-Path $_ 'Autodesk.Navisworks.Api.dll') } |
        Select-Object -First 1
    if (-not $install) { continue }
    foreach ($dll in 'BIMRadar.Mcp.Navisworks.dll', 'BIMRadar.Mcp.Navisworks.Clash.dll') {
        $plugin = Join-Path $target "Contents\v$major\$dll"
        # Start-Process -Wait gives a reliable exit code.
        $p = Start-Process -FilePath $ServerExe -ArgumentList @('--retarget-navisworks', "`"$plugin`"", '--navisworks-dir', "`"$install`"") -Wait -PassThru -NoNewWindow
        if ($p.ExitCode -ne 0) { throw "Binding $dll for $year failed (exit $($p.ExitCode))." }
    }
    "Navisworks ${year}: bound to $install"
}
"Installed to $target"
