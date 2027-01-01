#requires -Version 7.2
param([string]$Root,[int]$Jobs=10,[int]$Worker=-1,[string]$Lab=$PSScriptRoot)
$ErrorActionPreference='Stop'
. "$Lab/Policies.ps1"
$out=(Resolve-Path $Root).Path
if($Worker -lt 0){
    $tasks=foreach($i in 0..($Jobs-1)){
        Start-Process pwsh -WindowStyle Hidden -PassThru -ArgumentList "-NoProfile -File `"$PSCommandPath`" -Root `"$out`" -Lab `"$Lab`" -Worker $i -Jobs $Jobs" -RedirectStandardOutput "$out/trace$i.log" -RedirectStandardError "$out/trace$i.err"
    }
    foreach($task in $tasks){$task.WaitForExit()}
    # Retry incomplete cells in isolated workers after the last debugger has released its files.
    if(@(Get-ChildItem "$out/solo/*/detail/*/*/*/complete").Count -ne (8*($policies.Count-1))){
        & pwsh -NoProfile -File $PSCommandPath -Root $out -Lab $Lab -Jobs 1 -Worker 0
    }
    if(@(Get-ChildItem "$out/solo/*/detail/*/*/*/complete").Count -ne (8*($policies.Count-1))){throw 'Missing traces'}
    return
}
[Diagnostics.Process]::GetCurrentProcess().ProcessorAffinity=[intptr]0xFAA00FF
$k=0
foreach($gc in 'workstation','server'){
    foreach($mode in 'on','native','off'){
        foreach($profile in $(if($mode -eq 'on'){'ABThenPair','P16x1'}else{'ABThenPair'})){
            foreach($id in $policies|Where-Object {$_ -ne 'C'}){
                if(($k++ % $Jobs) -ne $Worker){continue}
                $dir="$out/solo/$id/detail/$gc/$mode/$profile"
                if(Test-Path "$dir/complete"){continue}
                try {
                    & "$PSScriptRoot/Trace.ps1" $out $id $gc $mode $profile
                    Get-Date -Format o|Set-Content "$dir/complete"
                    Write-Host "$(Get-Date -Format T) $id $gc $mode"
                }catch{Write-Warning "$dir $_"}
            }
        }
    }
}
