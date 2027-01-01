#requires -Version 7.2
param([Parameter(Mandatory)][string]$Root,[Parameter(Mandatory)][string]$Final,
    [string]$Results="$PSScriptRoot/Results",[int]$Jobs=6,[string]$Winner='C6',
    [ValidateSet('Build','Screen','JitScreen','Select','Package','Pads','Final','Layouts','JitFinal','Verify','Shared','Evidence')]
    [string[]]$Stages=@('Build','Screen','JitScreen','Select','Package','Pads','Final','Layouts','JitFinal','Verify','Shared','Evidence'))
$ErrorActionPreference='Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_CLI_USE_MSBUILD_SERVER='0'
$env:RAII_REGISTERS=$env:RAII_HOT=$env:RAII_SPILL=$env:RAII_FOOTPRINT=$env:RAII_RANGE=$env:RAII_BRANCH='1'
$env:RAII_FIRST_SINGLE=$env:RAII_FIRST_SCREEN=$env:RAII_PAD=$env:RAII_FOCUS=$env:RAII_INLINE=$null
$env:RAII_FUSE=$env:RAII_DUEL=$env:RAII_TAIL=$env:RAII_SPLIT_CALL=$env:RAII_SPILL_UNIFIED=$env:RAII_SPILL_AA=$null
$env:RAII_ROTATE=$env:RAII_TRIAL=$env:RAII_EAGER=$env:RAII_TOUCH=$env:RAII_HOLDOUT=$null
$b="$PSScriptRoot/.."
$lab="$b/CompactRange"
$w=(New-Item -Type Directory -Force $Root).FullName
$f=(New-Item -Type Directory -Force $Final).FullName
$dest=(New-Item -Type Directory -Force $Results).FullName
$ship=(New-Item -Type Directory -Force "$dest/Shipping").FullName
$controls=@('Before','Mix52','Mix48','SplitLocal','M4','L2','G5','Legacy')
$ids=@(& "$PSScriptRoot/Policies.ps1")
$extra=@('Lean','LeanExit','LeanLoop','LeanBack','LeanReverse','LeanCheck')
$short=@('Before','Mix52','Mix79','B3','A8','C6','Mix80','C5','C3','Mix69')+$extra
$focus=@('Before','Mix52','Package')
$pads=4,13,37,73
function Publish-Copies([string]$Path,[string[]]$Names){
    $copies=$Names+@($Names|ForEach-Object {"Copy_$_"})
    & "$lab/Build.ps1" $Path -Ids $copies -Jobs $Jobs -Affinity 0xFFFF00
}
function Write-BranchReport([string]$Name,[string]$Path=$w,[string]$Target=$dest){
    dotnet "$w/analysis/Analysis.dll" $Path Branch $Target $Name
    if($LASTEXITCODE){throw $Name}
}
function Test-Images([string]$Path,[string]$Target,[string]$Check=''){
    dotnet "$w/analysis/Analysis.dll" $Path HotRange $Target Inspect $Check
    if($LASTEXITCODE){throw 'Inspect'}
    Write-BranchReport Alignment $Path $Target
}
function Invoke-Timing([string]$Name,[string[]]$Names,[int]$Blocks,[string]$Path=$w,[string]$Target=$dest){
    & "$b/HotRange/Run.ps1" $Path "P-$Name" $Names -Trials $Blocks -Affinity 0x55 -ThreadMask 0x10
    if($Name -eq 'Layout'){
        & "$b/HotRange/Run.ps1" $Path E-Layout-Repeat $Names -Trials $Blocks -Affinity 0xF00000 -ThreadMask 0x100000
    }elseif($env:RAII_HOLDOUT){
        & "$b/HotRange/Run.ps1" $Path E-Final-Repeat $Names -Trials $Blocks -Affinity 0xF0000 -ThreadMask 0x10000
    }else{
        & "$b/HotRange/Run.ps1" $Path "E-$Name" $Names -Trials $Blocks -Affinity 0xF000000 -ThreadMask 0x1000000
    }
    Write-BranchReport $Name $Path $Target
}
foreach($stage in $Stages){
    switch($stage){
        Build {
            & "$PSScriptRoot/Topology.ps1" $dest
            dotnet build "$b/FirstItem/Analysis" -c Release --source $w -p:NuGetAudit=false -m:1 -o "$w/analysis" -v:q
            if($LASTEXITCODE){throw 'Analysis'}
            Publish-Copies $w ($controls+$ids)
            Publish-Copies $w $extra
            Test-Images $w $dest
        }
        Screen { Invoke-Timing Screen ($controls+$ids) 2 }
        JitScreen {
            & "$PSScriptRoot/Jit.ps1" "$w/screenjit" P -Build
            & "$PSScriptRoot/Jit.ps1" "$w/screenjit" E
            & "$PSScriptRoot/Jit.ps1" "$w/screenjit" P -Trace
            Write-BranchReport JitScreen "$w/screenjit"
            Write-BranchReport Trace "$w/screenjit"
        }
        Select { Invoke-Timing Select $short 4 }
        Package {
            Publish-Copies $w @('Package')
            Test-Images $w $dest $Winner
            & "$b/Footprint/Methods.ps1" $w $Winner -Results $dest
        }
        Pads {
            try{
                foreach($pad in $pads){
                    $env:RAII_PAD=$pad
                    Publish-Copies "$w/pad$pad" $focus
                    Test-Images "$w/pad$pad" "$dest/Pad$pad"
                }
            }finally{$env:RAII_PAD=$null}
        }
        Final {
            Invoke-Timing Final ($controls+@('Package')) 18
            $holdout=(New-Item -Type Directory -Force "$w/holdout/single").Parent.FullName
            foreach($id in 'Before','B3','Package'){
                foreach($name in $id,"Copy_$id"){
                    Copy-Item -LiteralPath "$w/single/$name" -Destination "$holdout/single/$name" -Recurse
                }
            }
            try{
                $env:RAII_HOLDOUT='1'
                Invoke-Timing Final @('Before','B3','Package') 12 $holdout "$dest/Holdout"
            }finally{$env:RAII_HOLDOUT=$null}
        }
        Layouts {
            Invoke-Timing Layout $focus 6
            foreach($pad in $pads){Invoke-Timing Layout $focus 6 "$w/pad$pad" "$dest/Pad$pad"}
            & "$PSScriptRoot/Sensitivity.ps1" $dest
        }
        JitFinal {
            & "$PSScriptRoot/Jit.ps1" "$w/finaljit" E -Final -Build -Trace
            Write-BranchReport Trace "$w/finaljit" $ship
            & "$PSScriptRoot/Jit.ps1" "$w/finaljit" P -Final
            & "$PSScriptRoot/Jit.ps1" "$w/finaljit" E -Final
            Write-BranchReport JitFinal "$w/finaljit"
            try{
                $env:RAII_EAGER='1'
                & "$PSScriptRoot/Jit.ps1" "$w/eager" E -Final -Build -Trace
                Write-BranchReport Trace "$w/eager" "$dest/Eager"
            }finally{$env:RAII_EAGER=$null}
            & "$PSScriptRoot/Touch.ps1" $w $dest
            & "$PSScriptRoot/Touch.ps1" $w $dest -Memory
            & "$PSScriptRoot/Touch.ps1" $w $dest -Memory -EqualPath
            & "$b/RangeDispatch/JitHot.ps1" "$w/finaljit" $ship -Ids Before,Package -Blocks 18 -Affinity 0x5500 -ThreadMask 0x100 -Run PairP
            & "$b/RangeDispatch/JitHot.ps1" "$w/finaljit" $ship -Ids Before,Package -Blocks 18 -Affinity 0xF00000 -ThreadMask 0x100000 -Run PairE
        }
        Verify {
            & "$lab/Build.ps1" $f -Ids Audit,Race -Jobs 4 -Affinity 0xFFFF00
            pwsh -NoProfile -File "$lab/Verify.ps1" -Root $f
            if($LASTEXITCODE){throw 'Regression tests'}
        }
        Shared {
            & "$b/FirstItem/Run.ps1" $f -Stages Build,Final,Bench -Affinity 0x5500 -Finalists (($controls+@('Package')) -join ',')
            & "$lab/Report.ps1" $f -Results $ship -Stages Final,Bench
        }
        Evidence {
            & "$b/Registers/Evidence.ps1" $f -Results $ship
            & "$PSScriptRoot/Check.ps1" $dest $f $w
        }
    }
}
