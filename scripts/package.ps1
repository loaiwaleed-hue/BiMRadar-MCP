<#
.SYNOPSIS
  Stages a BIMRadar-MCP release (used by CI and runnable locally) and zips it.

.DESCRIPTION
  Inputs (already built):
    dist\R22 ... dist\R27\BIMRadar.Mcp.Revit.dll   (dotnet build src\BIMRadar.Mcp.sln -c R<yy>)
    publish\server\BIMRadar.Mcp.Server.exe          (dotnet publish, win-x64 self-contained single file)
  Output:
    <StageDir>\                  the layout both the Setup wizard and install.ps1 read
    <OutDir>\BIMRadar-MCP-<Version>.zip   the same layout zipped (for IT / silent installs)

  Layout:
    install.ps1  version.txt
    server\BIMRadar.Mcp.Server.exe
    addin\BIMRadar.Mcp.addin   addin\R22\BIMRadar.Mcp.Revit.dll ... addin\R27\...
    pyrevit\BIMRadar-MCP.extension\...   (with bin\R22 ... bin\R27 holding the same DLLs)
#>
param(
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$DistRoot = 'dist',
    [string]$ServerExe = 'publish/server/BIMRadar.Mcp.Server.exe',
    [string]$StageDir = 'stage',
    [string]$OutDir = 'out'
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
Set-Location $repo

$years = 22..27
$dll = 'BIMRadar.Mcp.Revit.dll'

if (Test-Path $StageDir) { Remove-Item $StageDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $StageDir, $OutDir | Out-Null

# server
if (-not (Test-Path $ServerExe)) { throw "Server exe not found: $ServerExe" }
New-Item -ItemType Directory -Force -Path (Join-Path $StageDir 'server') | Out-Null
Copy-Item $ServerExe (Join-Path $StageDir 'server\BIMRadar.Mcp.Server.exe')

# add-in manifest + one DLL per Revit year
$addin = Join-Path $StageDir 'addin'
New-Item -ItemType Directory -Force -Path $addin | Out-Null
Copy-Item 'deploy\addin\BIMRadar.Mcp.addin' $addin

# pyRevit extension
$ext = Join-Path $StageDir 'pyrevit\BIMRadar-MCP.extension'
New-Item -ItemType Directory -Force -Path $ext | Out-Null
Copy-Item 'deploy\pyrevit\BIMRadar-MCP.extension\*' $ext -Recurse -Force

foreach ($yy in $years) {
    $src = Join-Path $DistRoot "R$yy\$dll"
    if (-not (Test-Path $src)) { throw "Missing build output: $src" }
    New-Item -ItemType Directory -Force -Path (Join-Path $addin "R$yy"), (Join-Path $ext "bin\R$yy") | Out-Null
    Copy-Item $src (Join-Path $addin "R$yy\$dll")
    Copy-Item $src (Join-Path $ext "bin\R$yy\$dll")
}

Copy-Item 'scripts\install.ps1' $StageDir
Copy-Item 'scripts\claude-desktop.ps1' $StageDir
Set-Content -Path (Join-Path $StageDir 'version.txt') -Value $Version -Encoding ASCII -NoNewline

$zip = Join-Path $OutDir "BIMRadar-MCP-$Version.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $StageDir '*') -DestinationPath $zip -CompressionLevel Optimal
"Staged $StageDir and wrote $zip ({0:N1} MB)" -f ((Get-Item $zip).Length / 1MB)
