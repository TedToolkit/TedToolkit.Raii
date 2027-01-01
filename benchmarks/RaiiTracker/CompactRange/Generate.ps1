# Loaded by FirstItem/Native/Generate.ps1. All changes are local to the non-dynamic range loop.
$frozen=(Get-Content "$PSScriptRoot/C4.cs.txt" -Raw).ReplaceLineEndings("$lf")
$live=(Get-Content "$PSScriptRoot/../../../src/TedToolkit.Raii/RaiiTracker.cs" -Raw).ReplaceLineEndings("$lf")
$policies=@(& "$PSScriptRoot/Policies.ps1")
$ids=@('Before','Twin','Legacy','Package','Replica')+$policies

function New-CompactRange([string]$id){
    # Independent builds of a finalist use the same generated class name and call sites.
    $id=$id -replace '^Copy_',''
    if($id -notin $ids -and $id -notin 'Direct','Lean'){throw "Unknown policy $id"}
    if($id -in 'Before','Twin'){return $frozen}
    if($id -eq 'Legacy'){return $base}
    if($id -in 'Package','Replica'){if($env:RAII_FIRST_SCREEN){return $frozen};return $live}
    $mix=@{
        Direct='F2 G5'; Lean='E3 F2 G5'
        Mix11='E1 F1'; Mix12='E3 F2'; Mix13='E3 F1 F2'; Mix14='E3 G1 G3'
        Mix15='E3 F3'; Mix16='E3 F1 G4'; Mix17='E3 F2 H3'; Mix18='E3 F1 F2 G3 G5'
    }
    $flags=if($mix.ContainsKey($id)){$mix[$id].Split(' ')}else{@($id)}
    $src=$frozen
    $loop=Segment $src '    private bool GenericRange(' '    [MethodImpl(MethodImplOptions.NoInlining)]'
    $start=Segment $loop '                    bool skip;' '                    if (!skip)'
    $tail=Segment $loop '                    if (!skip)' '                    processedCount++;'
    $state='if (State != RaiiGuardState.Active) return false;'
    $check='if (guard is not RaiiGuard and not AsyncRaiiGuard) ThrowUnsupportedGuard(nameof(guards));'
    $sync='guard is RaiiGuard.DeferredGuard<Action> sync'
    $async='guard is AsyncRaiiGuard.DeferredGuard<Func<ValueTask>> asyncGuard'
    $locals=''
    $helpers=''
    $next=$loop
    $generic="$check $state skip = ReferenceEquals(guard, this) || guard.IsDisposed;"
    if('F1' -in $flags){
        $generic=@"
bool synchronous = guard is RaiiGuard;
if (!synchronous && guard is not AsyncRaiiGuard) ThrowUnsupportedGuard(nameof(guards));
$state
skip = (!synchronous && ReferenceEquals(guard, this)) || guard.IsDisposed;
"@
    }
    $left="$sync) { $state skip = sync.IsDisposed; }"
    $right="$async) { $state skip = asyncGuard.IsDisposed; }"
    $body="if ($left else if ($right else { $generic }"
    if('F3' -in $flags){
        $body="if ($left else if (guard is RaiiGuard) { $state skip = guard.IsDisposed; } else if ($right else { if (guard is not AsyncRaiiGuard) ThrowUnsupportedGuard(nameof(guards)); $state skip = ReferenceEquals(guard, this) || guard.IsDisposed; }"
    }
    if('F4' -in $flags){$body="if ($right else if ($left else { $generic }"}
    if('F5' -in $flags){
        $body=@"
var sync = guard as RaiiGuard.DeferredGuard<Action>;
var asyncGuard = sync is null ? guard as AsyncRaiiGuard.DeferredGuard<Func<ValueTask>> : null;
if (sync is not null || asyncGuard is not null)
{
    $state
    skip = sync is not null ? sync.IsDisposed : asyncGuard!.IsDisposed;
}
else { $generic }
"@
    }
    if('F6' -in $flags){
        $body="if ($left else if ($right else if (!ValidateOther(guard, out skip)) return false;"
        $helpers=@'
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool ValidateOther(IRaiiGuard guard, out bool skip)
    {
        if (guard is not RaiiGuard and not AsyncRaiiGuard) ThrowUnsupportedGuard("guards");
        skip = false;
        if (State != RaiiGuardState.Active) return false;
        skip = ReferenceEquals(guard, this) || guard.IsDisposed;
        return true;
    }
'@
    }
    if('G1' -in $flags){
        $body=@"
var sync = guard as RaiiGuard.DeferredGuard<Action>;
var asyncGuard = sync is null ? guard as AsyncRaiiGuard.DeferredGuard<Func<ValueTask>> : null;
if (sync is null && asyncGuard is null) { $check }
$state
skip = sync is not null ? sync.IsDisposed : asyncGuard is not null ? asyncGuard.IsDisposed : ReferenceEquals(guard, this) || guard.IsDisposed;
"@
    }
    if('G2' -in $flags){
        $body="if (State != RaiiGuardState.Active) { $check return false; } "+$body.Replace($state,'')
    }
    if($flags -match '^H'){
        $kind=$flags|Where-Object {$_ -like 'H*'}
        $threshold=if($kind -eq 'H2'){4}elseif($kind -eq 'H3'){1}else{2}
        $span=if($kind -eq 'H3'){4}else{8}
        $gate=if($kind -eq 'H4'){' && chunk.Length - i >= 5'}else{''}
        $locals='int misses = 0, resume = 0;'
        $body=@"
if (i >= resume && $sync) { misses = 0; $state skip = sync.IsDisposed; }
else if (i >= resume && $async) { misses = 0; $state skip = asyncGuard.IsDisposed; }
else
{
    if (i >= resume && ++misses >= $threshold$gate) { resume = i + $span + 1; misses = 0; }
    $generic
}
"@
    }
    $advance='processedCount++;'
    $decl='bool skip;'
    $append=$tail
    if('E1' -in $flags){
        $append=@'
if (!skip)
{
    int index = Volatile.Read(ref _count);
    if ((uint)index >= (uint)_compactionThreshold)
    {
        if (!TryAppendLocked(guard, chunk.Length, i)) return false;
    }
    else
    {
        if (!_entries.TryReuse(index, guard)) _entries.Add(index, guard, chunk.Length - i);
        _count++;
    }
}
'@
    }
    if('E2' -in $flags){
        $append=@'
if (!skip)
{
    int index = Volatile.Read(ref _count);
    if ((uint)index < (uint)_compactionThreshold)
    {
        if (!_entries.TryReuse(index, guard)) _entries.Add(index, guard, chunk.Length - i);
        _count++;
    }
    else if (!AppendAfterScan(index, guard, chunk.Length - i)) return false;
}
'@
        $helpers=@'
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool AppendAfterScan(int index, IRaiiGuard guard, int remaining)
    {
        if (index < 0 || !CompactLocked()) return false;
        index = _count;
        if (!_entries.TryReuse(index, guard)) _entries.Add(index, guard, remaining);
        _count++;
        return true;
    }
'@
    }
    if('E3' -in $flags){
        $append=@'
if (!skip)
{
    int index = Volatile.Read(ref _count);
    if ((uint)index >= (uint)_compactionThreshold)
    {
        if (index < 0 || !CompactLocked()) return false;
        index = _count;
    }
    if (!_entries.TryReuse(index, guard)) _entries.Add(index, guard, chunk.Length - i);
    _count++;
}
'@
    }
    if('E4' -in $flags){
        $append=@'
if (!skip)
{
    int index = Volatile.Read(ref _count);
    if ((uint)index >= (uint)_compactionThreshold || !_entries.TryReuse(index, guard))
    {
        if ((uint)index < (uint)_compactionThreshold) _entries.Add(index, guard, chunk.Length - i);
        else
        {
            if (index < 0 || !CompactLocked()) return false;
            index = _count;
            if (!_entries.TryReuse(index, guard)) _entries.Add(index, guard, chunk.Length - i);
        }
    }
    _count++;
}
'@
    }
    if('E5' -in $flags -or 'G4' -in $flags){
        $helpers=@'
    [MethodImpl(MethodImplOptions.NoInlining)]
    private int ScanForAppend(int index) => index >= 0 && CompactLocked() ? _count : -1;
'@
        if('E5' -in $flags){
            $append=@'
if (!skip)
{
    int index = Volatile.Read(ref _count);
    if ((uint)index >= (uint)_compactionThreshold && (index = ScanForAppend(index)) < 0) return false;
    if (!_entries.TryReuse(index, guard)) _entries.Add(index, guard, chunk.Length - i);
    _count++;
}
'@
        }elseif('E3' -in $flags){
            $append=$append.Replace('if (index < 0 || !CompactLocked()) return false;','index = ScanForAppend(index);').Replace('index = _count;', 'if (index < 0) return false;')
        }else{
            $helpers=@'
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool AppendFallback(IRaiiGuard guard, int length, int position) => TryAppendLocked(guard, length, position);
'@
            $append=$append.Replace('TryAppendLocked(', 'AppendFallback(')
        }
    }
    if('G3' -in $flags){
        if('E3' -in $flags){
            $append=$append.Replace('if (!_entries.TryReuse(index, guard)) _entries.Add(index, guard, chunk.Length - i);',
                'if (_entries.TryReuse(index, guard)) goto Added; _entries.Add(index, guard, chunk.Length - i); Added:')
        }else{
            $append=$append.Replace('_count++;','goto Added;').Replace('else if (!TryAppendLocked(guard, chunk.Length, i))', 'else if (!AppendMiss(guard, chunk.Length - i))')
            $append=$append.Replace('                    }'+$lf+$lf,'                    Added: _count++;'+$lf+'                    }'+$lf+$lf)
            if(!$append.Contains('Added:')){throw 'G3 label'}
            $helpers=@'
    private bool AppendMiss(IRaiiGuard guard, int remaining)
    {
        int index = Volatile.Read(ref _count);
        if ((uint)index >= (uint)_compactionThreshold)
        {
            if (index < 0 || !CompactLocked()) return false;
            index = _count;
        }
        if (!_entries.TryReuse(index, guard)) _entries.Add(index, guard, remaining);
        return true;
    }
'@
        }
    }
    if('G5' -in $flags){
        $next=Swap $next 'i < chunk.Length; i++)' 'i < chunk.Length; i++, processedCount++)'
        $advance=''
    }
    if($id -eq 'Lean'){
        $append='if (!skip) { if (!TryAppendLocked(guard, chunk.Length, i)) return false; }'
    }
    if('F2' -in $flags){
        $decl=''
        $skip=if('G5' -in $flags){'continue;'}else{'goto Accepted;'}
        $body=$body -replace 'skip = ([^;]+);', ('if ($1) '+$skip)
        $append=$append.Replace('if (!skip)','')
        if($advance){$advance='Accepted: '+$advance}
    }
    $next=Swap $next $start ("                    $decl $body"+$lf)
    $next=Swap $next $tail ("                    $append"+$lf)
    $next=Swap $next '                    processedCount++;' ("                    "+$advance)
    if($locals){$next=Swap $next '                for (var i' ("                $locals"+$lf+'                for (var i')}
    if($helpers){$next+=$helpers+$lf+$lf}
    Swap $src $loop $next
}

if($env:RAII_FIRST_SINGLE){
    $single=New-CompactRange $env:RAII_FIRST_SINGLE
    $ids=@('Package')
    Write-Body Package $single
    Write-Dispatch -Single
}else{
    foreach($key in $ids){Write-Body $key (New-CompactRange $key)}
    Write-Body Development (Read-Body '../../Recovery/Variants/Development.cs.txt')
    Write-Dispatch
}
