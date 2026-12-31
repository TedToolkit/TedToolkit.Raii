#requires -Version 7.2
param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
& "$PSScriptRoot/../../AdmissionCost/Variants/Generate.ps1" $Destination
. "$PSScriptRoot/../Policies.ps1"
$directory=(New-Item -Type Directory -Force "$Destination/ReleaseCheck").FullName
foreach($id in $policies){
    if($id -in 'B','C'){continue}
    if($id -eq 'Package'){
        # Compare the actual shipping source with the original B32 in one host.
        $source=Get-Content "$PSScriptRoot/../../../../src/TedToolkit.Raii/RaiiTracker.cs" -Raw
        [IO.File]::WriteAllText("$directory/Package.g.cs","#nullable enable`n"+$source.Replace('RaiiTracker','PackageTracker'))
    }else{
        Copy-Item "$Destination/AdmissionCost/$id.g.cs" $directory -Force
    }
}
