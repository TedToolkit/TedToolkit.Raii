# Change only the surrounding executable, before Main. No padding inside tracker methods.
param([string]$Directory,[ValidateRange(1,100)][int]$Steps)
$body=foreach($i in 1..$Steps){"        x = unchecked((x ^ $(1200+$i)) * 16777619);"}
@"
using System.Runtime.CompilerServices;
internal static partial class Program
{
    static Program() { _ = LayoutProbe(Environment.TickCount); }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int LayoutProbe(int x)
    {
$($body -join [Environment]::NewLine)
        return x;
    }
}
"@|Set-Content "$Directory/Layout.g.cs"
