#requires -Version 7.2
param([Parameter(Mandatory)][string]$Root,[switch]$Resume,[switch]$Server)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $Root).Path
$collector=if($Server){'server'}else{'workstation'}
$folder=if($Server){'recheck-server'}else{'recheck'}
$base="$out/net11.0/$collector/on/blend"
$env:DOTNET_TC_CallCountingDelayMs='0'
$env:DOTNET_TieredCompilation='1'
$env:DOTNET_TieredPGO='1'
$proc=[Diagnostics.Process]::GetCurrentProcess()
$mask=$proc.ProcessorAffinity
try{
    $proc.ProcessorAffinity=[intptr]0x154500
    foreach($trial in 1,2){
        $dir=(New-Item -Type Directory -Force "$out/$folder/$trial").FullName
        if($Resume -and (Test-Path "$dir/pairs.ok")){continue}
        # Preserve the full order, host and method identities in every trial.
        dotnet exec --runtimeconfig "$base/mode.json" "$out/host/Native.dll" pairs $collector on $dir *> "$dir/pairs.log"
        if($LASTEXITCODE){throw "Recheck $trial"}
        Get-Date -Format o | Set-Content "$dir/pairs.ok"
    }
}finally{$proc.ProcessorAffinity=$mask}
