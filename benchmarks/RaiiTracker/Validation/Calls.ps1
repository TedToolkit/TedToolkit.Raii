#requires -Version 7.2
param([Parameter(Mandatory)][string]$FilePath,[string[]]$Names)
$ErrorActionPreference='Stop'
if(!$Names){$names='B','C','D4','E1','E21','E22','E23','E3','E5','E6'}
$code=[Collections.Generic.List[string]]::new()
$code.Add('using TedToolkit.Raii;
using System.Runtime.CompilerServices;
public enum Policy { '+($names -join ', ')+' }
internal static class Calls
{
    internal static AsyncRaiiGuard Owner(Policy p, bool enabled) => p switch
    {')
foreach($key in $names){
    $type=if($key -in 'B','C'){'RaiiTracker'}else{"${key}Tracker"}
    $code.Add("        Policy.$key => new $type(enabled),")
}
$code.Add('        _ => throw new ArgumentOutOfRangeException()
    };

    internal static bool Try(AsyncRaiiGuard owner, ReadOnlySpan<IRaiiGuard> input, out int n) => owner switch
    {')
foreach($key in $names){
    if($key -eq 'C'){continue}
    $type=if($key -eq 'B'){'RaiiTracker'}else{"${key}Tracker"}
    $code.Add("        $type t => t.TryTrackRange(input, out n),")
}
$code.Add('        _ => throw new ArgumentOutOfRangeException()
    };

    internal static Register Select(Policy p, string shape, int n) => (p,shape,n) switch
    {')
$methods=[Collections.Generic.List[string]]::new()
foreach($key in $names){
    $type=if($key -in 'B','C'){'RaiiTracker'}else{"${key}Tracker"}
    $method=if($key -eq 'C'){'TrackEntries'}else{'TrackRange'}
    foreach($shape in 'Sync','Async','Mixed','Array'){
        $sizes=if($shape -eq 'Array'){0}else{1,2,3,4,8,16,32}
        foreach($n in $sizes){
            $name="${key}_$shape$n"
            $code.Add("        (Policy.$key, `"$shape`", $n) => $name,")
            $list=if(!$n){if($key -eq 'C'){'x.Typed'}else{'x.Items'}}else{
                (0..($n-1)|ForEach-Object {if($shape -eq 'Sync' -or ($shape -eq 'Mixed' -and $_%2 -eq 0)){"x.S[$_]"}else{"x.A[$_]"}}) -join ', '
            }
            $methods.Add("    [MethodImpl(MethodImplOptions.NoInlining)]`n    internal static void $name(AsyncRaiiGuard owner, Data x) => (($type)owner).$method($list);")
        }
    }
}
$code.Add('        _ => throw new ArgumentOutOfRangeException()
    };')
$code.AddRange($methods)
$code.Add('}')
$code | Set-Content $FilePath
