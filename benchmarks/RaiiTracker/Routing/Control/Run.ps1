#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory,[switch]$Offline,[switch]$Resume)
$ErrorActionPreference='Stop'
if(!$IsWindows -or [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne 'X64'){throw 'Windows x64 only'}
$out=(New-Item -Type Directory -Force "$OutputDirectory/control").FullName
$common="$PSScriptRoot/../.."
if(!$Resume -or !(Test-Path "$out/net11.0.hash")){
    & "$common/Inlining/Run.ps1" $out -Stage Build -ProjectRoot $PSScriptRoot -Offline:$Offline
}
& "$common/Inlining/Run.ps1" $out -Stage Check -ProjectRoot $PSScriptRoot
foreach($tfm in 'net11.0','net10.0','net9.0','net8.0'){
    foreach($gc in 'workstation','server'){
        $dir="$out/$tfm/$gc/native"
        if($Resume -and (Test-Path "$dir/Native.map.xml")){continue}
        & "$common/Validation/Publish.ps1" $out -Framework $tfm -Lab -BuildOnly -Server:($gc -eq 'server') -Offline:$Offline -ProjectRoot $PSScriptRoot
        Copy-Item "$PSScriptRoot/Native/obj/Release/$tfm/win-x64/native/Native.map.xml" "$dir/Native.map.xml"
    }
}
& "$common/Inlining/Matrix.ps1" $out -Stage Check -Modes native -CPU 10,12
& "$common/Inlining/Matrix.ps1" $out -Stage Pairs -CPU 10,12,14,18,20,22
& "$common/Inlining/Matrix.ps1" $out -Stage Pairs -CPU 22,20,18,14,12,10 -Reverse
