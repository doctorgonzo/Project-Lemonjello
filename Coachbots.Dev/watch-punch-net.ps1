# Runs SimRunner's punch-net checks in their own console with a progress bar: each stage as it starts, each check as
# it lands, elapsed time and an estimate of what's left (from the last run's length). Run from anywhere:
#   powershell -NoExit -File "C:\Project Lemonjello\Coachbots.Dev\watch-punch-net.ps1"
param([string]$Section = "punch-net")
$ErrorActionPreference = "Continue"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$runner = Join-Path $root "SimRunner"
$memo = Join-Path $runner ".last-$Section.txt"   # the last run's line count and seconds, for the bar and the ETA
$expectLines = 60; $expectSecs = 600
if (Test-Path $memo) { $p = (Get-Content $memo) -split ","; $expectLines = [int]$p[0]; $expectSecs = [int]$p[1] }
$Host.UI.RawUI.WindowTitle = "SimRunner $Section"
Write-Host "SimRunner $Section  (last run: $expectLines lines, $([math]::Round($expectSecs/60,1)) min)" -ForegroundColor Cyan
Write-Host "building..." -ForegroundColor DarkGray
Push-Location $runner
dotnet build -c Debug -v q -nologo | Where-Object { $_ -match " error |Build succeeded" } | Select-Object -Unique | ForEach-Object { Write-Host $_ -ForegroundColor DarkGray }
$clock = [Diagnostics.Stopwatch]::StartNew()
$lines = 0; $pass = 0; $fail = 0; $stage = "starting"
dotnet bin/Debug/net10.0/SimRunner.dll $Section 2>&1 | ForEach-Object {
    $line = "$_"
    $lines++
    if ($line -match "^\s+\.\. \[[\d:]+\] (.*)") { $stage = $Matches[1]; Write-Host $line -ForegroundColor Yellow }
    elseif ($line -match "\[PASS\]") { $pass++; Write-Host $line -ForegroundColor Green }
    elseif ($line -match "\[FAIL\]") { $fail++; Write-Host $line -ForegroundColor Red }
    elseif ($line -match "CHECKS? (PASSED|FAILED)") { Write-Host $line -ForegroundColor ($(if ($fail) { "Red" } else { "Green" })) }
    else { Write-Host $line }
    $secs = $clock.Elapsed.TotalSeconds
    $pct = [math]::Min(99, [int](100 * [math]::Max($lines / [math]::Max(1, $expectLines), $secs / [math]::Max(1, $expectSecs) * 0.9)))
    $left = [math]::Max(0, $expectSecs - $secs)
    Write-Progress -Activity "SimRunner $Section  ·  $pass passed, $fail failed  ·  $([math]::Floor($secs/60)):$('{0:00}' -f [int]($secs % 60)) elapsed" `
        -Status $stage -PercentComplete $pct -SecondsRemaining $left
}
Write-Progress -Activity "SimRunner $Section" -Completed
$total = [int]$clock.Elapsed.TotalSeconds
"$lines,$total" | Set-Content $memo
Pop-Location
Write-Host ""
Write-Host ("done in {0}:{1:00}  ·  {2} passed, {3} failed" -f [math]::Floor($total/60), ($total % 60), $pass, $fail) -ForegroundColor ($(if ($fail) { "Red" } else { "Green" }))
