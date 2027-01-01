# Ensure the JIT follow-up did not change the mapped Native AOT tracker methods.
param([string]$BaseRoot,[string]$DirectRoot,[string]$Results)
$ErrorActionPreference='Stop'
& "$PSScriptRoot/../Registers/Evidence.ps1" $DirectRoot -Results $Results
$checks=foreach($gc in 'server','workstation'){
    foreach($id in 'Package','Copy_Package'){
        $rel="single/$id/net11.0/$gc/native"
        $a=Get-Content "$BaseRoot/$rel/tracker.txt"
        $b=Get-Content "$DirectRoot/$rel/tracker.txt"
        if(!$a -or (Compare-Object $a $b)){throw "Method changes $gc $id"}
        $copy=if($id -eq 'Package'){1}else{2}
        $hashes=foreach($dir in "$Results/..",$Results){
            $row=@(Import-Csv "$dir/Linked.csv"|Where-Object {$_.gc -eq $gc -and $_.copy -eq $copy -and $_.id -eq 'Package'})
            if($row.Count -ne 1){throw $dir}
            $row[0].rangeSHA256
        }
        if($hashes[0] -ne $hashes[1]){throw "Linked range $id"}
        "$gc,$id,$($b.Count),$($hashes[0]),$(Get-Content "$DirectRoot/$rel/native.hash")"
    }
}
@('gc,id,identicalMethods,rangeSHA256,imageSHA256')+$checks|Set-Content "$Results/Verified.csv"
$probes=foreach($gc in 'server','workstation'){
    foreach($id in 'Audit','Race'){
        $dir="$DirectRoot/single/$id/net11.0/$gc/native"
        $log=Get-Content "$dir/check.log"
        $line=if($id -eq 'Audit'){'Verified 192 compaction cases'}else{'Retry publication -1 to 1, overwrite trapped = False, retry passed'}
        if($log -notcontains $line -or $log -notcontains 'Package ok'){throw "$id $gc"}
        "$gc,$id,$(Get-Content "$dir/native.hash"),`"$line`""
    }
}
@('gc,probe,sha256,outcome')+$probes|Set-Content "$Results/Probes.csv"
