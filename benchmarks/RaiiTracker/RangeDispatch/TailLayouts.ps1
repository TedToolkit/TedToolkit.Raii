# Retest the chosen AOT writer at the same four shifted addresses.
param([string]$Root,[string]$Results)
$ErrorActionPreference='Stop'
$env:RAII_FOCUS='1'
$base="$PSScriptRoot/.."
try {
    foreach($pad in 4,13,37,73){
        $env:RAII_PAD=$pad
        $path=(New-Item -Type Directory -Force "$Root/tail/pad$pad/single").Parent.FullName
        $target=(New-Item -Type Directory -Force "$Results/Tail/Pad$pad").FullName
        & "$base/CompactRange/Build.ps1" $path -Ids FuseTailInline,Copy_FuseTailInline -Jobs 2 -Affinity 0xF000000
        foreach($id in 'Before','SplitLocal','Copy_Before','Copy_SplitLocal'){
            Copy-Item -LiteralPath "$Root/pad$pad/single/$id" -Destination "$path/single/$id" -Recurse
        }
        dotnet "$Root/dispatch/Analysis.dll" $path HotRange $target Inspect ''
        if($LASTEXITCODE){throw "Layout $pad"}
        & "$base/HotRange/Run.ps1" $path Confirm @('FuseTailInline') -Trials 6 -Affinity 0xF000000 -ThreadMask 0x1000000
        dotnet "$Root/dispatch/Analysis.dll" $path HotRange $target Confirm ''
        if($LASTEXITCODE){throw "Confirm $pad"}
    }
    & "$base/Footprint/CompareLayouts.ps1" -Results "$Results/Tail" -Pads 4,13,37,73 -Reference Mix52 -Candidate FuseTailInline
}finally{$env:RAII_FOCUS=$env:RAII_PAD=$null}
