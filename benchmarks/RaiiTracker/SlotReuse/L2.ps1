# The only production change from G5 to 571efad was GenericRange.
$g5=& "$PSScriptRoot/../Registers/G5.ps1"
$loop=Segment $g5 '    private bool GenericRange(' '    [MethodImpl(MethodImplOptions.NoInlining)]'
$replacement=(Get-Content "$PSScriptRoot/L2.cs.txt" -Raw).TrimEnd()
Swap $g5 $loop ($replacement+$lf+$lf)
