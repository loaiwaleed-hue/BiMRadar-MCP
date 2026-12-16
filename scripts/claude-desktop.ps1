<#
.SYNOPSIS
  Helper for the Setup wizard and install.ps1 about Claude Desktop. It never closes or kills anything.

.DESCRIPTION
  -Action Running   exit code 0 when Claude Desktop is running, 1 when not.
  -Action Open      starts Claude Desktop (classic install, per-user "Programs" install or Store package); exit 0 when started, 1 when not found.

  Claude Desktop runs as several "claude.exe" processes (main, GPU, renderer, tray), so it is matched by install folder or by the
  Electron "--type=" switch of its child processes. A Claude Code "claude.exe" elsewhere on the machine is never matched.
  Decision of the owner (T11b): Setup does not close Claude Desktop or Revit for you; it asks you to close them and checks again.
#>
param(
    [Parameter(Mandatory = $true)][ValidateSet('Running', 'Open')][string]$Action
)

$ErrorActionPreference = 'Stop'
$pathPattern = '\\AnthropicClaude\\|\\WindowsApps\\Claude_|\\Programs\\Claude\\|\\Programs\\Anthropic\\|\\Program Files\\Claude\\'

function Test-ClaudeDesktopRunning {
    try {
        foreach ($c in @(Get-CimInstance Win32_Process -Filter "Name='claude.exe'" -ErrorAction Stop)) {
            if ($c.ExecutablePath -and $c.ExecutablePath -match $pathPattern) { return $true }
            if ($c.CommandLine -and $c.CommandLine -match '\s--type=') { return $true }   # Electron child of Claude Desktop
        }
        return $false
    } catch {
        foreach ($p in @(Get-Process -Name 'claude' -ErrorAction SilentlyContinue)) {
            $path = $null
            try { $path = $p.Path } catch { }
            if ($path -and $path -match $pathPattern) { return $true }
        }
        return $false
    }
}

if ($Action -eq 'Running') {
    if (Test-ClaudeDesktopRunning) { exit 0 } else { exit 1 }
}

# Open
$candidates = @(
    (Join-Path $env:LOCALAPPDATA 'AnthropicClaude\claude.exe'),
    (Join-Path $env:LOCALAPPDATA 'Programs\Claude\Claude.exe'),
    (Join-Path $env:LOCALAPPDATA 'Programs\Anthropic\Claude\Claude.exe')
)
foreach ($c in $candidates) {
    if (Test-Path $c) { Start-Process $c; exit 0 }
}
$pkg = Get-AppxPackage -Name 'Claude*' -ErrorAction SilentlyContinue | Select-Object -First 1
if ($pkg) {
    $appId = (Get-AppxPackageManifest $pkg).Package.Applications.Application.Id
    Start-Process ('shell:AppsFolder\' + $pkg.PackageFamilyName + '!' + $appId)
    exit 0
}
exit 1
