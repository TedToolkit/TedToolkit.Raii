#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory,[string]$Selection,[long]$CpuMask=0)
$ErrorActionPreference='Stop'
# Serial by design. The measured host used 0x154 (logical CPUs 2,4,6,8).
$hostProcess=[Diagnostics.Process]::GetCurrentProcess()
$oldSelection=$env:RAII_SET
try{
    if($CpuMask){
        $oldMask=$hostProcess.ProcessorAffinity
        $hostProcess.ProcessorAffinity=[intptr]$CpuMask
    }
    $env:RAII_SET=if($Selection){$Selection}else{$null}
    & "$PSScriptRoot/../Run.ps1" $OutputDirectory -Stage Bench -Framework net11.0
}finally{
    if($CpuMask){$hostProcess.ProcessorAffinity=$oldMask}
    $env:RAII_SET=$oldSelection
    $hostProcess.Dispose()
}
