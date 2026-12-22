#Requires -Version 7.0
# Discards the managed session's unsaved changes. Only for a disposable launch.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$SessionDirectory,
    [Parameter(Mandatory)][int]$TestProcessId,
    [ValidateSet('copper','sand','iron','uranium','buried','dirt','rock')][string]$Site='copper',
    [Parameter(Mandatory)][ValidateSet(8,40,64,96)][int]$Side,
    [Parameter(Mandatory)][ValidateRange(0,4)][int]$Quality,
    [Parameter(Mandatory)][ValidateRange(0,3)][int]$Mode
)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$root=(Resolve-Path "$PSScriptRoot/../..").Path
$controller="$root/../CoI_KaysersWorkspace/tools/coi-game.ps1"
$Site=$Site.ToLowerInvariant()
$worldId=if ($Site -eq 'copper') { 'ys' } else { 'nh' }
$target=Import-Csv "$root/tools/AccessV2FixtureRunner/worlds.csv" | Where-Object id -eq $worldId
$save=Join-Path "$env:APPDATA/Captain of Industry/Saves" $target.world "$($target.save).save"
function Confirm-Fixture {
    if ((Get-FileHash -LiteralPath $save).Hash -ne $target.sha256) { throw 'Fixture changed.' }
}
Confirm-Fixture
$status=& $controller -Action Status -SessionDirectory $SessionDirectory -ReadyTimeoutSeconds 10 | ConvertFrom-Json
if (!$status.ready -or $status.processId -ne $TestProcessId) { throw 'Wrong game.' }
$base=$status.api
$log=$status.log
$commands=Invoke-RestMethod "$base/commands?filter=GameConsoleCmd"
$routes=Invoke-RestMethod "$base/routes"
if (!(($commands | ConvertTo-Json -Depth 6) -match 'GameConsoleCmd') -or
    !(($routes | ConvertTo-Json -Depth 6) -match 'api/v1/game-info')) { throw 'Missing game routes.' }
function Send-Console([string]$command) {
    $request=@{type='GameConsoleCmd';args=@{command=$command}} | ConvertTo-Json -Depth 4
    $reply=Invoke-RestMethod "$base/command" -Method Post -ContentType application/json -Body $request -TimeoutSec 120
    if (!$reply.ok) { throw ($reply | ConvertTo-Json -Depth 5) }
}
function Read-From([long]$mark) {
    $f=[IO.File]::Open($log,'Open','Read','ReadWrite')
    try {
        $f.Position=$mark
        $reader=[IO.StreamReader]::new($f)
        try { $reader.ReadToEnd() } finally { $reader.Dispose() }
    } finally { $f.Dispose() }
}
function Wait-For([long]$mark,[string]$pattern) {
    $deadline=[datetime]::UtcNow.AddSeconds(240)
    do {
        Start-Sleep -Milliseconds 400
        $segment=Read-From $mark
        if ($segment -match $pattern) { return $segment }
    } while ([datetime]::UtcNow -lt $deadline)
    throw "Timeout waiting for $pattern in $log"
}
$before=$status.game
$last=((Read-From 0) -split 'Loading save file')[-1]
if (!$last.Contains("Session ID: $($before.sessionId)") -or $last -notmatch 'Game was initialized in') {
    throw 'Wait for full initialization.'
}
$mark=(Get-Item $log).Length
Send-Console ('ah_load_game "{0}.save" "{1}"' -f $target.save,$target.world)
$segment=Wait-For $mark 'Game was initialized in'
$game=Invoke-RestMethod "$base/api/v1/game-info"
if ($game.gameId -ne $target.gameId -or $game.sessionId -eq $before.sessionId -or !$game.isPaused -or
    $game.tick -ne [long]$target.tick -or !$segment.Contains("Session ID: $($game.sessionId)") -or
    !$segment.Contains("Loading save '$($target.save)' in world '$($target.world)'") -or $segment -notmatch 'Loaded game') {
    throw 'Expected a fresh paused test fixture.'
}
$metadata=Get-Content "$root/obj/ReplayLab/Debug/net48/AutoTerrainDesignations.AssemblyInfo.cs" -Raw
if ($metadata -notmatch '"BuildTimestamp", "([^"]+)"' -or
    $segment -notmatch ("\[ATD\] AutoTerrainDesignations v[^\r\n]+dll: " + [regex]::Escape($Matches[1]))) {
    throw 'Unexpected ATD build.'
}
Write-Host "$Site session $($game.sessionId) tick $($game.tick) log $log"
$mark=(Get-Item $log).Length
Send-Console "atd_recovery $Site $Side $Quality $Mode discard"
$result=Wait-For $mark 'Recovery (done|failed|refused)|Unknown command'
if (!$result.Contains("Recovery done $Site $Side $Quality $Mode")) { throw ($result | Select-Object -Last 1) }
$end=Invoke-RestMethod "$base/api/v1/game-info"
if ($end.tick -ne $game.tick -or !$end.isPaused -or $end.sessionId -ne $game.sessionId) { throw 'Simulation advanced.' }
Confirm-Fixture
$rows=@($result -split '\r?\n' | Where-Object { $_ -match 'RecoveryRow ' })
if (!$rows.Count) { throw "No measurements in $log." }
$rows
