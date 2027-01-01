#requires -Version 7.2
param([Parameter(Mandatory)][string]$FilePath)
. "$PSScriptRoot/Policies.ps1"
& "$PSScriptRoot/../../Validation/Calls.ps1" -FilePath $FilePath -Names $policies

