#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory,[ValidateSet('Measure','Cache','Count')][string]$Stage,
    [int]$Lane=-1,[int]$Runs=5,[int]$Width=3,[switch]$Resume)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $OutputDirectory).Path
. "$PSScriptRoot/../Policies.ps1"
$ids=@($policies|Where-Object {$_ -ne 'C'})
$lab=$PSScriptRoot
if($Stage -ne 'Measure' -and $Lane -lt 0){
    0..($Width-1)|ForEach-Object -Parallel {
        $ErrorActionPreference='Stop'
        [array]$opts=if($using:Resume){@('-Resume')}
        & pwsh -NoProfile -File "$using:lab/Run.ps1" $using:out -Stage $using:Stage -Lane $_ -Width $using:Width -Runs $using:Runs @opts
        if($LASTEXITCODE){throw "Trace lane $_"}
    } -ThrottleLimit $Width
    return
}
$tasks=foreach($r in 0..($Runs-1)){
    foreach($gc in 'workstation','server'){
        for($i=0;$i -lt $ids.Length;$i++){
            $id=$ids[($i+$r)%$ids.Length]
            $root="$out/solo/$id"
            $bin="$root/net11.0/$gc/native"
            if($Stage -eq 'Count'){
                if($r){continue}
                foreach($mode in 'native','on','off'){
                    $dir="$root/checks/$gc/$mode"
                    [pscustomobject]@{Id=$id;Mode=$mode;GC=$gc;Directory=$dir}
                }
                continue
            }
            $dir="$root/runs/$gc/$r"
            $image="$dir/Native.exe"
            if($Stage -eq 'Measure'){
                if($Resume -and (Test-Path "$dir/phases.csv")){continue}
                if((Get-FileHash "$bin/Native.exe").Hash -ne (Get-Content "$bin/native.hash")){throw $bin}
                $null=New-Item -Type Directory -Force $dir
                # A fresh file gives the Windows loader a new opportunity to choose
                # the image base. Never share an address space across candidates.
                Copy-Item "$bin/Native.exe" $image
                & $image $gc $dir measure
                if($LASTEXITCODE){throw $dir}
                if($i -eq 0){Write-Host "$(Get-Date -Format T) $gc $r"}
            }else{

                [pscustomobject]@{Id=$id;Mode='native';GC=$gc;Directory="$dir/trace";Image=$image}
            }
        }
    }
}
if($Stage -eq 'Measure'){return}
# One PowerShell process per lane. Never share DbgEng sessions across threads.
$tasks=@($tasks)
for($j=$Lane;$j -lt $tasks.Count;$j+=$Width){
    $task=$tasks[$j]
    $action=if($Stage -eq 'Count'){'count'}else{'cache'}
    if($Resume -and (Test-Path "$($task.Directory)/$(if($Stage -eq 'Count'){'counts.csv'}else{'table.csv'})")){continue}
    try { & "$lab/Trace.ps1" $out -Id $task.Id -Mode $task.Mode -GCMode $task.GC -Command $action -Directory $task.Directory -Image $task.Image }
    catch { Write-Warning "$($task.Directory) $_"; continue }
    Write-Host "$(Get-Date -Format T) $($task.Directory)"
}

