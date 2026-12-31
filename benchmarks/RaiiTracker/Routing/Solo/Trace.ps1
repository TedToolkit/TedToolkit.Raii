#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory,[string]$Id,
    [ValidateSet('workstation','server')][string]$GCMode='workstation',
    [ValidateSet('on','off','native')][string]$Mode='native',
    [ValidateSet('count','cache')][string]$Command='count',[string]$Image,[string]$Directory,
    [switch]$IncludeAncestry)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $OutputDirectory).Path
$root="$out/solo/$Id"
$type=if($Id -eq 'B'){'RaiiTracker'}else{$Id+'Tracker'}
$native=$Mode -eq 'native'
if(!$Directory){$Directory="$root/count/$GCMode/$Mode"}
$dir=(New-Item -Type Directory -Force $Directory).FullName
if(!('SoloDebugger' -as [type])){Add-Type -CompilerOptions '/unsafe' -Path "$PSScriptRoot/../../Shared/Solo/Debugger.cs"}
$symbols="$root/net11.0/$GCMode/native"
$env:_NT_SYMBOL_PATH=$symbols
$env:_NT_ALT_SYMBOL_PATH=''
if($native){
    if(!$Image){$Image="$symbols/Native.exe"}
    if((Get-FileHash $Image).Hash -ne (Get-Content "$symbols/native.hash")){throw 'Native hash mismatch'}
    $line='"'+$Image+'" '+$GCMode+' "'+$dir+'" '+$Command
}else{
    if($Command -ne 'count'){throw 'Cache probes require Native AOT'}
    $env:DOTNET_TieredCompilation='1'
    $env:DOTNET_TieredPGO=[int]($Mode -eq 'on')
    $env:DOTNET_TC_CallCountingDelayMs='0'
    $env:DOTNET_JitDisasm='*Tracker*:TryTrackRangeCore *Tracker*:Matches* *Tracker*:TrackRange'
    $env:DOTNET_JitStdOutFile="$dir/jit.asm"
    $env:DOTNET_JitDisasmOnlyOptimized='1'
    $config="$out/net11.0/$GCMode/$Mode/blend/mode.json"
    $line='"'+(Get-Command dotnet).Source+'" exec --runtimeconfig "'+$config+'" "'+$root+'/jit/Native.dll" '+$GCMode+' "'+$dir+'" count'
}

# Classify only the optimized validation instructions. The self test, interface
# fallback and class helper calls are separate counters, not exact-type probes.
function Get-Sites {
    $prev=''
    foreach($raw in Get-Content "$dir/disasm.log"){
        $inst=$raw.Replace('`','')
        if($inst -notmatch '^([0-9a-f]{16})\s+[0-9a-f]+\s+(.+)$'){continue}
        $address=$Matches[1];$op=$Matches[2]
        $kind=if($op -match '^cmp\s+' -and
            ($prev -match '^mov\s+(r\w+),[0-9A-F]{10,}h$' -or $prev -match '^lea\s+r\w+,\[Native!.*DeferredGuard.*vftable')){
            'type'
        }elseif($IncludeAncestry -and $native -and $op -match '^cmp\s+' -and
            $prev -match '^lea\s+r\w+,\[Native!Variants_TedToolkit_Raii_(Async)?RaiiGuard::vftable'){
            'parent'
        }elseif($op -match '^call\s+.*TypeCast__IsInstanceOfClass' -or
            (!$native -and $prev -match '^mov\s+rcx,[0-9A-F]{10,}h$' -and $op -match '^call\s+[0-9a-f]{16}$')){
            'class'
        }elseif($op -match '^cmp\s+r\w+(?<!d),r\w+(?<!d)$'){
            'self'
        }elseif($op -match '^call\s+(qword ptr \[r11\]|Native!RhpInterfaceDispatch)' -and (!$native -or $prev -match 'IsDisposed')){
            'fallback'
        }
        if($kind){[pscustomobject]@{address=$address;kind=$kind;instruction=$op;previous=$prev}}
        $prev=$op
    }
}

$engine=[SoloDebugger]::new()
try{
    $engine.Launch($line)
    $engine.Command('sxd av')
    $engine.Open("$dir/disasm.log")
    $engine.Command('.sympath '+$symbols)
    if($Command -eq 'cache'){
        # Record the allocation length of every dispatch-cache table from startup.
        $engine.Command('x Native!*GenericCache*CreateCacheTable*')
        $engine.Close()
        $site=@(Get-Content "$dir/disasm.log"|Where-Object {$_ -match '^[0-9a-f`]+ Native!S_P_CoreLib.*GenericCache.*CachedInterfaceDispatch.*__CreateCacheTable \('})
        if($site.Count -ne 1){throw 'Cannot identify the cache builder'}
        $engine.Open("$dir/cache.log")
        $engine.Command('bp '+$site[0].Split(' ')[0]+' ".printf \"TABLE %d\\n\",@edx;k 12;gc"')
        foreach($name in 'Start','FirstPlain','WarmPlain','FirstPoly','RepeatPoly','StablePoly','First512','Repeat512','Warm512','Stable512','ReturnPlain','Idle'){
            if(!$engine.Next()){throw $name}
            $engine.Command('.echo STAGE '+$name)
        }
        if($engine.Next()){throw 'Unexpected extra breakpoint'}
        $engine.Close()
        if(!(Test-Path "$dir/phases.csv")){throw $dir}
        $phase='Startup'
        $rows=foreach($entry in Get-Content "$dir/cache.log"){
            if($entry -match '^STAGE (\w+)'){$phase=$Matches[1]}
            if($entry -match '^TABLE (\d+)'){
                $n=[int]$Matches[1]
                [pscustomobject]@{phase=$phase;capacity=$n;bytes=24+32*($n+1)}
            }
        }
        if($rows[0].capacity -ne 2 -or $rows[1].capacity -ne 128){throw "Missing initial cache $dir"}
        $rows|Export-Csv "$dir/table.csv"
        return
    }
    if(!$engine.Next()){throw 'Missing first marker'}
    $methods=@('TryTrackRangeCore')
    if(!$native -and $Id -eq 'B'){
        # Tier 1 may expand the B loop into the entry point.
        $outer=Import-Csv "$dir/Events.csv"|Where-Object method -eq 'TrackRange'|Select-Object -Last 1
        if([int]$outer.size -gt 400){$methods=@('TrackRange')}
    }

    foreach($name in $methods){
        if($native){
            $engine.Command("uf Native!Variants_TedToolkit_Raii_${type}__$name")
        }else{
            $row=Import-Csv "$dir/Events.csv"|Where-Object method -eq $name|Select-Object -Last 1
            if($row.flags -ne '520'){throw "Missing Tier1 $Id $name"}
            $start=[long]$row.address
            $engine.Command(('u {0:x} {1:x}' -f $start,($start+[int]$row.size-1)))
        }
    }
    $engine.Close()
    $sites=@(Get-Sites)
    $sites|Export-Csv "$dir/sites.csv"
    if($Id -in 'B','L2' -and @($sites|Where-Object kind -eq 'class').Count -lt 2){throw "Class helpers $dir"}

    # Both base-class checks call the same leaf helper on this .NET 11 x64 build.
    # Collect the return PC at each MethodTable comparison to exclude unrelated callers.
    $returns=@()
    $comparisons=@()
    if($IncludeAncestry -or $Id -in 'B','L2','V4','V5','Y3','Y7','Y10'){
    $targets=foreach($site in $sites|Where-Object kind -eq 'class'){
        $returns+=([Convert]::ToInt64($site.address,16)+5).ToString('x16')
        if($site.instruction -notmatch '([0-9a-f]{16})\)?$'){throw $site.instruction}
        $Matches[1]
    }
    if($targets[0] -ne $targets[1]){throw 'Unexpected class helper'}
    $engine.Open("$dir/helper.log")
    if($native){$engine.Command('uf Native!S_P_CoreLib_System_Runtime_TypeCast__IsInstanceOfClass')}
    else{$engine.Command("uf $($targets[0])")}
    $engine.Close()
    $comparisons=foreach($line in Get-Content "$dir/helper.log"){
        if($line.Replace('`','') -match '^([0-9a-f]{16})\s+[a-f0-9]+\s+cmp\s+(rax|qword ptr \[rdx\]),rcx$'){
            $Matches[1]
        }
    }
    if(($native -and $comparisons.Count -ne 6) -or $comparisons.Count -lt 4 -or $comparisons.Count -gt 12){throw "Unexpected class helper shape $dir"}
    }
    $returns|Set-Content "$dir/return.txt"
    # Record exact comparisons and class calls. Selected predictive and static paths
    # need the supplementary, much more expensive helper traversal trace.
    if (!$comparisons.Count) { $sites=@($sites | Where-Object { $_.kind -eq 'type' -or ($_.kind -eq 'class' -and $Id -notin 'U2','U3','Y9') }) }
    $engine.Open("$dir/hits.log")
    foreach($pc in $comparisons){$engine.Command('bp '+$pc+' ".printf \"CHECK_'+$pc+' %p\\n\",poi(@rsp);gc"')}
    foreach($site in $sites){$engine.Command('bp '+$site.address+' ".echo HIT_'+$site.address+';gc"')}
    $first=$true
    foreach($shape in 'Plain','Sync','Async','State','From','Poly','Blend','AB','ABCC','HTrap','FamilyLast','StableLast','BudgetEdge','Noise','LateSame','DeepS16','DeepA16','PairsDeep','PairsTrap','AltDeep','Revert'){
        if(!$first -and !$engine.Next()){throw "Missing begin $shape"}
        $first=$false
        $engine.Command(".echo BEGIN_$shape")
        if(!$engine.Next()){throw "Missing end $shape"}
        $engine.Command(".echo END_$shape")
    }
    $engine.Command('bc *')
    if($engine.Next()){throw 'Unexpected marker'}
    $engine.Close()
    $raw=Get-Content "$dir/hits.log" -Raw
    $counts=foreach($shape in 'Plain','Sync','Async','State','From','Poly','Blend','AB','ABCC','HTrap','FamilyLast','StableLast','BudgetEdge','Noise','LateSame','DeepS16','DeepA16','PairsDeep','PairsTrap','AltDeep','Revert'){
        $section=[regex]::Match($raw,"(?ms)^BEGIN_$shape.*?^END_$shape")
        if(!$section.Success){throw $shape}
        foreach($pc in $comparisons){
            $n=[regex]::Matches($section.Value,'(?im)^CHECK_'+$pc+' ('+($returns -join '|')+')').Count
            [pscustomobject]@{gc=$GCMode;mode=$Mode;policy=$Id;input=$shape;kind='ancestry';address=$pc;hits=$n}
        }
        foreach($site in $sites){
            $n=[regex]::Matches($section.Value,'(?m)^HIT_'+$site.address).Count
            [pscustomobject]@{gc=$GCMode;mode=$Mode;policy=$Id;input=$shape;kind=$site.kind;address=$site.address;hits=$n}
        }
    }
    if($comparisons.Count -gt 0){

    foreach($sample in $counts|Group-Object input){
        $firstCheck=($sample.Group|Where-Object address -eq $comparisons[0]).hits
        $calls=($sample.Group|Where-Object kind -eq 'class'|Measure-Object hits -Sum).Sum
        if($firstCheck -ne $calls){throw "Unattributed class helper calls $dir $firstCheck/$calls"}
    }
    }
    $counts|Export-Csv "$dir/counts.csv"
}finally{$engine.Dispose()}


