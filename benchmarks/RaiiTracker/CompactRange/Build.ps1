#requires -Version 7.2
param([Parameter(Mandatory)][string]$Root,[string[]]$Ids,
      [ValidateRange(1,64)][int]$Jobs=4,[long]$Affinity=0xFAA00FF)
$ErrorActionPreference='Stop'
$publish=(Resolve-Path "$PSScriptRoot/../FirstItem/Publish.ps1").Path
$out=(New-Item -Type Directory -Force $Root).FullName
if(!$Ids){
    $Ids=@('Before','Twin','Legacy')+(& "$PSScriptRoot/Policies.ps1")
}
$tasks=foreach($id in $Ids){foreach($gc in 'server','workstation'){"$id-$gc"}}
$running=@{}
while($tasks.Count -or $running.Count){
    foreach($task in @($running.Keys)){
        $job=$running[$task]
        if(!$job.HasExited){continue}
        if($job.ExitCode){throw "Publish $task failed"}
        $job.Dispose()
        $running.Remove($task)
    }
    while($tasks.Count -and $running.Count -lt $Jobs){
        $task=$tasks[0]
        $tasks=@($tasks|Select-Object -Skip 1)
        $start=[Diagnostics.ProcessStartInfo]::new((Get-Command pwsh).Source)
        $start.UseShellExecute=$false
        $start.CreateNoWindow=$true
        $start.Environment['RAII_COMPACT']='1'
        [void]$start.Environment.Remove('RAII_FIRST_SCREEN')
        foreach($arg in '-NoProfile','-File',$publish,'-Root',$out,'-Child',$task,'-Affinity',"$Affinity"){
            $start.ArgumentList.Add($arg)
        }
        $running[$task]=[Diagnostics.Process]::Start($start)
    }
    Start-Sleep -Milliseconds 150
}
foreach($id in $Ids){foreach($gc in 'server','workstation'){
    if((Get-Content "$out/single/$id/net11.0/$gc/native/verified.txt") -ne "$id-$gc"){throw $id}
}}
