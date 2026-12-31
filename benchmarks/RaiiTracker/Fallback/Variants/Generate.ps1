#requires -Version 7.2
param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
. "$PSScriptRoot/../Policies.ps1"
# Use the exact same B, C, E5 and plain callback recognizers as the preceding study.
& "$PSScriptRoot/../../Validation/Variants/Generate.ps1" -Destination $Destination
$src=(Get-Content "$Destination/B.g.cs" -Raw).Replace("`r`n","`n")
$begin=$src.IndexOf('                foreach (var guard in chunk)')
$end=$src.IndexOf("            }`n`n            guards = guards[chunk.Length..];",$begin)
$tail=$src.IndexOf('        if (_count >= _compactionThreshold)')
$finish=$src.IndexOf('        return true;',$tail)
$check=$src.IndexOf('                    if (guard is not RaiiGuard')
$after=$src.IndexOf('                    processedCount++;',$check)
if($begin -lt 0 -or $end -le $begin -or $tail -lt $end -or $finish -lt $tail -or $after -lt $check -or $check -lt $begin){throw 'Review B32 anchors'}
$append=$src.Substring($tail,$finish-$tail)
$validate=$src.Substring($check,$after-$check).TrimEnd()
$prefix=$src.Substring(0,$begin)
$suffix=$src.Substring($end)
# No policy switch, delegate or extra field inside the generated tracker. A fast match
# cannot be this sealed tracker. Check active before the known nonvirtual state read.
foreach($id in $policies | Where-Object {$_ -like 'F*'}){
    $size=if($id.StartsWith('F5')){[int]$id.Substring(2)}else{0}
    $init=if($id.StartsWith('F4')){'int misses = 0;'}else{''}
    $hit=if($id -in 'F41','F42'){'misses = 0;'}else{''}
    $miss=switch($id){
        'F1' {''}
        'F3' {'if (index == 1) break;'}
        'F41' {'if (++misses == 2) break;'}
        'F42' {'if (++misses == 4) break;'}
        'F43' {'if (++misses == 2) break;'}
        default {'break;'}
    }
    $loop=@"
                int index = 0;
                $init
                while (index < window.Length)
                {
                    var guard = window[index++];
                    ArgumentNullException.ThrowIfNull(guard, nameof(guards));
                    if (RaiiGuard.Plain(guard) is { } sync)
                    {
                        if (State != RaiiGuardState.Active || _count < 0) return false;
                        if (!sync.IsDisposed) AppendLiveLocked(guard);
                    }
                    else if (AsyncRaiiGuard.PlainAsync(guard) is { } asyncGuard)
                    {
                        if (State != RaiiGuardState.Active || _count < 0) return false;
                        if (!asyncGuard.IsDisposed) AppendLiveLocked(guard);
                    }
                    else
                    {
$($validate -replace '(?m)^','    ')
                        processedCount++;
                        $miss
$(if($miss -ne 'break;'){'                        continue;'})
                    }
                    processedCount++;
                    $hit
                }
"@
    if($id -ne 'F1'){
        $loop+="`n"+@"
                // The triggering miss was already validated and counted, even on a self/skip.
                while (index < window.Length)
                {
                    var guard = window[index++];
                    ArgumentNullException.ThrowIfNull(guard, nameof(guards));
$validate
                    processedCount++;
                }
"@
    }
    if($size){
        $loop=@"
                for (int start = 0; start < chunk.Length; start += $size)
                {
                    var window = chunk.Slice(start, Math.Min($size, chunk.Length - start));
$($loop -replace '(?m)^','    ')
                }
"@
    }else{$loop=$loop.Replace('window[','chunk[').Replace('window.Length','chunk.Length')}
    $code=($prefix+$loop+"`n"+$suffix).Replace('RaiiTracker',"${id}Tracker")
    $code=$code.Insert($code.LastIndexOf('}'),@"
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void AppendLiveLocked(IRaiiGuard guard)
    {
$append    }
"@+"`n")
    $path="$Destination/$id.g.cs"
    if(!(Test-Path $path) -or [IO.File]::ReadAllText($path) -cne $code){[IO.File]::WriteAllText($path,$code)}
}
