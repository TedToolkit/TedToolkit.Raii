#requires -Version 7.2
param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
& "$PSScriptRoot/../../Variants/Generate.ps1" -Destination $Destination
$dir=(New-Item -ItemType Directory -Force "$Destination/Control").FullName
foreach($id in 'X1','Y7','U1','U2','Walk'){
    Copy-Item "$Destination/Routing/$id.g.cs" $dir -Force
    if($id -in 'X1','Y7'){continue}
    $text=Get-Content "$dir/$id.g.cs" -Raw
    # Keep the same casts and walk. The host validates its runtime before
    # the sweep, not during registration. No static variable is introduced.
    $text=$text -creplace '(U[12])Tracker','$1RTracker'
    if($id -ne 'U2'){
        $new=$text -replace '\s*\|\|\s*Environment.Version.Major is < 8 or > 11',''
        if($new -eq $text){throw "No version test in $id"}
        $text=$new
    }
    $text|Set-Content "$dir/${id}R.g.cs"
}
