#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory,[string[]]$Framework=@('net11.0','net10.0','net9.0','net8.0'),
    [string[]]$GCMode=@('workstation','server'),[switch]$Offline)
$ErrorActionPreference='Stop'
foreach($tfm in $Framework){
    foreach($mode in $GCMode){
        & "$PSScriptRoot/../Validation/Publish.ps1" $OutputDirectory -Framework $tfm -Lab -Server:($mode -eq 'server') -Offline:$Offline -ProjectRoot $PSScriptRoot
        $dir="$OutputDirectory/$tfm/$mode/native"
        $map="$PSScriptRoot/Native/obj/Release/$tfm/win-x64/native/Native.map.xml"
        Copy-Item $map "$dir/Native.map.xml"
    }
}
