#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory,[int]$Width=4,[switch]$Offline,[switch]$Resume)
$ErrorActionPreference='Stop'
. "$PSScriptRoot/../Policies.ps1"
$out=(Resolve-Path $OutputDirectory).Path
$lab=$PSScriptRoot
# Independent build processes, one object directory and one static alias per image.
$policies | Where-Object {$_ -ne 'C'} | ForEach-Object -Parallel {
    $ErrorActionPreference='Stop'
    [array]$flags=@()
    if($using:Resume){$flags+='-Resume'}
    if($using:Offline){$flags+='-Offline'}
    & pwsh -NoProfile -File "$using:lab/Build.ps1" $using:out -Ids $_ @flags
    if($LASTEXITCODE){throw "Publish $_"}
} -ThrottleLimit $Width
foreach($id in ($policies | Where-Object {$_ -ne 'C'})){
    foreach($gc in 'workstation','server'){
        if(!(Test-Path "$out/solo/$id/net11.0/$gc/native/Native.map.xml")){throw "Missing map $gc $id"}
    }
}
