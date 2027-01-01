#requires -Version 7.2
param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
& "$PSScriptRoot/../../Inlining/Variants/Generate.ps1" -Destination $Destination
$k3=(Get-Content "$Destination/K3.g.cs" -Raw).Replace("`r`n","`n")
$forced="        [MethodImpl(MethodImplOptions.AggressiveInlining)]`n        public void Add("
$common='                    else if (guard is RaiiGuard or AsyncRaiiGuard)'
$split=@"
                    else if (guard is RaiiGuard)
                    {
                        if (State != RaiiGuardState.Active || _count < 0) return false;
                        if (guard.IsDisposed) goto Accepted;
                    }
                    else if (guard is AsyncRaiiGuard)
"@
# Only the async branch can contain the tracker. Keep the original interface dispatch
# on both paths, including explicit reimplementations in user-derived classes.
foreach($anchor in $forced,$common,'if (ReferenceEquals(guard, this) || guard.IsDisposed) goto Accepted;','sealed partial class K3Tracker : AsyncRaiiGuard'){
    if($k3.Split($anchor,[StringSplitOptions]::None).Length -ne 2){throw "K3 template changed at $anchor"}
}
foreach($id in 'L0','L1','L2'){
    $body=$k3.Replace('K3Tracker',$id+'Tracker')
    if($id -ne 'L2'){$body=$body.Replace($forced,'        public void Add(')}
    if($id -ne 'L0'){$body=$body.Replace($common,$split)}
    [IO.File]::WriteAllText("$Destination/$id.g.cs",$body)
}
