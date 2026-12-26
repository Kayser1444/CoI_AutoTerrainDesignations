# Dot-sourced by test-live.ps1 after validating the paused baseline and lab build.
function Assert-AccessControl([string]$action, [string]$expected) {
    $offset = (Get-Item $log).Length
    Send-Console "atd_access_review 1034 $action"
    $text = Wait-Log $offset '(?m) -> [^\r\n]+'
    if ($text -notmatch "(?m) -> ($expected)") { throw "Access $action expected $expected. Got $text" }
    $line = $Matches[1]
    Write-Host "Access $action $line"
    $observations["$phase-$action-$($observations.Count)"] = $line
    # Allow UI Toolkit to lay out the popup and finish its animation.
    Start-Sleep -Milliseconds 600
}
function Open-AccessMenu {
    Assert-AccessControl ui-inspect 'Inspector requested'
    Assert-AccessControl ui-expand 'open=False collapsed=False'
    Assert-AccessControl ui-gear 'Pointer click at .+'
}

$phase = 'baseline'
$observations.baselineLog = $log
$observations.baselineSession = $game.sessionId
$off = 'mode=Off reviewed=0 blocked=0 uncertain=0 alerts=0 muted=0'
$active = 'mode=Auto reviewed=[1-9]\d* blocked=0 uncertain=0 alerts=0 muted=0'
$alert = 'blocked=207 uncertain=0 alerts=1 muted=0'
$muted = 'blocked=207 uncertain=0 alerts=0 muted=207'
Assert-AccessControl status "Access 1034 $off"
Assert-AccessControl on 'Access 1034 mode=Auto'
Assert-AccessControl status "Access 1034 $active"
Assert-AccessControl exercise "Access 1034 $active"
$checks = Read-LogFrom $start
foreach ($proof in 'blocked=207 ready=46 mining=207 assigned=3',
    'checks uncertain=True stalled=True mute=True reload=True unmute=True progress=True') {
    if (!$checks.Contains($proof)) { throw "Missing access proof $proof in $log" }
}
Assert-AccessControl seed "Access 1034 $active"
if (!(Read-LogFrom $start).Contains('complete reachable=609 groups=0')) { throw 'Excavator starts failed' }
Assert-AccessControl ui-replay "Access 1034 .+$alert"
Assert-AccessControl off 'Access 1034 mode=Off'
Assert-AccessControl status 'Access 1034 mode=Off reviewed=\d+ blocked=0 uncertain=0 alerts=0 muted=0'
Assert-AccessControl on 'Access 1034 mode=Auto'
Assert-AccessControl status "Access 1034 $active"
Assert-AccessControl ui-replay "Access 1034 .+$alert"
Open-AccessMenu
Assert-AccessControl ui-state 'open=True collapsed=False mute=True restore=False'
Assert-AccessControl ui-mute 'Pointer click at .+'
Assert-AccessControl status "Access 1034 .+$muted"
$suffix = [guid]::NewGuid().ToString('N')
$name = "Muted-cluster-$suffix"
$path = Join-Path (Split-Path $save) "$name.save"
if (Test-Path -LiteralPath $path) { throw 'Access output already exists' }
Assert-AccessControl "ui-save-$suffix" "Requested $name"
$scan = Wait-Log $start ([regex]::Escape("Save removability: no ATD references found in world data of '$path'")) 120
if (!$scan.Contains("Game saved to '$path'") -or $scan -match '(?m)^E |Assertion failed' -or
    (Read-Game).sessionId -ne $game.sessionId) { throw "Access save failed. Inspect $log" }
$observations.save = $path
$observations.sha256 = (Get-FileHash -LiteralPath $path).Hash
$loaded = Restart-AccessGame $name
$log = $loaded.log
$base = $loaded.api
$segment = Wait-Log 0 'Game was initialized in' 360
$game = Read-Game
if (!$game.isPaused -or $game.tick -ne [long]$target.tick -or $game.gameId -ne $target.gameId -or
    $game.sessionId -eq $observations.baselineSession -or !$segment.Contains("Loading save file '$name'") -or
    $metadata -notmatch '"BuildTimestamp", "([^"]+)"' -or !$segment.Contains("dll: $($Matches[1])")) {
    throw "Wrong access reload in $log"
}
$phase = 'reload'
$start = 0
$observations.reloadLog = $log
Start-Sleep -Seconds 2
Assert-AccessControl status 'Access 1034 mode=Auto reviewed=[1-9]\d* blocked=0 uncertain=0 alerts=0 muted=207'
Assert-AccessControl ui-replay "Access 1034 .+$muted"
Open-AccessMenu
Assert-AccessControl ui-state 'open=True collapsed=False mute=False restore=True'
Assert-AccessControl ui-unmute 'Pointer click at .+'
Assert-AccessControl status "Access 1034 .+$alert"
if ((Get-FileHash -LiteralPath $path).Hash -ne $observations.sha256) { throw 'Access output changed' }
