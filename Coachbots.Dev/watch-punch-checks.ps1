# Runs every Punch! check section in its own console, one after another, with two progress bars: the whole run and
# the section in hand. Each check prints as it lands (green pass, red fail), and a summary table closes it.
#   powershell -NoExit -File "C:\Project Lemonjello\Coachbots.Dev\watch-punch-checks.ps1"
#   ... -Sections punch,punch-opponents   to run only some;  -NoBuild to skip the build.
param([string[]]$Sections = @("punch","punch-defence","punch-fouls","punch-opponents","punch-bets","punch-house","punch-crowd","punch-hud","punch-polish","punch-break","punch-voice","punch-view","settings","punch-net"), [switch]$NoBuild)
$ErrorActionPreference = "Continue"
$Sections = @($Sections | ForEach-Object { $_ -split "," } | Where-Object { $_ })   # -File passes "a,b" as one string
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$runner = Join-Path $root "SimRunner"
$memo = Join-Path $runner ".last-checks.txt"   # section,lines,seconds from the last run: for the bars and the ETA
$last = @{}
if (Test-Path $memo) { Get-Content $memo | ForEach-Object { $p = $_ -split ","; if ($p.Length -eq 3) { $last[$p[0]] = @([int]$p[1], [int]$p[2]) } } }
function Expect($s) { if ($last.ContainsKey($s)) { $last[$s] } else { @(30, 120) } }
$Host.UI.RawUI.WindowTitle = "Punch! checks"
Push-Location $runner
if (-not $NoBuild) {
    Write-Host "building..." -ForegroundColor DarkGray
    dotnet build -c Debug -v q -nologo | Where-Object { $_ -match " error |Build succeeded" } | Select-Object -Unique | ForEach-Object { Write-Host $_ -ForegroundColor DarkGray }
}
$totalExpect = 0; foreach ($s in $Sections) { $totalExpect += (Expect $s)[1] }
$all = [Diagnostics.Stopwatch]::StartNew()
$doneExpect = 0; $results = @(); $n = 0; $failed = @()
$resultFile = Join-Path $runner ".last-checks-result.txt"   # the outcome, for anything that wants to read it afterwards
if (Test-Path $resultFile) { Remove-Item $resultFile }
foreach ($s in $Sections) {
    $n++
    $e = Expect $s
    Write-Host ""
    Write-Host "== $s  ($n of $($Sections.Count), last time $($e[1]) s)" -ForegroundColor Cyan
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $lines = 0; $pass = 0; $fail = 0; $stage = "starting"
    # The runner's output is read with a half-second timeout, so the bars and the clock keep moving through the quiet
    # stretches (the online checks wait on a real clock for up to a minute at a time).
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = "dotnet"; $psi.Arguments = "bin/Debug/net10.0/SimRunner.dll $s"; $psi.WorkingDirectory = $runner
    $psi.RedirectStandardOutput = $true; $psi.UseShellExecute = $false
    $proc = [System.Diagnostics.Process]::Start($psi)
    $read = $proc.StandardOutput.ReadLineAsync()
    $quiet = [Diagnostics.Stopwatch]::StartNew()
    $spin = "|/-\"; $tick = 0
    while ($true) {
        if ($read.Wait(500)) {
            $line = $read.Result
            if ($null -eq $line) { break }
            $lines++; $quiet.Restart()
            if ($line -match "^\s+\.\. \[[\d:]+\] (.*)") { $stage = $Matches[1]; Write-Host $line -ForegroundColor Yellow }
            elseif ($line -match "\[PASS\]") { $pass++; $stage = ($line -replace "^\s*\[PASS\]\s*", ""); Write-Host $line -ForegroundColor Green }
            elseif ($line -match "\[FAIL\]") { $fail++; $stage = ($line -replace "^\s*\[FAIL\]\s*", ""); $failed += "$s`t$stage"; Write-Host $line -ForegroundColor Red }
            elseif ($line -match "CHECKS? (PASSED|FAILED)") { }
            else { Write-Host $line -ForegroundColor DarkGray }
            $read = $proc.StandardOutput.ReadLineAsync()
        }
        $tick++
        $secs = $clock.Elapsed.TotalSeconds
        $pct = [math]::Min(99, [int](100 * [math]::Max($lines / [math]::Max(1, $e[0]), $secs / [math]::Max(1, $e[1]) * 0.9)))
        $overall = [math]::Min(99, [int](100 * ($doneExpect + [math]::Min($secs, $e[1])) / [math]::Max(1, $totalExpect)))
        $allSecs = $all.Elapsed.TotalSeconds
        $failedSoFar = @($results | Where-Object { $_.Fail -gt 0 }).Count
        Write-Progress -Id 1 -Activity ("All Punch! checks  -  section $n of $($Sections.Count)  -  {0}:{1:00} elapsed  -  $failedSoFar section(s) failing" -f [math]::Floor($allSecs/60), [int]([math]::Floor($allSecs) % 60)) -Status "$overall%" -PercentComplete $overall -SecondsRemaining ([math]::Max(0, $totalExpect - $doneExpect - [math]::Min($secs, $e[1])))
        $shown = $stage; if ($shown.Length -gt 70) { $shown = $shown.Substring(0, 70) + "..." }
        $q = [int]$quiet.Elapsed.TotalSeconds
        $working = if ($q -ge 3) { "  (working, $q s since the last line)" } else { "" }
        Write-Progress -Id 2 -ParentId 1 -Activity ("$s  -  $pass passed, $fail failed  -  {0}:{1:00}  {2}" -f [math]::Floor($secs/60), [int]([math]::Floor($secs) % 60), $spin[$tick % 4]) -Status "$shown$working" -PercentComplete $pct
    }
    $proc.WaitForExit()
    $took = [int]$clock.Elapsed.TotalSeconds
    $last[$s] = @($lines, $took)
    $doneExpect += $e[1]
    $results += [pscustomobject]@{ Section = $s; Pass = $pass; Fail = $fail; Seconds = $took }
    Write-Host ("   ${s}: $pass passed, $fail failed, $took s") -ForegroundColor ($(if ($fail) { "Red" } else { "Green" }))
}
Write-Progress -Id 2 -Activity "done" -Completed
Write-Progress -Id 1 -Activity "done" -Completed
$last.Keys | ForEach-Object { "$_,$($last[$_][0]),$($last[$_][1])" } | Set-Content $memo
Pop-Location
Write-Host ""
Write-Host "==================== SUMMARY ====================" -ForegroundColor Cyan
foreach ($r in $results) { Write-Host ("{0,-18} {1,3} passed  {2,3} failed  {3,5} s" -f $r.Section, $r.Pass, $r.Fail, $r.Seconds) -ForegroundColor ($(if ($r.Fail) { "Red" } else { "Green" })) }
$bad = @($results | Where-Object { $_.Fail -gt 0 }).Count
$out = @(); foreach ($r in $results) { $out += "{0},{1},{2},{3}" -f $r.Section, $r.Pass, $r.Fail, $r.Seconds }
$out += $failed | ForEach-Object { "FAIL`t$_" }
$out += "DONE"
$out | Set-Content $resultFile
$t = [int]$all.Elapsed.TotalSeconds
Write-Host ("done in {0}:{1:00}  -  {2} of {3} sections green" -f [math]::Floor($t/60), ($t % 60), ($results.Count - $bad), $results.Count) -ForegroundColor ($(if ($bad) { "Red" } else { "Green" }))


