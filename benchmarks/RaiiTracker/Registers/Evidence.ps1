#requires -Version 7.2
param([Parameter(Mandatory)][string]$Root,[string]$Results="$PSScriptRoot/Results")
$ErrorActionPreference='Stop'
$out=(Resolve-Path $Root).Path
$tests=foreach($name in 'TedToolkit.Raii.Tests-net11.0','Cross-net8.0','Cross-net9.0','Cross-net10.0','Cross-net11.0'){
    $reports=@(Get-ChildItem "$out/$name" -Filter '*.tunit-report.json')
    if($reports.Count -ne 1){throw "Expected one TUnit report in $name"}
    $run=Get-Content $reports[0].FullName -Raw|ConvertFrom-Json
    $counts=$run.summary
    if(!$counts.total -or $counts.total -ne $counts.passed -or $counts.flaky){throw $name}
    [pscustomobject]@{suite=$name;runtime=$run.runtimeVersion;tunit=$run.tunitVersion;passed=$counts.passed;total=$counts.total}
}
$tests|Export-Csv "$Results/Tests.csv" -UseQuotes AsNeeded
$smoke=foreach($version in 8..11){
    $tfm="net$version.0"
    $message=Get-Content "$out/smoke/$tfm/Smoke/test.log" -Raw
    if($message -notmatch "^PASS $version\.0\.\d+ dynamic=False "){throw $tfm}
    $message.Trim()
}
$smoke|Set-Content "$Results/Smoke.txt"
$rounds=foreach($mode in 'workstation-off','workstation-on','server-off','server-on'){
    $rows=Import-Csv "$out/Bench/$mode/paired.csv"
    $groups=@($rows|Group-Object shape)
    if($groups.Count -ne 7 -or ($groups|Where-Object Count -ne 9)){throw "Incomplete BenchmarkDotNet run $mode"}
    $rows|Select-Object @{Name='mode';Expression={$mode}},*
}
$rounds|Export-Csv "$Results/BenchRounds.csv" -UseQuotes AsNeeded
if($env:RAII_HOT -eq '1'){return}
$registers=Import-Csv "$Results/Registers.csv"
$reuse=$env:RAII_REUSE -eq '1'
$expectedImages=if($reuse){52}else{62}
$positions=if($reuse){64}else{36}
foreach($gc in 'server','workstation'){
    $images=@($registers|Where-Object gc -eq $gc)
    if($images.Count -ne $expectedImages){throw "Missing $gc image"}
    foreach($pair in ($images|Group-Object policy)){
        if($pair.Count -ne 2 -or $pair.Group[0].rangeSHA256 -ne $pair.Group[1].rangeSHA256){throw $pair.Name}
    }
    $balanced=Import-Csv "$Results/Balanced/FreshImages.csv"|Where-Object gc -eq $gc
    $groups=@($balanced|Group-Object id,order)
    if($groups.Count -ne $positions -or ($groups|Where-Object Count -ne 2)){throw "Unbalanced $gc launches"}
}
$hashes=@{}
foreach($trial in 'Shipping','Fresh','Balanced/Fresh'){
    foreach($sample in (Import-Csv "$Results/${trial}Memory.csv")){
        $key=$sample.mode+'/'+$sample.id
        if($trial -eq 'Shipping' -and $sample.trial -eq 1){$hashes[$key]=$sample.sha256}
        if($sample.ownerBytes -ne 72 -or $hashes[$key] -ne $sample.sha256){throw "$trial $key"}
    }
    $alloc=Import-Csv "$Results/${trial}Cells.csv"|Where-Object {$_.test -eq 'warm' -and [double]$_.medianBytes -ne 0}
    if($alloc){throw "Warm allocation in $trial"}
}
