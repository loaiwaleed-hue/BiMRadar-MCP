<#
.SYNOPSIS
  Helper for the Setup wizard and install.ps1: is Claude Desktop running, and restart it.

.DESCRIPTION
  -Action Running   exit code 0 when Claude Desktop is running, 1 when not.
  -Action Restart   quits Claude Desktop (all its processes, including the tray one) and starts it again.

  Only the desktop app is touched: processes are matched by install folder, so a Claude Code
  "claude.exe" elsewhere on the machine is never closed.
#>
param(
    [Parameter(Mandatory = $true)][ValidateSet('Running', 'Restart')][string]$Action
)

$ErrorActionPreference = 'Stop'

function Get-ClaudeDesktopProcesses {
    $found = @()
    foreach ($p in @(Get-Process -Name 'claude' -ErrorAction SilentlyContinue)) {
        $path = $null
        try { $path = $p.Path } catch { }
        if ($path -and ($path -match '\\AnthropicClaude\\' -or $path -match '\\WindowsApps\\Claude_' -or $path -match '\\Programs\\Claude\\')) {
            $found += $p
        }
    }
    return $found
}

$procs = @(Get-ClaudeDesktopProcesses)
if ($Action -eq 'Running') {
    if ($procs.Count -gt 0) { exit 0 } else { exit 1 }
}

# Restart
$launch = $null
if ($procs.Count -gt 0) {
    $launch = $procs[0].Path
    $isStore = $launch -match '\\WindowsApps\\Claude_'
    if ($isStore) {
        $pkg = Get-AppxPackage -Name 'Claude*' -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($pkg) {
            $appId = (Get-AppxPackageManifest $pkg).Package.Applications.Application.Id
            $launch = 'shell:AppsFolder\' + $pkg.PackageFamilyName + '!' + $appId
        }
    }
    $stub = Join-Path $env:LOCALAPPDATA 'AnthropicClaude\claude.exe'
    if ($launch -match '\\AnthropicClaude\\' -and (Test-Path $stub)) { $launch = $stub }  # survives app updates
    $procs | ForEach-Object { try { $_ | Stop-Process -Force } catch { } }
    Start-Sleep -Seconds 2
    Start-Process $launch
}
exit 0
