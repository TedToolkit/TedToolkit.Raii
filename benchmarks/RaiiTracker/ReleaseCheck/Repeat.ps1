#requires -Version 7.2
param([Parameter(Mandatory)][string]$Root,[switch]$Resume)
$ErrorActionPreference='Stop'
. "$PSScriptRoot/Policies.ps1"
$shared="$PSScriptRoot/../Specialization"
$expected='--policies='+ (($policies | Where-Object {$_ -ne 'C'}) -join ',')
& "$shared/Recheck.ps1" $Root -Server -Resume:$Resume
dotnet "$shared/Analysis/bin/Release/net11.0/Analysis.dll" $Root "$PSScriptRoot/Results" $expected recheck --server
if($LASTEXITCODE){throw 'Invalid Server recheck'}
& "$PSScriptRoot/../AdmissionCost/Diversity.ps1" -Lab $PSScriptRoot
