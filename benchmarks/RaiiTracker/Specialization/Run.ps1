#requires -Version 7.2
param([Parameter(Mandatory)][string]$Root,
    [ValidateSet('Build','Check','Solo','Trace','Cache','Memory','Grid','Timing','Recheck','Report')]
    [string[]]$Stages=@('Build','Check','Solo','Trace','Cache','Memory','Grid','Timing','Recheck','Report'),
    [int]$Jobs=6,[switch]$Resume,[string]$Lab=$PSScriptRoot)
$ErrorActionPreference='Stop'
if(!$IsWindows -or [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne 'X64' -or
   !(dotnet --list-runtimes | Select-String '^Microsoft.NETCore.App 11\.0\.1 ')){
    throw 'The shared diagnostic host targets Windows x64 .NET 11.0.1.'
}
$out=(New-Item -Type Directory -Force $Root).FullName
$shared="$PSScriptRoot/../Admission"
function Invoke-Isolated([string]$File,[string[]]$Arguments){
    & pwsh -NoProfile -File $File @Arguments
    if($LASTEXITCODE){throw "Failed $File $Arguments"}
}
$Lab=(Resolve-Path $Lab).Path
. "$Lab/Policies.ps1"
$expected='--policies='+ (($policies | Where-Object {$_ -ne 'C'}) -join ',')
foreach($stage in $Stages){
    switch($stage){
        Build {& "$shared/Run.ps1" $out -Lab $Lab -Stages build}
        Check {& "$shared/Run.ps1" $out -Lab $Lab -Stages check}
        Solo {Invoke-Isolated "$PSScriptRoot/Solo.ps1" @($out,'-Jobs',$Jobs,'-Lab',$Lab)}
        Trace {Invoke-Isolated "$PSScriptRoot/TraceAll.ps1" @($out,'-Jobs',$Jobs,'-Lab',$Lab)}
        Cache {Invoke-Isolated "$PSScriptRoot/Cache.ps1" @($out,'-Lab',$Lab)}
        Memory {Invoke-Isolated "$shared/Observe.ps1" @($out,'memory','-Lab',$Lab)}
        Grid {& "$PSScriptRoot/Grid.ps1" $out -Resume:$Resume}
        Timing {& "$shared/Run.ps1" $out -Lab $Lab -Stages pairs,writers,bench -Resume:$Resume}
        Recheck {& "$PSScriptRoot/Recheck.ps1" $out -Resume:$Resume}
        Report {
            dotnet build "$PSScriptRoot/Analysis" -c Release --source $out -p:NuGetAudit=false
            if($LASTEXITCODE){throw 'Analyzer build'}
            dotnet "$PSScriptRoot/Analysis/bin/Release/net11.0/Analysis.dll" $out "$Lab/Results" $expected
            if($LASTEXITCODE){throw 'Invalid matrix'}
            if(Test-Path "$out/recheck/2/pairs.ok"){
                dotnet "$PSScriptRoot/Analysis/bin/Release/net11.0/Analysis.dll" $out "$Lab/Results" $expected recheck
                if($LASTEXITCODE){throw 'Invalid recheck'}
            }
            & "$PSScriptRoot/Sites.ps1" $out -Lab $Lab
            & "$PSScriptRoot/Rank.ps1" -Lab $Lab
        }
    }
}
