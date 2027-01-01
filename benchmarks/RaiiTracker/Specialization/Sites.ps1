#requires -Version 7.2
param([Parameter(Mandatory)][string]$Root,[switch]$Pilot,[string]$Lab=$PSScriptRoot)
$ErrorActionPreference='Stop'
. "$Lab/Policies.ps1"
$out=(Resolve-Path $Root).Path
$dir="$Lab/Results"
if($Pilot){
    $pilotRows=foreach($id in 'B','K1','Q1'){
        foreach($gc in 'workstation','server'){
            foreach($warm in 'ABThenPair','P16x1'){
                Import-Csv "$out/solo/$id/detail/$gc/on/$warm/counts.csv"
            }
        }
    }
    if($pilotRows.Count -ne 96){throw 'Incomplete pilot'}
    $pilotRows | Export-Csv "$dir/Pilot.csv" -UseQuotes AsNeeded
    return
}
# Addresses are meaningful within this one debugger process only.
$rows=foreach($id in $policies|Where-Object {$_ -ne 'C'}){
    foreach($gc in 'workstation','server'){
        foreach($mode in 'off','on','native'){
            foreach($warm in $(if($mode -eq 'on'){'ABThenPair','P16x1'}else{'ABThenPair'})){
                $folder="$out/solo/$id/detail/$gc/$mode/$warm"
                $byPc=@{}
                foreach($s in Import-Csv "$folder/sites.csv"){
                    $byPc[$s.pc]=$s
                    [pscustomobject]@{gc=$gc;mode=$mode;policy=$id;warm=$warm;pc=$s.pc;method=$s.method;kind=$s.kind;target=$s.target;instruction=$s.instruction;previous=$s.previous}
                }
                foreach($r in Import-Csv "$folder/repeated.csv"){
                    foreach($pc in $r.first,$r.again){
                        if($byPc[$pc].kind -ne 'exact' -or $byPc[$pc].target -ne $r.target){throw "Trace mismatch $folder $pc"}
                    }
                }
            }
        }
    }
}
$rows | Sort-Object gc,mode,policy,warm,pc | Export-Csv "$dir/Sites.csv" -UseQuotes AsNeeded
