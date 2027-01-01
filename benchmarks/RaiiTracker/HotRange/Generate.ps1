# Called by FirstItem/Native/Generate.ps1 with the shared tracker and dispatch templates.
$l2=& "$PSScriptRoot/../SlotReuse/L2.ps1"
$g5=& "$PSScriptRoot/../Registers/G5.ps1"
$loop=Segment $l2 '    private bool GenericRange(' '    [MethodImpl(MethodImplOptions.NoInlining)]'
$frozen=(Get-Content "$PSScriptRoot/M4.cs.txt" -Raw).TrimEnd()
$m4=(Swap $l2 $loop ($frozen+$lf+$lf)).Replace('const int PRIMARY_CAPACITY = 32;', 'const int PRIMARY_CAPACITY = INITIAL_COMPACTION_THRESHOLD;')
$spill=$env:RAII_SPILL -eq '1'
$foot=$env:RAII_FOOTPRINT -eq '1'
$study="$PSScriptRoot/../Footprint"
$dispatch=$env:RAII_RANGE -eq '1'
$rangeLab="$PSScriptRoot/../RangeDispatch"
$branch=$env:RAII_BRANCH -eq '1'
$branchLab="$PSScriptRoot/../BranchLayout"
$bulk=$env:RAII_BULK -eq '1'
$bulkLab="$PSScriptRoot/../BulkScan"
$suffix=$env:RAII_SUFFIX -eq '1'
$suffixLab="$PSScriptRoot/../ScanDispatch"
$firstSync=(Get-Content "$suffixLab/FirstSync.cs.txt" -Raw).ReplaceLineEndings("$lf")
if($suffix){& "$suffixLab/Async.ps1" $env:RAII_FIRST_SINGLE}
$parentSource=(Get-Content "$bulkLab/Parent.cs.txt" -Raw).ReplaceLineEndings("$lf")
$tail=(Get-Content "$branchLab/FuseTailInline.cs.txt" -Raw).ReplaceLineEndings("$lf")
$mix52=(Get-Content "$rangeLab/Mix52.cs.txt" -Raw).ReplaceLineEndings("$lf")
$mix48=(Get-Content "$study/Mix48.cs.txt" -Raw).ReplaceLineEndings("$lf")
$range=Segment $m4 '    private bool GenericRange(' '    [MethodImpl(MethodImplOptions.NoInlining)]'
$split=Swap $m4 $range ((Get-Content "$PSScriptRoot/../Spill/SplitLocal.cs.txt" -Raw).TrimEnd()+$lf+$lf)
$clear='        public void Clear(int index)'
$split=Swap $split $clear ((Get-Content "$PSScriptRoot/../Spill/ReuseAt.cs.txt" -Raw).TrimEnd()+$lf+$lf+$clear)
# Keep the duplicate control in screening and the dedicated A/A run reproducible.
$production=if($spill -and !$env:RAII_FIRST_SCREEN -and !$env:RAII_SPILL_AA){
    if($suffix){(Get-Content "$PSScriptRoot/../../../src/TedToolkit.Raii/RaiiTracker.cs" -Raw).ReplaceLineEndings("$lf")}elseif($bulk){$firstSync}elseif($branch){$parentSource}elseif($dispatch){$tail}elseif($foot){$mix52}else{$mix48}
}elseif($suffix){$firstSync}elseif($bulk){$parentSource}elseif($branch){$tail}elseif($dispatch){$mix52}elseif($foot){$mix48}else{$split}
if($branch -and $env:RAII_EAGER -eq '1'){
    $attribute='[MethodImpl(MethodImplOptions.NoInlining)]'+$lf+'        public void AddPrimary('
    $production=Swap $production $attribute ($attribute.Replace('NoInlining','NoInlining | MethodImplOptions.AggressiveOptimization'))
}
if($dispatch -and $env:RAII_TRIAL -eq '1' -and !$env:RAII_FIRST_SCREEN -and !$env:RAII_SPILL_AA){
    $production=& "$rangeLab/Variant.ps1" FuseCold
}
# Replay Mix52 before the JIT cold-registration follow-up.
if($foot -and $env:RAII_SPLIT_CALL -eq '1' -and !$env:RAII_FIRST_SCREEN -and !$env:RAII_SPILL_AA){
    $writer=Segment $production '            // Inline the write into this JIT miss path.' '            if (index == 0 && _handles.Length == 0)'
    $production=Swap $production $writer (@"
            AddPrimary(index, guard, remaining);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public void AddPrimary(int index, IRaiiGuard guard, int remaining)
        {
"@+$lf)
}
if($spill -and $env:RAII_SPILL_UNIFIED -eq '1' -and !$env:RAII_FIRST_SCREEN -and !$env:RAII_SPILL_AA){
    # Retain the first Mix48 experiment where JIT and Native AOT both split the scan.
    $production=Swap $production '(RuntimeFeature.IsDynamicCodeSupported ? count : Math.Min(count, INITIAL_COMPACTION_THRESHOLD))' 'Math.Min(count, INITIAL_COMPACTION_THRESHOLD)'
    $production=Swap $production '!RuntimeFeature.IsDynamicCodeSupported && i < count' 'i < count'
    $old=Segment $production '                var guard = RuntimeFeature.IsDynamicCodeSupported' '                if (guard is null)'
    $production=Swap $production $old ('                var guard = _entries.ReadSlot(i, primary: true);'+$lf)
}
$ids=@('Before','L2','G5','Legacy','Package')
if($spill){
    $ids+='M4'
    Copy-Item "$PSScriptRoot/../Spill/Measure.cs.txt" "$dir/Spill.g.cs"
    if($foot){
        $ids+='SplitLocal'
        if($dispatch){
            $ids+='Mix48'
            if($branch){
                $ids+='Mix52'
                if($bulk){
                    $ids+='Tail'
                    if($suffix){
                        $ids+='C6Base'
                        if($env:RAII_FIRST_SCREEN){$ids+=@(& "$suffixLab/Policies.ps1")}
                    }elseif($env:RAII_FIRST_SCREEN){$ids+=@(& "$bulkLab/Policies.ps1")}
                }elseif($env:RAII_FIRST_SCREEN){$ids+=@(& "$branchLab/Policies.ps1")}
            }elseif($env:RAII_FIRST_SCREEN){$ids+=@(& "$rangeLab/Policies.ps1")}
        }elseif($env:RAII_FIRST_SCREEN){$ids+=@(& "$study/Policies.ps1")}
        if($env:RAII_PAD){& "$study/Layout.ps1" $dir ([int]$env:RAII_PAD)}
    }elseif($env:RAII_FIRST_SCREEN){$ids+=@(& "$PSScriptRoot/../Spill/Policies.ps1")}
}elseif($env:RAII_FIRST_SCREEN){$ids+=@(& "$PSScriptRoot/Policies.ps1")+@('Slice','LocalHead','LocalSlice')}
function Get-HotTracker([string]$key){
    switch($key -replace '^Copy_',''){
        Before {if($suffix){return $firstSync};if($bulk){return $parentSource};if($branch){return $tail};if($dispatch){return $mix52};if($foot){return $mix48};if($spill){return $split};return $m4}
        C6Base {return $parentSource}
        Tail {return $tail}
        {$_ -eq 'Mix52' -and $branch} {return $mix52}
        {$_ -eq 'Mix48' -and $dispatch} {return $mix48}
        SplitLocal {return $split}
        M4 {return $m4}
        L2 {return $l2}
        G5 {return $g5}
        Legacy {return $base}
        Package {return $production}
        {$_ -in 'Audit','Race'} {
            # Probes are compiled into separate programs. Trap the overwrite before losing a handle.
            $body=Swap $production '        if (index == _handles.Length)' @'
        if ((uint)index < (uint)_handles.Length && _handles[index].IsAllocated) throw new Exception("Overwrite");
        if (index == _handles.Length)
'@
            $body=Swap $body '        // Native AOT can discard OptimizedRange' @'
        if (Interlocked.Exchange(ref _checked, 1) == 0) CheckSlots();
        // Native AOT can discard OptimizedRange
'@
            if($key -eq 'Race'){
                $range=Segment $body '    private bool GenericRange(' '    [MethodImpl(MethodImplOptions.NoInlining)]'
                $test='if ((uint)index >= (uint)_compactionThreshold)'
                if($dispatch -and !$range.Contains($test)){
                    $range=Segment $body '    private bool AppendMiss(' '    private bool OptimizedRange('
                }
                $body=Swap $body $range (Swap $range $test ("_afterMiss?.Invoke();"+$lf+'                            '+$test))
            }
            $probe=(Get-Content "$PSScriptRoot/../SlotReuse/$key.cs.txt" -Raw).Replace('EXPECT_OVERWRITE','false')
            return Swap $body '    private bool GenericRange(' ($probe+$lf+'    private bool GenericRange(')
        }
        default {
            if($suffix){return & "$suffixLab/Variant.ps1" ($key -replace '^Copy_','')}
            if($bulk){return & "$bulkLab/Variant.ps1" ($key -replace '^Copy_','')}
            if($branch){return & "$branchLab/Variant.ps1" ($key -replace '^Copy_','')}
            if($dispatch){return & "$rangeLab/Variant.ps1" ($key -replace '^Copy_','')}
            if($foot){return & "$study/Variant.ps1" ($key -replace '^Copy_','')}
            if($spill){return & "$PSScriptRoot/../Spill/Variant.ps1" ($key -replace '^Copy_','')}
            return & "$PSScriptRoot/Variant.ps1" ($key -replace '^Copy_','')
        }
    }
}
Copy-Item "$PSScriptRoot/Matched.cs.txt" "$dir/Matched.g.cs"
if($dispatch -and $env:RAII_DUEL -eq '1'){
    $source=Get-Content "$dir/Matched.g.cs" -Raw
    $rotate=Get-Content "$rangeLab/Rotate.cs.txt" -Raw
    (Swap $source 'static void Hot(' ($rotate+$lf+'    static void HotOnce('))|Set-Content "$dir/Matched.g.cs"
}
if($env:RAII_FIRST_SINGLE){
    $ids=@('Package')
    Write-Body Package (Get-HotTracker $env:RAII_FIRST_SINGLE)
    Write-Dispatch -Single
}else{
    if(!$env:RAII_FIRST_SCREEN){
        Copy-Item "$PSScriptRoot/Partial.cs.txt" "$dir/Partial.g.cs"
        $matched=Get-Content "$dir/Matched.g.cs" -Raw
        (Swap $matched 'using var file =' 'PartialCache(dir, subjects); using var file =')|Set-Content "$dir/Matched.g.cs"
    }
    foreach($key in $ids){Write-Body $key (Get-HotTracker $key)}
    Write-Body Development (Read-Body '../../Recovery/Variants/Development.cs.txt')
    Write-Dispatch
}
