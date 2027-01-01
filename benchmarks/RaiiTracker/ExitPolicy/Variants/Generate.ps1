#requires -Version 7.2
param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
& "$PSScriptRoot/../../Specialization/Variants/Generate.ps1" $Destination
. "$PSScriptRoot/../Policies.ps1"
$dir=(New-Item -Type Directory -Force "$Destination/ExitPolicy").FullName
function Read-Source($name){(Get-Content "$Destination/$name.g.cs" -Raw).Replace("`r`n","`n")}
function Part([string]$source,[string]$from,[string]$to){
    $i=$source.IndexOf($from,[StringComparison]::Ordinal)
    if($i -lt 0){throw "Missing $from"}
    $j=$source.IndexOf($to,$i,[StringComparison]::Ordinal)
    if($j -le $i){throw "Missing $to"}
    $source.Substring($i,$j-$i)
}
$end='#pragma warning restore RCS1231'
$start='private bool TryTrackRangeCore('
$v1=Read-Source Specialization/V1
$t4=Read-Source Specialization/T4
$q1=Read-Source Specialization/Q1
$dispatch=Part $v1 $start 'private bool OptimizedRange('
$tail=Part $q1 'if (index < chunk.Length && !RemainingLocked' $end
$base=Read-Source B
foreach($id in $policies){
    if($id -in 'B','C'){continue}
    if($id -in 'T4','V1'){
        Copy-Item "$Destination/Specialization/$id.g.cs" $dir -Force
        continue
    }
    if($id -eq 'Fixed'){
        # Minimal change to B32, with no dynamic-code branch or type slots.
        $text=$base.Replace('RaiiTracker','FixedTracker').Replace('processedCount, 32);','processedCount);').Replace(', int chunkSize)',')').Replace('chunkSize','32')
    }else{
        $cold=$id -eq 'Direct'
        $src=if($cold){Read-Source Specialization/X1}else{$t4}
        $core=Part $src $start $end
        $body=$core.Replace($start,'private bool OptimizedRange(')
        if($id -in 'Split','Exit2Split'){
            $index=$body.LastIndexOf('while (index < chunk.Length)')
            if($index -le $body.IndexOf('while (index < chunk.Length)')){throw 'Missing generic suffix'}
            $body=$body.Substring(0,$index)+$tail
        }
        if($id -in 'Exit2','Exit2Split'){
            # Let ABThenPair recover from one conflicting sync key. At the
            # second conflict the slots die, so do not write a replacement.
            foreach($slot in 'lastSync','lastAsync'){
                $before="if (!key.IsCollectible && ($slot is null || ++conflicts == 2)) $slot = key;"
                $after="if (!key.IsCollectible) { if ($slot is null) $slot = key; else conflicts++; }"
                $body=$body.Replace($before,$after)
            }
            $body=$body.Replace('conflicts == 3','conflicts == 2')
            if(($body.Split('conflicts++;').Length -ne 3) -or $body.Contains('++conflicts')){throw 'Conflict policy drift'}
        }
        $name=if($cold){'X1Tracker'}else{'T4Tracker'}
        $text=$src.Replace($core,$dispatch+$body).Replace($name,"$($id)Tracker")
        if(!$text.Contains('RuntimeFeature.IsDynamicCodeSupported') -or !$text.Contains('private bool OptimizedRange(')){throw $id}
    }
    if(!$text.Contains("class $($id)Tracker") -or $text.Contains('chunkSize')){throw "Invalid policy $id"}
    [IO.File]::WriteAllText("$dir/$id.g.cs",$text)
}
