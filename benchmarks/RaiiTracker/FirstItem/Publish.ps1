#requires -Version 7.2
param([Parameter(Mandatory)][string]$Root, [string[]]$Ids=@('Matrix'),
      [long]$Affinity=0xaa00ff,[string]$Child)
$ErrorActionPreference='Stop'
$out=(New-Item -Type Directory -Force $Root).FullName
if(!$Child){
    $tasks=foreach($id in $Ids){foreach($gc in 'workstation','server'){"$id-$gc"}}
    foreach($task in $tasks){
        & pwsh -NoProfile -File $PSCommandPath -Root $out -Child $task -Affinity $Affinity
        if($LASTEXITCODE){throw "Publish $task"}
        $id,$gc=$task.Split('-')
        $rootPath=if($id -eq 'Matrix'){$out}else{"$out/single/$id"}
        if(!(Test-Path "$rootPath/net11.0/$gc/native/verified.txt")){throw $task}
    }
    return
}
if($Affinity){[Diagnostics.Process]::GetCurrentProcess().ProcessorAffinity=[intptr]$Affinity}
$id,$gc=$Child.Split('-')
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_PROCESSOR_COUNT='4'
$env:UseSharedCompilation='false'
$env:UseArtifactsOutput='true'
$env:ArtifactsPath="$out/objects/$Child"
$scratch=$null
if($env:RAII_REGISTERS -eq '1'){
    $scratch=New-Item -ItemType Directory -Path (Join-Path $out ([guid]::NewGuid().ToString('N')))
    $env:ArtifactsPath=$scratch.FullName
}
$env:RAII_FIRST_SINGLE=if($id -ne 'Matrix'){$id}else{$null}
$target=if($id -eq 'Matrix'){$out}else{"$out/single/$id"}
$dir="$target/net11.0/$gc/native"
if(Test-Path "$dir/verified.txt"){throw "Use a fresh output root for $Child"}
& "$PSScriptRoot/../Validation/Publish.ps1" $target -Offline -Framework net11.0 -ProjectRoot $PSScriptRoot -Lab -BuildOnly -Server:($gc -eq 'server')
$maps=@(Get-ChildItem "$env:ArtifactsPath/obj" -Recurse -Filter Native.map.xml)
if($maps.Count -ne 1){throw "Map $Child"}
Copy-Item $maps[0].FullName "$dir/Native.map.xml"
if($id -ne 'Matrix'){
    $names=foreach($line in [IO.File]::ReadLines("$dir/Native.map.xml")){
        if($line -match '<MethodCode Name="Native_TedToolkit_Raii_(\w+?)Tracker__GenericRange"'){$Matches[1]}
    }
    if(@($names).Count -ne 1 -or $names -ne 'Package'){throw "Unexpected trackers $names"}
}
& "$dir/Native.exe" $dir $gc native check *> "$dir/check.log"
if($LASTEXITCODE){Get-Content "$dir/check.log" -Tail 8;throw $Child}
if($env:RAII_HOT -eq '1' -and $id -ne 'Matrix'){
    & "$PSScriptRoot/../HotRange/Symbols.ps1" $dir
}
$Child|Set-Content "$dir/verified.txt"
if($scratch -and $scratch.Parent.FullName -eq $out -and $scratch.Name -match '^[a-f0-9]{32}$'){
    # Only the intermediate tree created by this invocation. Keep the PDB, executable and map.
    Remove-Item -LiteralPath $scratch.FullName -Recurse -Force
}
Write-Host "$(Get-Date -Format T) $Child"
