#requires -Version 7.2
param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force $Destination | Out-Null
$src = (Get-Content "$PSScriptRoot/../../../src/TedToolkit.Raii/RaiiTracker.cs" -Raw).Replace("`r`n","`n")
# Keep the public API intact. Open the private chunk parameter only in this executable.
$src = $src.Replace('public sealed class RaiiTracker','public sealed partial class RaiiTracker')
$src = $src.Replace('private bool TryTrackRangeCore','internal bool TryTrackRangeCore')
"#nullable enable`n$src" | Set-Content "$Destination/Tracker.g.cs"
$old = Get-Content "$PSScriptRoot/Before.cs" -Raw
("#nullable enable`n" + $old.Replace('RaiiTracker','PreviousTracker')) | Set-Content "$Destination/Before.g.cs"
