param([string]$Root,[string]$Final,[string]$Results="$PSScriptRoot/Results")
$ErrorActionPreference='Stop'
$foot=$env:RAII_FOOTPRINT -eq '1'
$refs=if($foot){'Before','SplitLocal','M4','L2','G5','Legacy'}else{'Before','M4','L2','G5','Legacy'}
if($env:RAII_RANGE -eq '1'){$refs+='Mix48'}
$policies=1+$refs.Count
$blocks=2*$policies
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
$code=Import-Csv "$Results/Linked.csv"|Where-Object id -notin @('Audit','Race')
foreach($group in ($code|Group-Object gc,id)){
    if($group.Count -ne 2 -or $group.Group[0].rangeSHA256 -ne $group.Group[1].rangeSHA256){throw $group.Name}
}
function Get-Middle([double[]]$Series){
    [array]::Sort($Series)
    ($Series[($Series.Length-1) -shr 1]+$Series[$Series.Length -shr 1])/2
}
$shared=foreach($mode in 'server-native','workstation-native','server-off','server-on','workstation-off','workstation-on'){
    $rows=Import-Csv "$Final/Final/$mode/hot.csv"
    $groups=@($rows|Group-Object shape,api,id)
    if($groups.Count -ne $policies*33){throw $mode}
    foreach($g in $groups){
        if($g.Count -ne 24){throw $g.Name}
        $x=$g.Group[0]
        "$mode,$($x.id),$($x.api),$($x.shape),$(Get-Middle $g.Group.ns),$(Get-Middle $g.Group.bytes)"
    }
}
@('mode,id,api,shape,ns,bytes')+$shared|Set-Content "$Results/Shared.csv"
$memory=Import-Csv "$Results/ProductionImages.csv"
if($memory.Count -ne 2*$blocks*$blocks){throw "Expected $blocks complete blocks per collector"}
$median=foreach($group in ($memory|Group-Object gc,{$_.id -replace '^Copy_',''})){
    $x=$group.Group
    if($x.Count -ne 2*$blocks){throw $group.Name}
    $gc=$x[0].gc
    $id=$x[0].id -replace '^Copy_',''
    $values=foreach($field in 'ownerBytes','heap','workingSet','privateBytes'){
        Get-Middle $x.$field
    }
    "$gc,$id,$($x.Count),$($values -join ',')"
}
@('gc,id,count,ownerBytes,heap,workingSet,privateBytes')+$median|Set-Content "$Results/Resident.csv"

$all='server-native','workstation-native','server-off','server-on','workstation-off','workstation-on'
foreach($file in 'team','spill','partial'){
    $data=foreach($mode in $all){
        $lines=Get-Content "$Final/Final/$mode/$file.csv"
        $n=switch($file){team {3*16} spill {13*16} partial {3*24}}
        if($lines.Count -ne 1+$policies*$n){throw "$mode $file"}
        $lines|Select-Object -Skip 1|ForEach-Object {"$mode,$_"}
    }
    @("mode,$($lines[0])")+$data|Set-Content "$Results/Shared-$file.csv"
}
function Get-Percent([double[]]$Ratios){
    [Math]::Round(100*(Get-Middle $Ratios)-100,2)
}
$ordered=foreach($mode in @('control')+$all){
    $dir=if($mode -eq 'control'){"$Root/control"}else{"$Final/Final/$mode"}
    $rows=Import-Csv "$dir/writers.csv"
    if($rows.Count -ne 1024){throw "$mode writers"}
    foreach($group in ($rows|Group-Object input)){
        $items=$group.Group
        if($items.Count -ne 64){throw $group.Name}
        foreach($j in 0..31){
            $a,$b=$items[(2*$j)],$items[(2*$j+1)]
            $expected=if($j%4 -in 0,3){'Before'}else{'Package'}
            if($a.round -ne $j -or $b.round -ne $j -or $a.policy -ne $expected -or $b.policy -eq $expected){throw "$mode $j"}
            $second=[double]$b.ns/$a.ns
            $ratio=if($expected -eq 'Before'){$second}else{1/$second}
            $overlap=$a.overlap -eq 'True' -and $b.overlap -eq 'True'
            "$mode,$($group.Name),$j,$expected,$($a.ns),$($b.ns),$($a.overlap),$($b.overlap),$overlap,$second,$ratio"
        }
    }
}
@('mode,input,round,first,firstNs,secondNs,firstOverlap,secondOverlap,bothOverlap,secondRatio,packageRatio')+$ordered|Set-Content "$Results/WriterPairs.csv"
$stats=foreach($group in (Import-Csv "$Results/WriterPairs.csv"|Group-Object mode,input)){
    $x=$group.Group
    $a=$x|Where-Object first -eq Before
    $b=$x|Where-Object first -eq Package
    $both=@($x|Where-Object bothOverlap -eq True)
    $filtered=if($both.Count){Get-Percent $both.packageRatio}
    "$($x[0].mode),$($x[0].input),$($a.Count),$($b.Count),$(Get-Percent $x.secondRatio),$(Get-Percent $x.packageRatio),$(Get-Percent $a.packageRatio),$(Get-Percent $b.packageRatio),$($both.Count),$filtered"
}
@('mode,input,beforeFirst,packageFirst,secondPct,packagePct,whenSecondPct,whenFirstPct,bothOverlap,overlapOnlyPct')+$stats|Set-Content "$Results/WriterOrder.csv"
$times=@{}
foreach($g in (Import-Csv "$Results/ProductionCells.csv"|Where-Object test -Match '^(private|shared)'|Group-Object gc,{$_.id -replace '^Copy_',''},input,test)){
    if($g.Count -ne 2*$blocks){throw $g.Name}
    $times[$g.Name]=Get-Middle $g.Group.ns
}
$lanes=foreach($g in (Import-Csv "$Results/ProductionLatency.csv"|Group-Object gc,{$_.id -replace '^Copy_',''},shape,group)){
    $x=$g.Group
    $ns=$times[$g.Name]
    if($g.Count -ne 2*$blocks -or !$ns){throw $g.Name}
    "$($g.Name.Replace(', ',',')),$ns,$([Math]::Round(1e9/$ns)),$(Get-Middle $x.p50Ns),$(Get-Middle $x.p95Ns),$(Get-Middle $x.p99Ns)"
}
@('gc,id,shape,group,nsPerBatch,batchesPerSecond,p50Ns,p95Ns,p99Ns')+$lanes|Set-Content "$Results/Lanes.csv"
& "$PSScriptRoot/Statistics.ps1" -Results $Results
$aggregate=foreach($mode in $all){
    $rows=Import-Csv "$Results/Shared.csv"|Where-Object mode -eq $mode
    $set=foreach($r in $rows){
        $key=if($r.shape -eq 'Plain'){'plain'}elseif($r.shape -like 'First*'){'first'}elseif($r.shape -eq 'P16x32'){'poly'}else{'other'}
        "$($r.id),$key,$($r.ns)"
    }
    foreach($file in 'spill','team'){
        $rows=Import-Csv "$Results/Shared-$file.csv"|Where-Object mode -eq $mode
        $set+=@(foreach($g in ($rows|Group-Object id,group,shape)){
            $r=$g.Group[0]
            "$($r.id),$($r.group),$(Get-Middle $g.Group.ns)"
        })
    }
    $logs=@{}
    foreach($g in (@('id,key,time')+$set|ConvertFrom-Csv|Group-Object id,key)){
        $logs[$g.Name]=($g.Group.time|ForEach-Object {[Math]::Log([double]$_)}|Measure-Object -Average).Average
    }
    if($logs.Count -ne $policies*8){throw "Missing shared cells in $mode"}
    foreach($ref in $refs){
        $values=foreach($key in 'plain','first','poly','other','spill','scan','size','shared4'){
            [Math]::Round(100*([Math]::Exp($logs["Package, $key"]-$logs["$ref, $key"])-1),2)
        }
        "$mode,$ref,$($values -join ',')"
    }
}
@('mode,reference,plain,first,poly,other,spill,scan,size,four')+$aggregate|Set-Content "$Results/SharedComparison.csv"
