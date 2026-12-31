#requires -Version 7.2
param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
& "$PSScriptRoot/../../Validation/Variants/Generate.ps1" $Destination
. "$PSScriptRoot/../Policies.ps1"
$dir=(New-Item -ItemType Directory -Force "$Destination/TailCost").FullName
$base=(Get-Content "$PSScriptRoot/../../ReleaseCheck/Variants/Duo.cs.txt" -Raw).Replace("`r`n","`n")
function Get-Block([string]$source,[string]$from,[string]$to){
    $i=$source.IndexOf($from,[StringComparison]::Ordinal)
    if($i -lt 0){throw "Missing start $from"}
    $j=$source.IndexOf($to,$i+$from.Length,[StringComparison]::Ordinal)
    if($j -lt 0){throw "Missing end $to"}
    $source.Substring($i,$j-$i)
}
function Edit-Once([string]$source,[string]$from,[string]$to){
    # Here-strings inherit the script checkout line endings. The source uses LF.
    $from=$from.ReplaceLineEndings("`n")
    $to=$to.ReplaceLineEndings("`n")
    if(!$source.Contains($from) -or $source.IndexOf($from) -ne $source.LastIndexOf($from)){throw "$id expected one anchor $from"}
    $source.Replace($from,$to)
}
function Has([string]$name){$parts -contains $name}
$noinline='[MethodImpl(MethodImplOptions.NoInlining)]'
$inline='[MethodImpl(MethodImplOptions.AggressiveInlining)]'
$handoff=@'
                            if (replaced)
                            {
                                if (!RemainingLocked(guard, chunk[index..], ref processedCount))
                                {
                                    return false;
                                }

                                break;
                            }

'@
$validate=@'
                            if (guard is not RaiiGuard and not AsyncRaiiGuard)
                            {
                                ThrowUnsupportedGuard(nameof(guards));
                            }
'@
$check=@'
            if (current is not RaiiGuard and not AsyncRaiiGuard)
            {
                ThrowUnsupportedGuard(nameof(guards));
            }
'@
foreach($id in $policies){
    if($id -in 'B','C'){continue}
    $parts=if($combinations.Contains($id)){$combinations[$id].Split(' ')}else{@($id)}
    $s=$base
    $original=Get-Block $s "    $noinline`n    private bool OptimizedRange" '#pragma warning restore RCS1231'
    $main=Get-Block $original "    $noinline`n    private bool OptimizedRange" "    $noinline`n    private bool RemainingLocked"
    $tail=$original.Substring($main.Length)
    if((Has B1) -or (Has B2) -or (Has D1)){
        $exit=Get-Block $main '                                else if (replaced)' "                                else`n"
        $main=Edit-Once $main $exit ''
        if(Has D1){
            # One append site for the entire chunk. Re-enter the ordinary
            # validation path directly for each element after the conflict.
            $main=Edit-Once $main 'var replaced = false;' "var replaced = false;`n                var generic = false;"
            $main=$main.Replace('if (guard is RaiiGuard.DeferredGuard','if (!generic && guard is RaiiGuard.DeferredGuard').Replace('if (guard is AsyncRaiiGuard.DeferredGuard','if (!generic && guard is AsyncRaiiGuard.DeferredGuard')
            $main=Edit-Once $main 'var key = guard.GetType();' 'var key = generic ? null : guard.GetType();'
            $main=Edit-Once $main 'if (!ReferenceEquals(key, first) && !ReferenceEquals(key, second))' 'if (key is null || (!ReferenceEquals(key, first) && !ReferenceEquals(key, second)))'
            $main=Edit-Once $main 'if (!key.IsCollectible)' "if (replaced)`n                            {`n                                generic = true;`n                            }`n                            else if (key is not null && !key.IsCollectible)"
            $tail=''
        }elseif(Has B2){
            $main=Edit-Once $main $validate ($handoff+"`n"+$validate)
        }else{
            $main=Edit-Once $main '                            if (!key.IsCollectible)' ($handoff+"`n                            if (!key.IsCollectible)")
        }
    }
    if(Has B3){
        # B3 alone keeps the first item validated, jumping to the shared
        # registration site. B2+B3 validates every item at the top of the loop.
        $tail=Edit-Once $tail '        // The handoff item has been validated but its getter has not run yet.' '        // Validate the current item and the rest in one loop.'
        $tail=Edit-Once $tail $check ''
        $tail=Edit-Once $tail "        while (TryTrackLocked(current))`n        {" ("        while (true)`n        {`n"+$check+@'

            if (!TryTrackLocked(current))
            {
                return false;
            }

'@)
        $tail=Edit-Once $tail "`n`n        }`n`n        return false;" "`n        }"
        if(!(Has B2)){
            $tail=Edit-Once $tail '        while (true)' "        goto Validated;`n    Validate:"
            $tail=Edit-Once $tail '            if (!TryTrackLocked(current))' "        Validated:`n            if (!TryTrackLocked(current))"
            $tail=Edit-Once $tail "    Validate:`n        {" '    Validate:'
            $tail=Edit-Once $tail "            ArgumentNullException.ThrowIfNull(current, nameof(guards));`n        }" "            ArgumentNullException.ThrowIfNull(current, nameof(guards));`n            goto Validate;"
        }
    }elseif(Has B2){
        $tail=Edit-Once $tail '        // The handoff item has been validated but its getter has not run yet.' ($check -replace '(?m)^    ','')
    }
    if(Has A1){
        $tail=Edit-Once $tail 'index == guards.Length' '(uint)index >= (uint)guards.Length'
    }elseif(Has A2){
        $tail=$tail.Substring(0,$tail.IndexOf('        var index = 0;'))+@'
        if (!TryTrackLocked(current))
        {
            return false;
        }

        processedCount++;
        foreach (var guard in guards)
        {
            ArgumentNullException.ThrowIfNull(guard, nameof(guards));
            if (guard is not RaiiGuard and not AsyncRaiiGuard)
            {
                ThrowUnsupportedGuard(nameof(guards));
            }

            if (!TryTrackLocked(guard))
            {
                return false;
            }

            processedCount++;
        }

        return true;
    }
'@+"`n`n"
    }elseif(Has A3){
        $tail=Edit-Once $tail 'current = guards[index++];' @'
// index starts at zero and advances once per successful iteration.
            current = Unsafe.Add(ref MemoryMarshal.GetReference(guards), index++);
'@
    }
    $s=Edit-Once $s $original ($main+$tail)
    if(Has C1){
        $cold=Get-Block $s "            _entries.Compact(ref _count);`n            var doubled" "        }`n"
        $s=Edit-Once $s $cold "            CompactCold();`n"
        $mark="    $inline`n    private void AppendLiveLocked"
        $s=Edit-Once $s $mark ("    $noinline`n    private void CompactCold()`n    {`n"+($cold -replace '(?m)^    ','')+"    }`n`n"+$mark)
    }
    if(Has C2){
        $init=Get-Block $s "#if NET10_0_OR_GREATER`n                handles[index] = new(guard" "            }`n"
        $s=Edit-Once $s $init "                AllocateCold(handles, index, guard);`n"
        $mark="#if NET10_0_OR_GREATER`n        private WeakGCHandle<IRaiiGuard>[] GrowPrimary"
        $s=Edit-Once $s $mark (@'
        [MethodImpl(MethodImplOptions.NoInlining)]
#if NET10_0_OR_GREATER
        private static void AllocateCold(WeakGCHandle<IRaiiGuard>[] handles, int index, IRaiiGuard guard)
#else
        private static void AllocateCold(GCHandle[] handles, int index, IRaiiGuard guard)
#endif
        {
'@+"`n"+($init -replace '(?m)^    ','')+"        }`n`n"+$mark)
    }
    if((Has C3) -or (Has D2)){
        # GrowPrimary may retrieve an already allocated slot from the thread cache.
        # Always recheck it on the cold path before allocating another handle.
        $add="        $inline`n        public void Add(int index, IRaiiGuard guard)"
        $reuse=@'
            var handles = _handles;
            if ((uint)index < (uint)handles.Length && handles[index].IsAllocated)
            {
#if NET10_0_OR_GREATER
                handles[index].SetTarget(guard);
#else
                handles[index].Target = guard;
#endif
'@
        if(Has C3){
            $s=Edit-Once $s $add ($add+"`n        {`n"+$reuse+@'

                return;
            }

            AddCold(index, guard);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void AddCold(int index, IRaiiGuard guard)
'@)
        }else{
            $s=Edit-Once $s $add ("        $inline`n        public bool TryReuse(int index, IRaiiGuard guard)`n        {`n"+$reuse+@'

                return true;
            }

            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public void Add(int index, IRaiiGuard guard)
'@)
            $append="    $inline`n    private void AppendLiveLocked(IRaiiGuard guard)"
            $s=Edit-Once $s $append ($append+@'

    {
        if (_count < _compactionThreshold && _entries.TryReuse(_count, guard))
        {
            _count++;
            return;
        }

        AppendCold(guard);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void AppendCold(IRaiiGuard guard)
'@)
        }
    }
    if(Has C4){
        $s=Edit-Once $s "$inline`n    private void AppendLiveLocked" "$noinline`n    private void AppendLiveLocked"
    }
    [IO.File]::WriteAllText("$dir/$id.g.cs","#nullable enable`n"+$s.Replace('RaiiTracker',$id+'Tracker'))
}
