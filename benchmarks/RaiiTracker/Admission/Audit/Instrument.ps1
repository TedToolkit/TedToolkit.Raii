param([string]$Destination)
$ErrorActionPreference='Stop'
& "$PSScriptRoot/../Variants/Generate.ps1" $Destination
. "$PSScriptRoot/../Policies.ps1"
# Instrument only the batch loop in a separate executable. Never alias a pointer
# that is dereferenced. Only the result of equality is injected for the bad item.
foreach($id in $policies | Where-Object {$_ -ne 'C'}){
    $file=if($id -eq 'B'){"$Destination/B.g.cs"}else{"$Destination/Admission/$id.g.cs"}
    $src=Get-Content $file -Raw
    $i=$src.IndexOf('private bool TryTrackRangeCore(')
    $j=$src.IndexOf('private bool TryTrackCore(',$i)
    $loop=$src.Substring($i,$j-$i)
    $new=$loop.Replace('guard is not RaiiGuard and not AsyncRaiiGuard','!Audit.Sync(guard) && !Audit.Async(guard)')
    $new=$new.Replace('guard is RaiiGuard','Audit.Sync(guard)').Replace('guard is AsyncRaiiGuard','Audit.Async(guard)')
    $new=$new.Replace('RaiiGuard.Plain(guard)','RaiiGuard.Plain(Audit.Fast(guard))').Replace('AsyncRaiiGuard.PlainAsync(guard)','AsyncRaiiGuard.PlainAsync(Audit.Fast(guard))')
    $new=$new.Replace('Probe.Parent(type, guard)','Audit.Parent(type, guard)')
    $new=$new -creplace 'type == (lastSync|lastAsync)','Audit.Match(type, $1, guard)'
    $new=$new -creplace '(seenSync|seenAsync) (==|!=) type','Audit.Observe($1) $2 type'
    $new=$new.Replace('goto FinishConflict;', '{ Audit.Conflict++; goto FinishConflict; }').Replace('disabled = true;', '{ Audit.Conflict++; disabled = true; }')
    if($new -eq $loop){throw $id}
    $src.Replace($loop,$new)|Set-Content $file
}
