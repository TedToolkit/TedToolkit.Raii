#requires -Version 7.2
param([Parameter(Mandatory)][string]$Root,[switch]$SmokeOnly,[switch]$TestsOnly)
$ErrorActionPreference='Stop'
$out=(New-Item -Type Directory -Force $Root).FullName
$tests="$PSScriptRoot/../../../tests/TedToolkit.Raii.Tests"
$cross="$PSScriptRoot/../Cross"
if(!$SmokeOnly){
    foreach($project in $tests,$cross){
        $name=Split-Path $project -Leaf
        dotnet build $project -c Release --source $out -p:NuGetAudit=false -m:1 *> "$out/build-$name.log"
        if($LASTEXITCODE){Get-Content "$out/build-$name.log" -Tail 12;throw $name}
        $versions=if($name -eq 'Cross'){8..11}else{11}
        foreach($v in $versions){
            $tfm="net$v.0"
            $prefix="$out/$name-$tfm"
            dotnet "$project/bin/Release/$tfm/$name.dll" --results-directory $prefix *> "$prefix.log"
            Get-Content "$prefix.log" -Tail 7
            if($LASTEXITCODE){throw "$name $tfm"}
        }
    }
}
if(!$TestsOnly){
    $env:UseArtifactsOutput='true'
    $env:ArtifactsPath="$out/smoke-objects"
    & "$PSScriptRoot/../Validation/Publish.ps1" "$out/smoke" -Offline
}
