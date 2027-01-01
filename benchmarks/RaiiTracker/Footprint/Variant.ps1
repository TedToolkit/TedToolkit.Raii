# Source transformations only affect benchmark copies. Match exact anchors on the frozen input.
param([string]$Policy)
$mix=@{
    Mix51='A1 B3'; Mix52='A2 B3'; Mix53='A3 B3'; Mix54='A2 B4'
    Mix55='A2 B6'; Mix56='A2 B3 C1'; Mix57='A2 B3 C3'; Mix58='A2 B3 C2 D2'
    Slim='A2 Original'; SlimJoin='A2 Original D3'; SplitJoin='A2 D3'
    LoopJoin='A2 B6 D3'; ColdJoin='A1 D3'
}
if(!$mix.ContainsKey($Policy) -and $Policy -notin (& "$PSScriptRoot/Policies.ps1")){throw $Policy}
$flags=if($mix.ContainsKey($Policy)){$mix[$Policy].Split(' ')}else{@($Policy)}
$src=$mix48
$no='[MethodImpl(MethodImplOptions.NoInlining)]'
$yes='[MethodImpl(MethodImplOptions.AggressiveInlining)]'
$add='_entries.Add(index, guard, chunk.Length - i);'
$primary='            if (index == 0 && _handles.Length == 0)'
$overflow='        public void AddOverflow(int index, IRaiiGuard guard)'
if($flags -match '^A[12]$'){
    $grow=Segment $src "        $no`n        private void Grow(" "        $yes`n        public IRaiiGuard? ReadSlot"
    $body=Segment $grow '            // Allow a short spill' "        }`n`n"
    $src=Swap (Swap $src $grow '') '                Grow(index);' $body.TrimEnd()
}
if($flags -match '^A[234]$'){
    $src=Swap $src $primary @"
            AddPrimary(index, guard, remaining);
        }

        $no
        public void AddPrimary(int index, IRaiiGuard guard, int remaining)
        {
$primary
"@
    $src=Swap $src $add ($add.Replace('.Add(','.AddPrimary('))
}
if('A4' -in $flags){$src=Swap $src $overflow ("        $yes`n"+$overflow)}
if('A5' -in $flags){
    $old=Segment $src $primary '            if (index == _handles.Length)'
    $take=Segment $old '                _cache ??=' '                if (TryReuse('
    $src=Swap $src $old "            if (index == 0 && _handles.Length == 0 && TakeCached(guard)) return;`n"
    $src=Swap $src $overflow "        $no private bool TakeCached(IRaiiGuard guard) {`n$take return TryReuse(0,guard); }`n$overflow"
}
if('Original' -in $flags){
    $old=Segment $src '            // Keep one profiled loop on JIT.' '            if (holes)'
    $original=Segment $split '            var holes = false;' '            if (holes)'
    $src=Swap $src $old $original
    $unused=Segment $src "        $yes`n        public IRaiiGuard? ReadSlot" '        public void Clear(int index)'
    $src=Swap $src $unused ''
}
if($flags -match '^B'){
    $old=Segment $src '            // Keep one profiled loop on JIT.' '            if (holes)'
    $original=Segment $split '            var holes = false;' '            if (holes)'
    $jit=$original.Substring($original.IndexOf('            for (var i'))
    $members=''
    $outer=''
    $read='var guard=_entries.ReadSlot(i,primary);'
    $visit='if (guard is null) { holes=true; continue; }
        var disposed=guard.IsDisposed;
        if (Volatile.Read(ref _compactionThreshold) != int.MaxValue) return false;
        if (disposed) { _entries.Clear(i); holes=true; }'
    if('B1' -in $flags){
        $outer="$no private bool Visit(int i, IRaiiGuard? guard, ref bool holes) { $($visit.Replace('continue;', 'return true;')) return true; }"
        $native='for(int i=0;i<Math.Min(count,32);i++) if (!Visit(i,_entries.ReadSlot(i,true),ref holes)) return false;
            for(int i=32;i<count;i++) if (!Visit(i,_entries.ReadSlot(i,false),ref holes)) return false;'
    }elseif('B6' -in $flags){
        $native="int start=0; do { bool primary=start==0; int end=primary?Math.Min(count,32):count;
            for(int i=start;i<end;i++) { $read $visit }
            start=end; } while(start<count);"
    }elseif($flags -match '^B[34]$'){
        # Keep the managed byref to the field. A nested registration can replace its array.
        $status='B4' -in $flags
        $sig=if($status){'int'}else{'bool'}
        $extra=if($status){''}else{', ref bool holes'}
        $local=if($status){'bool holes=false;'}else{''}
        $stop=if($status){'-1'}else{'false'}
        $success=if($status){'holes ? 1 : 0'}else{'true'}
        $members=@"
        public bool Scan(int count, ref int threshold, ref bool holes)
        {
$(if($status){'
            var first = ScanPart(ref _handles, Math.Min(count, PRIMARY_CAPACITY), ref threshold);
            if (first < 0) return false;
            var next = count > PRIMARY_CAPACITY ? ScanPart(ref _overflow, count - PRIMARY_CAPACITY, ref threshold) : 0;
            holes = (first | next) != 0;
            return next >= 0;'}else{'
            return ScanPart(ref _handles, Math.Min(count, PRIMARY_CAPACITY), ref threshold, ref holes)
                && (count <= PRIMARY_CAPACITY || ScanPart(ref _overflow, count - PRIMARY_CAPACITY, ref threshold, ref holes));'})
        }

        $no
        private $sig ScanPart(ref WeakGCHandle<IRaiiGuard>[] slots, int length, ref int threshold$extra)
        {
            $local
            for (var i = 0; i < length; i++)
            {
                slots[i].TryGetTarget(out var guard);
                GC.KeepAlive(this);
                if (guard is null) { holes = true; continue; }
                var disposed = guard.IsDisposed;
                if (Volatile.Read(ref threshold) != int.MaxValue) return $stop;
                if (disposed) { slots[i].SetTarget(null!); holes = true; }
            }
            return $success;
        }
"@
        $native='if (!_entries.Scan(count,ref _compactionThreshold,ref holes)) return false;'
    }else{
        if('B5' -in $flags){
            $visit=$visit.Replace('_entries.Clear(i); holes=true;', 'ClearHole(i,ref holes);')
            $outer="$no private void ClearHole(int index,ref bool holes) { _entries.Clear(index); holes=true; }"
        }
        $outer+="$lf    $no private bool ScanPart(int start,int end,bool primary,ref bool holes) { for(int i=start;i<end;i++){ $read $visit } return true; }"
        $native='if(!ScanPart(0,Math.Min(count,32),true,ref holes) || (count>32 && !ScanPart(32,count,false,ref holes))) return false;'
    }
    $src=Swap $src $old "            var holes=false;`n            if (RuntimeFeature.IsDynamicCodeSupported) { $jit } else { $native }`n"
    if($members){
        $remove=Segment $src "        $yes`n        public IRaiiGuard? ReadSlot" '        public void Clear(int index)'
        $src=Swap $src $remove ($members+$lf+$lf)
    }
    if($outer){
        $anchor="    $no`n    private bool CompactLocked()"
        $src=Swap $src $anchor ("    $outer`n"+$anchor)
    }
}
$loop=Segment $src '    private bool GenericRange(' "    $no`n    private bool RangeScanAdd("
$body=$loop
if($flags -match '^C[1-4]$'){
    $old=Segment $loop '                    bool skip;' '                    if (!skip)'
    $state='if (State != RaiiGuardState.Active) return false;'
    $sync='guard is RaiiGuard.DeferredGuard<Action> sync'
    $async='guard is AsyncRaiiGuard.DeferredGuard<Func<ValueTask>> asyncGuard'
    $a="if ($sync) { $state skip=sync.IsDisposed; }"
    $b="if ($async) { $state skip=asyncGuard.IsDisposed; }"
    $bad='ThrowUnsupportedGuard(nameof(guards));'
    $generic="if(guard is not RaiiGuard) { if (guard is not AsyncRaiiGuard) $bad if (ReferenceEquals(guard,this)) { $state continue; } } $state skip=guard.IsDisposed;"
    if('C1' -in $flags){
        $generic="if (guard is not RaiiGuard) { if (guard is not AsyncRaiiGuard) goto Unsupported; if(ReferenceEquals(guard,this)) goto Self; } $state skip=guard.IsDisposed;"
        $mark="                        _count++;`n                    }"
        $body=Swap $body $mark "$mark continue; Self: $state continue; Unsupported: $bad"
    }
    if('C3' -in $flags){$a,$b=$b,$a}
    if('C4' -in $flags){
        $body+="    $no private bool ValidateOther(IRaiiGuard guard, out bool skip) { skip=true; $($generic.Replace('nameof(guards)','"guards"').Replace('continue;', 'return true;')) return true; }`n"
        $generic='if (!ValidateOther(guard,out skip)) return false;'
    }
    $replacement="bool skip; $a else $b else { $generic }"
    if('C2' -in $flags){
        $replacement="bool skip; if ($sync) { $state if(sync.IsDisposed) continue; goto Append; }
                    if ($async) { $state if(asyncGuard.IsDisposed) continue; goto Append; }
                    $generic if(skip) continue;"
        $body=Swap $body 'if (!skip)' 'Append:'
    }
    $body=Swap $body $old ("                    "+$replacement+$lf)
}
if('C5' -in $flags){
    $part=Segment $body '                        if (!_entries.ReuseAt(index, guard))' '                        _count++;'
    $body=Swap $body $part ($part.Replace('if (!_entries.ReuseAt(index, guard))','if (_entries.ReuseAt(index, guard)) { _count++; continue; }'))
}
if('D1' -in $flags){
    $part=Segment $src '                // Only the first live append' "            }`n`n#if NET10_0_OR_GREATER"
    $src=Swap $src $part "                GrowPrimary(index, remaining);`n"
    $src=Swap $src $overflow "        $no private void GrowPrimary(int index,int remaining) {`n$part        }`n$overflow"
}
if('D2' -in $flags){
    $body=$body.Replace('return false;', 'goto Stop;').Replace('return true;', 'return true; Stop: return false;')
}
if('D3' -in $flags){
    $part=Segment $body '                                if (!RangeScanAdd(' '                            else if (index >= INITIAL_COMPACTION_THRESHOLD)'
    $body=Swap $body $part "                                if (index < 0 || !CompactLocked()) return false; index=_count;`n                            }`n"
    $body=$body.Replace('else if (index >= INITIAL_COMPACTION_THRESHOLD)','if (index >= INITIAL_COMPACTION_THRESHOLD)').Replace('No scan ran, so this index still belongs to the overflow array.', 'Select the destination after any scan.')
    $remove=Segment $src "    $no`n    private bool RangeScanAdd(" "    $no`n    private bool OptimizedRange("
    $src=Swap $src $remove ''
}
if('D4' -in $flags){
    $src=Swap $src "$no`n        private void Grow(" "$yes`n        private void Grow("
    $src=Swap $src $overflow "        $no`n$overflow"
}
$src=Swap $src $loop $body
$src
