# Repeat the shipping JIT comparison in fresh hosts. Train once with the same shapes.
param([Parameter(Mandatory)][string]$Final,[string]$Results="$PSScriptRoot/Results",
    [long]$Affinity=0xAA1055,[long]$ThreadMask=0x10,
    [ValidateSet('Pair','Recheck')][string]$RunName='Pair',
    [ValidateRange(2,64)][int]$Blocks=6)
$ErrorActionPreference='Stop'
if($Blocks%2){throw 'Use an even number of paired launches'}
$triple=$env:RAII_RANGE -eq '1'
if($triple -and $Blocks%6){throw 'Use complete rotations of the three shipping hosts'}
$root=(Resolve-Path $Final).Path
$proc=[Diagnostics.Process]::GetCurrentProcess()
$old=$proc.ProcessorAffinity
$env:DOTNET_TC_CallCountingDelayMs='0'
$env:DOTNET_TieredCompilation='1'
function Get-MedianSample([double[]]$Values){
    [array]::Sort($Values)
    ($Values[($Values.Length-1) -shr 1]+$Values[$Values.Length -shr 1])/2
}
try{
    $proc.ProcessorAffinity=[intptr]$Affinity
    $samples=foreach($block in 0..($Blocks-1)){
        $modes=@('server-on','workstation-off','workstation-on','server-off')
        if($block%2){[array]::Reverse($modes)}
        foreach($mode in $modes){
            $gc,$pgo=$mode.Split('-')
            $env:DOTNET_TieredPGO=[int]($pgo -eq 'on')
            $order=@('Before','Package')
            if($block%4 -in 1,2){[array]::Reverse($order)}
            if($triple){
                $order=@('Before','Mix48','Package')
                $shift=[int][Math]::Floor(($block%6)/2)
                $order=@(0..2|ForEach-Object {$order[($_+$shift)%3]})
                if($block%2){[array]::Reverse($order)}
            }
            foreach($id in $order){
                $dir=(New-Item -ItemType Directory "$root/$RunName/$mode/$block/$id").FullName
                $psi=[Diagnostics.ProcessStartInfo]::new('dotnet')
                $psi.UseShellExecute=$false
                $psi.CreateNoWindow=$true
                $psi.RedirectStandardOutput=$true
                foreach($a in 'exec','--runtimeconfig',"$root/net11.0/$gc/$pgo/blend/mode.json","$root/host/Native.dll",$dir,$gc,$pgo,'hot,study,matched,study',$id){$psi.ArgumentList.Add($a)}
                $child=[Diagnostics.Process]::Start($psi)
                try{
                    $thread=$child.Threads|Sort-Object StartTime|Select-Object -First 1
                    $thread.ProcessorAffinity=[intptr]$ThreadMask
                    $log=$child.StandardOutput.ReadToEnd()
                    $child.WaitForExit()
                    if($child.ExitCode -or $log -notmatch "$gc $pgo"){throw $log}
                    $log|Set-Content "$dir/run.log"
                }finally{$child.Dispose()}
                foreach($file in 'hot','team','spill'){
                    $field=if($file -eq 'hot'){'api'}else{'group'}
                    $n=if($file -eq 'hot'){24}else{16}
                    foreach($g in (Import-Csv "$dir/$file.csv"|Group-Object $field,shape)){
                        $row=$g.Group[0]
                        if($row.id -ne $id -or $g.Count -ne $n){throw $dir}
                        $test=$row.$field
                        if($file -eq 'hot'){
                            $test=if($row.shape -eq 'Plain'){'plain'}elseif($row.shape -like 'First*'){'first'}elseif($row.shape -eq 'P16x32'){'poly'}else{'other'}
                        }
                        $first=if($triple){$order -join '/'}else{$order[0]}
                        "$mode,$block,$first,$id,$test,$($row.$field),$($row.shape),$(Get-MedianSample $g.Group.ns)"
                    }
                }
            }
        }
        Write-Host "$(Get-Date -Format T) JIT pair $block"
    }
}finally{$proc.ProcessorAffinity=$old}
if($samples.Count -ne 4*$Blocks*$order.Length*49){throw 'JIT pair count'}
@('mode,block,first,id,test,api,shape,ns')+$samples|Set-Content "$Results/JitBlocks.csv"
$controls=if($triple){'Before','Mix48'}else{'Before'}
foreach($control in $controls){
$summary=foreach($g in (Import-Csv "$Results/JitBlocks.csv"|Group-Object mode,test)){
    $ratios=foreach($pair in ($g.Group|Group-Object block)){
        $logs=foreach($id in $control,'Package'){
            ($pair.Group|Where-Object id -eq $id|ForEach-Object {[Math]::Log([double]$_.ns)}|Measure-Object -Average).Average
        }
        [Math]::Round(100*([Math]::Exp($logs[1]-$logs[0])-1),2)
    }
    "$($g.Name.Replace(', ',',')),$(Get-MedianSample $ratios),$($ratios -join ',')"
}
$columns=(0..($Blocks-1)|ForEach-Object {"b$_"}) -join ','
$suffix=if($control -eq 'Before'){''}else{$control}
@("mode,test,medianPct,$columns")+$summary|Set-Content "$Results/JitPaired$suffix.csv"
}
