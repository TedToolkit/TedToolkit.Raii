#requires -Version 7.2
# Reuse the live tracker outside the historical B32 registration implementation.
# The earlier source generators exercise a variable chunk size and rewrite this block.
$ErrorActionPreference='Stop'
$tracker=(Get-Content "$PSScriptRoot/../../../src/TedToolkit.Raii/RaiiTracker.cs" -Raw).Replace("`r`n","`n")
$range=(Get-Content "$PSScriptRoot/RangeBaseline.cs.txt" -Raw).Replace("`r`n","`n")
$start=$tracker.IndexOf('    public bool TryTrackRange(', [StringComparison]::Ordinal)
$end=$tracker.IndexOf("    /// <summary>`n    /// Owns one weak handle",[StringComparison]::Ordinal)
if($start -lt 0 -or $end -le $start){throw 'Review B32 source boundaries'}
$tracker.Substring(0,$start)+$range.TrimEnd()+"`n`n"+$tracker.Substring($end)
