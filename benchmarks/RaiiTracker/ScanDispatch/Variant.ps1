param([string]$Name)
$recipes=@{
    Mix93='D1 B1'; Mix94='D1 A1 B1'; Mix95='D1 A2 B1'; Mix96='D1 A5 B1'
    Mix97='D1 A6 B1'; Mix98='D2 D3 B1'; Mix99='D2 A5 B1'; Mix100='D3 A7 B1'
    Mix101='D6 C8 B1'; Mix102='D7 A5 B1'; Mix103='D8 A6 C5'; Mix104='D8 A5 A7 B1'
    SharedExit='D1 C7 B6'; LocalExit='D1 C7'; LocalBool='D1 C7 B1'
    Restart='D1 A8 B1'; ArrayExit='D1 A7 B1'; Outline='D1 A7 B6'
    LocalRead='D5 B4'; LocalCall='D5 B5'; DirectRead='D1 B4'; DirectCall='D1 B5'
    SyncResume='D1 B5 Resume'; QuickResume='D1 B4 Resume'; ShortResume='D5 B5 Resume'
    Recheck='D1 B5 Countdown'
}
if($Name -notin (& "$PSScriptRoot/Policies.ps1") -and !$recipes.ContainsKey($Name)){throw $Name}
$parts=if($recipes.ContainsKey($Name)){$recipes[$Name].Split(' ')}else{@($Name)}
$body=$firstSync
$yes='[MethodImpl(MethodImplOptions.AggressiveInlining)]'
$no='[MethodImpl(MethodImplOptions.NoInlining)]'
if($parts -match '^D'){$body=& "$PSScriptRoot/Writer.ps1" $body $parts}

# Apply changes only to the shared Native AOT scanner. The JIT retains its profiled loop.
$start="        public bool Scan(int count"
$end='        public void Clear(int index)'
$scan=Segment $body $start $end
$original=$scan
$loop='            for (var i = 0; i < length; i++)'
$read=Segment $scan '                // Native AOT cannot profile' '                if (Volatile.Read(ref threshold)'
$types='guard is RaiiGuard.DeferredGuard<Action> sync'
$async='guard is AsyncRaiiGuard.DeferredGuard<Func<ValueTask>> asyncGuard'
$syncRead='sync.IsDisposed'
$asyncRead='asyncGuard.IsDisposed'
$fallback='guard.IsDisposed'
$helpers=''
if('B4' -in $parts){$asyncRead='asyncGuard.ReadB1()'}
if('B5' -in $parts -or 'B6' -in $parts){
    $asyncRead='ReadAsync(asyncGuard)'
    $helpers+="        $no`n        private static bool ReadAsync(AsyncRaiiGuard.DeferredGuard<Func<ValueTask>> item) => item.IsDisposed;`n`n"
    if('B6' -in $parts){$body=$body.Replace('skip = asyncGuard.IsDisposed;', 'skip = GuardEntries.ReadAsync(asyncGuard);');$helpers=$helpers.Replace('private static','public static')}
}
if('B8' -in $parts -or 'C3' -in $parts){
    $fallback='ReadOther(guard)'
    $other=if('B8' -in $parts){"$async ? $asyncRead : guard.IsDisposed"}else{'guard.IsDisposed'}
    $helpers+="        $no`n        private static bool ReadOther(IRaiiGuard guard) => $other;`n`n"
}
$probe="var disposed = $types ? $syncRead : $async ? $asyncRead : $fallback;"
if($parts -match '^(C1|C3|C8|B8)$'){$probe="var disposed = $types ? $syncRead : $fallback;"}
if('C2' -in $parts){$probe="bool disposed; if ($types) disposed = sync.IsDisposed; else disposed = guard.IsDisposed;"}
if('C4' -in $parts){
    $probe="bool disposed; if ($types) { disposed=sync.IsDisposed; if(!disposed && Volatile.Read(ref threshold)==int.MaxValue) continue; } else disposed = $async ? $asyncRead : $fallback;"
}
if('C5' -in $parts){$probe="bool disposed; if ($types) disposed=sync.IsDisposed; else if ($async) disposed=asyncGuard.ReadB1(); else disposed=guard.IsDisposed;"}
if('C6' -in $parts){
    $probe="var disposed = ReadDisposed(guard);"
    $helpers+="        $no`n        private static bool ReadDisposed(IRaiiGuard guard) => $types ? $syncRead : $async ? $asyncRead : $fallback;`n`n"
}
if('Resume' -in $parts){
    # A custom run need not suppress the cheap synchronous check. A sync
    # match also re-enables recognition of ordinary alternating sequences.
    $scan=Swap $scan $loop ("            bool custom=false;`n"+$loop)
    $probe="bool disposed; if ($types) { custom=false; disposed=sync.IsDisposed; } else if (!custom && $async) disposed=$asyncRead; else { custom=true; disposed=guard.IsDisposed; }"
}elseif('Countdown' -in $parts){
    $scan=Swap $scan $loop ("            int remaining=0;`n"+$loop)
    $probe="bool disposed; if (remaining>0) { remaining--; disposed=guard.IsDisposed; } else if ($types) disposed=sync.IsDisposed; else if ($async) disposed=$asyncRead; else { remaining=3; disposed=guard.IsDisposed; }"
}elseif($parts -match '^(A[56]|C8)$'){
    # Keep the already read target alive. Never re-read a weak handle to decide
    # how to process the current item after deciding to leave the fast prefix.
    $copy=Segment $scan $loop "            return true;"
    $generic=Swap $copy $read "                var disposed = guard.IsDisposed;`n"
    $extra=if('C8' -in $parts){''}else{"else if ($async) disposed = $asyncRead;"}
    $probe="bool disposed; if ($types) disposed = sync.IsDisposed; $extra else { disposed = guard.IsDisposed; if (Volatile.Read(ref threshold) != int.MaxValue) return false; if (disposed) { slots[i].SetTarget(null!); holes=true; } "
    if('A6' -in $parts){
        $probe+='return ScanTail(ref slots, i + 1, length, ref threshold, ref holes); }'
        $decl=Segment $scan "        $no" '            // A getter'
        $decl=$decl.Replace('ScanPart(','ScanTail(').Replace('slots, int length','slots, int start, int length')
        $helpers+=$decl+$generic.Replace('var i = 0','var i = start')+"            return true;`n        }`n`n"
    }else{
        $probe+='start=i+1; goto Generic; }'
        $scan=Swap $scan $loop ("            int start;`n"+$loop)
        $scan=Swap $scan '            return true;' ("            return true;`n        Generic:`n"+$generic.Replace('var i = 0','var i = start')+'            return true;')
    }
}elseif($parts -match '^(A[123478]|C7)$'){
    $carry=$parts -match '^A[1-4]$'
    if($carry){
        $scan=$scan.Replace('return ScanPart(ref _handles','int misses=0; return ScanPart(ref _handles').Replace('ref threshold, ref holes)','ref threshold, ref holes, ref misses)').Replace('int length, ref int threshold, ref bool holes)','int length, ref int threshold, ref bool holes, ref int misses)')
    }else{$scan=Swap $scan $loop ("            int misses=0;`n"+$loop)}
    $limit=if('A2' -in $parts){2}elseif('A3' -in $parts){3}else{1}
    $reset=if($limit -gt 1){'misses=0;'}else{''}
    $prefix=if('A8' -in $parts){'if ((i & 15)==0) misses=0;'}else{''}
    $probe="$prefix bool disposed; if(misses >= $limit) disposed=guard.IsDisposed; else if ($types) { $reset disposed=$syncRead; } else if ($async) { $reset disposed=$asyncRead; } else { misses++; disposed=guard.IsDisposed; }"
    if('A4' -in $parts){
        $probe="bool disposed; if (misses>=100) disposed=guard.IsDisposed; else if ($types) { if(misses<40) misses+=10; disposed=$syncRead; } else if ($async) { if(misses<40) misses+=10; disposed=$asyncRead; } else { if(misses<40) misses+=11; disposed=guard.IsDisposed; } if(misses>=42 && misses<=44) misses=100;"
    }
    if('C7' -in $parts){
        $probe="bool disposed; if(misses==0 && $types) disposed=$syncRead; else if(misses==0 && $async) disposed=$asyncRead; else {misses=1;disposed=guard.IsDisposed;}"
    }
}
if($parts -match '^[AC]|^B[4568]$'){$scan=Swap $scan $read ("                "+$probe+"`n")}
$body=Swap $body $original ($scan+$helpers)
if(!$env:RAII_FIRST_SINGLE -and ($parts -match '^B[1237]$')){
    $access=@($parts|Where-Object {$_ -match '^B[1237]$'})[0]
    $body=$body.Replace('asyncGuard.IsDisposed',"asyncGuard.Read$access()")
}
$body
