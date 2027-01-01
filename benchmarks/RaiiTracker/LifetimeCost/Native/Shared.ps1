function Write-Body($key,$body){
    [IO.File]::WriteAllText("$dir/$key.g.cs","#nullable enable$lf"+$body.ReplaceLineEndings("$lf").Replace('RaiiTracker',$key+'Tracker'))
}
function Swap([string]$s,[string]$a,[string]$b){
    $a=$a.ReplaceLineEndings("$lf")
    if(!$s.Contains($a) -or $s.IndexOf($a) -ne $s.LastIndexOf($a)){throw "Ambiguous or missing anchor $a"}
    $s.Replace($a,$b.ReplaceLineEndings("$lf"))
}
function Segment([string]$s,$a,$b){
    $i=$s.IndexOf($a)
    $j=$s.IndexOf($b,$i)
    if($i -lt 0 -or $j -le $i){throw "Check $a .. $b"}
    $s.Substring($i,$j-$i)
}
function Write-Dispatch {
param([switch]$Single)
$writers=Read-Body '../../Admission/Native/Writers.cs'
$all=$ids
if(!$Single){
    $writers=Swap $writers 'var ids=Cases.Ids;' 'var ids=new[]{Policy.Before,Policy.Package};'
    $all=$ids+'Development'
}
Write-Body Writers $writers
$owners=foreach($key in $ids){"        Policy.$key => new " + $key + "Tracker(enabled),"}
$adds=foreach($key in $all){
    "        new(""$key"", static () => new "+$key+"Tracker(), static (owner, guards, start, end) => { var t = ("+$key+"Tracker)owner; for(int i=start;i<end;i++) t.Track(guards[i]); }),"
}
$entries=foreach($key in $ids){
    $type=$key+'Tracker'
    "        (Policy.$key, Api.Track) => static (owner, items) => { (($type)owner).TrackRange(items); return 32; },"
    "        (Policy.$key, Api.Discard) => static (owner, items) => (($type)owner).TryTrackRange(items, out _) ? 32 : -1,"
    "        (Policy.$key, Api.Count) => static (owner, items) => (($type)owner).TryTrackRange(items, out int n) ? n : -1,"
    "        (Policy.$key, Api.Partial) => static (owner, items) => (($type)owner).TryTrackRange(items, out int n) ? -1 : n,"
}
@"
using TedToolkit.Raii;
internal enum Policy { C, $($ids -join ', ') }
internal static class Calls
{
    internal static AsyncRaiiGuard Owner(Policy policy, bool enabled) => policy switch
    {
$($owners -join $lf)
        _ => throw new ArgumentException()
    };
    internal static readonly Subject[] All = [
$($adds -join $lf)
    ];
}
internal static class Dispatch
{
    internal static Entry Select(Policy policy, Api api) => (policy, api) switch
    {
$($entries -join $lf)
        _ => throw new ArgumentException()
    };
}
"@ | Set-Content "$dir/Calls.g.cs"

}
