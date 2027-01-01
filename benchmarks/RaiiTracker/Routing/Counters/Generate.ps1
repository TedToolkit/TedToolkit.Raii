#requires -Version 7.2
param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
& "$PSScriptRoot/../Variants/Generate.ps1" -Destination $Destination
. "$PSScriptRoot/../Policies.ps1"
$out=(New-Item -ItemType Directory -Force "$Destination/count").FullName
foreach($f in 'RaiiGuard','AsyncRaiiGuard','Entry'){Copy-Item "$Destination/$f.g.cs" $out -Force}
$cases=foreach($id in ($policies|Where-Object {$_ -ne 'C'})){
    $sub=if($id -eq 'T4'){'Adaptive/'}elseif($id -match '^[UVWXY]'){'Routing/'}else{''}
    $type=if($id -eq 'B'){'RaiiTracker'}else{$id+'Tracker'}
    $text=Get-Content "$Destination/$sub$id.g.cs" -Raw
    $text=$text.Replace('case RaiiGuard s:', 'case var s when Meter.Sync(s):').Replace('case AsyncRaiiGuard a:', 'case var a when Meter.Async(a):')
    $text=$text.Replace('case RaiiGuard:', 'case var s when Meter.Sync(s):').Replace('case AsyncRaiiGuard:', 'case var a when Meter.Async(a):')
    $text=$text.Replace('Matches<RaiiGuard>(guard)','Meter.SyncGeneric(guard)').Replace('Matches<AsyncRaiiGuard>(guard)','Meter.AsyncGeneric(guard)')
    # Use a separate compilation. Preserve the original short circuit order.
    $text=$text.Replace('guard is not RaiiGuard and not AsyncRaiiGuard','!Meter.Sync(guard) && !Meter.Async(guard)')
    $text=$text.Replace('guard is RaiiGuard','Meter.Sync(guard)').Replace('guard is AsyncRaiiGuard','Meter.Async(guard)')
    $text=$text.Replace('RaiiGuard.Plain(guard)','RaiiGuard.Plain(Meter.Plain(guard))').Replace('AsyncRaiiGuard.PlainAsync(guard)','AsyncRaiiGuard.PlainAsync(Meter.Plain(guard))')
    $text=$text.Replace('recent = type == first','recent = Meter.Update(type, first)')
    $text=$text -creplace 'type == (lastSync|lastAsync|first|second)','Meter.Key(type, $1)'
    [IO.File]::WriteAllText("$out/$id.cs",$text)
    "        (""$id"", () => new $type(false), (AsyncRaiiGuard t, IRaiiGuard[] data, out int n) => (($type)t).TryTrackRange(data, out n)),"
}
@"
using TedToolkit.Raii;
internal static class Matrix
{
    internal delegate bool Register(AsyncRaiiGuard owner, IRaiiGuard[] data, out int n);
    internal static readonly (string Name, Func<AsyncRaiiGuard> New, Register Run)[] All =
    [
$($cases -join "`n")
    ];
}
"@ | Set-Content "$out/Matrix.cs"

$walk=Get-Content "$Destination/Routing/Walk.g.cs" -Raw
$walk=$walk.Replace('current == typeof(RaiiGuard)', 'Meter.ParentSync(current) == typeof(RaiiGuard)').Replace('current == typeof(AsyncRaiiGuard)', 'Meter.ParentAsync(current) == typeof(AsyncRaiiGuard)')
$walk=$walk.Replace('guard is RaiiGuard','Meter.Sync(guard)').Replace('guard is AsyncRaiiGuard','Meter.Async(guard)')
$walk|Set-Content "$out/Walk.cs"
