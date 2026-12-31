#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory,[switch]$AnalyzeOnly)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $OutputDirectory).Path
$root=(New-Item -Type Directory -Force "$out/repeat").FullName
if(!$AnalyzeOnly){
    $null=New-Item -Type Directory -Force "$root/bin"
    foreach($tfm in 'net11.0','net10.0','net9.0','net8.0'){
        Copy-Item "$out/$tfm.hash" "$root/"
        Copy-Item "$out/bin/$tfm" "$root/bin/" -Recurse -Force
        foreach($gc in 'workstation','server'){
            foreach($mode in 'on','off','native'){
                $path=if($mode -eq 'native'){"$tfm/$gc/native"}else{"$tfm/$gc/$mode/blend"}
                $dir=(New-Item -Type Directory -Force "$root/$path").FullName
                if($mode -eq 'native'){
                    Copy-Item "$out/$path/Native.exe","$out/$path/native.hash" $dir
                }else{
                    Copy-Item "$out/$path/mode.json" $dir
                }
            }
        }
    }
    & "$PSScriptRoot/Matrix.ps1" $root -Stage Pairs -CPU 10,12,14,18,20,22
    & "$PSScriptRoot/Matrix.ps1" $root -Stage Pairs -CPU 22,20,18,14,12,10 -Reverse
}
dotnet "$PSScriptRoot/Analysis/bin/Release/net11.0/Analysis.dll" $root --pairs
if($LASTEXITCODE){throw 'Invalid repeat'}
foreach($name in 'Pairs','Grid','Scores','Environments','Contrasts'){Copy-Item "$root/$name.csv" "$out/Repeat$name.csv" -Force}

