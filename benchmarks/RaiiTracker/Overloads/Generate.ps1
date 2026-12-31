#requires -Version 7.2
# Emit real call expressions. A runtime loop over a span would bypass params construction.
param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
New-Item -Type Directory -Force $Destination | Out-Null
$types=[ordered]@{Single='RaiiTracker';B='RaiiTracker';C='RaiiTracker';D3='D3Tracker';D4='D4Tracker'}
$body= [Collections.Generic.List[string]]::new()
$methods= [Collections.Generic.List[string]]::new()
$body.Add(@"
#nullable enable
using TedToolkit.Raii;
using System.Runtime.CompilerServices;

internal static class Direct
{
    internal static Register Select(Shape shape, int n, Choice choice) => (shape,n,choice) switch
    {
"@)
foreach($shape in 'Sync','Async','Mixed','Array','Span','Collection','Interface','Try'){
    $sizes=if($shape -in 'Sync','Async','Mixed'){1,2,3,4,8,16,32}else{4,32}
    foreach($n in $sizes){
        $items=foreach($i in 0..($n-1)){
            if($shape -eq 'Interface'){"x.Guards[$i]"}
            elseif($shape -eq 'Async' -or ($shape -ne 'Sync' -and $i%2)){"x.Async[$i]"}
            else{"x.Sync[$i]"}
        }
        $list=$items -join ', '
        foreach($key in $types.Keys){
            if($shape -in 'Array','Span','Collection','Interface','Try' -and $key -in 'Single','C'){continue}
            if($shape -eq 'Interface' -and $key -eq 'D3'){continue}
            $name="$shape${n}_$key"
            $body.Add("        (Shape.$shape, $n, Choice.$key) => $name,")
            $call=if($key -eq 'Single'){($items | ForEach-Object {"t.Track($_);"}) -join "`n        "}
            elseif($key -eq 'C'){"t.TrackEntries($list);"}
            elseif($shape -eq 'Array'){'t.TrackRange(x.Guards);'}
            elseif($shape -eq 'Span'){'t.TrackRange((ReadOnlySpan<IRaiiGuard>)x.Guards);'}
            elseif($shape -eq 'Collection'){"t.TrackRange([$list]);"}
            elseif($shape -eq 'Try'){
                $expr=if($key -eq 'B'){"t.TryTrackRange([$list], out int done)"}else{"t.TryTrackRange(out int done, $list)"}
                "if (!$expr || done != $n) throw new InvalidOperationException();"
            }
            else{"t.TrackRange($list);"}
            $methods.Add(@"
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void $name(AsyncRaiiGuard tracker, Children x)
    {
        var t = ($($types[$key]))tracker;
        $call
    }
"@)
        }
    }
}
$body.Add('        _ => throw new ArgumentOutOfRangeException()')
$body.Add('    };')
$body.AddRange($methods)
$body.Add('}')
$body | Set-Content "$Destination/Direct.g.cs"
