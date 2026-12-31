#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory,[switch]$Offline,[switch]$AnalyzeOnly)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $OutputDirectory).Path
$root="$out/control"
$lab=(Resolve-Path "$PSScriptRoot/..").Path
$ids='B','U1R','U2R'
if(!$AnalyzeOnly){
    & "$lab/Solo/Build.ps1" $root -Ids $ids -Offline:$Offline
    & "$lab/Solo/Paired.ps1" $root -Runs 5 -Lab "$PSScriptRoot/Subset"
    foreach($id in $ids){
        foreach($gc in 'workstation','server'){
            foreach($mode in 'on','off','native'){
                & "$lab/Solo/Trace.ps1" $root -Id $id -GCMode $gc -Mode $mode -Directory "$root/solo/$id/checks/$gc/$mode"
            }
        }
    }
    & "$PSScriptRoot/Writers/Run.ps1" $root -Offline:$Offline -CpuMask 0x15400
    $prev=$env:MeasuredRoot
    $selection=$env:RAII_SET
    try{
        $env:MeasuredRoot=$root
        $opts=if($Offline){@('--source',$root,'-p:NuGetAudit=false')}
        dotnet build "$PSScriptRoot/Bench/Bench.csproj" -c Release @opts
        if($LASTEXITCODE){throw "Control Bench"}
        $env:RAII_SET=$ids -join ','
        & "$lab/../Inlining/Run.ps1" $root -Stage Bench -Framework net11.0 -ProjectRoot $PSScriptRoot
    } finally {$env:MeasuredRoot=$prev;$env:RAII_SET=$selection}
}
& "$lab/../Shared/Solo/Report.ps1" $root -Lab "$PSScriptRoot/Subset" -Runs 5 -MemoryOnly
foreach($suffix in 'Code','Memory','Samples'){
    Copy-Item "$root/Solo$suffix.csv" "$out/Control$suffix.csv" -Force
}
function Get-Median([double[]]$a){
    [array]::Sort($a)
    return ($a[$a.Length/2]+$a[($a.Length/2)-1])/2
}
# Explicit floor for odd-length witness runs. Use ordinal keys to separate aA from AA.
function Get-Estimate([double[]]$a){
    if(!$a.Length){throw 'No data'}
    if($a.Length%2 -eq 0){return Get-Median $a}
    [array]::Sort($a)
    return $a[[int][math]::Floor($a.Length/2)]
}
$series=foreach($gc in 'workstation','server'){
    foreach($mode in 'on','off','native'){
        foreach($suite in 'Writers','Witness','BDN'){
            $file="$root/writers/net11.0/$gc/$mode/rows.csv"
            $rounds=32
            if($suite -eq 'BDN'){
                if($mode -eq 'native'){continue}
                $file="$root/net11.0/$gc/$mode/blend/Bdn.csv"
                $rounds=12
            }
            if($suite -eq 'Witness'){$file="$root/writers/net11.0/$gc/$mode/rows.worst.csv";$rounds=21}
            $map=[Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
            foreach($row in [IO.File]::ReadLines($file)|Select-Object -Skip 1){
                $v=$row.Split(',')
                if($suite -eq 'Writers'){$name=$v[2];$id=$v[4];$ns=$v[5]}
                elseif($suite -eq 'BDN'){$name=$v[0]+'/'+$v[2];$id=$v[1];$ns=$v[4]}
                else{$name=$v[0];$id=$v[1];$ns=$v[3]}
                if($id -notin $ids){continue}
                if(!$map.ContainsKey($name)){$map[$name]=@{}}
                $map[$name][$id]+=@([double]$ns)
            }
            if($map.Count -ne @{Writers=14;BDN=51;Witness=25}[$suite]){throw $file}
            foreach($name in ($map.Keys|Sort-Object -CaseSensitive)){
                [double[]]$base=$map[$name]['B']
                foreach($id in $ids){
                    [double[]]$times=$map[$name][$id]
                    if($times.Count -ne $rounds){throw $file}
                    $ns=Get-Estimate $times
                    $ratio=if($suite -eq 'BDN'){$ns/(Get-Estimate $base)}
                    else{Get-Estimate (0..($rounds-1)|ForEach-Object {$times[$_]/$base[$_]})}
                    [pscustomobject]@{gc=$gc;mode=$mode;suite=$suite;input=$name;policy=$id;ns=$ns;percent=[math]::Round(100*($ratio-1),3)}
                }
            }
        }
    }
}
$series|Export-Csv "$out/ControlTimings.csv"
$counts=foreach($gc in 'workstation','server'){
    foreach($mode in 'on','off','native'){
        foreach($id in $ids){
            $d="$root/solo/$id/checks/$gc/$mode"
            $exclude=@()
            if($id -eq 'U2R' -and $mode -ne 'native'){
                $exclude=@(Import-Csv "$d/sites.csv"|Where-Object {$_.kind -eq 'type' -and $_.instruction -notlike '*qword ptr*'}|ForEach-Object {$_.address})
            }
            foreach($group in (Import-Csv "$d/counts.csv"|Group-Object input)){
                $total=($group.Group|Where-Object {$_.kind -eq 'type' -and $_.address -notin $exclude}|Measure-Object hits -Sum).Sum
                $helpers=if($id -ne 'U2R'){($group.Group|Where-Object kind -eq 'class'|Measure-Object hits -Sum).Sum}
                [pscustomobject]@{gc=$gc;mode=$mode;policy=$id;input=$group.Name;inline=[int]$total;helperCalls=$helpers}
            }
        }
    }
}
if($counts.Count -ne 378){throw "Missing instruction traces $($counts.Count)"}
$counts|Export-Csv "$out/ControlInstructions.csv"
