# Templates run at build time. No policy selection in the measured methods.
param([string]$Name)
$recipes=@{
    Mix69='A1 B3'; Mix70='A2 B4'; Mix71='A4 B5'; Mix72='A1 C1'
    Mix73='A2 C3'; Mix74='B4 C5'; Mix75='A8 D2'; Mix76='A2 B4 C1'
    Mix77='A4 B5 C3'; Mix78='A2 B4 D1'; Mix79='A1 B3 C5 D6'; Mix80='A2 B4 C3 D1'
    Lean='B3 C6'; LeanExit='A8 B3 C6'; LeanLoop='A1 B3 C6'
    LeanBack='A7 B3 C6'; LeanReverse='B3 C6'; LeanCheck='B7 C6'
}
if(!$recipes.ContainsKey($Name) -and $Name -notin (& "$PSScriptRoot/Policies.ps1")){throw $Name}
$parts=if($recipes.ContainsKey($Name)){$recipes[$Name].Split(' ')}else{$Name}
$code=$tail
$no='    [MethodImpl(MethodImplOptions.NoInlining)]'
$yes='    [MethodImpl(MethodImplOptions.AggressiveInlining)]'
$sync='RaiiGuard.DeferredGuard<Action>'
$async='AsyncRaiiGuard.DeferredGuard<Func<ValueTask>>'
$loop=Segment $code '                for (var i = 0; i < chunk.Length; i++, processedCount++)' '            guards = guards[chunk.Length..];'
$active='if (State != RaiiGuardState.Active) return false;'
$valid='if (guard is not RaiiGuard and not AsyncRaiiGuard) ThrowUnsupportedGuard(nameof(guards));'
$other="$valid $active skip = ReferenceEquals(guard, this) || guard.IsDisposed;"
$ordinary="if (guard is $sync sync) { $active skip = sync.IsDisposed; }
                    else if (guard is $async other) { $active skip = other.IsDisposed; }"
$append='if (!skip && !TryAppendLocked(guard, chunk.Length, i)) return false;'
$body=$loop.Substring($loop.IndexOf('                    bool skip;')).TrimEnd()
$body=($body -replace '\s*\}\s*\}$','').Trim()
# All paths converge after a successful append or skip. The getter can mutate the next item.
$body=$body.Replace('continue;', 'goto Next;')
if('B1' -in $parts){
    $body="bool skip; if (guard is not $sync sync) {
                        if (guard is $async other) { $active skip = other.IsDisposed; }
                        else { $other }
                    } else { $active skip = sync.IsDisposed; }
                    $append"
}
if('B2' -in $parts){
    $body="bool skip; if (guard is $async other) { $active skip = other.IsDisposed; }
                    else if (guard is $sync sync) { $active skip = sync.IsDisposed; }
                    else { $other }
                    $append"
}
if('B3' -in $parts){
    $body="if (guard is $sync sync) { $active if (sync.IsDisposed) goto Next; }
                    else if (guard is $async other) { $active if (other.IsDisposed) goto Next; }
                    else { $valid $active if (ReferenceEquals(guard,this) || guard.IsDisposed) goto Next; }
                    if (!TryAppendLocked(guard,chunk.Length,i)) return false;"
    if($Name -eq 'LeanReverse'){
        $body=$body.Replace($sync,'PLACEHOLDER').Replace($async,$sync).Replace('PLACEHOLDER',$async)
    }
}
if('B4' -in $parts){
    $body="if (guard is $sync sync) { $active if (sync.IsDisposed) goto Next; goto Append; }
                    if (guard is $async other) { $active if (other.IsDisposed) goto Next; goto Append; }
                    $valid $active
                    if (ReferenceEquals(guard,this) || guard.IsDisposed) goto Next;
                Append:
                    if (!TryAppendLocked(guard, chunk.Length, i)) return false;"
}
if('B5' -in $parts){
    $body="bool skip; $ordinary else goto Slow;
                Append:
                    $append
                    goto Next;
                Slow:
                    $other
                    goto Append;"
}
if('B6' -in $parts){
    $body="bool skip; $ordinary else {
                        if (guard is not RaiiGuard && guard is not AsyncRaiiGuard) goto Unsupported;
                        $active skip = ReferenceEquals(guard,this) || guard.IsDisposed;
                    }
                    $append
                    goto Next;
                Unsupported:
                    ThrowUnsupportedGuard(nameof(guards));"
}
if('B7' -in $parts){
    $body="bool skip; $ordinary else {
                        ValidateRangeType(guard);
                        $active skip = ReferenceEquals(guard,this) || guard.IsDisposed;
                    }
                    $append"
    $point='    private bool GenericRange('
    $code=Swap $code $point "$no`n    private static void ValidateRangeType(IRaiiGuard guard) { $($valid.Replace('nameof(guards)','"guards"')) }`n`n$point"
}
if('D4' -in $parts){
    $body="bool skip; $ordinary else {
                        $valid
                        if (!TryTrackLocked(guard, chunk.Length, i)) return false;
                        goto Next;
                    }
                    $append"
}
if('D5' -in $parts){
    $body="var sync = guard as $sync;
                    var other = sync is null ? guard as $async : null;
                    if (sync is null && other is null) { $valid }
                    $active
                    bool skip = sync != null ? sync.IsDisposed : other != null ? other.IsDisposed :
                        ReferenceEquals(guard,this) || guard.IsDisposed;
                    $append"
}
if('A4' -in $parts){
    $body=Swap $body 'if (!skip && !TryAppendLocked' 'if (skip) goto Next;
                    if (!TryAppendLocked'
}
$head='var i = 0;
                for (; i < chunk.Length; i++, processedCount++)
                {'
$load='var guard = chunk[i];'
$end='}'
if('A1' -in $parts){
    $head='var i = 0;
                do
                {'
    $end='processedCount++;
                } while (++i < chunk.Length);'
}
if('A2' -in $parts){
    $head='var i = 0;
                Again:
                {'
    $end='processedCount++;
                    if (++i < chunk.Length) goto Again;
                }'
}
if('A3' -in $parts){
    $head='var i = 0;
                while (i < chunk.Length)
                {'
    $end='++i;
                    processedCount++;
                }'
}
if('A5' -in $parts){
    $head='var remaining = chunk.Length;
                do
                {
                    var i = chunk.Length - remaining;'
    $end='processedCount++;
                } while (--remaining != 0);'
    $body=$body.Replace('TryAppendLocked(guard, chunk.Length, i)','TryAppendLocked(guard, remaining, 0)')
}
if('A6' -in $parts){
    $head="ref var cursor = ref MemoryMarshal.GetReference(chunk);`n                $head"
    $load='var guard = Unsafe.Add(ref cursor, i);'
}
if('A7' -in $parts){
    $head='var i = 0;
                while (true)
                {'
    $end='processedCount++;
                    if (++i == chunk.Length) break;
                }'
}
$label=if($body.Contains('goto Next;')){'Next: ;'}else{''}
$replacement=@"
                $head
                    $load
                    ArgumentNullException.ThrowIfNull(guard, nameof(guards));
                    $body
                    $label
                    $end
            }

"@
if($parts -match '^[AB]|^D[145]'){
    $code=Swap $code $loop ($replacement+$lf)
}
if('D1' -in $parts -or 'A8' -in $parts){
    $entry=Segment $code '    private bool GenericRange(' "$no`n    private bool AppendMiss("
    if('A8' -in $parts){
        $new=$entry.Replace('processedCount = 0;', 'processedCount = 0; bool accepted = true;').Replace('return false;', '{ accepted = false; goto Done; }').Replace('return true;', 'Done: return accepted;')
    }else{
        $new=$entry.Replace('return false;', 'goto Rejected;').Replace('return true;', 'return true; Rejected: return false;')
    }
    $code=Swap $code $entry $new
}
$gate='RuntimeFeature.IsDynamicCodeSupported && (uint)index < INITIAL_COMPACTION_THRESHOLD'
if('C1' -in $parts){$code=Swap $code $gate "(RuntimeFeature.IsDynamicCodeSupported ? (uint)index < INITIAL_COMPACTION_THRESHOLD : index == 0)"}
if('C2' -in $parts){$code=Swap $code $gate '(uint)index < INITIAL_COMPACTION_THRESHOLD'}
if('C3' -in $parts){
    $start='        if ((uint)index >= (uint)_compactionThreshold)'
    $code=Swap $code $start @"
        if ((uint)index < INITIAL_COMPACTION_THRESHOLD) goto Primary;
$start
"@
    $code=Swap $code @'
        else
        {
            _entries.AddPrimary(index, guard, remaining);
        }
'@ @'
        else goto Primary;
        return true;
    Primary:
        _entries.AddPrimary(index, guard, remaining);
'@
}
if($parts -match '^C[45]$'){
    $take=Segment $code '                _cache ??= new();' '            if (index == _handles.Length)'
    $start="$no`n        public void AddPrimary("
    if('C4' -in $parts){
        $code=Swap $code $take "                if (TakeCached(guard)) return;`n            }`n`n"
        $code=Swap $code $start @"
    $no
        private bool TakeCached(IRaiiGuard guard)
        {
            _cache ??= new();
            (_handles, _cache._handles) = (_cache._handles, _handles);
            return ReuseAt(0, guard);
        }

$start
"@
    }else{
        $code=Swap $code $take @'
                var cache = _cache ??= new();
                var handles = cache._handles;
                cache._handles = _handles;
                _handles = handles;
                if (handles.Length != 0 && handles[0].IsAllocated)
                {
#if NET10_0_OR_GREATER
                    handles[0].SetTarget(guard);
#else
                    handles[0].Target = guard;
#endif
                    return;
                }
            }

'@
    }
}
if('D2' -in $parts){
    $code=Swap $code $gate '(uint)index < INITIAL_COMPACTION_THRESHOLD'
    $code=Swap $code '        if (index >= INITIAL_COMPACTION_THRESHOLD)' '        if ((uint)index < INITIAL_COMPACTION_THRESHOLD) { _entries.AddPrimary(index, guard, remaining); return true; }'
    $code=Swap $code @'
        else
        {
            _entries.AddPrimary(index, guard, remaining);
        }
'@ ''
}
if('C6' -in $parts -or 'D6' -in $parts){
    $point="$no`n        public void AddPrimary(int index, IRaiiGuard guard, int remaining)"
    if('D6' -in $parts){
        $code=Swap $code $point $point.Replace($no,$yes)
    }else{
        $code=Swap $code $point @"
$point
        {
            WritePrimary(index, guard, remaining);
        }

    $yes
        public void WritePrimary(int index, IRaiiGuard guard, int remaining)
"@
        $code=Swap $code '_entries.AddPrimary(index, guard, remaining);' @'
if (RuntimeFeature.IsDynamicCodeSupported) _entries.AddPrimary(index, guard, remaining);
            else _entries.WritePrimary(index, guard, remaining);
'@
    }
}
if('D3' -in $parts){
    $start='                // Allow a short spill'
    $grow=Segment $code $start "            }`n`n#if NET10_0_OR_GREATER"
    $code=Swap $code $grow "                GrowOverflow(index);`n"
    $point="$yes`n        public void AddOverflow("
    $code=Swap $code $point @"
$no
        private void GrowOverflow(int index)
        {
$grow        }

    $point
"@
}
$code
