#requires -Version 7.2
param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
& "$PSScriptRoot/../../Transitions/Variants/Generate.ps1" $Destination
. "$PSScriptRoot/../Policies.ps1"
$dir=(New-Item -Type Directory -Force "$Destination/LoopLayout").FullName
function Read-Template($id){(Get-Content "$Destination/Transitions/$id.g.cs" -Raw).Replace("`r`n","`n")}
function Get-Section($text,$start,$end){
    $i=$text.IndexOf($start,[StringComparison]::Ordinal)
    $j=$text.IndexOf($end,$i,[StringComparison]::Ordinal)
    if($i -lt 0 -or $j -le $i){throw "Template drift $start"}
    $text.Substring($i,$j-$i)
}
$f=Read-Template F2
$noinline='[MethodImpl(MethodImplOptions.NoInlining)]'
$inline='[MethodImpl(MethodImplOptions.AggressiveInlining)]'
$aggressive='[MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]'
$original=Get-Section $f "$noinline`n    private bool TryTrackRangeCore" '#pragma warning restore RCS1231'
$begin='Type? lastSync'
$end="`n            }`n`n            guards ="
$body=Get-Section $original $begin $end
$tail=$body.Substring($body.LastIndexOf('while (index < chunk.Length)'))
$head=$body.Substring(0,$body.LastIndexOf('while (index < chunk.Length)')).TrimEnd()
$pick=Get-Section $head 'int kind;' 'if (State'
$complete=Get-Section $head 'if (kind == 1)' "`n                    }`n                    AppendLiveLocked"
$x1=Get-Section (Read-Template X1) 'foreach (var guard in chunk)' $end
$j8=Get-Section (Read-Template J8) 'Type? lastSync' $end
$regular=$tail.Replace('while (index < chunk.Length)','foreach (var guard in chunk)').Replace('var guard = chunk[index++];','')
$doc='ObjectDisposedException.ThrowIf(!TryTrackRange(guards, out _), this);'
$combined=@{
 Q1='K1 L2';Q2='K3 L2 L5';Q3='K6 L2 L5';Q4='L2 M1 N5';Q5='L2 M2 N5'
 Q6='K6 L2 M1 N5';Q7='K6 L2 L5 M2 N5';Q8='K6 L2 L5 M2 N5 P2';Q8b='K6 L2 L5 M2 N5 P3'
}
# A single source for both entry points. Specialization happens before compilation.
foreach($id in $policies){
    if($id -in 'B','C'){continue}
    if($id -in 'X1','F2','J8'){Copy-Item "$Destination/Transitions/$id.g.cs" $dir -Force;continue}
    $flags=if($combined.ContainsKey($id)){$combined[$id].Split(' ')}else{@($id)}
    function Has([string]$name){$name -in $flags}
    $loop=$head
    $extra=''
    $pickCode=$pick
    $rest=$tail
    $style=$noinline
    if(Has K1){$style=''}
    if(Has K2){$style=$inline}
    if(Has M6){$style=$aggressive}
    if(Has M1){
        $pickCode=@'
int kind = ReferenceEquals(key, lastSync) ? 1 : ReferenceEquals(key, lastAsync) ? 2 :
                            Miss(guard, key, ref lastSync, ref lastAsync, ref conflicts);
'@
        $extra+=@"
    $noinline
    private static int Miss(IRaiiGuard guard, Type key, ref Type? sync, ref Type? asyncSlot, ref int conflicts)
    {
        if (guard is RaiiGuard) {
            if (!key.IsCollectible && (sync is null || ++conflicts == 2)) sync = key;
            return 1;
        }
        if (guard is AsyncRaiiGuard) {
            if (!key.IsCollectible && (asyncSlot is null || ++conflicts == 2)) asyncSlot = key;
            return 2;
        }
        Reject();
        return 0;
    }

"@
    }
    if(Has M2){
        foreach($slot in 'lastSync','lastAsync'){
            $pickCode=$pickCode.Replace("if (key is not null && !key.IsCollectible) { if ($slot is null || ++conflicts == 2) $slot = key; }","Update(key, ref $slot, ref conflicts);")
        }
        $extra+=@"
    $noinline
    private static void Update(Type key, ref Type? slot, ref int conflicts)
    {
        if (!key.IsCollectible && (slot is null || ++conflicts == 2)) slot = key;
    }

"@
    }
    if(Has M3){$loop=$loop.Replace($complete,'if ((kind == 2 && ReferenceEquals(guard, this)) || guard.IsDisposed) goto Accepted;')}
    if((Has M4) -or (Has M5)){
        $attr=if(Has M4){$noinline}else{$aggressive}
        $extra+="    $attr`n    private static bool ReadDisposed(IRaiiGuard guard) => guard.IsDisposed;`n"
        $loop=$loop.Replace('guard.IsDisposed','ReadDisposed(guard)')
    }
    if($id -eq 'N3'){
        $pickCode=$pickCode.Replace('lastSync)) {  kind = 1;', 'TEMP').Replace('lastAsync)) {  kind = 2;', 'lastSync)) {  kind = 1;').Replace('TEMP','lastAsync)) {  kind = 2;')
    }
    if($id -eq 'N3b'){
        $loop=$loop.Replace('int conflicts = 0;','int conflicts = 0; int recent = 1;')
        $pickCode=$pickCode.Replace('if (ReferenceEquals(key, lastSync)) {  kind = 1; }','if (ReferenceEquals(key, recent == 1 ? lastSync : lastAsync)) kind = recent;').Replace('else if (ReferenceEquals(key, lastAsync)) {  kind = 2; }','else if (ReferenceEquals(key, recent == 1 ? lastAsync : lastSync)) kind = 3 - recent;')+' recent = kind; '
    }
    if((Has N4) -or (Has N5)){
        $dispatch=if(Has M1){'if (Miss(guard, key, ref lastSync, ref lastAsync, ref conflicts) == 1) goto Sync; goto Async;'}
        else{
            $beginMiss=$pickCode.Substring($pickCode.IndexOf('else if (guard is RaiiGuard)')+5)
            $beginMiss.Substring(0,$beginMiss.IndexOf('else kind = 0;')).Replace('kind = 1;', 'goto Sync;').Replace('kind = 2;', 'goto Async;')+'Reject();'
        }
        $old=Get-Section $loop 'int kind;' "`n                    }`n                    AppendLiveLocked"
        $loop=$loop.Replace($old,@"
if (ReferenceEquals(key, lastSync)) goto Sync;
                        if (ReferenceEquals(key, lastAsync)) goto Async;
                        $dispatch
                    Sync:
                        if (State != RaiiGuardState.Active || _count < 0) return false;
                        if (guard.IsDisposed) goto Accepted;
                        goto Live;
                    Async:
                        if (State != RaiiGuardState.Active || _count < 0) return false;
                        if (ReferenceEquals(guard, this) || guard.IsDisposed) goto Accepted;
"@).Replace('AppendLiveLocked(guard);','Live: AppendLiveLocked(guard);')
    }else{$loop=$loop.Replace($pick,$pickCode+' ')}
    if((Has N1) -or (Has N5) -or (Has N2)){
        $loop=$loop.Replace('if (conflicts == 3) break;', '')
        if(Has N2){
            # Already validated. Finish this item under the same lock before leaving.
            $loop=$loop.Replace('if (kind == 0) { Reject(); }','if (kind == 0) { Reject(); }
                        if (conflicts == 3) {
                            if (!TryTrackLocked(guard)) return false;
                            processedCount++;
                            break;
                        }')
        }else{
            # End the prefix after the current item. The ordinary back edge tests the limit.
            $loop=$loop.Replace('int index = 0;', 'int index = 0, limit = chunk.Length;').Replace('while (index < chunk.Length)','while (index < limit)')
            if(Has M1){
                $loop=$loop.Replace('if (Miss(guard, key, ref lastSync, ref lastAsync, ref conflicts) == 1)', 'int classification = Miss(guard, key, ref lastSync, ref lastAsync, ref conflicts); if (conflicts == 3) limit = index; if (classification == 1)')
            }else{
                foreach($slot in 'lastSync','lastAsync'){
                    $op=if(Has M2){"Update(key, ref $slot, ref conflicts);"}else{"if ($slot is null || ++conflicts == 2) $slot = key;"}
                    $loop=$loop.Replace($op,"$op if (conflicts == 3) limit = index;")
                }
            }
        }
    }
    if(Has L4){
        $loop=$loop.Replace('if (RaiiGuard.Plain(guard)', 'if (conflicts == 3) {
                        if (guard is not RaiiGuard and not AsyncRaiiGuard) Reject();
                        if (State != RaiiGuardState.Active || _count < 0) return false;
                        if (ReferenceEquals(guard, this) || guard.IsDisposed) goto Accepted;
                    } else if (RaiiGuard.Plain(guard)').Replace('if (conflicts == 3) break;', '')
        $rest=''
    }
    $helper=''
    if((Has L1) -or (Has L2) -or (Has L3) -or $id.StartsWith('L6')){
        $params='ReadOnlySpan<IRaiiGuard> chunk'
        $argsList='chunk[index..]'
        $content=$regular
        if(Has L1){$params+=', int index';$argsList='chunk, index';$content=$tail}
        if($id -eq 'L6'){$content=$tail.Replace('while (index < chunk.Length)','for (int index = 0; index < chunk.Length; index++)').Replace('chunk[index++]','chunk[index]')}
        if($id -eq 'L6b'){$content=$tail.Replace('while (index < chunk.Length)','ref var first = ref MemoryMarshal.GetReference(chunk);
                for (int index = 0; index < chunk.Length; index++)').Replace('chunk[index++]','Unsafe.Add(ref first, index)')}
        $attr=if(Has L3){''}else{$noinline}
        $content=$content.Replace('nameof(guards)','"guards"')
        $helper=@"
    $attr
    private bool RemainingLocked($params, ref int processedCount)
    {
        $content
        return true;
    }

"@
        $rest="if (index < chunk.Length && !RemainingLocked($argsList, ref processedCount)) return false;"
    }
    $loop+="`n                $rest"
    if($flags -match '^P'){
        $fallback=switch($flags|Where-Object {$_ -match '^P'}){
            'P1' {$j8}
            'P2' {$x1}
            'P3' {$x1.Replace('throw new ArgumentException("Each element must derive from RaiiGuard or AsyncRaiiGuard.", nameof(guards));','Reject();')}
            'P4' {$regular}
            'P5' {$x1.Replace('if (!IsActive || _count < 0) return false;','if (State != RaiiGuardState.Active || _count < 0) return false;').Replace('throw new ArgumentException("Each element must derive from RaiiGuard or AsyncRaiiGuard.", nameof(guards));','Reject();').Replace('else if (guard is RaiiGuard)', 'else if (guard is RaiiGuard or AsyncRaiiGuard)').Replace("if (guard.IsDisposed) goto Accepted;`n                    }`n                    else if (guard is AsyncRaiiGuard)`n                    {`n                        if (State != RaiiGuardState.Active || _count < 0) return false;",'')}
        }
        $loop="if (RuntimeFeature.IsDynamicCodeSupported) {`n                $loop`n                } else {`n                $fallback`n                }"
    }
    $method=$original.Replace($body,$loop).Replace($noinline,$style)
    $text=$f
    if(Has K3){
        $method=$method.Replace('out int processedCount)','out int processedCount, bool report)').Replace('processedCount++;','if (report) processedCount++;').Replace('ref processedCount)', 'ref processedCount, report)')
        $helper=$helper.Replace('ref int processedCount)', 'ref int processedCount, bool report)').Replace('processedCount++;','if (report) processedCount++;')
        $text=$text.Replace($doc,$doc.Replace('!TryTrackRange(guards, out _)','!TryTrackRangeCore(guards, out _, false)')).Replace('return TryTrackRangeCore(guards, out processedCount);','return TryTrackRangeCore(guards, out processedCount, true);')
    }
    if(Has K4){
        $method=$method.Replace('TryTrackRangeCore(', 'RangeGeneric<T>(').Replace('processedCount++;','if (typeof(T) == typeof(Counted)) processedCount++;')
        $extra+='    private readonly struct Counted;
    private readonly struct Ignored;
    private bool TryTrackRangeCore(ReadOnlySpan<IRaiiGuard> guards, out int processedCount) => RangeGeneric<Counted>(guards, out processedCount);
'
        $text=$text.Replace($doc,$doc.Replace('!TryTrackRange(guards, out _)','!RangeGeneric<Ignored>(guards, out _)'))
    }
    if((Has K5) -or (Has K6)){
        $copy=($method+$helper).Replace('TryTrackRangeCore(', 'TrackOnly(').Replace('RemainingLocked(', 'RemainingOnly(').Replace(', out int processedCount)',' )').Replace(', ref int processedCount)',')').Replace(', ref processedCount)',')').Replace('processedCount = 0;','').Replace('processedCount++;',';')
        $text=$text.Replace($doc,$doc.Replace('!TryTrackRange(guards, out _)','!TrackOnly(guards)'))
        if(Has K6){
            $method=$original
            if($flags -match '^P'){$method=$original.Replace($body,"if (RuntimeFeature.IsDynamicCodeSupported) { $body } else { $fallback }")}
            $helper=''
        }
        $extra+=$copy
    }
    $text=$text.Replace($original,$method+$helper+$extra+"`n")
    if((Has L5) -or (Has P3)){
        # Primary growth and overflow are already outlined. Split compaction and cold slot initialization.
        $compact=Get-Section $text 'if (_count >= _compactionThreshold)' '_entries.Add(_count, guard);'
        $text=$text.Replace($compact,"if (_count >= _compactionThreshold) CompactCold();`n        ")
        $text=$text.Insert($text.LastIndexOf('}'),@"
    $noinline
    private void CompactCold()
    {
        $($compact.Substring($compact.IndexOf('{')+1).TrimEnd().TrimEnd('}'))
    }

"@)
        $text=$text.Replace('slot = new(guard, trackResurrection: false);','slot = AllocateCold(guard);')
        $text=$text.Insert($text.LastIndexOf('}'),"    $noinline`n    private static WeakGCHandle<IRaiiGuard> AllocateCold(IRaiiGuard guard) => new(guard, trackResurrection: false);`n")
    }
    if($text.Contains('kind = 1;') -and ((Has N4) -or (Has N5)) -and !(Has K6)){throw "dispatch $id"}
    if((Has N5) -and !$text.Contains('limit = index')){throw "limit $id"}
    if($id -eq 'N3' -and !$text.Contains('lastAsync)) {  kind = 2; }')){throw $id}
    if(!$text.Contains($loop) -and $id -notmatch '^(K[3456]|Q[23678])'){throw "Replacement $id"}
    [IO.File]::WriteAllText("$dir/$id.g.cs",$text.Replace('F2Tracker',($id+'Tracker')))
}
