# Dot-sourced by FirstItem/Native/Generate.ps1. Leave the JIT and scalar paths intact.
$prior=& "$PSScriptRoot/G5.ps1"
$production=(Get-Content "$PSScriptRoot/../../../src/TedToolkit.Raii/RaiiTracker.cs" -Raw).ReplaceLineEndings("$lf")
$policies=@(& "$PSScriptRoot/Policies.ps1")
$ids=@('Before','Twin','Legacy','LegacyTwin','Package','Replica')+$policies

function New-RegisterLoop([string]$id){
    $id=$id -replace '^Copy_',''
    if($id -notin $ids){throw "No policy $id"}
    if($id -in 'Before','Twin'){return $prior}
    if($id -in 'Legacy','LegacyTwin'){return $base}
    if($id -in 'Package','Replica'){if($env:RAII_FIRST_SCREEN){return $prior};return $production}
    $mix=@{
        Mix19='I1 J1'; Mix20='I2 J4'; Mix21='I4 J1 L3'; Mix22='I5 K3'
        Mix23='I6 J4'; Mix24='I4 K5 L2'; Mix25='I1 J3 L3'; Mix26='I5 J4 K3 L3'
    }
    $flags=if($mix.ContainsKey($id)){$mix[$id].Split(' ')}else{@($id)}
    $loop=Segment $prior '    private bool GenericRange(' '    [MethodImpl(MethodImplOptions.NoInlining)]'
    $validation=Segment $loop '                    bool skip;' '                    if (!skip)'
    $append=Segment $loop '                    if (!skip)' ("                }"+$lf+'            }'+$lf+$lf+'            guards =')
    $body=$validation
    $code=$append
    $extra=''
    $state='if (State != RaiiGuardState.Active) return false;'
    $error='ThrowUnsupportedGuard(nameof(guards));'
    $check="if (guard is not RaiiGuard and not AsyncRaiiGuard) $error"
    $sync="if (guard is RaiiGuard.DeferredGuard<Action> sync) { $state skip = sync.IsDisposed; }"
    $async="if (guard is AsyncRaiiGuard.DeferredGuard<Func<ValueTask>> asyncGuard) { $state skip = asyncGuard.IsDisposed; }"
    $other="$check $state skip = ReferenceEquals(guard, this) || guard.IsDisposed;"
    if('J1' -in $flags){$other="$check $state if (ReferenceEquals(guard, this) || guard.IsDisposed) continue; skip = false;"}
    if('J2' -in $flags){
        $other="if (guard is RaiiGuard) { $state skip = guard.IsDisposed; } else { if (guard is not AsyncRaiiGuard) $error $state skip = ReferenceEquals(guard, this) || guard.IsDisposed; }"
    }
    if('J3' -in $flags){
        $other="if (ReferenceEquals(guard, this)) { $state continue; } $check $state skip = guard.IsDisposed;"
    }
    if('L1' -in $flags){
        $other="if (guard is RaiiGuard) { $state if (guard.IsDisposed) continue; skip = false; } else { if (guard is not AsyncRaiiGuard) $error $state skip = ReferenceEquals(guard, this) || guard.IsDisposed; }"
    }
    if('L2' -in $flags){
        $other="if (guard is not RaiiGuard) { if (guard is not AsyncRaiiGuard) $error if (ReferenceEquals(guard, this)) { $state continue; } } $state skip = guard.IsDisposed;"
    }
    if('L3' -in $flags){
        # Only the async leg can be self. Both legs branch to a single user interface call.
        $self="if (ReferenceEquals(guard, this)) continue;"
        $early=''
        if('J3' -in $flags){$early="if (ReferenceEquals(guard, this)) { $state continue; }";$self=''}
        $read=if('J1' -in $flags){'if (guard.IsDisposed) continue; skip = false;'}else{'skip = guard.IsDisposed;'}
        $other="$early if (guard is RaiiGuard) { $state } else { if (guard is not AsyncRaiiGuard) $error $state $self } $read"
    }
    if('L4' -in $flags){
        $other="if (guard is not RaiiGuard and not AsyncRaiiGuard) goto Unsupported; $state skip = ReferenceEquals(guard, this) || guard.IsDisposed;"
    }
    if($flags -match '^[JL]'){
        $body="bool skip; $sync else $async else { $other }"
        if('J5' -in $flags){
            $body="bool skip; if (guard is not RaiiGuard.DeferredGuard<Action> sync) { $async else { $other } } else { $state skip = sync.IsDisposed; }"
        }
        if('J4' -in $flags){
            # Put the generic path immediately before the common append block.
            $body=$body.Replace('bool skip; ','') -replace 'skip = ([^;]+);','if ($1) continue;'
        }
    }
    $read='int index = Volatile.Read(ref _count);'
    $scan=@'
if ((uint)index >= (uint)_compactionThreshold)
{
    if (index < 0 || !CompactLocked()) return false;
    index = _count;
}
'@
    $add='_entries.Add(index, guard, chunk.Length - i);'
    $reload='_entries.Add(Volatile.Read(ref _count), guard, chunk.Length - i);'
    $reuse='_entries.TryReuse(index, guard)'
    $ordinary="if (!$reuse) $add _count++;"
    $inside=''
    if('I1' -in $flags){$inside="$read $scan if (!$reuse) $reload _count++;"}
    if('I2' -in $flags){
        $inside="$read $scan if (!$reuse) EntriesForMiss().Add(Volatile.Read(ref _count), guard, chunk.Length - i); _count++;"
        # Reload the holder through the owner only on a miss, without changing the readonly field.
        $extra=@'
    [MethodImpl(MethodImplOptions.NoInlining)]
    private GuardEntries EntriesForMiss() => _entries;
'@
    }
    if('I3' -in $flags){
        $inside="$read $scan if (!$reuse) AddMiss(guard, chunk.Length - i); _count++;"
        $extra=@'
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void AddMiss(IRaiiGuard guard, int remaining) => _entries.Add(_count, guard, remaining);
'@
    }
    if('I4' -in $flags){
        $inside="$read $scan if ($reuse) { _count++; continue; } $add _count++;"
    }
    if('I5' -in $flags){
        $inside="$read $scan if ($reuse) { _count++; continue; } $reload _count++;"
    }
    if('I6' -in $flags){
        $inside=@"
$read
if ((uint)index < (uint)_compactionThreshold && $reuse) { _count++; continue; }
if ((uint)index >= (uint)_compactionThreshold)
{
    if (index < 0 || !CompactLocked()) return false;
    index = _count;
    if ($reuse) { _count++; continue; }
}
$add
_count++;
"@
    }
    if('K1' -in $flags){
        $inside="$read if ((uint)index >= (uint)_compactionThreshold) { if (!TryAppendLocked(guard, chunk.Length, i)) return false; } else { $ordinary }"
    }
    if('K2' -in $flags){
        $inside="$read if ((uint)index >= (uint)_compactionThreshold) { if (!ScanOnce(index)) return false; index = _count; } $ordinary"
        $extra=@'
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool ScanOnce(int index) => index >= 0 && CompactLocked();
'@
    }
    if('K3' -in $flags){
        $prepare='if ((uint)index >= (uint)_compactionThreshold && (index = ScanIndex(index)) < 0) return false;'
        if($inside){$inside=$inside.Replace($scan,$prepare)}else{$inside="$read $prepare $ordinary"}
        $extra=@'
    [MethodImpl(MethodImplOptions.NoInlining)]
    private int ScanIndex(int index) => index >= 0 && CompactLocked() ? _count : -1;
'@
    }
    if('K4' -in $flags){
        $inside="$read $scan if (!$reuse) { $add } _count++;"
    }
    if('K5' -in $flags){
        $miss=if('I4' -in $flags){$add}else{$reload}
        $inside=@"
$read
if ((uint)index >= (uint)_compactionThreshold) goto Scan;
Reuse:
if ($reuse) { _count++; continue; }
$miss
_count++;
continue;
Scan:
if (index < 0 || !CompactLocked()) return false;
index = _count;
goto Reuse;
"@
    }
    if($inside){$code="if (!skip) { $inside }"}
    if('J4' -in $flags){$code=$code.Replace('if (!skip)','')}
    $next=Swap $loop $validation ("                    "+$body.Trim()+$lf)
    $next=Swap $next $append ("                    "+$code.Trim()+$lf)
    if('L4' -in $flags){
        $next=Swap $next '        return true;' ("        return true;"+$lf+"    Unsupported: $error return false;")
    }
    if($extra){$next+=$extra+$lf+$lf}
    return Swap $prior $loop $next
}
if($env:RAII_FIRST_SINGLE){
    $single=New-RegisterLoop $env:RAII_FIRST_SINGLE
    $ids=@('Package')
    Write-Body Package $single
    Write-Dispatch -Single
}else{
    foreach($key in $ids){Write-Body $key (New-RegisterLoop $key)}
    Write-Body Development (Read-Body '../../Recovery/Variants/Development.cs.txt')
    Write-Dispatch
}
