# The generator is called in the scope of FirstItem/Native/Generate.ps1.
# Changes are made to the frozen C6 text, never to the measured dispatch.
param([string]$Name)
$recipes=@{
    Mix81='A1 A5'; Mix82='A3 B3'; Mix83='A6 B6'; Mix84='A7 B3 B6'
    Mix85='A6 D5'; Mix86='A3 A6 B3'; Mix87='C2 C8'; Mix88='C2 C4 C8'
    Mix89='A6 C8 D5'; Mix90='A7 B3 B6 C2'; Mix91='A3 A6 B3 C4 D5'
    Mix92='A7 B3 B6 A6 C2 C8 D5'
    DirectSync='A2 C2 C8'; DirectAsync='A2 C8'; DirectLocal='A2 C2 C8 D5'
    FirstSync='B6 C2 C8'; FirstAsync='B6 C8'; FirstCold='A7 B3 B6 C8'
}
if($Name -notin (& "$PSScriptRoot/Policies.ps1") -and !$recipes.ContainsKey($Name)){throw $Name}
$parts=if($recipes.ContainsKey($Name)){$recipes[$Name].Split(' ')}else{@($Name)}
$body=$parentSource
$yes='[MethodImpl(MethodImplOptions.AggressiveInlining)]'
$no='[MethodImpl(MethodImplOptions.NoInlining)]'
$dynamic='RuntimeFeature.IsDynamicCodeSupported'
$miss=Segment $body '    private bool AppendMiss(' "    $no`n    private bool OptimizedRange("
$primary=Segment $body "        $no`n        public void AddPrimary(" "        $yes`n        public bool ReuseAt("
$oldMiss=$miss
$oldPrimary=$primary
$write=Segment $miss '        if (index >= INITIAL_COMPACTION_THRESHOLD)' '        return true;'
$point='            if (index == 0 && _handles.Length == 0)'
$take=Segment $primary $point '            if (index == _handles.Length)'
$wrapper=Segment $primary '            WritePrimary(index, guard, remaining);' $point
$overflow='_entries.AddOverflow(index - INITIAL_COMPACTION_THRESHOLD, guard);'
$call='_entries.AddPrimary(index, guard, remaining);'
$inline='_entries.WritePrimary(index, guard, remaining);'
$action="if ($dynamic) $call else $inline"
$extra=''
if('A2' -in $parts -or 'B1' -in $parts -or 'A8' -in $parts){
    $primary=Swap $primary $wrapper ''
    $action=$call
    if('B1' -in $parts){
        $action="if (index == 0) { $call return true; } $call"
    }
}
if('A3' -in $parts -or 'B2' -in $parts -or 'B7' -in $parts){
    $attribute=if('B2' -in $parts){$yes}else{$no}
    $acquire=Segment $take '                _cache ??= new();' '                if (ReuseAt(index, guard))'
    $takeNew=$take.Replace($acquire,"                AcquirePrimary();`n")
    $primary=Swap $primary $take $takeNew
    $primary+=@"
        $attribute
        private void AcquirePrimary()
        {
$acquire        }

"@+$lf
    $take=$takeNew
    if('B2' -in $parts){$primary=Swap $primary $wrapper ''}
    if('B2' -in $parts){$action=$call}
}
if('A7' -in $parts -or 'B3' -in $parts -or 'B4' -in $parts -or 'B6' -in $parts -or 'B7' -in $parts){
    # Keep only the small take in the AOT miss path. A failed take must
    # transfer the array exactly once before allocating a new weak handle.
    $primary=Swap $primary $wrapper ''
    $guard='index == 0 && _handles.Length == 0'
    $attr=if('B7' -in $parts){$no}else{$yes}
    $method=$take.Replace("if ($guard)",'if (_handles.Length == 0)').Replace('ReuseAt(index, guard)','ReuseAt(0, guard)').Replace('return;','return true;')
    $primary+=@"
        $attr
        public bool TryFirst(IRaiiGuard guard)
        {
${method}            return false;
        }

"@+$lf
    $primary=Swap $primary $take "            if ($dynamic && index == 0 && TryFirst(guard)) return;`n`n"
    $test="!$dynamic && index == 0 && _entries.TryFirst(guard)"
    $action="if (!($test)) $call"
    if('A7' -in $parts){$action="if ($test) return true; $call"}
    if('B4' -in $parts){$action="if ($dynamic || index != 0 || !_entries.TryFirst(guard)) $call"}
    if('B6' -in $parts){
        # The JIT can never call the miss handler with a primary index
        # except after compaction. Preserve the same behavior even then.
        $action="if ($dynamic) { $call } else { $action }"
        $primary=Swap $primary "if ($dynamic && index == 0 && TryFirst(guard)) return;" ($take.TrimStart().Replace("if ($guard)","if ($dynamic && $guard)"))
    }
    if('B3' -in $parts){
        # Separate initialization from normal, already populated thread caches.
        $primary=$primary.Replace('_cache ??= new();','if (_cache is null) InitializeCache();').Replace('_cache._handles','_cache!._handles')
        $primary+="        $no`n        private static void InitializeCache() => _cache = new();`n`n"
    }
}
if('B5' -in $parts){
    $rest=$primary.Substring($primary.IndexOf('            if (index == _handles.Length)'))
    $primary=Swap $primary $rest @"
            AllocatePrimary(index, guard, remaining);
        }

        $no
        private void AllocatePrimary(int index, IRaiiGuard guard, int remaining)
        {
$rest
"@
}
if('A4' -in $parts){
    $body=Swap $body "$yes`n        public void AddOverflow" "$no`n        public void AddOverflow"
}
if('A1' -in $parts -or 'D8' -in $parts){
    $branch="        if (index < INITIAL_COMPACTION_THRESHOLD) { $action } else { $overflow }"
    if('D8' -in $parts){$branch="        if (index < INITIAL_COMPACTION_THRESHOLD) { $action return true; } $overflow"}
}else{
    $branch="        if (index >= INITIAL_COMPACTION_THRESHOLD) { $overflow } else { $action }"
}
if('A5' -in $parts -or 'A8' -in $parts){
    $slow=Segment $miss '            if (index < 0 || !CompactLocked())' '            index = _count;'
    $miss=Swap $miss ($slow+'            index = _count;') '            if (!RefreshAfterScan(ref index)) return false;'
    $extra+="    $no`n    private bool RefreshAfterScan(ref int index) { if (index < 0 || !CompactLocked()) return false; index = _count; return true; }`n`n"
    if('A8' -in $parts){
        $branch="        if (index < INITIAL_COMPACTION_THRESHOLD) { $action return true; } $overflow"
        $body=Swap $body "$yes`n        public void AddOverflow" "$no`n        public void AddOverflow"
    }
}
if('A6' -in $parts){
    $scan=Segment $miss '        if ((uint)index >= (uint)_compactionThreshold)' '        if (index >= INITIAL_COMPACTION_THRESHOLD)'
    $miss=Swap $miss $scan @'
        if ((uint)index >= (uint)_compactionThreshold)
        {
            return AppendAfterScan(index, guard, remaining);
        }

'@
    $extra+=@"
    $no
    private bool AppendAfterScan(int index, IRaiiGuard guard, int remaining)
    {
        if (index < 0 || !CompactLocked()) return false;
        index = _count;
$branch
        return true;
    }

"@+$lf
}
$miss=Swap $miss $write ($branch+$lf)
$body=Swap $body $oldMiss ($miss+$extra)
$body=Swap $body $oldPrimary $primary
if($parts -match '^[CD]'){
    $body=& "$PSScriptRoot/Scan.ps1" $body $parts
}
$body
