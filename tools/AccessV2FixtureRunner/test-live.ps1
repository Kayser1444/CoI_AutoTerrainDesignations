#Requires -Version 7.0
# Run only against the game tracked by the workspace controller. -Load discards
# unsaved test changes. The terrain reads and the logistics tests require pause.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('nh','dt','ys','farm','plot','access')][string]$Fixture,
    [switch]$Load,
    [switch]$Capture,
    [switch]$Ramp,
    [switch]$PrepareRamp,
    [switch]$FinishRamp,
    [switch]$ExpandDuringFill,
    [switch]$PassThru,
    [string]$SessionDirectory,
    [string]$GameExe,
    [string]$Controller = "$PSScriptRoot/../../../CoI_KaysersWorkspace/tools/coi-game.ps1"
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ($ExpandDuringFill) { $FinishRamp = $true }
if ($PrepareRamp -and $FinishRamp) { throw 'Choose either a paused inspection or a completion check.' }
if ($FinishRamp -or $PrepareRamp) { $Ramp = $true }
if ($Ramp -and $Fixture -ne 'plot') { throw '-Ramp requires -Fixture plot.' }
if ($Capture -and $Fixture -in 'farm','plot','access') { throw 'No terrain capture for a simulation fixture.' }
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$target = (Import-Csv "$PSScriptRoot/worlds.csv" | Where-Object id -eq $Fixture)
$save = Join-Path "$env:APPDATA/Captain of Industry/Saves" $target.world "$($target.save).save"
if ((Get-FileHash -LiteralPath $save).Hash -ne $target.sha256) { throw 'Fixture save changed.' }
$session = @{}
if ($SessionDirectory) { $session.SessionDirectory = $SessionDirectory }
if ($GameExe) { $session.GameExe = $GameExe }
$status = & $Controller -Action Status -ReadyTimeoutSeconds 10 @session | ConvertFrom-Json
if (!$status.ready) { throw 'Start a managed test game with the Debug Replay Lab DLL first.' }
$log = $status.log
$base = $status.api
function Read-Game { Invoke-RestMethod "$base/api/v1/game-info" -TimeoutSec 8 }
function Send-Command($type, $parameters) {
    $payload = @{type=$type; args=$parameters} | ConvertTo-Json -Depth 4
    $reply = Invoke-RestMethod "$base/command" -Method Post -ContentType application/json -Body $payload -TimeoutSec 15
    if (!$reply.ok) { throw ($reply | ConvertTo-Json -Compress) }
}
function Send-Console($cmd) { Send-Command GameConsoleCmd @{command=$cmd} }
function Read-LogFrom([long]$offset) {
    $stream = [IO.File]::Open($log,'Open','Read','ReadWrite')
    try {
        $stream.Position = $offset
        $reader = [IO.StreamReader]::new($stream)
        try { $reader.ReadToEnd() } finally { $reader.Dispose() }
    } finally { $stream.Dispose() }
}
function Wait-Log([long]$offset, $pattern, [int]$seconds=55) {
    $until = [datetime]::UtcNow.AddSeconds($seconds)
    do {
        Start-Sleep -Milliseconds 300
        $text = Read-LogFrom $offset
        if ($text -match $pattern) { return $text }
    } while ([datetime]::UtcNow -lt $until)
    throw "Timeout waiting for $pattern. See $log"
}
function Restart-AccessGame([string]$name) {
    # Restart waits for the old PID to disappear from Windows process listings.
    # Only the last JSON response describes the newly loaded game.
    $started = & $Controller -Action Restart @session -LoadSave "$($target.world)/$name" -ReadyTimeoutSeconds 360 |
        Select-Object -Last 1 | ConvertFrom-Json
    if (!$started.ready) { throw "Access fixture did not load: $name" }
    return $started
}
$before = Read-Game
$segment = ((Read-LogFrom 0) -split 'Loading save file')[-1]
if ($segment -notmatch 'Game was initialized in' -or !$segment.Contains("Session ID: $($before.sessionId)")) {
    throw 'Wait for full initialization.'
}
if ($Load -and $Fixture -eq 'access') {
    # This fixture has a different mod set. Start it in its own process.
    $started = Restart-AccessGame $target.save
    $log = $started.log
    $base = $started.api
    $segment = Wait-Log 0 'Game was initialized in' 360
} elseif ($Load) {
    $mark = (Get-Item $log).Length
    Send-Console ('ah_load_game "{0}.save" "{1}"' -f $target.save,$target.world)
    $segment = Wait-Log $mark 'Game was initialized in' 360
    if (!$segment.Contains("Loading save '$($target.save)' in world '$($target.world)'")) { throw 'Wrong save.' }
}
$game = Read-Game
if (($Load -and $before.sessionId -eq $game.sessionId) -or $game.gameId -ne $target.gameId -or
    !$segment.Contains("Session ID: $($game.sessionId)") -or !$segment.Contains("'$($target.save)'") -or
    $segment -notmatch 'Loaded game' -or !$game.isPaused -or $game.tick -ne [long]$target.tick) {
    throw "Expected a fresh paused $Fixture fixture at tick $($target.tick). Use -Load on a disposable session."
}
$metadata = Get-Content "$root/obj/ReplayLab/Debug/net48/AutoTerrainDesignations.AssemblyInfo.cs" -Raw
if ($metadata -notmatch '"BuildTimestamp", "([^"]+)"' -or !$segment.Contains("[ATD] AutoTerrainDesignations v") -or
    $segment -notmatch ("\[ATD\] AutoTerrainDesignations v[^\r\n]+dll: " + [regex]::Escape($Matches[1]))) {
    throw 'Loaded ATD does not match the Debug Replay Lab build timestamp.'
}
Write-Host "Verified $($target.world) tick $($game.tick) session $($game.sessionId)"
$observations = [ordered]@{}
$reviews = @()
$start = (Get-Item $log).Length
Send-Console 'atd_diagnostic_level debug'
$null = Wait-Log $start 'Diagnostic level set for this session: active=Debug'
function Invoke-Probe($action, $id, $coords='') {
    Invoke-RegressionCommand "atd_regression $action $id$coords" $id
}
function Invoke-RegressionCommand($command, $id) {
    $offset = (Get-Item $log).Length
    Send-Console $command
    $pattern = "(?m)\[ATD Regression\] $id (OK|FAIL) (.+)"
    $result = Wait-Log $offset $pattern
    if ($result -notmatch $pattern -or $Matches[1] -ne 'OK') { throw $result }
    $line = $Matches[2].Trim()
    $observations[$id] = $line
    Write-Host "$id $line"
    return $line
}
function Advance-Game([int]$ticks, [int]$speed=12) {
    $current = Read-Game
    if (!$current.isPaused -or $current.sessionId -ne $game.sessionId) { throw 'Expected same paused session.' }
    $end = [datetime]::UtcNow.AddSeconds(360)
    try {
        Send-Command GameSpeedChangeCmd @{newSpeedMultiplier=$speed}
        Send-Command SetSimPauseStateCmd @{isPaused=$false}
        do {
            Start-Sleep -Milliseconds 500
            $now = Read-Game
            if ($now.sessionId -ne $game.sessionId -or [datetime]::UtcNow -gt $end) {
                throw 'Session changed or simulation timed out.'
            }
        } while ($now.tick -lt $current.tick + $ticks)
    } finally {
        if ((Read-Game).sessionId -eq $game.sessionId) {
            Send-Command SetSimPauseStateCmd @{isPaused=$true}
            Send-Command GameSpeedChangeCmd @{newSpeedMultiplier=$game.speed}
        }
    }
}
function Read-Farm {
    $offset = (Get-Item $log).Length
    Send-Console 'atd_farmland_intent_status'
    Send-Console 'atd_farmland_tower_status'
    $tower = if ($Fixture -eq 'plot') { '2001' } else { '335509' }
    $statusText = Wait-Log $offset "Tower ${tower}: enabled=True, intent=\d+, work=.+dump=\[.+\]"
    $cells = [regex]::Matches($statusText,'\d+,\d+ z=-?\d+: Ready \(towers [^\)]+\)') |
        ForEach-Object Value | Sort-Object -Unique
    $outside = [regex]::Matches($statusText,'\d+,\d+ z=-?\d+: Waiting for mine tower coverage') |
        ForEach-Object Value | Sort-Object -Unique
    [pscustomobject]@{text=$statusText; ready=@($cells).Count; outside=@($outside).Count}
}
if ($Fixture -eq 'access') {
    . "$PSScriptRoot/test-access-warning.ps1"
} elseif ($Fixture -in 'farm','plot') {
    $initial = Read-Farm
    $small = $Fixture -eq 'plot'
    $covered = if ($small) { 4 } else { 88 }
    $outside = if ($small) { 0 } else { 39 }
    $towers = if ($small) { 2001 } else { 2001,335509 }
    if ($initial.text -notmatch "Tower 2001: enabled=True, intent=$covered, work=\[.*Prepare=[1-9]") {
        throw 'Missing preparation work.'
    }
    if ($small) {
        if (!$segment.Contains('Adopted 1 matching access ramp designations.')) { throw 'Saved ramp missing.' }
        Send-Console 'atd_idle_dumping_test_policy 2001 HelpDumping'
        $null = Wait-Log $start 'Tower 2001 idle-truck policy is HelpDumping'
        if ($Ramp) {
            Send-Console 'atd_farmland_intent_clear 392 1340 396 1344'
            if ($ExpandDuringFill) { Advance-Game 30 1 } else { Advance-Game 30 }
            if ((Read-Farm).text -notmatch 'intent=0, work=\[\]') { throw 'Original work survived clear.' }
            if ($ExpandDuringFill) {
                Send-Console 'atd_farmland_intent_paint 392 1340 396 1344 2'
                Advance-Game 410 5
                if ((Read-Farm).text -notmatch 'intent=4, work=\[Fill=4\], shared=\[\], soilOnly=True') {
                    throw 'Expected the original plot to enter filling before expanding it.'
                }
            }
            $paint = (Get-Item $log).Length
            Send-Console 'atd_farmland_intent_paint 388 1336 400 1348 -3'
            if ($PrepareRamp) {
                $null = Wait-Log $paint 'Queued farmland intent paint\.'
                $inspection = Read-Game
                if (!$inspection.isPaused -or $inspection.sessionId -ne $game.sessionId) {
                    throw 'Inspection requires the same paused session.'
                }
                Write-Host "Paused before excavation at tick $($inspection.tick). Resume to watch tower 2001 at (388,1336) to (400,1348)."
                return
            }
            Advance-Game 700
            $pending = Read-Farm
            $route = Read-LogFrom $paint
            if ($route -notmatch 'owner=farmland-intent/farm-prep/tower:2001' -or
                $route -notmatch '\[ATD Access Plan\].*valid=True .*designations=[1-9]' -or
                $route -notmatch 'state=AccessProvided' -or
                $pending.text -notmatch 'Accessway terrain work is pending at [1-9]') {
                throw 'Expected new access work on the deep plot.'
            }
            if ($pending.text -notmatch 'Waiting for ramp excavation' -or
                $pending.text -notmatch 'Tower 2001: enabled=True, intent=16, work=\[\], shared=\[\], soilOnly=False') {
                throw 'Expected the ramp cut to proceed before releasing the deep plot to the excavator.'
            }
            Write-Host 'Fresh farm access plan placed, plot waiting for ramp excavation.'
            $observations.access = 'AccessProvided'
            $observations.rampFirst = $true
            if ($FinishRamp) {
                $covered = 16
                Advance-Game 45000 20
            }
        } else {
            Advance-Game 2500
        }
    } else {
        Advance-Game 11000
    }
    if (!$Ramp -or $FinishRamp) {
        $final = Read-Farm
        # Only the new plot may satisfy its rim and dump-rule expectations.
        $events = if ($FinishRamp) { Read-LogFrom $paint } else { Read-LogFrom $start }
        if ($final.ready -ne $covered -or $final.outside -ne $outside -or $final.text -match 'Farmland (rim|shoulders):' -or
            $events -notmatch 'Placed [1-9]\d* rim dumping designation') {
            Send-Console 'atd_get_assigned_vehicles'
            Send-Console 'atd_idle_dumping_status 2001'
            if ($FinishRamp) {
                Send-Console 'atd_regression fleet 2001'
                $pendingCells = [regex]::Matches($final.text,'(\d+,\d+) z=-3: (Preparing|Leveling|Filling|Waiting for final leveling)') |
                    ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique
                foreach ($cell in $pendingCells) {
                    Send-Console "atd_farmland_shoulder_measure $($cell.Replace(',',' ')) -3"
                }
            }
            throw "Expected rim work, $covered ready and $outside uncovered. Found $($final.ready) ready and $($final.outside) uncovered. See $log"
        }
        if ($small -and !$Ramp) {
            # Priority registration can pass even when the mine-truck job hook is missing.
            $trips = [regex]::Matches($events, '\[ATD Dumping\] Idle truck \d+ helping tower 2001:').Count
            if (!$trips) { throw "No Help Dumping job was assigned to a truck at tower 2001. See $log" }
            $observations.helpDumpingJobs = $trips
        }
        if ($FinishRamp) {
            # Re-read each requested origin from the terrain, independently
            # of the last published status and the total ready count.
            foreach ($x in 388,392,396,400) {
                foreach ($y in 1336,1340,1344,1348) {
                    $mark = (Get-Item $log).Length
                    Send-Console "atd_farmland_shoulder_measure $x $y -3"
                    $prefix = [regex]::Escape("Farmland ($x, $y) target=-3 ")
                    $cell = Wait-Log $mark "$prefix.*pendingShoulders="
                    if ($cell -notmatch "${prefix}soilState=Done .*dumpFulfilled=True pendingShoulders=\[\]") {
                        throw "Deep plot at $x,$y failed the final terrain check. See $log"
                    }
                }
            }
        }
        foreach ($tower in $towers) {
            if (!$events.Contains("Applied soil-only dump rules to tower $tower;") -or
                !$events.Contains("Restored dump rules for tower $tower;") -or
                $final.text -notmatch "Tower $tower.+work=\[\], shared=\[\], soilOnly=False, dump=\[Product_Dirt,Product_Rock,Product_Slag,Product_Waste\]") {
                throw "Tower $tower did not finish and restore its dump rules."
            }
        }
        Write-Host "$covered covered cells ready, rim finished, tower rules restored."
        $observations.ready = $final.ready
        $observations.outside = $final.outside
    }
} elseif ($Capture) {
    $rows = Import-Csv "$PSScriptRoot/terrain.csv" | Where-Object id -like "$Fixture-*"
    foreach ($row in $rows) {
        $file = "$root/artifacts/regression/$($row.id).terrain.gz"
        if (Test-Path -LiteralPath $file) {
            $ref = Import-Csv "$PSScriptRoot/terrain-expected.csv" | Where-Object id -eq $row.id
            if ((Get-FileHash $file).Hash -ne $ref.sha256) { throw "Unexpected existing input $file" }
            Write-Host "Verified existing $($row.id)"
            continue
        }
        $null = Invoke-Probe capture $row.id " $($row.x) $($row.y)"
        $actual = (Get-FileHash $file).Hash
        $ref = Import-Csv "$PSScriptRoot/terrain-expected.csv" | Where-Object id -eq $row.id
        if ($actual -ne $ref.sha256) { throw "REVIEW new input $file SHA256 $actual" }
    }
} else {
    $expected = Import-Csv "$PSScriptRoot/terrain-expected.csv"
    $recipes = Import-Csv "$PSScriptRoot/terrain.csv"
    foreach ($id in $target.smoke.Split(' ')) {
        $ref = $expected | Where-Object id -eq $id
        $recipe = $recipes | Where-Object id -eq $id
        $line = Invoke-Probe run $id
        $goal = "$($recipe.goalX),$($recipe.goalY)"
        if ($line -notmatch '^mine=(\d+) cut=(\d+) work=(\d+) ramps=(\d+) cost=([\d.]+) goal=(\d+,\d+)$' -or
            $Matches[6] -ne $goal -or
            [int]$Matches[1] -lt [int]$ref.minMine -or [int]$Matches[2] -lt [int]$ref.minCut -or
            [int]$Matches[4] -lt [int]$ref.minRamps) { throw "Invalid live route $id" }
        $reference = "mine=$($ref.mine) cut=$($ref.cut) work=$($ref.work) ramps=$($ref.ramps) cost=$($ref.cost) goal=$goal"
        if ($line -ne $reference) {
            $delta = "$id expected [$reference] observed [$line]"
            $reviews += $delta
            Write-Warning "REVIEW $delta"
        }
    }
    if ($Fixture -in 'nh','ys') { $null = Invoke-Probe dump "$Fixture-demand" }
    if ($Fixture -eq 'ys') { $null = Invoke-Probe sorter 'ys-routes' }
    if ($Fixture -eq 'nh') {
        $null = Invoke-RegressionCommand 'atd_settings_reset_test' 'settings-reset'
        # The book uses a temporary library and requires an empty clipboard.
        foreach ($command in 'book_fixture','selection_fixture','toolbar_fixture','clipboard_fixture','cut_fixture','paste_roundtrip','drag_fixture','paste_fixture') {
            $id = 'terrain-' + ($command.Replace('_fixture','').Replace('_','-'))
            $observations[$id] = Invoke-RegressionCommand "atd_terrain_$command" $id
        }
        $null = Invoke-RegressionCommand 'atd_farmland_placement_test' 'farmland-placement'
    }
}
$endGame = Read-Game
if (!$endGame.isPaused -or $endGame.sessionId -ne $game.sessionId -or
    (Read-LogFrom $start) -match '(?m)^E |Truck\.tryGetJob|Assertion failed') {
    throw "Session changed, resumed or logged an error. Inspect $log"
}
$outcome = if ($reviews.Count) { 'REVIEW' } else { 'PASS' }
Write-Host "$outcome $Fixture at tick $($endGame.tick) in $log"
if ($PassThru) {
    [pscustomobject]@{
        fixture=$Fixture; status=$outcome; session=$game.sessionId
        startTick=$game.tick; endTick=$endGame.tick; observations=$observations; reviews=$reviews
    }
}
