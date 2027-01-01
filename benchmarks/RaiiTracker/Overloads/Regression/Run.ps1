#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $OutputDirectory).Path
foreach($tfm in 'net11.0','net10.0','net9.0','net8.0'){
    $bin="$PSScriptRoot/bin/Release/$tfm"
    if((Get-FileHash "$bin/Variants.dll").Hash -ne (Get-Content "$out/$tfm.sha256")[1]){throw "Wrong variant binary $tfm"}
    foreach($gc in 'workstation','server'){
        $dir="$out/$tfm/$gc"
        dotnet exec --runtimeconfig "$dir/mode.json" "$bin/Regression.dll" --progress off *> "$dir/regression.log"
        if($LASTEXITCODE -or !(Select-String 'skipped: 0' "$dir/regression.log" -Quiet)){
            Get-Content "$dir/regression.log" -Tail 22
            throw "Failed $dir"
        }
        Write-Host "$tfm $gc" (Select-String 'succeeded:' "$dir/regression.log").Line
    }
}
