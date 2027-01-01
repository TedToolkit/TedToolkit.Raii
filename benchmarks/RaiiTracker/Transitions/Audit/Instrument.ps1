param([string]$Destination)
$ErrorActionPreference='Stop'
& "$PSScriptRoot/../Variants/Generate.ps1" $Destination
. "$PSScriptRoot/../Policies.ps1"
# Count operations in the real generated loop, in a separate, untimed binary.
foreach($id in $policies | Where-Object {$_ -ne 'C'}){
    $file=if($id -eq 'B'){"$Destination/B.g.cs"}else{"$Destination/Transitions/$id.g.cs"}
    $src=Get-Content $file -Raw
    $i=$src.IndexOf('private bool TryTrackRangeCore(')
    $j=$src.IndexOf('private bool TryTrackCore(',$i)
    $loop=$src.Substring($i,$j-$i)
    $new=$loop.Replace('guard is not RaiiGuard and not AsyncRaiiGuard','!Audit.Sync(guard) && !Audit.Async(guard)')
    $new=$new.Replace('guard is RaiiGuard','Audit.Sync(guard)').Replace('guard is AsyncRaiiGuard','Audit.Async(guard)')
    $new=$new.Replace('RaiiGuard.Plain(guard)','RaiiGuard.Plain(Audit.Fast(guard))').Replace('AsyncRaiiGuard.PlainAsync(guard)','AsyncRaiiGuard.PlainAsync(Audit.Fast(guard))')
    $new=$new.Replace('guard.GetType()','Audit.Read(guard)')
    $new=$new -creplace 'type == (lastSync|lastAsync)','Audit.Match(type, $1)'
    $new=$new -creplace 'ReferenceEquals\(key, (lastSync|lastAsync)\)','Audit.Match(key, $1)'
    $new=$new -creplace 'key.Equals\((lastSync|lastAsync)\)','Audit.Match(key, $1)'
    $new=$new -creplace 'ReferenceEquals\((seenSync|seenAsync), key\)','Audit.Same($1, key)'
    # Exercise both JIT and AOT routing choices without altering the actual binaries.
    $new=$new.Replace('RuntimeFeature.IsDynamicCodeSupported','Audit.Dynamic')
    if($new -eq $loop){throw $id}
    $src.Replace($loop,$new)|Set-Content $file
}
