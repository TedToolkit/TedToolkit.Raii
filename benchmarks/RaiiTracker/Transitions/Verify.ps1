#requires -Version 7.2
$ErrorActionPreference='Stop'
. "$PSScriptRoot/Policies.ps1"
$ids=@($policies|Where-Object {$_ -ne 'C'})
$results="$PSScriptRoot/Results"
$expected=@{Timings=26*(103*6+16*6+16*4);Summary=26*12;Memory=156;Samples=156*60;Code=156
    Probes=26*103*2;Instructions=156*25;Checks=156;Loader=26*4*3;Bdn=26*4*16*12;TypeCost=6*5*4*10
    Transitions=26*2;Repeat=3*2*9*26}
foreach($file in $expected.Keys){
    $path="$results/$file.csv"
    $count=[IO.File]::ReadAllLines($path).Length-1
    if($count -ne $expected[$file]){throw "$file has $count rows"}
}
$checks=Import-Csv "$results/Checks.csv"
if((Import-Csv "$results/Transitions.csv"|Measure-Object checks -Sum).Sum -ne 7800){throw 'Transition checks'}
if($checks.Where({$_.mode -ne 'native' -and ($_.tracker -ne '40' -or $_.entries -ne '32' -or $_.overflow -ne '0')}).Count){throw 'Layout'}
$loader=Import-Csv "$results/Loader.csv"
if($loader.Where({$_.after -ne 'True'}).Count){throw 'Unloading'}
$probes=Import-Csv "$results/Probes.csv"
$timing=Import-Csv "$results/Timings.csv"
foreach($id in $ids){
    if($probes.Where({$_.policy -eq $id -and $_.input -eq 'Plain' -and $_.getType -eq '0'}).Count -ne 2){throw "$id plain"}
    if($timing.Where({$_.policy -eq $id -and $_.input -eq 'ABThenPair'}).Count -ne 16){throw "$id ABThenPair"}
}
if($probes.Where({$_.policy -in 'J8','H2' -and $_.route -eq 'aot' -and $_.getType -ne '0'}).Count){throw 'AOT identity'}
$cost=Import-Csv "$results/TypeCost.csv"
$stats=foreach($group in ($cost|Group-Object gc,mode,arm,phase)){
    if($group.Count -ne 5){throw $group.Name}
    $g=$group.Group
    $bytes=@($g|ForEach-Object {[long]$_.extraBytes}|Sort-Object)
    $live=@($g|ForEach-Object {[long]$_.extraLive}|Sort-Object)
    [pscustomobject]@{gc=$g[0].gc;mode=$g[0].mode;arm=$g[0].arm;phase=$g[0].phase
        extraBytes=$bytes[2];extraLive=$live[2];minLive=$live[0];maxLive=$live[-1]}
}
$stats|Export-Csv "$results/TypeCostSummary.csv" -UseQuotes AsNeeded
Write-Host 'Verified matrix, ABThenPair, layout, loader and AOT routing coverage.'
