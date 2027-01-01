#requires -Version 7.2
param([Parameter(Mandatory)][string]$Root,
    [switch]$FrozenScreen,
    [string[]]$Stages=@('Build','Trace','Screen'),
    [string[]]$Modes=@('server-native','workstation-native','server-off','workstation-off','server-on','workstation-on'),
    [long]$Affinity=0x154500,[string]$Finalists='Before,Twin,Legacy,Package')
$ErrorActionPreference='Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_CLI_USE_MSBUILD_SERVER='0'
$env:UseSharedCompilation='false'
$env:DOTNET_TieredCompilation='1'
$env:RAII_FIRST_SINGLE=$null
$out=(New-Item -Type Directory -Force $Root).FullName
$proc=[Diagnostics.Process]::GetCurrentProcess()
$old=$proc.ProcessorAffinity
$previous=$env:RAII_FIRST_SCREEN
try{
    $env:RAII_FIRST_SCREEN=if($FrozenScreen){'1'}else{$null}
    foreach($stage in $Stages){
        if($stage -eq 'Build'){
            & "$PSScriptRoot/../Admission/Observe.ps1" $out config
            dotnet build "$PSScriptRoot/Bench" -c Release --source $out -p:NuGetAudit=false -m:1 -o "$out/host" *> "$out/build.log"
            if($LASTEXITCODE){Get-Content "$out/build.log" -Tail 14;throw 'Build'}
            if($env:RAII_HOT -eq '1'){& "$PSScriptRoot/Publish.ps1" $out -Affinity $Affinity}
            else{& "$PSScriptRoot/Publish.ps1" $out}
            continue
        }
        if($Affinity){$proc.ProcessorAffinity=[intptr]$Affinity}
        foreach($key in $Modes){
            $gc,$mode=$key.Split('-')
            $base="$out/net11.0/$gc/$mode"
            $env:DOTNET_TieredPGO=[int]($mode -eq 'on')
            $env:DOTNET_TC_CallCountingDelayMs=if($stage -eq 'Trace'){'40'}else{'0'}
            if($mode -eq 'native' -and $stage -in 'Bench','Trace'){continue}
            $dir=(New-Item -Type Directory -Force "$out/$stage/$key").FullName
            [string[]]$options=switch -Regex ($stage){
                '^Screen$' {'check,matrix,split'}
                '^Trace$' {'trace'}
                '^Final$' {
                    if($env:RAII_SPILL -eq '1'){'check,matched,study,final,sizes,repeat,writers,confirm,stress'}
                    elseif($env:RAII_HOT -eq '1'){'check,matched,final,sizes,repeat,writers,confirm,stress'}
                    else{'check,final,sizes,repeat,writers,confirm,stress'}
                    $Finalists
                }
                '^Trial[0-9]+$' {'final,sizes';$Finalists}
                '^Bench$' {'Package'}
                default {throw $stage}
            }
            if($stage -eq 'Trace'){
                $env:DOTNET_JitDisasm='*Tracker*:*'
                $env:DOTNET_JitStdOutFile="$dir/disasm.txt"
                if(Test-Path "$dir/disasm.txt"){Clear-Content "$dir/disasm.txt"}
            }
            Write-Host "$(Get-Date -Format T) $stage $key"
            if($mode -eq 'native'){
                & "$base/Native.exe" $dir $gc $mode @options *> "$dir/run.log"
            }else{
                $app=if($stage -eq 'Bench'){'Bench'}else{'Native'}
                dotnet exec --runtimeconfig "$base/blend/mode.json" "$out/host/$app.dll" $dir $gc $mode @options *> "$dir/run.log"
            }
            if($LASTEXITCODE){Get-Content "$dir/run.log" -Tail 16;throw "$stage $key"}
            $env:DOTNET_JitDisasm=$null
            $env:DOTNET_JitStdOutFile=$null
        }
    }
}finally{
    $proc.ProcessorAffinity=$old
    $env:RAII_FIRST_SCREEN=$previous
    $env:DOTNET_JitDisasm=$null
    $env:DOTNET_JitStdOutFile=$null
}
