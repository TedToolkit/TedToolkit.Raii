#requires -Version 7.2
param([Parameter(Mandatory)][string]$Root,
      [string[]]$Stages=@('Screen','Confirm','Calibrate','Bench','Best','Drop'))
$ErrorActionPreference='Stop'
$out=(Resolve-Path $Root).Path
$results="$PSScriptRoot/Results"
dotnet build "$PSScriptRoot/Analysis" -c Release --source $out -p:NuGetAudit=false -o "$out/analysis"
if($LASTEXITCODE){throw 'Analysis build'}
if('Screen' -in $Stages){
    $native=foreach($gc in 'workstation','server'){
        $bodies=foreach($line in [IO.File]::ReadLines("$out/net11.0/$gc/native/Native.map.xml")){
            if($line -match '<MethodCode Name="Native_TedToolkit_Raii_([A-Za-z0-9]+)Tracker_[^"]+" Length="(\d+)"'){
                [pscustomobject]@{Policy=$Matches[1]; Bytes=[int]$Matches[2]}
            }
        }
        foreach($group in $bodies | Group-Object Policy | Sort-Object Name){
            "$gc,$($group.Name),$($group.Count),$(($group.Group.Bytes|Measure-Object -Sum).Sum)"
        }
    }
    @('gc,policy,methods,bodyBytes')+$native | Set-Content "$results/NativeBodies.csv"
}
foreach($stage in $Stages){
    dotnet "$out/analysis/Analysis.dll" $out $stage $results
    if($LASTEXITCODE){throw "Incomplete $stage"}
    if($stage -in 'Calibrate','Best','Bench','Drop'){
        $samples=foreach($file in Get-ChildItem "$out/$stage/*/paired.csv"){
            $mode=$file.Directory.Name
            Get-Content $file.FullName | Select-Object -Skip 1 | ForEach-Object {"$mode,$_"}
        }
        @('mode,shape,round,elapsedMs,beforeNs,candidateNs,beforeBytes,candidateBytes')+$samples |
            Set-Content "$results/$stage/Samples.csv"
    }
}
