#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory,[int]$Runs=5)
& "$PSScriptRoot/../../Shared/Solo/Report.ps1" $OutputDirectory -Lab "$PSScriptRoot/.." -Runs $Runs -MemoryOnly
