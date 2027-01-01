#requires -Version 7.2
param([Parameter(Mandatory)][string]$Root,[int]$Launches=8,
      [string]$Lab=$PSScriptRoot,[string]$Control='B')
$ErrorActionPreference='Stop'
$out=(Resolve-Path $Root).Path
$probe="$PSScriptRoot/../Routing/Solo/Trace.ps1"
# Keep the first trace from the original campaign. Alternate launch order thereafter.
$rows=foreach($gc in 'workstation','server'){
    for($run=0;$run -le $Launches;$run++){
        $ids=if($run%2 -eq 0){$Control,'Package'}else{'Package',$Control}
        foreach($id in $ids){
            $dir="$out/solo/$id/cache/$gc"
            if($run -gt 0){
                $dir="$out/solo/$id/cache-repeats/$gc/$run"
                & $probe $out -Id $id -GCMode $gc -Mode native -Command cache -Directory $dir | Out-Null
            }
            $entries=Import-Csv "$dir/table.csv"
            $phases=Import-Csv "$dir/phases.csv"
            $stable=$phases|Where-Object phase -eq Stable512
            if(!$entries.Count -or $phases[-1].phase -ne 'Idle' -or !$stable){throw "Incomplete $gc/$id/$run"}
            [pscustomobject]@{
                gc=$gc;policy=$id;run=$run;capacity=$entries[-1].capacity
                tableBytes=$entries[-1].bytes;lastGrowth=$entries[-1].phase
                stableAlloc=$stable.bytes;idleManaged=$phases[-1].managed
            }
        }
    }
}
$rows|Export-Csv "$Lab/Results/CacheTrials.csv" -UseQuotes AsNeeded
$rows|Group-Object gc,policy,capacity|Select-Object Name,Count
