<#
.SYNOPSIS
  Finds Navisworks Manage / Simulate 2022-2027. Used by the Setup wizard, install.ps1 and install-navisworks.ps1.

.DESCRIPTION
  A year is found when a folder holding Roamer.exe is known for it. Looked for, in this order (Manage before Simulate):
    1. HKLM\SOFTWARE\Autodesk\Navisworks Manage|Simulate\<version>   (key and value names are guesses, to verify)
    2. the Windows uninstall entries "Autodesk Navisworks Manage|Simulate <year>" (InstallLocation)
    3. C:\Program Files\Autodesk\Navisworks Manage|Simulate <year>
  Returns one object per year (Year, Product, Dir). With -OutFile it writes "year|product|folder" lines instead.
#>
param([string]$OutFile)

$ErrorActionPreference = 'Stop'
# The 64-bit folders and registry view, also when a 32-bit process (the Setup wizard) starts PowerShell.
$programFiles = if ($env:ProgramW6432) { $env:ProgramW6432 } else { $env:ProgramFiles }
$hklm = [Microsoft.Win32.RegistryKey]::OpenBaseKey([Microsoft.Win32.RegistryHive]::LocalMachine, [Microsoft.Win32.RegistryView]::Registry64)

function Get-SubKeys([string]$path) {
    $key = $hklm.OpenSubKey($path)
    if (-not $key) { return }
    foreach ($name in $key.GetSubKeyNames()) {
        $sub = $null
        try { $sub = $key.OpenSubKey($name) } catch { }
        if ($sub) { [pscustomobject]@{ Name = $name; Key = $sub } }
    }
}

$uninstall = @(
    foreach ($root in 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall', 'SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall') {
        foreach ($e in @(Get-SubKeys $root)) {
            $name = [string]$e.Key.GetValue('DisplayName')
            if ($name -match '^Autodesk Navisworks (Manage|Simulate) (20\d\d)') {
                [pscustomobject]@{ Product = $matches[1]; Year = [int]$matches[2]; Dir = [string]$e.Key.GetValue('InstallLocation') }
            }
        }
    }
)

$found = @(
    foreach ($year in 2022..2027) {
        $major = $year - 2003
        $products = @()
        $first = $null
        foreach ($product in 'Manage', 'Simulate') {
            $candidates = @()
            foreach ($k in @(Get-SubKeys "SOFTWARE\Autodesk\Navisworks $product")) {
                if ($k.Name -like "$major.*" -or $k.Name -like "*$year*") {
                    foreach ($value in 'InstallDir', 'InstallLocation', 'Path') { $candidates += [string]$k.Key.GetValue($value) }
                }
            }
            $candidates += @($uninstall | Where-Object { $_.Product -eq $product -and $_.Year -eq $year } | ForEach-Object { $_.Dir })
            $candidates += Join-Path $programFiles "Autodesk\Navisworks $product $year"
            foreach ($c in $candidates) {
                if (-not $c) { continue }
                $dir = $c.Trim().Trim('"').TrimEnd('\')
                $there = $false
                try { $there = Test-Path -LiteralPath (Join-Path $dir 'Roamer.exe') } catch { }
                if ($there) {
                    $products += $product
                    if (-not $first) { $first = $dir }
                    break
                }
            }
        }
        if ($first) { [pscustomobject]@{ Year = $year; Product = ($products -join ' and '); Dir = $first } }
    }
)

if ($OutFile) {
    Set-Content -Path $OutFile -Encoding UTF8 -Value @($found | ForEach-Object { '{0}|{1}|{2}' -f $_.Year, $_.Product, $_.Dir })
} else {
    $found
}
