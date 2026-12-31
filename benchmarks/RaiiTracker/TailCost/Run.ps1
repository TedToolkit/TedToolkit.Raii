#requires -Version 7.2
param([Parameter(Mandatory)][string]$Root,
      [ValidateSet('Screen','Gated','Shipping')][string]$Study='Shipping',
      [int]$Jobs=5,[switch]$ReportOnly)
$ErrorActionPreference='Stop'
$shared="$PSScriptRoot/../Specialization"
$screen=$Study -eq 'Screen'
$gated=$Study -eq 'Gated'
$lab=if($screen){$PSScriptRoot}else{"$PSScriptRoot/../TailCheck"}
$reports=if($gated){"$lab/Gated"}else{$lab}
$previous=$env:RAII_GATED_CONTROL
try {
    $env:RAII_GATED_CONTROL=if($gated){'1'}else{'0'}
    if(!$ReportOnly){
        if(Test-Path "$Root/net11.0.hash"){throw 'Use a fresh output directory for each study.'}
        & "$shared/Run.ps1" $Root -Lab $lab -Jobs $Jobs -Stages Build,Check,Solo,Trace,Memory
        & "$shared/Run.ps1" $Root -Lab $reports -Stages Cache
        & "$shared/Run.ps1" $Root -Lab $lab -Stages Timing
        if(!$screen){
            & "$shared/Recheck.ps1" $Root
            & "$shared/Recheck.ps1" $Root -Server
        }
        & "$shared/Run.ps1" $Root -Lab $lab -Stages Grid
    }else{
        & "$shared/Cache.ps1" $Root -Lab $reports -FromTrace
    }
    & "$shared/Run.ps1" $Root -Lab $reports -Stages Report
    if(!$screen){
        . "$lab/Policies.ps1"
        $expected='--policies='+ (($policies | Where-Object {$_ -ne 'C'}) -join ',')
        dotnet "$shared/Analysis/bin/Release/net11.0/Analysis.dll" $Root "$reports/Results" $expected recheck --server
        if($LASTEXITCODE){throw 'Server repeats'}
    }
    & "$PSScriptRoot/../AdmissionCost/Diversity.ps1" -Lab $reports
    dotnet build "$PSScriptRoot/Analysis" -c Release --source (Resolve-Path $Root).Path -p:NuGetAudit=false
    if($LASTEXITCODE){throw 'Paired analysis build'}
    dotnet "$PSScriptRoot/Analysis/bin/Release/net11.0/Analysis.dll" $Root "$reports/Results"
    if($LASTEXITCODE){throw 'Paired comparison'}
    if($Study -eq 'Shipping' -and !$ReportOnly){
        & "$PSScriptRoot/../ReleaseCheck/CacheTrials.ps1" $Root -Lab $reports -Control Duo
    }
    & "$shared/Test-Report.ps1" -Lab $reports
} finally {
    $env:RAII_GATED_CONTROL=$previous
}
