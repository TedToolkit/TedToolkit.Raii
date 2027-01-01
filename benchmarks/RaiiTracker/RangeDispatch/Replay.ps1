#requires -Version 7.2
param([Parameter(Mandatory)][string]$Root,[Parameter(Mandatory)][string]$Final,
    [string]$Results="$PSScriptRoot/Results",[int]$Jobs=6,[string]$Winner='FuseCold',
    [ValidateSet('Build','Screen','Jit','Confirm','Layouts','Inline','InlineJit','Tail','TailJit','TailLayouts','Package','Verify','Shared','Pair','Production','Evidence','Release')]
    [string[]]$Stages=@('Build','Screen','Jit','Confirm','Layouts','Inline','InlineJit','Tail','TailJit','TailLayouts','Package','Verify','Shared','Pair','Production','Evidence','Release'))
$ErrorActionPreference='Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_CLI_USE_MSBUILD_SERVER='0'
$env:RAII_REGISTERS=$env:RAII_HOT=$env:RAII_SPILL=$env:RAII_FOOTPRINT=$env:RAII_RANGE='1'
$env:RAII_FIRST_SINGLE=$env:RAII_FIRST_SCREEN=$env:RAII_PAD=$env:RAII_FOCUS=$env:RAII_INLINE=$null
$env:RAII_FUSE=$env:RAII_DUEL=$env:RAII_TAIL=$env:RAII_SPLIT_CALL=$env:RAII_SPILL_UNIFIED=$env:RAII_SPILL_AA=$null
# Keep the complete first comparison reproducible after selecting a new writer.
$env:RAII_TRIAL=if($Winner -eq 'FuseCold'){'1'}else{$null}
$b="$PSScriptRoot/.."
$first="$b/FirstItem"
$hot="$b/HotRange"
$spill="$b/Spill"
$lab="$b/CompactRange"
$w=(New-Item -Type Directory -Force $Root).FullName
$f=(New-Item -Type Directory -Force $Final).FullName
$dest=(New-Item -Type Directory -Force $Results).FullName
$controls=@('Before','Mix48','SplitLocal','M4','L2','G5','Legacy')
$variants=@(& "$PSScriptRoot/Policies.ps1")
$extra=@('Fuse','FuseCold','FuseOverflow','FuseCompact')
$layout=@('Mix64','FuseCold','Mix68','Fuse')
$short=@('Mix64','FuseCold','Mix68','Fuse','Mix59','FuseCompact','Mix66','Mix67','A6','A2','FuseOverflow','Mix62')
function Publish-Copies([string]$Path,[string[]]$Names){
    $ids=$Names+@($Names|ForEach-Object {"Copy_$_"})
    & "$lab/Build.ps1" $Path -Ids $ids -Jobs $Jobs -Affinity 0xFEABAFF
}
function Write-RangeReport([string]$Stage,[string]$Path=$w,[string]$Target=$dest,[string]$Check=''){
    dotnet "$w/dispatch/Analysis.dll" $Path HotRange $Target $Stage $Check
    if($LASTEXITCODE){throw $Stage}
}
function Invoke-JitScreen([string]$Path,[string]$Target,[string[]]$Names){
    & "$hot/Jit.ps1" $Path -Results $Target
    & "$PSScriptRoot/JitHot.ps1" "$Path/Jit" $Target -Ids ($controls+@('Package')+$Names)
    & "$PSScriptRoot/Trace.ps1" $Path $Names
    foreach($step in 'Trace','Hot'){
        dotnet "$w/dispatch/Analysis.dll" "$Path/Jit" Dispatch $Target $step
        if($LASTEXITCODE){throw $step}
    }
}
foreach($stage in $Stages){
    switch($stage){
        Build {
            dotnet build "$first/Analysis" -c Release --source $w -p:NuGetAudit=false -m:1 -o "$w/dispatch" -v:q
            if($LASTEXITCODE){throw 'Analysis'}
            & "$spill/Control.ps1" $w
            Publish-Copies $w ($controls+$variants)
        }
        Screen {
            & "$hot/Run.ps1" $w Screen $variants -Trials 2 -Affinity 0x154500 -ThreadMask 0x400
            Write-RangeReport Inspect
            Write-RangeReport Screen
        }
        Jit {
            Invoke-JitScreen $w $dest $variants
            $env:RAII_FUSE='1'
            try{
                $target=(New-Item -Type Directory -Force "$dest/Fuse").FullName
                Invoke-JitScreen "$w/fuse" $target $extra
            }finally{$env:RAII_FUSE=$null}
            & "$PSScriptRoot/Rotate.ps1" $w $dest
        }
        Confirm {
            $target=(New-Item -Type Directory -Force "$dest/Fuse").FullName
            Publish-Copies "$w/fuse" $extra
            Write-RangeReport Inspect "$w/fuse" $target
            foreach($dir in Get-ChildItem "$w/fuse/single" -Directory){
                Copy-Item -LiteralPath $dir.FullName -Destination "$w/single/$($dir.Name)" -Recurse
            }
            & "$hot/Run.ps1" $w Confirm $short -Trials 4 -Affinity 0x154500 -ThreadMask 0x400
            Write-RangeReport Inspect
            Write-RangeReport Confirm
            $env:RAII_FOCUS='1'
            try{
                & "$hot/Run.ps1" $w Direct $layout -Trials 12 -Affinity 0x154500 -ThreadMask 0x400
                Write-RangeReport Direct
            }finally{$env:RAII_FOCUS=$null}
        }
        Layouts {
            $env:RAII_FOCUS='1'
            try{
                foreach($pad in 4,13,37,73){
                    $env:RAII_PAD=$pad
                    $path="$w/pad$pad"
                    $target=(New-Item -Type Directory -Force "$dest/Pad$pad").FullName
                    Publish-Copies $path @('Before','SplitLocal','Mix64','Fuse','FuseCold','Mix68')
                    Write-RangeReport Inspect $path $target
                    & "$hot/Run.ps1" $path Confirm $layout -Trials 4 -Affinity 0xF000000 -ThreadMask 0x1000000
                    Write-RangeReport Confirm $path $target
                }
            }finally{$env:RAII_FOCUS=$env:RAII_PAD=$null}
            & "$PSScriptRoot/Overflow.ps1" $w $dest -Jobs 2
            & "$b/Footprint/CompareLayouts.ps1" -Results $dest -Pads 4,13,37,73 -Reference Mix52 -Candidate FuseCold
        }
        Inline {
            $env:RAII_FOCUS='1'
            try{
                $path=(New-Item -Type Directory -Force "$w/inline/single").Parent.FullName
                $target=(New-Item -Type Directory -Force "$dest/Inline").FullName
                & "$lab/Build.ps1" $path -Ids FuseInline,Copy_FuseInline -Jobs 2 -Affinity 0xF000000
                foreach($id in 'Before','SplitLocal','FuseCold'){
                    foreach($image in $id,"Copy_$id"){
                        Copy-Item -LiteralPath "$w/single/$image" -Destination "$path/single/$image" -Recurse
                    }
                }
                Write-RangeReport Inspect $path $target
                & "$hot/Run.ps1" $path Confirm @('FuseCold','FuseInline') -Trials 8 -Affinity 0xF000000 -ThreadMask 0x1000000
                Write-RangeReport Confirm $path $target
            }finally{$env:RAII_FOCUS=$null}
        }
        InlineJit {
            $env:RAII_INLINE='1'
            try {
                & "$PSScriptRoot/Rotate.ps1" "$w/inline" "$dest/Inline" -Affinity 0xF000000 -ThreadMask 0x1000000 -Analysis "$w/dispatch/Analysis.dll"
            } finally { $env:RAII_INLINE=$null }
        }
        Tail { & "$PSScriptRoot/Tail.ps1" $w $dest }
        TailLayouts {
            & "$PSScriptRoot/TailLayouts.ps1" $w $dest
            & "$PSScriptRoot/Placement.ps1" $w $dest
        }
        TailJit {
            $env:RAII_TAIL='1'
            try {
                & "$PSScriptRoot/Rotate.ps1" "$w/tail" "$dest/Tail" -Analysis "$w/dispatch/Analysis.dll"
            } finally { $env:RAII_TAIL=$null }
        }
        Package {
            Publish-Copies $w @('Package')
            Write-RangeReport Inspect -Check $Winner
            & "$b/Footprint/Methods.ps1" $w $Winner -Results $dest
        }
        Verify {
            & "$lab/Build.ps1" $f -Ids Audit,Race -Jobs 4 -Affinity 0x154500
            pwsh -NoProfile -File "$lab/Verify.ps1" -Root $f
            if($LASTEXITCODE){throw 'Regression tests'}
        }
        Shared {
            & "$first/Run.ps1" $f -Stages Build,Trace,Final,Bench -Finalists 'Before,Mix48,SplitLocal,M4,L2,G5,Legacy,Package'
            & "$b/LifetimeCost/Inspect.ps1" $f -HostFolder host -ResultsPath $dest -Policies Before,Package
            & "$lab/Report.ps1" $f -Results $dest -Stages Trace,Final,Bench,Memory
            $finalTrace=(New-Item -Type Directory -Force "$dest/Shipping").FullName
            dotnet "$w/dispatch/Analysis.dll" $f Dispatch $finalTrace Trace
            if($LASTEXITCODE){throw 'Final trace'}
        }
        Pair { & "$spill/JitPair.ps1" $f -Results $dest -Blocks 18 -Affinity 0xF000000 -ThreadMask 0x1000000 }
        Production {
            & "$hot/Run.ps1" $w Production @('Package') -Trials 16
            Write-RangeReport Production
        }
        Evidence {
            & "$spill/Evidence.ps1" $w $f -Results $dest
            & "$PSScriptRoot/Check.ps1" -Results $dest
        }
        Release {
            $release=(New-Item -Type Directory -Force "$w/release/single").Parent.FullName
            foreach($id in ($controls+@('FuseTailInline'))){
                $source=if($id -eq 'FuseTailInline'){"$w/tail"}else{$w}
                foreach($image in $id,"Copy_$id"){
                    Copy-Item -LiteralPath "$source/single/$image" -Destination "$release/single/$image" -Recurse
                }
            }
            Copy-Item -LiteralPath "$w/dispatch" -Destination "$release/dispatch" -Recurse
            # The writer order control always compares Mix52 with itself.
            $null=New-Item -Type Directory -Force "$release/control"
            Copy-Item -LiteralPath "$w/control/writers.csv" -Destination "$release/control"
            & $PSCommandPath $release "$f-release" -Results "$dest/Release" -Winner FuseTailInline -Jobs $Jobs -Stages Package,Verify,Shared,Pair,Production,Evidence
            $env:RAII_TRIAL=$null
            & "$spill/PartialControl.ps1" "$f-release" -Results "$dest/Release" -Affinity 0x154500
            & "$hot/Run.ps1" $release Stress @('Package') -Trials 12
            & "$PSScriptRoot/Stress.ps1" $release "$dest/Release"
        }
    }
}
