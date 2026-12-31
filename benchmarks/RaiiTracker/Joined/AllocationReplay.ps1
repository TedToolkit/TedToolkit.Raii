#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory,[switch]$AnalyzeOnly)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $OutputDirectory).Path
$bin="$out/net11.0/server/native"
if(!$AnalyzeOnly -and (Get-FileHash "$bin/Native.exe").Hash -ne (Get-Content "$bin/native.hash")){throw 'Native image mismatch'}
$results=foreach($train in 'Plain','State','Blend'){
    foreach($reverse in 0,1){
        foreach($trial in 1..4){
            $dir="$out/alloc-replay/$train/$reverse/$trial"
            if(!$AnalyzeOnly){
                $null=New-Item -Type Directory -Force $dir
                $p=[Diagnostics.ProcessStartInfo]::new()
                $p.FileName="$bin/Native.exe"
                $p.UseShellExecute=$false
                $p.CreateNoWindow=$true
                $p.Environment['RAII_CPU']='4'
                $p.Environment['RAII_TRAIN']=$train
                $p.Environment['RAII_REVERSE']=$reverse.ToString()
                foreach($arg in 'Shift','server','native',$dir){$p.ArgumentList.Add($arg)}
                $process=[Diagnostics.Process]::Start($p)
                $process.WaitForExit()
                if($process.ExitCode){throw $dir}
                $process.Dispose()
            }
            if((Get-Content "$dir/Shift.env" -Raw) -ne (Get-Content "$bin/Pairs.env" -Raw)){throw $dir}
            $all=Import-Csv "$dir/Shift.csv"
            if($all.Count -ne 910){throw $dir}
            $position=0
            foreach($row in $all){
                if($row.train -ne $train){throw $dir}
                if([int]$row.bytes -gt 0){
                    [pscustomobject]@{train=$train;reverse=$reverse;trial=$trial;position=$position
                        input=$row.input;policy=$row.policy;round=$row.round;bytes=$row.bytes}
                }
                $position++
            }
        }
    }
}
$results|Export-Csv "$out/AllocationReplay.csv"
$results|Where-Object {[long]$_.bytes -gt 100000}|Group-Object reverse,input,policy,round|Select-Object Name,Count
