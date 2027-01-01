#requires -Version 7.2
param([Parameter(Mandatory)][string]$Root,[string]$ScreenRoot=$Root,
      [string]$Results="$PSScriptRoot/Results")
$ErrorActionPreference='Stop'
$out=(Resolve-Path $Root).Path
$dest=(New-Item -ItemType Directory -Force $Results).FullName
foreach($name in 'hint','lifetime'){
    $proj=if($name -eq 'hint'){"$PSScriptRoot/Analysis"}else{"$PSScriptRoot/../LifetimeCost/Analysis"}
    dotnet build $proj -c Release --source $out -p:NuGetAudit=false -m:1 -o "$out/$name-analysis" -v:q
    if($LASTEXITCODE){throw $proj}
}
dotnet "$out/lifetime-analysis/Analysis.dll" $out Bench $dest
if($LASTEXITCODE){throw 'Bench'}
foreach($stage in 'Screen','Final','Trial1','Trial2','Trial3','Race1','Race2','Race3'){
    if($stage.StartsWith('Race') -and !(Test-Path "$out/Race1")){continue}
    $data=if($stage -eq 'Screen'){$ScreenRoot}else{$out}
    dotnet "$out/hint-analysis/Analysis.dll" $data $dest $stage
    if($LASTEXITCODE){throw $stage}
}
function Get-Median([double[]]$series){
    [array]::Sort($series)
    $n=$series.Count
    ($series[$n -shr 1]+$series[($n-1) -shr 1])/2
}
function Get-Geo([double[]]$series){
    $sum=0
    foreach($v in $series){$sum+=[Math]::Log(1+$v/100)}
    [Math]::Round(100*([Math]::Exp($sum/$series.Count)-1),2)
}
$rows=foreach($i in 1..3){Import-Csv "$dest/Trial${i}Summary.csv"|Where-Object id -eq Package}
$groups=$rows|Group-Object mode
$totals=foreach($g in $groups){
    if($g.Count -ne 3){throw $g.Name}
    $row=[ordered]@{mode=$g.Name}
    foreach($metric in 'coldPrior','warmPrior','plainWarmPrior','polyWarmPrior','coldBefore','warmBefore','plainWarmBefore'){
        $row[$metric]=Get-Median $g.Group.$metric
    }
    [pscustomobject]$row
}
$totals | Export-Csv "$dest/Trials.csv" -UseQuotes AsNeeded
if(Test-Path "$out/Race1"){
    $races=foreach($i in 1..3){Import-Csv "$dest/Race${i}Summary.csv"}
    $ranking=foreach($g in ($races|Group-Object mode,id)){
        if($g.Count -ne 3){throw $g.Name}
        $cold=Get-Median $g.Group.coldPrior
        $warmTime=Get-Median $g.Group.warmPrior
        [pscustomobject]@{mode=$g.Group[0].mode;id=$g.Group[0].id;cold=$cold;warm=$warmTime
            equalWeight=Get-Geo @($cold,$warmTime)
            warmPlain=Get-Median $g.Group.plainWarmPrior
            warmPoly=Get-Median $g.Group.polyWarmPrior}
    }
    $ranking|Export-Csv "$dest/Race.csv" -UseQuotes AsNeeded
}
$repeats=Import-Csv "$dest/Repeat.csv"
$warm=foreach($g in ($repeats|Group-Object mode)){
    $row=[ordered]@{mode=$g.Name}
    foreach($test in 'warm','writers'){
        $subset=$g.Group|Where-Object test -eq $test
        if($subset.Count -ne 51){throw $g.Name}
        $row[$test]=Get-Median ($subset|Where-Object input -eq all).pct
        $row["${test}Plain"]=Get-Median ($subset|Where-Object input -eq Plain).pct
    }
    [pscustomobject]$row
}
$warm|Export-Csv "$dest/RepeatSummary.csv" -UseQuotes AsNeeded
$checks=Import-Csv "$dest/FinalChecks.csv"|Where-Object id -eq Package
$blocks=foreach($mode in @('all')+@($checks.mode|Sort-Object -Unique)){
    $data=if($mode -eq 'all'){$checks}else{$checks|Where-Object mode -eq $mode}
    foreach($g in ($data|Group-Object workload,metric)){
        $s=$g.Group[0]
        if($s.metric -notin 'ns','track','dispose','drainedNs'){continue}
        $a=@($g.Group|Where-Object vsPriorPct -ne '')
        $b=@($g.Group|Where-Object vsBeforePct -ne '')
        [pscustomobject]@{mode=$mode;test=$s.workload;metric=$s.metric
            priorPct=if($a.Count){Get-Geo $a.vsPriorPct}
            beforePct=if($b.Count){Get-Geo $b.vsBeforePct}}
    }
}
if($blocks.Count -ne 49){throw 'Incomplete validation results'}
$blocks|Export-Csv "$dest/ChecksSummary.csv" -UseQuotes AsNeeded
$memory=Import-Csv "$dest/Memory.csv"
$memoryGroups=foreach($g in ($memory|Group-Object mode,policy)){
    if($g.Count -ne 7){throw $g.Name}
    [pscustomobject]@{mode=$g.Group[0].mode;id=$g.Group[0].policy;owner=Get-Median $g.Group.ownerWithEntries
        heap=Get-Median $g.Group.heap;workingSet=Get-Median $g.Group.workingSet;privateBytes=Get-Median $g.Group.privateBytes}
}
$memoryGroups|Export-Csv "$dest/MemoryMedian.csv" -UseQuotes AsNeeded
