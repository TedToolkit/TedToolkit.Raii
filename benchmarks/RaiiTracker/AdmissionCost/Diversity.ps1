#requires -Version 7.2
# Break out two-type reuse before interpreting the overall polymorphic score.
param([string]$Lab=$PSScriptRoot)
$ErrorActionPreference='Stop'
$dir="$Lab/Results"
function Get-Delta($Rows,[int]$Expected) {
    if($Rows.Count -ne $Expected){throw "Expected $Expected observations, got $($Rows.Count)"}
    $logs=foreach($row in $Rows){
        $pct=[double]::Parse($row.pct,[Globalization.CultureInfo]::InvariantCulture)
        [math]::Log(1+$pct/100)
    }
    $delta=100*([math]::Exp(($logs|Measure-Object -Average).Average)-1)
    $delta.ToString('F3',[Globalization.CultureInfo]::InvariantCulture)
}
$cases=Import-Csv "$dir/Timings.csv" | Where-Object {$_.suite -eq 'pairs' -and $_.input -match '^P\d+x\d+$'}
$summary=foreach($group in $cases | Group-Object policy){
    foreach($mode in 'off','on','native','all'){
        $rows=@($group.Group|Where-Object {$mode -eq 'all' -or $_.mode -eq $mode})
        $n=if($mode -eq 'all'){36}else{12}
        $fields=[ordered]@{policy=$group.Name;mode=$mode}
        foreach($width in 1,2,4,8,16,32){
            $fields["x$width"]=Get-Delta @($rows|Where-Object {$_.input.EndsWith("x$width")}) $n
        }
        $fields['x4plus']=Get-Delta @($rows|Where-Object {$_.input -match 'x(4|8|16|32)$'}) ($n*4)
        [pscustomobject]$fields
    }
}
$summary | Export-Csv "$dir/Diversity.csv" -UseQuotes AsNeeded
foreach($prefix in '','Server'){
    if(!(Test-Path "$dir/${prefix}Recheck.csv")){continue}
    $trials=foreach($group in Import-Csv "$dir/${prefix}Recheck.csv"|Group-Object policy,trial){
        $rows=$group.Group
        [pscustomobject]@{
            policy=$rows[0].policy
            trial=$rows[0].trial
            all171=Get-Delta $rows 342
            plain=Get-Delta @($rows|Where-Object {$_.input -eq 'Plain'}) 2
            deep=Get-Delta @($rows|Where-Object {$_.input -in 'DeepPair','DeepAsync','P16x1'}) 6
            poly=Get-Delta @($rows|Where-Object {$_.input -match '^P\d+x(2|4|8|16|32)$'}) 60
            x4plus=Get-Delta @($rows|Where-Object {$_.input -match '^P\d+x(4|8|16|32)$'}) 48
        }
    }
    $trials|Export-Csv "$dir/${prefix}Trials.csv" -UseQuotes AsNeeded
}
