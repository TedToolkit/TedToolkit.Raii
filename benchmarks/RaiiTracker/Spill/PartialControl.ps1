# Isolate the partial-progress BenchmarkDotNet case with both orders and both A/A pairs.
param([Parameter(Mandatory)][string]$Shipping,[string]$Results="$PSScriptRoot/Results/Shipping",
    [long]$Affinity=0xF000000)
$ErrorActionPreference='Stop'
$proc=[Diagnostics.Process]::GetCurrentProcess()
$old=$proc.ProcessorAffinity
$root=(Resolve-Path $Shipping).Path
$out=(New-Item -ItemType Directory "$root/partial-control").FullName
$env:RAII_PARTIAL_CONTROL='1'
$env:DOTNET_TC_CallCountingDelayMs='0'
$env:DOTNET_TieredCompilation='1'
try{
    $proc.ProcessorAffinity=[intptr]$Affinity
    dotnet build "$PSScriptRoot/../FirstItem/Bench" -c Release --source $out -p:NuGetAudit=false -m:1 -p:UseArtifactsOutput=true "-p:ArtifactsPath=$out/objects" -o "$out/host" -v:q
    if($LASTEXITCODE){throw 'Partial build'}
    $pairs=foreach($mode in 'workstation-on','server-off','workstation-off','server-on'){
        $gc,$pgo=$mode.Split('-')
        $env:DOTNET_TieredPGO=[int]($pgo -eq 'on')
        $order=@('AB','BB','AA','BA')
        if($pgo -eq 'off'){[Array]::Reverse($order)}
        foreach($pair in $order){
            $first=if($pair[0] -eq 'A'){'Before'}else{'Package'}
            $second=if($pair[1] -eq 'A'){'Before'}else{'Package'}
            $dir=(New-Item -ItemType Directory "$out/$mode/$pair").FullName
            dotnet exec --runtimeconfig "$root/net11.0/$gc/$pgo/blend/mode.json" "$out/host/Bench.dll" $dir $gc $pgo $second $first *> "$dir/run.log"
            if($LASTEXITCODE){throw "$mode $pair"}
            $rows=Import-Csv "$dir/paired.csv"
            if($rows.Count -ne 9){throw 'Nine paired rounds required'}
            foreach($x in $rows){
                $ratio=[double]$x.candidateNs/$x.beforeNs
                "$mode,$pair,$($x.round),$($x.beforeNs),$($x.candidateNs),$($x.beforeBytes),$($x.candidateBytes),$([Math]::Round(100*$ratio-100,3))"
            }
        }
        Write-Host "$(Get-Date -Format T) Partial $mode"
    }
    @('mode,order,round,leftNs,rightNs,leftBytes,rightBytes,rightPct')+$pairs|Set-Content "$Results/PartialControl.csv"
}finally{
    $proc.ProcessorAffinity=$old
    $env:RAII_PARTIAL_CONTROL=$null
}
$summary=foreach($group in (Import-Csv "$Results/PartialControl.csv"|Group-Object mode,order)){
    $values=[double[]]$group.Group.rightPct
    [array]::Sort($values)
    "$($group.Name.Replace(', ',',')),$($values[4]),$($values[0]),$($values[8])"
}
@('mode,order,medianRightPct,minPct,maxPct')+$summary|Set-Content "$Results/PartialSummary.csv"
