#requires -Version 7.2
param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
& "$PSScriptRoot/../Variants/Generate.ps1" -Destination $Destination
$dest=(New-Item -Type Directory -Force "$Destination/chosen").FullName
# No FAMILY compiler directive. Compare with the same controls and add two
# finalists that put N34's no-inline async branch behind the local type pair.
$ids='B','C','L2','M2','N11','N13','N22','N34','N42','N44','N54','P3','P4','P7','P8','P9'
foreach($id in ($ids+@('Entry','RaiiGuard','AsyncRaiiGuard'))){
    if($id -in 'C','P7','P8','P9'){continue}
    Copy-Item "$Destination/$id.g.cs" $dest -Force
}
foreach($id in 'P7','P8'){
    $base=if($id -eq 'P7'){'P3'}else{'P4'}
    $text=(Get-Content "$dest/$base.g.cs" -Raw).Replace($base+'Tracker',$id+'Tracker')
    $key='else if (ReferenceEquals(guard, this) || guard.IsDisposed) goto Accepted;'
    if(!$text.Contains($key)){throw $id}
    $text=$text.Replace($key,'else if (SkipAsync(guard)) goto Accepted;')
    $helper=@"
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool SkipAsync(IRaiiGuard guard) => ReferenceEquals(guard, this) || guard.IsDisposed;
"@
    [IO.File]::WriteAllText("$dest/$id.g.cs",$text.Insert($text.LastIndexOf('}'),$helper+"`n"))
}
# The process entry point verifies the runtime before any P9 code executes.
$source=(Get-Content "$dest/N54.g.cs" -Raw).Replace('N54Tracker','P9Tracker').Replace('bool enabled = Supported();','const bool enabled = true;')
[IO.File]::WriteAllText("$dest/P9.g.cs",$source)
$walk=(Get-Content "$PSScriptRoot/../Variants/Walk.cs" -Raw).Replace('N54Tracker','P9Tracker') -replace '(?m)^\[assembly:.*$',''
[IO.File]::WriteAllText("$dest/Preflight.g.cs",$walk)
$main=(Get-Content "$PSScriptRoot/../Program.cs" -Raw).Replace('switch(stage)','if (!P9Tracker.Supported()) throw new PlatformNotSupportedException("P9 preflight failed");
switch(stage)')
[IO.File]::WriteAllText("$dest/Driver.g.cs",$main)
& "$PSScriptRoot/../../Validation/Calls.ps1" -FilePath "$dest/Calls.g.cs" -Names $ids

