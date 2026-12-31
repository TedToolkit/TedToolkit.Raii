#requires -Version 7.2
param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
. "$PSScriptRoot/../Policies.ps1"
& "$PSScriptRoot/../../HotPath/Variants/Generate.ps1" -Destination $Destination
function Read-Control([string]$name){ (Get-Content "$Destination/$name.g.cs" -Raw).Replace("`r`n","`n") }
function Get-Region([string]$body,[string]$from,[string]$to){
    $a=$body.IndexOf($from,[StringComparison]::Ordinal)
    if($a -lt 0){throw "Missing $from"}
    $b=$body.IndexOf($to,$a+$from.Length,[StringComparison]::Ordinal)
    if($b -le $a){throw "Missing $to"}
    $body.Substring($a,$b-$a)
}
$control=Read-Control X04
$base=Read-Control B
$dispatch=Get-Region $control '                    if (RaiiGuard.Plain' '                    AppendLiveLocked(guard);'
$validate=Get-Region $base '                    if (guard is not RaiiGuard' '                    // Disposal publishes'
$store=Get-Region $control '        public void Add(int index' "#if NET10_0_OR_GREATER`n        private WeakGCHandle<IRaiiGuard>[] GrowPrimary"
$compaction=Get-Region $base '        if (_count >= _compactionThreshold)' '        _entries.Add(_count, guard);'
$slow=Get-Region $control "    [MethodImpl(MethodImplOptions.NoInlining)]`n    private void CompactSlow()" "`n}"
$alloc=Get-Region $store "        [MethodImpl(MethodImplOptions.NoInlining)]`n        private void AllocateSlow" "`n        }"
$alloc+="`n        }"
$construct=Get-Region $alloc '#if NET10_0_OR_GREATER' "`n        }"
$makeSlot=$construct.Replace('handles[index]','slot')
$slot=Get-Region $store '            if (slot.IsAllocated)' "`n        }"
$overflow=Get-Region $control '        private void AddOverflow(' "#if NET10_0_OR_GREATER`n        private ref WeakGCHandle<IRaiiGuard> Slot"
$ovGrow=Get-Region $overflow '            if (index == _overflow.Length)' '#if NET10_0_OR_GREATER'

function New-PrimaryStore([bool]$inline){
    $write=$slot
    $tail=$alloc
    if($inline){
        $write=$write.Replace('                AllocateSlow(index, guard);',$makeSlot)
        $tail=''
    }
    @"
        public void Add(int index, IRaiiGuard guard)
        {
            var handles = _handles;
            if ((uint)index >= (uint)handles.Length)
            {
                if (index >= PRIMARY_CAPACITY)
                {
                    AddOverflow(index - PRIMARY_CAPACITY, guard);
                    return;
                }

                handles = GrowPrimary(index);
            }
            ref var slot = ref handles[index];
$write
        }

$tail

"@
}

function New-RefStore([int]$variant){
    $both=$variant -eq 4
    $skipOverflow=if(!$both){
        '            if (index >= PRIMARY_CAPACITY)
            {
                AddOverflow(index - PRIMARY_CAPACITY, guard);
                return;
            }'
    }else{''}
    $write=$slot.Replace('AllocateSlow(index, guard);','Create(ref slot, guard);')
    if($both){
        # Preserve the original unconditional fresh allocation on the overflow side.
        $write=$write.Replace('if (slot.IsAllocated)','if (index < PRIMARY_CAPACITY && slot.IsAllocated)')
    }
    $location=if($variant -eq 3){'Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(handles), index)'}else{'handles[index]'}
    $select=if($variant -eq 1){
        '            ref var slot = ref PrimarySlot(index);'
    }else{
        "            var handles = _handles;
            ref var slot = ref ((uint)index < (uint)handles.Length
                ? ref $location
                : ref PrimarySlot(index));"
    }
    $grow=switch($variant){
        1 {'            var handles = _handles;
            if ((uint)index >= (uint)handles.Length) handles = GrowPrimary(index);
            return ref handles[index];'}
        4 {"            if (index < PRIMARY_CAPACITY) return ref GrowPrimary(index)[index];
            index -= PRIMARY_CAPACITY;
$ovGrow
            return ref _overflow[index];"}
        default {'            return ref GrowPrimary(index)[index];'}
    }
    $attr=if($variant -eq 1){'AggressiveInlining'}else{'NoInlining'}
    @"
        public void Add(int index, IRaiiGuard guard)
        {
$skipOverflow
$select
$write
        }

        [MethodImpl(MethodImplOptions.$attr)]
#if NET10_0_OR_GREATER
        private ref WeakGCHandle<IRaiiGuard> PrimarySlot(int index)
#else
        private ref GCHandle PrimarySlot(int index)
#endif
        {
$grow
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
#if NET10_0_OR_GREATER
        private static void Create(ref WeakGCHandle<IRaiiGuard> slot, IRaiiGuard guard)
#else
        private static void Create(ref GCHandle slot, IRaiiGuard guard)
#endif
        {
$makeSlot
        }

"@
}
function Add-Probes([string]$body,[string]$policy){
    $hit='';$miss=''
    if($policy.StartsWith('H1')){
        $prefix=if($policy -in 'H13','H14'){4}else{3}
        $stride=if($policy -in 'H12','H14'){5}else{3}
        [long]$bits=0
        for($i=0;$i -lt 32;$i++){
            if($i -lt $prefix -or ($i-$prefix+1)%$stride -eq 0){$bits=$bits -bor (1L -shl $i)}
        }
        $init='uint probes = 0x'+$bits.ToString('X8')+'u;'
        $hit='probes = uint.MaxValue;'
        if($policy -eq 'H15'){
            $choose='bool probe = (probes & 1u) != 0;
                    probes >>= 1;
                    if (!probe) goto Generic;'
        }else{$choose='if ((probes & (1u << (index - 1))) == 0) goto Generic;'}
    }elseif($policy -eq 'H26'){
        # State 0..2 counts misses. 4 and 3 skip two positions, returning to
        # the probe state 2 so another miss keeps the original three-item stride.
        $init='int phase = 0;'
        $choose='if (phase > 2)
                    {
                        phase--;
                        goto Generic;
                    }'
        $hit='phase = 0;'
        $miss='if (++phase == 3) phase = 4;'
    }else{
        $threshold=@{H21=2;H22=3;H23=4;H24=3;H25=4}[$policy]
        $stride=if($policy -in 'H24','H25'){5}else{3}
        $init="int nextProbe = 0;`n                int misses = 0;"
        $choose='if (index - 1 < nextProbe) goto Generic;'
        $hit='misses = 0;'
        $miss="if (++misses >= $threshold) nextProbe = index + $($stride-1);"
    }
    # Keep one loop and one accepted-prefix increment. A probe skip is never
    # a validation skip. Do not re-read the slot after a user callback.
    $code=@"
                    $choose
                    if (RaiiGuard.Plain(guard) is { } sync)
                    {
                        $hit
                        if (State != RaiiGuardState.Active || _count < 0) return false;
                        if (sync.IsDisposed) goto Accepted;
                        goto Live;
                    }
                    if (AsyncRaiiGuard.PlainAsync(guard) is { } asyncGuard)
                    {
                        $hit
                        if (State != RaiiGuardState.Active || _count < 0) return false;
                        if (asyncGuard.IsDisposed) goto Accepted;
                        goto Live;
                    }
                    $miss
                Generic:
$validate                    if (State != RaiiGuardState.Active || _count < 0) return false;
                    if (ReferenceEquals(guard, this) || guard.IsDisposed) goto Accepted;
                Live:

"@
    $body.Replace('int index = 0;',"$init`n                int index = 0;").Replace($dispatch,$code)
}
foreach($id in $policies | Where-Object {$_ -notin 'B','C','X04','X10'}){
    $body=$control
    $parts=switch($id){
        'Z1' {'H15','H31','H51'}
        'Z2' {'H22','H31','H51'}
        'Z3' {'H15','H42','H51'}
        'H54' {'H51','H52','H53'}
        default {$id}
    }
    foreach($key in $parts){
        switch -Wildcard($key){
            'BX' {
                $body=$body.Replace($dispatch,$validate+'                    if (State != RaiiGuardState.Active || _count < 0) return false;
                    if (ReferenceEquals(guard, this) || guard.IsDisposed) goto Accepted;
')
            }
            'H1*' { $body=Add-Probes $body $key }
            'H2*' { $body=Add-Probes $body $key }
            'H3*' {
                $body=$body.Replace($store,(New-PrimaryStore ($key -in 'H32','H34')))
                if($key -in 'H33','H34'){
                    $body=$body.Replace($slow,'').Replace('        if (_count >= _compactionThreshold) CompactSlow();',$compaction.TrimEnd())
                }
            }
            'H4*' {
                $body=$body.Replace($store,(New-RefStore ([int]$key.Substring(2))))
                if($key -eq 'H44'){$body=$body.Replace($overflow,'')}
            }
            'H51' {
                $body=$body.Replace('out processedCount, 32);','out processedCount);').Replace('out int processedCount, int chunkSize)','out int processedCount)').Replace('Math.Min(guards.Length, chunkSize)','Math.Min(guards.Length, 32)')
            }
            'H52' {
                $walk=Get-Region $body '                int index = 0;' '                    ArgumentNullException.ThrowIfNull(guard,'
                $body=$body.Replace($walk,"                foreach (var guard in chunk)`n                {`n")
            }
            'H53' {
                $region=Get-Region $body '    private bool TryTrackRangeCore(' '#pragma warning restore RCS1231'
                $redirect=$region.Replace('return false;','goto Rejected;').Replace('        return true;',"        return true;`n    Rejected:`n        return false;")
                $body=$body.Replace($region,$redirect)
            }
        }
    }
    if($body -ceq $control){throw "Unchanged $id"}
    $body=$body.Replace('X04Tracker',$id+'Tracker') -replace '(?m)[ \t]+$',''
    $path="$Destination/$id.g.cs"
    if(!(Test-Path $path) -or [IO.File]::ReadAllText($path) -cne $body){[IO.File]::WriteAllText($path,$body)}
}
