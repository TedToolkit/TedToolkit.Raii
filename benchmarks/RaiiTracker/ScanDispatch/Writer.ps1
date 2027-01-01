param([string]$Code,[string[]]$Features)
function Replace-Part([string]$s,[string]$a,[string]$b,[string]$from){
    Swap $s (Segment $s $a $b) (Segment $from $a $b)
}
$write='        // Keep the common AOT first-slot hit'
$action=Segment $Code $write '        return true;'
$primary="        $no`n        public void AddPrimary("
$reuse="        $yes`n        public bool ReuseAt("
if('D1' -in $Features){
    $direct=Segment $parentSource '        if (index >= INITIAL_COMPACTION_THRESHOLD)' '        return true;'
    $Code=Swap $Code $action $direct
    $Code=Replace-Part $Code $primary $reuse $parentSource
}
if('D2' -in $Features){
    $start=Segment $Code '                (_handles, _cache._handles)' '            return false;'
    $Code=Swap $Code $start @'
                var cache = _cache;
                var handles = cache._handles;
                var empty = _handles;
                _handles = handles;
                cache._handles = empty;
                if (handles.Length != 0)
                {
                    var first = handles[0];
                    if (first.IsAllocated)
                    {
                        first.SetTarget(guard);
                        return true;
                    }
                }
            }

'@
}
if('D3' -in $Features){
    $Code=Swap $Code '_cache ??= new();' 'if (_cache is null) InitializeCache();'
    $Code=$Code.Replace('var cache = _cache;', 'var cache = _cache!;').Replace('_cache._handles', '_cache!._handles')
    $Code=Swap $Code $reuse ("        $no`n        private static void InitializeCache() => _cache = new();`n`n"+$reuse)
}
if('D4' -in $Features){
    $grow=Segment $Code '            if (index == _handles.Length)' "        $yes`n        public bool TryFirst("
    $Code=Swap $Code $grow ("            AllocatePrimary(index, guard, remaining);`n        }`n`n        $no`n        private void AllocatePrimary(int index, IRaiiGuard guard, int remaining)`n        {`n"+$grow)
    $Code=Swap $Code $primary ($primary.Replace($no,$yes))
}
if('D5' -in $Features){
    $new=$action.Replace('        if (index >= INITIAL_COMPACTION_THRESHOLD)',"        var entries = _entries;`n        if (index >= INITIAL_COMPACTION_THRESHOLD)").Replace('_entries.', 'entries.')
    $Code=Swap $Code $action $new
}
if('D6' -in $Features){
    $Code=Swap $Code $primary ($primary.Replace($no,$yes))
}
if('D7' -in $Features){
    $Code=Swap $Code $action @'
        if (!RuntimeFeature.IsDynamicCodeSupported && index == 0 && _entries.TryFirst(guard))
        {
            return true;
        }

        if (index < INITIAL_COMPACTION_THRESHOLD)
        {
            _entries.AddPrimary(index, guard, remaining);
        }
        else
        {
            _entries.AddOverflow(index - INITIAL_COMPACTION_THRESHOLD, guard);
        }

'@
}
if('D8' -in $Features){
    # Preserve the JIT's shared first-slot helper and fold the normal AOT call.
    $direct=Segment $parentSource '        if (index >= INITIAL_COMPACTION_THRESHOLD)' '        return true;'
    $Code=Swap $Code $action $direct
    $Code=Swap $Code '            if (RuntimeFeature.IsDynamicCodeSupported && index == 0 && TryFirst(guard))' @'
            WritePrimary(index, guard, remaining);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void WritePrimary(int index, IRaiiGuard guard, int remaining)
        {
            if (index == 0 && TryFirst(guard))
'@
}
$Code
