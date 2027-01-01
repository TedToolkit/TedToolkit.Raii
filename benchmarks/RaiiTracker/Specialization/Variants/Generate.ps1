#requires -Version 7.2
param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
& "$PSScriptRoot/../../LoopLayout/Variants/Generate.ps1" $Destination
. "$PSScriptRoot/../Policies.ps1"
$dir=(New-Item -Type Directory -Force "$Destination/Specialization").FullName
function Template($name){(Get-Content "$Destination/$name.g.cs" -Raw).Replace("`r`n","`n")}
function Section($text,$start,$end){
    $i=$text.IndexOf($start,[StringComparison]::Ordinal)
    $j=$text.IndexOf($end,$i,[StringComparison]::Ordinal)
    if($i -lt 0 -or $j -le $i){throw "Template drift $start"}
    $text.Substring($i,$j-$i)
}
$k1=Template LoopLayout/K1
$core=Section $k1 'private bool TryTrackRangeCore' '#pragma warning restore RCS1231'
$chunk=Section $core 'Type? lastSync' "`n            }`n`n            guards ="
$tail=$chunk.Substring($chunk.LastIndexOf('while (index < chunk.Length)'))
$prefix=$chunk.Substring(0,$chunk.LastIndexOf('while (index < chunk.Length)')).TrimEnd()
$remaining=Section (Template LoopLayout/Q1) 'private bool RemainingLocked' '#pragma warning restore RCS1231'
$x1=Section (Template LoopLayout/X1) 'foreach (var guard in chunk)' "`n            }`n`n            guards ="
$b32=Section (Template B) 'private bool TryTrackRangeCore' '#pragma warning restore RCS1231'
$noinline='[MethodImpl(MethodImplOptions.NoInlining)]'
$gate='if (State != RaiiGuardState.Active || _count < 0) return false;'
$self='ReferenceEquals(guard, this) || '
$plain=Section $prefix 'if (RaiiGuard.Plain' "else`n                    {`n                        Type key"
$combos=@{
    W1='R1';W2='R2';W3='R2 U2';W4='R3 T1';W5='S1 U2';W6='S4';W7='S4 T3 U2'
    W8='S5 T1 U3';W9='S4 R2 T3 U5';W10='S4 T3 U2 V2';W11='S4 R2 T3 U5 V2';W12='S4 T3 U2 V4'
}
# Emit a separate source body, never a policy dispatch inside the timed code.
function Has([string]$flag){$flag -in $flags}
function Check-Family([bool]$async,[bool]$miss){
    $slot=if($async){'lastAsync'}else{'lastSync'}
    $check=if($async){$self+'guard.IsDisposed'}else{'guard.IsDisposed'}
    $update=if($miss){"if (!key.IsCollectible && ($slot is null || ++conflicts == 2)) $slot = key;"}else{''}
    if(Has R3){return "$gate bool skip = $check; $update if (skip) goto Accepted;"}
    if(Has R4){return "$update if (!TryTrackLocked(guard)) return false; goto Accepted;"}
    return "$update $gate if ($check) goto Accepted;"
}
function Cache-Loop{
    $start='Type key = guard.GetType();'
    $sHit=Check-Family $false $false
    $aHit=Check-Family $true $false
    $sMiss=Check-Family $false $true
    $aMiss=Check-Family $true $true
    $setup=''
    $direct=$plain
    $hits=''
    $fast=if(Has T1){'lastSync is not null || lastAsync is not null'}elseif(Has T2){'prefer'}elseif(Has T3){'true'}else{''}
    if(Has T2){$setup='bool prefer = false;';$sHit='prefer = true; '+$sHit;$aHit='prefer = true; '+$aHit}
    if($fast){
        $direct=''
        $start="Type? key = ($fast) ? guard.GetType() : null;"
        $hits=@"
                    if (key is not null && ReferenceEquals(key, lastSync)) { $sHit goto Live; }
                    if (key is not null && ReferenceEquals(key, lastAsync)) { $aHit goto Live; }
                    $plain
                    else goto NotPlain;
                    goto Live;
                    NotPlain:
                    key ??= guard.GetType();
"@
        if(Has T3){$start='Type key = guard.GetType();';$hits=$hits.Replace('key is not null && ','').Replace('key ??= guard.GetType();',';')}
    }
    if(Has T4){
        $hits="if (lastSync is not null && ReferenceEquals(key, lastSync)) { $sHit goto Live; }
                    if (lastAsync is not null && ReferenceEquals(key, lastAsync)) { $aHit goto Live; }"
    }
    if(!$fast -and !(Has T4)){
        $direct=$plain+'else goto Custom; goto Live; Custom:'
        $hits="if (ReferenceEquals(key, lastSync)) { $sHit goto Live; }
                    if (ReferenceEquals(key, lastAsync)) { $aHit goto Live; }"
    }
    if(Has R1){
        $hits=''
        $sMiss=$sMiss.Replace('!key.IsCollectible','!ReferenceEquals(key, lastSync) && !key.IsCollectible').Replace('guard.IsDisposed','((IRaiiGuard)typedSync).IsDisposed')
        $aMiss=$aMiss.Replace('!key.IsCollectible','!ReferenceEquals(key, lastAsync) && !key.IsCollectible').Replace('guard.IsDisposed','((IRaiiGuard)typedAsync).IsDisposed')
    }
    if(Has T4){$direct=$plain+'else goto Custom; goto Live; Custom:'}
    $syncName=if(Has R1){' typedSync'}else{''}
    $asyncName=if(Has R1){' typedAsync'}else{''}
    if(Has R4){$direct=$plain+'else goto Custom; AppendLiveLocked(guard); goto Accepted; Custom:';$hits=$hits.Replace('goto Accepted; goto Live;', 'goto Accepted;')}
    if(Has R2){
        # Two hit sites and two typed miss sites. Keep the interface receiver.
        $syncName=' validatedSync';$asyncName=' validatedAsync'
        $sMiss=$sMiss.Replace('guard.IsDisposed','((IRaiiGuard)validatedSync).IsDisposed')
        $aMiss=$aMiss.Replace('guard.IsDisposed','((IRaiiGuard)validatedAsync).IsDisposed')
    }
    $endLive=if(Has R4){''}else{'Live: AppendLiveLocked(guard);'}
    return @"
                $setup
                while (index < chunk.Length)
                {
                    var guard = chunk[index++];
                    ArgumentNullException.ThrowIfNull(guard, nameof(guards));
                    $direct
                    $start
                    $hits
                    if (guard is RaiiGuard$syncName) { $sMiss }
                    else if (guard is AsyncRaiiGuard$asyncName) { $aMiss }
                    else Reject();
                    $endLive
                Accepted:
                    processedCount++;
                    if (conflicts == 3) break;
                }
"@
}

# The first segment consumes one element at a time. No speculative access
# across a getter. Only already validated, non-collectible keys can seed a slot.
function Admission-Loop{
    $sync=''
    $async='var key = guard.GetType(); if (!key.IsCollectible) { lastAsync = key; enter = true; }'
    $decl=''
    $onPlain=''
    if(Has T3){
        $sync='var key = guard.GetType(); if (!key.IsCollectible) { lastSync = key; enter = true; }'
    }
    if($flags -match '^S[2345]$'){
        $threshold=if(Has S3){3}else{2}
        $decl='int run = 0; Type? seen = null;'
        $sync=@"
if (run >= 0)
                        {
                            Type key = guard.GetType();
                            if (key.IsCollectible) { run = -1; seen = null; }
                            else if (run == 0) { seen = key; run = 1; }
                            else if (!ReferenceEquals(seen,key)) { run = -1; seen = null; }
                            else if (++run == $threshold) { lastSync = key; enter = true; }
                        }
"@
        $onPlain='if (run > 0) { run = -1; seen = null; }'
        if((Has S2) -or (Has S3)){$async="if (run >= 0) { $async }"}
    }
    return @"
                $decl
                while (index < chunk.Length)
                {
                    var guard = chunk[index++];
                    ArgumentNullException.ThrowIfNull(guard, nameof(guards));
                    bool enter = false;
                    bool skip;
                    if (RaiiGuard.Plain(guard) is { } ordinary)
                    {
                        $gate
                        $onPlain
                        skip = ordinary.IsDisposed;
                    }
                    else if (AsyncRaiiGuard.PlainAsync(guard) is { } ordinaryAsync)
                    {
                        $gate
                        $onPlain
                        skip = ordinaryAsync.IsDisposed;
                    }
                    else if (guard is RaiiGuard)
                    {
                        $gate
                        $sync
                        skip = guard.IsDisposed;
                    }
                    else if (guard is AsyncRaiiGuard)
                    {
                        $gate
                        if (ReferenceEquals(guard, this)) { processedCount++; continue; }
                        $async
                        skip = guard.IsDisposed;
                    }
                    else { Reject(); return false; }
                    if (!skip) AppendLiveLocked(guard);
                    processedCount++;
                    if (enter) break;
                }
"@
}
foreach($id in $policies){
    if($id -in 'B','C'){continue}
    if($id -in 'X1','K1','Q1','P4'){Copy-Item "$Destination/LoopLayout/$id.g.cs" $dir -Force;continue}
    $flags=if($combos.ContainsKey($id)){$combos[$id].Split(' ')}else{@($id)}
    $helpers=''
    $suffix=$tail
    $loop=$prefix
    if($flags -match '^[RT]' -or (Has S5)){
        $decl='Type? lastSync = null, lastAsync = null; int conflicts = 0; int index = 0;'
        $admit=if($flags -match '^S' -or (Has T3)){Admission-Loop}else{''}
        $hot=Cache-Loop
        if(Has S5){
            $recovery=(Admission-Loop).Replace('int run = 0;', 'int run = -1;').Replace('int run','int recoveryRun').Replace('run','recoveryRun').Replace('seen','recoverySeen')
            $hot=@"
                bool restarted = false;
            Cached:
                $hot
                if (!restarted && index < chunk.Length)
                {
                    restarted = true;
                    lastSync = lastAsync = null;
                    conflicts = 0;
                    $recovery
                    if (index < chunk.Length) goto Cached;
                }
"@
        }
        $loop="$decl`n$admit`n$hot"
    }elseif($flags -match '^S[1234]$'){
        $loop=$prefix.Replace('int index = 0;', "int index = 0;`n$(Admission-Loop)")
    }
    if(Has S6){
        # A single family key until both families have actually occurred.
        $a=Section $prefix 'int kind;' '                        if (State'
        $loop=$prefix.Replace('int index = 0;', 'int index = 0; Type? only = null; int family = 0;').Replace($a,@"
int kind;
                        if (family != 3 && ReferenceEquals(only, key)) kind = family;
                        else if (family == 3 && ReferenceEquals(lastSync,key)) kind = 1;
                        else if (family == 3 && ReferenceEquals(lastAsync,key)) kind = 2;
                        else
                        {
                            kind = guard is RaiiGuard ? 1 : guard is AsyncRaiiGuard ? 2 : 0;
                            if (kind == 0) Reject();
                            if (!key.IsCollectible)
                            {
                                if (family == 0) { only = key; family = kind; }
                                else if (family == kind) { if (++conflicts == 2) only = key; }
                                else
                                {
                                    if (family != 3) {
                                        if (family == 1) lastSync = only; else lastAsync = only;
                                        family = 3;
                                    }
                                    if (kind == 1) { if (lastSync is null || ++conflicts == 2) lastSync = key; }
                                    else if (lastAsync is null || ++conflicts == 2) lastAsync = key;
                                }
                            }
                        }

"@)
    }
    if(Has R5){
        $non=Section $prefix 'Type key = guard.GetType();' "`n                    }`n                    AppendLiveLocked"
        $loop=$prefix.Replace($non,'if (!CustomLocked(guard, ref lastSync, ref lastAsync, ref conflicts)) return false;
                        goto Accepted;')
        $helpers+="    $noinline
    private bool CustomLocked(IRaiiGuard guard, ref Type? lastSync, ref Type? lastAsync, ref int conflicts)
    {
        $($non.Replace('goto Accepted;', 'return true;'))
        AppendLiveLocked(guard);
        return true;
    }
"
    }
    if(($flags -match '^U[2345]') -or $id -eq 'W5'){
        $helper=$remaining
        if(Has U3){$helper="private bool RemainingLocked(ReadOnlySpan<IRaiiGuard> chunk, ref int processedCount) {
        $($x1.Replace('nameof(guards)','"guards"'))
        return true;
    }
"}
        if(Has U4){
            $helper=$helper.Replace('if (guard is not RaiiGuard and not AsyncRaiiGuard)','if (!Supported(guard))')
            $helpers+="    $noinline`n    private static bool Supported(IRaiiGuard g) => g is RaiiGuard or AsyncRaiiGuard;`n"
        }
        $helpers+="    $noinline`n    $helper"
        $suffix='if (index < chunk.Length && !RemainingLocked(chunk[index..], ref processedCount)) return false;'
        if($flags -match '^U5'){
            $limit=switch($id){'U5a'{2} 'U5b'{4} 'U5c'{12} 'U5d'{16} default {8}}
            $suffix="if (chunk.Length - index > $limit) { $suffix } else { $tail }"
        }
    }
    if(Has U6){
        # Complete the last three items straight through, without a loop back edge.
        $item=$tail.Substring($tail.IndexOf('{'))
        $suffix="if (chunk.Length - index <= 3) {
                    if (index < chunk.Length) $item
                    if (index < chunk.Length) $item
                    if (index < chunk.Length) $item
                } else { $tail }"
    }
    $method=$core.Replace($chunk,"$loop`n                $suffix")
    if($flags -match '^V'){
        $generic=$b32.Replace('TryTrackRangeCore(', 'GenericRange(')
        $alternate='GenericRange(guards, out processedCount, 32)'
        if(Has V1){
            $generic=$generic.Replace(', int chunkSize)',')').Replace('chunkSize','32')
            $alternate='GenericRange(guards, out processedCount)'
        }
        if((Has V3) -or (Has V4)){
            $cold=if(Has V3){$x1}else{
                $plain+'else {
                        if (guard is not RaiiGuard and not AsyncRaiiGuard) Reject();
                        if (!TryTrackLocked(guard)) return false;
                        goto Accepted;
                    }
                    AppendLiveLocked(guard);
                Accepted:
                    processedCount++;'
            }
            if(Has V4){$cold="foreach (var guard in chunk) { ArgumentNullException.ThrowIfNull(guard, nameof(guards)); $cold }"}
            $generic=$core.Replace($chunk,$cold).Replace('TryTrackRangeCore(', 'GenericRange(')
            $alternate='GenericRange(guards, out processedCount)'
        }
        $method="private bool TryTrackRangeCore(ReadOnlySpan<IRaiiGuard> guards, out int processedCount)
    {
        if (!RuntimeFeature.IsDynamicCodeSupported) return $alternate;
        return OptimizedRange(guards, out processedCount);
    }

    $generic
    "+$method.Replace('TryTrackRangeCore(','OptimizedRange(')
    }
    $text=$k1.Replace($core,$method+$helpers+"`n").Replace('K1Tracker',($id+'Tracker'))
    if(!$text.Contains("class ${id}Tracker") -or $text.Contains('Unsafe.') -or $text.Contains('Probe.')){throw "Generated $id"}
    [IO.File]::WriteAllText("$dir/$id.g.cs",$text.Replace("`r`n","`n"))
}

# Source-equivalent controls expose process, tiering and code-placement effects.
foreach($pair in 'K1 U1','Q1 U2','R1 W1','R2 W2','S4 W6'){
    $a,$b=$pair.Split(' ')
    $left=(Get-Content "$dir/$a.g.cs" -Raw).Replace($a+'Tracker','Tracker') -replace '\s',''
    $right=(Get-Content "$dir/$b.g.cs" -Raw).Replace($b+'Tracker','Tracker') -replace '\s',''
    if($left -cne $right){throw "Control drift $pair"}
}
