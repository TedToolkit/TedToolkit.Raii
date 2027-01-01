# Loaded in the FirstItem host with the frozen declarations shared by all policies.
$l2=& "$PSScriptRoot/L2.ps1"
$g5=& "$PSScriptRoot/../Registers/G5.ps1"
# Keep the original production comparison reproducible after the hot range study.
$original=Segment $l2 '    private bool GenericRange(' '    [MethodImpl(MethodImplOptions.NoInlining)]'
$m4loop=(Get-Content "$PSScriptRoot/../HotRange/M4.cs.txt" -Raw).TrimEnd()
$production=(Swap $l2 $original ($m4loop+$lf+$lf)).Replace('const int PRIMARY_CAPACITY = 32;', 'const int PRIMARY_CAPACITY = INITIAL_COMPACTION_THRESHOLD;')
$ids=@('Before','Twin','G5','G5Twin','Legacy','LegacyTwin','Package','Replica')+@(& "$PSScriptRoot/Policies.ps1")
function New-ReuseLoop([string]$id){
    $id=$id -replace '^Copy_',''
    if($id -in 'Before','Twin'){return $l2}
    if($id -in 'G5','G5Twin'){return $g5}
    if($id -in 'Legacy','LegacyTwin'){return $base}
    if($id -in 'Package','Replica'){if($env:RAII_FIRST_SCREEN){return $l2};return $production}
    if($id -in 'Audit','RaceM4','RaceMix31'){
        $candidate=if($id -eq 'RaceMix31'){'Mix31'}else{'M4'}
        $body=New-ReuseLoop $candidate
        $test='Audit'
        if($id -ne 'Audit'){
            $test='Race'
            $body=Swap $body 'if (_entries.TryReuse(index, guard)) { goto Added; }' 'if (_entries.TryReuse(index, guard)) { goto Added; } _afterMiss?.Invoke();'
        }
        $body=Swap $body '        if (index == _handles.Length)' @'
        if ((uint)index < (uint)_handles.Length && _handles[index].IsAllocated) throw new Exception("Overwrite");
        if (index == _handles.Length)
'@
        $body=Swap $body '        // Native AOT can discard OptimizedRange' @'
        if (Interlocked.Exchange(ref _checked, 1) == 0) CheckSlots();
        // Native AOT can discard OptimizedRange
'@
        $probe=(Get-Content "$PSScriptRoot/$test.cs.txt" -Raw).Replace('EXPECT_OVERWRITE',($candidate -eq 'Mix31').ToString().ToLowerInvariant())
        return Swap $body '    private bool GenericRange(' ($probe+$lf+'    private bool GenericRange(')
    }
    if($id -notin $ids){throw "No policy $id"}
    $mix=@{
        Mix27='M1 N1'; Mix28='M2 N1 P4'; Mix29='M3 N3'; Mix30='M4 N1'
        Mix31='M4 N3 P1'; Mix32='M4 N5 P2'; Mix33='M3 N1 P5'; Mix34='M4 N1 N3 P4'
    }
    $flags=if($mix.ContainsKey($id)){$mix[$id].Split(' ')}else{@($id)}
    $loop=Segment $l2 '    private bool GenericRange(' '    [MethodImpl(MethodImplOptions.NoInlining)]'
    $validation=Segment $loop '                    bool skip;' '                    if (!skip)'
    $append=Segment $loop '                    if (!skip)' ("                }"+$lf+'            }'+$lf+$lf+'            guards =')
    $state='if (State != RaiiGuardState.Active) return false;'
    $self="if (ReferenceEquals(guard, this)) { $state continue; }"
    $end=''
    if('N3' -in $flags){
        $self='if (ReferenceEquals(guard, this)) goto Self;'
        $end="continue; Self: $state continue;"
    }
    $sync="if (guard is RaiiGuard.DeferredGuard<Action> sync) { $state skip = sync.IsDisposed; }"
    $async="if (guard is AsyncRaiiGuard.DeferredGuard<Func<ValueTask>> asyncGuard) { $state skip = asyncGuard.IsDisposed; }"
    $other="if (guard is not RaiiGuard) { if (guard is not AsyncRaiiGuard) ThrowUnsupportedGuard(nameof(guards)); $self } $state skip = guard.IsDisposed;"
    $check="bool skip; $sync else $async else { $other }"
    if('N1' -in $flags){
        # Make the generic path fall through to the common append site.
        $check=($sync+' '+$async).Replace('skip = sync.IsDisposed;', 'if (sync.IsDisposed) continue; goto Append;').Replace('skip = asyncGuard.IsDisposed;', 'if (asyncGuard.IsDisposed) continue; goto Append;')
        $check+=' '+$other.Replace('skip = guard.IsDisposed;', 'if (guard.IsDisposed) continue; Append:')
    }
    if('N2' -in $flags){$check="bool skip; $async else $sync else { $other }"}
    if('N4' -in $flags){
        $check="bool skip; if (guard is RaiiGuard.DeferredGuard<Action> or AsyncRaiiGuard.DeferredGuard<Func<ValueTask>>) { $state skip = guard is RaiiGuard.DeferredGuard<Action> s ? s.IsDisposed : ((AsyncRaiiGuard.DeferredGuard<Func<ValueTask>>)guard).IsDisposed; } else { $other }"
    }
    if('N5' -in $flags){$check=$check.Replace('bool skip; ','') -replace 'skip = ([^;]+);','if ($1) continue;'}
    $read='int index = Volatile.Read(ref _count);'
    $test='(uint)index >= (uint)_compactionThreshold'
    $reuse='_entries.TryReuse(index, guard)'
    $add='_entries.Add(index, guard, chunk.Length - i);'
    $scan='if (index < 0 || !CompactLocked()) return false; index = _count;'
    $extra=''
    $body=$append.Trim().Substring('if (!skip)'.Length).Trim()
    if('P1' -in $flags){$body=$body.Replace('else if (!TryAppendLocked(guard, chunk.Length, i))','else if (!AppendAt(Volatile.Read(ref _count), guard, chunk.Length - i))')
        $extra=@"
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool AppendAt(int index, IRaiiGuard guard, int remaining)
    {
        if ($test) { $scan }
        if (!$reuse) _entries.Add(index, guard, remaining);
        _count++;
        return true;
    }
"@
    }
    if('P2' -in $flags){
        $extra=@'
    [MethodImpl(MethodImplOptions.NoInlining)]
    private int ScanForRange(int index) => index >= 0 && CompactLocked() ? _count : -1;
'@
        $scan='if ((index = ScanForRange(index)) < 0) return false;'
        $body="$read if ($test) { $scan } if (!$reuse) $add _count++;"
    }
    if('P3' -in $flags){
        $extra=@"
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool AppendAfterScan(int index, IRaiiGuard guard, int remaining)
    {
        $scan
        if (!$reuse) _entries.Add(index, guard, remaining);
        _count++;
        return true;
    }
"@
        $body="$read if ($test) { if (!AppendAfterScan(index, guard, chunk.Length-i)) return false; } else { if (!$reuse) $add _count++; }"
    }
    if('P4' -in $flags){
        $body="$read if ((uint)index < (uint)_compactionThreshold && $reuse) { _count++; continue; } if (!TryAppendLocked(guard,chunk.Length,i)) return false;"
    }
    if('P5' -in $flags){$body="$read if ($test) { $scan } if ($reuse) goto Added; $add Added: _count++;"}
    if('M1' -in $flags){$body=$body.Replace('(uint)count < (uint)_compactionThreshold && ','')}
    if($flags -match '^M[234]$'){
        $hit=if('P4' -in $flags){'_count++; continue;'}else{'goto Added;'}
        $post=if('M2' -in $flags){"if ($reuse) goto Added;"}else{''}
        $retry=''
        if('M3' -in $flags){
            $retry='Retry:'
            $post='if ((uint)index < INITIAL_COMPACTION_THRESHOLD) goto Retry;'
        }
        $reload=if('P1' -in $flags){'index = Volatile.Read(ref _count);'}else{''}
        $body="$read $retry if ($reuse) { $hit } $reload if ($test) { $scan $post } $add Added: _count++;"
        if('P5' -in $flags){$body="$read $retry if (!$reuse) { if ($test) { $scan $post } $add } _count++;"}
        if('P1' -in $flags){$extra=''}
        if('P4' -in $flags -and !$post){$body=$body.Replace('Added: ','')}
    }
    $code=if('N1' -in $flags -or 'N5' -in $flags){"{ $body }"}else{"if (!skip) { $body }"}
    $next=Swap $loop $validation ("                    "+$check+$lf)
    $next=Swap $next $append ("                    "+$code+' '+$end+$lf)
    if($extra){$next+=$extra+$lf+$lf}
    return Swap $l2 $loop $next
}
if($env:RAII_FIRST_SINGLE){
    $single=New-ReuseLoop $env:RAII_FIRST_SINGLE
    $ids=@('Package')
    Write-Body Package $single
    Write-Dispatch -Single
}else{
    foreach($key in $ids){Write-Body $key (New-ReuseLoop $key)}
    Write-Body Development (Read-Body '../../Recovery/Variants/Development.cs.txt')
    Write-Dispatch
}
