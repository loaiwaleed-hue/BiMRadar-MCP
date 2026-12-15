<#
.SYNOPSIS
  CI smoke test of the Setup wizard on a clean Windows runner (silent switches only; the wizard pages
  themselves are covered by docs/testing/T11-checklist.md). Uses the real %APPDATA% / %LOCALAPPDATA% of the
  runner, so do not run it on a PC you use.

  Covers: install, config merge keeps other servers, re-run is idempotent, locked server exe -> versioned
  folder, re-install back to the plain folder, uninstall removes only the bimradar entry and keeps settings.
#>
param(
    [Parameter(Mandatory = $true)][string]$Setup,
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$Stage = 'stage'
)

$ErrorActionPreference = 'Stop'
function Assert($ok, $what) { if (-not $ok) { throw "FAIL: $what" } else { Write-Host "ok: $what" } }

$setupPath = (Resolve-Path $Setup).Path
$app = Join-Path $env:LOCALAPPDATA 'BIMRadar\Mcp'
$plainExe = Join-Path $app 'server\BIMRadar.Mcp.Server.exe'
$cfgDir = Join-Path $env:APPDATA 'Claude'
$cfg = Join-Path $cfgDir 'claude_desktop_config.json'
$addinManifest = Join-Path $env:APPDATA 'Autodesk\Revit\Addins\2025\BIMRadar.Mcp.addin'
$addinDll = Join-Path $env:APPDATA 'Autodesk\Revit\Addins\2025\BIMRadar.Mcp\BIMRadar.Mcp.Revit.dll'
$settings = Join-Path $env:APPDATA 'BIMRadar\Mcp\settings.json'

function Read-Cfg { Get-Content $cfg -Raw | ConvertFrom-Json }
function Backups { @(Get-ChildItem $cfgDir -Filter 'claude_desktop_config.json.bak-*' -ErrorAction SilentlyContinue).Count }
function Run-Setup([string]$tasks) {
    $log = Join-Path $env:TEMP ('setup-' + [guid]::NewGuid().ToString('N') + '.log')
    $p = Start-Process $setupPath -ArgumentList @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/SP-', "/LOG=$log", "/TASKS=$tasks") -Wait -PassThru
    if ($p.ExitCode -ne 0 -or $env:INSTALLER_TEST_VERBOSE) { Get-Content $log | Write-Host }
    return $p.ExitCode
}

# pretend Revit 2025 is installed (the wizard detects Revit.exe in Program Files); 2024 stays "not installed"
$fakeRevit = Join-Path $env:ProgramFiles 'Autodesk\Revit 2025'
New-Item -ItemType Directory -Force -Path $fakeRevit | Out-Null
New-Item -ItemType File -Force -Path (Join-Path $fakeRevit 'Revit.exe') | Out-Null
$addin2024 = Join-Path $env:APPDATA 'Autodesk\Revit\Addins\2024\BIMRadar.Mcp.addin'

# a Claude config that already holds another server and settings
New-Item -ItemType Directory -Force -Path $cfgDir, (Split-Path $settings) | Out-Null
'{"theme":"dark","mcpServers":{"other":{"command":"npx","args":["-y","x"],"env":{"A":"1"}}}}' | Set-Content $cfg -Encoding UTF8
'{"allowWrites":true}' | Set-Content $settings -Encoding UTF8

# 1. fresh install
Assert ((Run-Setup 'addin2024,addin2025,claude') -eq 0) 'setup exits 0'
Assert (Test-Path $plainExe) 'server exe installed'
Assert (-not (Test-Path $addin2024)) 'Revit 2024 (not installed) is greyed out and was not installed even though requested'
Assert ((Test-Path $addinManifest) -and (Test-Path $addinDll)) 'Revit 2025 add-in files installed'
$j = Read-Cfg
Assert ($j.mcpServers.bimradar.command -eq $plainExe) 'bimradar points at the installed exe'
Assert ($j.mcpServers.other.command -eq 'npx' -and $j.mcpServers.other.env.A -eq '1' -and $j.theme -eq 'dark') 'other server and settings kept'
Assert ((Backups) -eq 1) 'one backup made'

# 1b. the code engine's files travel with the add-in (Roslyn is loaded from the add-in folder), and only Revit 2027 gets the isolation manifest
$addinFolder2025 = Split-Path $addinDll
foreach ($f in @('BIMRadar.Mcp.Roslyn.dll', 'Microsoft.CodeAnalysis.dll', 'Microsoft.CodeAnalysis.CSharp.dll')) {
    Assert (Test-Path (Join-Path $addinFolder2025 $f)) "Revit 2025 add-in folder has $f"
}
Assert (-not (Select-String -Path $addinManifest -Pattern 'ManifestSettings' -Quiet)) 'Revit 2025 manifest has no ManifestSettings block'
$fakeRevit2027 = Join-Path $env:ProgramFiles 'Autodesk\Revit 2027'
New-Item -ItemType Directory -Force -Path $fakeRevit2027 | Out-Null
New-Item -ItemType File -Force -Path (Join-Path $fakeRevit2027 'Revit.exe') | Out-Null
$addinManifest2027 = Join-Path $env:APPDATA 'Autodesk\Revit\Addins\2027\BIMRadar.Mcp.addin'
Assert ((Run-Setup 'addin2025,addin2027,claude') -eq 0) 'setup with Revit 2027 exits 0'
Assert (Select-String -Path $addinManifest2027 -Pattern '<UseRevitContext>False</UseRevitContext>' -Quiet) 'Revit 2027 manifest has the isolation setting'
Assert (Test-Path (Join-Path $env:APPDATA 'Autodesk\Revit\Addins\2027\BIMRadar.Mcp\Microsoft.CodeAnalysis.CSharp.dll')) 'Revit 2027 add-in folder has Roslyn'
Assert (-not (Select-String -Path $addinManifest -Pattern 'ManifestSettings' -Quiet)) 'Revit 2025 manifest still has no ManifestSettings block'

# 2. same install again: nothing duplicated, no new backup
Assert ((Run-Setup 'addin2025,claude') -eq 0) 're-run exits 0'
Assert ((Backups) -eq 1) 're-run made no new backup'
Assert (@((Read-Cfg).mcpServers.PSObject.Properties).Count -eq 2) 'still exactly two servers'

# 3. server exe in use (as when Claude Desktop runs it): versioned folder
$psi = New-Object System.Diagnostics.ProcessStartInfo $plainExe
$psi.UseShellExecute = $false
$psi.RedirectStandardInput = $true
$psi.RedirectStandardOutput = $true
$psi.RedirectStandardError = $true
$proc = [System.Diagnostics.Process]::Start($psi)
try {
    Start-Sleep -Seconds 2
    Assert ((Run-Setup 'addin2025,claude') -eq 0) 'setup with a locked exe exits 0'
    $versioned = Join-Path $app "server\v$Version\BIMRadar.Mcp.Server.exe"
    Assert (Test-Path $versioned) 'server installed into the versioned folder'
    Assert ((Read-Cfg).mcpServers.bimradar.command -eq $versioned) 'config points at the versioned folder'
    Assert ((Read-Cfg).mcpServers.other.command -eq 'npx') 'other server still kept'
} finally {
    try { $proc.Kill() } catch { }
    $proc.WaitForExit(5000) | Out-Null
}

# 4. exe free again: back to the plain folder, old versioned folder tidied
Assert ((Run-Setup 'addin2025,claude') -eq 0) 'setup after the exe was released exits 0'
Assert ((Read-Cfg).mcpServers.bimradar.command -eq $plainExe) 'config points at the plain folder again'
Assert (-not (Test-Path (Join-Path $app "server\v$Version"))) 'old versioned folder removed'

# 5. uninstall
$unins = Join-Path $app 'unins000.exe'
Assert (Test-Path $unins) 'uninstaller present'
Start-Process $unins -ArgumentList @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART') -Wait | Out-Null
for ($i = 0; $i -lt 60 -and (Test-Path $addinManifest); $i++) { Start-Sleep -Seconds 1 }
Assert (-not (Test-Path $addinManifest)) 'add-in manifest removed'
Assert (-not (Test-Path $addinDll)) 'add-in DLL removed'
Assert (-not (Test-Path (Join-Path $addinFolder2025 'Microsoft.CodeAnalysis.dll'))) 'Roslyn DLLs removed with the add-in'
$j = Read-Cfg
Assert (-not ($j.mcpServers.PSObject.Properties.Name -contains 'bimradar')) 'bimradar entry removed'
Assert ($j.mcpServers.other.command -eq 'npx' -and $j.theme -eq 'dark') 'other server and settings still kept'
Assert (Test-Path $settings) 'user settings kept'
# 6. the silent script route (install.ps1 from the release zip layout)
$script = (Resolve-Path (Join-Path $Stage 'install.ps1')).Path
& $script -Silent -NoPyRevit
Assert ($LASTEXITCODE -eq 0) 'install.ps1 -Silent exits 0'
Assert ((Test-Path $addinManifest) -and (Test-Path $addinDll)) 'install.ps1 installed the Revit 2025 add-in'
Assert (-not (Test-Path $addin2024)) 'install.ps1 skipped Revit 2024 (not found)'
Assert ((Read-Cfg).mcpServers.bimradar.command -eq $plainExe) 'install.ps1 connected Claude'
Assert ((Read-Cfg).mcpServers.other.command -eq 'npx') 'install.ps1 kept the other server'
& $script -Silent
Assert (@((Read-Cfg).mcpServers.PSObject.Properties).Count -eq 2) 'install.ps1 re-run: still two servers'
& $script -Uninstall -Silent
Assert ($LASTEXITCODE -eq 0) 'install.ps1 -Uninstall exits 0'
Assert (-not (Test-Path $addinManifest)) 'install.ps1 -Uninstall removed the add-in'
Assert (-not ((Read-Cfg).mcpServers.PSObject.Properties.Name -contains 'bimradar')) 'install.ps1 -Uninstall removed only bimradar'
Assert ((Read-Cfg).mcpServers.other.command -eq 'npx') 'other server still kept'
Assert (Test-Path $settings) 'settings kept without -RemoveData'

Remove-Item $fakeRevit -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item $fakeRevit2027 -Recurse -Force -ErrorAction SilentlyContinue
Write-Host 'Installer smoke test passed.'
