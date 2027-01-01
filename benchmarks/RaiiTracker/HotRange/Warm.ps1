# Ensure both policies are first in their own host after the same training sequence.
param([string]$Final,[string]$Results="$PSScriptRoot/Results",[long]$Affinity=0x154500)
$ErrorActionPreference='Stop'
$root=(Resolve-Path $Final).Path
$env:DOTNET_TieredCompilation='1'
$env:DOTNET_TC_CallCountingDelayMs='0'
$proc=[Diagnostics.Process]::GetCurrentProcess()
$old=$proc.ProcessorAffinity
try{
    $proc.ProcessorAffinity=[intptr]$Affinity
    $all=foreach($i in 0..3){
        foreach($mode in 'server-off','workstation-off','server-on','workstation-on','server-native','workstation-native'){
            $gc,$pgo=$mode.Split('-')
            $base="$root/net11.0/$gc/$pgo"
            $env:DOTNET_TieredPGO=[int]($pgo -eq 'on')
            $order=@('Before','Package')
            if($i%2){[array]::Reverse($order)}
            foreach($id in $order){
                $dir=(New-Item -ItemType Directory -Force "$root/warm/$i/$mode/$id").FullName
                if($pgo -eq 'native'){
                    & "$base/Native.exe" $dir $gc $pgo trace,matched $id *> "$dir/run.log"
                }else{
                    dotnet exec --runtimeconfig "$base/blend/mode.json" "$root/host/Native.dll" $dir $gc $pgo trace,matched $id *> "$dir/run.log"
                }
                if($LASTEXITCODE){throw "$mode $id"}
                foreach($test in 'hot','partial'){
                    $groups=@(Import-Csv "$dir/$test.csv"|Group-Object api,shape)
                    $n=if($test -eq 'hot'){33}else{3}
                    if($groups.Count -ne $n){throw $dir}
                    foreach($g in $groups){
                        if($g.Count -ne 24){throw $g.Name}
                        $x=$g.Group[0]
                        $v=[double[]]$g.Group.ns
                        [array]::Sort($v)
                        $shape=if($test -eq 'hot'){$x.shape}else{'Partial8'}
                        "$i,$mode,$id,$($x.api),$shape,$(($v[11]+$v[12])/2)"
                    }
                }
            }
        }
        Write-Host "$(Get-Date -Format T) Warm $i"
    }
    @('block,mode,id,api,shape,ns')+$all|Set-Content "$Results/Warm.csv"
}finally{$proc.ProcessorAffinity=$old}
