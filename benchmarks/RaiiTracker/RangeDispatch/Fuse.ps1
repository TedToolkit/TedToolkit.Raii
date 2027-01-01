# Share the append logic across validated items, the suffix and scalar Track.
param([string]$Body,[string]$Name)
$old=Segment $Body '                    if (!skip)' '            guards = guards[chunk.Length..];'
$return=if($Name -eq 'FuseCompact'){'goto Stop;'}else{'return false;'}
$Body=Swap $Body $old @"
                    if (!skip && !TryAppendLocked(guard, chunk.Length, i))
                    {
                        $return
                    }
                }
            }

"@
$old=Segment $Body '        // A negative count also takes the slow path' '        _count++;'
$new=@'
        // Snapshot after the getter. A failed asynchronous release can publish a
        // retry count outside the monitor. Only a successful scan can reload it.
        var index = Volatile.Read(ref _count);
        if (!_entries.ReuseAt(index, guard))
        {
            if ((uint)index >= (uint)_compactionThreshold)
            {
                if (!RangeScanAdd(index, guard, length - position))
                {
                    return false;
                }
            }
            else
            {
                _entries.Add(index, guard, length - position);
            }
        }

'@
if($Name -eq 'FuseOverflow'){
    $new=$new.Replace('            else',@'
            else if (index >= INITIAL_COMPACTION_THRESHOLD)
            {
                _entries.AddOverflow(index - INITIAL_COMPACTION_THRESHOLD, guard);
            }
            else
'@)
}
if($Name -in 'FuseCold','FuseInline','FuseTail','FuseTailInline'){
    $new=$new.Substring(0,$new.IndexOf('        if (!_entries.'))+@'
        if (!_entries.ReuseAt(index, guard) && !AppendMiss(index, guard, length - position))
        {
            return false;
        }

'@
    $oldHelper=Segment $Body '    private bool RangeScanAdd(' "$no`n    private bool OptimizedRange("
    $Body=Swap $Body $oldHelper @'
    private bool AppendMiss(int index, IRaiiGuard guard, int remaining)
    {
        if ((uint)index >= (uint)_compactionThreshold)
        {
            if (index < 0 || !CompactLocked())
            {
                return false;
            }

            index = _count;
        }

        _entries.Add(index, guard, remaining);
        return true;
    }

'@
}
$Body=Swap $Body $old ($new+$lf)
# ReuseAt owns no resources. The local copy only changes the target of the slot.
$reuse=Segment $Body "    $yes`n        public bool TryReuse(" "    $no`n        public void Add("
$Body=Swap $Body $reuse ''
$Body=Swap $Body 'if (TryReuse(index, guard))' 'if (ReuseAt(index, guard))'
$Body=Swap $Body '            return TryReuse(index, guard);' @'
            var handles = _handles;
            if ((uint)index >= (uint)handles.Length || !handles[index].IsAllocated)
            {
                return false;
            }

            handles[index].Target = guard;
            return true;
'@
if($Name -like 'FuseTail*'){
    # Dispatch once in the outlined miss instead of calling Add for overflow.
    $branch=Segment $Body '            if (index >= PRIMARY_CAPACITY)' '            if (index == 0 && _handles.Length == 0)'
    $Body=Swap $Body $branch ''
    $Body=Swap $Body '        _entries.Add(index, guard, remaining);' @'
        if (index >= INITIAL_COMPACTION_THRESHOLD)
        {
            _entries.AddOverflow(index - INITIAL_COMPACTION_THRESHOLD, guard);
        }
        else
        {
            _entries.AddPrimary(index, guard, remaining);
        }

'@
    $Body=Swap $Body '        public void Add(' '        public void AddPrimary('
    if($Name -eq 'FuseTailInline'){
        $point='        public void AddOverflow('
        $Body=Swap $Body $point "    $yes`n$point"
    }
}
if($Name -eq 'FuseInline'){
    # The general writer has a single caller after outlining AppendMiss.
    $Body=Swap $Body "$no`n        public void Add(" "$yes`n        public void Add("
}
$Body
