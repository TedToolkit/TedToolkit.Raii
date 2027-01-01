# Measure the unpadded candidate on the same processor as all four shifted runs.
param([string]$Root,[string]$Results)
$ErrorActionPreference='Stop'
$env:RAII_FOCUS='1'
$base="$PSScriptRoot/.."
try {
    $path=(New-Item -Type Directory -Force "$Root/tail/matched/single").Parent.FullName
    $target=(New-Item -Type Directory -Force "$Results/Tail/Matched").FullName
    foreach($id in 'Before','SplitLocal','FuseTailInline'){
        foreach($image in $id,"Copy_$id"){
            Copy-Item -LiteralPath "$Root/tail/single/$image" -Destination "$path/single/$image" -Recurse
        }
    }
    dotnet "$Root/dispatch/Analysis.dll" $path HotRange $target Inspect ''
    if($LASTEXITCODE){throw 'Placement'}
    & "$base/HotRange/Run.ps1" $path Confirm @('FuseTailInline') -Trials 6 -Affinity 0xF000000 -ThreadMask 0x1000000
    dotnet "$Root/dispatch/Analysis.dll" $path HotRange $target Confirm ''
    if($LASTEXITCODE){throw 'Placement timing'}
    & "$base/Footprint/CompareLayouts.ps1" -Results $target -Pads 4,13,37,73 -Reference Mix52 -Candidate FuseTailInline -PadRoot "$Results/Tail"
}finally{$env:RAII_FOCUS=$null}
