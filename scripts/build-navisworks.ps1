<#
.SYNOPSIS
  Builds the Navisworks plugin for 2022-2027 and lays out dist\navisworks\BIMRadar.Mcp.bundle.

.DESCRIPTION
  Needs the .NET 8 SDK and NuGet (net48 reference assemblies). No Navisworks install: the plugin is compiled against
  src\Navisworks.Api.Stubs and its references are then re-targeted to Autodesk's identity (version <major>.0.0.0
  here; deploy\navisworks\install-navisworks.ps1 rewrites it to the exact installed version).
  See docs\decisions\N1-navisworks.md. The stub DLL must never be shipped.
#>
param([int[]]$Years = @(2022, 2023, 2024, 2025, 2026, 2027))

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
Set-Location $repo

$bundle = 'dist/navisworks/BIMRadar.Mcp.bundle'
if (Test-Path $bundle) { Remove-Item $bundle -Recurse -Force }
New-Item -ItemType Directory -Force -Path $bundle | Out-Null
Copy-Item 'deploy/navisworks/BIMRadar.Mcp.bundle/PackageContents.xml' $bundle

# Ribbon files, found by Navisworks relative to the plugin DLL's folder (docs/decisions/N1f-ribbon.md).
# source (under src/BIMRadar.Mcp.Navisworks/Ribbon) -> destination(s) in each year's plugin folder
$ribbon = 'src/BIMRadar.Mcp.Navisworks/Ribbon'
$ribbonFiles = [ordered]@{
    'BIMRadar.Mcp.xaml'       = @('BIMRadar.Mcp.xaml', 'en-US/BIMRadar.Mcp.xaml')
    'en-US/BIMRadar.Mcp.name' = @('en-US/BIMRadar.Mcp.name')
}
foreach ($name in 'clashes', 'start', 'stop', 'status') {
    foreach ($size in 16, 32) { $ribbonFiles["Images/$name$size.png"] = @("Images/$name$size.png") }
}

$server = 'src/BIMRadar.Mcp.Server/BIMRadar.Mcp.Server.csproj'
dotnet build $server -c Release --nologo -o dist/retarget
if ($LASTEXITCODE -ne 0) { throw 'server build failed' }

foreach ($year in $Years) {
    $short = $year - 2000
    $major = $year - 2003
    # --no-incremental: all years share obj\, and only properties differ between them.
    # The clash project builds the plugin too (project reference).
    dotnet build src/BIMRadar.Mcp.Navisworks.Clash/BIMRadar.Mcp.Navisworks.Clash.csproj -c Release -p:NavisworksYear=$year --no-incremental --nologo
    if ($LASTEXITCODE -ne 0) { throw "Navisworks $year build failed" }

    $target = Join-Path $bundle "Contents/v$major"
    New-Item -ItemType Directory -Force -Path $target | Out-Null
    foreach ($dll in 'BIMRadar.Mcp.Navisworks.dll', 'BIMRadar.Mcp.Navisworks.Clash.dll') {
        Copy-Item "dist/Nw$short/$dll" $target
        dotnet dist/retarget/BIMRadar.Mcp.Server.dll --retarget-navisworks "$target/$dll" --version "$major.0.0.0"
        if ($LASTEXITCODE -ne 0) { throw "Navisworks $year retarget of $dll failed" }
    }
    foreach ($source in $ribbonFiles.Keys) {
        foreach ($destination in $ribbonFiles[$source]) {
            $file = Join-Path $target $destination
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent $file) | Out-Null
            Copy-Item (Join-Path $ribbon $source) $file
        }
    }
}

foreach ($year in $Years) {
    foreach ($destination in @($ribbonFiles.Values | ForEach-Object { $_ })) {
        $file = Join-Path $bundle "Contents/v$($year - 2003)/$destination"
        if (-not (Test-Path $file)) { throw "Missing ribbon file in the bundle: $file" }
    }
}

$stray = @(Get-ChildItem $bundle -Recurse -Filter 'Autodesk.*')
if ($stray.Count -gt 0) { throw "Autodesk-named assemblies must not be in the bundle: $($stray.Name -join ', ')" }
"Bundle ready: $bundle"
