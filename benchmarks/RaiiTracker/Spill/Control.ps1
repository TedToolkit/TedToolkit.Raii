param([Parameter(Mandatory)][string]$Root)
$ErrorActionPreference='Stop'
$env:RAII_SPILL_AA='1'
$env:RAII_FIRST_SINGLE=$null
$proc=[Diagnostics.Process]::GetCurrentProcess()
$old=$proc.ProcessorAffinity
try{
    $proc.ProcessorAffinity=[intptr]0x154500
    $dd=(New-Item -Force -ItemType Directory "$Root/control").FullName
    & "$PSScriptRoot/../Admission/Observe.ps1" $dd config
    dotnet build "$PSScriptRoot/../FirstItem/Native" -c Release --source $dd -p:NuGetAudit=false -m:1 -o "$dd/host" -v:q
    if($LASTEXITCODE){throw 'Control build'}
    $env:DOTNET_TieredPGO='0'
    dotnet exec --runtimeconfig "$dd/net11.0/server/off/blend/mode.json" "$dd/host/Native.dll" $dd server off writers
    if($LASTEXITCODE){throw 'Control run'}
}finally{
    $env:RAII_SPILL_AA=$null
    $proc.ProcessorAffinity=$old
}
