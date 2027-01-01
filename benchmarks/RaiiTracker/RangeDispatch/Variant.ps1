# Scoped to generated benchmark sources. No policy switch survives in the timed loop.
param([Parameter(Mandatory)][string]$Policy)
$recipes=@{
    Mix59='A1 A2'; Mix60='A1 A2 B3'; Mix61='A5 B2'
    Mix62='A1 A2 C1'; Mix63='A1 A2 C2'; Mix64='A1 A2 C3 C4'
    Mix65='A1 A2 B3 C3 C5'; Mix66='A1 A2 C3 C4 D1'
    Mix67='A1 A2 C3 C4 D3'; Mix68='A1 A2 C3 C4 D4 D5'
    Fuse='A1 A2'; FuseCold='A1 A2'; FuseOverflow='A1 A2'; FuseCompact='A1 A2 D4 D5'
    FuseInline='A1 A2'
    FuseTail='A1 A2'; FuseTailInline='A1 A2'
}
if(!$recipes.ContainsKey($Policy) -and $Policy -notin (& "$PSScriptRoot/Policies.ps1")){throw $Policy}
$flags=if($recipes.ContainsKey($Policy)){$recipes[$Policy].Split(' ')}else{@($Policy)}
$src=$mix52
$no='    [MethodImpl(MethodImplOptions.NoInlining)]'
$yes='    [MethodImpl(MethodImplOptions.AggressiveInlining)]'
$range='    private bool GenericRange('
$end="$no`n    private bool OptimizedRange("
$loop=Segment $src $range $end
$native=$loop
$add='_entries.Add(index, guard, chunk.Length - i);'
$primary=$add.Replace('.Add(','.AddPrimary(')
$spill='_entries.AddOverflow(index - INITIAL_COMPACTION_THRESHOLD, guard);'
$test='(uint)index >= (uint)_compactionThreshold'
if('A1' -in $flags){
    # Keep the new scan and restore only the SplitLocal loop and scan entry.
    $native=Segment $split $range $end
}
if('A2' -in $flags -or 'B1' -in $flags){
    # Fold WritePrimary into Add. B1 also removes the direct overflow entry.
    $remove=Segment $src '            // Inline the write into this JIT miss path.' '            if (index == 0 && _handles.Length == 0)'
    $src=Swap $src $remove ''
    if('B1' -in $flags){
        $start=Segment $native '                            else if (index >= INITIAL_COMPACTION_THRESHOLD)' '                        _count++;'
        $native=Swap $native $start "                            else { $add }`n                        }`n`n"
    }else{$native=$native.Replace($primary,$add)}
}
if('A3' -in $flags){
    $old=Segment $native '                            else if (index >= INITIAL_COMPACTION_THRESHOLD)' '                        _count++;'
    $native=Swap $native $old "                            else { _entries.AddMiss(index,guard,chunk.Length-i); }`n                        }`n"
    $anchor='        public void AddOverflow(int index, IRaiiGuard guard)'
    $src=Swap $src $anchor @"
    $no
        public void AddMiss(int index, IRaiiGuard guard, int remaining)
        {
            if (index < PRIMARY_CAPACITY) AddPrimary(index,guard,remaining);
            else AddOverflow(index-PRIMARY_CAPACITY,guard);
        }
$anchor
"@
}
if('A4' -in $flags -or 'A6' -in $flags){
    $old=Segment $native '                        if (!_entries.ReuseAt' '                        _count++;'
    $scan=Segment $native "$no`n    private bool RangeScanAdd(" '        _entries.Add(_count, guard, remaining);'
    if('A4' -in $flags){
        $native=Swap $native $old "                        if (!_entries.ReuseAt(index,guard) && !RangeScanAdd(index,guard,chunk.Length-i)) return false;`n"
        $native=Swap $native $scan @"
$no
    private bool RangeScanAdd(int index, IRaiiGuard guard, int remaining)
    {
        if ($test)
        {
            if (index < 0 || !CompactLocked()) return false;
            index = _count;
        }
"@
        $native=Swap $native '_entries.Add(_count, guard, remaining);' "`n        _entries.Add(index, guard, remaining);"
    }else{
        $native=Swap $native $old @"
                        if (!_entries.ReuseAt(index, guard))
                        {
                            if ($test && (index = ScanIndex(index)) < 0) return false;
                            $add
                        }

"@
        $native=$native.Substring(0,$native.IndexOf("$no`n    private bool RangeScanAdd("))+"$no`n    private int ScanIndex(int index) => index >= 0 && CompactLocked() ? _count : -1;`n`n"
    }
}
if('A5' -in $flags){
    $old=Segment $native '                            if ((uint)index >= (uint)_compactionThreshold)' '                        _count++;'
    $native=Swap $native $old @"
                            if ((uint)index < INITIAL_COMPACTION_THRESHOLD) { $primary }
                            else if ($test) { if (!RangeScanAdd(index,guard,chunk.Length-i)) return false; }
                            else { $spill }
                        }

"@
}
if('B2' -in $flags){
    # The JIT general writer owns the body. AOT moves its guard into the wrapper.
    $header=Segment $src '            // Inline the write into this JIT miss path.' '            if (index == 0 && _handles.Length == 0)'
    $src=Swap $src $header ''
    $point="$yes`n        public bool ReuseAt("
    $src=Swap $src $point "$no`n        public void AddPrimary(int index, IRaiiGuard guard, int remaining) => Add(index,guard,remaining);`n`n    $point"
}
if('B3' -in $flags){
    $grow=Segment $src '                // Allow a short spill' "            }`n`n#if NET10_0_OR_GREATER"
    $src=Swap $src $grow "                if (RuntimeFeature.IsDynamicCodeSupported) Grow(index);`n                else ResizeOverflow(index);`n"
    $point='        public void AddOverflow(int index, IRaiiGuard guard)'
    $src=Swap $src $point @"
    $no
        private void Grow(int index) => ResizeOverflow(index);
    $yes
        private void ResizeOverflow(int index)
        {
$grow        }
$point
"@
}
if('B4' -in $flags){
    $old="$no`n        public void Add("
    $src=Swap $src $old ($old.Replace('Options.NoInlining','Options.NoInlining | MethodImplOptions.AggressiveOptimization'))
}
if('B5' -in $flags){
    $old=Segment $src '            // Inline the write into this JIT miss path.' '            if (index == 0 && _handles.Length == 0)'
    $src=Swap $src $old ''
    $native=Swap $native $primary $add
    $src=Swap $src '_entries.Add(index, guard, length - position);' @'
if (RuntimeFeature.IsDynamicCodeSupported && index >= INITIAL_COMPACTION_THRESHOLD)
                _entries.AddOverflow(index - INITIAL_COMPACTION_THRESHOLD, guard);
            else
                _entries.Add(index, guard, length - position);
'@
}
if($flags -match '^D'){
    $d=@($flags)|Where-Object {$_ -match '^D'}
    # Reuse the checked validation transformations from the layout study.
    $policyId=if('D1' -in $d){'C1'}elseif('D2' -in $d){'C2'}elseif('D3' -in $d){'C4'}else{'C3'}
    $reference=& "$study/Variant.ps1" $policyId
    $before=Segment $native '                    bool skip;' '                        // Read once after the getter.'
    $after=Segment $reference '                    bool skip;' '                        // Read once after the getter.'
    $native=Swap $native $before $after
    if('D1' -in $d){
        $point="                        _count++;`n                    }"
        $native=Swap $native $point (Segment $reference $point "`n                }`n            }")
    }
    if('D3' -in $d){
        $native+=Segment $reference "$no private bool ValidateOther(" "$no`n    private bool RangeScanAdd("
    }
    if('D4' -in $d){
        $point=Segment $native '                    bool skip;' '                        // Read once after the getter.'
        $native=Swap $native $point @'
                    bool skip;
                    if (guard is RaiiGuard.DeferredGuard<Action> sync)
                    {
                        if (State != RaiiGuardState.Active) return false;
                        skip = sync.IsDisposed;
                    }
                    else if (guard is AsyncRaiiGuard.DeferredGuard<Func<ValueTask>> asyncGuard)
                    {
                        if (State != RaiiGuardState.Active) return false;
                        skip = asyncGuard.IsDisposed;
                    }
                    else
                    {
                        if (guard is not RaiiGuard and not AsyncRaiiGuard) ThrowUnsupportedGuard(nameof(guards));
                        if (State != RaiiGuardState.Active) return false;
                        skip = ReferenceEquals(guard, this) || guard.IsDisposed;
                    }
                    if (!skip)
                    {

'@
    }
    if('D5' -in $d){
        if('D4' -notin $d){$native=$loop}
        $part=Segment $native $range "$no`n    private bool RangeScanAdd("
        $native=Swap $native $part ($part.Replace('return false;', 'goto Stop;').Replace('return true;', 'return true; Stop: return false;'))
    }
}
$src=Swap $src $loop $native
if($flags -match '^C'){
    # Only the JIT batch loop changes. Keep scalar and suffix callers independent.
    $reuse=if($flags -match '^C[23]$'){'ReuseAt'}else{'TryReuse'}
    $old='                    if (!skip && !TryAppendLocked(guard, chunk.Length, index))'
    $point="$yes`n    private bool TryAppendLocked("
    $src=Swap $src $old ($old.Replace('TryAppendLocked','AppendRangeLocked'))
    $miss='if (index < 0 || !CompactLocked()) return false; index = _count;'
    $helper=''
    $write='_entries.Add(index, guard, length - position);'
    $fallback="if ($test) { $miss } $write"
    if('C4' -in $flags){
        $helper=@"
$no
    private bool AppendMiss(int index, IRaiiGuard guard, int remaining)
    {
        if ($test)
        {
            if (index < 0 || !CompactLocked()) return false;
            index = _count;
        }

        _entries.Add(index, guard, remaining);
        return true;
    }

"@
        $fallback='if (!AppendMiss(index, guard, length - position)) return false;'
    }
    $body="if (!_entries.$reuse(index, guard)) { $fallback }"
    if($Policy -eq 'C2' -or $Policy -eq 'Mix63'){
        $body="if ($test) { $miss } if (!_entries.$reuse(index,guard)) { $write }"
    }
    if('C5' -in $flags){
        $body="if (_entries.$reuse(index,guard)) { _count++; return true; } $fallback"
    }
    $src=Swap $src $point @"
$yes
    private bool AppendRangeLocked(IRaiiGuard guard, int length, int position)
    {
        var index = Volatile.Read(ref _count);
        $body
        _count++;
        return true;
    }

$helper
$point
"@
}
if($Policy.StartsWith('Fuse')){
    $src=& "$PSScriptRoot/Fuse.ps1" $src $Policy
}
$src
