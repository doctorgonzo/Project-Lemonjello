# Starts the Coachbots game server for real players (multiplayer phase 8).
#
#   .\run-public.ps1 -PublicUrl https://play.example.com
#   .\run-public.ps1 -PublicUrl https://play.example.com -DailyCap 2.50
#
# The server listens on http://localhost:5280 only. A Cloudflare named tunnel (cloudflared) on this PC carries
# https://<your domain> to it, WebSockets included; -PublicUrl is that https address, used for sign-in.
# Real sign-in only: this never passes --dev-auth or the fake AI flags.
#
# Keys are NOT in this file and are never printed. The server reads them from your environment variables:
#   ANTHROPIC_API_KEY, GOOGLE_CLIENT_ID, GOOGLE_CLIENT_SECRET, DISCORD_CLIENT_ID, DISCORD_CLIENT_SECRET
# -DailyCap is the most the server may spend on AI per day for all players together, in dollars (default 10).
# While it runs: http://localhost:5280/admin/status (this PC only) shows spend and load; logs are in data\logs.
param(
    [Parameter(Mandatory = $true)][string]$PublicUrl,
    [double]$DailyCap = 10
)

$ErrorActionPreference = 'Stop'

$PublicUrl = $PublicUrl.TrimEnd('/')
if ($PublicUrl -notmatch '^https://[^/\s?#]+$') {
    Write-Host "PublicUrl must look like https://play.example.com (https, no path). Got: $PublicUrl" -ForegroundColor Red
    exit 1
}

# Say which keys are missing, by name only. Their values are never read into this script's output.
$names = 'ANTHROPIC_API_KEY', 'GOOGLE_CLIENT_ID', 'GOOGLE_CLIENT_SECRET', 'DISCORD_CLIENT_ID', 'DISCORD_CLIENT_SECRET'
foreach ($name in $names) {
    $isSet = [bool][Environment]::GetEnvironmentVariable($name, 'Process') -or [bool][Environment]::GetEnvironmentVariable($name, 'User')
    if (-not $isSet) { Write-Host "Note: environment variable $name is not set." -ForegroundColor Yellow }
}

$cap = $DailyCap.ToString([Globalization.CultureInfo]::InvariantCulture)

Push-Location $PSScriptRoot
try {
    Write-Host "Building the server (Release)..."
    dotnet build -c Release --nologo -v quiet
    if ($LASTEXITCODE -ne 0) {
        Write-Host "The build failed; the server was not started." -ForegroundColor Red
        exit 1
    }
    Write-Host "Starting on http://localhost:5280 for $PublicUrl, AI budget `$$cap a day. Ctrl+C stops it."
    dotnet run -c Release --no-build --no-launch-profile -- --urls http://localhost:5280 --public-url $PublicUrl "--daily-cap=$cap"
    exit $LASTEXITCODE
}
finally {
    Pop-Location
}
