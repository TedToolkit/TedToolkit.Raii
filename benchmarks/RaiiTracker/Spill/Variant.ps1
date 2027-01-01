# Apply one named substitution to the frozen SplitLocal copy. All private
# helpers only exist in the generated benchmark source.
param([string]$Policy)
$mix=@{
    Mix43='U1 U5'; Mix44='V1 V2'; Mix45='V2 V4'; Mix46='W1 W3'
    Mix47='U1 V2 W1'; Mix48='V2 X2 X4'; Mix49='U1 V2 W2 X4'; Mix50='U5 V4 W3 X3'
}
if($Policy -notin (& "$PSScriptRoot/Policies.ps1")){throw $Policy}
$flags=if($mix.ContainsKey($Policy)){$mix[$Policy].Split(' ')}else{@($Policy)}
$source=$split
$noInline='    [MethodImpl(MethodImplOptions.NoInlining)]'
$all=Segment $source '    private bool GenericRange(' ($noInline+$lf+'    private bool OptimizedRange(')
$loop=Segment $all '    private bool GenericRange(' $noInline
$helper=$all.Substring($loop.Length)
if($flags -match '^U'){
    $old=Segment $loop '                    bool skip;' '                    if (!skip)'
    $check='if (State != RaiiGuardState.Active) return false;'
    $sync="if (guard is RaiiGuard.DeferredGuard<Action> sync) { $check skip = sync.IsDisposed; }"
    $async="if (guard is AsyncRaiiGuard.DeferredGuard<Func<ValueTask>> asyncGuard) { $check skip = asyncGuard.IsDisposed; }"
    $self="if (ReferenceEquals(guard, this)) { $check continue; }"
    $reject='ThrowUnsupportedGuard(nameof(guards));'
    $end=''
    if('U5' -in $flags){
        $self='if (ReferenceEquals(guard, this)) goto Self;'
        $reject='goto Bad;'
        $end="continue; Self: $check continue; Bad: ThrowUnsupportedGuard(nameof(guards));"
    }
    $other="if (guard is not RaiiGuard) { if (guard is not AsyncRaiiGuard) $reject $self } $check skip = guard.IsDisposed;"
    $new="bool skip; $sync else $async else { $other }"
    if('U1' -in $flags){
        $new=($sync+' '+$async).Replace('skip = sync.IsDisposed;', 'if (sync.IsDisposed) continue; goto Append;').Replace('skip = asyncGuard.IsDisposed;', 'if (asyncGuard.IsDisposed) continue; goto Append;')
        $new+=' '+$other.Replace('skip = guard.IsDisposed;', 'if (guard.IsDisposed) continue;')
    }
    if('U2' -in $flags){$new="bool skip; $async else $sync else { $other }"}
    if('U3' -in $flags){
        $new="bool skip; $sync else $async else { if (guard is not RaiiGuard and not AsyncRaiiGuard) $reject $check skip = ReferenceEquals(guard, this) || guard.IsDisposed; }"
    }
    if('U4' -in $flags){
        $new="bool skip; $sync else if (guard is RaiiGuard) { $check skip = guard.IsDisposed; } else $async else { if (guard is not AsyncRaiiGuard) $reject $check skip = ReferenceEquals(guard, this) || guard.IsDisposed; }"
    }
    $loop=Swap $loop $old ('                    '+$new+$lf)
    if('U1' -in $flags){$loop=Swap $loop 'if (!skip)' 'Append:'}
    if($end){
        $point='                        _count++;'+$lf+'                    }'
        $loop=Swap $loop $point ($point+$lf+'                    '+$end)
    }
}
$test='(uint)index >= (uint)_compactionThreshold'
$primary='(uint)index < INITIAL_COMPACTION_THRESHOLD'
$reuse='_entries.ReuseAt(index, guard)'
$add='_entries.Add(index, guard, chunk.Length - i);'
$overflow='_entries.AddOverflow(index - INITIAL_COMPACTION_THRESHOLD, guard);'
$body="if (!$reuse) { if ($test) { if (!RangeScanAdd(index,guard,chunk.Length-i)) return false; } else { $add } }"
$scan='if (!RangeScanAdd(index,guard,chunk.Length-i)) return false;'
if('W1' -in $flags){
    $helper="$noInline private bool ScanRange(int index) => index >= 0 && CompactLocked();"
    $scan="if (!ScanRange(index)) return false; index=_count; $add"
}
if('W2' -in $flags){
    $helper="$noInline private int ScanRange(int index) => index >= 0 && CompactLocked() ? _count : -1;"
    $scan="index=ScanRange(index); if (index < 0) return false; $add"
}
if('W4' -in $flags){
    $helper=''
    $old=Segment $source '    private bool CompactLocked()' '    /// <summary>'
    $new=$old.Replace('bool CompactLocked()', 'int CompactLocked()').Replace('return false;', 'return -1;').Replace('return true;', 'return _count;')
    $source=Swap $source $old $new
    $scan="if (index < 0 || (index=CompactLocked()) < 0) return false; $add"
}
if($flags -match '^[VW]' -or 'X1' -in $flags){
    $miss=$add
    if('V2' -in $flags -or 'V5' -in $flags -or 'X1' -in $flags){
        $source=Swap $source 'private void AddOverflow(' 'public void AddOverflow('
        $miss="if (index >= INITIAL_COMPACTION_THRESHOLD) { $overflow } else { $add }"
    }
    if('V3' -in $flags -or 'V4' -in $flags){
        $anchor='            if (index == 0 && _handles.Length == 0)'
        $source=Swap $source $anchor ("            AddPrimary(index, guard, remaining);"+$lf+"        }"+$lf+$noInline+" public void AddPrimary(int index, IRaiiGuard guard, int remaining) {"+$lf+$anchor)
        $miss=$add.Replace('.Add(','.AddPrimary(')
        if('V4' -in $flags){
            if('V2' -notin $flags){$source=Swap $source 'private void AddOverflow(' 'public void AddOverflow('}
            $miss="if (index >= INITIAL_COMPACTION_THRESHOLD) { $overflow } else { $miss }"
        }else{$miss="if (index < INITIAL_COMPACTION_THRESHOLD) { $miss } else { $add }"}
    }
    $body="if (!$reuse) { if ($test) { $scan } else { $miss } }"
    if('V1' -in $flags){
        $ok=if('V2' -in $flags){$overflow}else{$add}
        $body="if ($primary) { if (!$reuse) { $add } } else if ($test) { $scan } else { $ok }"
    }
    if('V2' -in $flags -and 'V4' -in $flags){
        $body="if ($primary) { if (!$reuse) _entries.AddPrimary(index,guard,chunk.Length-i); } else if ($test) { $scan } else { $overflow }"
    }
    if('V5' -in $flags){
        $body="if (!$reuse) { if (unchecked((uint)(index-32)) < (uint)(_compactionThreshold-32)) { $overflow } else if ($test) { $scan } else { $add } }"
    }
    if('X1' -in $flags){
        $body="if (index >= 32 && index < _compactionThreshold) { $overflow } else if (!$reuse) { if ($test) { $scan } else { $add } }"
    }
    if('W3' -in $flags){
        if('W1' -notin $flags){$helper='';$scan="if (index < 0 || !CompactLocked()) return false; index=_count; $add"}
        $scan=$scan.Replace($add,'')
        # After scanning, select the slot afresh. A shorter prefix can land in primary storage.
        $body="if (!$reuse) { if ($test) { $scan } $miss }"
    }
    $old=Segment $loop '                        // A reusable primary slot' '                        _count++;'
    $loop=Swap $loop $old ('                        '+$body+$lf)
    if('W5' -in $flags){
        $loop=$loop.Replace('return false;', 'goto Stop;').Replace('return true;', 'return true; Stop: return false;')
    }
}
$source=Swap $source $all ($loop+$helper+$lf)
if('W4' -in $flags){$source=Swap $source 'index < 0 || !CompactLocked()' 'index < 0 || CompactLocked() < 0'}
if('X2' -in $flags){
    $old=Segment $source '            if (index == _overflow.Length)' '#if NET10_0_OR_GREATER'
    $grow=$old.Substring($old.IndexOf('                var capacity')).TrimEnd().TrimEnd('}')
    $source=Swap $source $old ('            if (index == _overflow.Length) Grow(index);'+$lf)
    $anchor='        public void Clear(int index)'
    $source=Swap $source $anchor ($noInline+' private void Grow(int index) {'+$lf+$grow+$lf+'        }'+$lf+$anchor)
}
$for='            for (var i = 0; i < count; i++)'
if('X3' -in $flags -or 'X4' -in $flags){
    $scan=Segment $source '            var holes = false;' '            if (holes)'
    $part=$scan.Substring($scan.IndexOf($for))
    if('X3' -in $flags){
        $part=$for+' { var guard=_entries.GetTarget(i); if (guard is not null) { var disposed=guard.IsDisposed; if (Volatile.Read(ref _compactionThreshold)!=int.MaxValue) return false; if (!disposed) continue; _entries.Clear(i); } holes=true; }'
    }
    if('X4' -in $flags){
        $get='public IRaiiGuard? ReadSlot(int index, bool primary) { ref var slot = ref (primary ? ref _handles[index] : ref _overflow[index-PRIMARY_CAPACITY]); slot.TryGetTarget(out var guard); GC.KeepAlive(this); return guard; }'
        $anchor='        public void Clear(int index)'
        $source=Swap $source $anchor ('        [MethodImpl(MethodImplOptions.AggressiveInlining)] '+$get+$lf+$anchor)
        $a=$part.Replace('i < count;', 'i < Math.Min(count, INITIAL_COMPACTION_THRESHOLD);').Replace('_entries.GetTarget(i)','_entries.ReadSlot(i,true)')
        $b=$part.Replace('var i = 0;', 'var i = INITIAL_COMPACTION_THRESHOLD;').Replace('_entries.GetTarget(i)','_entries.ReadSlot(i,false)')
        $part=$a+$b
    }
    $source=Swap $source $scan ('            var holes = false;'+$lf+$part+$lf)
}
$source
