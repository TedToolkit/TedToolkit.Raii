#requires -Version 7.2
param([Parameter(Mandatory)][string]$Root,[Parameter(Mandatory)][string]$Final,
    [string]$Results="$PSScriptRoot/Results",[int]$Jobs=7,[string]$Winner='LocalRead',
    [ValidateSet('Build','Screen','Select','Package','Verify','Shared','Final','Jit','Evidence')]
    [string[]]$Stages=@('Build','Screen','Select','Package','Verify','Shared','Final','Jit','Evidence'))
$ErrorActionPreference='Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_CLI_USE_MSBUILD_SERVER='0'
$env:RAII_REGISTERS=$env:RAII_HOT=$env:RAII_SPILL=$env:RAII_FOOTPRINT=$env:RAII_RANGE=$env:RAII_BRANCH=$env:RAII_BULK=$env:RAII_SUFFIX='1'
$env:RAII_FIRST_SINGLE=$env:RAII_FIRST_SCREEN=$env:RAII_PAD=$env:RAII_FOCUS=$env:RAII_INLINE=$null
$env:RAII_FUSE=$env:RAII_DUEL=$env:RAII_TAIL=$env:RAII_SPLIT_CALL=$env:RAII_SPILL_UNIFIED=$env:RAII_SPILL_AA=$null
$env:RAII_ROTATE=$env:RAII_TRIAL=$env:RAII_EAGER=$env:RAII_TOUCH=$env:RAII_HOLDOUT=$null
$b="$PSScriptRoot/.."
$lab="$b/CompactRange"
$branch="$b/BranchLayout"
$w=(New-Item -Type Directory -Force $Root).FullName
$f=(New-Item -Type Directory -Force $Final).FullName
$dest=(New-Item -Type Directory -Force $Results).FullName
$ship=(New-Item -Type Directory -Force "$dest/Shipping").FullName
$ctrl=@('Before','Tail','Mix52','Mix48','SplitLocal','M4','L2','G5','Legacy','C6Base')
$ids=@(& "$PSScriptRoot/Policies.ps1")
$extra=@('SharedExit','LocalExit','LocalBool','Restart','ArrayExit','Outline')+@('LocalRead','LocalCall','DirectRead','DirectCall','SyncResume','QuickResume','ShortResume','Recheck')
$short=@('Before','C6Base','Mix98','Mix104','B4','B5','Mix93','D4','A5','B3','C7','B6')+$extra
$an="$w/analysis/Analysis.dll"
function Publish-Copies([string[]]$Names){
    $copies=$Names+@($Names|ForEach-Object {"Copy_$_"})
    & "$lab/Build.ps1" $w -Ids $copies -Jobs $Jobs -Affinity 0xFFFFF55
}
function Write-Results([string]$Name,[string]$Path=$w,[string]$Target=$dest){
    dotnet $an $Path Branch $Target $Name
    if($LASTEXITCODE){throw $Name}
}
function Test-Images{
    dotnet $an $w HotRange $dest Inspect
    if($LASTEXITCODE){throw 'Inspect'}
    dotnet $an $w BulkCode $dest
    if($LASTEXITCODE){throw 'Methods'}
    Write-Results Alignment
}
function Invoke-NativePass([string]$Name,[string[]]$Names,[int]$Blocks){
    & "$b/HotRange/Run.ps1" $w "P-$Name" $Names -Trials $Blocks -Affinity 0x55 -ThreadMask 0x10
    if($Name -eq 'Screen'){
        & "$b/HotRange/Run.ps1" $w "E-$Name" $Names -Trials $Blocks -Affinity 0xF000000 -ThreadMask 0x1000000
    }else{
        & "$b/HotRange/Run.ps1" $w "E-$Name" $Names -Trials $Blocks -Affinity 0xF000000 -ThreadMask 0x1000000 -OnlyGc workstation
        & "$b/HotRange/Run.ps1" $w "E-$Name" $Names -Trials $Blocks -Affinity 0xF0000 -ThreadMask 0x10000 -OnlyGc server
    }
    if($Name -eq 'Resident'){
        & "$PSScriptRoot/Resident.ps1" $w $dest
    }else{Write-Results $Name}
}
foreach($stage in $Stages){
    switch($stage){
        Build {
            & "$branch/Topology.ps1" $dest
            dotnet build "$b/FirstItem/Analysis" -c Release --source $w -p:NuGetAudit=false -m:1 -o "$w/analysis" -v:q
            if($LASTEXITCODE){throw 'Analysis'}
            Publish-Copies $ctrl
            Publish-Copies $ids
            Test-Images
            & "$branch/Jit.ps1" "$w/screenjit" P -Build -Trace
            Write-Results Trace "$w/screenjit"
        }
        Screen {
            Invoke-NativePass Screen ($ctrl+$ids) 2
            & "$branch/Jit.ps1" "$w/screenjit" P
            & "$branch/Jit.ps1" "$w/screenjit" E
            Write-Results JitScreen "$w/screenjit"
        }
        Select {
            if($extra.Count){
                Publish-Copies $extra
                Test-Images
            }
            Invoke-NativePass Select $short 4
        }
        Package {
            Publish-Copies @('Package')
            Test-Images
            & "$PSScriptRoot/Compare.ps1" $dest $Winner
            & "$b/Footprint/Methods.ps1" $w $Winner -Results $dest
            & "$branch/Jit.ps1" "$w/finaljit" P -Final -Build -Trace
            Write-Results Trace "$w/finaljit" $ship
        }
        Verify {
            & "$lab/Build.ps1" $f -Ids Audit,Race -Jobs 4 -Affinity 0xFFFF00
            pwsh -NoProfile -File "$lab/Verify.ps1" -Root $f
            if($LASTEXITCODE){throw 'Regression tests'}
        }
        Shared {
            & "$b/FirstItem/Run.ps1" $f -Stages Build,Final -Affinity 0x5500 -Finalists (($ctrl+@('Package')) -join ',')
            & "$b/FirstItem/Run.ps1" $f -Stages Bench -Affinity 0xF00000
            & "$b/BulkScan/Repeat.ps1" $f $dest
            & "$lab/Report.ps1" $f -Results $ship -Stages Final,Bench
        }
        Final {
            Invoke-NativePass Final ($ctrl+@('Package')) 22
            Invoke-NativePass Resident @('Before','Package') 48
        }
        Jit {
            & "$branch/Jit.ps1" "$w/finaljit" P -Final
            & "$branch/Jit.ps1" "$w/finaljit" E -Final
            Write-Results JitFinal "$w/finaljit"
            & "$b/BulkScan/ConfirmFirst.ps1" "$w/finaljit" $dest
        }
        Evidence {
            & "$b/Registers/Evidence.ps1" $f -Results $ship
            & "$b/BulkScan/Check.ps1" $dest $f $w
        }
    }
}
