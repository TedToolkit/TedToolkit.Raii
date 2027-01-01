param([string]$Policy)
$mix=@{
    Mix35='Q2 R1'; Mix36='Q3 R2'; Mix37='Q4 R2'; Mix38='Q2 R2 S1'
    Mix39='Q3 R2 S1 S3'; Mix40='Q5 R3 S4'; Mix41='T1 R2 S1'; Mix42='T2 R2 S3 S5'
    Slice='S1 S3'; LocalHead='Q4 S1'; LocalSlice='Q4 S1 S3'
    SplitLocal='Q4 R5'; SplitSlice='Q4 R5 S1 S3'; InlineSplit='Q4 Separate S1 S3'
}
if(!$mix.ContainsKey($Policy) -and $Policy -notin (& "$PSScriptRoot/Policies.ps1")){throw $Policy}
$flags=if($mix.ContainsKey($Policy)){$mix[$Policy].Split(' ')}else{@($Policy)}
$range=Segment $m4 '    private bool GenericRange(' '    [MethodImpl(MethodImplOptions.NoInlining)]'
$loop=$range
$extra=''
$helper=''
$read='int index = Volatile.Read(ref _count);'
$hit='_entries.TryReuse(index, guard)'
$use=''
$scan='if (index < 0 || !CompactLocked()) return false; index = _count;'
$add='_entries.Add(index, guard, chunk.Length - i);'
$threshold='(uint)index >= (uint)_compactionThreshold'
if($flags -match '^[QT]|^R[12]$'){
    # All address variants keep the unsigned guard. A negative count is never dereferenced.
    $type='WeakGCHandle<IRaiiGuard>'
    $pos='index'
    $arg='int index'
    $call='index'
    if('Q1' -in $flags){$arg='uint index'; $call='(uint)index'}
    if('Q2' -in $flags){$arg='nuint index'; $call='(nuint)(uint)index'}
    $bounds=if($arg -eq 'int index'){'(uint)index < (uint)handles.Length'}else{'index < (uint)handles.Length'}
    $entry='handles[index]'
    if('Q3' -in $flags){$pos='(uint)index';$entry="handles[$pos]"}
    if('T1' -in $flags){$entry='Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(handles), index)'}
    if('T2' -in $flags){$entry='Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(handles), (nuint)(uint)index)'}
    if('T3' -in $flags){$entry='Unsafe.Add(ref MemoryMarshal.GetReference(handles.AsSpan()), index)'}
    $local=''
    if('Q4' -in $flags -or 'T4' -in $flags){$local="var handle = $entry;"; $entry='handle'}
    if('Q5' -in $flags -or 'T3' -in $flags){$local="ref var handle = ref $entry;"; $entry='handle'}
    $head='[MethodImpl(MethodImplOptions.AggressiveInlining)]'
    if('R1' -in $flags){
        $helper="$head public $type Lookup($arg) { var handles = _handles; return $bounds ? $entry : default; }"
        $read+=" var slot = _entries.Lookup($call);"
        $hit='slot.IsAllocated'
        $use='slot.SetTarget(guard);'
    }elseif('R2' -in $flags){
        $helper="$head public bool Lookup($arg, out $type slot) { var handles = _handles; if ($bounds) { $local slot = $entry; return slot.IsAllocated; } slot = default; return false; }"
        $hit="_entries.Lookup($call, out var slot)"
        $use='slot.SetTarget(guard);'
    }else{
        $set="$entry.SetTarget(guard);"
        if('T4' -in $flags){$set='SetWeakTarget(handle, guard);';$helper="$head private static void SetWeakTarget($type handle, IRaiiGuard guard) => handle.SetTarget(guard);"}
        $helper+="$head public bool ReuseAt($arg, IRaiiGuard guard) { var handles = _handles; if (!($bounds)) return false; $local if (!$entry.IsAllocated) return false; $set return true; }"
        $hit="_entries.ReuseAt($call, guard)"
    }
}
if('R4' -in $flags){
    $extra='    [MethodImpl(MethodImplOptions.NoInlining)] private int RangeScan(int index) => index >= 0 && CompactLocked() ? _count : -1;'
    $scan='index = RangeScan(index); if (index < 0) return false;'
}
$miss="if ($threshold) { $scan } $add"
if('Separate' -in $flags){$miss="if ($threshold) { $scan $add } else { $add }"}
if('R5' -in $flags){
    $extra="    [MethodImpl(MethodImplOptions.NoInlining)] private bool RangeScanAdd(int index, IRaiiGuard guard, int remaining) { $scan _entries.Add(index, guard, remaining); return true; }"
    $miss="if ($threshold) { if (!RangeScanAdd(index, guard, chunk.Length-i)) return false; } else { $add }"
}
$append="$read if (!($hit)) { $miss }"
if($use){$append+=" else { $use }"}
$append+=' _count++;'
if('R3' -in $flags){$append="$read if (!($hit)) goto Miss; Added: _count++; continue; Miss: $miss goto Added;"}
if($flags -match '^[QRT]'){
    $old=Segment $loop '                        // Read once' ('                    }'+$lf+'                }'+$lf+'            }'+$lf+$lf+'            guards =')
    $loop=Swap $loop $old ('                        '+$append+$lf)
}
$chunk='var chunk = guards[..Math.Min(guards.Length, 32)];'
$advance='guards = guards[chunk.Length..];'
if('S1' -in $flags){$loop=Swap $loop $chunk 'var chunk = guards.Length <= 32 ? guards : guards[..32];'}
if('S2' -in $flags){
    $loop=Swap $loop $chunk 'var chunk = guards; if (guards.Length > 32) { chunk = guards[..32]; guards = guards[32..]; } else guards = default;'
    $loop=Swap $loop $advance ''
}
if('S3' -in $flags){$loop=Swap $loop $advance 'if (guards.Length <= 32) break; guards = guards[32..];'}
if('S4' -in $flags){
    $loop=$loop.Replace('return false;', 'goto Rejected;')
    $loop=Swap $loop '        return true;' ('        return true;'+$lf+'        Rejected: return false;')
}
if('S5' -in $flags){
    $loop=$loop.Replace('bool skip;', '').Replace('skip = sync.IsDisposed;', 'if (sync.IsDisposed) continue; goto Append;').Replace('skip = asyncGuard.IsDisposed;', 'if (asyncGuard.IsDisposed) continue; goto Append;').Replace('skip = guard.IsDisposed;', 'if (guard.IsDisposed) continue;').Replace('if (!skip)','Append:')
}
$result=Swap $m4 $range ($loop+$extra+$lf)
if($helper){$result=Swap $result '        public void Clear(int index)' ('        '+$helper+$lf+'        public void Clear(int index)')}
$result
