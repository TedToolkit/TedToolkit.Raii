#requires -Version 7.2
param([Parameter(Mandatory)][string]$Root,
      [ValidateSet('Lazy','Cold','Shipping')][string]$Study='Shipping',
      [int]$Jobs=6,[switch]$ReportOnly)
$ErrorActionPreference='Stop'
$shared="$PSScriptRoot/../Specialization"
$analysis="$PSScriptRoot/../TailCost/Analysis"
$shipping=$Study -eq 'Shipping'
$results=if($shipping){"$PSScriptRoot/Results"}else{"$PSScriptRoot/$Study/Results"}
$previous=$env:RAII_RECOVERY_STUDY
try {
    $env:RAII_RECOVERY_STUDY=$Study
    if(!$ReportOnly){
        if(Test-Path "$Root/net11.0.hash"){throw 'Choose a fresh output directory.'}
        New-Item -ItemType Directory -Force $Root | Out-Null
        $Study | Set-Content "$Root/recovery-study.txt"
        & "$PSScriptRoot/../Admission/Run.ps1" $Root -Lab $PSScriptRoot -Stages build,check,cycle,writers,pairs,bench
        if($shipping){
            & "$shared/Run.ps1" $Root -Lab $PSScriptRoot -Jobs $Jobs -Stages Solo,Memory,Cache,Trace
            & "$PSScriptRoot/../Validation/Publish.ps1" "$Root/smoke" -Offline -Framework net11.0
            & "$shared/Run.ps1" $Root -Lab $PSScriptRoot -Stages Recheck,Grid
            & "$shared/Recheck.ps1" $Root -Server
        }
    }elseif((Get-Content "$Root/recovery-study.txt" -Raw).Trim() -ne $Study){
        throw 'Study does not match this output directory.'
    }
    if($shipping){
        if($ReportOnly){ & "$shared/Cache.ps1" $Root -Lab $PSScriptRoot -FromTrace }
        & "$shared/Run.ps1" $Root -Lab $PSScriptRoot -Stages Report
        . "$PSScriptRoot/Policies.ps1"
        $expected='--policies='+ (($policies | Where-Object {$_ -ne 'C'}) -join ',')
        dotnet "$shared/Analysis/bin/Release/net11.0/Analysis.dll" $Root $results $expected recheck --server
        if($LASTEXITCODE){throw 'Server repeats'}
        & "$PSScriptRoot/../AdmissionCost/Diversity.ps1" -Lab $PSScriptRoot
        if(!$ReportOnly){ & "$PSScriptRoot/../ReleaseCheck/CacheTrials.ps1" $Root -Lab $PSScriptRoot -Control Prior }
        & "$shared/Test-Report.ps1" -Lab $PSScriptRoot
    }
    dotnet build $analysis -c Release --source (Resolve-Path $Root).Path -p:NuGetAudit=false
    if($LASTEXITCODE){throw 'Analysis build'}
    dotnet "$analysis/bin/Release/net11.0/Analysis.dll" $Root $results
    if($LASTEXITCODE){throw 'Paired analysis'}
    & "$PSScriptRoot/Summarize.ps1" $results
} finally {
    $env:RAII_RECOVERY_STUDY=$previous
}
