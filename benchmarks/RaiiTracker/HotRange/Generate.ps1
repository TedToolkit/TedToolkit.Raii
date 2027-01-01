# Called by FirstItem/Native/Generate.ps1 with the shared tracker and dispatch templates.
$l2=& "$PSScriptRoot/../SlotReuse/L2.ps1"
$g5=& "$PSScriptRoot/../Registers/G5.ps1"
$loop=Segment $l2 '    private bool GenericRange(' '    [MethodImpl(MethodImplOptions.NoInlining)]'
$frozen=(Get-Content "$PSScriptRoot/M4.cs.txt" -Raw).TrimEnd()
$m4=(Swap $l2 $loop ($frozen+$lf+$lf)).Replace('const int PRIMARY_CAPACITY = 32;', 'const int PRIMARY_CAPACITY = INITIAL_COMPACTION_THRESHOLD;')
$production=(Get-Content "$PSScriptRoot/../../../src/TedToolkit.Raii/RaiiTracker.cs" -Raw).ReplaceLineEndings("$lf")
$ids=@('Before','L2','G5','Legacy','Package')
if($env:RAII_FIRST_SCREEN){$ids+=@(& "$PSScriptRoot/Policies.ps1")+@('Slice','LocalHead','LocalSlice')}
function Get-HotTracker([string]$key){
    switch($key -replace '^Copy_',''){
        Before {return $m4}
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
                $body=Swap $body $range (Swap $range $test ("_afterMiss?.Invoke();"+$lf+'                            '+$test))
            }
            $probe=(Get-Content "$PSScriptRoot/../SlotReuse/$key.cs.txt" -Raw).Replace('EXPECT_OVERWRITE','false')
            return Swap $body '    private bool GenericRange(' ($probe+$lf+'    private bool GenericRange(')
        }
        default {return & "$PSScriptRoot/Variant.ps1" ($key -replace '^Copy_','')}
    }
}
Copy-Item "$PSScriptRoot/Matched.cs.txt" "$dir/Matched.g.cs"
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
