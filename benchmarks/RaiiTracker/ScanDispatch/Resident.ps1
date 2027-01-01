param([string]$Root,[string]$Results)
$ErrorActionPreference='Stop'
function Get-Median([double[]]$data){
    [array]::Sort($data)
    ($data[($data.Length-1) -shr 1]+$data[$data.Length -shr 1])/2
}
$rows=foreach($core in 'P','E'){
    foreach($file in Get-ChildItem "$Root/$core-Resident" -Recurse -Filter image.csv){
        $block,$gc,$id,$position,$mask,$thread,$address,$sha=(Get-Content $file.FullName).Split(',')
        $name,$owner,$heap,$ws,$private=(Get-Content "$($file.DirectoryName)/memory.csv").Split(',')
        $pin=if($core -eq 'P'){16}elseif($gc -eq 'server'){65536}else{16777216}
        if([int]$thread -ne $pin -or $name -ne 'Package' -or $owner -ne '72' -or
           $sha -ne (Get-Content "$Root/single/$id/net11.0/$gc/native/native.hash")){throw $file}
        [pscustomobject]@{core=$core;mode=$gc;block=$block;id=$id;position=$position;pin=$pin
            owner=$owner;heap=[long]$heap;workingSet=[long]$ws;privateBytes=[long]$private}
    }
}
if($rows.Count -ne 768){throw 'Incomplete memory test'}
$rows|Export-Csv "$Results/ResidentRuns.csv" -UseQuotes AsNeeded
$summary=foreach($group in ($rows|Group-Object core,mode)){
    if(@($group.Group|Group-Object id,position|Where-Object Count -ne 12).Count){throw 'Position imbalance'}
    foreach($metric in 'heap','workingSet','privateBytes'){
        $paired=foreach($block in ($group.Group|Group-Object block)){
            $m=@{}
            foreach($r in $block.Group){$m[$r.id]=$r.$metric}
            if($m.Count -ne 4){throw $block.Name}
            $aa=$m.Before-$m.Copy_Before
            $bb=$m.Package-$m.Copy_Package
            $delta=($m.Package+$m.Copy_Package-$m.Before-$m.Copy_Before)/2
            [pscustomobject]@{aa=[math]::Abs($aa);bb=[math]::Abs($bb);delta=$delta}
        }
        $a=$group.Group|Where-Object id -match 'Before$'
        $b=$group.Group|Where-Object id -match 'Package$'
        [pscustomobject]@{core=$group.Group[0].core;mode=$group.Group[0].mode;metric=$metric
            firstSync=Get-Median $a.$metric;package=Get-Median $b.$metric
            pairedBytes=Get-Median $paired.delta;larger=@($paired|Where-Object delta -gt 0).Count
            absAA=Get-Median $paired.aa;absBB=Get-Median $paired.bb;blocks=$paired.Count}
    }
}
$summary|Export-Csv "$Results/ResidentSummary.csv" -UseQuotes AsNeeded
