#requires -Version 7.2
param([Parameter(Mandatory)][string]$Root,[string]$Id,[string]$GCMode='workstation',[string]$Mode='on')
$ErrorActionPreference='Stop'
$out=(Resolve-Path $Root).Path
$rootDir="$out/solo/$Id"
$type=if($Id -eq 'B'){'RaiiTracker'}else{$Id+'Tracker'}
$native=$Mode -eq 'native'
$dir=(New-Item -Type Directory -Force "$rootDir/detail/$GCMode/$Mode").FullName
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
    $env:DOTNET_JitDisasm='*Tracker*:TryTrackRange* *Tracker*:Track* *Tracker*:Remaining* *Tracker*:RangeGeneric*'
    $env:DOTNET_JitStdOutFile="$dir/jit.asm"
    $env:DOTNET_JitDisasmOnlyOptimized='1'
    $config="$out/net11.0/$GCMode/$Mode/blend/mode.json"
    $line='"'+(Get-Command dotnet).Source+'" exec --runtimeconfig "'+$config+'" "'+$rootDir+'/jit/Native.dll" '+$GCMode+' "'+$dir+'" count'
}

# Direct branches delimit basic blocks. Calls always return for these successful
# inputs. Reject indirect jump tables rather than guessing their destinations.
$wanted='^(TrackRange|TryTrackRange|TryTrackRangeCore|TrackOnly|RemainingOnly|RemainingLocked|RangeGeneric|Update|Miss|ReadDisposed|TryTrackLocked|AppendLiveLocked|Add)(<.*>)?$'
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
            if($name -notmatch $wanted -and !($name -eq 'Measure' -and $Id -eq 'K2')){continue}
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
    $ops=@{};$leaders=@{};$prevEnd='';$cut=$true;$method=''
    foreach($raw in Get-Content "$dir/$file"){
        if($raw -match '^METHOD_(.+)'){$method=$Matches[1];$cut=$true;continue}
        if(!$method -or $raw.Replace('`','') -notmatch '^([0-9a-f]{16})\s+([0-9a-f]+)\s+(.+)$'){continue}
        $pc=$Matches[1];$hex=$Matches[2];$op=$Matches[3]
        if($cut -or $prevEnd -ne $pc){$leaders[$pc]=1}
        $prevEnd=([Convert]::ToInt64($pc,16)+[long]($hex.Length/2)).ToString('x16')
        $ops[$pc]=@($op,$method)
        $cut=$op -match '^(j[a-z]+|ret|int\s|ud2)'
        if($op -match '^j[a-z]+\s+.*?([0-9a-f]{16})\)?$'){$leaders[$Matches[1]]=1}
        elseif($op -match '^j[a-z]+\s+' -and $op -notmatch '^jmp\s+(qword ptr|r\w+$)'){throw "Unresolved $op"}
    }
    $blocks=@{};$last=''
    foreach($pc in $ops.Keys|Sort-Object){
        $op,$method=$ops[$pc]
        if($leaders[$pc]){
            $block=[pscustomobject]@{pc=$pc;method=$method;instructions=0;branches=0;calls=0;increments=0;interface=0;classes=0;typeTests=0;hits=0}
            $blocks[$pc]=$block
        }
        $block.instructions++
        if($op -match '^j'){$block.branches++}
        if($op -match '^inc\s+dword ptr \[r\w+\]$'){$block.increments++}
        if($op -match '^call'){
            $block.calls++
            if($op -match 'qword ptr \[r11\]|RhpInterfaceDispatch'){$block.interface++}
            if($op -match 'TypeCast__IsInstanceOfClass' -or (!$native -and $last -match '^mov\s+rcx,[0-9A-F]{10,}h$' -and $op -match '^call\s+[0-9a-f]{16}$')){$block.classes++}
        }
        if($op -match '^cmp\s+' -and ($last -match '^mov\s+r\w+,[0-9A-F]{10,}h$' -or $last -match '^lea\s+r\w+,\[Native!.*vftable')){$block.typeTests++}
        $last=$op
    }
    if($blocks.Count -lt 10){throw "No registration blocks $dir"}
    # Complete block profiles on Workstation PGO. In the other configurations
    # keep dynamic counts for every call, memory increment and type-test site.
    $full=$GCMode -eq 'workstation' -and $Mode -eq 'on'
    if(!$full){
        foreach($pc in @($blocks.Keys)){
            $block=$blocks[$pc]
            if(!$block.increments -and !$block.calls -and !$block.typeTests){$blocks.Remove($pc)}
        }
    }
    $blocks.Values|Export-Csv "$dir/blocks.csv" -UseQuotes AsNeeded
    $engine.Open("$dir/hits.log")
    foreach($pc in $blocks.Keys){$engine.Command('bp '+$pc+' ".echo H'+$pc+';gc"')}
    $first=$true
    foreach($api in 'Track','Discard','Count'){
        foreach($shape in 'Plain','ABThenPair','Period3','Recover16'){
            if(!$first -and !$engine.Next()){throw "No begin $shape"}
            $first=$false
            $engine.Command(".echo START_$($api)_$shape")
            if(!$engine.Next()){throw "No end $shape"}
            $engine.Command('.echo STOP')
        }
    }
    $engine.Command('bc *')
    if($engine.Next()){throw 'Extra marker'}
    $engine.Close()
    $active=$false
    $counts=foreach($raw in [IO.File]::ReadLines("$dir/hits.log")){
        if($raw -match '^START_(\w+)_(\w+)'){
            $active=$true;$api=$Matches[1];$shape=$Matches[2]
            foreach($block in $blocks.Values){$block.hits=0}
        }elseif($active -and $raw -match '^H([0-9a-f]{16})'){$blocks[$Matches[1]].hits++}
        elseif($active -and $raw -eq 'STOP'){
            $active=$false
            $total=[ordered]@{gc=$GCMode;mode=$Mode;policy=$Id;api=$api;input=$shape;instructions=0;branches=0;calls=0;increments=0;interface=0;classes=0;typeTests=0;host=0;tail=0}
            foreach($block in $blocks.Values){
                if(!$block.hits){continue}
                foreach($field in 'instructions','branches','calls','increments','interface','classes','typeTests'){$total[$field]+=$block.$field*$block.hits}
                if($block.method -eq 'Measure'){$total.host+=$block.instructions*$block.hits}
                if($block.method -like 'Remaining*'){$total.tail+=$block.instructions*$block.hits}
            }
            if(($full -and $total.instructions -lt 500) -or $total.calls -lt 30){throw "Incomplete trace $Id $api $shape $($total.instructions)"}
            if(!$full){foreach($field in 'instructions','branches','tail','host'){$total[$field]=$null}}
            [pscustomobject]$total
        }
    }
    if($counts.Count -ne 12){throw 'Trace length'}
    $counts|Export-Csv "$dir/counts.csv" -UseQuotes AsNeeded
}finally{$engine.Dispose()}
