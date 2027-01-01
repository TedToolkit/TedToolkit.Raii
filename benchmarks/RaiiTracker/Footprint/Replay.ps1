#requires -Version 7.2
param([Parameter(Mandatory)][string]$Root,[Parameter(Mandatory)][string]$Final,
    [string]$Results="$PSScriptRoot/Results",[int]$Jobs=6,
    [string]$Winner='Mix52',
    [ValidateSet('Build','Screen','Jit','Confirm','Pads','Package','Production','Verify','Shared','Pair','Recheck','Evidence','Direct')]
    [string[]]$Stages=@('Build','Screen','Jit','Confirm','Pads','Package','Production','Verify','Shared','Pair','Recheck','Evidence','Direct'))
$ErrorActionPreference='Stop'
$env:RAII_SPILL='1'
$env:RAII_FOOTPRINT='1'
$env:RAII_SPLIT_CALL='1'
$env:RAII_HOT='1'
$env:RAII_REGISTERS='1'
$env:RAII_PAD=$env:RAII_FOLLOWUP=$env:RAII_FOCUS=$null
$env:RAII_SPILL_UNIFIED=$env:RAII_SPILL_AA=$null
$env:RAII_FIRST_SINGLE=$env:RAII_FIRST_SCREEN=$null
$b="$PSScriptRoot/.."
$first="$b/FirstItem"
$lab="$b/CompactRange"
$hot="$b/HotRange"
$spill="$b/Spill"
$w=(New-Item -ItemType Directory -Force $Root).FullName
$f=(New-Item -ItemType Directory -Force $Final).FullName
$dest=(New-Item -ItemType Directory -Force $Results).FullName
$variants=@(& "$PSScriptRoot/Policies.ps1")
$controls=@('Before','SplitLocal','M4','Legacy','G5','L2')
$extra=@('Slim','SlimJoin','SplitJoin','LoopJoin','ColdJoin')
$layout=@('Mix52','A2','Mix54','Slim','Mix58','B3','Mix55','C2','D3','B6')
function Publish-Pairs([string]$Path,[string[]]$Names){
    $ids=$Names+@($Names|ForEach-Object {"Copy_$_"})
    & "$lab/Build.ps1" $Path -Ids $ids -Jobs $Jobs -Affinity 0xFEABAFF
}
function Write-Comparison([string]$Name,[string]$Path=$w,[string]$Target=$dest,[string]$Check=''){
    dotnet "$w/analysis/Analysis.dll" $Path HotRange $Target $Name $Check
    if($LASTEXITCODE){throw $Name}
}
foreach($stage in $Stages){
    switch($stage){
        Build {
            & "$spill/Control.ps1" $w
            dotnet build "$first/Analysis" -c Release --source $w -p:NuGetAudit=false -m:1 -o "$w/analysis" -v:q
            if($LASTEXITCODE){throw 'Analysis'}
            Publish-Pairs $w ($controls+$variants)
        }
        Screen {
            Write-Comparison Inspect
            & "$hot/Run.ps1" $w Screen $variants -Trials 2
            Write-Comparison Screen
        }
        Jit {
            & "$hot/Jit.ps1" $w -Results $dest
            $env:RAII_FOLLOWUP='1'
            try{
                $null=New-Item -ItemType Directory -Force "$dest/Followup"
                & "$hot/Jit.ps1" "$w/extra" -Results "$dest/Followup" -Affinity 0xF000000
            }finally{$env:RAII_FOLLOWUP=$null}
        }
        Confirm {
            Publish-Pairs $w $extra
            Write-Comparison Inspect
            & "$hot/Run.ps1" $w Confirm 'Mix54','A2','Slim','Mix58','D3','B3','Mix55','SlimJoin','B6','SplitJoin','C2','LoopJoin','Mix52','ColdJoin' -Trials 4
            Write-Comparison Confirm
        }
        Pads {
            $env:RAII_FOCUS='1'
            try{
                foreach($pad in 4,37){
                    $env:RAII_PAD=$pad
                    $path="$w/pad$pad"
                    $target=(New-Item -ItemType Directory -Force "$dest/Pad$pad").FullName
                    Publish-Pairs $path (@('Before','SplitLocal')+$layout)
                    Write-Comparison Inspect $path $target
                    & "$hot/Run.ps1" $path Confirm $layout -Trials 4
                    Write-Comparison Confirm $path $target
                }
                & "$PSScriptRoot/CompareLayouts.ps1" -Results $dest
            }finally{$env:RAII_FOCUS=$env:RAII_PAD=$null}
        }
        Package {
            Publish-Pairs $w @('Package')
            Write-Comparison Inspect -Check $Winner
            & "$PSScriptRoot/Methods.ps1" $w $Winner -Results $dest
        }
        Production {
            & "$hot/Run.ps1" $w Production @('Package') -Trials 14
            Write-Comparison Production
        }
        Verify {
            & "$lab/Build.ps1" $f -Ids Audit,Race -Jobs 4 -Affinity 0x154500
            pwsh -NoProfile -File "$lab/Verify.ps1" -Root $f
            if($LASTEXITCODE){throw 'Regression tests'}
        }
        Shared {
            & "$first/Run.ps1" $f -Stages Build,Trace,Final,Bench -Finalists 'Before,SplitLocal,M4,L2,G5,Legacy,Package'
            & "$b/LifetimeCost/Inspect.ps1" $f -HostFolder host -ResultsPath $dest -Policies Before,Package
            & "$lab/Report.ps1" $f -Results $dest -Stages Trace,Final,Bench,Memory
            & "$spill/Repeat.ps1" $f -Results $dest
            & "$spill/PartialControl.ps1" $f -Results $dest
            & "$spill/PartialControl.ps1" $f -Results $dest -Shape Count_Plain
        }
        Pair { & "$spill/JitPair.ps1" $f -Results $dest }
        Recheck {
            $repeat=(New-Item -Type Directory -Force "$dest/Recheck").FullName
            & "$spill/JitPair.ps1" $f -Results $repeat -RunName Recheck
        }
        Evidence { & "$spill/Evidence.ps1" $w $f -Results $dest }
        Direct {
            $env:RAII_SPLIT_CALL=$null
            try {
                $direct=(New-Item -Type Directory -Force "$f-direct").FullName
                $reports=(New-Item -Type Directory -Force "$dest/Direct").FullName
                Publish-Pairs $direct @('Package')
                Write-Comparison Inspect $direct $reports
                & "$PSScriptRoot/Direct.ps1" $w $direct $reports
                & "$lab/Build.ps1" $direct -Ids Audit,Race -Jobs 4 -Affinity 0x154500
                pwsh -NoProfile -File "$lab/Verify.ps1" -Root $direct
                if($LASTEXITCODE){throw 'Shipping tests'}
                & "$first/Run.ps1" $direct -Stages Build,Trace,Bench
                & "$b/LifetimeCost/Inspect.ps1" $direct -HostFolder host -ResultsPath $reports -Policies Before,Package
                & "$lab/Report.ps1" $direct -Results $reports -Stages Trace,Bench,Memory
                & "$spill/JitPair.ps1" $direct -Results $reports
                & "$spill/PartialControl.ps1" $direct -Results $reports -Shape Count_Plain
                & "$PSScriptRoot/DirectEvidence.ps1" $w $direct $reports
            }finally{$env:RAII_SPLIT_CALL='1'}
        }
    }
}
