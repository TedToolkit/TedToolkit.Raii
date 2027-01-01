#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory,
    [ValidateSet('Check','Pairs','Shift')][string]$Stage='Shift',
    [string[]]$Framework=@('net11.0','net10.0','net9.0','net8.0'),
    [string[]]$Modes=@('on','off','native'),
    [string[]]$Trains=@('Plain','State','From','Custom','Equal','Poly','Blend'),
    [int[]]$CPU=@(4),[switch]$Reverse,[switch]$Resume)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $OutputDirectory).Path
$reverseValue=[int]$Reverse.IsPresent
$jobs=foreach($tfm in $Framework){
    $bin="$out/bin/$tfm"
    if(Compare-Object (Get-FileHash "$bin/Fallback.dll","$bin/Variants.dll").Hash (Get-Content "$out/$tfm.hash")){throw $tfm}
    foreach($gc in 'workstation','server'){
        foreach($mode in $Modes){
            $base=if($mode -eq 'native'){"$out/$tfm/$gc/native"}else{"$out/$tfm/$gc/$mode/blend"}
            if($mode -eq 'native'){
                if((Get-FileHash "$base/Native.exe").Hash -ne (Get-Content "$base/native.hash")){throw $base}
            }elseif(!(Test-Path "$base/mode.json")){throw "Run Check first $base"}
            foreach($train in $(if($Stage -eq 'Shift'){$Trains}else{'blend'})){
                $dir=if($Stage -eq 'Shift'){"$out/shift$reverseValue/$tfm/$gc/$mode/$train"}else{$base}
                $dir=(New-Item -ItemType Directory -Force $dir).FullName
                if($Resume -and (Test-Path "$dir/$Stage.ok")){continue}
                [pscustomobject]@{Mode=$mode;GC=$gc;Train=$train;Dir=$dir;Base=$base;Bin=$bin}
            }
        }
    }
}
$jobs=@($jobs)
# Each lane has a fixed, distinct logical CPU for the timed thread.
0..($CPU.Length-1)|ForEach-Object -Parallel {
    $lane=$_
    $stage=$using:Stage
    $tasks=$using:jobs
    $cores=$using:CPU
    $ErrorActionPreference='Stop'
    for($i=$lane;$i -lt $tasks.Length;$i+=$cores.Length){
        $item=$tasks[$i]
        $dir=$item.Dir
        $psi=[Diagnostics.ProcessStartInfo]::new()
        $psi.UseShellExecute=$false
        $psi.CreateNoWindow=$true
        $psi.RedirectStandardOutput=$true
        $psi.RedirectStandardError=$true
        $psi.Environment['RAII_TRAIN']=$item.Train
        $psi.Environment['RAII_CPU']=$cores[$lane].ToString()
        $psi.Environment['RAII_REVERSE']=$using:reverseValue
        if($item.Mode -eq 'native'){$psi.FileName="$($item.Base)/Native.exe"}
        else{
            $psi.FileName=(Get-Command dotnet).Source
            $psi.Environment['DOTNET_TieredCompilation']='1'
            $psi.Environment['DOTNET_TC_CallCountingDelayMs']='0'
            $psi.Environment['DOTNET_TieredPGO']=[int]($item.Mode -eq 'on')
            foreach($v in 'exec','--runtimeconfig',"$($item.Base)/mode.json","$($item.Bin)/Fallback.dll"){$psi.ArgumentList.Add($v)}
        }
        foreach($v in $stage,$item.GC,$item.Mode,$dir){$psi.ArgumentList.Add($v)}
        $process=[Diagnostics.Process]::Start($psi)
        $stdout=$process.StandardOutput.ReadToEndAsync()
        $stderr=$process.StandardError.ReadToEndAsync()
        $process.WaitForExit()
        ($stdout.Result+$stderr.Result).TrimEnd()|Set-Content "$dir/$stage.log"
        if($process.ExitCode){Get-Content "$dir/$stage.log" -Tail 6;throw $dir}
        $process.Dispose()
        Get-Date -Format o|Set-Content "$dir/$stage.ok"
        Write-Host "$(Get-Date -Format T) $stage $dir"
    }
} -ThrottleLimit $CPU.Length
