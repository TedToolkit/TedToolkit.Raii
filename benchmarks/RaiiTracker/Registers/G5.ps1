# Recreate 4e479ee using the two edits to the frozen C4 loop.
$source=(Get-Content "$PSScriptRoot/../CompactRange/C4.cs.txt" -Raw).ReplaceLineEndings("$lf")
$range=Segment $source '    private bool GenericRange(' '    [MethodImpl(MethodImplOptions.NoInlining)]'
$next=Swap $range 'i < chunk.Length; i++)' 'i < chunk.Length; i++, processedCount++)'
$next=Swap $next ("$lf$lf"+'                    processedCount++;') ''
Swap $source $range $next
