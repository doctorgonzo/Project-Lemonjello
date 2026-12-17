# Stops the live Coachbots server (whatever is listening on port 5280). Leaves the Cloudflare tunnel running.
# Double-click "Stop Coachbots Server.cmd" rather than running it directly. -Restart starts it again afterwards.
param([switch]$Restart, [switch]$NoPause)
$ErrorActionPreference = 'Stop'
$Host.UI.RawUI.WindowTitle = $(if ($Restart) { 'Restart Coachbots server' } else { 'Stop Coachbots server' })

function Wait-Close { if (-not $NoPause) { Read-Host 'Press Enter to close' | Out-Null } }

$listen = Get-NetTCPConnection -LocalPort 5280 -State Listen -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $listen) {
    Write-Host 'The server is not running.' -ForegroundColor Yellow
} else {
    # Warn before dropping people mid-match.
    try {
        $s = Invoke-RestMethod -Uri 'http://localhost:5280/admin/status' -TimeoutSec 3
        if ($s.connections -gt 0 -or $s.rooms -gt 0) {
            $answer = Read-Host "$($s.connections) player connection(s) and $($s.rooms) room(s) are live. Stop anyway? (y/n)"
            if ($answer -notmatch '^[yY]') { Write-Host 'Left it running.'; Wait-Close; exit 0 }
        }
    } catch { }
    $p = Get-Process -Id $listen.OwningProcess -ErrorAction SilentlyContinue
    Write-Host "Stopping the server (process $($listen.OwningProcess)$(if ($p) { ', ' + $p.ProcessName }))..."
    Stop-Process -Id $listen.OwningProcess -Force
    for ($i = 0; $i -lt 20 -and (Get-NetTCPConnection -LocalPort 5280 -State Listen -ErrorAction SilentlyContinue); $i++) { Start-Sleep -Milliseconds 250 }
    Write-Host 'Stopped.' -ForegroundColor Green
}

if ($Restart) {
    Write-Host 'Starting it again in a new window...'
    Start-Process -FilePath 'cmd.exe' -ArgumentList '/c', "`"$(Join-Path $PSScriptRoot 'Start Server.cmd')`""
    Start-Sleep -Seconds 2
    exit 0
}
Wait-Close
