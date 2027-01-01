# Verify full rotations separately from the exploratory screens.
param([string]$Results="$PSScriptRoot/Results")
$ErrorActionPreference='Stop'
function Get-MedianValue([double[]]$Data){
    [array]::Sort($Data)
    ($Data[($Data.Length-1) -shr 1]+$Data[$Data.Length -shr 1])/2
}
$images=Import-Csv "$Results/ProductionImages.csv"
if($images.Count -ne 512 -or @($images.mainThreadMask|Sort-Object -Unique).Count -ne 1){throw 'Wrong timing processor or image count'}
foreach($group in ($images|Group-Object gc,id)){
    if(@($group.Group.position|Sort-Object -Unique).Count -ne 16){throw "Position bias $($group.Name)"}
}
$rows=Import-Csv "$Results/JitBlocks.csv"|Where-Object test -eq plain
if($rows.Count -ne 4*18*3*3){throw 'Incomplete JIT comparison'}
$summary=foreach($group in ($rows|Group-Object mode,api)){
    $data=$group.Group
    $permutations=@($data|Group-Object first)
    if($permutations.Count -ne 6 -or ($permutations|Where-Object Count -ne 9)){throw "Unbalanced $($group.Name)"}
    foreach($reference in 'Before','Mix48'){
        $pairs=foreach($block in ($data|Group-Object block)){
            $a=$block.Group|Where-Object id -eq $reference
            $b=$block.Group|Where-Object id -eq Package
            if($a.Count -ne 1 -or $b.Count -ne 1){throw "Missing pair $($group.Name)"}
            [pscustomobject]@{old=[double]$a.ns;new=[double]$b.ns;ratio=[double]$b.ns/[double]$a.ns}
        }
        $wins=@($pairs|Where-Object ratio -lt 1).Count
        $delta=[Math]::Round(100*(Get-MedianValue $pairs.ratio)-100,3)
        "$($data[0].mode),$($data[0].api),$reference,$(Get-MedianValue $pairs.old),$(Get-MedianValue $pairs.new),$delta,$wins"
    }
}
@('mode,api,reference,referenceNs,ns,medianPct,wins')+$summary|Set-Content "$Results/JitApi.csv"
