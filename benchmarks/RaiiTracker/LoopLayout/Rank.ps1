#requires -Version 7.2
$ErrorActionPreference='Stop'
$here="$PSScriptRoot/Results"
$summary=Import-Csv "$here/Summary.csv"|Where-Object {$_.gc -eq 'all' -and $_.mode -eq 'all'}
$api=Import-Csv "$here/Api.csv"|Where-Object {$_.gc -eq 'all' -and $_.mode -eq 'on' -and $_.warm -eq 'Mismatch'}
$native=Import-Csv "$here/Code.csv"|Where-Object {$_.gc -eq 'workstation' -and $_.mode -eq 'native'}
$trace=Import-Csv "$here/Instructions.csv"|Where-Object {$_.gc -eq 'workstation' -and $_.mode -eq 'on' -and $_.api -eq 'Track' -and $_.input -eq 'Period3'}
function Format-Delta($x){
    ([double]$x).ToString('+0.00;-0.00;0.00',[cultureinfo]::InvariantCulture)+'%'
}
$report=@(
    '# Batch registration results'
    ''
    'Times are relative to production B32. Negative values mean less time. Columns through All 103 summarize six runtime configurations. Four deep and Four all use the four-writer suite. BDN covers four JIT environments.'
    ''
    '| ID | Plain | Deep | Poly | ABThenPair | Periodic | Changes | All 103 | Four deep | Four all | BDN |'
    '|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|'
    foreach($row in $summary|Sort-Object {[double]$_.all103}){
        $values=foreach($name in 'plain','deep','poly','ABThenPair','periodic','changes','all103','fourDeep','fourAll','bdn'){Format-Delta $row.$name}
        "| $($row.policy) | "+($values -join ' | ')+" |"
    }
    ''
    '## PGO-on training mismatch and code costs'
    ''
    'The four API columns use all twelve actual inputs across both GC modes, excluding mixed and identical training. Instructions and indirect increments are dynamic counts for TrackRange on Period3 in the independent Workstation PGO-on diagnostic. Native bytes include all tracker methods, then tracker plus the measurement caller. See [measurement details](../README.md) for scope.'
    ''
    '| ID | Track | Discard | Count | Partial | Four APIs | Instructions | Indirect inc | AOT tracker B | AOT with caller B |'
    '|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|'
    foreach($row in $api|Sort-Object {[double]$_.all}){
        $values=foreach($name in 'Track','Discard','Count','Partial','all'){Format-Delta $row.$name}
        $t=$trace|Where-Object policy -eq $row.policy
        $c=$native|Where-Object policy -eq $row.policy
        "| $($row.policy) | "+($values -join ' | ')+" | $($t.instructions) | $($t.increments) | $($c.trackerB) | $($c.trackerPlusMeasureB) |"
    }
)
if(($report|Where-Object {$_ -match '^\| (B|[A-Z]\d+b?) \|'}).Count -ne 86){throw 'Ranking rows'}
$report|Set-Content "$here/Ranking.md"
