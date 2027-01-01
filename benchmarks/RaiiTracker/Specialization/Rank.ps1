#requires -Version 7.2
param([string]$Lab=$PSScriptRoot)
. "$Lab/Policies.ps1"
$ErrorActionPreference='Stop'
$here="$Lab/Results"
$summary=Import-Csv "$here/Summary.csv"|Where-Object {$_.gc -eq 'all' -and $_.mode -eq 'all'}
$api=Import-Csv "$here/Api.csv"|Where-Object {$_.gc -eq 'all' -and $_.mode -eq 'on' -and $_.warm -eq 'Mismatch'}
$native=Import-Csv "$here/Code.csv"|Where-Object {$_.gc -eq 'workstation' -and $_.mode -eq 'native'}
$trace=Import-Csv "$here/Instructions.csv"|Where-Object {$_.gc -eq 'workstation' -and $_.mode -eq 'on' -and $_.warm -eq 'ABThenPair' -and $_.input -eq 'Period3'}
function Format-Delta($x){
    ([double]$x).ToString('+0.00;-0.00;0.00',[cultureinfo]::InvariantCulture)+'%'
}
$report=@(
    '# Batch registration results'
    ''
    'Times are relative to the original B32. Negative values mean less time. Columns through All 171 summarize six runtime configurations. Four deep and Four all use the four-writer suite. BDN covers four JIT environments.'
    ''
    '| ID | Plain | Deep | Poly | ABThenPair | Periodic | Changes | All 171 | Four deep | Four all | BDN |'
    '|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|'
    foreach($row in $summary|Sort-Object {[double]$_.all171}){
        $values=foreach($name in 'plain','deep','poly','ABThenPair','periodic','changes','all171','fourDeep','fourAll','bdn'){Format-Delta $row.$name}
        "| $($row.policy) | "+($values -join ' | ')+" |"
    }
    ''
    '## PGO-on training mismatch and code costs'
    ''
    'The four API columns use all sixteen actual inputs across both GC modes, excluding mixed and identical training. Exact and repeated comparisons are observed counts of recognized constant type tests for TrackRange on Period3 in the independent Workstation PGO-on diagnostic. Native bytes include all tracker methods, then tracker plus the measurement caller. See [measurement details](../README.md) for scope.'
    ''
    '| ID | Track | Discard | Count | Partial | Four APIs | Exact | Repeats | AOT tracker B | AOT with caller B |'
    '|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|'
    foreach($row in $api|Sort-Object {[double]$_.all}){
        $values=foreach($name in 'Track','Discard','Count','Partial','all'){Format-Delta $row.$name}
        $t=$trace|Where-Object policy -eq $row.policy
        $c=$native|Where-Object policy -eq $row.policy
        "| $($row.policy) | "+($values -join ' | ')+" | $($t.exact) | $($t.duplicates) | $($c.trackerB) | $($c.trackerPlusMeasureB) |"
    }
)
if(($report|Where-Object {$_ -match '^\| (?!ID )[A-Z][A-Za-z0-9]* \|'}).Count -ne (2*($policies.Count-1))){throw 'Ranking rows'}
$report|Set-Content "$here/Ranking.md"
$raw=Import-Csv "$here/Evidence.csv" | Where-Object mode -eq on
$metrics=Import-Csv "$here/Stability.csv"
$more=@(
    ''
    '## Periodic families and robustness'
    ''
    'Each periodic family contains 20 cases per runtime configuration. Wins count configurations with a lower geometric mean across all 171 inputs. Flips count sign changes between the two orders out of 1,026 paired cells. Peak identifies the single slowest relative input across configurations. Small changes near zero can easily reverse sign.'
    ''
    '| ID | Sync | Async | Mixed | Defer | Stress | Wins | Flips | Peak | Increase |'
    '|---|---:|---:|---:|---:|---:|---:|---:|---|---:|'
    foreach($row in $summary|Sort-Object {[double]$_.periodic}){
        $values=foreach($name in 'syncPeriod','asyncPeriod','mixPeriod','deferPeriod','traps'){Format-Delta $row.$name}
        $s=$metrics|Where-Object policy -eq $row.policy
        "| $($row.policy) | "+($values -join ' | ')+" | $($s.wins) | $($s.orderFlips) | $($s.worstGC) $($s.worstMode) $($s.worstInput) | $(Format-Delta $s.worstPct) |"
    }
    ''
    '## Observed PGO-on tests and JIT method bytes'
    ''
    'Totals over two collectors, two diagnostic training profiles and eight batches of 32 items each. A repeat is an extra recognized comparison against the same target in one item. JIT sizes are the minimum and maximum total latest tracker bytes across those four diagnostic processes.'
    ''
    '| ID | Exact | Repeats | Items with repeats | Class calls | Interface calls | Min JIT B | Max JIT B |'
    '|---|---:|---:|---:|---:|---:|---:|---:|'
    foreach($g in $raw |Group-Object policy){
        if($g.Count -ne 4){throw "Incomplete group $($g.Name)"}
        $values=foreach($name in 'exact','duplicates','objects','classes','interface'){($g.Group|Measure-Object $name -Sum).Sum}
        $sizes=$g.Group|Measure-Object trackerB -Minimum -Maximum
        "| $($g.Name) | "+($values -join ' | ')+" | $($sizes.Minimum) | $($sizes.Maximum) |"
    }
)
$more|Add-Content "$here/Ranking.md"
