#requires -Version 7.2
param([string]$Results,[string]$Final,[string]$Root)
$ErrorActionPreference='Stop'
function Assert-Rows([string]$File,[int]$Count){
    $actual=[Linq.Enumerable]::Count([IO.File]::ReadLines((Resolve-Path "$Results/$File").Path)) - 1
    if($actual -ne $Count){throw "$File $actual <> $Count"}
}
function Get-Middle([double[]]$Data){
    [array]::Sort($Data)
    ($Data[($Data.Length-1) -shr 1]+$Data[$Data.Length -shr 1])/2
}
Assert-Rows 'Linked.csv' 216
Assert-Rows 'JitSizes.csv' 192
Assert-Rows 'Shipping/JitSizes.csv' 36
Assert-Rows 'Eager/JitSizes.csv' 36
Assert-Rows 'FirstTouch.csv' 144
Assert-Rows 'JitMemory.csv' 144
Assert-Rows 'JitMemoryAligned.csv' 144
Assert-Rows 'FinalIntervals.csv' 96
Assert-Rows 'JitFinalIntervals.csv' 192
Assert-Rows 'ScreenImages.csv' 752
Assert-Rows 'JitScreenImages.csv' 384
Assert-Rows 'SelectImages.csv' 512
Assert-Rows 'FinalImages.csv' 1296
Assert-Rows 'Holdout/FinalImages.csv' 288
Assert-Rows 'JitFinalImages.csv' 648
Assert-Rows 'FinalCells.csv' (1296*102)
Assert-Rows 'JitFinalCells.csv' (648*95)
Assert-Rows 'Sensitivity.csv' 40
$checks=foreach($stage in 'P','E','Shared'){
    $logs=if($stage -eq 'Shared'){"$Final/Final/*/run.log"}else{"$Root/screenjit/$stage/*/0/run.log"}
    $expected=if($stage -eq 'Shared'){9}else{48}
    foreach($log in Get-ChildItem $logs){
        $mode=if($stage -eq 'Shared'){$log.Directory.Name}else{$log.Directory.Parent.Name}
        $names=@(Select-String '^([A-Za-z0-9]+) ok$' $log|ForEach-Object {$_.Matches[0].Groups[1].Value}|Sort-Object -Unique)
        if($names.Count -ne $expected){throw "Missing validation in $log"}
        foreach($name in $names){"$stage,$mode,$name,pass"}
    }
}
if($checks.Count -ne 2*4*48+6*9){throw 'Validation count'}
@('stage,mode,id,outcome')+$checks|Set-Content "$Results/Shipping/Validation.csv"
foreach($dir in '','Pad4/','Pad13/','Pad37/','Pad73/'){
    Assert-Rows ($dir+'LayoutImages.csv') 144
    if(Import-Csv "$Results/${dir}LayoutImages.csv"|Where-Object {$_.core -eq 'E' -and $_.thread -ne 1048576}){throw 'Incorrect E core'}
    foreach($pair in (Import-Csv "$Results/${dir}Linked.csv"|Group-Object gc,id)){
        if($pair.Count -ne 2 -or $pair.Group[0].textSHA256 -ne $pair.Group[1].textSHA256){throw $pair.Name}
    }
}
$probes=foreach($name in 'Audit','Race'){
    foreach($gc in 'server','workstation'){
        $lines=Get-Content "$Final/single/$name/net11.0/$gc/native/check.log"
        $match=if($name -eq 'Audit'){'Verified 192 compaction cases'}else{'overwrite trapped = False, retry passed'}
        if($lines[-1] -ne 'Package ok' -or $lines[-2] -notmatch $match){throw "$name $gc"}
        "$gc $name $($lines[-2])"
    }
}
$probes|Set-Content "$Results/Shipping/Probes.txt"
$touch=foreach($g in (Import-Csv "$Results/FirstTouch.csv"|Group-Object mode,id)){
    if(($g.Group|Group-Object position|Where-Object Count -ne 4)){throw $g.Name}
    [pscustomobject]@{mode=$g.Group[0].mode;id=$g.Group[0].id;firstUs=Get-Middle $g.Group.firstUs;steadyNs=Get-Middle $g.Group.steadyNs}
}
$touch|Export-Csv "$Results/TouchMedian.csv" -UseQuotes AsNeeded
foreach($table in 'JitMemory','JitMemoryAligned'){
    $memory=foreach($g in (Import-Csv "$Results/$table.csv"|Group-Object mode,id)){
        if(($g.Group|Group-Object position|Where-Object Count -ne 4)){throw $g.Name}
        [pscustomobject]@{mode=$g.Group[0].mode;id=$g.Group[0].id;heap=Get-Middle $g.Group.heap;workingSet=Get-Middle $g.Group.workingSet;privateBytes=Get-Middle $g.Group.privateBytes}
    }
    $memory|Export-Csv "$Results/${table}Median.csv" -UseQuotes AsNeeded
}
$paired=foreach($core in 'P','E'){
    Assert-Rows "Shipping/Pair$core.csv" (18*4*2*33)
    foreach($g in (Import-Csv "$Results/Shipping/Pair$core.csv"|Group-Object mode)){
        foreach($shape in 'Plain','FirstSync','FirstAsync','P16x32','Period3','ABThenPair'){
            $rates=foreach($block in ($g.Group|Where-Object shape -eq $shape|Group-Object block)){
                if($block.Count -ne 6){throw "Missing API $shape"}
                $logs=foreach($id in 'Before','Package'){
                    ($block.Group|Where-Object id -eq $id|ForEach-Object {[Math]::Log([double]$_.ns)}|Measure-Object -Average).Average
                }
                [Math]::Exp($logs[1]-$logs[0])
            }
            if($rates.Count -ne 18){throw "Missing pairs $shape"}
            [pscustomobject]@{core=$core;mode=$g.Name;shape=$shape;medianPct=[Math]::Round(100*((Get-Middle $rates)-1),3);wins=@($rates|Where-Object {$_ -lt 1}).Count;blocks=$rates.Count}
        }
    }
}
$paired|Export-Csv "$Results/Shipping/Pairs.csv" -UseQuotes AsNeeded
$summary=foreach($stage in 'Final','JitFinal'){
    foreach($group in (Import-Csv "$Results/${stage}Overlap.csv"|Where-Object id -in 'Before','Package','Copy_Before','Copy_Package'|Group-Object core,mode,shape)){
        $rows=$group.Group
        $old=@($rows|Where-Object id -match 'Before$')
        $new=@($rows|Where-Object id -match 'Package$')
        [pscustomobject]@{stage=$stage;core=$rows[0].core;mode=$rows[0].mode;shape=$rows[0].shape;before=Get-Middle $old.medianOverlap;package=Get-Middle $new.medianOverlap}
    }
}
$summary|Export-Csv "$Results/WriterOverlap.csv" -UseQuotes AsNeeded
