# One real base implementation per isolated image. The shared JIT screen
# substitutes per-policy direct reads at known sealed call sites only.
param([string]$Id)
$src=(Get-Content "$PSScriptRoot/Async.cs.txt" -Raw).ReplaceLineEndings("$lf")
$reads=@{
    B1='return Volatile.Read(ref _exitTask) is { IsCompletedSuccessfully: true, };'
    B2='var task = Volatile.Read(ref _exitTask); return task != null && task.IsCompletedSuccessfully;'
    B3='var task = Volatile.Read(ref _exitTask); if (task is null) return false; return task.IsCompletedSuccessfully;'
}
$id=$Id -replace '^Copy_',''
if($id -in 'Package','Audit','Race' -or (!$id -and !$env:RAII_FIRST_SCREEN)){
    $src=(Get-Content "$PSScriptRoot/../../../src/TedToolkit.Raii/AsyncRaiiGuard.cs" -Raw).ReplaceLineEndings("$lf")
}elseif($id){
    if($id -match '^Mix(9[3-9]|10[0-2]|104)$' -or $id -in 'LocalBool','Restart','ArrayExit'){$id='B1'}
    if($id -in 'B1','B2','B3','B7'){
        $read=if($id -eq 'B7'){$reads.B1}else{$reads[$id]}
        $src=Swap $src 'return State == RaiiGuardState.Disposed;' $read
        if($id -eq 'B7'){$src=$src.Replace("public bool IsDisposed`n    {`n        [MethodImpl(MethodImplOptions.AggressiveInlining)]","public bool IsDisposed`n    {`n        [MethodImpl(MethodImplOptions.NoInlining)]")}
    }
}
if((!$id -and $env:RAII_FIRST_SCREEN) -or $id -in 'B4','C5','Mix103','LocalRead','DirectRead','QuickResume'){
    $field='    private Task? _exitTask;'
    $helpers=foreach($n in 'B1','B2','B3','B7'){
        if($id -and $n -ne 'B1'){continue}
        $opt=if($n -eq 'B7'){'NoInlining'}else{'AggressiveInlining'}
        $key=if($n -eq 'B7'){'B1'}else{$n}
        "    [MethodImpl(MethodImplOptions.$opt)] internal bool Read$n() { $($reads[$key]) }"
    }
    $src=Swap $src $field ($field+$lf+($helpers -join $lf))
}
[IO.File]::WriteAllText("$dir/Guard.g.cs","#nullable enable$lf"+$src)
