<#
.SYNOPSIS
  Manual test client for the BIMRadar MCP pipe (no install needed, Windows PowerShell 5.1 or PowerShell 7).

.DESCRIPTION
  Reads the discovery file(s) in %LOCALAPPDATA%\BIMRadar\Mcp\sessions, connects to the pipe of a running Revit,
  sends hello (with the session token), tools/list and tools/call get_project_info, and prints every answer.

.EXAMPLE
  .\pipe-test.ps1
  .\pipe-test.ps1 -RevitPid 11400
  .\pipe-test.ps1 -Tool get_project_info
#>
param(
    [int]$RevitPid = 0,
    [string]$Tool = 'get_project_info',
    [int]$TimeoutSeconds = 40
)

$ErrorActionPreference = 'Stop'
$dir = Join-Path $env:LOCALAPPDATA 'BIMRadar\Mcp\sessions'
if (-not (Test-Path $dir)) { throw "No sessions folder: $dir (is Revit running with BIMRadar MCP started?)" }

# Read live sessions (ignore files of processes that no longer exist)
$sessions = @()
foreach ($f in Get-ChildItem $dir -Filter *.json) {
    try { $s = Get-Content $f.FullName -Raw | ConvertFrom-Json } catch { continue }
    if (Get-Process -Id $s.pid -ErrorAction SilentlyContinue) { $sessions += $s }
    else { Write-Host "(ignoring stale session file $($f.Name))" -ForegroundColor DarkGray }
}
if ($RevitPid -ne 0) { $sessions = @($sessions | Where-Object { $_.pid -eq $RevitPid }) }
if ($sessions.Count -eq 0) { throw 'No live BIMRadar MCP session found. Press Start on the BIMRadar > MCP panel in Revit.' }
if ($sessions.Count -gt 1) {
    Write-Host 'Several sessions found, using the first. Pass -RevitPid to choose:' -ForegroundColor Yellow
    $sessions | ForEach-Object { Write-Host ("  pid {0}  Revit {1}  doc '{2}'" -f $_.pid, $_.revitYear, $_.activeDocTitle) }
}
$session = $sessions[0]
Write-Host ("Session: pid {0}, Revit {1}, route {2}, active document '{3}'" -f $session.pid, $session.revitYear, $session.route, $session.activeDocTitle) -ForegroundColor Cyan
Write-Host ("Pipe: \\.\pipe\{0}" -f $session.pipeName) -ForegroundColor Cyan

$client = New-Object System.IO.Pipes.NamedPipeClientStream('.', $session.pipeName, [System.IO.Pipes.PipeDirection]::InOut)
try {
    $client.Connect(5000)
} catch {
    throw "Could not connect to the pipe (is Revit running with BIMRadar started, and are fewer than 8 clients connected?): $($_.Exception.Message)"
}
$utf8 = New-Object System.Text.UTF8Encoding($false)
$reader = New-Object System.IO.StreamReader($client, $utf8)
$writer = New-Object System.IO.StreamWriter($client, $utf8)
$writer.AutoFlush = $true
$writer.NewLine = "`n"

function Send($id, $method, $params) {
    $msg = @{ id = $id; method = $method; params = $params } | ConvertTo-Json -Compress -Depth 10
    Write-Host ">> $msg" -ForegroundColor DarkGray
    $writer.WriteLine($msg)
    $task = $reader.ReadLineAsync()
    if (-not $task.Wait($TimeoutSeconds * 1000)) { throw "No answer within $TimeoutSeconds s" }
    $line = $task.Result
    if ($null -eq $line) { throw 'The server closed the connection.' }
    Write-Host "<< $line" -ForegroundColor Gray
    return ($line | ConvertFrom-Json)
}

try {
    $hello = Send 1 'hello' @{ token = $session.token }
    if ($hello.error) { throw "hello failed: $($hello.error.message)" }
    Write-Host 'hello OK' -ForegroundColor Green

    $list = Send 2 'tools/list' @{}
    Write-Host 'Tools:' -ForegroundColor Green
    $list.result.tools | ForEach-Object { Write-Host ("  {0}  - {1}" -f $_.name, $_.description) }

    $call = Send 3 'tools/call' @{ name = $Tool; arguments = @{} }
    if ($call.error) {
        Write-Host ("Tool error {0}: {1}" -f $call.error.code, $call.error.message) -ForegroundColor Red
    } else {
        Write-Host "Result of ${Tool}:" -ForegroundColor Green
        $call.result | ConvertTo-Json -Depth 10
    }
}
finally {
    $client.Dispose()
}
