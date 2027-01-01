# Earlier screens use identical OptimizedRange source. RangeDispatch varies it too.
param([Parameter(Mandatory)][string]$Root,[string]$Results="$PSScriptRoot/Results",[long]$Affinity=0x154500)
$ErrorActionPreference='Stop'
$first="$PSScriptRoot/../FirstItem"
$out=(New-Item -Type Directory -Force "$Root/Jit").FullName
$env:RAII_HOT='1'
$env:RAII_FIRST_SINGLE=$null
$env:RAII_FIRST_SCREEN='1'
$proc=[Diagnostics.Process]::GetCurrentProcess()
$old=$proc.ProcessorAffinity
try{
    $proc.ProcessorAffinity=[intptr]$Affinity
    & "$PSScriptRoot/../Admission/Observe.ps1" $out config
    dotnet build "$first/Native" -c Release --source $out -p:NuGetAudit=false -m:1 -o "$out/host" *> "$out/build.log"
    if($LASTEXITCODE){Get-Content "$out/build.log" -Tail 12;throw 'JIT build'}
    $ids=@('Before','L2','G5','Legacy','Package')+@(& "$PSScriptRoot/Policies.ps1")+@('Slice','LocalHead','LocalSlice')
    $steps='check,hot'
    if($env:RAII_SPILL -eq '1'){
        $ids=@('Before','M4','L2','G5','Legacy','Package')+@(& "$PSScriptRoot/../Spill/Policies.ps1")
        $steps='check,hot,sift'
        if($env:RAII_FOOTPRINT -eq '1'){
            $ids=@('Before','SplitLocal','M4','L2','G5','Legacy','Package')+@(& "$PSScriptRoot/../Footprint/Policies.ps1")
            if($env:RAII_RANGE -eq '1'){
                $ids=@('Before','Mix48','SplitLocal','M4','L2','G5','Legacy','Package')+@(& "$PSScriptRoot/../RangeDispatch/Policies.ps1")
            }
        }
    }
    $env:DOTNET_TieredCompilation='1'
    $env:DOTNET_TC_CallCountingDelayMs='0'
    foreach($mode in 'server-off','workstation-on','workstation-off','server-on'){
        $gc,$pgo=$mode.Split('-')
        $env:DOTNET_TieredPGO=[int]($pgo -eq 'on')
        $dir=(New-Item -Type Directory -Force "$out/$mode").FullName
        dotnet exec --runtimeconfig "$out/net11.0/$gc/$pgo/blend/mode.json" "$out/host/Native.dll" $dir $gc $pgo $steps ($ids -join ',') *> "$dir/run.log"
        if($LASTEXITCODE){Get-Content "$dir/run.log" -Tail 16;throw $mode}
        Write-Host "$(Get-Date -Format T) $mode"
    }
    $summary=foreach($mode in 'server-off','workstation-on','workstation-off','server-on'){
        $groups=@(Import-Csv "$out/$mode/hot.csv"|Group-Object shape,api,id)
        if($groups.Count -ne $ids.Count*33){throw $mode}
        foreach($g in $groups){
            if($g.Count -ne 12){throw $g.Name}
            $x=$g.Group[0]
            $a=[double[]]$g.Group.ns
            [array]::Sort($a)
            $bytes=[double[]]$g.Group.bytes
            [array]::Sort($bytes)
            "$mode,$($x.id),$($x.api),$($x.shape),$([Math]::Round(($a[5]+$a[6])/2,4)),$(($bytes[5]+$bytes[6])/2)"
        }
    }
    @('mode,id,api,shape,ns,bytes')+$summary|Set-Content "$Results/Jit.csv"
    if($env:RAII_SPILL -eq '1'){
        foreach($file in 'team','spill'){
            $data=foreach($mode in 'server-off','workstation-on','workstation-off','server-on'){
                $rows=Get-Content "$out/$mode/$file.csv"
                $n=if($file -eq 'team'){3}else{13}
                if($rows.Count -ne 1+8*$ids.Count*$n){throw $mode}
                $rows|Select-Object -Skip 1|ForEach-Object {"$mode,$_"}
            }
            @("mode,$($rows[0])")+$data|Set-Content "$Results/Jit-$file.csv"
        }
    }
}finally{
    $proc.ProcessorAffinity=$old
    $env:RAII_FIRST_SCREEN=$null
}
