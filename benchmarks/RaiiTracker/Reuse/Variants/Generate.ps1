#requires -Version 7.2
param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
& "$PSScriptRoot/../../Shared/Variants/Generate.ps1" -Destination $Destination
. "$PSScriptRoot/../Policies.ps1"
$l2=(Get-Content "$Destination/L2.g.cs" -Raw).Replace("`r`n","`n")
$start=$l2.IndexOf('                    else if (guard is RaiiGuard)',[StringComparison]::Ordinal)
$end=$l2.IndexOf('                    AppendLiveLocked(guard);',[StringComparison]::Ordinal)
if($start -lt 0 -or $end -le $start){throw 'Unexpected L2 loop'}
$original=$l2.Substring($start,$end-$start)
$state='if (State != RaiiGuardState.Active || _count < 0) return false;'
$throw='throw new ArgumentException("Each element must derive from RaiiGuard or AsyncRaiiGuard.", nameof(guards));'
$inline='[MethodImpl(MethodImplOptions.AggressiveInlining)]'
$cold='[MethodImpl(MethodImplOptions.NoInlining)]'
# The marker exists only on the lab copies. The no-marker control uses the
# standard validation for N53 and is never used to measure this policy.
foreach($base in 'RaiiGuard','AsyncRaiiGuard'){
    $file="$Destination/$base.g.cs"
    $kind=if($base -eq 'RaiiGuard'){1}else{2}
    $text=(Get-Content $file -Raw).Replace("`r`n","`n")
    $head=[regex]::Match($text,'public abstract class \w+ : IRaiiGuard, \w+\n\{').Value
    if(!$head){throw $base}
    $text=$text.Replace($head,$head.Substring(0,$head.Length-2)+@"

#if FAMILY
    , IFamily
#endif
{
#if FAMILY
    int IFamily.Family => $kind;
#endif
"@)
    if($kind -eq 1){$text+="`n#if FAMILY`ninternal interface IFamily { int Family { get; } }`n#endif`n"}
    [IO.File]::WriteAllText($file,$text)
}
$typed=$original.Replace('guard is RaiiGuard)','guard is RaiiGuard s)').Replace('guard is AsyncRaiiGuard)','guard is AsyncRaiiGuard a)').Replace('if (guard.IsDisposed)','if (((IRaiiGuard)s).IsDisposed)').Replace('ReferenceEquals(guard, this) || guard.IsDisposed','ReferenceEquals(a, this) || ((IRaiiGuard)a).IsDisposed')
$classify='guard is RaiiGuard ? 1 : guard is AsyncRaiiGuard ? 2 : 0'
foreach($id in ($policies|Where-Object {$_ -match '^[NP]'})){
    $path=switch($id){P1{'N11'} P2{'N31'} P3{'N42'} P4{'N44'} P5{'N13'} P6{'N41'} default{$id}}
    $helper=''; $locals=''; $before=''; $body=$typed
    switch -Wildcard ($path){
        N12 {
            $body=$typed.Replace('guard is RaiiGuard s','(guard as RaiiGuard) is { } s').Replace('guard is AsyncRaiiGuard a','(guard as AsyncRaiiGuard) is { } a')
        }
        N13 {
            $body=@"
                    else
                    {
                        switch (guard)
                        {
                            case RaiiGuard s:
                                $state
                                if (((IRaiiGuard)s).IsDisposed) goto Accepted;
                                break;
                            case AsyncRaiiGuard a:
                                $state
                                if (ReferenceEquals(a, this) || ((IRaiiGuard)a).IsDisposed) goto Accepted;
                                break;
                            default: $throw
                        }
                    }
"@
        }
        'N2*' {
            $body=$typed.Replace('((IRaiiGuard)s).IsDisposed','ReadSync(s)').Replace('((IRaiiGuard)a).IsDisposed','ReadAsync(a)')
            if($path -eq 'N23'){
                $helper=@"
    $inline
    private static bool ReadSync(RaiiGuard value) => ((IRaiiGuard)value).IsDisposed;
    $inline
    private static bool ReadAsync(AsyncRaiiGuard value) => ((IRaiiGuard)value).IsDisposed;
"@
            }else{
                $body=$body.Replace('ReadSync(','ReadDisposed(').Replace('ReadAsync(','ReadDisposed(')
                $attribute=if($path -eq 'N21'){$inline}else{''}
                $helper=@"
    $attribute
    private static bool ReadDisposed<T>(T value) where T : class, IRaiiGuard => value.IsDisposed;
"@
            }
        }
        N32 { $body=$original }
        {$_ -in 'N31','N34'} {
            $attr=if($path -eq 'N34'){$cold}else{$inline}
            $helper=@"
    $attr
    private int CheckAsync(AsyncRaiiGuard a)
    {
        if (State != RaiiGuardState.Active || _count < 0) return -1;
        return ReferenceEquals(a, this) || ((IRaiiGuard)a).IsDisposed ? 0 : 1;
    }
"@
            foreach($suffix in 'Sync','Async'){
                if($suffix -eq 'Sync'){
                    if($path -eq 'N34'){continue}
                    $arg='s'
                    $helper+="`n"+@"
    $inline
    private int CheckSync(RaiiGuard s)
    {
        if (State != RaiiGuardState.Active || _count < 0) return -1;
        return ((IRaiiGuard)s).IsDisposed ? 0 : 1;
    }
"@
                }else{$arg='a'}
                $block=[regex]::Match($body,"                        if \(State .+\n                        if \(.+\)$arg\).IsDisposed\) goto Accepted;").Value
                if(!$block){throw "Missing $suffix"}
                $body=$body.Replace($block,"                        int result = Check$suffix($arg);`n                        if (result < 0) return false;`n                        if (result == 0) goto Accepted;")
            }
        }
        {$_ -match '^N(33|4.|5.)$'} {
            $pick="int kind = $classify;"
            switch($path){
                N33 {
                    $helper="    $cold`n    private static int Classify(IRaiiGuard guard) => $classify;"
                    $pick='int kind = Classify(guard);'
                }
                N41 {
                    $locals='Type? previous = null; int last = 0;'
                    $pick="Type type = guard.GetType();`n                        int kind = type == previous ? last : ($classify);`n                        previous = type; last = kind;"
                }
                N42 {
                    $locals='Type? lastSync = null, lastAsync = null;'
                    $pick=@"
Type type = guard.GetType();
                        int kind;
                        if (type == lastSync) kind = 1;
                        else if (type == lastAsync) kind = 2;
                        else if (guard is RaiiGuard) { lastSync = type; kind = 1; }
                        else if (guard is AsyncRaiiGuard) { lastAsync = type; kind = 2; }
                        else kind = 0;
"@
                }
                N43 {
                    $locals='Type? previous = null; int verified = 0;'
                    $pick=@"
Type type = guard.GetType();
                        int kind;
                        if (previous != type) { previous = type; verified = 0; kind = $classify; }
                        else if (verified != 0) kind = verified;
                        else kind = verified = $classify;
"@
                }
                N44 {
                    $locals='RuntimeTypeHandle lastSync = default, lastAsync = default;'
                    $pick=@"
var type = guard.GetType().TypeHandle;
                        int kind;
                        if (type.Equals(lastSync)) kind = 1;
                        else if (type.Equals(lastAsync)) kind = 2;
                        else if (guard is RaiiGuard) { lastSync = type; kind = 1; }
                        else if (guard is AsyncRaiiGuard) { lastAsync = type; kind = 2; }
                        else kind = 0;
"@
                }
                N51 {$pick='int kind = guard switch { RaiiGuard => 1, AsyncRaiiGuard => 2, _ => 0 };'}
                N52 {
                    $helper=@"
    $inline
    private int ValidateState(IRaiiGuard guard)
    {
        int kind = $classify;
        if (kind == 0) return 0;
        return State == RaiiGuardState.Active && _count >= 0 ? kind : -1;
    }
"@
                    $pick='int kind = ValidateState(guard);'
                }
                N53 {
                    $pick=@"
#if FAMILY
                        int kind = guard is IFamily family ? family.Family : 0;
#else
                        int kind = $classify;
#endif
"@
                }
                N54 {
                    $before='bool enabled = Supported();'
                    $pick="int kind = Walk(guard, enabled);`n                        GC.KeepAlive(guard);"
                }
            }
            $checks=if($path -eq 'N52'){'if (kind < 0) return false;'}else{$state}
            $read='if ((kind == 2 && ReferenceEquals(guard, this)) || guard.IsDisposed) goto Accepted;'
            if($id -in 'P3','P4','P6'){
                $read=@"
if (kind == 1)
                        {
                            if (guard.IsDisposed) goto Accepted;
                        }
                        else if (ReferenceEquals(guard, this) || guard.IsDisposed) goto Accepted;
"@
            }
            $body=@"
                    else
                    {
                        $pick
                        if (kind == 0) { $throw }
                        $checks
                        $read
                    }
"@
        }
    }
    if($id -eq 'N32' -or $id -like 'P*'){
        $body=$body.Replace($throw,'Reject();').Replace('default: Reject();','default: Reject(); break;')
        $helper+="`n    [DoesNotReturn]`n    $cold`n    private static void Reject() => "+$throw.Replace('nameof(guards)','"guards"')
    }
    $source=$l2.Replace('L2Tracker',$id+'Tracker').Replace($original,$body.TrimEnd()+"`n")
    if($locals){$source=$source.Replace('                foreach (var guard in chunk)',"                $locals`n                foreach (var guard in chunk)")}
    if($before){$source=$source.Replace('        processedCount = 0;', "        $before`n        processedCount = 0;")}
    if($helper){$source=$source.Insert($source.LastIndexOf('}'),"`n"+$helper+"`n")}
    [IO.File]::WriteAllText("$Destination/$id.g.cs",$source)
}

