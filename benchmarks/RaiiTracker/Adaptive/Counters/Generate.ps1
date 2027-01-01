#requires -Version 7.2
param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
& "$PSScriptRoot/../Variants/Generate.ps1" -Destination $Destination
. "$PSScriptRoot/../Policies.ps1"
$out=(New-Item -ItemType Directory -Force "$Destination/count").FullName
foreach($f in 'RaiiGuard','AsyncRaiiGuard','Entry'){Copy-Item "$Destination/$f.g.cs" $out -Force}
$cases=foreach($id in ($policies|Where-Object {$_ -ne 'C'})){
    $sub=if($id -match '^[QRST]'){'Adaptive/'}else{''}
    $type=if($id -eq 'B'){'RaiiTracker'}else{$id+'Tracker'}
    $text=Get-Content "$Destination/$sub$id.g.cs" -Raw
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
