#requires -Version 7.2
param([string]$Root,[string[]]$Stages=@('build','check','pairs','writers','bench'),[switch]$Resume)
$ErrorActionPreference='Stop'
$out=(New-Item -ItemType Directory -Force $Root).FullName
$env:DOTNET_TC_CallCountingDelayMs='0'
$env:DOTNET_TieredCompilation='1'
$env:MeasuredVariants="$out/bin/net11.0/Variants.dll"
$hostDir="$out/host"
if($Stages -contains 'build'){
    & "$PSScriptRoot/Observe.ps1" $out config
    dotnet build "$PSScriptRoot/Variants" -c Release --source $out -p:NuGetAudit=false -o "$out/bin/net11.0" *> "$out/build.log"
    if($LASTEXITCODE){throw 'Variants'}
    $hash=(Get-FileHash $env:MeasuredVariants).Hash
    if((Test-Path "$out/net11.0.hash") -and (Get-Content "$out/net11.0.hash")[1] -ne $hash){throw "Use a fresh root for changed candidates"}
    @('Variants',$hash)|Set-Content "$out/net11.0.hash"
    dotnet build "$PSScriptRoot/Native" -c Release --source $out -p:NuGetAudit=false -o $hostDir *> "$out/host.log"
    if($LASTEXITCODE){throw 'Host'}
    foreach($gc in 'workstation','server'){
        & "$PSScriptRoot/../Validation/Publish.ps1" $out -Framework net11.0 -ProjectRoot $PSScriptRoot -Lab -BuildOnly -Offline -Server:($gc -eq 'server')
    }
}
if($Stages -contains 'bench'){
    dotnet build "$PSScriptRoot/Bench" -c Release --source $out -p:NuGetAudit=false -o "$out/bench" *> "$out/bench.log"
    if($LASTEXITCODE){throw 'Bench'}
}
foreach($stage in $Stages|Where-Object {$_ -ne 'build'}){
    foreach($gc in 'workstation','server'){
        foreach($mode in 'off','on','native'){
            if($stage -eq 'bench' -and $mode -eq 'native'){continue}
            $dir="$out/net11.0/$gc/$mode/blend"
            if($Resume -and (Test-Path "$dir/$stage.ok")){continue}
            $env:DOTNET_TieredPGO=[int]($mode -eq 'on')
            $app=if($stage -eq 'bench'){"$out/bench/Bench.dll"}else{"$hostDir/Native.dll"}
            $preference=[Diagnostics.Process]::GetCurrentProcess()
            $mask=$preference.ProcessorAffinity
            try{
                $preference.ProcessorAffinity=[intptr]0x154500
                if($mode -eq 'native'){
                    & "$dir/../Native.exe" $stage $gc $mode $dir *> "$dir/$stage.log"
                }else{
                    dotnet exec --runtimeconfig "$dir/mode.json" $app $stage $gc $mode $dir *> "$dir/$stage.log"
                }
                if($LASTEXITCODE){Get-Content "$dir/$stage.log" -Tail 10;throw "$gc/$mode/$stage"}
            }finally{$preference.ProcessorAffinity=$mask}
            Get-Date -Format o|Set-Content "$dir/$stage.ok"
            Write-Host "$(Get-Date -Format T) $gc/$mode/$stage"
        }
    }
}
