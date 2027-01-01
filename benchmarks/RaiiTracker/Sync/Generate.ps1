#requires -Version 7.2
param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
$src="$PSScriptRoot/../../../src/TedToolkit.Raii"
function Replace-UniqueText([string]$Text,[string]$Find,[string]$Replacement) {
    if($Text.IndexOf($Find,[StringComparison]::Ordinal) -lt 0 -or
        $Text.IndexOf($Find,[StringComparison]::Ordinal) -ne $Text.LastIndexOf($Find,[StringComparison]::Ordinal)){
        throw "Review the synchronization prototype against the current source. Expected one occurrence of $Find"
    }
    return $Text.Replace($Find,$Replacement)
}
function Replace-Section([string]$Text,[string]$Begin,[string]$End,[string]$Replacement) {
    $a=$Text.IndexOf($Begin,[StringComparison]::Ordinal)
    $b=$Text.IndexOf($End,[StringComparison]::Ordinal)
    if($a -lt 0 -or $b -le $a){throw "Unexpected tracker layout at $Begin"}
    return $Text.Substring(0,$a)+$Replacement+$Text.Substring($b)
}
New-Item -Type Directory -Force $Destination | Out-Null
foreach($file in Get-ChildItem "$src/*.cs"){
    $text=(Get-Content -LiteralPath $file.FullName -Raw -Encoding utf8).Replace("`r`n","`n")
    if($file.Name -eq 'RaiiTracker.cs'){
        $text=& "$PSScriptRoot/../Batch/Read-Baseline.ps1"
        $text=Replace-UniqueText $text 'public sealed class RaiiTracker' 'public sealed partial class RaiiTracker'
        $text=Replace-Section $text "        int count;`n        lock (_entries)" '        List<Exception>? exceptions' "        var count = SnapshotCount();`n`n"
        $text=Replace-Section $text '    private bool TryTrackCore(' "    /// <summary>`n    /// Owns one weak handle" ''
        # Route range calls through the experimental gate too. Historical sync timings use single calls.
        $text=Replace-UniqueText $text '!TryTrackLocked(guard)' '!TryTrackCore(guard)'
        $start="        [MethodImpl(MethodImplOptions.AggressiveInlining)]`n        public void Add("
        $text=Replace-UniqueText $text $start ("        public bool IsWarm(int index) =>`n            (uint)index < (uint)_handles.Length && _handles[index].IsAllocated;`n`n"+$start)
    }
    foreach($name in 'RaiiGuard','AsyncRaiiGuard'){
        if($file.Name -eq "$name.cs"){
            $head="internal sealed class DeferredGuard<TState> : $name"
            $text=Replace-UniqueText $text $head "$head, ITrackerLeaf"
        }elseif($file.Name -eq "$name{T}.cs"){
            $head="public sealed class $name<T> : $name, IRaiiGuard<T>"
            $text=Replace-UniqueText $text $head "$head, ITrackerLeaf"
        }
    }
    $text | Set-Content -LiteralPath "$Destination/$($file.Name)" -Encoding utf8 -NoNewline
}
