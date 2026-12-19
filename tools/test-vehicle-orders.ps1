# Run after Debug builds of ATD and AFD. No game process or player save is used.
param(
    [string]$Managed = 'C:\Program Files (x86)\Steam\steamapps\common\Captain of Industry\Captain of Industry_Data\Managed',
    [ValidateSet('write','both','ATD','AFD','neither')][string]$Mode = 'write',
    [string]$Blob
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
foreach ($file in 'Mafi.dll','Mafi.Core.dll','UnityEngine.CoreModule.dll','UnityEngine.UIElementsModule.dll','Mafi.Unity.dll') {
    [void][Reflection.Assembly]::LoadFrom((Join-Path $Managed $file))
}
$depot = [Mafi.Core.EntityId]::new(1)
$truck = [Mafi.Core.Entities.Dynamic.DynamicEntityProto+ID]::new('Truck')
$flags = [Reflection.BindingFlags]'NonPublic,Instance'
$keys = @('ATD','AFD')
$names = @{ ATD='AutoTerrainDesignations'; AFD='AutoForestryDesignations' }
$targets = @{ ATD=42; AFD=43 }
$registries = @{}
$stores = @{}
$configs = @{}
function New-TruckOrder([int]$count = 1) {
    return [Mafi.Core.Vehicles.Commands.AddVehicleToBuildQueueCmd]::new($truck,$depot,$count)
}
function Assert-Order($condition, [string]$message) {
    if (!$condition) { throw "$Mode - $message" }
}
function Invoke-Order($registry,$command,[int]$successes) {
    $previous = $null
    $registry::BeginBuildCommand($command,[ref]$previous)
    try {
        for ($i=0; $i -lt $successes; $i++) {
            $registry::OnVehicleAddedToQueue($depot,$truck)
        }
    } finally {
        $registry::EndBuildCommand($command,$previous)
    }
}
function Assert-Targets($registry,[int[]]$expected) {
    $slots = [Mafi.Collections.Lyst[Mafi.Core.EntityId]]::new()
    $registry::CopyBuildQueueTowerIds($depot,100,$slots)
    $actual = @($slots | ForEach-Object { if ($_.IsValid) { $_.Value } else { 0 } })
    Assert-Order (($actual -join ',') -eq ($expected -join ',')) "$registry expected $expected, got $actual"
    foreach ($target in $expected) {
        $id = [Mafi.Core.EntityId]::Invalid
        $assigned = $registry::TryDequeueCompleted($depot,$truck,[ref]$id)
        Assert-Order ($assigned -eq ($target -gt 0) -and (!$assigned -or $id.Value -eq $target)) "completion for $target"
    }
}

if ($Mode -eq 'write') {
    # Only the scheduler's command queues and dispatch event are needed for scheduling.
    $scheduler = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject([Mafi.Core.Input.InputScheduler])
    foreach ($field in 'm_mainCommands','m_simCommands','m_commandsToProcess') {
        $scheduler.GetType().GetField($field,$flags).SetValue($scheduler,[Mafi.Collections.Lyst[Mafi.Core.Input.IInputCommand]]::new())
    }
    $scheduler.GetType().GetField('m_onCommandScheduled',$flags).SetValue($scheduler,
        [Mafi.Event[Mafi.Core.Input.IInputCommand]]::new([Mafi.ThreadType]::Any))
} else {
    # Read the vanilla scheduler and both config blobs before loading any mod DLL.
    $reader = [Mafi.Serialization.BlobReader]::new([Convert]::FromBase64String($Blob),361)
    $scheduler = [Mafi.Core.Input.InputScheduler]::Deserialize($reader)
    foreach ($key in $keys) { $configs[$key] = [Mafi.Core.Mods.ModJsonConfig]::Deserialize($reader) }
    $reader.FinalizeLoading([Mafi.Option[Mafi.DependencyResolver]]::None)
}
$main = $scheduler.GetType().GetField('m_mainCommands',$flags).GetValue($scheduler)
foreach ($key in $keys) {
    if ($Mode -notin 'write','both',$key) { continue }
    $name = $names[$key]
    $dir = Join-Path $PSScriptRoot "../../$name"
    $assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path "$dir/$name.dll").Path)
    $registries[$key] = $assembly.GetType("$name.PendingVehicleAllocations",$true)
    $config = $null
    $errorText = ''
    if (![Mafi.Core.Mods.ModJsonConfig]::TryLoadFromFile("$dir/config.json",$name,[ref]$config,[ref]$errorText)) {
        throw $errorText
    }
    if ($Mode -ne 'write') { $config.MergeSavedValues($configs[$key].GetSavedValues()) }
    $configs[$key] = $config
    $stores[$key] = $assembly.GetType('CoI.AutoHelpers.Persistence.ModStateJsonStores')::CreateDefault(
        $config,($key.ToLowerInvariant() + 'PendingVehicleAllocations'))
}

if ($Mode -eq 'write') {
    foreach ($key in $keys) {
        $r = $registries[$key]
        $tower = [Mafi.Core.EntityId]::new($targets[$key])
        $store = $stores[$key]
        $batch = New-TruckOrder 3
        $r::Schedule($scheduler,$batch,$tower)
        $r::OnVehicleAddedToQueue($depot,$truck) # Repeat production outside command processing.
        Invoke-Order $r (New-TruckOrder 3) 3
        Assert-Order ($r::GetQueuedCountForTower($tower,$truck) -eq 3) 'unrelated additions consumed a batch'
        Invoke-Order $r $batch 1
        Assert-Order ($r::GetQueuedCountForTower($tower,$truck) -eq 1) 'partial failure left pending units'
        Assert-Targets $r @(0,0,0,0,$tower.Value)
        $failed = New-TruckOrder
        $r::Schedule($scheduler,$failed,$tower)
        Invoke-Order $r $failed 0
        Assert-Order ($r::GetQueuedCountForTower($tower,$truck) -eq 0) 'early rejection leaked a ticket'
        $outer = New-TruckOrder 2
        $r::Schedule($scheduler,$outer,$tower)
        $previous = $null
        $r::BeginBuildCommand($outer,[ref]$previous)
        Invoke-Order $r (New-TruckOrder) 1
        $r::OnVehicleAddedToQueue($depot,$truck)
        $r::EndBuildCommand($outer,$previous)
        Assert-Targets $r @(0,$tower.Value)
        $main.Clear()

        # A stale saved position must never fall back to another identical command.
        $stale = New-TruckOrder
        $r::Schedule($scheduler,$stale,$tower)
        $r::SaveToJsonStore($store,$scheduler)
        $main.Clear()
        [void]$scheduler.ScheduleInputCmd((New-TruckOrder 2))
        [void]$scheduler.ScheduleInputCmd((New-TruckOrder))
        $r::LoadFromJsonStore($store,$scheduler)
        Assert-Order ($r::GetQueuedCountForTower($tower,$truck) -eq 0) 'mismatched command slot'
        $main.Clear()

        # A pending tower order cannot survive removal of its tower or depot.
        foreach ($kind in 'tower','depot') {
            $removed = New-TruckOrder
            $r::Schedule($scheduler,$removed,$tower)
            if ($kind -eq 'tower') { $r::OnTowerDestroyed($tower) }
            else { $r::OnDepotDestroyed($depot) }
            Invoke-Order $r $removed 1
            Assert-Targets $r @(0)
            $main.Clear()
        }

        $legacy = '{"schemaVersion":1,"queues":[{"depotId":1,"items":[{"protoId":"Truck","towerId":9}]}],"tickets":[{"depotId":1,"protoId":"Truck","towerId":9}]}'
        [void]$store.SaveJson($legacy)
        $r::LoadFromJsonStore($store,$scheduler)
        Invoke-Order $r (New-TruckOrder) 1
        Assert-Targets $r @(9,0)
        $r::ClearAll()
    }
    # Each registry has one free and one assigned slot. Leave three identical commands pending.
    $manual = New-TruckOrder 2
    [void]$scheduler.ScheduleInputCmd($manual)
    foreach ($key in $keys) {
        $r = $registries[$key]
        $r::OnVehicleAddedToQueue($depot,$truck)
        $queued = New-TruckOrder
        $tower = [Mafi.Core.EntityId]::new($targets[$key])
        $r::Schedule($scheduler,$queued,$tower)
        Invoke-Order $r $queued 1
        $main.RemoveAt($main.Count-1)
        $r::Schedule($scheduler,(New-TruckOrder 2),$tower)
        if ($key -eq 'AFD') {
            Assert-Order ($r::CancelPendingTickets($tower,$truck,1) -eq 1) 'partial cancellation'
        }
    }
    $stream = [IO.MemoryStream]::new()
    $writer = [Mafi.Serialization.BlobWriter]::new($stream)
    [Mafi.Core.Input.InputScheduler]::Serialize($scheduler,$writer)
    foreach ($key in $keys) {
        $r = $registries[$key]
        $r::SaveToJsonStore($stores[$key],$scheduler)
        [Mafi.Core.Mods.ModJsonConfig]::Serialize($configs[$key],$writer)
    }
    $writer.FinalizeSerialization()
    $writer.Dispose()
    $encoded = [Convert]::ToBase64String($stream.ToArray())
    foreach ($variant in 'both','ATD','AFD','neither') {
        & pwsh -NoProfile -File $PSCommandPath -Managed $Managed -Mode $variant -Blob $encoded
        if ($LASTEXITCODE) { throw "Failed reload with $variant" }
    }
    Write-Output 'PASS command identity, rejection, partial failure, nested dispatch, cancellation, destruction, mismatched slot and V1 migration'
} else {
    Assert-Order ($main.Count -eq 3) 'vanilla command queue length'
    foreach ($cmd in $main) {
        Assert-Order ($cmd.GetType() -eq [Mafi.Core.Vehicles.Commands.AddVehicleToBuildQueueCmd] -and $cmd.Count -eq 2) 'non-vanilla command'
    }
    foreach ($key in $keys) {
        $r = $registries[$key]
        if (!$r) {
            $loaded = [AppDomain]::CurrentDomain.GetAssemblies().GetName().Name
            Assert-Order ($names[$key] -notin $loaded) "removed $key was loaded"
            continue
        }
        $r::LoadFromJsonStore($stores[$key],$scheduler)
        foreach ($cmd in $main) { Invoke-Order $r $cmd $cmd.Count }
        if ($key -eq 'ATD') { Assert-Targets $r @(0,42,0,0,42,42,0,0) }
        else { Assert-Targets $r @(0,43,0,0,0,0,43,0) }
    }
    Write-Output "PASS vanilla scheduler and mod config reload with $Mode"
}
