#requires -Version 7.2
param([Parameter(Mandatory)][string]$Root,
      [string[]]$Stages=@('Build','Screen','Confirm','Bench'),
      [string]$Candidate='Package',
      [string]$Finalists='Before,Development,Package',
      [string[]]$Modes=@('server-off','workstation-on','server-on','workstation-off','server-native','workstation-native'),
      [long]$Affinity=0x154500)
$ErrorActionPreference='Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_CLI_USE_MSBUILD_SERVER='0'
$env:UseSharedCompilation='false'
$env:DOTNET_TC_CallCountingDelayMs='0'
$env:DOTNET_TieredCompilation='1'
$out=(New-Item -ItemType Directory -Force $Root).FullName
if('Build' -in $Stages){
    & "$PSScriptRoot/../Admission/Observe.ps1" $out config
    dotnet build "$PSScriptRoot/Bench" -c Release --source $out -p:NuGetAudit=false -o "$out/bench" *> "$out/bench.log"
    if($LASTEXITCODE){Get-Content "$out/bench.log" -Tail 15;throw 'Build'}
    foreach($gc in 'server','workstation'){
        & "$PSScriptRoot/../Validation/Publish.ps1" $out -Offline -Framework net11.0 -ProjectRoot $PSScriptRoot -Lab -BuildOnly -Server:($gc -eq 'server')
        Copy-Item "$PSScriptRoot/Native/obj/Release/net11.0/win-x64/native/Native.map.xml" "$out/net11.0/$gc/native/"
    }
}
$proc=[Diagnostics.Process]::GetCurrentProcess()
$old=$proc.ProcessorAffinity
try{
    if($Affinity){$proc.ProcessorAffinity=[intptr]$Affinity}
    foreach($stage in $Stages){
        if($stage -eq 'Build'){continue}
        foreach($key in $Modes){
            $gc,$mode=$key.Split('-')
            $base="$out/net11.0/$gc/$mode"
            $env:DOTNET_TieredPGO=[int]($mode -eq 'on')
            if($stage -in 'Bench','Calibrate','Best','Drop' -and $mode -eq 'native'){continue}
            $dir=(New-Item -Type Directory -Force "$out/$stage/$key").FullName
            [string[]]$options=switch($stage){
                Screen {'check,cycle,grid,stress'}
                Confirm {'check,confirm,repeat,soak,warm,writers';$Finalists}
                Bench {$Candidate}
                Best {'Mix9'}
                Drop {'Drop'}
                Calibrate {'Before'}
                default {throw $stage}
            }
            Write-Host "$(Get-Date -Format T) $stage $key"
            if($mode -eq 'native'){
                & "$base/Native.exe" $dir $gc $mode @options *> "$dir/run.log"
            }else{
                $app=if($stage -in 'Bench','Calibrate','Best','Drop'){'Bench'}else{'Native'}
                dotnet exec --runtimeconfig "$base/blend/mode.json" "$out/bench/$app.dll" $dir $gc $mode @options *> "$dir/run.log"
            }
            if($LASTEXITCODE){Get-Content "$dir/run.log" -Tail 20;throw "$key $stage"}
        }
    }
}finally{$proc.ProcessorAffinity=$old}
