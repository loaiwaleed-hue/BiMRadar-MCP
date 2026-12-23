<#
.SYNOPSIS
  CI smoke test of the Setup wizard on a clean Windows runner (silent switches only; the wizard pages
  themselves are covered by docs/testing/T11-checklist.md). Uses the real %APPDATA% / %LOCALAPPDATA% of the
  runner, so do not run it on a PC you use.

  Covers: install, config merge keeps other servers, re-run is idempotent, locked server exe -> versioned
  folder, re-install back to the plain folder, uninstall removes only the bimradar entry and keeps settings, and (T11b):
  a running Revit or Claude Desktop (fake processes) blocks Setup and install.ps1 with a clear exit code and log line and a clean
  run then succeeds, Claude not detected still gets the config, read-back verification (incl. a failure), repair on a second run,
  settings.json defaults (all four on when missing, an existing file untouched), install.log content.
  N1e: a fake Navisworks Manage 2025 gets the bundle with only its component, bound to its API version; a running fake
  Roamer.exe blocks Setup and install.ps1; repair re-binds; uninstall removes the bundle. Needs the .NET SDK and the repo.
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
$installLog = Join-Path $env:LOCALAPPDATA 'BIMRadar\Mcp\install.log'
$psExe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$otherServerJson = '{"theme":"dark","mcpServers":{"other":{"command":"npx","args":["-y","x"],"env":{"A":"1"}}}}'

# a harmless long-running process under the given file name (a copy of powershell.exe), to stand in for Revit.exe or Claude Desktop
function Start-Fake([string]$dest, [string]$tag) {
    New-Item -ItemType Directory -Force -Path (Split-Path $dest) | Out-Null
    Copy-Item $psExe $dest -Force
    return (Start-Process $dest -ArgumentList @('-NoProfile', '-Command', "Start-Sleep -Seconds 600 # $tag") -PassThru -WindowStyle Hidden)
}
function Stop-Fake($proc) { try { $proc.Kill() } catch { }; try { $proc.WaitForExit(5000) | Out-Null } catch { } }
function LogText { if (Test-Path $installLog) { Get-Content $installLog -Raw } else { '' } }

function Read-Cfg { Get-Content $cfg -Raw | ConvertFrom-Json }
function Backups { @(Get-ChildItem $cfgDir -Filter 'claude_desktop_config.json.bak-*' -ErrorAction SilentlyContinue).Count }
function Run-Setup([string]$tasks) {
    $log = Join-Path $env:TEMP ('setup-' + [guid]::NewGuid().ToString('N') + '.log')
    $p = Start-Process $setupPath -ArgumentList @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/SP-', "/LOG=$log", "/TASKS=$tasks") -Wait -PassThru
    if (($p.ExitCode -ne 0 -or $env:INSTALLER_TEST_VERBOSE) -and (Test-Path $log)) { Get-Content $log | Write-Host }
    return $p.ExitCode
}

# pretend Revit 2025 is installed (the wizard detects Revit.exe in Program Files); 2024 stays "not installed"
$fakeRevit = Join-Path $env:ProgramFiles 'Autodesk\Revit 2025'
New-Item -ItemType Directory -Force -Path $fakeRevit | Out-Null
New-Item -ItemType File -Force -Path (Join-Path $fakeRevit 'Revit.exe') | Out-Null
$addin2024 = Join-Path $env:APPDATA 'Autodesk\Revit\Addins\2024\BIMRadar.Mcp.addin'

# pretend Navisworks Manage 2025 is installed: an empty Roamer.exe and a stand-in API DLL whose version differs from the one the
# release bundle carries (22.0.0.0), so binding to the "installed" version is visible. 2024 stays "not installed".
$fakeNw = Join-Path $env:ProgramFiles 'Autodesk\Navisworks Manage 2025'
$nwApiVersion = '22.5.1.0'
$stubOut = Join-Path $env:RUNNER_TEMP 'fake-navisworks-api'
$stubProject = Join-Path $PSScriptRoot '..\src\Navisworks.Api.Stubs\Navisworks.Api.Stubs.csproj'
dotnet build $stubProject -c Release --nologo -p:NavisworksYear=2025 "-p:AssemblyVersion=$nwApiVersion" -o $stubOut
Assert ($LASTEXITCODE -eq 0) 'stand-in Navisworks API built'
New-Item -ItemType Directory -Force -Path $fakeNw | Out-Null
New-Item -ItemType File -Force -Path (Join-Path $fakeNw 'Roamer.exe') | Out-Null
Copy-Item (Join-Path $stubOut 'Autodesk.Navisworks.Api.dll') $fakeNw -Force
$bundle = Join-Path $env:APPDATA 'Autodesk\ApplicationPlugins\BIMRadar.Mcp.bundle'
$bundleDll = Join-Path $bundle 'Contents\v22\BIMRadar.Mcp.Navisworks.dll'
function Get-BoundVersion([string]$dll) {
    $asm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($dll))
    return ($asm.GetReferencedAssemblies() | Where-Object { $_.Name -eq 'Autodesk.Navisworks.Api' }).Version.ToString()
}
function Assert-Bundle([string]$what) {
    Assert (Test-Path (Join-Path $bundle 'PackageContents.xml')) "$what : bundle installed"
    foreach ($dll in 'BIMRadar.Mcp.Navisworks.dll', 'BIMRadar.Mcp.Navisworks.Clash.dll') {
        Assert ((Get-BoundVersion (Join-Path $bundle "Contents\v22\$dll")) -eq $nwApiVersion) "$what : $dll bound to the installed API version"
    }
    foreach ($name in 'BIMRadar.Mcp.xaml', 'en-US\BIMRadar.Mcp.xaml', 'en-US\BIMRadar.Mcp.name', 'Images\clashes32.png', 'Images\start32.png', 'Images\stop32.png', 'Images\status32.png') {
        Assert (Test-Path (Join-Path $bundle "Contents\v22\$name")) "$what : ribbon file $name"
    }
    Assert (@(Get-ChildItem (Join-Path $bundle 'Contents') -Directory).Count -eq 1) "$what : only the 2025 folder"
    $xml = [xml](Get-Content (Join-Path $bundle 'PackageContents.xml') -Raw)
    $components = @($xml.ApplicationPackage.Components)
    Assert ($components.Count -eq 1 -and $components[0].ComponentEntry.ModuleName -like '*/v22/*') "$what : only the 2025 component"
    Assert (@(Get-ChildItem $bundle -Recurse -Filter 'Autodesk.*').Count -eq 0) "$what : no Autodesk file in the bundle"
}

# a Claude config that already holds another server and settings
New-Item -ItemType Directory -Force -Path $cfgDir, (Split-Path $settings) | Out-Null
'{"theme":"dark","mcpServers":{"other":{"command":"npx","args":["-y","x"],"env":{"A":"1"}}}}' | Set-Content $cfg -Encoding UTF8
'{"allowWrites":true}' | Set-Content $settings -Encoding UTF8

$script = (Resolve-Path (Join-Path $Stage 'install.ps1')).Path

# 1. fresh install
Assert ((Run-Setup 'addin2024,addin2025,claude') -eq 0) 'setup exits 0'
Assert (Test-Path $plainExe) 'server exe installed'
Assert (-not (Test-Path $addin2024)) 'Revit 2024 (not installed) is greyed out and was not installed even though requested'
Assert ((Test-Path $addinManifest) -and (Test-Path $addinDll)) 'Revit 2025 add-in files installed'
$j = Read-Cfg
Assert ($j.mcpServers.bimradar.command -eq $plainExe) 'bimradar points at the installed exe'
Assert ($j.mcpServers.other.command -eq 'npx' -and $j.mcpServers.other.env.A -eq '1' -and $j.theme -eq 'dark') 'other server and settings kept'
Assert ((Backups) -eq 1) 'one backup made'
Assert ((Get-Content $settings -Raw).Trim() -eq '{"allowWrites":true}') 'an existing settings.json is kept unchanged'
Assert ((LogText) -match 'RESULT: installed and connected to Claude \(verified\)') 'install.log says connected and verified'
Assert ((LogText) -match 'Revit years found') 'install.log lists the Revit years found'
Assert ((LogText) -match 'VERIFIED') 'install.log has the read-back line'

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

# 4b. Revit or Claude Desktop running: Setup must NOT install; it stops with exit code 1 and a log line. A clean run then succeeds.
$cfgBefore = Get-Content $cfg -Raw
$fakeRevitProc = Start-Fake (Join-Path $env:RUNNER_TEMP 'fake-revit\Revit.exe') 'revit'
try {
    Assert ((Run-Setup 'addin2025,claude') -eq 1) 'Setup refuses to install while Revit is running (exit code 1)'
    Assert ((LogText) -match 'Revit running') 'install.log says Revit is running'
    Assert ((Get-Content $cfg -Raw) -eq $cfgBefore) 'nothing was changed while Revit was running'
    & $script -Silent -NoPyRevit
    Assert ($LASTEXITCODE -eq 3) 'install.ps1 -Silent exits 3 while Revit is running'
} finally { Stop-Fake $fakeRevitProc }

$claudeDir = Join-Path $env:LOCALAPPDATA 'AnthropicClaude'
$fakeClaudeProc = Start-Fake (Join-Path $claudeDir 'claude.exe') 'claude main'
$fakeChildProc = Start-Fake (Join-Path $env:RUNNER_TEMP 'fake-electron\claude.exe') 'claude --type=renderer'
try {
    Assert ((Run-Setup 'addin2025,claude') -eq 1) 'Setup refuses to install while Claude Desktop is running (exit code 1)'
    Assert ((LogText) -match 'Claude Desktop running') 'install.log says Claude Desktop is running'
    Assert ((Get-Content $cfg -Raw) -eq $cfgBefore) 'nothing was changed while Claude was running'
    Assert (-not $fakeClaudeProc.HasExited) 'Setup did not close Claude Desktop'
    & $script -Silent -NoPyRevit
    Assert ($LASTEXITCODE -eq 3) 'install.ps1 -Silent exits 3 while Claude Desktop is running'
    # only the Electron child (matched by --type=) is left: still counts as Claude Desktop
    Stop-Fake $fakeClaudeProc
    Assert ((Run-Setup 'addin2025,claude') -eq 1) 'Setup refuses while only a Claude child process runs'
} finally { Stop-Fake $fakeClaudeProc; Stop-Fake $fakeChildProc }
Remove-Item $claudeDir -Recurse -Force -ErrorAction SilentlyContinue
Assert ((Run-Setup 'addin2025,claude') -eq 0) 'a clean run succeeds once they are closed'

# 4c. Claude not detected: the config is still written (standard location), read back and verified
Remove-Item (Join-Path $env:APPDATA 'Claude') -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item $claudeDir -Recurse -Force -ErrorAction SilentlyContinue
Assert (-not (Test-Path $cfgDir)) 'precondition: no Claude folder at all'
Assert ((Run-Setup 'addin2025,claude') -eq 0) 'setup without Claude installed exits 0'
Assert ((Test-Path $cfg) -and ((Read-Cfg).mcpServers.bimradar.command -eq $plainExe)) 'config written even though Claude was not detected'
Assert ((LogText) -match 'verify-claude: OK') 'verified by reading the file back'

# 4d. a config that cannot be written safely is reported, never finished silently
'{ not json' | Set-Content $cfg -Encoding UTF8
Assert ((Run-Setup 'addin2025,claude') -eq 0) 'silent setup still finishes with the files installed'
Assert ((LogText) -match 'RESULT: installed, but the Claude connection FAILED') 'install.log reports the failed connection'
Assert ((Get-Content $cfg -Raw).Trim() -eq '{ not json') 'the unusable config was left untouched'

# 4e. repair: a second run restores a deleted add-in DLL, a dropped Claude entry and a missing settings file
$otherServerJson | Set-Content $cfg -Encoding UTF8
Remove-Item $addinDll -Force
Remove-Item $settings -Force
Assert ((Run-Setup 'addin2025,claude') -eq 0) 'repair run exits 0'
Assert (Test-Path $addinDll) 'repair restored the add-in DLL'
Assert ((Read-Cfg).mcpServers.bimradar.command -eq $plainExe) 'repair restored the Claude entry'
Assert ((Read-Cfg).mcpServers.other.command -eq 'npx') 'repair kept the other server'
$st = Get-Content $settings -Raw | ConvertFrom-Json
Assert ($st.allowWrites -eq $true -and $st.allowDelete -eq $true -and $st.allowRunCode -eq $true -and $st.allowExportOverwrite -eq $true) 'a new settings.json has all four switches on'
'{"allowWrites":false,"allowDelete":false}' | Set-Content $settings -Encoding UTF8
Assert ((Run-Setup 'addin2025,claude') -eq 0) 'repair run with a settings file exits 0'
Assert ((Get-Content $settings -Raw).Trim() -eq '{"allowWrites":false,"allowDelete":false}') 'an existing settings.json is never changed by Setup'

# 4f. an old automatically generated settings.json (every switch false) is upgraded to all on; a file the user changed is kept
$oldDefault = "{`n  `"_note`": `"BIMRadar MCP permission gates. Set a value to true to allow it. Changes apply on the next tool call, no Revit restart needed.`",`n  `"allowWrites`": false,`n  `"allowDelete`": false,`n  `"allowRunCode`": false,`n  `"allowExportOverwrite`": false`n}`n"
[System.IO.File]::WriteAllText($settings, $oldDefault)
Assert ((Run-Setup 'addin2025,claude') -eq 0) 'setup over the old default settings exits 0'
$st = Get-Content $settings -Raw | ConvertFrom-Json
Assert ($st.allowWrites -eq $true -and $st.allowDelete -eq $true -and $st.allowRunCode -eq $true -and $st.allowExportOverwrite -eq $true) 'the old all-off default settings.json became all on'
Assert ((LogText) -match 'upgraded .*settings.json') 'install.log says the settings file was upgraded'
$edited = $oldDefault -replace '"allowDelete": false', '"allowDelete": true'
[System.IO.File]::WriteAllText($settings, $edited)
Assert ((Run-Setup 'addin2025,claude') -eq 0) 'setup over a user-edited settings file exits 0'
Assert ([System.IO.File]::ReadAllText($settings) -eq $edited) 'a user-edited settings.json is kept exactly as it is'
$editedOff = $oldDefault.Replace('"_note": "BIMRadar MCP permission gates. Set a value to true to allow it. Changes apply on the next tool call, no Revit restart needed."', '"_note": "mine"')
[System.IO.File]::WriteAllText($settings, $editedOff)
Assert ((Run-Setup 'addin2025,claude') -eq 0) 'setup over an all-off file with a changed note exits 0'
Assert ([System.IO.File]::ReadAllText($settings) -eq $editedOff) 'an all-off file the user touched is kept (all off)'
Remove-Item "$settings.bak" -Force -ErrorAction SilentlyContinue

# 4g. Navisworks: only the selected, detected years; a running Navisworks blocks; a second run repairs
Assert (-not (Test-Path $bundle)) 'no Navisworks bundle while no Navisworks task was selected'
Assert ((Run-Setup 'addin2025,nw2024,nw2025,claude') -eq 0) 'setup with Navisworks 2025 exits 0'
Assert-Bundle 'setup'
Assert ((LogText) -match 'Navisworks years found: 2025 \(Manage') 'install.log lists the Navisworks years found'
Assert ((LogText) -match '--install-navisworks: exit code 0') 'install.log has the Navisworks result'
Remove-Item $bundleDll -Force
Assert ((Run-Setup 'addin2025,nw2025,claude') -eq 0) 'repair run with Navisworks exits 0'
Assert-Bundle 'repair'

$cfgBefore = Get-Content $cfg -Raw
Remove-Item $bundleDll -Force
$fakeRoamer = Start-Fake (Join-Path $env:RUNNER_TEMP 'fake-roamer\Roamer.exe') 'navisworks'
try {
    Assert ((Run-Setup 'addin2025,nw2025,claude') -eq 1) 'Setup refuses to install while Navisworks is running (exit code 1)'
    Assert ((LogText) -match 'Navisworks running') 'install.log says Navisworks is running'
    Assert (-not (Test-Path $bundleDll)) 'the bundle was not touched while Navisworks was running'
    Assert ((Get-Content $cfg -Raw) -eq $cfgBefore) 'nothing was changed while Navisworks was running'
    & $script -Silent -NoPyRevit
    Assert ($LASTEXITCODE -eq 3) 'install.ps1 -Silent exits 3 while Navisworks is running'
    $p = Start-Process (Join-Path $app 'unins000.exe') -ArgumentList @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART') -Wait -PassThru
    Start-Sleep -Seconds 5
    Assert ((Test-Path $plainExe) -and (Test-Path $bundle)) 'uninstall refuses while Navisworks is running'
    Assert (-not $fakeRoamer.HasExited) 'Navisworks was not closed'
} finally { Stop-Fake $fakeRoamer }
Assert ((Run-Setup 'addin2025,nw2025,claude') -eq 0) 'a clean run succeeds once Navisworks is closed'
Assert-Bundle 'after closing Navisworks'

# 5. uninstall
$unins = Join-Path $app 'unins000.exe'
Assert (Test-Path $unins) 'uninstaller present'
Start-Process $unins -ArgumentList @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART') -Wait | Out-Null
for ($i = 0; $i -lt 60 -and (Test-Path $addinManifest); $i++) { Start-Sleep -Seconds 1 }
for ($i = 0; $i -lt 60 -and (Test-Path $bundle); $i++) { Start-Sleep -Seconds 1 }
Assert (-not (Test-Path $bundle)) 'Navisworks bundle removed'
Assert (-not (Test-Path $addinManifest)) 'add-in manifest removed'
Assert (-not (Test-Path $addinDll)) 'add-in DLL removed'
Assert (-not (Test-Path (Join-Path $addinFolder2025 'Microsoft.CodeAnalysis.dll'))) 'Roslyn DLLs removed with the add-in'
$j = Read-Cfg
Assert (-not ($j.mcpServers.PSObject.Properties.Name -contains 'bimradar')) 'bimradar entry removed'
Assert ($j.mcpServers.other.command -eq 'npx' -and $j.theme -eq 'dark') 'other server and settings still kept'
Assert (Test-Path $settings) 'user settings kept'
# 6. the silent script route (install.ps1 from the release zip layout)
& $script -Silent -NoPyRevit
Assert ($LASTEXITCODE -eq 0) 'install.ps1 -Silent exits 0'
Assert ((Test-Path $addinManifest) -and (Test-Path $addinDll)) 'install.ps1 installed the Revit 2025 add-in'
Assert (-not (Test-Path $addin2024)) 'install.ps1 skipped Revit 2024 (not found)'
Assert ((Read-Cfg).mcpServers.bimradar.command -eq $plainExe) 'install.ps1 connected Claude'
Assert ((Read-Cfg).mcpServers.other.command -eq 'npx') 'install.ps1 kept the other server'
Assert-Bundle 'install.ps1 (auto-detected)'
Remove-Item $bundle -Recurse -Force
& $script -Silent -NoPyRevit -Navisworks @()
Assert (($LASTEXITCODE -eq 0) -and -not (Test-Path $bundle)) 'install.ps1 -Navisworks @() installs no bundle'
& $script -Silent -NoPyRevit -Navisworks 2024, 2025
Assert ($LASTEXITCODE -eq 0) 'install.ps1 -Navisworks 2024,2025 exits 0 (2024 not found is skipped)'
Assert-Bundle 'install.ps1 -Navisworks'
& $script -Silent
Assert (@((Read-Cfg).mcpServers.PSObject.Properties).Count -eq 2) 'install.ps1 re-run: still two servers'
& $script -Uninstall -Silent
Assert ($LASTEXITCODE -eq 0) 'install.ps1 -Uninstall exits 0'
Assert (-not (Test-Path $addinManifest)) 'install.ps1 -Uninstall removed the add-in'
Assert (-not (Test-Path $bundle)) 'install.ps1 -Uninstall removed the Navisworks bundle'
Assert (-not ((Read-Cfg).mcpServers.PSObject.Properties.Name -contains 'bimradar')) 'install.ps1 -Uninstall removed only bimradar'
Assert ((Read-Cfg).mcpServers.other.command -eq 'npx') 'other server still kept'
Assert (Test-Path $settings) 'settings kept without -RemoveData'

Remove-Item $fakeRevit -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item $fakeRevit2027 -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item $fakeNw -Recurse -Force -ErrorAction SilentlyContinue
Write-Host 'Installer smoke test passed.'
