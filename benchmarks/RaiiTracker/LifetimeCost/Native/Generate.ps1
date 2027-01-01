#requires -Version 7.2
param([string]$Destination)
$ErrorActionPreference='Stop'
$dir=(New-Item -ItemType Directory -Force $Destination).FullName
$lf=[char]10
function Read-Body($file){(Get-Content "$PSScriptRoot/$file" -Raw).ReplaceLineEndings("$lf")}
function Write-Body($key,$body){
    [IO.File]::WriteAllText("$dir/$key.g.cs","#nullable enable$lf"+$body.ReplaceLineEndings("$lf").Replace('RaiiTracker',$key+'Tracker'))
}
function Swap([string]$s,[string]$a,[string]$b){
    $a=$a.ReplaceLineEndings("$lf")
    if(!$s.Contains($a) -or $s.IndexOf($a) -ne $s.LastIndexOf($a)){throw "Ambiguous or missing anchor $a"}
    $s.Replace($a,$b.ReplaceLineEndings("$lf"))
}
function Segment([string]$s,$a,$b){
    $i=$s.IndexOf($a)
    $j=$s.IndexOf($b,$i)
    if($i -lt 0 -or $j -le $i){throw "Check $a .. $b"}
    $s.Substring($i,$j-$i)
}
function Release-Loop($s,$id){
    $test='for (var i = 0; i < _overflow.Length && _overflow[i].IsAllocated; i++)'
    if($id -eq 'A2'){
        return Swap $s (Segment $s $test '            DropOverflow();') ('var slots = _overflow;'+$lf+'            '+(Segment $s $test '            DropOverflow();').Replace('_overflow','slots'))
    }
    # The count is only authoritative after successful explicit cleanup. The
    # critical finalizer and failed-construction paths retain the original scan.
    $loop=Segment $s $test '            DropOverflow();'
    $fast=$loop.Replace($test,'for (var i = 0; i < used; i++)')
    if($id -eq 'A3'){
        $fast=$loop.Replace($test,'foreach (ref var slot in _overflow.AsSpan(0, used))').Replace('_overflow[i]','slot')
    }
    if($id -eq 'A4'){
        $fast='ref var first = ref MemoryMarshal.GetArrayDataReference(_overflow);'+$lf+'            '+$fast.Replace('_overflow[i]','Unsafe.Add(ref first, i)')
    }
    if($id -eq 'A5'){
        $s=Swap $s '_entries.RecyclePrimary(count);' ('_entries.ReleaseOverflow(count);'+$lf+'            _entries.RecyclePrimary(count);')
        return Swap $s '        private void ReleaseHandles()' (@'
        public void ReleaseOverflow(int count)
        {
            int used = count - PRIMARY_CAPACITY;
            if (used <= 0) return;
            FAST
            DropOverflow();
        }

        private void ReleaseHandles()
'@).Replace('FAST',$fast)
    }
    $s=Swap $s '_entries.RecyclePrimary(count);' ('_entries.RecyclePrimary(count);'+$lf+'            _entries.ReleaseKnown(count);'+$lf+'            // done')
    $s=Swap $s ("            // done$lf            _entries.Dispose();") ''
    $s=Swap $s '        private void ReleaseHandles()' @'
        public void ReleaseKnown(int count)
        {
            if (_handles.Length != 0 || _overflow.Length != 0)
                ReleaseHandles(count - PRIMARY_CAPACITY);
            GC.SuppressFinalize(this);
        }

        private void ReleaseHandles(int used = -1)
'@
    Swap $s $loop ("if (used < 0) { $loop } else { $fast }$lf")
}
function Release-Body($s,$id){
    switch($id){
        B1 {
            $s=Swap $s '        public IRaiiGuard? GetTarget(int index)' @'
        public WeakGCHandle<IRaiiGuard>[] Part(bool overflow) => overflow ? _overflow : _handles;
        public IRaiiGuard? GetTarget(int index)
'@
            $s=Swap $s @'
        for (var i = count - 1; i >= 0; i--)
        {
            var guard = _entries.GetTarget(i);
'@ @'
        for (int part = count > 32 ? 1 : 0; part >= 0; part--)
        {
            var slots = _entries.Part(part != 0);
            int offset = part * 32;
            for (int j = Math.Min(count - offset, slots.Length) - 1; j >= 0; j--)
            {
            var i = offset + j;
            slots[j].TryGetTarget(out var guard);
            GC.KeepAlive(_entries);
'@
            Swap $s '        if (failed is null)' ("        }$lf        if (failed is null)")
        }
        B2 {
            # Execute the synchronous prefix without allocating an async state
            # machine. Transfer the pending operation or first failure exactly once.
            $s=Swap $s '    private async ValueTask ReleaseAsync(int count)' @'
    private ValueTask ReleaseAsync(int count)
    {
        for (int i = count - 1; i >= 0; i--)
        {
            var child = _entries.GetTarget(i);
            try
            {
                if (child is null || child.IsDisposed) continue;
                if (child is IAsyncDisposable a)
                {
                    var pending = a.DisposeAsync();
                    if (!pending.IsCompletedSuccessfully) return Resume(count, i, pending, null);
                    pending.GetAwaiter().GetResult();
                }
                else if (child is IDisposable d) d.Dispose();
            }
            catch (Exception error) { return Resume(count, i, default, error); }
        }
        _entries.RecyclePrimary(count);
        _entries.Dispose();
        return default;
    }

    private async ValueTask Resume(int count, int current, ValueTask pending, Exception? first)
'@
            Swap $s '        for (var i = count - 1; i >= 0; i--)' @'
        if (first is null)
        {
            try { await pending.ConfigureAwait(false); }
            catch (Exception error) { first = error; }
        }
        if (first is not null) { exceptions = [first]; failed = [current]; }
        for (var i = current - 1; i >= 0; i--)
'@
        }
        B3 {
            $s=Swap $s @'
                (exceptions ??= []).Add(exception);
                (failed ??= []).Add(i);
'@ '                RecordFailure(ref exceptions, ref failed, exception, i);'
            $s=Swap $s '(failed is not null && _entries.Contains(failed, guard))' '(failed is not null && AlreadyFailed(failed, guard))'
            $s=Swap $s '    private bool TryTrackCore(IRaiiGuard guard)' @'
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool AlreadyFailed(List<int> failures, IRaiiGuard child) => _entries.Contains(failures, child);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RecordFailure(ref List<Exception>? errors, ref List<int>? failed, Exception error, int index)
    {
        (errors ??= []).Add(error);
        (failed ??= []).Add(index);
    }

    private bool TryTrackCore(IRaiiGuard guard)
'@
            Swap $s '        // Publish only after' @'
        PublishFailures(count, failed, exceptions!);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void PublishFailures(int count, List<int> failed, List<Exception> exceptions)
    {
        // Publish only after
'@
        }
        B4 {
            Swap $s '                if (guard.IsDisposed)' @'
                if (guard is RaiiGuard.DeferredGuard<Action> plain)
                {
                    if (!plain.IsDisposed) plain.Dispose();
                    continue;
                }
                if (guard is AsyncRaiiGuard.DeferredGuard<Func<ValueTask>> asyncPlain)
                {
                    if (!asyncPlain.IsDisposed) await asyncPlain.DisposeAsync().ConfigureAwait(false);
                    continue;
                }
                if (guard.IsDisposed)
'@
        }
    }
}
function Capacity($s,$id){
    if($id -eq 'C3'){
        $old=Segment $s '            if (index == 0 && _handles.Length == 0)' '            if (index == _handles.Length)'
        $s=Swap $s $old '            if (index == 0 && _handles.Length == 0 && Borrow(guard)) return;'
        return Swap $s '        public void Clear(int index)' @'
        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool Borrow(IRaiiGuard guard)
        {
            _cache ??= new();
            (_handles, _cache._handles) = (_cache._handles, _handles);
            return TryReuse(0, guard);
        }

        public void Clear(int index)
'@
    }
    # Pass lengths only. A future guard may be overwritten by a getter.
    $s=Swap $s 'foreach (var guard in chunk)' ('var left = chunk.Length;'+$lf+'                foreach (var guard in chunk)')
    $s=Swap $s 'if (!TryTrackLocked(guard))' 'if (!TryTrackLocked(guard, left--))'
    $s=Swap $s 'if (!TryTrackLocked(current))' 'if (!TryTrackLocked(current, guards.Length - index + 1))'
    $s=Swap $s 'bool TryTrackLocked(IRaiiGuard guard)' 'bool TryTrackLocked(IRaiiGuard guard, int hint = 1)'
    $s=Swap $s 'return TryAppendLocked(guard);' 'return TryAppendLocked(guard, hint);'
    $s=Swap $s '!TryAppendLocked(guard)' '!TryAppendLocked(guard, chunk.Length - index + 1)'
    $s=Swap $s 'bool TryAppendLocked(IRaiiGuard guard)' 'bool TryAppendLocked(IRaiiGuard guard, int hint)'
    $s=$s.Replace('AppendCold(index, guard)', 'AppendCold(index, guard, hint)').Replace('AppendCold(int index, IRaiiGuard guard)', 'AppendCold(int index, IRaiiGuard guard, int hint)')
    $s=Swap $s '_entries.Add(index, guard);' '_entries.Add(index, guard, hint);'
    $s=Swap $s 'void Add(int index, IRaiiGuard guard)' 'void Add(int index, IRaiiGuard guard, int hint)'
    $capacity=switch($id){
        C1 {'Math.Max(Math.Max(4, index * 2), (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)Math.Min(32, index + hint)))'}
        C2 {'index == 0 ? (hint > 16 ? 32 : hint > 8 ? 16 : hint > 4 ? 8 : 4) : index * 2'}
        C4 {'index == 0 && hint == 32 ? 32 : Math.Max(4, index * 2)'}
    }
    $s=Swap $s 'Math.Max(4, index * 2)' $capacity
    # Do not park an over-reservation in TLS after short, sparse or failing calls.
    Swap $s '            var used = Math.Min(count, handles.Length);' @'
            var used = Math.Min(count, handles.Length);
            if (handles.Length > 4 && used <= handles.Length / 2 && !handles[handles.Length / 2].IsAllocated)
                return;
'@
}
function Layout($s,$id){
    switch($id){
        D1 {
            $cold=Read-Body '../../Recovery/Variants/Cold.cs.txt'
            Swap $s (Segment $s '        if ((uint)index >= (uint)_compactionThreshold)' "    [MethodImpl(MethodImplOptions.NoInlining)]$lf    private bool CompactLocked") ($cold.TrimEnd()+"$lf$lf")
        }
        D2 {
            $s=Swap $s 'if (index < 0 || !CompactLocked())' 'if (!MakeRoom(index))'
            Swap $s '    private bool CompactLocked()' @'
    private bool MakeRoom(int index) => index >= 0 && CompactLocked();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool CompactLocked()
'@
        }
        D3 {
            Swap $s "    [MethodImpl(MethodImplOptions.AggressiveInlining)]$lf    private bool TryAppendLocked" '    private bool TryAppendLocked'
        }
        D3N {
            Swap $s "AggressiveInlining)]$lf    private bool TryAppendLocked" "NoInlining)]$lf    private bool TryAppendLocked"
        }
        D4 {
            # Allow the caller to eliminate dead progress stores when it discards the count.
            $s=Swap $s '    public bool TryTrackRange(' ("    [MethodImpl(MethodImplOptions.AggressiveInlining)]$lf    public bool TryTrackRange(")
            Swap $s "NoInlining)]$lf    private bool OptimizedRange" "AggressiveInlining)]$lf    private bool OptimizedRange"
        }
    }
}

$before=Read-Body 'Before.cs.txt'
$ids='Before','A1','A2','A3','A4','A5','B1','B2','B3','B4','C1','C2','C3','C4','D1','D2','D3','D3N','D4','Package'
$combinations=[ordered]@{
    Mix1='A1 B3 C4'
    Mix2='A5 B1 B3 C2 D2'
    Mix3='A3 B4 D1 C1'
    Mix4='B2 C2'
    Mix5='A2 B3 C4'
    Mix6='B1 C2'
    Mix7='A2 C2'
    Mix8='B3 C2'
}
$ids+=$combinations.Keys
$ids+='Mix9','Drop'
$package=Read-Body '../../../../src/TedToolkit.Raii/RaiiTracker.cs'
if($env:RAII_HINT_TEST -eq 'Chunk'){
    # Test whether calculating remaining length on every hit penalizes warm owners.
    $package=$package.Replace('var remaining = chunk.Length;', '').Replace('guard, remaining--','guard, chunk.Length').Replace('chunk.Length - index + 1','chunk.Length').Replace('guards.Length - index + 1','guards.Length + 1')
}
foreach($key in $ids){
    $s=$before
    if($key -eq 'Package'){$s=$package}
    elseif($key -eq 'Mix9'){$s=Release-Body $package B2}
    elseif($key -eq 'Drop'){
        $s=Swap $package (Segment $package '        private bool TryTrimPrimary(' '        public void RecyclePrimary(') ''
        $s=Swap $s (Segment $s '                if (!TryTrimPrimary(used))' '            for (var i = 0; i < used; i++)') ("                return;$lf            }$lf$lf")
    }
    elseif($key -ne 'Before'){
        $parts=if($combinations.Contains($key)){$combinations[$key].Split(' ')}else{$key}
        foreach($id in $parts){
            $s=switch($id[0]){
                A { Release-Loop $s $id }
                B { Release-Body $s $id }
                C { Capacity $s $id }
                D { Layout $s $id }
                default { throw $id }
            }
        }
        if(!$s -or $s -eq $before){throw "Empty change $key"}
    }
    Write-Body $key $s
}
Write-Body Development (Read-Body '../../Recovery/Variants/Development.cs.txt')
$writers=Read-Body '../../Admission/Native/Writers.cs'
Write-Body Writers (Swap $writers 'var ids=Cases.Ids;' 'var ids=new[]{Policy.Before,Policy.Package};')
$owners=foreach($key in $ids){"        Policy.$key => new " + $key + "Tracker(enabled),"}
$adds=foreach($key in ($ids+'Development')){
    "        new(""$key"", static () => new "+$key+"Tracker(), static (owner, guards, start, end) => { var t = ("+$key+"Tracker)owner; for(int i=start;i<end;i++) t.Track(guards[i]); }),"
}
$entries=foreach($key in $ids){
    $type=$key+'Tracker'
    "        (Policy.$key, Api.Track) => static (owner, items) => { (($type)owner).TrackRange(items); return 32; },"
    "        (Policy.$key, Api.Discard) => static (owner, items) => (($type)owner).TryTrackRange(items, out _) ? 32 : -1,"
    "        (Policy.$key, Api.Count) => static (owner, items) => (($type)owner).TryTrackRange(items, out int n) ? n : -1,"
    "        (Policy.$key, Api.Partial) => static (owner, items) => (($type)owner).TryTrackRange(items, out int n) ? -1 : n,"
}
@"
using TedToolkit.Raii;
internal enum Policy { C, $($ids -join ', ') }
internal static class Calls
{
    internal static AsyncRaiiGuard Owner(Policy policy, bool enabled) => policy switch
    {
$($owners -join $lf)
        _ => throw new ArgumentException()
    };
    internal static readonly Subject[] All = [
$($adds -join $lf)
    ];
}
internal static class Dispatch
{
    internal static Entry Select(Policy policy, Api api) => (policy, api) switch
    {
$($entries -join $lf)
        _ => throw new ArgumentException()
    };
}
"@ | Set-Content "$dir/Calls.g.cs"
