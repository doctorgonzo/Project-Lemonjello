# A release (designer 2026-12-18): pushing a tag named release-... builds the friend build, publishes it as the
# update, and restarts the live server once nobody is on it, so the game and the server are never out of step.
#
# Started by the pre-push hook in .githooks when such a tag is pushed, or by double-clicking "Release.cmd" (which
# makes the tag and pushes it). Ordinary pushes do nothing.
#
# The build is made from the files on disk, so the tag has to be the commit that is checked out, with nothing
# uncommitted (ProjectSettings.asset aside: Unity always touches it). With the Unity editor open on the project the
# build runs inside it (not in play mode); with it closed, Unity is started without a window for the build.
param(
    [Parameter(Mandatory = $true)][string]$Tag,
    [string]$ServerUrl = 'https://moonbutter.cc',
    [switch]$DryRun,   # checks everything and says what it would do; builds and restarts nothing
    [switch]$Spawn,    # reopen in a window of its own and return at once (the git hook uses this)
    [switch]$NoPause
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$project = Join-Path $repo 'Coachbots'
$status = 'http://localhost:5280/admin/status'

if ($Spawn) {
    $list = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`"", '-Tag', $Tag, '-ServerUrl', $ServerUrl)
    if ($DryRun) { $list += '-DryRun' }
    if ($NoPause) { $list += '-NoPause' }
    Start-Process -FilePath 'powershell.exe' -ArgumentList $list
    exit 0
}

$Host.UI.RawUI.WindowTitle = "Coachbots release $Tag"
$steps = 4
function Step($n, $text) {
    Write-Host ''
    Write-Host ("[{0}/{1}] {2}" -f $n, $steps, $text) -ForegroundColor Cyan
    Write-Progress -Activity "Coachbots release $Tag" -Status $text -PercentComplete ([int](100 * ($n - 1) / $steps))
}
function Done($code, $text, $colour) {
    Write-Progress -Activity "Coachbots release $Tag" -Completed
    Write-Host ''
    Write-Host $text -ForegroundColor $colour
    if (-not $NoPause) { Read-Host 'Press Enter to close' | Out-Null }
    exit $code
}
function Stop-Release($text) { Done 1 "RELEASE STOPPED: $text" 'Red' }
# (Continue: under 'Stop', Windows PowerShell turns a program's harmless stderr line into an exception.)
function RepoGit { $ErrorActionPreference = 'Continue'; & git.exe -C $repo @args 2>$null }

try {
    # ---------------------------------------------------------------- 1: is this tag what is on disk?
    Step 1 'Checking the tag against the files on disk'
    if ($Tag -notmatch '^release-[A-Za-z0-9._-]+$') { Stop-Release "'$Tag' is not a release tag (release-something)." }
    $tagCommit = RepoGit rev-parse --verify --quiet "refs/tags/$Tag^{commit}"
    if (-not $tagCommit) { Stop-Release "there is no tag $Tag here." }
    $head = RepoGit rev-parse HEAD
    if ($tagCommit -ne $head) { Stop-Release "tag $Tag is commit $($tagCommit.Substring(0,7)) but $($head.Substring(0,7)) is checked out. The build is made from the files on disk: check out the tagged commit, or tag this one." }
    $dirty = @(RepoGit status --porcelain | Where-Object { $_ -and $_ -notmatch 'ProjectSettings/ProjectSettings\.asset$' })
    if ($dirty.Count -gt 0) { Stop-Release "there are $($dirty.Count) uncommitted change(s), which would go into the build but not the tag:`n  $($dirty -join "`n  ")" }
    # The hook runs just before git sends the tag: give the push a moment, and don't release a tag that never arrived.
    $onRemote = $false
    for ($i = 0; $i -lt $(if ($DryRun) { 1 } else { 12 }) -and -not $onRemote; $i++) {
        if (RepoGit ls-remote --tags origin "refs/tags/$Tag") { $onRemote = $true } else { Start-Sleep -Seconds 5 }
    }
    if (-not $onRemote -and $DryRun) { Write-Host "  DRY RUN: $Tag is not on GitHub; a real release would stop here." -ForegroundColor Yellow; $onRemote = $true }
    if (-not $onRemote) { Stop-Release "tag $Tag did not reach GitHub (the push failed?). Nothing was built." }
    Write-Host "  $Tag is commit $($head.Substring(0,7)), checked out, clean, and on GitHub."

    $latestFile = Join-Path $PSScriptRoot 'Server\data\updates\latest.json'
    $before = if (Test-Path $latestFile) { (Get-Content $latestFile -Raw | ConvertFrom-Json).version } else { 0 }

    # ---------------------------------------------------------------- 2: build and publish
    $ErrorActionPreference = 'Continue'
    $editor = @(& unity status --project-path $project 2>$null | Where-Object { $_ -match [regex]::Escape($project) })
    $where = if ($editor.Count -gt 0) { 'in the open Unity editor' } else { 'with Unity started in the background (the editor is closed)' }
    Step 2 "Building the friend build $where. A few minutes"
    if ($editor.Count -gt 0) {
        # The code goes in a file: Windows PowerShell drops the double quotes from a program's arguments.
        # A dry run makes the same call with an address that is refused before anything is built.
        $address = if ($DryRun) { 'dry run' } else { $ServerUrl }
        $file = Join-Path $env:TEMP "coachbots-release-$PID.cs"
        [IO.File]::WriteAllText($file, "return Coachbots.BuildTools.FriendBuild.ReleaseBuild(`"$address`");")
        $answer = (& unity command --result-only --project-path $project --timeout 1800 script.eval --file $file --timeout 1800 2>&1 | Out-String).Trim().Trim('"')
        Remove-Item $file -ErrorAction SilentlyContinue
        if ($DryRun) {
            if ($answer -notmatch '^failed: not a server address') { Stop-Release "Unity did not take the build call. It said: $answer" }
            Write-Host '  DRY RUN: Unity takes the build call. Not building.' -ForegroundColor Yellow
        }
        elseif ($answer -notmatch '^ok \d+$') { Stop-Release "the build did not finish. Unity said: $answer" }
        else { Write-Host "  Unity: $answer" }
    } elseif ($DryRun) {
        Write-Host '  DRY RUN: not building.' -ForegroundColor Yellow
    } else {
        $version = ((Get-Content (Join-Path $project 'ProjectSettings\ProjectVersion.txt') | Where-Object { $_ -match '^m_EditorVersion:' }) -replace '^m_EditorVersion:\s*', '').Trim()
        $unity = "C:\Program Files\Unity\Hub\Editor\$version\Editor\Unity.exe"
        if (-not (Test-Path $unity)) { Stop-Release "Unity $version was not found at $unity." }
        $log = Join-Path $project 'Logs\release-build.log'
        $p = Start-Process -FilePath $unity -Wait -PassThru -ArgumentList '-batchmode', '-quit', '-projectPath', "`"$project`"", '-executeMethod', 'Coachbots.BuildTools.FriendBuild.BuildFromCommandLine', '-serverUrl', $ServerUrl, '-logFile', "`"$log`""
        if ($p.ExitCode -ne 0) { Stop-Release "the build failed (exit code $($p.ExitCode)). The log is $log" }
    }

    $ErrorActionPreference = 'Stop'

    # ---------------------------------------------------------------- 3: did it publish?
    Step 3 'Checking the update was published'
    $after = if (Test-Path $latestFile) { (Get-Content $latestFile -Raw | ConvertFrom-Json).version } else { 0 }
    if ($DryRun) { Write-Host "  DRY RUN: the published version is still $before." -ForegroundColor Yellow }
    elseif ($after -le $before) { Stop-Release "the build ran but no new update was published (still $before)." }
    else { Write-Host "  Published version $after (was $before)." }

    # ---------------------------------------------------------------- 4: the server, on the same code
    Step 4 'Restarting the live server on this code, once nobody is on it'
    $live = $null
    try { $live = Invoke-RestMethod -Uri $status -TimeoutSec 3 } catch { }
    if (-not $live) {
        Done 0 "RELEASED $Tag as version $after. The live server is NOT running, so nobody can get it yet: start it with 'Start Server.cmd'." 'Yellow'
    }
    if ($DryRun) { Done 0 "DRY RUN finished: $Tag would be built, published and the server restarted ($($live.connections) connection(s), $($live.rooms) room(s) on it now)." 'Green' }
    $waited = 0
    while ($live.connections -gt 0 -or $live.rooms -gt 0) {
        if ($waited -ge 1800) {
            Done 0 "PUBLISHED version $after, but people are still playing after 30 minutes, so the server was NOT restarted. It is running the old code: use 'Restart Server.cmd' when they are done." 'Yellow'
        }
        Write-Host "  $($live.connections) connection(s), $($live.rooms) room(s). Waiting for them to finish... ($([int]($waited / 60)) of 30 min)"
        Start-Sleep -Seconds 30; $waited += 30
        try { $live = Invoke-RestMethod -Uri $status -TimeoutSec 3 } catch { Stop-Release 'the server stopped answering while waiting.' }
    }
    & (Join-Path $PSScriptRoot 'Server\stop-live.ps1') -Restart -NoPause
    $up = $null
    for ($i = 0; $i -lt 60 -and -not $up; $i++) {
        Start-Sleep -Seconds 3
        try { $up = Invoke-RestMethod -Uri $status -TimeoutSec 3 } catch { }
    }
    if (-not $up) { Stop-Release "published version $after, but the server has not come back after 3 minutes. Look at its window." }
    $served = $null
    try { $served = Invoke-RestMethod -Uri 'http://localhost:5280/update/latest' -TimeoutSec 5 } catch { }
    if (-not $served -or $served.version -ne $after) { Stop-Release "the server is back (protocol $($up.protocol)) but is not offering version $after. Its window says why." }
    Done 0 "RELEASED ${Tag}: version $after is live, and the server is back on the same code (protocol $($up.protocol))." 'Green'
}
catch { Stop-Release $_.Exception.Message }
