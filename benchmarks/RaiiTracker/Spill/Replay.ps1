#requires -Version 7.2
param([Parameter(Mandatory)][string]$Root,[Parameter(Mandatory)][string]$Final,[string]$Shipping="$Final-shipping",
    [string]$Results="$PSScriptRoot/Results",[int]$Jobs=6,
    [string]$Winner='Mix48',
    [ValidateSet('Build','Screen','Jit','Confirm','Package','Production','Verify','Shared','Pair','Evidence','Shipping')]
    [string[]]$Stages=@('Build','Screen','Jit','Confirm','Package','Production','Verify','Shared','Pair','Evidence','Shipping'))
$ErrorActionPreference='Stop'
$env:RAII_SPILL='1'
$env:RAII_SPILL_UNIFIED='1'
$env:RAII_SPILL_AA=$null
$hot="$PSScriptRoot/../HotRange"
$env:RAII_HOT='1'
$env:RAII_REGISTERS='1'
$env:RAII_FIRST_SINGLE=$null
$env:RAII_FIRST_SCREEN=$null
$first="$PSScriptRoot/../FirstItem"
$lab="$PSScriptRoot/../CompactRange"
$w=(New-Item -ItemType Directory -Force $Root).FullName
$f=(New-Item -ItemType Directory -Force $Final).FullName
$dest=(New-Item -ItemType Directory -Force $Results).FullName
$variants=@(& "$PSScriptRoot/Policies.ps1")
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
            & "$PSScriptRoot/Control.ps1" $w
            dotnet build "$first/Analysis" -c Release --source $w -p:NuGetAudit=false -m:1 -o "$w/analysis" -v:q
            if($LASTEXITCODE){throw 'Analysis'}
            Publish-Pairs (@('Before','M4','L2','G5','Legacy')+$variants)
        }
        Screen {
            Write-Comparison Inspect
            & "$hot/Run.ps1" $w Screen $variants -Trials 2
            Write-Comparison Screen
        }
        Jit { & "$hot/Jit.ps1" $w -Results $dest }
        Confirm {
            & "$hot/Run.ps1" $w Confirm 'Mix49','V4','U5','Mix50','W1','X3','Mix48','V2','X4','U1','W3' -Trials 4
            Write-Comparison Confirm
        }
        Package {
            Publish-Pairs @('Package')
            Write-Comparison Inspect $Winner
        }
        Production {
            & "$hot/Run.ps1" $w Production @('Package') -Trials 12
            Write-Comparison Production
        }
        Verify {
            & "$lab/Build.ps1" $f -Ids Audit,Race -Jobs 4 -Affinity 0x154500
            pwsh -NoProfile -File "$lab/Verify.ps1" -Root $f
            if($LASTEXITCODE){throw 'Regression tests'}
        }
        Shared {
            & "$first/Run.ps1" $f -Stages Build,Trace,Final,Bench -Finalists 'Before,M4,L2,G5,Legacy,Package'
            & "$PSScriptRoot/../LifetimeCost/Inspect.ps1" $f -HostFolder host -ResultsPath $dest -Policies Before,Package
            & "$lab/Report.ps1" $f -Results $dest -Stages Trace,Final,Bench,Memory
        }
        Pair { & "$PSScriptRoot/JitPair.ps1" $f -Results $dest }
        Evidence { & "$PSScriptRoot/Evidence.ps1" $w $f -Results $dest }
        Shipping { & "$PSScriptRoot/Shipping.ps1" $w $Shipping -Results $dest -Jobs $Jobs }
    }
}
