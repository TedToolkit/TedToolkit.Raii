#requires -Version 7.2
param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
& "$PSScriptRoot/../../Routing/Control/Variants/Generate.ps1" $Destination
. "$PSScriptRoot/../Policies.ps1"
$dir=(New-Item -Type Directory -Force "$Destination/Admission").FullName
function Read-Source($path){(Get-Content "$Destination/$path.g.cs" -Raw).Replace("`r`n","`n")}
function Read-Loop($src,$start){
    $i=$src.IndexOf($start,[StringComparison]::Ordinal)
    $j=$src.IndexOf("`n            }`n`n            guards =",$i,[StringComparison]::Ordinal)
    if($i -lt 0 -or $j -le $i){throw 'Loop changed'}
    $src.Substring($i,$j-$i)
}
$base=Read-Source 'Control/U1R'
$original=Read-Loop $base 'nint lastSync'
$loop=Read-Loop $base 'foreach (var guard in chunk)'
$old=$loop.Substring($loop.IndexOf('int kind;'),$loop.IndexOf('if (kind == 0)')-$loop.IndexOf('int kind;'))
function Convert-Loop($body){
    $body.Replace("foreach (var guard in chunk)`n                {","while (index < chunk.Length)`n                {`n                    var guard = chunk[index++];")
}
$bTail=Convert-Loop (Read-Loop (Read-Source B) 'foreach (var guard in chunk)')
$xTail=(Convert-Loop (Read-Loop (Read-Source 'Control/X1') 'foreach (var guard in chunk)')).Replace('Accepted','TailDone')
foreach($id in $policies){
    if($id -in 'B','C'){continue}
    if($id -in 'U1R','X1'){Copy-Item "$Destination/Control/$id.g.cs" $dir -Force;continue}
    $split=$id -in 'B2','B31','B32Tail' -or $id.StartsWith('D')
    $delay=$id -in 'C2','D3','D5','D7'
    $parent=$id -in 'C1','D6','D7'
    $stable=switch($id){
        A1 {'true'}
        A4 {'!RuntimeFeature.IsDynamicCodeSupported || !guard.GetType().IsCollectible'}
        {$_ -in 'A3','D4','D5','D6','D7'} {'Probe.Stable(type, guard)'}
        default {'!guard.GetType().IsCollectible'}
    }
    $decl='nint lastSync = 0, lastAsync = 0;'
    if($delay){$decl+=' nint seenSync = 0, seenAsync = 0;'}
    if($id -eq 'B1'){$decl+=' bool disabled = false;'}
    if($split){$decl+=' int index = 0;'}
    function New-Store($family){
        $key="last$family"
        if($id -eq 'A1'){return "owner$family = guard; $key = type;"}
        $store="if ($stable) $key = type;"
        if($delay){
            $key="seen$family"
            $store="if ($key == type) { $store } else $key = type;"
        }
        if($split){$store="if ($key != 0 && $key != type) goto FinishConflict; $store"}
        if($id -eq 'B1'){$store="if ($key != 0) disabled = true; else $store"}
        return $store
    }
    $sync=New-Store Sync
    $async=New-Store Async
    $check='if (type == lastSync) kind = 1; else if (type == lastAsync) kind = 2;'
    if($id -eq 'B2'){
        $check='if (lastSync != 0 && type == lastSync) kind = 1; else if (lastAsync != 0 && type == lastAsync) kind = 2;'
    }
    if($parent){$check="if ((kind = Probe.Parent(type, guard)) != 0) { } else $check"}
    if($id -eq 'B1'){$check="if (disabled) kind = guard is RaiiGuard ? 1 : guard is AsyncRaiiGuard ? 2 : 0; else $check"}
    $body=@"
int kind;
                        $check
                        else if (guard is RaiiGuard) { $sync kind = 1; }
                        else if (guard is AsyncRaiiGuard) { $async kind = 2; }
                        else kind = 0;

"@
    $new=$loop.Replace($old,$body+'                        ')
    if($id -eq 'B1'){$new=$new.Replace('type = Key(guard)','type = disabled ? 0 : Key(guard)')}
    if($split){
        # The conflict item has passed its class test. Finish it exactly once
        # before switching loops, without reading the caller's span again.
        $new=(Convert-Loop $new).Replace('processedCount++;',@"
processedCount++;
                    continue;
                FinishConflict:
                    if (!TryTrackLocked(guard)) return false;
                    processedCount++;
                    break;
"@)
        $tail=if($id -in 'B32Tail','D2','D3','D5','D7'){$xTail}else{$bTail}
        $new+="`n                $tail"
    }
    if($id -eq 'A1'){
        $new="IRaiiGuard? ownerSync = null, ownerAsync = null;`n                try {`n                $new`n                } finally { GC.KeepAlive(ownerSync); GC.KeepAlive(ownerAsync); }"
    }
    $text=$base.Replace($original,"$decl`n                $new").Replace('U1RTracker',($id+'Tracker'))
    if(!$text.Contains($sync) -or $text -eq $base){throw $id}
    [IO.File]::WriteAllText("$dir/$id.g.cs",$text)
}
