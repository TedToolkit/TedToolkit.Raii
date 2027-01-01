#requires -Version 7.2
param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
& "$PSScriptRoot/../../Joined/Variants/Generate.ps1" -Destination $Destination
$l2=(Get-Content "$Destination/L2.g.cs" -Raw).Replace("`r`n","`n")
$from=$l2.IndexOf('                    else if (guard is RaiiGuard)',[StringComparison]::Ordinal)
$to=$l2.IndexOf('                    AppendLiveLocked(guard);',[StringComparison]::Ordinal)
if($from -lt 0 -or $to -le $from){throw 'L2 validation loop changed'}
$old=$l2.Substring($from,$to-$from)
$throw='throw new ArgumentException("Each element must derive from RaiiGuard or AsyncRaiiGuard.", nameof(guards));'
if(!$old.Contains($throw) -or [regex]::Matches($old,'guard\.IsDisposed').Count -ne 2){throw 'Check L2 contract'}
# Keep type validation before reading tracker state. Only a tracker in the
# asynchronous branch can be self. Always dispatch the user getter via IRaiiGuard.
$shared=@"
                    else
                    {
                        if (guard is RaiiGuard)
                        {
                            if (State != RaiiGuardState.Active || _count < 0) return false;
                        }
                        else if (guard is AsyncRaiiGuard)
                        {
                            if (State != RaiiGuardState.Active || _count < 0) return false;
                            if (ReferenceEquals(guard, this)) goto Accepted;
                        }
                        else
                        {
                            $throw
                        }
                        if (guard.IsDisposed) goto Accepted;
                    }
"@
$state=@"
                    else
                    {
                        if (guard is not RaiiGuard)
                        {
                            if (guard is not AsyncRaiiGuard)
                            {
                                $throw
                            }
                            if (ReferenceEquals(guard, this))
                            {
                                if (State != RaiiGuardState.Active || _count < 0) return false;
                                goto Accepted;
                            }
                        }
                        if (State != RaiiGuardState.Active || _count < 0) return false;
                        if (guard.IsDisposed) goto Accepted;
                    }
"@
foreach($id in 'M1','M2','M3','M4','M5'){
    $body=if($id -in 'M2','M5'){$state}else{$shared}
    $helper=''
    if($id -in 'M3','M5'){
        $body=$body.Replace($throw,'ThrowInvalidGuard();')
        $helper=@"
    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowInvalidGuard() =>
        throw new ArgumentException("Each element must derive from RaiiGuard or AsyncRaiiGuard.", "guards");
"@
    }
    if($id -eq 'M4'){
        $body=$body.Replace('if (guard.IsDisposed)','if (ReadDisposed(guard))')
        $helper=@"
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool ReadDisposed(IRaiiGuard guard) => guard.IsDisposed;
"@
    }
    $source=$l2.Replace('L2Tracker',$id+'Tracker').Replace($old,$body+"`n")
    if($helper){$source=$source.Insert($source.LastIndexOf('}'),"`n"+$helper+"`n")}
    [IO.File]::WriteAllText("$Destination/$id.g.cs",$source)
}
