# Repeat the paired cold benchmarks in reverse mode order without concurrent AOT work.
param([Parameter(Mandatory)][string]$Final,[string]$Results="$PSScriptRoot/Results",[long]$Affinity=0x154500)
$ErrorActionPreference='Stop'
$root=(Resolve-Path $Final).Path
$out=(New-Item -ItemType Directory "$root/repeat-bdn").FullName
$dest=(New-Item -ItemType Directory -Force "$Results/Repeat").FullName
$env:DOTNET_TC_CallCountingDelayMs='0'
$env:DOTNET_TieredCompilation='1'
$proc=[Diagnostics.Process]::GetCurrentProcess()
$old=$proc.ProcessorAffinity
try{
    $proc.ProcessorAffinity=[intptr]$Affinity
    $pairs=foreach($key in 'workstation-on','server-on','workstation-off','server-off'){
        $gc,$mode=$key.Split('-')
        $env:DOTNET_TieredPGO=[int]($mode -eq 'on')
        $dir=(New-Item -ItemType Directory "$out/Bench/$key").FullName
        dotnet exec --runtimeconfig "$root/net11.0/$gc/$mode/blend/mode.json" "$root/host/Bench.dll" $dir $gc $mode Package *> "$dir/run.log"
        if($LASTEXITCODE){throw $key}
        Write-Host "$(Get-Date -Format T) Repeat $key"
        Import-Csv "$dir/paired.csv"|Select-Object @{Name='mode';Expression={$key}},*
    }
    if($pairs.Count -ne 252){throw 'Expected 252 paired observations'}
    $pairs|Export-Csv "$dest/BenchRounds.csv" -UseQuotes AsNeeded
    dotnet "$root/bench-analysis/Analysis.dll" $out Bench $dest
    if($LASTEXITCODE){throw 'Repeat analysis'}
}finally{$proc.ProcessorAffinity=$old}
