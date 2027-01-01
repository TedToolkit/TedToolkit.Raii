#requires -Version 7.2
param(
    [Parameter(Mandatory)][string]$Root,
    [ValidateSet('Build','Check','Solo','Memory','Trace','Timing','Confirm','Report')]
    [string[]]$Stages=@('Build','Check','Solo','Memory','Trace','Timing','Confirm','Report'),
    [int]$Jobs=4
)
$ErrorActionPreference='Stop'
if(!$IsWindows -or [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne 'X64' -or
    !(dotnet --list-runtimes | Select-String '^Microsoft.NETCore.App 11\.0\.1 ')){
    throw 'The D4 control requires the Windows x64 .NET 11.0.1 laboratory runtime.'
}
$shared="$PSScriptRoot/../Admission"
$out=(New-Item -Type Directory -Force $Root).FullName
function Invoke-Step([string]$File,[string[]]$Arguments){
    # Isolate environment variables such as MeasuredVariants, TrackerType and DOTNET_*.
    & pwsh -NoProfile -File $File @Arguments
    if($LASTEXITCODE){throw "Failed $File $Arguments"}
}
foreach($stage in $Stages){
    switch($stage){
        Build {& "$shared/Run.ps1" $out -Lab $PSScriptRoot -Stages build}
        Check {& "$shared/Run.ps1" $out -Lab $PSScriptRoot -Stages check}
        Solo {Invoke-Step "$PSScriptRoot/Solo.ps1" @($out,'-Jobs',$Jobs)}
        Memory {
            Invoke-Step "$shared/Observe.ps1" @($out,'memory','-Lab',$PSScriptRoot)
            Invoke-Step "$PSScriptRoot/Cost/Run.ps1" @($out)
        }
        Trace {Invoke-Step "$shared/Observe.ps1" @($out,'trace','-Lab',$PSScriptRoot,'-Jobs',$Jobs)}
        Timing {& "$shared/Run.ps1" $out -Lab $PSScriptRoot -Stages pairs,writers,bench}
        Confirm {Invoke-Step "$PSScriptRoot/Confirm.ps1" @($out)}
        Report {
            Invoke-Step "$shared/Finish.ps1" @($out,'-Lab',$PSScriptRoot,'-Transitions')
            & "$PSScriptRoot/Verify.ps1"
        }
    }
}
