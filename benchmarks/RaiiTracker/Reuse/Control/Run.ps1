#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory,[switch]$Offline,[switch]$SkipBuild)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $OutputDirectory).Path
$root=(New-Item -Type Directory -Force "$out/preflight").FullName
if(!$SkipBuild){
    $argsBuild=if($Offline){@('--source',$out,'-p:NuGetAudit=false')}
    dotnet build "$PSScriptRoot/Native/Native.csproj" -c Release -f net11.0 -m:1 -o "$root/jit" @argsBuild *> "$root/build.log"
    if($LASTEXITCODE){Get-Content "$root/build.log" -Tail 9;throw 'Build'}
    foreach($gc in 'workstation','server'){
        & "$PSScriptRoot/../../Validation/Publish.ps1" $root -Lab -BuildOnly -ProjectRoot $PSScriptRoot -Offline:$Offline -Framework net11.0 -Server:($gc -eq 'server')
        Copy-Item "$PSScriptRoot/Native/obj/Release/net11.0/win-x64/native/Native.map.xml" "$root/net11.0/$gc/native/"
    }
}
$env:DOTNET_TieredCompilation=1
$env:DOTNET_TC_CallCountingDelayMs=0
$env:RAII_CPU=20
foreach($gc in 'workstation','server'){
    foreach($mode in 'on','off','native'){
        $path=if($mode -eq 'native'){"net11.0/$gc/native"}else{"net11.0/$gc/$mode/blend"}
        $dir=(New-Item -Type Directory -Force "$root/$path").FullName
        $env:DOTNET_TieredPGO=[int]($mode -eq 'on')
        $env:RAII_REVERSE=0
        foreach($stage in 'Check','Pairs','Reverse'){
            $step=$stage
            if($stage -eq 'Reverse'){$env:RAII_REVERSE=1;$step='Pairs'}
            if($mode -eq 'native'){& "$dir/Native.exe" $step $gc native $dir *> "$dir/$stage.log"}
            else{dotnet exec --runtimeconfig "$out/$path/mode.json" "$root/jit/Native.dll" $step $gc $mode $dir *> "$dir/$stage.log"}
            if($LASTEXITCODE){Get-Content "$dir/$stage.log" -Tail 5;throw $dir}
        }
    }
}


