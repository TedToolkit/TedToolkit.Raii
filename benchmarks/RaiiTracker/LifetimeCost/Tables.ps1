#requires -Version 7.2
$ErrorActionPreference='Stop'
$results="$PSScriptRoot/Results"
function Get-MedianValue([double[]]$values){
    if(!$values.Count){throw 'Missing observations'}
    [array]::Sort($values)
    $i=$values.Count -shr 1
    if($values.Count % 2){return $values[$i]}
    ($values[$i-1]+$values[$i])/2
}
function Format-Percent($value){
    if("$value" -eq ''){return '—'}
    ([double]$value).ToString('+0.00;-0.00;0.00',[cultureinfo]::InvariantCulture)+'%'
}
function Write-Comparison {
    '# Tracker comparisons'
    ''
    'Negative percentages indicate lower elapsed time against 3dcff69. [Method and candidate definitions](../README.md).'
    ''
    '## Screen across all six configurations'
    ''
    '| Candidate | Lifetime 0–32 | Lifetime 64+ | Release 4,096 | Lifetime 4,096 | Cold batch | Sustained | With drain |'
    '|---|---:|---:|---:|---:|---:|---:|---:|'
    foreach($row in Import-Csv "$results/Screen/Summary.csv" | Where-Object mode -eq all | Sort-Object policy){
        $columns=foreach($name in 'small32','large64','release4096','total4096','cold','stress','drained'){Format-Percent $row.$name}
        "| $($row.policy) | $($columns -join ' | ') |"
    }
    ''
    '## Paired cold registration'
    ''
    'The inner clock covers the 128-owner blocks. Partial includes cleanup initiated by a getter. Each row aggregates the same input across four JIT configurations.'
    ''
    '| Input | Discard spare array | Trim spare array (Package) | Trim and split synchronous release (Mix9) |'
    '|---|---:|---:|---:|'
    $sets=foreach($stage in 'Drop','Bench','Best'){
        Import-Csv "$results/$stage/Paired.csv" | Where-Object mode -ne all | Select-Object *,@{Name='study';Expression={$stage}}
    }
    foreach($shape in $sets.shape | Sort-Object -Unique){
        $cells=foreach($study in 'Drop','Bench','Best'){
            $items=@($sets | Where-Object {$_.study -eq $study -and $_.shape -eq $shape})
            if($items.Count -ne 4){throw "Incomplete $study $shape"}
            $logs=$items|ForEach-Object {[Math]::Log(1+[double]$_.ratioPct/100)}
            Format-Percent (100*([Math]::Exp(($logs|Measure-Object -Average).Average)-1))
        }
        "| $shape | $($cells -join ' | ') |"
    }
    ''
    '## Fresh processes'
    ''
    'Warm and writers use the median across three launches of each 16-shape comparison. Working set and heap differences are differences of seven post-drain medians. The JIT column uses observed bodies and AOT uses the method map. All memory and body sizes are bytes.'
    ''
    '| Configuration | Warm | Four writers | Owner + holder | Heap delta | Working set delta | Before bodies | Package bodies |'
    '|---|---:|---:|---:|---:|---:|---:|---:|'
    $memory=Import-Csv "$results/Memory.csv"
    $code=Import-Csv "$results/Code.csv"
    $repeat=Import-Csv "$results/Repeat.csv" | Where-Object input -eq all
    foreach($mode in $memory.mode | Sort-Object -Unique){
        $a=@($memory | Where-Object {$_.mode -eq $mode -and $_.policy -eq 'Before'})
        $b=@($memory | Where-Object {$_.mode -eq $mode -and $_.policy -eq 'Package'})
        $cells=foreach($test in 'warm','writers'){
            $values=@($repeat | Where-Object {$_.mode -eq $mode -and $_.test -eq $test})
            if($values.Count -ne 3){throw "Incomplete repeats $mode"}
            Format-Percent (Get-MedianValue $values.pct)
        }
        if($a.Count -ne 7 -or $b.Count -ne 7){throw "Incomplete memory $mode"}
        $delta=foreach($key in 'heap','workingSet'){(Get-MedianValue $b.$key)-(Get-MedianValue $a.$key)}
        $bodies=foreach($id in 'Before','Package'){($code|Where-Object {$_.mode -eq $mode -and $_.policy -eq $id}).bodyBytes}
        "| $mode | $($cells -join ' | ') | $(Get-MedianValue $b.ownerWithEntries) | $($delta -join ' | ') | $($bodies -join ' | ') |"
    }
}
Write-Comparison | Set-Content "$results/Comparison.md"
