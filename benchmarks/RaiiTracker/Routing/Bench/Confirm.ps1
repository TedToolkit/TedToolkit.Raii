#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory,[switch]$AnalyzeOnly,[switch]$FinalPass)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $OutputDirectory).Path
$folder=if($FinalPass){"serial"}else{"confirm"}
$root=(New-Item -Type Directory -Force "$out/$folder").FullName
if(!$AnalyzeOnly){
    $null=New-Item -Type Directory -Force "$root/bin"
    Copy-Item "$out/net11.0.hash" "$root/"
    Copy-Item "$out/bin/net11.0" "$root/bin/" -Recurse -Force
    # One configuration at a time. Use the same physical cores throughout.
    if([Environment]::ProcessorCount -ge 16){
        [Diagnostics.Process]::GetCurrentProcess().ProcessorAffinity=[intptr]0x154
    }
    $env:RAII_SET='B,P3,X1,Y3,Y7,Y8,Y10'
    $project=if(Test-Path "$out/clean/Bench/bin/Release/net11.0/Bench.dll"){"$out/clean"}else{"$PSScriptRoot/.."}
    & "$PSScriptRoot/../../Inlining/Run.ps1" $root -Stage Bench -Framework net11.0 -ProjectRoot $project
}
$results=foreach($gc in 'workstation','server'){
    foreach($mode in 'on','off'){
        $dir="$root/net11.0/$gc/$mode/blend"
        $rows=Import-Csv "$dir/Bdn.csv"
        if($rows.Count -ne 7*51*12){throw "Incomplete rerun $dir"}
        foreach($group in ($rows | Group-Object suite,input)){
            $baseline=0
            foreach($p in 'B','P3','X1','Y3','Y7','Y8','Y10'){
                [double[]]$values=$group.Group.Where({$_.policy -eq $p}).ns
                if($values.Length -ne 12){throw $p}
                [array]::Sort($values)
                $median=($values[5]+$values[6])/2
                if($p -eq 'B'){$baseline=$median}
                [pscustomobject]@{gc=$gc;mode=$mode;suite=$group.Group[0].suite;input=$group.Group[0].input;policy=$p
                    ns=$median;percent=[math]::Round(100*($median/$baseline-1),3);min=$values[0];max=$values[-1]}
            }
        }
    }
}
$dest=if($FinalPass){"Serial.csv"}else{"Confirm.csv"}
$results|Export-Csv "$out/$dest"



