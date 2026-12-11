# Use a paused test world with the Lab.targets Debug build. Exit without saving.
param(
    [Parameter(Mandatory)][ValidateSet('Large', 'Medium', 'Farm', 'Budget')][string]$Scenario,
    [Parameter(Mandatory)][string]$Log
)
$ErrorActionPreference='Stop'
$base='http://127.0.0.1:3073'
function Invoke-AtdCommand([string]$line) {
 $json=@{type='GameConsoleCmd';args=@{command=$line}}|ConvertTo-Json -Compress -Depth 5
 $result=Invoke-RestMethod "$base/command" -Method Post -ContentType 'application/json' -Body $json -TimeoutSec 40
 if(!$result.ok){throw ($result|ConvertTo-Json -Depth 6)}
}
function Measure-AtdCase([string]$tag,[string]$shape,[string]$view='both',[string]$mode='cold'){
 Invoke-AtdCommand "atd_bench_case $tag $shape $view $mode"
 if($mode -eq 'view'){Start-Sleep -Milliseconds 350;return}
 $end=(Get-Date).AddSeconds(70)
 do{
 Start-Sleep -Milliseconds 180
 $tail=Get-Content -LiteralPath $log -Tail 24
 if($tail -match "Lab done $tag "){return}
 if($tail -match 'failed for revision|[Ee]xception:|Unknown command' -or (Get-Date) -gt $end){$tail;throw "Case failed $tag"}
 }while($true)
}
function Test-AtdViews([string]$prefix,[string]$shape){
 foreach($layer in 'cut','fill','none','both'){ Measure-AtdCase "$prefix$layer" $shape $layer view }
 Invoke-AtdCommand 'atd_farmland_probe_show false'
 Start-Sleep -Milliseconds 400
 Invoke-AtdCommand 'atd_farmland_probe_show true'
 Start-Sleep -Milliseconds 450
}

$expected = @{
    Large = @('Save 2026-12-09, 08-06-07', 224779)
    Budget = @('Save 2026-12-09, 08-06-07', 224779)
    Medium = @('Save 2026-12-07, 21-35-31', 2321)
    Farm = @('Natural Gas Flow Display', 16722466)
}
$game = Invoke-RestMethod "$base/api/v1/game-info" -TimeoutSec 8
$loaded = Select-String -Path $Log -SimpleMatch 'Loading save file' | Select-Object -Last 1
if (!$game.isPaused -or $game.tick -ne $expected[$Scenario][1] -or !$loaded.Line.Contains($expected[$Scenario][0])) {
    throw 'Expected the named paused benchmark save. See docs/test/terrain-disturbance-benchmark.md.'
}
Invoke-AtdCommand 'atd_farmland_probe_show true'
switch ($Scenario) {
    'Budget' {
        Measure-AtdCase budgetwarm live both plain
        foreach ($shape in 'dump','steep','tower','tower-steep') {
            foreach ($i in 1..3) {
                Measure-AtdCase "material$shape$i" $shape
            }
        }
        foreach ($i in 1..3) {
            foreach ($ms in 30,15,8,2) {
                Measure-AtdCase "budget${ms}run$i" live both "ms$ms"
                Measure-AtdCase "budget${ms}add$i" live-dump both edit
            }
        }
    }
    'Large' {
        Measure-AtdCase warm small
        Measure-AtdCase largeplain live both plain
        foreach($i in 1..3){
        Measure-AtdCase "large$i" live
        Measure-AtdCase "largeadd$i" live-dump both edit
        Measure-AtdCase "largerm$i" live both edit
        }
        Test-AtdViews large live
        foreach($shape in 'small','dump','level','adjacent','overlap','landfill','tower','towers'){
         Measure-AtdCase "${shape}plain" $shape both plain
         foreach($i in 1..3){
          Measure-AtdCase "$shape$i" $shape
          if($shape -eq 'small'){
           Measure-AtdCase "smalladd$i" small-add both edit
           Measure-AtdCase "smallrm$i" small both edit
          }
         }
         Test-AtdViews $shape $shape
        }
        foreach($layer in 'fill','cut'){Measure-AtdCase "largecold$layer" live $layer cold}
        Measure-AtdCase largebaseplain live baseline plain
        foreach($i in 1..3){
         Measure-AtdCase "largebase$i" live baseline
         Measure-AtdCase "largeposts$i" live posts view
         Start-Sleep -Milliseconds 500
         Measure-AtdCase "largebaseadd$i" live-cut posts edit
         Measure-AtdCase "largebaserm$i" live posts edit
        }
    }
    'Medium' {
        Measure-AtdCase medplain live both plain
        foreach($i in 1..3){
         Measure-AtdCase "med$i" live
         Measure-AtdCase "medzero$i" live-gzero both edit
         Measure-AtdCase "meddump$i" live-gdump both edit
         Measure-AtdCase "medrm$i" live both edit
         Measure-AtdCase "medcut$i" live-gcut both edit
         Measure-AtdCase "medcutrm$i" live both edit
        }
        Test-AtdViews med live
        Measure-AtdCase medbaseplain live baseline plain
        foreach($i in 1..3){
         Measure-AtdCase "medbase$i" live baseline
         Measure-AtdCase "medbaseadd$i" live-gcut baseline edit
         Measure-AtdCase "medbaserm$i" live baseline edit
        }
    }
    'Farm' {
        Measure-AtdCase farmplain live both plain
        foreach($i in 1..3){Measure-AtdCase "farm$i" live}
        Test-AtdViews farm live
        foreach($shape in 'dump','tower','towers'){
         foreach($i in 1..3){Measure-AtdCase "gas$shape$i" $shape}
        }
    }
}
