#requires -Version 7.2
param([Parameter(Mandatory)][string]$Root,[string]$Lab=$PSScriptRoot,[switch]$FromTrace)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $Root).Path
. "$Lab/Policies.ps1"
$rows=foreach($gc in 'workstation','server'){
    foreach($id in $policies | Where-Object {$_ -ne 'C'}){
        $dir="$out/solo/$id/cache/$gc"
        if(!$FromTrace){
            & "$PSScriptRoot/../Routing/Solo/Trace.ps1" $out -Id $id -GCMode $gc -Mode native -Command cache -Directory $dir | Out-Null
        }
        $last=(Import-Csv "$dir/phases.csv")[-1]
        foreach($entry in Import-Csv "$dir/table.csv"){
            [pscustomobject]@{gc=$gc;policy=$id;phase=$entry.phase;capacity=$entry.capacity;tableBytes=$entry.bytes;idleManaged=$last.managed}
        }
    }
}
if(($rows|Group-Object gc,policy).Count -ne (2*($policies.Count-1))){throw 'Missing dispatch cache observations'}
New-Item -ItemType Directory -Force "$Lab/Results"|Out-Null
$rows|Export-Csv "$Lab/Results/Cache.csv" -UseQuotes AsNeeded
