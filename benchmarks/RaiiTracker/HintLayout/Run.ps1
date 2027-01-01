#requires -Version 7.2
param([Parameter(Mandatory)][string]$Root,
    [string[]]$Stages=@('Build','Screen','Trace'),
    [ValidateSet('Production','Prior','E2')][string]$Package='Production',
    [string[]]$Modes=@('server-native','workstation-native','server-off','workstation-off','server-on','workstation-on'),
    [long]$Affinity=0x154500,[string]$Finalists='Before,Prior,Package,Mix1,H1')
$ErrorActionPreference='Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_CLI_USE_MSBUILD_SERVER='0'
$env:UseSharedCompilation='false'
$env:DOTNET_TC_CallCountingDelayMs='0'
$env:DOTNET_TieredCompilation='1'
$out=(New-Item -ItemType Directory -Force $Root).FullName
$proc=[Diagnostics.Process]::GetCurrentProcess()
$old=$proc.ProcessorAffinity
$oldPackage=$env:RAII_HINT_LAYOUT_PACKAGE
try{
    foreach($stage in $Stages){
        if($stage -eq 'Build'){
            $env:RAII_HINT_LAYOUT_PACKAGE=$Package
            & "$PSScriptRoot/../Admission/Observe.ps1" $out config
            dotnet build "$PSScriptRoot/Bench" -c Release --source $out -p:NuGetAudit=false -o "$out/host" *> "$out/build.log"
            if($LASTEXITCODE){Get-Content "$out/build.log" -Tail 14;throw 'Build'}
            foreach($gc in 'server','workstation'){
                & "$PSScriptRoot/../Validation/Publish.ps1" $out -Offline -Framework net11.0 -ProjectRoot $PSScriptRoot -Lab -BuildOnly -Server:($gc -eq 'server')
                Copy-Item "$PSScriptRoot/Native/obj/Release/net11.0/win-x64/native/Native.map.xml" "$out/net11.0/$gc/native/"
            }
            continue
        }
        if($Affinity){$proc.ProcessorAffinity=[intptr]$Affinity}
        foreach($key in $Modes){
            $gc,$mode=$key.Split('-')
            $base="$out/net11.0/$gc/$mode"
            $env:DOTNET_TieredPGO=[int]($mode -eq 'on')
            # Finish the initial JIT pass before Tier1 starts writing to the same stream.
            $env:DOTNET_TC_CallCountingDelayMs=if($stage -eq 'Trace'){'40'}else{'0'}
            if($mode -eq 'native' -and $stage -in 'Bench','Trace'){continue}
            $dir=(New-Item -Type Directory -Force "$out/$stage/$key").FullName
            [string[]]$options=switch($stage){
                Screen {'check,matrix'}
                Trace {'trace'}
                Final {'check,final,repeat,writers,confirm,stress';$Finalists}
                Trial1 {'final';'Before,Prior,Package'}
                Trial2 {'final';'Before,Prior,Package'}
                Trial3 {'final';'Before,Prior,Package'}
                Race1 {'final';$Finalists}
                Race2 {'final';$Finalists}
                Race3 {'final';$Finalists}
                Bench {'Package'}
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
    $env:RAII_HINT_LAYOUT_PACKAGE=$oldPackage
    $env:DOTNET_JitDisasm=$null
    $env:DOTNET_JitStdOutFile=$null
}
