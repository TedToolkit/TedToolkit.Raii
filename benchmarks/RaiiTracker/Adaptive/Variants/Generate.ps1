#requires -Version 7.2
param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
& "$PSScriptRoot/../../Reuse/Variants/Generate.ps1" -Destination $Destination
. "$PSScriptRoot/../Policies.ps1"
$dest=(New-Item -Type Directory -Force "$Destination/Adaptive").FullName
function Read-Loop($id){(Get-Content "$Destination/$id.g.cs" -Raw).Replace("`r`n","`n")}
function Get-Part($text,$first,$after){
    $i=$text.IndexOf($first,[StringComparison]::Ordinal)
    $j=$text.IndexOf($after,$i,[StringComparison]::Ordinal)
    if($i -lt 0 -or $j -le $i){throw "Expected $first .. $after"}
    $text.Substring($i,$j-$i)
}
$decl='Type? lastSync = null, lastAsync = null;'
$classes='guard is RaiiGuard ? 1 : guard is AsyncRaiiGuard ? 2 : 0'
$loop='                foreach (var guard in chunk)'
$end="`n            }`n`n            guards ="
$tail=(Get-Part (Read-Loop L2) $loop $end).Replace('Accepted','TailAccepted')
foreach($id in ($policies|Where-Object {$_ -match '^[QRST]'})){
    $base=if($id -in 'T1','T10'){'N42'}else{'P3'}
    $text=(Read-Loop $base).Replace($base+'Tracker',$id+'Tracker')
    $old=Get-Part $text 'Type type = guard.GetType();' 'if (kind == 0)'
    $cap=4;$sync=1;$async=1;$cost=1
    switch($id){
        Q21 {$cap=2}
        Q23 {$cap=6}
        Q24 {$cap=8}
        {$_ -in 'T3','Q32'} {$async=2}
        Q33 {$cap=6;$async=2;$cost=2}
        Q34 {$cap=6;$async=3;$cost=2}
        Q35 {$cap=8;$sync=2;$async=3;$cost=2}
    }
    $hit=if($sync -eq $async){"if (credit < $cap) credit++;"}else{"credit = Math.Min($cap, credit + (kind == 1 ? $sync : $async));"}
    $loss="credit -= $cost;"
    if($id -match '^Q1(\d)$'){
        $cap=@(2,3,4,6,8)[[int]$Matches[1]-1]
        $hit="credit = $cap;"
    }
    if($id -eq 'R21'){$hit='credit = Math.Min(4, credit + 1);'}
    if($id -eq 'R22'){$hit='credit += (7 - credit) >> 2;'}
    if($id -match '^R4(\d)$'){
        $hit=''
        $idx=[int]$Matches[1]-1
        $cap=@(4,6,8)[$idx%3]
        if($idx -ge 3){$loss='if ((kind == 1 ? lastSync : lastAsync) != null) credit--;'}
    }
    if($id -in 'T4','T5','T9','T10'){$hit='';if($id -eq 'T5'){$cap=6}}
    $locals="$decl int credit = $cap;"
    $restart='';$after=''
    $store='if (kind == 1) lastSync = type; else if (kind == 2) lastAsync = type;'
    $lookup='if (type == lastSync) kind = 1; else if (type == lastAsync) kind = 2;'
    if($id -in 'Q52','T7','Q53'){
        $locals+=' bool restarted = false;'
        $condition='(kind == 1 ? lastSync : lastAsync) == null'
        if($id -eq 'Q53'){
            $locals+=' int prior = 0;'
            $condition='kind != prior'
            $after='prior = kind;'
        }
        $restart="if (!restarted && kind != 0 && $condition) { restarted = true; credit = 3; Type type = guard.GetType(); $store }"
    }
    if($id -in 'Q41','Q42','Q43','Q44','Q45','T6','T9'){
        $locals="Type? first = null, second = null; int credit = $cap; int a = 0, b = 0;"
        $lookup='if (type == first) kind = a; else if (type == second) kind = b;'
        $pick='first == null || (second != null && a == kind)'
        $post=''
        switch($id){
            Q41 {$locals+=' bool next = true;';$pick='next';$post='next = !next;'}
            Q42 {
                $locals+=' bool recent = false;'
                $pick='second != null && !recent || first == null'
                $hit+=' recent = type == first;'
                $post='recent = replaceFirst;'
            }
            Q43 {
                $locals+=' bool next = true;'
                $pick='a == b || b == 0 ? next : a == kind'
                $post='next = !replaceFirst;'
            }
            Q45 {
                $locals+=' Type? pinned = null; bool recent = false;'
                $hit+=' pinned ??= type; recent = type == first;'
                $pick='pinned != null ? pinned == second : first == null || (second != null && !recent)'
                $post='recent = replaceFirst;'
            }
        }
        $store="bool replaceFirst = $pick;`n                                if (replaceFirst) { first = type; a = kind; } else { second = type; b = kind; } $post"
    }
    $enabled='credit > 0'
    if($id -eq 'R3'){
        # Packed LRU. Empty slots cannot match a non-null runtime type.
        $locals='Type? first = null, second = null; uint bits = 4;'
        $enabled='(bits & 15) != 0'
        $lookup='if (type == first) { kind = 1 + (int)((bits >> 4) & 1); bits |= 64; } else if (type == second) { kind = 1 + (int)((bits >> 5) & 1); bits &= ~64u; }'
        $hit='if ((bits & 15) < 4) bits++;'
        $loss='bits--;'
        $store=@"
if ((bits & 64) == 0)
                                {
                                    first = type;
                                    bits = (bits & ~16u) | 64u | ((uint)(kind - 1) << 4);
                                }
                                else
                                {
                                    second = type;
                                    bits = (bits & ~96u) | ((uint)(kind - 1) << 5);
                                }
"@
    }
    $tailMode=if($id -eq 'S2'){2}elseif($id -in 'S3','T8','T9','T10'){3}else{0}
    $probe=@"
Type type = guard.GetType();
                            bool cached = true;
                            $lookup
                            else
                            {
                                cached = false;
                                kind = $classes;
                                $loss
                                $store
                            }
"@
    if($hit){$probe+="`n                            if (cached) { $hit }"}
    else{$probe=$probe.Replace('bool cached = true;','').Replace('cached = false;','')}
    $body=@"
int kind;
                        if ($enabled)
                        {
                            $probe
                        }
                        else
                        {
                            kind = $classes;
                            $restart
                        }
                        $after
"@
    if($id -in 'Q54','Q55'){
        $locals="$decl int s = 4, a = 4;"
        $recover=''
        if($id -eq 'Q55'){
            $locals+=' int prior = 0, recovered = 0;'
            $recover='if (budget == 0 && kind != prior && (recovered & kind) == 0) { budget = 4; recovered |= kind; }'
            $after='prior = kind;'
        }
        $body=@"
int kind;
                        Type? type = (s | a) == 0 ? null : guard.GetType();
                        if (s != 0 && type == lastSync) { kind = 1; if (s < 4) s++; }
                        else if (a != 0 && type == lastAsync) { kind = 2; if (a < 4) a++; }
                        else
                        {
                            kind = $classes;
                            ref int budget = ref (kind == 1 ? ref s : ref a);
                            $recover
                            if (budget != 0)
                            {
                                budget--;
                                if (kind == 1) lastSync = type ?? guard.GetType();
                                else lastAsync = type ?? guard.GetType();
                            }
                        }
                        $after
"@
    }
    if($tailMode){
        $body="int kind;`n                        $probe"
        $locals+=' int chunkStart = processedCount;'
        $before=Get-Part $text $loop $end
        $first=$before.Replace('processedCount++;',"processedCount++;`n                    if (credit == 0) break;")
        $suffix='var remaining = chunk[(processedCount - chunkStart)..];'
        if($tailMode -eq 2){
            $suffix+="`n"+$tail.Replace('in chunk)','in remaining)')
        }else{
            $suffix+=' if (!remaining.IsEmpty && !Finish(remaining, ref processedCount)) return false;'
            $tailBody=$tail.Replace('in chunk)','in guards)')
            $helper=@"

    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool Finish(ReadOnlySpan<IRaiiGuard> guards, ref int processedCount)
    {
$tailBody
        return true;
    }
"@
            $text=$text.Insert($text.LastIndexOf('}'),$helper+"`n")
        }
        $text=$text.Replace($before,$first+"`n                "+$suffix)
    }
    $text=$text.Replace($decl,$locals).Replace($old,$body+"`n                        ")
    if(!$text.Contains($locals) -or !$text.Contains($body)){throw "Template drift $id"}
    [IO.File]::WriteAllText("$dest/$id.g.cs",$text)
}
