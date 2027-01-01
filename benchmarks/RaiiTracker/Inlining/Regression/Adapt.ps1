#requires -Version 7.2
param([Parameter(Mandatory)][string]$Destination)
. "$PSScriptRoot/../Policies.ps1"
& "$PSScriptRoot/../../Validation/Regression/Adapt.ps1" -Destination $Destination -Cases ($policies | Where-Object {$_ -notin 'B','C','X04','BX','H34','H52'})
