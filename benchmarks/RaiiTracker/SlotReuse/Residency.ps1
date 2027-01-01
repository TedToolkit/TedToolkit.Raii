#requires -Version 7.2
param([string]$Results="$PSScriptRoot/Results",[string[]]$Phases=@('Shipping','Fresh','Balanced/Fresh'))
$ErrorActionPreference='Stop'
function Get-Median([double[]]$Samples){
    [array]::Sort($Samples)
    ($Samples[($Samples.Length-1) -shr 1]+$Samples[$Samples.Length -shr 1])/2
}
$rows=foreach($phase in $Phases){
    foreach($mode in (Import-Csv "$Results/${phase}Memory.csv"|Group-Object mode)){
        $trials=$mode.Group|Group-Object trial
        foreach($field in 'workingSet','privateBytes','heap'){
            foreach($reference in 'Before','G5','Legacy'){
                $copy=if($reference -eq 'Before'){'Twin'}else{$reference+'Twin'}
                $deltas=foreach($trial in $trials){
                    $bytes=@{}
                    foreach($row in $trial.Group){$bytes.Add($row.id,[double]$row.$field)}
                    if($bytes.Count -ne 8){throw "$phase $($mode.Name) $field"}
                    $candidate=($bytes.Package+$bytes.Replica)/2
                    $baseline=($bytes[$reference]+$bytes[$copy])/2
                    [pscustomobject]@{delta=$candidate-$baseline
                        controlAA=[Math]::Abs($bytes[$reference]-$bytes[$copy])
                        candidateAA=[Math]::Abs($bytes.Package-$bytes.Replica)}
                }
                $range=$deltas.delta|Measure-Object -Minimum -Maximum
                [pscustomobject]@{phase=$phase;mode=$mode.Name;field=$field;reference=$reference
                    blocks=$trials.Count;medianDeltaBytes=Get-Median $deltas.delta
                    minDeltaBytes=$range.Minimum;maxDeltaBytes=$range.Maximum
                    medianAbsControlAA=Get-Median $deltas.controlAA
                    medianAbsCandidateAA=Get-Median $deltas.candidateAA}
            }
        }
    }
}
$rows|Export-Csv "$Results/Residency.csv" -UseQuotes AsNeeded
$matched=Import-Csv "$Results/MatchedMemory.csv"
$shipping=Import-Csv "$Results/ShippingMemory.csv"
$pairs=@{L2='Before','Twin';G5='G5','G5Twin';Mix1='Legacy','LegacyTwin';M4='Package','Replica'}
$summary=foreach($gc in 'workstation','server'){
    foreach($policy in 'Mix1','G5','L2','M4'){
        $pair=$matched|Where-Object {$_.gc -eq $gc -and $_.id -in $pairs[$policy]}
        foreach($id in $pairs[$policy]){
            $expected=$shipping|Where-Object {$_.mode -eq "$gc-native" -and $_.id -eq $id -and $_.trial -eq 1}
            $image=$pair|Where-Object id -eq $id
            if($image.Count -ne 8 -or ($image.order|Sort-Object) -join '' -ne '01234567' -or
                ($image|Where-Object sha256 -ne $expected.sha256)){throw "$gc $id"}
        }
        [pscustomobject]@{gc=$gc;policy=$policy;ownerBytes=Get-Median $pair.ownerBytes
            heap=Get-Median $pair.heap;workingSet=Get-Median $pair.workingSet
            privateBytes=Get-Median $pair.privateBytes}
    }
}
$summary|Export-Csv "$Results/MatchedMedian.csv" -UseQuotes AsNeeded
