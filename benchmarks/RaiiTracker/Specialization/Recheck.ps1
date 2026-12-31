#requires -Version 7.2
param([Parameter(Mandatory)][string]$Root,[switch]$Resume)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $Root).Path
$base="$out/net11.0/workstation/on/blend"
$env:DOTNET_TC_CallCountingDelayMs='0'
$env:DOTNET_TieredCompilation='1'
$env:DOTNET_TieredPGO='1'
$proc=[Diagnostics.Process]::GetCurrentProcess()
$mask=$proc.ProcessorAffinity
try{
    $proc.ProcessorAffinity=[intptr]0x154500
    foreach($trial in 1,2){
        $dir=(New-Item -Type Directory -Force "$out/recheck/$trial").FullName
        if($Resume -and (Test-Path "$dir/pairs.ok")){continue}
        # Preserve the full order, host and 46 method identities in every trial.
        dotnet exec --runtimeconfig "$base/mode.json" "$out/host/Native.dll" pairs workstation on $dir *> "$dir/pairs.log"
        if($LASTEXITCODE){throw "Recheck $trial"}
        Get-Date -Format o | Set-Content "$dir/pairs.ok"
    }
}finally{$proc.ProcessorAffinity=$mask}
