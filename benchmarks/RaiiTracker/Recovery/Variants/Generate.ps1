#requires -Version 7.2
param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
& "$PSScriptRoot/../../Validation/Variants/Generate.ps1" $Destination
$dir=(New-Item -Type Directory -Force "$Destination/Recovery").FullName
function Write-Tracker([string]$id,[string]$source){
    $text="#nullable enable`n"+$source.ReplaceLineEndings("`n").Replace('RaiiTracker',$id+'Tracker')
    [IO.File]::WriteAllText("$dir/$id.g.cs",$text)
}
Write-Tracker Duo (Get-Content "$PSScriptRoot/../../ReleaseCheck/Variants/Duo.cs.txt" -Raw)
Write-Tracker Prior (Get-Content "$PSScriptRoot/PR21.cs.txt" -Raw)
Write-Tracker Development (Get-Content "$PSScriptRoot/Development.cs.txt" -Raw)
# Freeze 3dcff69 so Cold and Shipping keep their original append signatures.
$package=(Get-Content "$PSScriptRoot/../../LifetimeCost/Native/Before.cs.txt" -Raw).ReplaceLineEndings("`n")
$lazy=(Get-Content "$PSScriptRoot/Lazy.cs.txt" -Raw).ReplaceLineEndings("`n")
if ($env:RAII_RECOVERY_STUDY -eq 'Lazy') {
    $package=$lazy
} elseif ($env:RAII_RECOVERY_STUDY -eq 'Cold') {
    $from=$package.IndexOf('        if ((uint)index >= (uint)_compactionThreshold)')
    $to=$package.IndexOf("    [MethodImpl(MethodImplOptions.NoInlining)]`n    private bool CompactLocked()", $from)
    $old=(Get-Content "$PSScriptRoot/Cold.cs.txt" -Raw).ReplaceLineEndings("`n")
    $package=$package.Substring(0,$from)+$old.TrimEnd()+"`n`n"+$package.Substring($to)
    $package=$package.Replace("NoInlining)]`n        public void Add(", "AggressiveInlining)]`n        public void Add(")
}
Write-Tracker Package $package
$package=$lazy
# Isolate the cost of deferring allocation without changing storage or retry logic.
$i=$package.IndexOf('    private GuardEntries GetEntries()')
$j=$package.IndexOf('    private bool TryTrackCore(')
if($i -lt 0 -or $j -le $i){throw 'Review lazy publication'}
$eager=$package.Remove($i,$j-$i).Replace('private GuardEntries? _entries;', 'private readonly GuardEntries _entries = new();')
$eager=$eager.Replace('lock (GetEntries())','lock (_entries)').Replace('_entries!', '_entries')
$i=$eager.IndexOf('        if (Volatile.Read(ref _entries) is null)')
$j=$eager.IndexOf('        int count;',$i)
Write-Tracker Eager ($eager.Remove($i,$j-$i))
# Split only first allocation from inlined retargeting.
$start=$package.IndexOf('            else', $package.IndexOf('if (handles[index].IsAllocated)'))
$end=$package.IndexOf('        [MethodImpl', $start)
$allocation=$package.Substring($start,$end-$start)
$split=$package.Replace($allocation,@'
            else
            {
                AllocateCold(index, guard);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void AllocateCold(int index, IRaiiGuard guard)
        {
#if NET10_0_OR_GREATER
            _handles[index] = new(guard, trackResurrection: false);
#else
            _handles[index] = GCHandle.Alloc(guard, GCHandleType.Weak);
#endif
        }

'@ + "`n")
Write-Tracker Split $split
