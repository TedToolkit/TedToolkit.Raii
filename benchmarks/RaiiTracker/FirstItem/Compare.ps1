#requires -Version 7.2
param([string]$Results="$PSScriptRoot/Results")
$ErrorActionPreference='Stop'
function Get-Middle([double[]]$Values) {
    [array]::Sort($Values)
    ($Values[($Values.Count-1) -shr 1]+$Values[$Values.Count -shr 1])/2
}
$comparisons=foreach($stage in 'Shipping','Trials'){
    $trials=if($stage -eq 'Shipping'){15}else{3}
    $cells=Import-Csv "$Results/${stage}Cells.csv"
    foreach($g in ($cells|Group-Object mode,test,input)){
        $before=@($g.Group|Where-Object id -eq Before)
        $a=@($g.Group|Where-Object id -eq Twin)
        $b=@($g.Group|Where-Object id -eq Package)
        if($a.Count -ne $trials -or $b.Count -ne $trials -or $before.Count -ne $trials){throw $g.Name}
        $ratios=[double[]]$b.vsBeforePct
        [pscustomobject]@{
            stage=$stage;mode=$b[0].mode;test=$b[0].test;input=$b[0].input
            beforeNs=Get-Middle $before.medianNs;packageNs=Get-Middle $b.medianNs
            allocated=Get-Middle $b.medianBytes
            vsBeforePct=Get-Middle $ratios;minPct=($ratios|Measure-Object -Minimum).Minimum
            maxPct=($ratios|Measure-Object -Maximum).Maximum
            twinVsBeforePct=Get-Middle $a.vsBeforePct;vsLegacyPct=Get-Middle $b.vsLegacyPct
        }
    }
}
if($comparisons.Count -ne 8*54){throw 'Missing cells'}
$comparisons|Export-Csv "$Results/Comparison.csv" -UseQuotes AsNeeded
$memory=Import-Csv "$Results/ShippingMemory.csv"
$rows=foreach($g in ($memory|Group-Object mode,id)){
    if($g.Count -ne 15){throw $g.Name}
    $x=$g.Group
    [pscustomobject]@{mode=$x[0].mode;id=$x[0].id;ownerBytes=$x[0].ownerBytes;heap=Get-Middle $x.heap
        workingSet=Get-Middle $x.workingSet;privateBytes=Get-Middle $x.privateBytes
        rangeBytes=$x[0].rangeBytes;trackerBytes=$x[0].trackerBytes}
}
$rows|Export-Csv "$Results/ShippingFootprint.csv" -UseQuotes AsNeeded
