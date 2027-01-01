#requires -Version 7.2
param([Parameter(Mandatory)][string]$FilePath,[string]$Lab=$PSScriptRoot)
. "$Lab/Policies.ps1"
& "$PSScriptRoot/../Validation/Calls.ps1" -FilePath $FilePath -Names $policies
$methods=[Collections.Generic.List[string]]::new()
$arms=foreach($key in $policies|Where-Object {$_ -ne 'C'}){
    $type=if($key -eq 'B'){'RaiiTracker'}else{"${key}Tracker"}
    foreach($api in 'Track','Discard','Count','Partial'){
        $call=switch($api){
            Track {'t.TrackRange(data); return 32;'}
            Discard {'return t.TryTrackRange(data,out _) ? 32 : -1;'}
            Count {'return t.TryTrackRange(data,out int count) ? count : -1;'}
            Partial {'return t.TryTrackRange(data,out int count) ? -1 : count;'}
        }
        $methods.Add("    [MethodImpl(MethodImplOptions.NoInlining)]`n    private static int ${key}_$api(AsyncRaiiGuard owner, IRaiiGuard[] data){ var t=($type)owner; $call }")
        "        (Policy.$key, Api.$api) => ${key}_$api,"
    }
}
@"
internal static class Dispatch
{
    internal static Entry Select(Policy policy,Api api)=>(policy,api) switch
    {
$($arms -join "`n")
        _=>throw new ArgumentException()
    };
$($methods -join "`n")
}
"@ | Add-Content $FilePath
