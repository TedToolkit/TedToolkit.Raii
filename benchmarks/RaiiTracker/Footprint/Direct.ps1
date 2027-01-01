# Use the six previously verified pairs with two fresh publishes of the shipping tracker.
param([string]$baseRoot,[string]$directRoot,[string]$resultsPath)
$ErrorActionPreference='Stop'
$b="$PSScriptRoot/.."
$hot="$b/HotRange"
$first="$b/FirstItem"
foreach($name in 'Before','SplitLocal','M4','Legacy','G5','L2'){
    foreach($id in $name,"Copy_$name"){
        foreach($gc in 'server','workstation'){
            $rel="single/$id/net11.0/$gc/native"
            $target=New-Item -Type Directory -Force "$directRoot/$rel"
            foreach($file in 'Native.exe','verified.txt','native.hash','tracker.txt'){Copy-Item -LiteralPath "$baseRoot/$rel/$file" -Destination $target.FullName}
        }
    }
}
& "$hot/Run.ps1" $directRoot Direct @('Package') -Trials 14
dotnet build "$first/Analysis" -c Release --source $directRoot -p:NuGetAudit=false -m:1 -o "$directRoot/hot-analysis" -v:q
if($LASTEXITCODE){throw 'Direct analysis'}
dotnet "$directRoot/hot-analysis/Analysis.dll" $directRoot HotRange $resultsPath Direct ''
if($LASTEXITCODE){throw 'Direct timings'}
