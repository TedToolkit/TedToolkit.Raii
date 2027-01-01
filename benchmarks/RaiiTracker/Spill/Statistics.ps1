#requires -Version 7.2
# Summarize independent process blocks. A timed round within a process is not a new replicate.
param([string]$Results="$PSScriptRoot/Results")
$ErrorActionPreference='Stop'
function Get-MedianValue([double[]]$Numbers){
    [array]::Sort($Numbers)
    ($Numbers[($Numbers.Length-1) -shr 1]+$Numbers[$Numbers.Length -shr 1])/2
}
function Get-GroupName($Row){
    if($Row.test -notin 'Track','Discard','Count'){return $Row.test}
    if($Row.input -eq 'Plain'){return 'plain'}
    if($Row.input -like 'First*'){return 'first'}
    if($Row.input -eq 'P16x32'){return 'poly'}
    'other'
}
$times=@{}
$groups=@{}
foreach($row in Import-Csv "$Results/ProductionCells.csv"){
    $cell="$($row.test)/$($row.input)"
    $key="$($row.gc)/$($row.block)/$($row.id)/$cell"
    $times.Add($key,[double]$row.ns)
    if($row.id -ne 'Before' -or $row.gc -ne 'server' -or $row.block -ne '0'){continue}
    if($row.test -eq 'size' -and $row.input -notin 33,129,4096){continue}
    $groups[(Get-GroupName $row)]+= @($cell)
}
$blocks=if($env:RAII_RANGE -eq '1'){16}elseif($env:RAII_FOOTPRINT -eq '1'){14}else{12}
if($times.Count -ne 2*$blocks*$blocks*80 -or $groups.Count -ne 16){throw 'Incomplete production matrix'}
$blockRows=foreach($gc in 'server','workstation'){
    foreach($i in 0..($blocks-1)){
        foreach($group in ($groups.Keys|Sort-Object)){
            $logs=@{}
            foreach($id in 'Before','Copy_Before','Package','Copy_Package'){
                $total=0.0
                foreach($cell in $groups[$group]){
                    $total+=[Math]::Log($times["$gc/$i/$id/$cell"])
                }
                $logs[$id]=$total/$groups[$group].Count
            }
            $ab=[Math]::Exp(($logs.Package+$logs.Copy_Package-$logs.Before-$logs.Copy_Before)/2)
            $aa=[Math]::Exp($logs.Copy_Before-$logs.Before)
            $bb=[Math]::Exp($logs.Copy_Package-$logs.Package)
            "$gc,$group,$i,$ab,$aa,$bb"
        }
    }
}
@('gc,test,block,ratio,controlRatio,replicaRatio')+$blockRows|Set-Content "$Results/Blocks.csv"
$summary=foreach($g in (Import-Csv "$Results/Blocks.csv"|Group-Object gc,test)){
    $v=$g.Group
    $ratios=[double[]]$v.ratio
    [array]::Sort($ratios)
    $wins=@($ratios|Where-Object {$_ -lt 1}).Count
    $aa=@($v.controlRatio|ForEach-Object {[Math]::Abs([double]$_-1)})
    $bb=@($v.replicaRatio|ForEach-Object {[Math]::Abs([double]$_-1)})
    $values=@((Get-MedianValue $ratios)-1; $ratios[2]-1; $ratios[-3]-1; Get-MedianValue $aa; Get-MedianValue $bb)
    "$($v[0].gc),$($v[0].test),$wins,$(($values|ForEach-Object {[Math]::Round(100*$_,2)}) -join ',')"
}
$upper=switch($blocks){16{'fourteenthPct'} 14{'twelfthPct'} 12{'tenthPct'}}
@("gc,test,wins,pairedPct,thirdPct,$upper,medianAbsoluteAaPct,medianAbsoluteBbPct")+$summary|Set-Content "$Results/Spread.csv"
$overlap=foreach($g in (Import-Csv "$Results/ProductionTeam.csv"|Where-Object group -eq four|Group-Object gc,{$_.id -replace '^Copy_',''},shape)){
    $rows=$g.Group
    if($rows.Count -ne 2*$blocks*24){throw $g.Name}
    $active=@($rows|Where-Object {[double]$_.overlapFraction -gt 0})
    "$($g.Name.Replace(', ',',')),$($rows.Count),$($active.Count),$(Get-MedianValue $rows.overlapFraction),$(Get-MedianValue $rows.ns),$(Get-MedianValue $active.ns)"
}
@('gc,id,shape,rounds,overlapping,medianFraction,medianNs,overlapOnlyNs')+$overlap|Set-Content "$Results/Overlap.csv"
