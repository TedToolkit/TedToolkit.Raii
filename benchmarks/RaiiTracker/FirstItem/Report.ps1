#requires -Version 7.2
param([Parameter(Mandatory)][string]$ScreenRoot,[string]$FinalRoot=$ScreenRoot,[string]$Results="$PSScriptRoot/Results")
$ErrorActionPreference='Stop'
$screen=(Resolve-Path $ScreenRoot).Path
$out=(Resolve-Path $FinalRoot).Path
$dest=(New-Item -Type Directory -Force $Results).FullName
foreach($type in 'first','lifetime'){
    $project=if($type -eq 'first'){"$PSScriptRoot/Analysis"}else{"$PSScriptRoot/../LifetimeCost/Analysis"}
    dotnet build $project -c Release --source $out -p:NuGetAudit=false -m:1 -o "$out/$type-analysis" -v:q
    if($LASTEXITCODE){throw $project}
}
foreach($stage in 'Screen','Isolated','Confirm','Trace','Final','Trials','Shipping'){
    $path=if($stage -in 'Screen','Isolated','Confirm'){$screen}else{$out}
    dotnet "$out/first-analysis/Analysis.dll" $path $stage $dest $screen
    if($LASTEXITCODE){throw $stage}
}
$controls=Import-Csv "$dest/IsolatedMemory.csv"
$shipping=Import-Csv "$dest/ShippingMemory.csv"
foreach($mode in 'server-native','workstation-native'){
    $range=$controls|Where-Object mode -eq $mode
    if(($range|Where-Object id -eq Before).rangeHash -ne ($range|Where-Object id -eq Twin).rangeHash){
        throw "A/A mismatch in $mode"
    }
    $winner=($range|Where-Object id -eq C4).rangeHash
    if($shipping|Where-Object {$_.mode -eq $mode -and $_.id -eq 'Package' -and $_.rangeHash -ne $winner}){
        throw "Production loop differs from C4 in $mode"
    }
}
dotnet "$out/lifetime-analysis/Analysis.dll" $out Bench $dest
if($LASTEXITCODE){throw 'BenchmarkDotNet'}
function Get-Median([double[]]$Values){
    [array]::Sort($Values)
    ($Values[($Values.Count-1) -shr 1]+$Values[$Values.Count -shr 1])/2
}
function Get-Change([double[]]$Values){
    $sum=0
    foreach($p in $Values){$sum+=[Math]::Log(1+$p/100)}
    [Math]::Round(100*([Math]::Exp($sum/$Values.Count)-1),2)
}
$checks=Import-Csv "$dest/FinalChecks.csv"|Where-Object id -eq Package
$rows=foreach($mode in @('all')+@($checks.mode|Sort-Object -Unique)){
    $samples=if($mode -eq 'all'){$checks}else{$checks|Where-Object mode -eq $mode}
    foreach($g in ($samples|Group-Object workload,metric)){
        $s=$g.Group[0]
        if($s.metric -notin 'ns','track','dispose','drainedNs'){continue}
        $a=@($g.Group|Where-Object vsBeforePct -ne '')
        [pscustomobject]@{mode=$mode;test=$s.workload;metric=$s.metric;vsBeforePct=Get-Change $a.vsBeforePct}
    }
}
if($rows.Count -ne 49){throw 'Missing workload'}
$rows|Export-Csv "$dest/Checks.csv" -UseQuotes AsNeeded
$memory=Import-Csv "$dest/Memory.csv"
$stats=foreach($group in ($memory|Group-Object mode,policy)){
    if($group.Count -ne 7){throw 'Missing memory launches'}
    $g=$group.Group
    [pscustomobject]@{mode=$g[0].mode;id=$g[0].policy;owner=Get-Median $g.ownerWithEntries
        heap=Get-Median $g.heap;workingSet=Get-Median $g.workingSet;privateBytes=Get-Median $g.privateBytes}
}
$stats|Export-Csv "$dest/MemoryMedian.csv" -UseQuotes AsNeeded
& "$PSScriptRoot/Compare.ps1" -Results $dest
