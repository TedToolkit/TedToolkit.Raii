#requires -Version 7.2
param([string]$Destination)
$ErrorActionPreference='Stop'
$dir=(New-Item -Type Directory -Force $Destination).FullName
$lf=[char]10
function Read-Body($file){(Get-Content "$PSScriptRoot/$file" -Raw).ReplaceLineEndings("$lf")}
. "$PSScriptRoot/../../LifetimeCost/Native/Shared.ps1"
$base=Read-Body 'Mix1.cs.txt'
if($env:RAII_HOT -eq '1'){
    . "$PSScriptRoot/../../HotRange/Generate.ps1"
    return
}
if($env:RAII_REUSE -eq '1'){
    . "$PSScriptRoot/../../SlotReuse/Generate.ps1"
    return
}
if($env:RAII_REGISTERS -eq '1'){
    . "$PSScriptRoot/../../Registers/Generate.ps1"
    return
}
if($env:RAII_COMPACT -eq '1'){
    . "$PSScriptRoot/../../CompactRange/Generate.ps1"
    return
}

function Set-Rent($s,$variant){
    $old=Segment $s '            if (index == 0 && _handles.Length == 0)' '            if (index == _handles.Length)'
    $helpers=''
    $body=$old
    if($variant -eq 'A4'){
        $s=Swap $s 'var capacity = index == 0 ? PrimarySize(remaining) : index * 2;' 'var capacity = index * 2;'
        $body=$body.Replace('                if (TryReuse(index, guard))',@'
                if (_handles.Length == 0)
                {
                    Array.Resize(ref _handles, PrimarySize(remaining));
                }
                else if (TryReuse(index, guard))
'@)
    }elseif($variant -eq 'A5'){
        $s=Swap $s 'var capacity = index == 0 ? PrimarySize(remaining) : index * 2;' 'var capacity = index * 2;'
        $helpers=@'
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void Initialize(IRaiiGuard guard, int remaining)
        {
            _cache ??= new();
            (_handles, _cache._handles) = (_cache._handles, _handles);
            if (TryReuse(0, guard)) return;
            if (_handles.Length == 0) Array.Resize(ref _handles, PrimarySize(remaining));
            _handles[0] = new(guard, trackResurrection: false);
        }
'@
        $body=@'
            if (index == 0 && _handles.Length == 0)
            {
                Initialize(guard, remaining);
                return;
            }
'@
    }else{
        $action=if($variant -in 'A2','A23'){@'
            var handles = _handles;
            if (handles.Length == 0 || !handles[0].IsAllocated) return false;
            handles[0].SetTarget(guard);
            return true;
'@}else{'            return TryReuse(0, guard);'}
        $helpers=@"
        [MethodImpl(MethodImplOptions.NoInlining)]
        public bool TryRentPrimary(IRaiiGuard guard)
        {
            _cache ??= new();
            (_handles, _cache._handles) = (_cache._handles, _handles);
$action
        }
"@
        $body='            if (index == 0 && _handles.Length == 0 && TryRentPrimary(guard)) return;'
        if($variant -in 'A3','A23'){
            $body=''
            $helpers="        public bool Empty => _handles.Length == 0;$lf$lf"+$helpers
            $s=Swap $s 'if (!_entries.TryReuse(index, guard))' @'
if (!_entries.TryReuse(index, guard) &&
            !(index == 0 && _entries.Empty && _entries.TryRentPrimary(guard)))
'@
        }
    }
    $s=Swap $s $old ($body.TrimEnd()+"$lf$lf")
    if($helpers){$anchor='        public void Clear(int index)';$s=Swap $s $anchor ($helpers+"$lf$lf"+$anchor)}
    $s
}

function Set-Append($s,$id){
    $cond='        if ((uint)index >= (uint)_compactionThreshold)'
    $after="    [MethodImpl(MethodImplOptions.NoInlining)]$lf    private bool CompactLocked()"
    $start='        if (!_entries.TryReuse(index, guard))'
    $branch=Segment $s $cond $start
    $hot=Segment $s $start $after
    switch($id){
        B1 {
            $s=Swap $s $branch @'
        if ((uint)index < (uint)_compactionThreshold)
        {
            if (_entries.TryReuse(index, guard))
            {
                _count++;
                return true;
            }
            _entries.Add(index, guard, length - position);
            _count++;
            return true;
        }
        if (index < 0 || !CompactLocked()) return false;
        index = _count;
'@
            $s
        }
        B2 {
            $helper=@'
        if ((uint)index >= (uint)_compactionThreshold)
        {
            index = Prepare(index);
            if (index < 0) return false;
        }

'@
            $s=Swap $s $branch $helper
            Swap $s $after (@'
    [MethodImpl(MethodImplOptions.NoInlining)]
    private int Prepare(int index) => index >= 0 && CompactLocked() ? _count : -1;

'@+$lf+$after)
        }
        B5 {
            Swap $s $hot (@'
        if (_entries.TryReuse(index, guard))
        {
            _count++;
            return true;
        }
        _entries.Add(index, guard, length - position);
        _count++;
        return true;
    }
'@+"$lf$lf")
        }
        D4 {
            Swap $s "    [MethodImpl(MethodImplOptions.AggressiveInlining)]$lf    private bool TryAppendLocked" "    [MethodImpl(MethodImplOptions.NoInlining)]$lf    private bool TryAppendLocked"
        }
        D5 {
            $s=Swap $s $branch @'
        if ((uint)index >= (uint)_compactionThreshold)
            return AppendAfterScan(index, guard, length - position);

'@
            Swap $s $after (@'
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool AppendAfterScan(int index, IRaiiGuard guard, int remaining)
    {
        if (index < 0 || !CompactLocked()) return false;
        index = _count;
        if (!_entries.TryReuse(index, guard)) _entries.Add(index, guard, remaining);
        _count++;
        return true;
    }
'@+"$lf$lf"+$after)
        }
    }
}

function Set-Generic($s,$kind,[switch]$Merged){
    $generic=Segment $s '    private bool GenericRange(' '    [MethodImpl(MethodImplOptions.NoInlining)]'
    $old=Segment $generic '                    if (guard is not RaiiGuard' "                }$lf            }$lf$lf            guards ="
    $helpers=''
    $normal=@'
                    if (guard is not RaiiGuard and not AsyncRaiiGuard) ThrowUnsupportedGuard(nameof(guards));
                    if (State != RaiiGuardState.Active) return false;
                    if (!ReferenceEquals(guard, this) && !guard.IsDisposed && !TryAppendLocked(guard, chunk.Length, i)) return false;
'@
    $part=$normal
    if($kind -like 'C*'){
        $part=@'
                    bool skip;
                    if (guard is RaiiGuard.DeferredGuard<Action> sync)
                    {
                        if (State != RaiiGuardState.Active) return false;
                        skip = sync.IsDisposed;
                    }
'@
        if($kind -ne 'C1'){
            $part+=$lf+@'
                    else if (guard is AsyncRaiiGuard.DeferredGuard<Func<ValueTask>> asyncGuard)
                    {
                        if (State != RaiiGuardState.Active) return false;
                        skip = asyncGuard.IsDisposed;
                    }
'@
        }
        $fallback=@'
                    else
                    {
                        if (guard is not RaiiGuard and not AsyncRaiiGuard) ThrowUnsupportedGuard(nameof(guards));
                        if (State != RaiiGuardState.Active) return false;
                        skip = ReferenceEquals(guard, this) || guard.IsDisposed;
                    }
'@
        if($kind -eq 'C3'){
            $fallback=@'
                    else
                    {
                        if (!Validate(guard, out skip)) return false;
                    }
'@
            $helpers=@'
    private bool Validate(IRaiiGuard guard, out bool skip)
    {
        if (guard is not RaiiGuard and not AsyncRaiiGuard) ThrowUnsupportedGuard("guards");
        skip = false;
        if (State != RaiiGuardState.Active) return false;
        skip = ReferenceEquals(guard, this) || guard.IsDisposed;
        return true;
    }
'@
        }
        $append='                    if (!skip && !TryAppendLocked(guard, chunk.Length, i)) return false;'
        if($kind -in 'C4','C45'){
            $append=@'
                    if (!skip)
                    {
                        var count = Volatile.Read(ref _count);
                        if ((uint)count < (uint)_compactionThreshold && _entries.TryReuse(count, guard))
                        {
                            _count++;
                        }
                        else if (!TryAppendLocked(guard, chunk.Length, i)) return false;
                    }
'@
        }
        if($kind -in 'C5','C45'){
            $fallback=@'
                    else
                    {
                        if (!Fallback(guard, chunk.Length, i)) return false;
                        skip = true;
                    }
'@
            $helpers=@'
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool Fallback(IRaiiGuard guard, int length, int position)
    {
        if (guard is not RaiiGuard and not AsyncRaiiGuard) ThrowUnsupportedGuard("guards");
        return TryTrackLocked(guard, length, position);
    }
'@
        }
        $part+=$lf+$fallback+$lf+$append
    }elseif($kind -eq 'B4'){
        $part=@'
                    if (guard is not RaiiGuard and not AsyncRaiiGuard) ThrowUnsupportedGuard(nameof(guards));
                    if (!TryTrackLocked(guard, chunk.Length, i)) return false;
'@
    }
    $new=Swap $generic $old ($part+$lf+'                    processedCount++;'+$lf)
    if($Merged -or $kind -eq 'B4'){
        $new=$new.Replace('for (var i = 0; i < chunk.Length; i++)','for (var i = 0; i < chunk.Length; i++, processedCount++)').Replace('                    processedCount++;'+$lf,'')
    }
    if($helpers){$new+=$helpers+"$lf$lf"}
    Swap $s $generic $new
}
function Set-Jit($s,$id){
    $old=Segment $s '    private bool OptimizedRange(' '    [MethodImpl(MethodImplOptions.NoInlining)]'
    $next=$old
    if($id -in 'D1','D12'){
        # Use the branch-local typed reference, never reload the mutable input.
        $advance=if($id -eq 'D1'){'processedCount++;'}else{''}
        foreach($name in 'sync','asyncGuard'){
            $next=$next.Replace("skip = $name.IsDisposed;",@"
if (!$name.IsDisposed && !TryAppendLocked($name, chunk.Length, index)) return false;
                        $advance
                        continue;
"@)
        }
    }
    if($id -in 'D2','D12'){
        $next=$next.Replace("Type? first = null;$lf                Type? second = null;$lf                var replaced = false;",'(Type? first, Type? second, bool replaced) cache = default;')
        $at=$next.IndexOf('var key = guard.GetType();')
        $next=$next.Substring(0,$at)+($next.Substring($at) -replace '\b(first|second|replaced)\b','cache.$1')
    }
    if($id -eq 'D3'){
        $s=Swap $s '        // Validate the current item and the rest in one loop.' @'
        if (current is not RaiiGuard and not AsyncRaiiGuard) ThrowUnsupportedGuard(nameof(guards));
        if (!TryTrackLocked(current, guards.Length + 1, 0)) return false;
        processedCount++;
        if (guards.IsEmpty) return true;
        return TailLocked(guards, ref processedCount);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool TailLocked(ReadOnlySpan<IRaiiGuard> guards, ref int processedCount)
    {
        var current = guards[0];
        ArgumentNullException.ThrowIfNull(current, nameof(guards));
        guards = guards[1..];
'@
        return $s
    }
    if($id -eq 'B4'){
        $next=$next.Replace('index < chunk.Length; index++)','index < chunk.Length; index++, processedCount++)').Replace("                    processedCount++;$lf",'')
    }
    Swap $s $old $next
}

function Set-Prefix($s,$fusion){
    $s=Set-Generic $s $fusion
    $miss=Segment $s "                    else$lf                    {$lf                        if (guard is not RaiiGuard" '                    }'
    Swap $s $miss (@'
                    else
                    {
                        if (!RemainingLocked(guard, chunk[(i + 1)..], ref processedCount)) return false;
                        break;
'@+$lf)
}

function New-Variant($key){
    switch -Regex ($key){
        '^(Before|Twin)$' {$base;break}
        '^Legacy$' {Read-Body '../../LifetimeCost/Native/Before.cs.txt';break}
        '^Package$' {
            if($env:RAII_FIRST_SCREEN -eq '1'){$base}
            else{Read-Body '../../CompactRange/C4.cs.txt'}
            break
        }
        '^A' {Set-Rent $base $key;break}
        '^(B1|B2|B5|D4|D5)$' {Set-Append $base $key;break}
        '^B4$' {Set-Jit (Set-Generic $base B4) B4;break}
        '^(B3|C)' {Set-Generic $base $key;break}
        '^D' {Set-Jit $base $key;break}
        '^Mix2$' {Set-Rent $base A23;break}
        '^Mix3$' {Set-Jit (Set-Generic $base B3 -Merged) B4;break}
        '^Mix4$' {Set-Rent (New-Variant Mix3) A23;break}
        '^Mix5$' {Set-Generic $base C2 -Merged;break}
        '^Mix6$' {Set-Generic $base C45;break}
        '^Mix7$' {Set-Rent (Set-Jit (Set-Generic $base C2 -Merged) B4) A23;break}
        '^Mix8$' {Set-Rent (Set-Jit (Set-Generic $base C45 -Merged) B4) A23;break}
        '^Mix9$' {Set-Jit (New-Variant Mix4) D12;break}
        '^Mix10$' {Set-Jit (Set-Generic $base C2) D2;break}
        '^Prefix$' {Set-Prefix $base C2;break}
        '^Fused$' {Set-Prefix $base C4;break}
        default {throw $key}
    }
}
$ids=@('Before','Twin','Legacy','Package')+@(foreach($f in 'A','B','C','D'){foreach($i in 1..5){"$f$i"}})+@(2..10|ForEach-Object {"Mix$_"})
if($env:RAII_FIRST_SINGLE){
    if($env:RAII_FIRST_SINGLE -notin ($ids+@('Prefix','Fused'))){throw 'Unknown single policy'}
    $ids=@('Package')
    Write-Body Package (New-Variant $env:RAII_FIRST_SINGLE)
    Write-Dispatch -Single
}else{
    foreach($key in $ids){
        $body=New-Variant $key
        if(!$body -or ($key -notin 'Before','Twin','Package' -and $body -eq $base)){throw "Empty $key"}
        Write-Body $key $body
    }
    Write-Body Development (Read-Body '../../Recovery/Variants/Development.cs.txt')
    Write-Dispatch
}
