#requires -Version 7.2
param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
& "$PSScriptRoot/../../Admission/Variants/Generate.ps1" $Destination
. "$PSScriptRoot/../Policies.ps1"
$dir=(New-Item -Type Directory -Force "$Destination/Transitions").FullName
foreach($id in 'D4','X1'){Copy-Item "$Destination/Admission/$id.g.cs" $dir -Force}
function Read-Source($file){(Get-Content "$Destination/$file.g.cs" -Raw).Replace("`r`n","`n")}
function Read-Part($src,$first,$end){
    $i=$src.IndexOf($first,[StringComparison]::Ordinal)
    $j=$src.IndexOf($end,$i,[StringComparison]::Ordinal)
    if($i -lt 0 -or $j -le $i){throw "Template drift $first"}
    $src.Substring($i,$j-$i)
}
$src=Read-Source P3
$old=Read-Part $src 'Type? lastSync' "`n            }`n`n            guards ="
$validation=Read-Part $old 'Type type = guard.GetType();' 'if (kind == 0)'
$completion=Read-Part $old 'if (kind == 1)' "`n                    }`n                    AppendLiveLocked"
$tail=Read-Part (Read-Source 'Admission/D4') "while (index < chunk.Length)`n                {`n                    var guard = chunk[index++];`n                    ArgumentNullException.ThrowIfNull(guard, nameof(guards));`n                    if (guard is not" "`n            }`n`n            guards ="

# Emit separate methods. The benchmark has no strategy switch inside the lock.
function New-Update($family){
    $slot='last'+$family
    $seen='seen'+$family
    $offset=if($family -eq 'Sync'){0}else{2}
    $tag=if($family -eq 'Sync'){1}else{2}
    $admit=if($delay){"if (ReferenceEquals($seen, key)) $slot = key; else $seen = key;"}else{"$slot = key;"}
    $change=switch($rule){
        'replace' {$admit}
        'exit' {"if ($slot is null) $slot = key; else conflicts = 3;"}
        'hold' {"if ($slot is null) $slot = key; else if (++conflicts == 2) conflicts = 3;"}
        'reseed' {
            if($delay){"if ($slot is null) { $admit } else if (++conflicts == 2) { $slot = null; $seen = key; }"}
            else{"if ($slot is null || ++conflicts == 2) $slot = key;"}
        }
        'families' {
            "int phase = (conflicts >> $offset) & 3;
                                if (phase != 3) {
                                    if ($slot is null) $slot = key;
                                    else {
                                        conflicts += 1 << $offset;
                                        if (phase == 1) $slot = key;
                                        if (phase == 2) $slot = null;
                                    }
                                }"
        }
        'recover' {"if ($slot is null) $slot = key; else if (conflicts == 0) conflicts = $tag; else conflicts = 3;"}
    }
    if($id -eq 'E1'){return "$slot = key;"}
    if($id -eq 'E3'){return "if (!type.IsCollectible) $slot = key;"}
    if($outline -eq 'ref'){return "if (key is not null) Update(key, ref $slot, ref conflicts);"}
    if($outline -eq 'value'){return "if (key is not null) ($slot, conflicts) = Update(key, $slot, conflicts);"}
    return "if (key is not null && !key.IsCollectible) { $change }"
}
foreach($id in $policies | Where-Object {$_ -match '^[EFGHJ]'}){
    $rule=switch($id){
        {$_ -in 'E1','E2','E3','H3'} {'replace'}
        {$_ -in 'G1','G2','G3','G4','H2'} {'exit'}
        {$_ -in 'F1','J1'} {'hold'}
        {$_ -in 'F3','J6'} {'families'}
        {$_ -in 'F4','J7'} {'recover'}
        default {'reseed'}
    }
    $split=$id -in 'F1','F2','F4'
    $share=$id -in 'G4','J5','J6','J9'
    $delay=$id -in 'H3','J9'
    $outline=if($id -in 'G2','H1','J3','J7'){'ref'}elseif($id -in 'G3','J4'){'value'}else{'inline'}
    $active=if($rule -eq 'families'){'conflicts != 15'}else{'conflicts != 3'}
    if($id -in 'J8','H2'){$active="RuntimeFeature.IsDynamicCodeSupported && $active"}
    $decl='Type? lastSync = null, lastAsync = null;'
    $key='Type key = guard.GetType();'
    $hit1='ReferenceEquals(key, lastSync)'
    $hit2='ReferenceEquals(key, lastAsync)'
    $recover1=$recover2=''
    if($rule -eq 'recover'){
        $recover1='if (conflicts == 1) conflicts = 4;'
        $recover2='if (conflicts == 2) conflicts = 4;'
    }
    if($rule -ne 'replace'){
        $decl+=' int conflicts = 0;'
        if(!$split){$key="Type? key = $active ? guard.GetType() : null;"}
    }
    if($delay){$decl+=' Type? seenSync = null, seenAsync = null;'}
    if($id -eq 'E3'){
        $decl='RuntimeTypeHandle lastSync = default, lastAsync = default;'
        $key='Type type = guard.GetType(); RuntimeTypeHandle key = type.TypeHandle;'
        $hit1='key.Equals(lastSync)'
        $hit2='key.Equals(lastAsync)'
    }
    $guard=if($key.StartsWith('Type?')){'key is not null && '}else{''}
    $sync=New-Update Sync
    $async=New-Update Async
    $code=@"
$key
                        int kind;
                        if ($guard$hit1) { $recover1 kind = 1; }
                        else if ($guard$hit2) { $recover2 kind = 2; }
                        else if (guard is RaiiGuard) { $sync kind = 1; }
                        else if (guard is AsyncRaiiGuard) { $async kind = 2; }
                        else kind = 0;

"@
    $loop=$old.Replace('Type? lastSync = null, lastAsync = null;',$decl).Replace($validation,$code+'                        ')
    if($share){
        $loop=$loop.Replace($completion,"if (kind == 2 && ReferenceEquals(guard, this)) goto Accepted;`n                        if (guard.IsDisposed) goto Accepted;")
    }
    if($split){
        $loop=$loop.Replace("foreach (var guard in chunk)`n                {","int index = 0;`n                while (index < chunk.Length)`n                {`n                    var guard = chunk[index++];")
        $loop=$loop.Replace('processedCount++;',"processedCount++;`n                    if (conflicts == 3) break;")
        $loop+="`n                $tail"
    }
    $text=$src.Replace($old,$loop).Replace('P3Tracker',($id+'Tracker'))
    if($outline -ne 'inline'){
        $update=switch($rule){
            'exit' {'if (slot is null) slot = key; else conflicts = 3;'}
            'recover' {'if (slot is null) slot = key; else if (conflicts == 0) conflicts = family; else conflicts = 3;'}
            default {'if (slot is null || ++conflicts == 2) slot = key;'}
        }
        $signature='void Update(Type? key, ref Type? slot, ref int conflicts)'
        $end=''
        if($outline -eq 'value'){
            $signature='(Type?, int) Update(Type? key, Type? slot, int conflicts)'
            $end='return (slot, conflicts);'
        }
        if($rule -eq 'recover'){
            $signature=$signature.Replace('conflicts)','conflicts, int family)')
            $text=$text.Replace('ref lastSync, ref conflicts);','ref lastSync, ref conflicts, 1);').Replace('ref lastAsync, ref conflicts);','ref lastAsync, ref conflicts, 2);')
        }
        $method=@"
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static $signature
    {
        if (key is not null && !key.IsCollectible) { $update }
        $end
    }

"@
        $text=$text.Insert($text.LastIndexOf('}'),$method)
    }
    if(!$text.Contains("class ${id}Tracker") -or $text.Contains('Unsafe.') -or $text.Contains('Probe.') -or !$text.Contains($key)){throw "Generation $id"}
    [IO.File]::WriteAllText("$dir/$id.g.cs",$text)
}
