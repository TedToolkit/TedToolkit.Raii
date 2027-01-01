param([Parameter(Mandatory)][string]$Results)
$ErrorActionPreference='Stop'
$all=foreach($pad in 0,4,13,37,73){
    $dir=if($pad){"$Results/Pad$pad"}else{$Results}
    $linked=Import-Csv "$dir/Linked.csv"
    foreach($row in Import-Csv "$dir/LayoutRank.csv"){
        $pe=$linked|Where-Object {$_.id -eq 'Package' -and $_.gc -eq $row.mode -and $_.copy -eq '1'}
        if(!$pe -or $row.blocks -ne 6){throw "Incomplete layout $pad"}
        $row|Select-Object @{Name='pad';Expression={$pad}},@{Name='rva';Expression={$pe.rva}},core,mode,reference,plain,first,period,poly,score,plainWins,absAA,absBB
    }
}
if($all.Count -ne 40){throw 'Missing layouts'}
$all|Export-Csv "$Results/Sensitivity.csv" -UseQuotes AsNeeded
$groups=foreach($reference in 'FuseTailInline','Mix52'){
    foreach($core in 'P','E','both'){
        foreach($gc in 'workstation','server','both'){
            $rows=@($all|Where-Object {$_.reference -eq $reference -and ($core -eq 'both' -or $_.core -eq $core) -and ($gc -eq 'both' -or $_.mode -eq $gc)})
            $summary=[ordered]@{reference=$reference;core=$core;gc=$gc;cells=$rows.Count;plainWins=@($rows|Where-Object {[double]$_.plain -lt 0}).Count}
            foreach($name in 'plain','first','period','poly','score'){
                $log=0
                foreach($r in $rows){$log+=[Math]::Log(1+[double]$r.$name/100)}
                $summary[$name]=[Math]::Round(100*([Math]::Exp($log/$rows.Count)-1),3)
            }
            [pscustomobject]$summary
        }
    }
}
$groups|Export-Csv "$Results/LayoutSummary.csv" -UseQuotes AsNeeded
