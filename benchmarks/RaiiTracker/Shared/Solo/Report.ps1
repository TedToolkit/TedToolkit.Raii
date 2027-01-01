#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory,[string]$Lab="$PSScriptRoot/..",[int]$Runs=9,[switch]$MemoryOnly)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $OutputDirectory).Path
. "$Lab/Policies.ps1"
$ids=@($policies|Where-Object {$_ -ne 'C'})
$stages='Start','FirstPlain','WarmPlain','FirstPoly','RepeatPoly','StablePoly','First512','Repeat512','Warm512','Stable512','ReturnPlain','Idle'
$gcs='workstation','server'
$blocks=[Collections.Generic.List[object]]::new()
$events=[Collections.Generic.List[object]]::new()
$means=[Collections.Generic.List[object]]::new()
$code=[Collections.Generic.List[object]]::new()
function Get-Median([double[]]$values){
    if($values.Count -ne $Runs -or $Runs%2 -ne 1){throw "Expected $Runs placements (odd count)"}
    [array]::Sort($values)
    $values[($Runs-1)/2]
}
function Get-Identity([string]$path,[string]$name,[string]$mode,[bool]$dynamic){
    $owner,$gcId,$version,$jit,$address=(Get-Content "$path/identity.txt").Split(',')
    if($owner -ne $name -or $gcId -ne $mode -or $version -notlike '11.*' -or $jit -ne $dynamic.ToString() -or !$address){throw $path}
    $address
}
foreach($gc in $gcs){
    foreach($id in $ids){
        $prefix=if($id -eq 'B'){'RaiiTracker'}else{$id+'Tracker'}
        $root="$out/solo/$id"
        $bin="$root/net11.0/$gc/native"
        $name="Variants_TedToolkit_Raii_$prefix"
        $map=[xml](Get-Content "$bin/Native.map.xml" -Raw)
        $methods=@($map.ObjectNodes.MethodCode|Where-Object {$_.Name -match '^Variants_TedToolkit_Raii_\w+?Tracker_'})
        if($methods.Where({!$_.Name.StartsWith($name+'_')}).Count -gt 0){throw "Foreign policy $bin"}
        $core=$methods.Where({$_.Name.EndsWith('__TryTrackRangeCore')})
        if($core.Count -ne 1){throw "Missing candidate $bin"}
        $code.Add([pscustomobject]@{gc=$gc;policy=$id;core=$core[0].Length;total=($methods|Measure-Object Length -Sum).Sum
            methods=$methods.Count;hash=Get-Content "$bin/native.hash"})
        $cases=foreach($r in 0..($Runs-1)){
            $d="$root/runs/$gc/$r"
            $address=Get-Identity $d $prefix $gc $false
            if((Get-Identity "$d/trace" $prefix $gc $false) -ne $address){throw "Different image base $d"}
            $data=Import-Csv "$d/phases.csv"
            $trace=Import-Csv "$d/trace/phases.csv"
            if($data.Count -ne $stages.Count -or ($data.phase -join ',') -ne ($stages -join ',') -or
                ($data.bytes -join ',') -ne ($trace.bytes -join ',') -or ($data.maxBytes -join ',') -ne ($trace.maxBytes -join ',')){throw "Nonmatching replay $d"}
            $tables=Import-Csv "$d/trace/table.csv"
            $log=Get-Content "$d/trace/cache.log" -Raw
            $stacks=[regex]::Matches($log,'(?ms)^TABLE (\d+)\r?\n(.*?)(?=^TABLE |^\.echo |^Closing open|\z)')
            if($stacks.Count -ne $tables.Count){throw $d}
            $capacity=0
            for($j=0;$j -lt $tables.Count;$j++){
                $t=$tables[$j]
                $n=[int]$t.capacity
                $stack=$stacks[$j].Value
                if($stacks[$j].Groups[1].Value -ne $t.capacity -or $stack -notmatch 'CachedInterfaceDispatch_Key.*__CreateCacheTable' -or
                    ($j -ge 2 -and $n -ne 2*$capacity) -or [int]$t.bytes -ne 24+32*($n+1)){throw "Cache size $d"}
                $capacity=$n
                $origin=if($j -lt 2){'Startup'}elseif($stack -match 'Tracker__TryTrackRangeCore|Tracker__ReadDisposed'){'Registration'}
                    elseif($stack -match 'Tracker__ExitAsync'){'Disposal'}else{'Other'}
                $events.Add([pscustomobject]@{gc=$gc;policy=$id;run=$r;phase=$t.phase;capacity=$n;arrayBytes=$t.bytes;origin=$origin})
            }
            $capacity=128
            foreach($row in $data){
                foreach($t in $tables.Where({$_.phase -eq $row.phase})){$capacity=[int]$t.capacity}
                $sample=[pscustomobject]@{gc=$gc;policy=$id;run=$r;imageBase=$address;phase=$row.phase;batches=$row.batches
                    bytes=[long]$row.bytes;largest=[long]$row.maxBytes;ns=[double]$row.nsPerBatch;capacity=$capacity
                    managedB=[long]$row.managed;wsKiB=[long]$row.working/1024;privateKiB=[long]$row.private/1024
                    wsGrowthKiB=([long]$row.working-[long]$data[0].working)/1024;collections=$row.collections}
                $blocks.Add($sample)
                $sample
            }
        }
        foreach($stage in $stages){
            $set=$cases.Where({$_.phase -eq $stage})
            $means.Add([pscustomobject]@{gc=$gc;policy=$id;phase=$stage;bases=@($set.imageBase|Sort-Object -Unique).Count
                ns=Get-Median $set.ns;bytes=Get-Median $set.bytes;largest=($set.largest|Measure-Object -Maximum).Maximum
                nonzero=$set.Where({$_.bytes -gt 0}).Count;minCapacity=($set.capacity|Measure-Object -Minimum).Minimum
                capacity=Get-Median $set.capacity;maxCapacity=($set.capacity|Measure-Object -Maximum).Maximum
                managedB=Get-Median $set.managedB;privateKiB=Get-Median $set.privateKiB;wsKiB=Get-Median $set.wsKiB
                wsGrowthKiB=Get-Median $set.wsGrowthKiB;wsMinKiB=($set.wsKiB|Measure-Object -Minimum).Minimum
                wsMaxKiB=($set.wsKiB|Measure-Object -Maximum).Maximum})
        }
    }
}
$code|Export-Csv "$out/SoloCode.csv"
$events|Export-Csv "$out/CacheEvents.csv"
$blocks|Export-Csv "$out/SoloSamples.csv"
$means|Export-Csv "$out/SoloMemory.csv"
if($MemoryOnly){return}
$totals=foreach($gc in $gcs){
    foreach($mode in 'on','off','native'){
        foreach($id in $ids){
            $dir="$out/solo/$id/checks/$gc/$mode"
            $prefix=if($id -eq 'B'){'RaiiTracker'}else{$id+'Tracker'}
            $null=Get-Identity $dir $prefix $gc ($mode -ne 'native')
            $hits=Import-Csv "$dir/counts.csv"
            $text=Get-Content "$dir/hits.log" -Raw
            $returns=(Get-Content "$dir/return.txt") -join '|'
            $sites=Import-Csv "$dir/sites.csv"
            if(@($sites|Where-Object kind -eq 'class').Count -ne 2){throw $dir}
            foreach($inputName in 'Plain','Sync','Async','State','From','Poly','Blend'){
                $section=[regex]::Match($text,"(?ms)^BEGIN_$inputName.*?^END_$inputName")
                if(!$section.Success){throw $dir}
                $counts=@{type=0;ancestry=0;self=0;class=0;fallback=0}
                $group=$hits.Where({$_.input -eq $inputName})
                foreach($site in $group){
                    $pattern=if($site.kind -eq 'ancestry'){"(?im)^CHECK_$($site.address) ($returns)"}else{"(?m)^HIT_$($site.address)"}
                    $value=[regex]::Matches($section.Value,$pattern).Count
                    if($value -ne [int]$site.hits){throw "Count mismatch $dir"}
                    $counts[$site.kind]+=$value
                }
                $expected=if($id -eq 'B'){32}elseif($inputName -eq 'Plain'){0}elseif($id -eq 'K3'){
                    if($inputName -eq 'Blend'){16}else{32}
                }else{switch($inputName){'Blend'{8}'Async'{32}'State'{16}'From'{16}default{0}}}
                if($counts.self -ne $expected -or $counts.ancestry -lt $counts.class -or
                    ($mode -ne 'on' -and $id -ne 'B' -and $counts.type -ne $(if($inputName -eq 'Plain'){48}elseif($inputName -eq 'Blend'){56}else{64}))){
                    throw "Unexpected path $dir $inputName $($counts.self)/$expected"
                }
                [pscustomobject]@{gc=$gc;mode=$mode;policy=$id;input=$inputName;items=32
                    inlineTypeCmp=$counts.type;classCalls=$counts.class;helperTypeCmp=$counts.ancestry
                    typeCmpTotal=$counts.type+$counts.ancestry;self=$counts.self;getterFallback=$counts.fallback}
            }
        }
    }
}
if($totals.Count -ne 336){throw 'Incomplete type probes'}
$totals|Export-Csv "$out/TypeCounts.csv"
"Verified $($blocks.Count) isolated phases, $($events.Count) cache events and $($totals.Count) instruction probes."
