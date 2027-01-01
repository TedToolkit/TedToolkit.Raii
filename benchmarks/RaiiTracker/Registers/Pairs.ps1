#requires -Version 7.2
param([Parameter(Mandatory)][string]$Root,
      [ValidateSet('Isolated','Confirm','Shipping','Fresh')][string]$Stage='Isolated',
      [string]$Controls=$Root,[string[]]$Candidates,[int]$Trials=1,
      [long]$ServerMask=0x154500,[long]$WorkstationMask=0xAA1055,
      [long]$ServerThread=0x100,[long]$WorkstationThread=0x10,
      [ValidateSet('server','workstation')][string]$Lane)
$ErrorActionPreference='Stop'
$env:RAII_REGISTERS='1'
if(!$Candidates -and $env:RAII_REUSE -eq '1'){$Candidates=@(& "$PSScriptRoot/../SlotReuse/Policies.ps1")}
if($Lane){
    $opts=if($Lane -eq 'server'){@{Affinity=$ServerMask;ThreadMask=$ServerThread}}
          else{@{Affinity=$WorkstationMask;ThreadMask=$WorkstationThread}}
    $ids=if($Candidates){$Candidates[0].Split(',')}else{@(& "$PSScriptRoot/Policies.ps1")}
    & "$PSScriptRoot/../CompactRange/Dual.ps1" $Root -Controls $Controls -Stage $Stage -Trials $Trials -Collectors $Lane -Candidates $ids @opts
    return
}
if($ServerMask -band $WorkstationMask){throw 'Use disjoint CPU masks'}
$jobs=foreach($gc in 'server','workstation'){
    $start=[Diagnostics.ProcessStartInfo]::new((Get-Command pwsh).Source)
    $start.UseShellExecute=$false
    $start.CreateNoWindow=$true
    $start.WorkingDirectory=(Get-Location).Path
    foreach($arg in '-NoProfile','-File',$PSCommandPath,'-Root',$Root,'-Stage',$Stage,'-Controls',$Controls,
        '-Trials',"$Trials",'-ServerMask',"$ServerMask",'-WorkstationMask',"$WorkstationMask",
        '-ServerThread',"$ServerThread",'-WorkstationThread',"$WorkstationThread",'-Lane',$gc){
        $start.ArgumentList.Add($arg)
    }
    if($Candidates){
        $start.ArgumentList.Add('-Candidates')
        $start.ArgumentList.Add(($Candidates -join ','))
    }
    [Diagnostics.Process]::Start($start)
}
foreach($job in $jobs){$job.WaitForExit()}
foreach($job in $jobs){if($job.ExitCode){throw "Timing $Stage"};$job.Dispose()}
