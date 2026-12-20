#Requires -Version 7.0
# Run from the installed ATD checkout. -Verify only reads the last release check.
[CmdletBinding()]
param(
    [switch]$Verify,
    [string]$Managed = $env:CAPTAIN_INDUSTRY_MANAGED_PATH
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if (!$Managed) { $Managed = 'C:\Program Files (x86)\Steam\steamapps\common\Captain of Industry\Captain of Industry_Data\Managed' }
$root = (Resolve-Path "$PSScriptRoot/..").Path
$lab = "$PSScriptRoot/AccessV2FixtureRunner"
$controller = "$root/../CoI_KaysersWorkspace/tools/coi-game.ps1"
$results = "$root/artifacts/regression/release"
$latest = "$results/latest.json"
$instructions = 'Run pwsh -File ./tools/test-release.ps1 and review docs/test/gameplay-regression.md.'
$scenarios = [ordered]@{
    nh = @{Fixture='nh'}
    dt = @{Fixture='dt'}
    ys = @{Fixture='ys'}
    farm = @{Fixture='farm'}
    plot = @{Fixture='plot'}
    ramp = @{Fixture='plot'; Ramp=$true}
    deep = @{Fixture='plot'; FinishRamp=$true}
    expansion = @{Fixture='plot'; ExpandDuringFill=$true}
}

function Get-CandidateHash {
    # Commits and the changelog's subsequent [packaged] marker must not invalidate the check.
    $files = @(
        Get-Item "$root/AutoTerrainDesignations.csproj","$root/manifest.json","$root/config.json",
            "$root/build.ps1","$PSScriptRoot/test-release.ps1","$PSScriptRoot/sync-english.ps1"
        Get-ChildItem "$root/src" -Recurse -File -Filter *.cs
        Get-ChildItem "$root/assets" -Recurse -File
        Get-ChildItem "$root/translations" -File -Filter *.json
        Get-ChildItem "$root/external/CoI_AutoHelpers/build" -File -Filter *.targets
        foreach ($part in 'Logging','BlueprintUI','Console','Compatibility','Persistence','InputControl','Runtime','Preferences','Settings','SteamCloud','VanillaAttachments') {
            Get-ChildItem "$root/external/CoI_AutoHelpers/src/CoI.AutoHelpers/$part" -Recurse -File -Filter *.cs
        }
        Get-ChildItem "$lab/*" -File -Include *.cs,*.csproj,*.csv,*.model,test-*.ps1
        Get-Item $controller,"$root/../CoI_KaysersWorkspace/tools/coi-game-readiness.ps1"
        Get-ChildItem $Managed -File -Filter 'Mafi*.dll'
        Get-Item "$Managed/Facepunch.Steamworks.Win64.dll"
    )
    $lines = foreach ($file in $files | Sort-Object FullName) {
        "$([IO.Path]::GetRelativePath($root,$file.FullName)) $((Get-FileHash -LiteralPath $file.FullName).Hash)"
    }
    $stream = [IO.MemoryStream]::new([Text.Encoding]::UTF8.GetBytes(($lines -join "`n")))
    try { (Get-FileHash -InputStream $stream).Hash } finally { $stream.Dispose() }
}

function Assert-Complete($report) {
    $ids = @(Import-Csv "$lab/terrain.csv" | ForEach-Object id)
    if ($report.status -ne 'PASS' -or $report.fixtures -ne 'PASS' -or
        !$report.offline -or (Compare-Object $ids @($report.offline.id)) -or
        !$report.live -or (Compare-Object @($scenarios.Keys) @($report.live.id)) -or
        (@($report.offline) + @($report.live) | Where-Object status -ne 'PASS')) {
        throw "ATD regression check incomplete or requires review. See $latest. $instructions"
    }
    if ($report.candidate -ne (Get-CandidateHash)) {
        throw "ATD or its regression inputs changed since testing. $instructions"
    }
}

if ($Verify) {
    if (!(Test-Path -LiteralPath $latest)) { throw "Missing ATD regression results. $instructions" }
    $report = Get-Content -Raw -LiteralPath $latest | ConvertFrom-Json
    Assert-Complete $report
    Write-Host "Verified ATD $($report.version) regression results from $($report.run)."
    return
}

function Assert-Saves {
    foreach ($row in Import-Csv "$lab/worlds.csv") {
        $save = Join-Path "$env:APPDATA/Captain of Industry/Saves" $row.world "$($row.save).save"
        if ((Get-FileHash -LiteralPath $save).Hash -ne $row.sha256) { throw "Fixture save changed: $save" }
    }
}

function Save-Report {
    $report | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath "$run/report.json"
    Copy-Item -LiteralPath "$run/report.json" -Destination $latest -Force
}

function Invoke-LiveSuite {
    $gameExe = (Resolve-Path "$Managed/../../Captain of Industry.exe").Path
    $session = @{SessionDirectory=$run; GameExe=$gameExe}
    $deployed = @{}
    if (Get-Process 'Captain of Industry' -ErrorAction SilentlyContinue) { throw 'Close the game before release checks.' }
    try {
        foreach ($name in '0Harmony.dll','AutoTerrainDesignations.dll') {
            $source = "$root/bin/ReplayLab/Debug/net48/$name"
            $hash = (Get-FileHash -LiteralPath $source).Hash
            if ($name -eq 'AutoTerrainDesignations.dll' -and $hash -ne $report.assembly) {
                throw 'ATD lab build changed during offline testing.'
            }
            if (Test-Path -LiteralPath "$root/$name") {
                if ((Get-FileHash -LiteralPath "$root/$name").Hash -eq $hash) { continue }
                Copy-Item -LiteralPath "$root/$name" -Destination "$run/$name.original"
            }
            Copy-Item -LiteralPath $source -Destination "$root/$name" -Force
            $deployed[$name] = $hash
        }
        $started = & $controller -Action Start @session | ConvertFrom-Json
        $report.log = $started.log
        $deadline = [datetime]::UtcNow.AddMinutes(2)
        while (!(Select-String -Quiet -SimpleMatch 'Game was initialized in' -LiteralPath $started.log)) {
            if ([datetime]::UtcNow -gt $deadline) { throw 'Game initialization timed out.' }
            Start-Sleep -Seconds 1
        }
        foreach ($id in $scenarios.Keys) {
            $report.stage = $id
            Save-Report
            $options = $scenarios[$id]
            $result = & "$lab/test-live.ps1" @session @options -Load -PassThru
            if ($result.status -notin 'PASS','REVIEW') { throw "Missing result from $id" }
            $result | Add-Member -NotePropertyName id -NotePropertyValue $id
            $report.live += $result
        }
    } finally {
        try {
            if (Test-Path -LiteralPath "$run/session.json") {
                & $controller -Action Stop @session | Out-Host
            }
        } finally {
            foreach ($name in $deployed.Keys) {
                if ((Get-FileHash -LiteralPath "$root/$name").Hash -ne $deployed[$name]) {
                    Write-Warning "$name changed during testing. Preserving the newer file. Backups are in $run."
                    continue
                }
                if (Test-Path -LiteralPath "$run/$name.original") {
                    Copy-Item -LiteralPath "$run/$name.original" -Destination "$root/$name" -Force
                } else {
                    Remove-Item -LiteralPath "$root/$name"
                }
            }
        }
    }
}

$run = "$results/$([datetime]::UtcNow.ToString('yyyyMMdd-HHmmss-fff'))"
$null = New-Item -ItemType Directory -Path $run
$lock = [IO.File]::Open("$results/check.lock",'OpenOrCreate','ReadWrite','None')
$report = [ordered]@{run=$run; status='RUNNING'; stage='setup'; fixtures='PENDING'; offline=@(); live=@()}
try {
    Save-Report
    if (Get-Process 'Captain of Industry' -ErrorAction SilentlyContinue) { throw 'Close the game before release checks.' }
    $report.version = (Get-Content -Raw "$root/manifest.json" | ConvertFrom-Json).version
    $report.candidate = Get-CandidateHash
    Assert-Saves
    $report.stage = 'terrain'
    Save-Report
    try {
        & "$lab/test-terrain.ps1" -Managed $Managed -ReportPath "$run/terrain.json"
    } finally {
        if (Test-Path -LiteralPath "$run/terrain.json") {
            $terrain = Get-Content -Raw "$run/terrain.json" | ConvertFrom-Json
            $report.offline = $terrain.cases
            $report.assembly = $terrain.assembly
        }
    }
    $report.stage = 'embedded fixtures'
    $runtime = "$root/artifacts/regression/results/terrain.runtimeconfig.json"
    $dll = "$root/bin/ReplayLab/Debug/net48/AutoTerrainDesignations.dll"
    dotnet exec --runtimeconfig $runtime "$lab/bin/Debug/net48/AccessV2FixtureRunner.exe" $dll $Managed |
        Tee-Object -FilePath "$run/fixtures.log"
    if ($LASTEXITCODE) { throw 'Embedded fixture suite failed.' }
    $report.fixtures = 'PASS'
    $report.stage = 'game startup'
    Save-Report
    Invoke-LiveSuite
    $report.stage = 'verification'
    Assert-Saves
    if (@($report.offline) + @($report.live) | Where-Object status -eq 'REVIEW') {
        $report.status = 'REVIEW'
        throw "Review unexpected differences in $run/report.json before packaging. $instructions"
    }
    $report.status = 'PASS'
    Assert-Complete $report
    $report.stage = 'complete'
    Write-Host "PASS ATD $($report.version) embedded fixtures, $($report.offline.Count) terrain cases, $($report.live.Count) live scenarios."
} catch {
    if ($report.status -ne 'REVIEW') { $report.status = 'FAIL' }
    $report.error = $_.Exception.Message
    throw
} finally {
    try { Save-Report } finally { $lock.Dispose() }
    Write-Host "ATD release check $($report.status) at $run/report.json"
}
