<#
.SYNOPSIS
  Stages a BIMRadar-MCP release (used by CI and runnable locally) and zips it.

.DESCRIPTION
  Inputs (already built):
    dist\R22 ... dist\R27\*.dll   BIMRadar.Mcp.Revit.dll plus the code engine's compiler: BIMRadar.Mcp.Roslyn.dll, Microsoft.CodeAnalysis*.dll
                                  and, on net48, the netstandard support DLLs (dotnet build src\BIMRadar.Mcp.sln -c R<yy>)
    publish\server\BIMRadar.Mcp.Server.exe          (dotnet publish, win-x64 self-contained single file)
    dist\navisworks\BIMRadar.Mcp.bundle           (scripts\build-navisworks.ps1)
  Output:
    <StageDir>\                  the layout both the Setup wizard and install.ps1 read
    <OutDir>\BIMRadar-MCP-<Version>.zip   the same layout zipped (for IT / silent installs)

  Layout:
    install.ps1  version.txt
    server\BIMRadar.Mcp.Server.exe
    addin\BIMRadar.Mcp.addin   addin\BIMRadar.Mcp.R27.addin (Revit 2027 only: add-in dependency isolation, installed as BIMRadar.Mcp.addin)
    addin\R22\*.dll ... addin\R27\*.dll   (every DLL beside BIMRadar.Mcp.Revit.dll: Roslyn must sit in the same folder)
    pyrevit\BIMRadar-MCP.extension\...   (with bin\R22 ... bin\R27 holding the same DLLs)
    navisworks-detect.ps1
    navisworks\BIMRadar.Mcp.bundle\...   navisworks\install-navisworks.ps1   (the wizard and install.ps1 install the chosen years)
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
# Files that must be in every year's folder next to the add-in (the code engine loads Roslyn from there).
$required = @('BIMRadar.Mcp.Revit.dll', 'BIMRadar.Mcp.Roslyn.dll', 'Microsoft.CodeAnalysis.dll', 'Microsoft.CodeAnalysis.CSharp.dll')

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
Copy-Item 'deploy\addin\BIMRadar.Mcp.R27.addin' $addin

# pyRevit extension
$ext = Join-Path $StageDir 'pyrevit\BIMRadar-MCP.extension'
New-Item -ItemType Directory -Force -Path $ext | Out-Null
Copy-Item 'deploy\pyrevit\BIMRadar-MCP.extension\*' $ext -Recurse -Force

foreach ($yy in $years) {
    $srcDir = Join-Path $DistRoot "R$yy"
    foreach ($name in $required) {
        if (-not (Test-Path (Join-Path $srcDir $name))) { throw "Missing build output: $srcDir\$name" }
    }
    New-Item -ItemType Directory -Force -Path (Join-Path $addin "R$yy"), (Join-Path $ext "bin\R$yy") | Out-Null
    # the built-in icons of pinned buttons are embedded in the add-in DLL: fail here rather than ship blank buttons
    $names = [System.Text.Encoding]::UTF8.GetString([System.IO.File]::ReadAllBytes((Resolve-Path (Join-Path $srcDir $dll)).Path))
    foreach ($png in @(Get-ChildItem 'src/BIMRadar.Mcp.Revit/Resources/pins' -Filter '*.png' -File)) {
        if (-not $names.Contains("BIMRadar.Mcp.Revit.Resources.$($png.Name)")) { throw "R${yy}: $dll does not embed $($png.Name)" }
    }
    # every DLL of the build (add-in, compiler, Roslyn, support libraries); no pdb, xml or json
    foreach ($f in @(Get-ChildItem $srcDir -Filter '*.dll' -File)) {
        Copy-Item $f.FullName (Join-Path $addin "R$yy\$($f.Name)")
        Copy-Item $f.FullName (Join-Path $ext "bin\R$yy\$($f.Name)")
    }
    $mb = (Get-ChildItem (Join-Path $addin "R$yy") -Filter '*.dll' | Measure-Object Length -Sum).Sum / 1MB
    "R${yy}: {0} DLLs, {1:N1} MB" -f @(Get-ChildItem (Join-Path $addin "R$yy") -Filter '*.dll').Count, $mb
}

# Navisworks bundle (plugin, clash DLL and ribbon files per year; never any Autodesk-named assembly)
$bundle = Join-Path $DistRoot 'navisworks\BIMRadar.Mcp.bundle'
foreach ($major in 19..24) {
    foreach ($dll in 'BIMRadar.Mcp.Navisworks.dll', 'BIMRadar.Mcp.Navisworks.Clash.dll') {
        $pluginDll = Join-Path $bundle "Contents\v$major\$dll"
        if (-not (Test-Path $pluginDll)) { throw "Missing build output: $pluginDll" }
    }
    $ribbonFiles = @('BIMRadar.Mcp.xaml', 'en-US\BIMRadar.Mcp.xaml', 'en-US\BIMRadar.Mcp.name') +
        @('clashes16', 'clashes32', 'start16', 'start32', 'stop16', 'stop32', 'status16', 'status32' | ForEach-Object { "Images\$_.png" })
    foreach ($name in $ribbonFiles) {
        $ribbonFile = Join-Path $bundle "Contents\v$major\$name"
        if (-not (Test-Path $ribbonFile)) { throw "Missing build output: $ribbonFile" }
    }
}
$nw = Join-Path $StageDir 'navisworks'
New-Item -ItemType Directory -Force -Path $nw | Out-Null
Copy-Item $bundle $nw -Recurse
Copy-Item 'deploy\navisworks\install-navisworks.ps1' $nw

Copy-Item 'scripts\install.ps1' $StageDir
Copy-Item 'scripts\claude-desktop.ps1' $StageDir
Copy-Item 'scripts\navisworks-detect.ps1' $StageDir
Set-Content -Path (Join-Path $StageDir 'version.txt') -Value $Version -Encoding ASCII -NoNewline

$zip = Join-Path $OutDir "BIMRadar-MCP-$Version.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $StageDir '*') -DestinationPath $zip -CompressionLevel Optimal
"Staged $StageDir and wrote $zip ({0:N1} MB)" -f ((Get-Item $zip).Length / 1MB)
