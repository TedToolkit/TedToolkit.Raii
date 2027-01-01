#requires -Version 7.2
param([Parameter(Mandatory)][string]$Root,[string]$Results="$PSScriptRoot/Results")
# Independent follow-up for the E-core Server PGO-on first-item result.
# Keep the host, APIs and collector fixed. Change the order and warmup:
# rotate every subject and mirror each process, measuring matched cases only.
$ErrorActionPreference='Stop'
$lab=(Resolve-Path $Root).Path
$ids=@('Before','Mix52','Mix48','SplitLocal','M4','L2','G5','Legacy','Package','Tail')
if($env:RAII_SUFFIX -eq '1'){$ids+='C6Base'}
function Get-Median([double[]]$Data){
    [array]::Sort($Data)
    ($Data[($Data.Length-1) -shr 1]+$Data[$Data.Length -shr 1])/2
}
$env:DOTNET_TieredCompilation=$env:DOTNET_TieredPGO='1'
$env:DOTNET_TC_CallCountingDelayMs='0'
$parent=[Diagnostics.Process]::GetCurrentProcess()
$old=$parent.ProcessorAffinity
try{
    $parent.ProcessorAffinity=[intptr]0xF00000
    $data=foreach($block in 0..($ids.Count-1)){
        $order=@(0..($ids.Count-1)|ForEach-Object {$ids[($_+$block)%$ids.Count]})
        foreach($reverse in 0,1){
            if($reverse){[array]::Reverse($order)}
            $dir=(New-Item -Type Directory "$lab/First/$block-$reverse").FullName
            $start=[Diagnostics.ProcessStartInfo]::new('dotnet')
            $start.UseShellExecute=$false
            $start.CreateNoWindow=$true
            $start.RedirectStandardOutput=$true
            foreach($arg in 'exec','--runtimeconfig',"$lab/net11.0/server/on/blend/mode.json","$lab/host/Native.dll",$dir,'server','on','matched',($order -join ',')){
                $start.ArgumentList.Add($arg)
            }
            $child=[Diagnostics.Process]::Start($start)
            try{
                ($child.Threads|Sort-Object StartTime|Select-Object -First 1).ProcessorAffinity=[intptr]0x100000
                $log=$child.StandardOutput.ReadToEnd()
                $child.WaitForExit()
                $log|Set-Content "$dir/run.log"
                if($child.ExitCode -or $log -notmatch 'server on'){throw $log}
            }finally{$child.Dispose()}
            $cells=Import-Csv "$dir/hot.csv"|Where-Object {$_.shape -in 'FirstSync','FirstAsync' -and $_.id -in 'Before','Package'}
            foreach($group in ($cells|Group-Object shape,api)){
                $a=@($group.Group|Where-Object id -eq Before)
                $b=@($group.Group|Where-Object id -eq Package)
                if($a.Count -ne 24 -or $b.Count -ne 24){throw $dir}
                $first=Get-Median $a.ns
                $second=Get-Median $b.ns
                [pscustomobject]@{block=$block;reverse=$reverse;shape=$a[0].shape;api=$a[0].api
                    parentPos=$order.IndexOf('Before');packagePos=$order.IndexOf('Package')
                    parentNs=$first;packageNs=$second;ratio=$second/$first}
            }
        }
    }
}finally{$parent.ProcessorAffinity=$old}
if($data.Count -ne 12*$ids.Count){throw 'Missing first-item observations'}
$data|Export-Csv "$Results/FirstPairs.csv" -UseQuotes AsNeeded
$summary=foreach($group in ($data|Group-Object shape,api)){
    $ratios=foreach($pair in ($group.Group|Group-Object block)){
        [math]::Sqrt($pair.Group[0].ratio*$pair.Group[1].ratio)
    }
    [pscustomobject]@{shape=$group.Group[0].shape;api=$group.Group[0].api
        deltaPct=[math]::Round(100*((Get-Median $ratios)-1),3)
        wins=@($ratios|Where-Object {$_ -lt 1}).Count;blocks=$ratios.Count}
}
$summary|Export-Csv "$Results/First.csv" -UseQuotes AsNeeded
