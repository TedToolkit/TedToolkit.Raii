#requires -Version 7.2
param([Parameter(Mandatory)][string]$Final,[string]$Results="$PSScriptRoot/Results")
$ErrorActionPreference='Stop'
$base=(Resolve-Path $Final).Path
$parent=[Diagnostics.Process]::GetCurrentProcess()
$old=$parent.ProcessorAffinity
$env:DOTNET_TieredCompilation='1'
$env:DOTNET_TC_CallCountingDelayMs='0'
# Changes in JIT tier and process layout can be larger than timing noise inside
# one host. Re-run the same prebuilt BenchmarkDotNet host in both PGO orders.
try{
    $parent.ProcessorAffinity=if($env:RAII_SUFFIX -eq '1'){[intptr]0xF00000}else{[intptr]0xF0000}
    foreach($trial in 1,2){
        $order=@('on','off')
        if($trial -eq 2){[array]::Reverse($order)}
        foreach($pgo in $order){
            $env:DOTNET_TieredPGO=[int]($pgo -eq 'on')
            $dir=(New-Item -ItemType Directory "$base/Repeat$trial/workstation-$pgo").FullName
            dotnet exec --runtimeconfig "$base/net11.0/workstation/$pgo/blend/mode.json" "$base/host/Bench.dll" $dir workstation $pgo Package *> "$dir/run.log"
            if($LASTEXITCODE){throw $dir}
        }
    }
}finally{$parent.ProcessorAffinity=$old}
$rows=foreach($trial in 0,1,2){
    $folder=if($trial){"Repeat$trial"}else{'Bench'}
    foreach($pgo in 'off','on'){
        foreach($file in 'bulk','paired'){
            $data=Import-Csv "$base/$folder/workstation-$pgo/$file.csv"
            $expected=if($file -eq 'paired'){63}elseif($env:RAII_SUFFIX -eq '1'){90}else{45}
            if($data.Count -ne $expected){throw "$folder $pgo $file"}
            $data|Select-Object @{n='trial';e={$trial}},@{n='pgo';e={$pgo}},*
        }
    }
}
$rows|Export-Csv "$Results/Shipping/WorkstationRounds.csv" -UseQuotes AsNeeded
$summary=foreach($g in ($rows|Group-Object pgo,shape)){
    $ratios=foreach($trial in 0,1,2){
        $values=@($g.Group|Where-Object trial -eq $trial|ForEach-Object {100*([double]$_.candidateNs/[double]$_.beforeNs-1)}|Sort-Object)
        if($values.Count -ne 9){throw $g.Name}
        [math]::Round($values[4],3)
    }
    [pscustomobject]@{pgo=$g.Group[0].pgo;shape=$g.Group[0].shape;original=$ratios[0]
        repeat1=$ratios[1];repeat2=$ratios[2];median=($ratios|Sort-Object)[1]}
}
$summary|Export-Csv "$Results/Shipping/Workstation.csv" -UseQuotes AsNeeded
