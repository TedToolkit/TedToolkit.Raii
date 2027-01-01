param([string]$Code,[string[]]$Features)
$scan=Segment $Code '        public bool Scan(int count' '        public void Clear(int index)'
$original=$scan
$read='var disposed = guard.IsDisposed;'
$fast='guard is RaiiGuard.DeferredGuard<Action> sync ? sync.IsDisposed : '
$async='guard is AsyncRaiiGuard.DeferredGuard<Func<ValueTask>> deferred ? deferred.IsDisposed : '
if($Features -match '^C[1238]$'){
    $special=if('C1' -in $Features){$fast}elseif('C8' -in $Features -and 'C2' -notin $Features){$async+$fast}else{$fast+$async}
    $fallback='guard.IsDisposed'
    if('C3' -in $Features){
        $scan+="        $no`n        private static bool ReadOther(IRaiiGuard guard) => guard.IsDisposed;`n`n"
        $fallback='ReadOther(guard)'
    }
    $scan=Swap $scan $read "var disposed = $special$fallback;"
    if('C8' -notin $Features -and 'C3' -notin $Features){
        $jit=Segment $Code '    private bool CompactLocked()' '    private sealed class GuardEntries'
        $Code=Swap $Code $jit (Swap $jit $read "var disposed = $special$fallback;")
    }
}
$loop=Segment $scan '            for (var i = 0; i < length; i++)' '            return true;'
if('C4' -in $Features){
    $first=$loop.Replace('for (var i = 0; i < length; i++)','var i = 0; for (; i < length; i++)').Replace("holes = true;`n                    continue;",'holes = true; i++; break;')
    $first=$first.Replace("holes = true;`n                }","holes = true; i++; break;`n                }")
    $rest=$loop.Replace('for (var i = 0; i < length; i++)','for (; i < length; i++)')
    $scan=Swap $scan $loop ($first+$rest)
}
if('C5' -in $Features){
    $clear=Segment $scan "#if NET10_0_OR_GREATER`n                    slots[i].SetTarget" '                    holes = true;'
    $scan=Swap $scan $clear "                    ClearScanned(ref slots,i);`n"
    $scan+=@"
        $no
#if NET10_0_OR_GREATER
        private static void ClearScanned(ref WeakGCHandle<IRaiiGuard>[] slots, int i)
#else
        private static void ClearScanned(ref GCHandle[] slots, int i)
#endif
        {
$clear        }

"@+$lf
}
if('C6' -in $Features){
    $scan=Swap $scan 'for (var i = 0; i < length; i++)' 'if (length == 0) return true; var i = 0; do'
    $scan=Swap $scan "            }`n`n            return true;" "            } while (++i < length);`n`n            return true;"
}
if('C7' -in $Features){
    $part=$scan.Substring($scan.IndexOf("        $no"))
    $scan=$scan.Replace('ScanPart(ref _overflow','ScanOverflow(ref _overflow')+$part.Replace('ScanPart(','ScanOverflow(')
}
if('D1' -in $Features){
    $scan=$scan.Replace('slots[i].TryGetTarget','var current = slots; current[i].TryGetTarget').Replace('(IRaiiGuard?)slots[i].Target','(IRaiiGuard?)slots[i].Target')
    $Code=Swap $Code '            if (index == _overflow.Length)' "            var array = _overflow;`n            if (index == array.Length)"
    $Code=$Code.Replace('Array.Resize(ref _overflow, capacity);','Array.Resize(ref _overflow, capacity); array = _overflow;').Replace('_overflow[index] = new(guard','array[index] = new(guard').Replace('_overflow[index] = GCHandle.Alloc','array[index] = GCHandle.Alloc')
}
if('D2' -in $Features){
    # Slot references end before the first possible user callback.
    $scan=Swap $scan 'slots[i].TryGetTarget(out var guard);' 'ref var slot = ref slots[i]; slot.TryGetTarget(out var guard);'
    $Code=Swap $Code '_overflow[index] = new(guard, trackResurrection: false);' 'ref var target = ref _overflow[index]; target = new(guard, trackResurrection: false);'
}
if('D3' -in $Features){
    $scan=Swap $scan 'slots[i].TryGetTarget(out var guard);' @'
var array = slots;
                if ((uint)i >= (uint)array.Length) throw new IndexOutOfRangeException();
                Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(array), i).TryGetTarget(out var guard);
'@
}
if('D4' -in $Features){
    $scan=Swap $scan 'i < length; i++' '(uint)i < (uint)length; i++'
    $Code=Swap $Code 'if (index == _overflow.Length)' 'if ((uint)index >= (uint)_overflow.Length)'
}
if('D5' -in $Features){
    # Keep the holder live across the final handle read, but shorten the
    # lifetime of index and the array reference across allocation.
    $Code=Swap $Code '_overflow[index] = new(guard, trackResurrection: false);' @'
var handle = new WeakGCHandle<IRaiiGuard>(guard, trackResurrection: false);
            _overflow[index] = handle;
'@
    $scan=$scan.Replace('var disposed = guard.IsDisposed;', 'bool disposed; { var current = guard; disposed = current.IsDisposed; }')
}
if('D6' -in $Features){
    $growth=Segment $Code '                // Allow a short spill' '                Array.Resize(ref _overflow, capacity);'
    $Code=Swap $Code $growth "                var capacity = NextOverflow(index);`n"
    $scan+="        $no`n        private static int NextOverflow(int index)`n        {`n$growth            return capacity;`n        }`n`n"
}
if('D7' -in $Features){
    $scan=Swap $scan 'if (disposed)' 'if (!disposed) continue;'
    $Code=Swap $Code 'if (index == _overflow.Length)' 'if (index != _overflow.Length) goto Store;'
    $Code=Swap $Code "            Array.Resize(ref _overflow, capacity);`n            }" "            Array.Resize(ref _overflow, capacity);`n            }`n        Store:"
}
Swap $Code $original $scan
