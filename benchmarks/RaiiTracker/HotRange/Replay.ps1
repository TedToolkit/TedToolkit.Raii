#requires -Version 7.2
param([Parameter(Mandatory)][string]$Root,[Parameter(Mandatory)][string]$Final,
    [string]$Results="$PSScriptRoot/Results",[int]$Jobs=6,
    [string]$Winner='SplitLocal',
    [ValidateSet('Build','Screen','Jit','Confirm','Layout','Package','Production','Verify','Shared','Evidence')]
    [string[]]$Stages=@('Build','Screen','Jit','Confirm','Layout','Package','Production','Verify','Shared','Evidence'))
$ErrorActionPreference='Stop'
$env:RAII_HOT='1'
$env:RAII_REGISTERS='1'
$env:RAII_FIRST_SINGLE=$null
$env:RAII_FIRST_SCREEN=$null
$first="$PSScriptRoot/../FirstItem"
$lab="$PSScriptRoot/../CompactRange"
$w=(New-Item -ItemType Directory -Force $Root).FullName
$f=(New-Item -ItemType Directory -Force $Final).FullName
$dest=(New-Item -ItemType Directory -Force $Results).FullName
$variants=@(& "$PSScriptRoot/Policies.ps1")+@('Slice','LocalHead','LocalSlice')
$extra=@('SplitLocal','SplitSlice','InlineSplit')
function Publish-Pairs([string[]]$Names){
    $ids=$Names+@($Names|ForEach-Object {"Copy_$_"})
    & "$lab/Build.ps1" $w -Ids $ids -Jobs $Jobs -Affinity 0xFEABAFF
}
function Write-Comparison([string]$Name,[string]$Check=''){
    dotnet "$w/analysis/Analysis.dll" $w HotRange $dest $Name $Check
    if($LASTEXITCODE){throw $Name}
}
foreach($stage in $Stages){
    switch($stage){
        Build {
            dotnet build "$first/Analysis" -c Release --source $w -p:NuGetAudit=false -m:1 -o "$w/analysis" -v:q
            if($LASTEXITCODE){throw 'Analysis'}
            Publish-Pairs (@('Before','L2','G5','Legacy')+$variants)
        }
        Screen {
            Write-Comparison Inspect
            & "$PSScriptRoot/Run.ps1" $w Screen $variants -Trials 2
            Write-Comparison Screen
        }
        Jit { & "$PSScriptRoot/Jit.ps1" $w -Results $dest }
        Confirm {
            & "$PSScriptRoot/Run.ps1" $w Confirm 'R5','Slice','Q4','S1','T1','LocalSlice','R4','S3' -Trials 6
            Write-Comparison Confirm
        }
        Layout {
            Publish-Pairs $extra
            & "$PSScriptRoot/Run.ps1" $w Layout 'Q4','SplitSlice','R5','InlineSplit','LocalSlice','SplitLocal' -Trials 4
            Write-Comparison Layout
        }
        Package {
            Publish-Pairs @('Package')
            Write-Comparison Inspect $Winner
        }
        Production {
            & "$PSScriptRoot/Run.ps1" $w Production @('Package') -Trials 10
            Write-Comparison Production
        }
        Verify {
            & "$lab/Build.ps1" $f -Ids Audit,Race -Jobs 4 -Affinity 0x154500
            pwsh -NoProfile -File "$lab/Verify.ps1" -Root $f
            if($LASTEXITCODE){throw 'Regression tests'}
        }
        Shared {
            & "$first/Run.ps1" $f -Stages Build,Trace,Final,Bench -Finalists 'Before,L2,G5,Legacy,Package'
            & "$PSScriptRoot/../LifetimeCost/Inspect.ps1" $f -HostFolder host -ResultsPath $dest -Policies Before,Package
            & "$lab/Report.ps1" $f -Results $dest -Stages Trace,Final,Bench,Memory
            & "$PSScriptRoot/Warm.ps1" $f -Results $dest
        }
        Evidence { & "$PSScriptRoot/Evidence.ps1" $f -Results $dest -Winner $Winner }
    }
}
