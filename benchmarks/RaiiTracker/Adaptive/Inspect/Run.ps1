#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
. "$PSScriptRoot/../Policies.ps1"
$out=(Resolve-Path $OutputDirectory).Path
foreach($tfm in 'net9.0','net11.0','net10.0','net8.0'){
    $exe="$PSScriptRoot/bin/Release/$tfm"
    if((Get-FileHash "$exe/Variants.dll").Hash -ne (Get-Content "$out/$tfm.hash")[1]){throw "Wrong variant assembly"}
    foreach($gc in 'server','workstation'){
        foreach($mode in 'on','off'){
            $dir="$out/$tfm/$gc/$mode/blend"
            dotnet exec --runtimeconfig "$dir/mode.json" "$exe/Inspect.dll" $gc $dir $repeatPolicies
            if($LASTEXITCODE){throw "Layout $dir"}
        }
    }
}
