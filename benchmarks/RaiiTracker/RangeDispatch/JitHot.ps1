# Each JIT process selects exactly one tracker. Train once and then collect 24 rounds.
param([string]$Root,[string]$Results,[string[]]$Ids,[int]$Blocks=4,
    [long]$Affinity=0xAA1055,[long]$ThreadMask=0x10,[string]$Run='Hot')
$ErrorActionPreference='Stop'
if(!$Ids){$Ids=@('Before','Mix48','SplitLocal','M4','L2','G5','Legacy','Package')+@(& "$PSScriptRoot/Policies.ps1")}
if($Blocks%2 -or !$Blocks -or !($ThreadMask -band $Affinity) -or ($ThreadMask -band ($ThreadMask-1))){throw 'Check blocks and affinity'}
$rootPath=(Resolve-Path $Root).Path
$proc=[Diagnostics.Process]::GetCurrentProcess()
$old=$proc.ProcessorAffinity
$env:DOTNET_TC_CallCountingDelayMs='0'
$env:DOTNET_TieredCompilation='1'
try{
    $proc.ProcessorAffinity=[intptr]$Affinity
    $rows=foreach($block in 0..($Blocks-1)){
        $order=@($Ids)
        $modes=@('server-off','workstation-on','workstation-off','server-on')
        if($block%2){[Array]::Reverse($order);[Array]::Reverse($modes)}
        $rotate=[int][Math]::Floor($block/2)*([int][Math]::Ceiling($Ids.Length/3))
        foreach($mode in $modes){
            $gc,$pgo=$mode.Split('-')
            $env:DOTNET_TieredPGO=[int]($pgo -eq 'on')
            for($j=0;$j -lt $order.Length;$j++){
                $id=$order[($j+$(if($block%2){-$rotate}else{$rotate}))%$order.Length]
                $dir=(New-Item -Type Directory "$rootPath/$Run/$block/$mode/$id").FullName
                $psi=[Diagnostics.ProcessStartInfo]::new('dotnet')
                $psi.UseShellExecute=$false
                $psi.CreateNoWindow=$true
                $psi.RedirectStandardOutput=$true
                foreach($a in 'exec','--runtimeconfig',"$rootPath/net11.0/$gc/$pgo/blend/mode.json","$rootPath/host/Native.dll",$dir,$gc,$pgo,'hot,matched',$id){$psi.ArgumentList.Add($a)}
                $child=[Diagnostics.Process]::Start($psi)
                try{
                    $thread=$child.Threads|Sort-Object StartTime|Select-Object -First 1
                    $thread.ProcessorAffinity=[intptr]$ThreadMask
                    $log=$child.StandardOutput.ReadToEnd()
                    $child.WaitForExit()
                    if($child.ExitCode -or $log -notmatch "$gc $pgo"){throw "$id $log"}
                }finally{$child.Dispose()}
                $cells=@{}
                foreach($line in [IO.File]::ReadLines("$dir/hot.csv")|Select-Object -Skip 1){
                    $shape,$api,$name,$round,$ns,$bytes=$line.Split(',')
                    if($name -ne $id -or [double]$ns -le 0 -or [double]$bytes -ne 0){throw $dir}
                    $cells["$api,$shape"]+=@([double]$ns)
                }
                if($cells.Count -ne 33){throw $dir}
                foreach($key in ($cells.Keys|Sort-Object)){
                    $x=$cells[$key]
                    if($x.Count -ne 24){throw $dir}
                    [Array]::Sort($x)
                    "$block,$mode,$j,$id,$key,$(($x[11]+$x[12])/2)"
                }
            }
            Write-Host "$(Get-Date -Format T) $Run $block $mode"
        }
    }
    @('block,mode,position,id,api,shape,ns')+$rows|Set-Content "$Results/$Run.csv"
}finally{$proc.ProcessorAffinity=$old}
