# Rebuilds War3weMcp and swaps it in while MCP clients stay connected.
#
# A running relay (one per MCP client) and the shared host keep publish\War3weMcp.exe open, so
# `dotnet publish -o publish` cannot overwrite it. Windows does allow renaming a running
# executable, so: publish to a staging folder, rename the running exe aside, copy the new one
# in, and stop the host. Each relay notices, starts a host from publish\War3weMcp.exe (the new
# build) and replays its client's handshake; clients keep their session. Relays themselves keep
# running the old code until their client reconnects (/mcp in Claude Code).
# Relay problems are logged to %TEMP%\War3weMcp-relay.log.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$publish = Join-Path $root 'publish'
$staging = Join-Path $root 'publish_staging'
$exe = Join-Path $publish 'War3weMcp.exe'

dotnet publish (Join-Path $root 'src\War3weMcp') -c Release -o $staging -nologo -v q
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }

New-Item -ItemType Directory -Force $publish | Out-Null
# Executables renamed by earlier updates: delete the ones no process uses any more.
Get-ChildItem $publish -Filter 'War3weMcp.old*.exe' | ForEach-Object {
    try { Remove-Item $_.FullName -ErrorAction Stop } catch { }
}
if (Test-Path $exe) {
    Rename-Item $exe ('War3weMcp.old{0:yyyyMMddHHmmss}.exe' -f (Get-Date))
}
Copy-Item (Join-Path $staging 'War3weMcp.exe') $exe

$hosts = Get-CimInstance Win32_Process -Filter "Name like 'War3weMcp%'" | Where-Object { $_.CommandLine -match '--host' }
foreach ($process in $hosts) {
    Stop-Process -Id $process.ProcessId -Force
    Write-Host "Stopped host $($process.ProcessId); connected relays restart it from the new build."
}
Write-Host "Updated $exe"
