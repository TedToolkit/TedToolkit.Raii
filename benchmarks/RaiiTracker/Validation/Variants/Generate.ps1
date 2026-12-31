#requires -Version 7.2
param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
$src="$PSScriptRoot/../../../../src/TedToolkit.Raii"
New-Item -Type Directory -Force $Destination | Out-Null
function Write-Generated($name,$body){
    $file="$Destination/$name.g.cs"
    $text="#nullable enable`n$body"
    if(!(Test-Path $file) -or [IO.File]::ReadAllText($file) -cne $text){[IO.File]::WriteAllText($file,$text)}
}
function Replace-Once([string]$text,[string]$old,[string]$new){
    if(!$text.Contains($old) -or $text.IndexOf($old) -ne $text.LastIndexOf($old)){throw "Check generator anchor $old"}
    $text.Replace($old,$new)
}
foreach($pair in 'RaiiGuard|Action|Plain','AsyncRaiiGuard|Func<ValueTask>|PlainAsync'){
    $type,$arg,$method=$pair.Split('|')
    $source=Get-Content "$src/$type.cs" -Raw
    $pos=$source.LastIndexOf('}')
    $helper="    [MethodImpl(MethodImplOptions.AggressiveInlining)]`n    internal static ${type}? $method(IRaiiGuard guard) => guard as DeferredGuard<$arg>;`n"
    Write-Generated $type ($source.Insert($pos,$helper))
}
$base=(Get-Content "$src/RaiiTracker.cs" -Raw).Replace("`r`n","`n")
$base=Replace-Once $base 'public sealed class RaiiTracker' 'public sealed partial class RaiiTracker'
$entry=Get-Content "$PSScriptRoot/../../Batch/Entry.cs" -Raw
Write-Generated 'Entry' $entry
Write-Generated 'B' $base
$d4=Get-Content "$PSScriptRoot/../../Overloads/Variants/Overloads.cs" -Raw
$d4=$d4.Substring(0,$d4.IndexOf('    public static class D3Extensions'))+$d4.Substring($d4.IndexOf('    public sealed partial class D4Tracker'))
Write-Generated 'D4Api' $d4
Write-Generated 'D4' ($base.Replace('RaiiTracker','D4Tracker')+"`npublic sealed partial class D4Tracker`n{`n"+$entry.Substring($entry.IndexOf('    internal bool TryTrackEntriesCore(')))
$check='guard is not RaiiGuard and not AsyncRaiiGuard'
$loop='foreach (var guard in chunk)'
$start=$base.IndexOf("                    if ($check)")
$end=$base.IndexOf('                    // Disposal publishes',$start)
$test=$base.Substring($start,$end-$start)
$locked=$base.Substring($base.IndexOf('    private bool TryTrackLocked('))
$locked=$locked.Substring(0,$locked.IndexOf('    /// <summary>'))
foreach($name in 'E1','E21','E22','E23','E3','E5','E6'){
    $body=$base
    $validation=$test
    if($name -eq 'E1'){$validation=$test.Replace($check,'guard is not AsyncRaiiGuard and not RaiiGuard')}
    if($name -in 'E21','E22','E23','E6'){
        # Only reuse validated types in this chunk. Never reread the caller's slots.
        $kind=if($name -eq 'E23'){'Type'}else{'IRaiiGuard'}
        $slots=if($name -eq 'E21'){'first = null'}else{'first = null, second = null'}
        $body=Replace-Once $body $loop "${kind}? $slots;`n                $loop"
        $miss='(first is null || guard.GetType() != first.GetType())'
        $rotate=''
        if($name -ne 'E21'){
            $miss+=' && (second is null || guard.GetType() != second.GetType())'
            $rotate='second = first; '
        }
        $value='guard'
        if($name -eq 'E23'){
            $miss='guard.GetType() != first && guard.GetType() != second'
            $value='guard.GetType()'
        }
        $validation="                    if ($miss)`n                    {`n$test                        ${rotate}first = $value;`n                    }`n"
    }
    if($name -in 'E3','E5','E6'){
        $validation="                    var sync = RaiiGuard.Plain(guard);`n                    var asyncGuard = sync is null ? AsyncRaiiGuard.PlainAsync(guard) : null;`n                    if (sync is null && asyncGuard is null)`n                    {`n$validation                    }`n"
    }
    if($name -in 'E5','E6'){
        # Preserve state and self checks before accessing the interface on custom guards.
        $fast=$locked.Replace('TryTrackLocked(IRaiiGuard guard)','TryKnownLocked(IRaiiGuard guard, RaiiGuard? sync, AsyncRaiiGuard? asyncGuard)')
        $fast=Replace-Once $fast '|| guard.IsDisposed)' '|| (sync is not null ? sync.IsDisposed : asyncGuard is not null ? asyncGuard.IsDisposed : guard.IsDisposed))'
        $body=Replace-Once $body $locked ($locked+"    [MethodImpl(MethodImplOptions.AggressiveInlining)]`n"+$fast)
        $body=Replace-Once $body 'if (!TryTrackLocked(guard))' 'if (!TryKnownLocked(guard, sync, asyncGuard))'
    }
    $body=Replace-Once $body $test $validation
    Write-Generated $name ($body.Replace('RaiiTracker',"${name}Tracker"))
}

