#requires -Version 7.2
param([string]$Root,[int]$Jobs=3,[int]$Worker=-1)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $Root).Path
. "$PSScriptRoot/Policies.ps1"
$ids=@($policies | Where-Object {$_ -ne 'C'})
if($Worker -ge 0){
    $group=for($k=$Worker;$k -lt $ids.Length;$k+=$Jobs){$ids[$k]}
    & "$PSScriptRoot/../Routing/Solo/Build.ps1" $out -Ids $group -Offline -Resume
    return
}
$tasks=foreach($i in 0..($Jobs-1)){
    Start-Process pwsh -WindowStyle Hidden -PassThru -ArgumentList "-NoProfile -File `"$PSCommandPath`" -Root `"$out`" -Jobs $Jobs -Worker $i" -RedirectStandardOutput "$out/worker$i.log" -RedirectStandardError "$out/worker$i.err"
}
foreach($job in $tasks){$job.WaitForExit();if($job.ExitCode){throw 'See worker logs'}}
