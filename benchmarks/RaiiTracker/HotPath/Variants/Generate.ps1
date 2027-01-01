#requires -Version 7.2
param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
. "$PSScriptRoot/../Policies.ps1"
& "$PSScriptRoot/../../Fallback/Variants/Generate.ps1" -Destination $Destination
function Read-Control([string]$name) { (Get-Content "$Destination/$name.g.cs" -Raw).Replace("`r`n","`n") }
$original=Read-Control B
$split=Read-Control F1
$ai='[MethodImpl(MethodImplOptions.AggressiveInlining)]'
$ni='[MethodImpl(MethodImplOptions.NoInlining)]'
$bad='throw new ArgumentException("Each element must derive from RaiiGuard or AsyncRaiiGuard.", nameof(guards));'
$active='if (State != RaiiGuardState.Active || _count < 0) return false;'
$compactStart=$original.IndexOf('        if (_count >= _compactionThreshold)')
$compactEnd=$original.IndexOf('        _entries.Add(_count, guard);',$compactStart)
$compact=$original.Substring($compactStart,$compactEnd-$compactStart)
$compaction=$compact.Substring($compact.IndexOf('            _entries.Compact')).Split('}')[0].TrimEnd()
$storage=$original.IndexOf('        public void Add(int index')
$storeEnd=$original.IndexOf('        private WeakGCHandle<IRaiiGuard>[] GrowPrimary',$storage)
$storageText=$original.Substring($storage,$storeEnd-$storage)
$oldAdd=$storageText.Substring(0,$storageText.LastIndexOf('#if')).TrimEnd()
if (!$split.Contains($compact) -or !$oldAdd.Contains('GCHandle.Alloc') -or !$original.Contains($bad)) {throw 'Review tracker anchors'}

# Branches complete validation and disposal checks before converging on the store.
function New-Dispatch([string]$kind){
    $shared=$kind -in 'bool','join'
    $header=if($kind -eq 'bool'){'bool live = false;'}else{''}
    $footer=switch($kind){
        'bool' {'if (live) AppendLiveLocked(guard);'}
        'join' {"AppendLiveLocked(guard);`n                Accepted:"}
        default {''}
    }
    function Get-Arm([string]$condition,[string]$skip){
        $decision=if($kind -eq 'bool'){"live = !($skip);"}elseif($shared){"if ($skip) goto Accepted;"}else{"if (!($skip)) AppendLiveLocked(guard);"}
        "$condition`n                    {`n                        $active`n                        $decision`n                    }"
    }
    $s=Get-Arm 'if (RaiiGuard.Plain(guard) is { } sync)' 'sync.IsDisposed'
    $a=Get-Arm 'if (AsyncRaiiGuard.PlainAsync(guard) is { } asyncGuard)' 'asyncGuard.IsDisposed'
    $other='ReferenceEquals(guard, this) || guard.IsDisposed'
    $fallback=Get-Arm 'if (guard is RaiiGuard or AsyncRaiiGuard)' $other
    $syncBase=Get-Arm 'if (guard is RaiiGuard)' $other
    $asyncBase=Get-Arm 'if (guard is AsyncRaiiGuard)' $other
    $chain=switch($kind){
        'sync' { $s,$syncBase,$a,$asyncBase }
        'async' { $a,$asyncBase,$s,$syncBase }
        'base' {
            Get-Arm 'if (guard is RaiiGuard)' "RaiiGuard.Plain(guard) is { } sync ? sync.IsDisposed : $other"
            Get-Arm 'if (guard is AsyncRaiiGuard)' "AsyncRaiiGuard.PlainAsync(guard) is { } asyncGuard ? asyncGuard.IsDisposed : $other"
        }
        default { $s,$a,$fallback }
    }
    $code=$chain -join "`n                    else "
    @"
                    $header
                    $code
                    else
                    {
                        $bad
                    }
                    $footer
                    processedCount++;
"@
}

# 1 compact, 2 capacity, 3 unallocated slot, 4 all, 5 all plus exception.
function New-Store([int]$cold,[int]$slot,[string]$addAttr){
    $byref=$slot -in 1,2,3,4
    $unsafe=$slot -in 2,4
    $early=$slot -in 3,4
    $grow=$cold -in 2,4,5
    $allocate=$cold -in 3,4,5
    $location=if($unsafe){'Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(handles), index)'}else{'handles[index]'}
    $target=if($byref){'slot'}else{'handles[index]'}
    $reference=if($byref){"ref var slot = ref $location;"}else{''}
    $assign=@"
#if NET10_0_OR_GREATER
                $target.SetTarget(guard);
#else
                $target.Target = guard;
#endif
"@
    $create=@"
#if NET10_0_OR_GREATER
                $target = new(guard, trackResurrection: false);
#else
                $target = GCHandle.Alloc(guard, GCHandleType.Weak);
#endif
"@
    $allocationMethod=''
    if($allocate){
        $allocationMethod=@"

        $ni
        private void AllocateSlow(int index, IRaiiGuard guard)
        {
            var handles = _handles;
$($create.Replace('slot =','handles[index] ='))
        }
"@
        $create='                AllocateSlow(index, guard);'
    }
    $write=@"
            $reference
            if ($target.IsAllocated)
            {
$assign
            }
            else
            {
$create
            }
"@
    # The slow helper always uses checked indexing after a resize or cache swap.
    $checked=$write.Replace($location,'handles[index]')
    $slow=@"
            if (index >= PRIMARY_CAPACITY)
            {
                AddOverflow(index - PRIMARY_CAPACITY, guard);
                return;
            }
            var handles = GrowPrimary(index);
$checked
"@
    $extra=''
    if($grow -or $early){
        $extra=@"

        $ni
        private void CapacitySlow(int index, IRaiiGuard guard)
        {
$slow
        }
"@
        $resize='                CapacitySlow(index, guard);
                return;'
    }else{
        $resize='                if (index >= PRIMARY_CAPACITY)
                {
                    AddOverflow(index - PRIMARY_CAPACITY, guard);
                    return;
                }
                handles = GrowPrimary(index);'
        if($unsafe){
            # Only the already-proven in-range branch may use Unsafe.Add.
            $resize+="`n                {`n"+$checked.Replace('slot','grownSlot')+"`n                }`n                return;"
        }
    }
    if($early){
        $write=@"
            $reference
            if (!$target.IsAllocated)
            {
$create
                return;
            }
$assign
"@
    }
    @"
        $addAttr
        public void Add(int index, IRaiiGuard guard)
        {
            var handles = _handles;
            if ((uint)index >= (uint)handles.Length)
            {
$resize
            }
$write
        }
$extra
$allocationMethod
"@
}
# Each tuple selects dispatch, cold paths, slot access and the inlining policy.
$combinations=@{
    X01='bool,4,0,0'; X02='join,4,0,0'
    X03='bool,4,1,0'; X04='join,4,1,0'
    X05='bool,4,2,0'; X06='join,4,2,0'
    X07='bool,4,3,0'; X08='join,4,3,0'
    X09='bool,4,4,0'; X10='join,4,4,0'
    X11='bool,5,4,2'; X12='join,5,4,2'
    X13='bool,5,4,3'; X14='join,5,4,3'
    X15='sync,5,4,5'; X16='async,5,4,5'; X17='base,5,4,5'
    X18='split,5,4,5'
}
foreach($id in $policies | Where-Object {$_ -notin 'B','F1','C'}){
    $kind='split'; $cold=0; $slot=0; $inline=0
    $number=[int]$id.Substring(2)
    switch ($id.Substring(0,2)){
        'G1' { $kind=if($number -eq 1){'bool'}else{'join'} }
        'G2' { $cold=$number }
        'Y2' { $cold=$number; $kind='original' }
        'G3' { $inline=$number; if($number -gt 1){$cold=4} }
        'G4' { $kind=@('sync','async','base')[$number-1] }
        'G5' { $slot=$number }
        default { $kind,$cold,$slot,$inline=$combinations[$id].Split(',');$cold=[int]$cold;$slot=[int]$slot;$inline=[int]$inline }
    }
    $body=if($kind -eq 'original'){$original.Replace('RaiiTracker',$id+'Tracker')}else{$split.Replace('F1Tracker',$id+'Tracker')}
    if($kind -notin 'original','split'){
        $first=$body.IndexOf('                    if (RaiiGuard.Plain')
        $last=$body.IndexOf("`n                }`n            }`n`n            guards =",$first)
        $body=$body.Substring(0,$first)+(New-Dispatch $kind)+$body.Substring($last)
    }
    if($slot -eq 5){
        $start=$body.IndexOf('                int index = 0;')
        $end=$body.IndexOf('                    ArgumentNullException.ThrowIfNull(guard,',$start)
        $body=$body.Substring(0,$start)+"                foreach (var guard in chunk)`n                {`n"+$body.Substring($end)
    }
    $methods=''
    if($cold -in 1,4,5){
        $body=$body.Replace($compact,"        if (_count >= _compactionThreshold) CompactSlow();`n")
        $methods+="`n    $ni`n    private void CompactSlow()`n    {`n$compaction`n    }`n"
    }
    if($cold -eq 5){
        $body=$body.Replace($bad,'ThrowInvalid(nameof(guards));')
        $methods+="`n    [DoesNotReturn]`n    $ni`n    private static void ThrowInvalid(string parameter)`n    {`n        "+$bad.Replace('nameof(guards)','parameter')+"`n    }`n"
    }
    $appendAttr=switch($inline){1 {''} 3 {''} 4 {$ni} default {$ai}}
    $addAttr=if($inline -in 1,2){''}else{$ai}
    if($kind -ne 'original'){
        $body=$body.Replace("$ai`n    private void AppendLiveLocked","$appendAttr`n    private void AppendLiveLocked")
    }
    if($cold -ge 2 -or $slot -in 1,2,3,4 -or $inline){
        $body=$body.Replace("        $ai`n"+$oldAdd,(New-Store $cold $slot $addAttr))
    }
    if(($slot -in 2,4) -ne $body.Contains('Unsafe.Add(') -or ($cold -in 2,4,5) -and !$body.Contains('CapacitySlow(')){throw $id}
    $body=$body.Insert($body.LastIndexOf('}'),$methods) -replace '(?m)[ \t]+$',''
    $path="$Destination/$id.g.cs"
    if(!(Test-Path $path) -or [IO.File]::ReadAllText($path) -cne $body){[IO.File]::WriteAllText($path,$body)}
}

