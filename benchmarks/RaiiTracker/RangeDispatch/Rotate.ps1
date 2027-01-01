param([string]$Root,[string]$Results,[long]$Affinity=0x154500,[long]$ThreadMask=0x100,
    [string]$Analysis="$Root/dispatch/Analysis.dll")
$ErrorActionPreference='Stop'
$env:RAII_FIRST_SCREEN=$env:RAII_DUEL='1'
$proc=[Diagnostics.Process]::GetCurrentProcess()
$old=$proc.ProcessorAffinity
try{
    $proc.ProcessorAffinity=[intptr]$Affinity
    $path=(New-Item -ItemType Directory -Force "$Root/Rotate").FullName
    $first="$PSScriptRoot/../FirstItem"
    & "$PSScriptRoot/../Admission/Observe.ps1" $path config
    dotnet build "$first/Native" -c Release --source $path -p:NuGetAudit=false -m:1 -p:UseArtifactsOutput=true "-p:ArtifactsPath=$path/objects" -o "$path/host" *> "$path/build.log"
    if($LASTEXITCODE){Get-Content "$path/build.log" -Tail 8;throw 'Rotation build'}
    $env:DOTNET_TC_CallCountingDelayMs='0'
    $env:DOTNET_TieredCompilation='1'
    $ids=@('Before','Mix48','SplitLocal','Package')+@(& "$PSScriptRoot/Policies.ps1")
    $rows=foreach($mode in 'server-on','server-off','workstation-off','workstation-on'){
        $gc,$pgo=$mode.Split('-')
        $env:DOTNET_TieredPGO=[int]($pgo -eq 'on')
        $dir=(New-Item -Type Directory "$path/$mode").FullName
        $psi=[Diagnostics.ProcessStartInfo]::new('dotnet')
        $psi.UseShellExecute=$false
        $psi.CreateNoWindow=$true
        $psi.RedirectStandardOutput=$true
        foreach($a in 'exec','--runtimeconfig',"$path/net11.0/$gc/$pgo/blend/mode.json","$path/host/Native.dll",$dir,$gc,$pgo,'matched',($ids -join ',')){$psi.ArgumentList.Add($a)}
        $child=[Diagnostics.Process]::Start($psi)
        try{
            $thread=$child.Threads|Sort-Object StartTime|Select-Object -First 1
            $thread.ProcessorAffinity=[intptr]$ThreadMask
            $log=$child.StandardOutput.ReadToEnd()
            $child.WaitForExit()
            if($child.ExitCode -or $log -notmatch "$gc $pgo"){throw $log}
        }finally{$child.Dispose()}
        $seen=@{}
        foreach($i in 0..($ids.Count-1)){
            $cells=@{}
            $order=[Collections.Generic.List[string]]::new()
            foreach($line in [IO.File]::ReadLines("$dir/$i/hot.csv")){
                if($line.StartsWith('shape,')){continue}
                $shape,$api,$id,$round,$ns,$bytes=$line.Split(',')
                if($id -notin $ids -or [double]$bytes -ne 0){throw $dir}
                if(!$order.Contains($id)){$order.Add($id)}
                $cells["$id,$api,$shape"]+=@([double]$ns)
            }
            if($cells.Count -ne 33*$ids.Count){throw $dir}
            foreach($id in $ids){$seen.Add("$id/$($order.IndexOf($id))",$true)}
            foreach($key in ($cells.Keys|Sort-Object)){
                $x=$cells[$key]
                if($x.Count -ne 24){throw $dir}
                [array]::Sort($x)
                "$i,$mode,$($order.IndexOf($key.Split(',')[0])),$key,$(($x[11]+$x[12])/2)"
            }
        }
        Write-Host "$(Get-Date -Format T) $mode rotated"
    }
    @('block,mode,position,id,api,shape,ns')+$rows|Set-Content "$Results/Rotated.csv"
    dotnet $Analysis $Root Dispatch $Results Rotated
    if($LASTEXITCODE){throw 'Rotation summary'}
}finally{
    $proc.ProcessorAffinity=$old
    $env:RAII_FIRST_SCREEN=$env:RAII_DUEL=$null
}
