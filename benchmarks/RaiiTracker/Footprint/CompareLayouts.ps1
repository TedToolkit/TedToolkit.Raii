#requires -Version 7.2
param([string]$Results="$PSScriptRoot/Results",[int[]]$Pads=@(4,37),[string]$Stage='Confirm',
    [string]$Reference='Mix48',[string]$Candidate='Mix52',[string]$PadRoot=$Results)
$ErrorActionPreference='Stop'
$dirs=@($Results)+@($Pads|ForEach-Object {"$PadRoot/Pad$_"})
$ids=@(Import-Csv "$($dirs[1])/${Stage}Rank.csv"|Select-Object -ExpandProperty id -Unique)
function Get-GeometricDelta([double[]]$Pct){
    $sum=0.0
    foreach($val in $Pct){$sum+=[Math]::Log(1+$val/100)}
    [Math]::Round(100*([Math]::Exp($sum/$Pct.Length)-1),3)
}
$records=foreach($dir in $dirs){
    $pad=if($dir -eq $Results){0}else{[int](Split-Path $dir -Leaf).Substring(3)}
    $links=Import-Csv "$dir/Linked.csv"|Where-Object copy -eq 1
    $targets=Import-Csv "$dir/Layout.csv"|Where-Object copy -eq 1
    $rows=Import-Csv "$dir/${Stage}Rank.csv"
    $detail=Import-Csv "$dir/${Stage}Comparison.csv"
    foreach($gc in 'server','workstation'){
        $link=@{}; $target=@{}
        foreach($x in ($links|Where-Object gc -eq $gc)){$link[$x.id]=$x}
        foreach($x in ($targets|Where-Object gc -eq $gc)){$target[$x.id]=$x}
        $loop=@{}
        foreach($v in ($detail|Where-Object gc -eq $gc)){
            if($v.test -in 'Track','Discard','Count'){
                $key="$($v.id)/$($v.reference)/$($v.input)"
                $loop[$key]+=@([double]$v.deltaPct)
            }
        }
        foreach($x in ($rows|Where-Object gc -eq $gc)){
            $id=$x.id
            if($id -notin $ids -or $x.reference -notin 'SplitLocal',$Reference){continue}
            $metrics=foreach($shape in 'Sync','Async','Reverse','Random','Tail31'){
                $a=$loop["$id/$($x.reference)/$shape"]
                if($a.Count -ne 3){throw "$id $shape"}
                Get-GeometricDelta $a
            }
            $code=$link[$id]
            $rva=$target[$id].rangeRva
            "$pad,$gc,$id,$($x.reference),$rva,$($code.rangeBytes),$($code.trackerBytes),$($x.plain),$($x.first),$($x.poly),$($x.spill),$($x.scan),$($x.four),$($x.score),$($metrics -join ',')"
        }
    }
}
@('pad,gc,id,reference,rangeRva,rangeBytes,trackerBytes,plain,first,poly,spill,scan,four,score,sync,async,reverse,random,tail31')+$records|Set-Content "$Results/Sensitivity.csv"
$groups=Import-Csv "$Results/Sensitivity.csv"|Group-Object id,reference
if($groups.Count -ne $ids.Count*2){throw 'Missing references'}
$summary=foreach($group in $groups){
    $x=$group.Group
    $server=$x|Where-Object gc -eq server
    $ws=$x|Where-Object gc -eq workstation
    if($x.Count -ne 2*$dirs.Count -or @($server.rangeRva|Sort-Object -Unique).Count -ne $dirs.Count){throw "Check layouts $($group.Name)"}
    $times=[double[]]$server.plain
    $spread=$times|Measure-Object -Minimum -Maximum
    $metrics=foreach($metric in 'first','poly','spill','scan','four','score'){Get-GeometricDelta $x.$metric}
    "$($x[0].id),$($x[0].reference),$($x[0].trackerBytes),$(Get-GeometricDelta $times),$($spread.Minimum),$($spread.Maximum),$(Get-GeometricDelta $ws.plain),$($metrics -join ',')"
}
@('id,reference,bytes,serverPlain,bestPlain,worstPlain,workstationPlain,first,poly,spill,scan,four,score')+$summary|Set-Content "$Results/AcrossLayouts.csv"

# Compare all linked instruction operands, including RIP-relative data references.
$changes=foreach($dir in $dirs){
    $listing=Get-Content "$dir/Native.asm.txt"
    foreach($gc in 'server','workstation'){
        $loop=@{}
        foreach($id in $Reference,$Candidate){
            $header=@($listing -like "; $gc $id RVA *")
            if($header.Count -ne 1){throw "Missing listing for $gc $id"}
            $start=[array]::IndexOf($listing,$header[0])+1
            $end=$start
            while($end -lt $listing.Count -and $listing[$end].StartsWith('+')){$end++}
            $loop[$id]=$listing[$start..($end-1)]
        }
        $rva=$header[0].Split(' ')[4]
        foreach($i in 0..([Math]::Max($loop[$Reference].Count,$loop[$Candidate].Count)-1)){
            $before=$loop[$Reference][$i]
            $after=$loop[$Candidate][$i]
            if($before -cne $after){
                [pscustomobject]@{gc=$gc;"$($Candidate.ToLowerInvariant())Rva"=$rva;ordinal=$i+1;($Reference.ToLowerInvariant())=$before;($Candidate.ToLowerInvariant())=$after}
            }
        }
    }
}
$changes|Export-Csv "$Results/OperandChanges.csv" -UseQuotes AsNeeded
