#requires -Version 7.2
param([string]$Results="$PSScriptRoot/Results",[switch]$HotRange)
# Walk a selected successful path in the retained x64 disassembly. The only
# profile-specific inputs are taken conditional branches, as method offsets.
# Calls count as one instruction. No claim about retired instructions or callees.
$ErrorActionPreference='Stop'
$paths=@{
    Before=@{Sync='08D';Async='09D 11D';Custom='0B1';First='164 176 1A2';Hit='16E'}
    G5=@{Sync='08D';Async='09D 115';Custom='0B1 0DB';First='15C 16E 19A';Hit='166'}
    Legacy=@{Sync='091';Async='';Custom='091';First='0D6 0FA';Hit='0D6'}
    M4=@{Sync='08D';Async='09D 11D';Custom='0B1';First='157 174';Hit=''}
    Mix31=@{Sync='08D';Async='09D 11D';Custom='0B1';First='157 175';Hit=''}
}
if($HotRange){
    $paths=@{
        L2=$paths.Before
        M4=$paths.M4
        Package=@{Sync='124';Async='130 09A';Custom='148';First='0D6';Hit=''}
    }
}
$text=Get-Content "$Results/Native.asm.txt" -Raw
$rows=foreach($section in ($text -split '(?m)^; ')){
    if($section -notmatch '^(\w+) (\w+) RVA (\w+) length \d+(?: inner (\w+)\.\.(\w+))?'){continue}
    $gc,$id=$Matches[1],$Matches[2]
    if(!$paths.ContainsKey($id)){continue}
    $base=[Convert]::ToInt32($Matches[3],16)
    if($HotRange){
        $start=if($id -eq 'Package'){0x109}else{0x072}
        $end=switch($id){Package{0x103} M4{0x1AC} L2{0x1E8}}
    }else{
        $start=[Convert]::ToInt32($Matches[4],16)
        $end=[Convert]::ToInt32($Matches[5],16)
    }
    $ops=@{}
    $next=@{}
    $last=-1
    foreach($line in $section.Split([char]10)){
        if($line -match '^\+([0-9A-F]+)  (.+)'){
            $ip=[Convert]::ToInt32($Matches[1],16)
            $next[$last]=$ip
            $ops[$ip]=$Matches[2].Trim()
            $last=$ip
        }
    }
    foreach($kind in 'Sync','Async','Custom'){
        foreach($slot in 'First','Hit'){
            $taken=@(($paths[$id][$kind]+' '+$paths[$id][$slot]).Split(' ')|Where-Object {$_})
            $walk=@()
            $offsets=@()
            $ip=$start
            while($true){
                if(!$ops.ContainsKey($ip) -or $walk.Count -gt 110){throw "Path changed $id $kind $slot"}
                $op=$ops[$ip]
                $walk+=$op
                $hex=$ip.ToString('X3')
                $offsets+=$hex
                if($ip -eq $end){break}
                if($op -match '^(j\w+) (?:short |near ptr )([0-9A-F]+)h$' -and
                    ($Matches[1] -eq 'jmp' -or $hex -in $taken)){
                    $ip=[Convert]::ToInt32($Matches[2],16)-$base
                }else{$ip=$next[$ip]}
            }
            if(($taken|Where-Object {$_ -notin $offsets}) -or $op -notmatch '^j(l|ge) ' -or
                @($walk -match '^inc dword ptr \[rbx\+18h\]').Count -ne 1 -or
                @($walk -match '^inc dword ptr \[rsi\]').Count -ne 1){
                throw "Review the branch offsets for $gc $id $kind $slot"
            }
            [pscustomobject]@{gc=$gc;id=$id;kind=$kind;slot=$slot;instructions=$walk.Count
                conditional=@($walk -match '^j(?!mp)').Count;jumps=@($walk -match '^jmp ').Count
                calls=@($walk -match '^call ').Count;thresholdChecks=@($walk -match '\[rbx\+1Ch\]').Count
                offsets=$offsets -join '|'}
        }
    }
}
if($rows.Count -ne $paths.Count*12){throw 'Expected two collectors and six paths per policy'}
$rows|Export-Csv "$Results/Paths.csv" -UseQuotes AsNeeded
