#requires -Version 7.2
param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
New-Item -Type Directory -Force $Destination | Out-Null
$tracker=Get-Content "$PSScriptRoot/../../../../src/TedToolkit.Raii/RaiiTracker.cs" -Raw
$entry=Get-Content "$PSScriptRoot/../../Batch/Entry.cs" -Raw
$tracker=$tracker.Replace('public sealed class RaiiTracker','public sealed partial class RaiiTracker')
$index=$entry.IndexOf('    internal bool TryTrackEntriesCore(')
if($index -lt 0 -or !$tracker.Contains('TrackRange(params ReadOnlySpan<IRaiiGuard>')){throw 'Review prototype source anchors'}
# Use the measured B and C implementations, including the same 32-slot cache and compaction.
"#nullable enable`n$tracker" | Set-Content "$Destination/B.g.cs"
"#nullable enable`n$entry" | Set-Content "$Destination/Entry.g.cs"
foreach($id in 'D3','D4'){
    $src=$tracker.Replace('RaiiTracker',"${id}Tracker")
    if($id -eq 'D3'){$src=$src.Replace('TrackRange(params ReadOnlySpan<IRaiiGuard>', 'TrackRange(ReadOnlySpan<IRaiiGuard>')}
    $src+="`npublic sealed partial class ${id}Tracker`n{`n"+$entry.Substring($index)
    "#nullable enable`n$src" | Set-Content "$Destination/$id.g.cs"
}
