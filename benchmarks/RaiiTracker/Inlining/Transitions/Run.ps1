#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory,
      [string]$ProjectRoot=$PSScriptRoot)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $OutputDirectory).Path
$oldTier=$env:DOTNET_TieredCompilation
$oldPGO=$env:DOTNET_TieredPGO
$delay=$env:DOTNET_TC_CallCountingDelayMs
try{
    $env:DOTNET_TieredCompilation=1
    $env:DOTNET_TC_CallCountingDelayMs=0
    foreach($tfm in 'net11.0','net10.0','net9.0','net8.0'){
        $bin="$ProjectRoot/bin/Release/$tfm"
        if((Get-FileHash "$bin/Variants.dll").Hash -ne (Get-Content "$out/$tfm.hash")[1]){throw 'Different binaries'}
        foreach($mode in 'on','off'){
            $dir="$out/$tfm/workstation/$mode/blend"
            $env:DOTNET_TieredPGO=[int]($mode -eq 'on')
            dotnet exec --runtimeconfig "$dir/mode.json" "$bin/Transitions.dll" $dir *> "$dir/Transitions.log"
            if($LASTEXITCODE){throw "Failed $tfm $mode"}
        }
    }
}finally{
    $env:DOTNET_TieredCompilation=$oldTier
    $env:DOTNET_TieredPGO=$oldPGO
    $env:DOTNET_TC_CallCountingDelayMs=$delay
}
