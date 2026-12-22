#Requires -Version 7.0
[CmdletBinding()]
param(
    [string]$Managed = 'C:\Program Files (x86)\Steam\steamapps\common\Captain of Industry\Captain of Industry_Data\Managed',
    [string]$Inputs = "$PSScriptRoot/../../artifacts/regression",
    [string]$ReportPath,
    [string[]]$Case,
    [switch]$SkipBuild
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$runner = "$PSScriptRoot/bin/Debug/net48/AccessV2FixtureRunner.exe"
$dll = "$root/bin/ReplayLab/Debug/net48/AutoTerrainDesignations.dll"
if (!$SkipBuild) {
    dotnet build "$root/AutoTerrainDesignations.csproj" -c Debug -p:EnableReplayLab=true -p:SkipModDeployment=true "-p:CaptainIndustryManagedPath=$Managed"
    if ($LASTEXITCODE) { throw 'ATD lab build failed.' }
    dotnet build "$PSScriptRoot/AccessV2FixtureRunner.csproj" -c Debug
    if ($LASTEXITCODE) { throw 'Runner build failed.' }
}
$hash = (Get-FileHash $dll).Hash
$gameHash = (Get-FileHash "$Managed/Mafi.Core.dll").Hash
$recipes = Import-Csv "$PSScriptRoot/terrain.csv"
$expected = Import-Csv "$PSScriptRoot/terrain-expected.csv"
if (!$recipes -or !$expected -or (Compare-Object @($expected.id) @($recipes.id)) -or
    ($recipes | Group-Object id | Where-Object Count -ne 1)) { throw 'Recipe and expectation IDs must match one to one.' }
$yieldExpected = Import-Csv "$PSScriptRoot/terrain-yields.csv"
$yieldMetrics = 'available','buried','recoveryPct','efficiencyPct','wasteReductionPct'
$yieldVolumes = 'recoveredInScan','target','excavated','originalWaste','finalWaste'
$yieldFields = @('id','scenario','quality') + $yieldMetrics + $yieldVolumes
if (!$yieldExpected -or (Compare-Object @($recipes.id) @($yieldExpected.id | Sort-Object -Unique))) {
    throw 'Yield baselines must cover exactly the terrain recipes.'
}
foreach ($group in $yieldExpected | Group-Object id,scenario) {
    if (Compare-Object @('Off','Low','Med','High','Max') @($group.Group.quality) -CaseSensitive) {
        throw "Expected one yield baseline per quality for $($group.Name)."
    }
}

function Compare-TerrainYields($id, $observed) {
    $references = @($yieldExpected | Where-Object id -eq $id)
    if ($observed.Count -ne $references.Count) {
        throw "Expected $($references.Count) yield rows, received $($observed.Count)."
    }
    foreach ($ref in $references) {
        $key = "$($ref.scenario) $($ref.quality)"
        $rows = @($observed | Where-Object {
            $_.id -ceq $id -and $_.scenario -ceq $ref.scenario -and $_.quality -ceq $ref.quality
        })
        if ($rows.Count -ne 1) { throw "Missing or duplicate yield measurement for $key." }
        $row = $rows[0]
        foreach ($metric in $yieldMetrics) {
            if ($row.$metric -cne $ref.$metric) { "$key $metric $($ref.$metric) -> $($row.$metric)" }
        }
        # Compare the invariant four-decimal values above, then store numbers
        # and explicit nulls for undefined percentages in the JSON report.
        foreach ($field in $yieldMetrics + $yieldVolumes) {
            $value = $row.$field
            if ($value -ceq 'NA' -and $field -in 'efficiencyPct','wasteReductionPct') { $row.$field = $null }
            elseif ($value -match '^-?\d+\.\d+$') { $row.$field = [double]$value }
            else { throw "Invalid yield measurement for $key $field." }
        }
    }
}

foreach ($id in $Case) {
    if ($id -notin $recipes.id) { throw "Unknown case $id" }
}
$out = "$root/artifacts/regression/results"
[void][IO.Directory]::CreateDirectory($out)
$runtime = "$out/terrain.runtimeconfig.json"
'{"runtimeOptions":{"tfm":"net8.0","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}' | Set-Content $runtime -Encoding ascii
$report = if ($ReportPath) { $ReportPath } else { "$out/$([datetime]::UtcNow.ToString('yyyyMMdd-HHmmss-fff')).json" }
$timer = [Diagnostics.Stopwatch]::StartNew()
$results = foreach ($row in $recipes) {
    $id = $row.id
    if ($Case -and $id -notin $Case) { continue }
    $ref = $expected | Where-Object id -eq $id
    if ($id -notmatch '^[a-z0-9-]+$' -or [int]$ref.minMine -lt 1 -or [int]$ref.minCut -lt 1 -or
        [int]$ref.minRamps -lt 1) { throw "Invalid case or limits for $id" }
    $file = "$Inputs/$id.terrain.gz"
    $start = $timer.Elapsed.TotalSeconds
    $record = [ordered]@{ id=$id; status='FAIL'; detail=''; recipe=$row; yields=@() }
    try {
        $record.input = (Get-FileHash -LiteralPath $file).Hash
        if ($record.input -ne $ref.sha256) { throw 'Terrain checksum changed. Review the input separately.' }
        $info = [Diagnostics.ProcessStartInfo]::new('dotnet')
        $info.UseShellExecute = $false
        $info.RedirectStandardOutput = $info.RedirectStandardError = $true
        $info.CreateNoWindow = $true
        foreach ($arg in @('exec','--runtimeconfig',$runtime,$runner,'terrain',$dll,$Managed,$file,
            ($row.psobject.Properties.Value -join ','))) { $info.ArgumentList.Add($arg) }
        $child = [Diagnostics.Process]::Start($info)
        try {
            $stdout = $child.StandardOutput.ReadToEndAsync()
            $stderr = $child.StandardError.ReadToEndAsync()
            if (!$child.WaitForExit(45000)) {
                $child.Kill()
                throw 'Runner timeout after 45 seconds.'
            }
            $log = $stdout.Result + $stderr.Result
            if ($child.ExitCode -ne 0 -or $log -notmatch "sha256=$hash" -or
                $log -notmatch '(?m)^mine=(\d+) cut=(\d+) work=(\d+) ramps=(\d+) cost=([\d.]+) goal=(\d+,\d+)\r?$') {
                throw "Invalid replay response. $log"
            }
        } finally { $child.Dispose() }
        $record.mine = [int]$Matches[1]
        $record.cut = [int]$Matches[2]
        $record.work = [int]$Matches[3]
        $record.ramps = [int]$Matches[4]
        $record.cost = [double]$Matches[5]
        if ($Matches[6] -ne "$($row.goalX),$($row.goalY)" -or $record.mine -lt [int]$ref.minMine -or
            $record.cut -lt [int]$ref.minCut -or $record.ramps -lt [int]$ref.minRamps) {
            throw "Check endpoint and minimums (mine $($ref.minMine), cut $($ref.minCut), ramps $($ref.minRamps))."
        }
        $record.yields = @($log -split '\r?\n' -cmatch '^yield=' -creplace '^yield=', '' |
            ConvertFrom-Csv -Header $yieldFields)
        $changes = @(
            foreach ($metric in 'mine','cut','work','ramps','cost') {
                if ($record[$metric] -ne [double]$ref.$metric) { "$metric $($ref.$metric) -> $($record[$metric])" }
            }
            Compare-TerrainYields $id $record.yields
        )
        $record.status = if ($changes) { 'REVIEW' } else { 'PASS' }
        $record.detail = $changes -join ', '
    } catch { $record.detail = $_.Exception.Message }
    $record.seconds = [Math]::Round($timer.Elapsed.TotalSeconds - $start, 2)
    Write-Host "$($record.status) $id ($($record.seconds)s) $($record.detail)"
    [pscustomobject]$record
}
$seconds = [math]::Round($timer.Elapsed.TotalSeconds, 1)
@{assembly=$hash; mafiCore=$gameHash; seconds=$seconds; cases=@($results)} |
    ConvertTo-Json -Depth 6 | Set-Content $report
$yieldCount = ($results | ForEach-Object { $_.yields.Count } | Measure-Object -Sum).Sum
Write-Host "Replayed $(@($results).Count) cases with $yieldCount yield rows in $seconds seconds. Report at $report"
if (!$results -or @($results | Where-Object status -eq 'FAIL').Count) { throw 'Terrain regression failed.' }
