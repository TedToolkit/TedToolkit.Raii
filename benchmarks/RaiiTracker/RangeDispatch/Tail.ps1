param([string]$Root,[string]$Results,[int]$Jobs=4)
$ErrorActionPreference='Stop'
$base="$PSScriptRoot/.."
$env:RAII_FOCUS='1'
try{
    $path=(New-Item -Type Directory -Force "$Root/tail/single").Parent.FullName
    $target=(New-Item -Type Directory -Force "$Results/Tail").FullName
    & "$base/CompactRange/Build.ps1" $path -Ids FuseTail,Copy_FuseTail,FuseTailInline,Copy_FuseTailInline -Jobs $Jobs -Affinity 0xAA1055
    foreach($id in 'Before','SplitLocal','FuseCold','FuseOverflow'){
        foreach($image in $id,"Copy_$id"){
            Copy-Item -LiteralPath "$Root/single/$image" -Destination "$path/single/$image" -Recurse
        }
    }
    dotnet "$Root/dispatch/Analysis.dll" $path HotRange $target Inspect ''
    if($LASTEXITCODE){throw 'Inspect tail dispatch'}
    & "$base/HotRange/Run.ps1" $path Confirm @('FuseCold','FuseOverflow','FuseTail','FuseTailInline') -Trials 12
    dotnet "$Root/dispatch/Analysis.dll" $path HotRange $target Confirm ''
    if($LASTEXITCODE){throw 'Rank tail dispatch'}
}finally{$env:RAII_FOCUS=$null}
