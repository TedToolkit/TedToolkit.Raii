#requires -Version 7.2
param([Parameter(Mandatory)][string]$Root,[string]$Id,[string]$GCMode='workstation',[string]$Mode='on',[string]$Profile='ABThenPair')
$env:RAII_PROFILE=$Profile
$ErrorActionPreference='Stop'
$out=(Resolve-Path $Root).Path
$rootDir="$out/solo/$Id"
$type=if($Id -eq 'B'){'RaiiTracker'}else{$Id+'Tracker'}
$native=$Mode -eq 'native'
$dir=(New-Item -Type Directory -Force "$rootDir/detail/$GCMode/$Mode/$Profile").FullName
if(!('SoloDebugger' -as [type])){Add-Type -CompilerOptions '/unsafe' -Path "$PSScriptRoot/../Shared/Solo/Debugger.cs"}
$symbols="$rootDir/net11.0/$GCMode/native"
$env:_NT_SYMBOL_PATH=$symbols
$env:_NT_ALT_SYMBOL_PATH=''
if($native){
    $image="$symbols/Native.exe"
    if((Get-FileHash $image).Hash -ne (Get-Content "$symbols/native.hash")){throw 'Native hash mismatch'}
    $line='"'+$image+'" '+$GCMode+' "'+$dir+'" count'
}else{
    $env:DOTNET_TieredCompilation='1'
    $env:DOTNET_TieredPGO=[int]($Mode -eq 'on')
    $env:DOTNET_TC_CallCountingDelayMs='0'
    $env:DOTNET_JitDisasm='*Tracker*:TryTrackRange* *Tracker*:Track* *Tracker*:Remaining* *Tracker*:*Range *Tracker*:CustomLocked'
    $env:DOTNET_JitStdOutFile="$dir/jit.asm"
    $env:DOTNET_JitDisasmOnlyOptimized='1'
    $config="$out/net11.0/$GCMode/$Mode/blend/mode.json"
    $line='"'+(Get-Command dotnet).Source+'" exec --runtimeconfig "'+$config+'" "'+$rootDir+'/jit/Native.dll" '+$GCMode+' "'+$dir+'" count'
}

# Restrict breakpoints to optimized registration code and helpers.
$wanted='^(TrackRange|TryTrackRange|TryTrackRangeCore|OptimizedRange|GenericRange|Supported|CustomLocked|RemainingLocked|RangeGeneric|Update|Miss|ReadDisposed|TryTrackLocked|TryAppendLocked|AppendLiveLocked|AppendCold|TryReuse|Add|AddCold|CompactCold|AllocateCold)(<.*>)?$'
$engine=[SoloDebugger]::new()
try{
    $engine.Launch($line)
    $engine.Command('sxd av')
    $engine.Open("$dir/disasm.log")
    $engine.Command('.sympath '+$symbols)
    if(!$engine.Next()){throw 'Missing first marker'}
    if($native){
        $engine.Command("x Native!Variants_TedToolkit_Raii_${type}*")
        $engine.Command("x Native!Native_Program__Measure")
        $engine.Close()
        Copy-Item "$dir/disasm.log" "$dir/symbols.log" -Force
        $engine.Open("$dir/body.log")
        foreach($str in Get-Content "$dir/symbols.log"){
            if($str.Replace('`','') -notmatch "^([0-9a-f]{16}) Native!(?:Variants_TedToolkit_Raii_${type}(?:_GuardEntries)?__|Native_Program__)([^ ]+) "){continue}
            $start=$Matches[1];$name=$Matches[2]
            if($name -notmatch $wanted -and $name -ne 'Measure'){continue}
            $engine.Command(".echo METHOD_$name")
            $engine.Command("uf $start")
        }
    }else{
        $events=Import-Csv "$dir/Events.csv" | Group-Object id | ForEach-Object {$_.Group[-1]}
        foreach($row in $events){
            if($row.method -notmatch $wanted){continue}
            $start=[long]$row.address
            $engine.Command(".echo METHOD_"+$row.method)
            $engine.Command(('u {0:x} {1:x}' -f $start,($start+[int]$row.size-1)))
        }
    }
    $engine.Close()
    $file=if($native){'body.log'}else{'disasm.log'}
    $ops=@{}
    $method=''
    foreach($raw in Get-Content "$dir/$file"){
        if($raw -match '^METHOD_(.+)'){$method=$Matches[1];continue}
        if(!$method -or $raw.Replace('`','') -notmatch '^([0-9a-f]{16})\s+([0-9a-f]+)\s+(.+)$'){continue}
        $ops[$Matches[1]]=@($Matches[3],$method,($Matches[2].Length/2))
    }
    # A batch has 32 distinct live objects. The successful _count increment
    # closes an element. Exactly 32 boundaries are mandatory in every trace.
    # Read only disassembler operands, never an object header.
    $sites=@{}
    $prev='';$next='';$origin=''
    foreach($pc in $ops.Keys|Sort-Object){
        $op,$method,$size=$ops[$pc]
        if($next -ne $pc -or $method -ne $origin){$prev=''}
        $target='';$kind=''
        if($op -match '^inc\s+dword ptr \[r\w+\+18h\]$'){$kind='end'}
        # The eager and split candidates publish index + 1 from a register.
        elseif($Id -in 'Eager','Split' -and $op -match '^mov\s+dword ptr \[r\w+\+18h\],(\w+)$' -and
            $prev -match ("^(inc\s+"+$Matches[1]+"|lea\s+"+$Matches[1]+",\[r\w+\+1\])$")){$kind='end'}
        elseif($op -match '^cmp\s+' -and $prev -match '^mov\s+(r\w+),([0-9A-F]{10,})h$'){
            $reg=$Matches[1];$address=$Matches[2]
            if($op -match "\b$reg\b"){$kind='exact';$target=$address}
        }elseif($native -and $op -match '^cmp\s+' -and $prev -match "^lea\s+(r\w+),\[Native!.*vftable.*\(([0-9a-f]{16})\)"){
            $reg=$Matches[1];$address=$Matches[2]
            if($op -match "\b$reg\b"){$kind='exact';$target=$address}
        }elseif($op -match '^call\s+.*TypeCast__IsInstanceOfClass' -or
            (!$native -and $prev -match '^mov\s+rcx,[0-9A-F]{10,}h$' -and $op -match '^call\s+[0-9a-f]{16}$')){
            $kind='classes'
        }elseif($op -match '^call\s+(qword ptr \[r11\]|Native!RhpInterfaceDispatch)'){$kind='interface'}
        if($kind){
            $sites[$pc]=[pscustomobject]@{pc=$pc;method=$method;kind=$kind;target=$target;instruction=$op;previous=$prev}
        }
        $next=([Convert]::ToInt64($pc,16)+[long]$size).ToString('x16')
        $prev=$op;$origin=$method
    }
    if(!($sites.Values|Where-Object kind -eq 'end')){throw "Missing boundary $Id $GCMode $Mode"}
    $sites.Values|Export-Csv "$dir/sites.csv" -UseQuotes AsNeeded
    $engine.Open("$dir/hits.log")
    foreach($pc in $sites.Keys){$engine.Command('bp '+$pc+' ".echo H'+$pc+';gc"')}
    $first=$true
    foreach($shape in 'Plain','ABThenPair','Period3','Async3','Mix3','Defer3','Recover16','P16x1'){
        if(!$first -and !$engine.Next()){throw "No begin $shape"}
        $first=$false
        $engine.Command(".echo START_$shape")
        if(!$engine.Next()){throw "No end $shape"}
        $engine.Command('.echo STOP')
    }
    $engine.Command('bc *')
    if($engine.Next()){throw 'Extra marker'}
    $engine.Close()
    $active=$false
    $details=[Collections.Generic.List[object]]::new()
    $counts=foreach($raw in [IO.File]::ReadLines("$dir/hits.log")){
        if($raw -match '^START_(\w+)'){
            $active=$true;$shape=$Matches[1];$index=0;$seen=@{};$duplicate=$false
            $total=[ordered]@{gc=$GCMode;mode=$Mode;policy=$Id;warm=$Profile;input=$shape;exact=0;duplicates=0;objects=0;classes=0;interface=0;accepted=0}
        }elseif($active -and $raw -match '^H([0-9a-f]{16})'){
            $pc=$Matches[1];$site=$sites[$pc]
            if($site.kind -eq 'end'){
                if($duplicate){$total.objects++}
                $index++;$seen=@{};$duplicate=$false
            }else{
                $total[$site.kind]++
                if($site.kind -eq 'exact'){
                    $addr=$site.target
                    if($seen.ContainsKey($addr)){
                        $total.duplicates++;$duplicate=$true
                        $details.Add([pscustomobject]@{gc=$GCMode;mode=$Mode;policy=$Id;warm=$Profile;input=$shape;item=$index;first=$seen[$addr];again=$pc;target=$addr})
                    }else{$seen[$addr]=$pc}
                }
            }
        }elseif($active -and $raw -eq 'STOP'){
            $active=$false
            if($index -ne 32 -or $seen.Count){throw "Invalid element boundaries $Id/$Mode/$shape $index"}
            $total.accepted=$index
            [pscustomobject]$total
        }
    }
    if($counts.Count -ne 8){throw 'Trace length'}
    $details|Export-Csv "$dir/repeated.csv" -UseQuotes AsNeeded
    $counts|Export-Csv "$dir/counts.csv" -UseQuotes AsNeeded
}finally{$engine.Dispose()}
