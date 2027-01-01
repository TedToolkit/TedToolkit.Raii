#requires -Version 7.2
param([Parameter(Mandatory)][string]$Root,[Parameter(Mandatory)][string]$Shipping,
    [string]$Results="$PSScriptRoot/Results",[int]$Jobs=6,
    [ValidateSet('Publish','Jit','Verify','Production','Native','Evidence')]
    [string[]]$Stages=@('Publish','Jit','Verify','Production','Native','Evidence'))
$ErrorActionPreference='Stop'
$env:RAII_SPILL='1'
$env:RAII_HOT='1'
$env:RAII_REGISTERS='1'
$env:RAII_SPILL_UNIFIED=$null
$env:RAII_SPILL_AA=$null
$env:RAII_FIRST_SINGLE=$null
$env:RAII_FIRST_SCREEN=$null
$w=(Resolve-Path $Root).Path
$a=(New-Item -ItemType Directory -Force $Shipping).FullName
$res=(New-Item -ItemType Directory -Force "$Results/Shipping").FullName
$s=$PSScriptRoot
$b="$s/.."
$k="$b/FirstItem"
$r="$b/HotRange"
$l="$b/LifetimeCost"
$z="$b/CompactRange"
foreach($stage in $Stages){
    switch($stage){
        Publish {
            & "$z/Build.ps1" $a -Ids Package,Copy_Package,Audit,Race -Jobs $Jobs -Affinity 0xFEABAFF
        }
        Jit {
            & "$b/Admission/Observe.ps1" $a config
            dotnet build "$k/Bench" -c Release --source $a -p:NuGetAudit=false -m:1 -o "$a/host" -v:q
            if($LASTEXITCODE){throw 'Host'}
            & "$s/JitPair.ps1" $a -Results $res
            & "$k/Run.ps1" $a -Stages Trace,Final,Bench -Modes 'server-off','workstation-off','server-on','workstation-on' -Finalists 'Before,M4,L2,G5,Legacy,Package'
        }
        Verify {
            pwsh -NoProfile -File "$z/Verify.ps1" -Root $a
            if($LASTEXITCODE){throw 'Regression tests'}
        }
        Production {
            foreach($name in 'Before','M4','L2','G5','Legacy'){
                foreach($id in $name,"Copy_$name"){
                    Copy-Item -Recurse -LiteralPath "$w/single/$id" -Destination "$a/single/$id"
                }
            }
            & "$s/Methods.ps1" $w $a -Results $res
            dotnet "$w/analysis/Analysis.dll" $a HotRange $res Inspect
            if($LASTEXITCODE){throw 'Shipping inspection'}
            & "$r/Run.ps1" $a Production @('Package') -Trials 12
            dotnet "$w/analysis/Analysis.dll" $a HotRange $res Production
            if($LASTEXITCODE){throw 'Shipping production'}
        }
        Native {
            & "$k/Publish.ps1" $a -Affinity 0x154500
            & "$k/Run.ps1" $a -Stages Final -Modes 'server-native','workstation-native' -Finalists 'Before,M4,L2,G5,Legacy,Package'
            & "$l/Inspect.ps1" $a -HostFolder host -ResultsPath $res -Policies Before,Package
            & "$z/Report.ps1" $a -Results $res -Stages Trace,Final,Bench,Memory
            & "$s/Repeat.ps1" $a -Results $res
            & "$s/PartialControl.ps1" $a -Results $res
        }
        Evidence { & "$s/Evidence.ps1" $w $a -Results $res }
    }
}
