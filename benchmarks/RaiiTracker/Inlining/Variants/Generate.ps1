#requires -Version 7.2
param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
. "$PSScriptRoot/../Policies.ps1"
& "$PSScriptRoot/../../ProbePolicy/Variants/Generate.ps1" -Destination $Destination
function Read-Variant([string]$name){ (Get-Content "$Destination/$name.g.cs" -Raw).Replace("`r`n","`n") }
function Get-Fragment([string]$body,[string]$from,[string]$to){
    $a=$body.IndexOf($from,[StringComparison]::Ordinal)
    if($a -lt 0){throw $from}
    $b=$body.IndexOf($to,$a+$from.Length,[StringComparison]::Ordinal)
    if($b -le $a){throw $to}
    $body.Substring($a,$b-$a)
}
$source=Read-Variant H34
$walk=Get-Fragment $source '                int index = 0;' '                    ArgumentNullException.ThrowIfNull(guard,'
$each=Get-Fragment (Read-Variant H52) '                foreach (var guard in chunk)' '                    ArgumentNullException.ThrowIfNull(guard,'
$standard=$source.Replace($walk,$each)
$fixed=$standard.Replace('out processedCount, 32);','out processedCount);').Replace('out int processedCount, int chunkSize)','out int processedCount)').Replace('Math.Min(guards.Length, chunkSize)','Math.Min(guards.Length, 32)')
$no='[MethodImpl(MethodImplOptions.NoInlining)]'
$inline='[MethodImpl(MethodImplOptions.AggressiveInlining)]'
$core='    private bool TryTrackRangeCore('
$check='if (State != RaiiGuardState.Active || _count < 0) return false;'
$reject='throw new ArgumentException("Each element must derive from RaiiGuard or AsyncRaiiGuard.", nameof(guards));'
$unsupported=$reject.Replace('nameof(guards)','"guards"')
$filter='guard is RaiiGuard or AsyncRaiiGuard'
$read='ReferenceEquals(guard, this) || guard.IsDisposed'
$dispatch=Get-Fragment $fixed '                    if (RaiiGuard.Plain(guard)' '                    AppendLiveLocked(guard);'
$fallback=$dispatch.Substring($dispatch.IndexOf("                    else if ($filter)",[StringComparison]::Ordinal))
$validate="if (guard is not RaiiGuard and not AsyncRaiiGuard) $unsupported"
$common=@"
                    var sync = RaiiGuard.Plain(guard);
                    var other = sync is null ? AsyncRaiiGuard.PlainAsync(guard) : null;
                    if (sync is null && other is null && guard is not RaiiGuard and not AsyncRaiiGuard)
                        $reject
                    $check
                    if (sync is not null ? sync.IsDisposed : other is not null ? other.IsDisposed : ($read))
                        goto Accepted;
"@+"`n"
$thrower=@"
    $no
    private static void ThrowUnsupported() =>
        $unsupported
"@
$guarded=@"
                    else
                    {
                        if (guard is not RaiiGuard and not AsyncRaiiGuard) $reject
                        $check
                        if ($read) goto Accepted;
                    }
"@+"`n"
$slots=Get-Fragment $fixed '            if (slot.IsAllocated)' "`n        }"
$signature='    public bool TryTrackRange(ReadOnlySpan<IRaiiGuard> guards, out int processedCount)'
$original=Get-Fragment $standard $signature '        processedCount = 0;'
$seen=@{}
foreach($id in ($policies|Where-Object {$_ -match '^[IJK]'})){
    $body=if($id -eq 'I11' -or $id -match '^I[23]'){$standard}else{$fixed}
    $helper=''
    $steps=switch($id){
        K1 {'I21'}
        K2 {'I35'}
        K3 {'I21','I35'}
        K4 {'I21','I35','I51'}
        K5 {'I21','I35','I52'}
        K6 {'I21','I35','J12'}
        K7 {'I21','I35','J42'}
        I55 {'I52','I51','I54'}
        default {$id}
    }
    foreach($key in $steps){
        switch -Wildcard ($key){
            I13 {
                $range=Get-Fragment $body $core '#pragma warning restore RCS1231'
                $body=$body.Replace($range,$range.Replace('return false;','goto Rejected;').Replace('        return true;',"        return true;`n    Rejected:`n        return false;"))
            }
            I21 { $body=$body.Replace($core,"    $no`n$core") }
            I22 { $body=$body.Replace($original,"    $no`n$signature`n    {`n").Replace("guards.Length, chunkSize","guards.Length, 32") }
            I23 {
                $body=$body.Replace($core,"    $no`n$core").Replace('!TryTrackRange(guards, out _)','!TryTrackRangeCore(guards, out _, 32)')
            }
            'I3*' {
                if($key -in 'I31','I35'){
                    $body=$body.Replace('        public void Compact(',"        $no`n        public void Compact(")
                }
                if($key -in 'I32','I34','I35'){
                    $body=$body.Replace('        private WeakGCHandle<IRaiiGuard>[] GrowPrimary(',"        $no`n        private WeakGCHandle<IRaiiGuard>[] GrowPrimary(").Replace('        private GCHandle[] GrowPrimary(',"        $no`n        private GCHandle[] GrowPrimary(")
                }
                if($key -in 'I33','I34','I35'){
                    $body=$body.Replace('        private void AddOverflow(',"        $no`n        private void AddOverflow(")
                }
            }
            'I4*' {
                foreach($site in 'AppendLiveLocked','Add'){
                    $prefix=if($site -eq 'Add'){"        $inline`n        public void Add("}else{"    $inline`n    private void AppendLiveLocked("}
                    $mode=if($site -eq 'Add'){'DADAN'[[int]$key[2].ToString()-1]}else{'ADDNA'[[int]$key[2].ToString()-1]}
                    if($mode -eq 'D'){$body=$body.Replace($prefix,$prefix.Split("`n")[1])}
                    if($mode -eq 'N'){$body=$body.Replace($prefix,$prefix.Replace($inline,$no))}
                }
            }
            I51 {
                $body=$body.Replace($reject,'ThrowUnsupported();')
                $helper=$thrower
            }
            I52 { $body=$body.Replace($dispatch,$common) }
            I53 {
                $body=$body.Replace('            ref var slot = ref handles[index];', '            ref var slot = ref ((uint)index < (uint)handles.Length
                ? ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(handles), index)
                : ref handles[index]);')
            }
            I54 {
                # H34 already joins the count update. Make the fresh slot the first branch
                # and leave both arms through the same post-success increment.
                $allocated=Get-Fragment $slots "#if NET10_0_OR_GREATER" "`n            }"
                $fresh=$slots.Substring($slots.LastIndexOf('#if NET10_0_OR_GREATER',[StringComparison]::Ordinal)).Split('#endif',2)[0]+'#endif'
                $body=$body.Replace($slots,$slots.Replace('if (slot.IsAllocated)','if (!slot.IsAllocated)').Replace($allocated,'__swap__').Replace($fresh,$allocated).Replace('__swap__',$fresh))
            }
            J11 {
                $body=$body.Replace($fallback,"                    else`n                    {`n                        Validate(guard);`n                        $check`n                        if ($read) goto Accepted;`n                    }`n")
                $helper="    $no`n    private static void Validate(IRaiiGuard guard)`n    {`n        $validate`n    }"
            }
            J12 {
                $body=$body.Replace($fallback,'                    else
                    {
                        if (!CheckOther(guard, out var skip)) return false;
                        if (skip) goto Accepted;
                    }
')
                $helper=@"
    $no
    private bool CheckOther(IRaiiGuard guard, out bool skip)
    {
        $validate
        skip = false;
        $check
        skip = $read;
        return true;
    }
"@
            }
            J13 {
                $body=$body.Replace($fallback,'                    else
                    {
                        if (!TrackOther(guard)) return false;
                        goto Accepted;
                    }
')
                $helper="    $no`n    private bool TrackOther(IRaiiGuard guard)`n    {`n        $validate`n        return TryTrackLocked(guard);`n    }"
            }
            J21 { $body=$body.Replace($fallback,$guarded) }
            J22 {
                # A single validated path uses a local dispatch code, with no state read before validation.
                $body=$body.Replace($dispatch,@"
                    int kind = RaiiGuard.Plain(guard) is not null ? 1 :
                        AsyncRaiiGuard.PlainAsync(guard) is not null ? 2 : 0;
                    if (kind == 0 && guard is not RaiiGuard and not AsyncRaiiGuard)
                        $reject
                    $check
                    if (kind == 1 ? ((RaiiGuard)guard).IsDisposed :
                        kind == 2 ? ((AsyncRaiiGuard)guard).IsDisposed : ($read)) goto Accepted;
"@+"`n")
            }
            'J3*' {
                # Only sealed wrappers may bypass a reimplemented interface getter.
                $sync='RaiiGuard.IntState(guard) is { } s'
                $async='AsyncRaiiGuard.IntState(guard) is { } a'
                if($key -eq 'J32'){
                    $sync='guard is RaiiGuard<IDisposable> s'
                    $async='guard is AsyncRaiiGuard<IAsyncDisposable> a'
                }
                $body=$body.Replace($fallback,@"
                    else if ($sync)
                    {
                        $check
                        if (s.IsDisposed) goto Accepted;
                    }
                    else if ($async)
                    {
                        $check
                        if (a.IsDisposed) goto Accepted;
                    }
"@+"`n"+$fallback)
            }
            'J4*' {
                $body=$body.Replace($fallback,$fallback.Replace('guard.IsDisposed','ReadOther(guard)'))
                $attr=if($key -eq 'J42'){"    $no`n"}else{''}
                $helper=$attr+'    private static bool ReadOther(IRaiiGuard guard) => guard.IsDisposed;'
            }
        }
    }
    if($helper){$body=$body.TrimEnd().TrimEnd('}').TrimEnd()+"`n`n$helper`n}`n"}
    if($body -eq $fixed -and $id -ne 'I12'){throw "Unchanged $id"}
    if($seen.ContainsKey($body)){throw "Duplicate $id and $($seen[$body])"}
    $seen[$body]=$id
    $body=$body.Replace('H34Tracker',$id+'Tracker')
    $path="$Destination/$id.g.cs"
    if(!(Test-Path $path) -or [IO.File]::ReadAllText($path) -cne $body){[IO.File]::WriteAllText($path,$body)}
}
foreach($guard in 'RaiiGuard','AsyncRaiiGuard'){
    $body=(Read-Variant $guard).TrimEnd().TrimEnd('}').TrimEnd()
    $body+="`n    internal static $guard`? IntState(IRaiiGuard guard) => guard as DeferredGuard<int>;`n}`n"
    [IO.File]::WriteAllText("$Destination/$guard.g.cs",$body)
}
