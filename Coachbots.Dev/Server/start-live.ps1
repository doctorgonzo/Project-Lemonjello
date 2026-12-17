# Starts the live Coachbots server (and the Cloudflare tunnel, if it isn't running) for https://moonbutter.cc.
# Double-click "Start Server.cmd" next to this file rather than running it directly.
# Loads the server's keys from your Windows user environment variables; never prints a value.
$ErrorActionPreference = 'Stop'
$Host.UI.RawUI.WindowTitle = 'Coachbots server'

# Already up? Don't start a second one on the same port.
try {
    $null = Invoke-WebRequest -Uri 'http://localhost:5280/admin/status' -UseBasicParsing -TimeoutSec 3
    Write-Host 'The server is already running (http://localhost:5280). Close its window first to restart it.' -ForegroundColor Yellow
    Read-Host 'Press Enter to close'
    exit 0
} catch { }

# The tunnel carries https://moonbutter.cc to this PC: start it in its own window if it isn't running.
if (-not (Get-Process cloudflared -ErrorAction SilentlyContinue)) {
    $cf = (Get-Command cloudflared -ErrorAction SilentlyContinue).Source
    if (-not $cf) { $cf = 'C:\Program Files (x86)\cloudflared\cloudflared.exe' }
    if (Test-Path $cf) {
        Write-Host 'Starting the Cloudflare tunnel in its own window...'
        Start-Process -FilePath $cf -ArgumentList 'tunnel', 'run' -WindowStyle Minimized
    } else {
        Write-Host 'cloudflared was not found: players outside this PC will not reach the server.' -ForegroundColor Yellow
    }
} else {
    Write-Host 'The Cloudflare tunnel is already running.'
}

foreach ($name in 'ANTHROPIC_API_KEY', 'GOOGLE_CLIENT_ID', 'GOOGLE_CLIENT_SECRET', 'DISCORD_CLIENT_ID', 'DISCORD_CLIENT_SECRET') {
    if (-not [Environment]::GetEnvironmentVariable($name, 'Process')) {
        $v = [Environment]::GetEnvironmentVariable($name, 'User')
        if ($v) { [Environment]::SetEnvironmentVariable($name, $v, 'Process') }
    }
}
Remove-Item Env:ANTHROPIC_BASE_URL -ErrorAction SilentlyContinue
& (Join-Path $PSScriptRoot 'run-public.ps1') -PublicUrl https://moonbutter.cc
if ($LASTEXITCODE -ne 0) { Read-Host "The server stopped (exit code $LASTEXITCODE). Press Enter to close" }
