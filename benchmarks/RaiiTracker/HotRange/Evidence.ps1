param([string]$Final,[string]$Results="$PSScriptRoot/Results",[string]$Winner='SplitLocal')
$ErrorActionPreference='Stop'
& "$PSScriptRoot/../SlotReuse/Paths.ps1" -Results $Results -HotRange
& "$PSScriptRoot/../Registers/Evidence.ps1" $Final -Results $Results
$probes=foreach($gc in 'server','workstation'){
    foreach($id in 'Audit','Race'){
        $path="$Final/single/$id/net11.0/$gc/native"
        $line=if($id -eq 'Audit'){'Verified 192 compaction cases'}else{'Retry publication -1 to 1, overwrite trapped = False, retry passed'}
        $log=Get-Content "$path/check.log"
        if($log -notcontains $line -or $log -notcontains 'Package ok'){throw "$id $gc"}
        "$gc,$id,$(Get-Content "$path/native.hash"),`"$line`""
    }
}
@('gc,probe,sha256,outcome')+$probes|Set-Content "$Results/Probes.csv"
$code=Import-Csv "$Results/Linked.csv"
if($code.Count -ne 152){throw 'Incomplete standalone publishes'}
foreach($group in ($code|Group-Object gc,id)){
    if($group.Count -ne 2 -or $group.Group[0].rangeSHA256 -ne $group.Group[1].rangeSHA256){throw $group.Name}
}
foreach($gc in 'server','workstation'){
    $copies=@($code|Where-Object {$_.gc -eq $gc -and $_.id -in $Winner,'Package'})
    if($copies.Count -ne 4 -or @($copies.textSHA256|Sort-Object -Unique).Count -ne 1){throw "Changed production code in $gc"}
}
$expected=@{ScreenImages=272;ConfirmImages=288;LayoutImages=160;ProductionImages=200;ProductionCells=17400;Jit=4620}
foreach($entry in $expected.GetEnumerator()){
    if(@(Import-Csv "$Results/$($entry.Key).csv").Count -ne $entry.Value){throw $entry.Key}
}
function Get-Middle([double[]]$Series){
    [array]::Sort($Series)
    ($Series[($Series.Length-1) -shr 1]+$Series[$Series.Length -shr 1])/2
}
$shared=foreach($mode in 'server-native','workstation-native','server-off','server-on','workstation-off','workstation-on'){
    $rows=Import-Csv "$Final/Final/$mode/hot.csv"
    $groups=@($rows|Group-Object shape,api,id)
    if($groups.Count -ne 165){throw $mode}
    foreach($g in $groups){
        if($g.Count -ne 24){throw $g.Name}
        $x=$g.Group[0]
        "$mode,$($x.id),$($x.api),$($x.shape),$(Get-Middle $g.Group.ns),$(Get-Middle $g.Group.bytes)"
    }
}
@('mode,id,api,shape,ns,bytes')+$shared|Set-Content "$Results/Shared.csv"
$partial=foreach($mode in 'server-native','workstation-native','server-off','server-on','workstation-off','workstation-on'){
    $groups=@(Import-Csv "$Final/Final/$mode/partial.csv"|Group-Object id,api)
    if($groups.Count -ne 15){throw $mode}
    foreach($g in $groups){
        if($g.Count -ne 24){throw $g.Name}
        $x=$g.Group[0]
        "$mode,$($x.id),$($x.api),$(Get-Middle $g.Group.ns),$(Get-Middle $g.Group.bytes)"
    }
}
@('mode,id,api,ns,bytes')+$partial|Set-Content "$Results/Partial.csv"
$memory=Import-Csv "$Results/ProductionImages.csv"
$median=foreach($group in ($memory|Group-Object gc,{$_.id -replace '^Copy_',''})){
    $x=$group.Group
    $gc=$x[0].gc
    $id=$x[0].id -replace '^Copy_',''
    $values=foreach($field in 'ownerBytes','heap','workingSet','privateBytes'){
        Get-Middle $x.$field
    }
    "$gc,$id,$($x.Count),$($values -join ',')"
}
@('gc,id,count,ownerBytes,heap,workingSet,privateBytes')+$median|Set-Content "$Results/Resident.csv"
$warmed=Import-Csv "$Results/Warm.csv"
$pairs=foreach($group in ($warmed|Group-Object mode,api,shape)){
    $a=@($group.Group|Where-Object id -eq 'Before'|Sort-Object block)
    $b=@($group.Group|Where-Object id -eq 'Package'|Sort-Object block)
    if($a.Count -ne 4 -or $b.Count -ne 4){throw $group.Name}
    $delta=foreach($i in 0..3){
        if($a[$i].block -ne $i -or $b[$i].block -ne $i){throw $group.Name}
        (100*[double]$b[$i].ns/[double]$a[$i].ns)-100
    }
    "$($a[0].mode),$($a[0].api),$($a[0].shape),$([Math]::Round((Get-Middle $delta),2))"
}
if($pairs.Count -ne 216){throw 'Missing warmed controls'}
@('mode,api,shape,vsM4Pct')+$pairs|Set-Content "$Results/WarmSummary.csv"
