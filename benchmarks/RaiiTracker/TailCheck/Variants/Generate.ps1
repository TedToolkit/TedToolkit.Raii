#requires -Version 7.2
param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
& "$PSScriptRoot/../../TailCost/Variants/Generate.ps1" $Destination
$dir=(New-Item -Type Directory -Force "$Destination/TailCheck").FullName
foreach($id in 'Duo','X3','X8'){
    Copy-Item "$Destination/TailCost/$id.g.cs" $dir -Force
}
function Read-Variant([string]$Id){
    (Get-Content "$Destination/TailCost/$Id.g.cs" -Raw).Replace("`r`n","`n").Replace($Id+'Tracker','Y1Tracker')
}
# A1 + B1 + D2 keeps validation of the conflicting item in the prefix.
$gate=Read-Variant B1
$reuse=Read-Variant D2
$boundary='    private void AppendLiveLocked('
$head=$gate.IndexOf($boundary)
$tail=$reuse.IndexOf($boundary)
if($head -lt 0 -or $tail -lt 0){throw 'Missing append boundary'}
$y1=($gate.Substring(0,$head)+$reuse.Substring($tail)).Replace('index == guards.Length','(uint)index >= (uint)guards.Length')
$y1=$y1.Replace('if (_count < _compactionThreshold &&','if (RuntimeFeature.IsDynamicCodeSupported && _count < _compactionThreshold &&')
[IO.File]::WriteAllText("$dir/Y1.g.cs",$y1)
$source=Get-Content "$PSScriptRoot/../../../../src/TedToolkit.Raii/RaiiTracker.cs" -Raw
if($env:RAII_GATED_CONTROL -eq '1'){
    # Reproduce the discarded AOT gate without keeping another tracker copy.
    $gate=Get-Content "$PSScriptRoot/Gated.cs.txt" -Raw
    $i=$source.IndexOf('    private void AppendLiveLocked(')
    $j=$source.IndexOf('        public IRaiiGuard? GetTarget(')
    if($i -lt 0 -or $j -le $i){throw 'Gated baseline drift'}
    $source=$source.Substring(0,$i)+$gate.TrimEnd()+"`n`n"+$source.Substring($j)
}
[IO.File]::WriteAllText("$dir/Package.g.cs","#nullable enable`n"+$source.Replace('RaiiTracker','PackageTracker'))
