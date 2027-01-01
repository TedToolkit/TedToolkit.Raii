#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory,
      [string[]]$Framework=@('net11.0','net10.0','net9.0','net8.0'),
      [string[]]$Profile=@('on','off','native'),[int]$Width=6,[int]$Runs=3,[string[]]$Cases,[switch]$Resume,
      [string]$ProjectRoot=$PSScriptRoot)
$ErrorActionPreference='Stop'
. "$ProjectRoot/Policies.ps1"
if(!$Cases){$Cases=@($policies|Where-Object {$_ -ne 'C'})}
$out=(Resolve-Path $OutputDirectory).Path
$hostExe=(Get-Command dotnet).Source
foreach($tfm in $Framework){
foreach($mode in $Profile){
foreach($gc in 'workstation','server'){
    $base=if($mode -eq 'native'){"$out/$tfm/$gc/native"}else{"$out/$tfm/$gc/$mode/blend"}
    $jobs=[Collections.Generic.Queue[object]]::new()
    function Complete-Sample {
        $task=$jobs.Dequeue()
        $p=$task.process
        if(!$p.WaitForExit(30000)){
            # This runner owns only its own measurement children.
            $p.Kill()
            $p.WaitForExit()
            if($task.retry){throw "Resident $($task.dir) timed out twice"}
            Add-Content "$out/slow-launches.log" "$($task.dir) timed out, retrying once."
            $task.retry=$true
            $task.process=[Diagnostics.Process]::Start($task.start)
            $jobs.Enqueue($task)
            $p.Dispose()
            return
        }
        if($p.ExitCode){throw "Resident $($task.dir) failed"}
        $p.Dispose()
        if(!(Test-Path "$($task.dir)/resident.csv")){throw "Missing sample"}
    }
    Write-Host "$(Get-Date -Format T) Working set $tfm $mode $gc"
    foreach($round in 1..$Runs){
        for($i=0;$i -lt $Cases.Count;$i++){
            $id=$Cases[($i+13*$round)%$Cases.Count]
            $dir=(New-Item -ItemType Directory -Force "$base/rss/$round-$id").FullName
            if($Resume -and (Test-Path "$dir/resident.csv")){continue}
            $psi=[Diagnostics.ProcessStartInfo]::new()
            $psi.UseShellExecute=$false
            $psi.CreateNoWindow=$true
            $psi.RedirectStandardOutput=$true
            $psi.Environment['RAII_POLICY']=$id
            if($mode -eq 'native'){
                $psi.FileName="$base/Native.exe"
            }else{
                $psi.FileName=$hostExe
                $psi.Environment['DOTNET_TieredCompilation']='1'
                $psi.Environment['DOTNET_TieredPGO']=if($mode -eq 'on'){'1'}else{'0'}
                $psi.Environment['DOTNET_TC_CallCountingDelayMs']='0'
                foreach($arg in 'exec','--runtimeconfig',"$base/mode.json","$out/bin/$tfm/Fallback.dll"){$psi.ArgumentList.Add($arg)}
            }
            foreach($arg in 'Resident',$gc,$mode,$dir){$psi.ArgumentList.Add($arg)}
            $jobs.Enqueue(@{dir=$dir;process=[Diagnostics.Process]::Start($psi);start=$psi;retry=$false})
            if($jobs.Count -ge $Width){Complete-Sample}
        }
    }
    while($jobs.Count){Complete-Sample}
    $rows=foreach($file in Get-ChildItem "$base/rss/*/resident.csv"){
        $envLine=Get-Content "$($file.Directory)/Resident.env"
        if($envLine -notmatch "X64 $gc heaps=\d+ $mode "){throw $file.FullName}
        $round,$name=$file.Directory.Name.Split('-')
        $sample=Get-Content $file.FullName
        if(!$sample.StartsWith("$name,")){throw $file.FullName}
        "$round,$sample"
    }
    @('round,policy,before,warm,after,privateBytes,managed')+$rows|Set-Content "$base/Resident.csv"
}
}
}
