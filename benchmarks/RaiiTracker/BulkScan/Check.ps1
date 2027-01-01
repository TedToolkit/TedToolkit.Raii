#requires -Version 7.2
param([string]$Results,[string]$Final,[string]$Root)
$ErrorActionPreference='Stop'
function Assert-Rows([string]$File,[int]$Count){
    $actual=[Linq.Enumerable]::Count([IO.File]::ReadLines((Resolve-Path "$Results/$File").Path))-1
    if($actual -ne $Count){throw "$File $actual <> $Count"}
}
function Get-Middle([double[]]$Data){
    [array]::Sort($Data)
    ($Data[($Data.Length-1) -shr 1]+$Data[$Data.Length -shr 1])/2
}
$suffix=$env:RAII_SUFFIX -eq '1'
if($suffix){
    & "$PSScriptRoot/../ScanDispatch/Counts.ps1" $Results
    $subjects=11
    $screenCount=55
    $bulkSamples=90
    $parent='FirstSync'
}else{
Assert-Rows 'Linked.csv' 236
Assert-Rows 'Sizes.csv' 118
Assert-Rows 'JitSizes.csv' 212
Assert-Rows 'Shipping/JitSizes.csv' 40
Assert-Rows 'ScreenImages.csv' 928
Assert-Rows 'SelectImages.csv' 384
Assert-Rows 'JitScreenImages.csv' 424
Assert-Rows 'FinalImages.csv' 1600
Assert-Rows 'JitFinalImages.csv' 800
Assert-Rows 'FinalCells.csv' (1600*112)
Assert-Rows 'JitFinalCells.csv' (800*112)
Assert-Rows 'FinalIntervals.csv' (4*3*16)
Assert-Rows 'JitFinalIntervals.csv' (8*3*16)
Assert-Rows 'FirstPairs.csv' 120
Assert-Rows 'Shipping/WorkstationRounds.csv' (6*108)
    $subjects=10
    $screenCount=53
    $bulkSamples=45
    $parent='C6Parent'
}
$rounds=foreach($mode in 'server-off','server-on','workstation-off','workstation-on'){
    $records=Import-Csv "$Final/Bench/$mode/bulk.csv"
    if($records.Count -ne $bulkSamples){throw "Missing bulk samples $mode"}
    $records|Select-Object @{Name='mode';Expression={$mode}},*
}
$rounds|Export-Csv "$Results/Shipping/BulkRounds.csv" -UseQuotes AsNeeded
$stats=foreach($g in ($rounds|Group-Object mode,shape)){
    if($g.Count -ne 9){throw $g.Name}
    $ratios=$g.Group|ForEach-Object {100*([double]$_.candidateNs/[double]$_.beforeNs-1)}
    [pscustomobject]@{mode=$g.Group[0].mode;shape=$g.Group[0].shape
        parentNs=Get-Middle $g.Group.beforeNs;packageNs=Get-Middle $g.Group.candidateNs
        pairedPct=[Math]::Round((Get-Middle $ratios),3);wins=@($ratios|Where-Object {$_ -lt 0}).Count
        parentBytes=Get-Middle $g.Group.beforeBytes;packageBytes=Get-Middle $g.Group.candidateBytes}
}
$stats|Export-Csv "$Results/Shipping/Bulk.csv" -UseQuotes AsNeeded
$checks=foreach($stage in 'P','E','Shared'){
    $logs=if($stage -eq 'Shared'){"$Final/Final/*/run.log"}else{"$Root/screenjit/$stage/*/0/run.log"}
    $expected=if($stage -eq 'Shared'){$subjects}else{$screenCount}
    foreach($log in Get-ChildItem $logs){
        $mode=if($stage -eq 'Shared'){$log.Directory.Name}else{$log.Directory.Parent.Name}
        $names=@(Select-String '^([A-Za-z0-9]+) ok$' $log|ForEach-Object {$_.Matches[0].Groups[1].Value}|Sort-Object -Unique)
        if($names.Count -ne $expected){throw "Missing validation in $log"}
        foreach($name in $names){"$stage,$mode,$name,pass"}
    }
}
if($checks.Count -ne 2*4*$screenCount+6*$subjects){throw 'Validation count'}
@('stage,mode,id,outcome')+$checks|Set-Content "$Results/Shipping/Validation.csv"
$probes=foreach($name in 'Audit','Race'){
    foreach($gc in 'server','workstation'){
        $lines=Get-Content "$Final/single/$name/net11.0/$gc/native/check.log"
        $match=if($name -eq 'Audit'){'Verified 192 compaction cases'}else{'overwrite trapped = False, retry passed'}
        if($lines[-1] -ne 'Package ok' -or $lines[-2] -notmatch $match){throw "$name $gc"}
        "$gc $name $($lines[-2])"
    }
}
$probes|Set-Content "$Results/Shipping/Probes.txt"

# Distinguish allocation changes from elapsed time. Each sample has already
# been reduced to a within-process median by BranchReport.
$alloc=foreach($stage in 'Final','JitFinal'){
    $groups=@{}
    foreach($line in [IO.File]::ReadLines((Resolve-Path "$Results/${stage}Cells.csv").Path)){
        $core,$mode,$block,$id,$test,$shape,$ns,$bytes=$line.Split(',')
        if($test -ne 'size' -or $id -notin 'Before','Tail','Package','Copy_Before','Copy_Tail','Copy_Package'){continue}
        $key="$core,$mode,$shape"
        if(!$groups.ContainsKey($key)){$groups[$key]=@{Before=@();Tail=@();Package=@()}}
        $groups[$key][$id.Replace('Copy_','')]+=[double]$bytes
    }
    foreach($key in $groups.Keys|Sort-Object){
        $g=$groups[$key]
        $medians=foreach($id in 'Before','Tail','Package'){Get-Middle $g[$id]}
        "$stage,$key,$($medians -join ',')"
    }
}
if($alloc.Count -ne 12*17){throw 'Missing allocation data'}
@("stage,core,mode,items,$parent,FuseTailInline,Package")+$alloc|Set-Content "$Results/Allocations.csv"
$summary=foreach($stage in 'Final','JitFinal'){
    foreach($group in (Import-Csv "$Results/${stage}Overlap.csv"|Where-Object id -in 'Before','Package','Copy_Before','Copy_Package'|Group-Object core,mode,shape)){
        $rows=$group.Group
        $old=@($rows|Where-Object id -match 'Before$')
        $new=@($rows|Where-Object id -match 'Package$')
        [pscustomobject]@{stage=$stage;core=$rows[0].core;mode=$rows[0].mode;shape=$rows[0].shape;before=Get-Middle $old.medianOverlap;package=Get-Middle $new.medianOverlap}
    }
}
$summary|Export-Csv "$Results/WriterOverlap.csv" -UseQuotes AsNeeded

# Pair each case with the same core and runtime. Give each mode equal
# weight even though JIT and Native AOT have different rotation lengths.
$detail=foreach($stage in 'Final','JitFinal'){
    $modes=if($stage -eq 'Final'){4}else{8}
    $file="$Results/${stage}Comparison.csv"
    foreach($group in (Import-Csv $file|Where-Object test -in 'size','scan','multi','spill','change','kind','deep'|Group-Object reference,test,input)){
        $rows=$group.Group
        if($rows.Count -ne $modes){throw "Missing paired case $($group.Name)"}
        $log=0.0
        foreach($row in $rows){$log+=[Math]::Log(1+[double]$row.deltaPct/100)}
        $ew=$rows|Where-Object {$_.core -eq 'E' -and $_.mode -eq 'workstation'}
        [pscustomobject]@{
            runtime=if($stage -eq 'Final'){'NativeAOT'}else{'JIT'}
            reference=$rows[0].reference
            test=$rows[0].test
            shape=$rows[0].input
            elapsedPct=[Math]::Round(100*([Math]::Exp($log/$modes)-1),3)
            fasterModes=@($rows|Where-Object {[double]$_.deltaPct -lt 0}).Count
            totalModes=$modes
            eWorkstationAotPct=$ew.deltaPct
        }
    }
}
$detail|Export-Csv "$Results/ByShape.csv" -UseQuotes AsNeeded
Assert-Rows 'ByShape.csv' $(if($suffix){2*10*45}else{2*9*30})
foreach($group in (Import-Csv "$Results/FinalImages.csv"|Group-Object core,mode)){
    if($group.Count -ne 4*$subjects*$subjects -or @($group.Group.owner|Sort-Object -Unique).Count -ne 1){
        throw "Unequal tracker sizes or incomplete rotation in $($group.Name)"
    }
}

# Compare one implementation and its replica with the parent and its replica
# inside the same block. Working set includes the entire native process.
$resident=foreach($group in (Import-Csv "$Results/FinalImages.csv"|Group-Object core,mode)){
    $samples=foreach($block in ($group.Group|Group-Object block)){
        $r=@{}
        foreach($row in $block.Group){$r[$row.id]=$row}
        $old=[double]$r.Before.workingSet
        $new=[double]$r.Package.workingSet
        $aa=[double]$r.Copy_Before.workingSet
        $bb=[double]$r.Copy_Package.workingSet
        [pscustomobject]@{delta=($new+$bb-$old-$aa)/2048
            absAA=[math]::Abs($old-$aa)/1024;absBB=[math]::Abs($new-$bb)/1024}
    }
    if($samples.Count -ne 2*$subjects){throw $group.Name}
    [pscustomobject]@{core=$group.Group[0].core;mode=$group.Group[0].mode
        pairedKiB=Get-Middle $samples.delta;medianAbsAAKiB=Get-Middle $samples.absAA
        medianAbsBBKiB=Get-Middle $samples.absBB;larger=@($samples|Where-Object delta -gt 0).Count;blocks=$samples.Count}
}
$resident|Export-Csv "$Results/WorkingSet.csv" -UseQuotes AsNeeded
