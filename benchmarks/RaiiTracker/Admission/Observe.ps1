#requires -Version 7.2
param([string]$Root,[ValidateSet('config','trace','memory')][string]$Stage,[int]$Worker=-1,[switch]$NativeOnly,[string]$Lab=$PSScriptRoot,[int]$Jobs=4)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $Root).Path
. "$Lab/Policies.ps1"
$extra=@()
if(Test-Path "$Lab/TraceShapes.ps1"){ $extra=& "$Lab/TraceShapes.ps1" }
if($Stage -eq 'trace' -and $Worker -lt 0){
    $tasks=foreach($i in 0..($Jobs-1)){
        Start-Process pwsh -WindowStyle Hidden -PassThru -ArgumentList "-NoProfile -File `"$PSCommandPath`" -Root `"$out`" -Stage trace -Worker $i -Lab `"$Lab`" -Jobs $Jobs" -RedirectStandardOutput "$out/trace$i.log" -RedirectStandardError "$out/trace$i.err"
    }
    foreach($task in $tasks){$task.WaitForExit();if($task.ExitCode){throw 'Trace worker'}}
    if(@(Get-ChildItem "$out/solo/*/detail/*/*/counts.csv").Count -ne (6*($policies.Count-1))){throw 'Missing traces'}
    return
}
if($Worker -ge 0){[Diagnostics.Process]::GetCurrentProcess().ProcessorAffinity=[intptr]0xAA00FF}
foreach($gc in 'workstation','server'){
    foreach($mode in 'off','on','native'){
        $folder=(New-Item -Type Directory -Force "$out/net11.0/$gc/$mode/blend").FullName
        if($Stage -eq 'config'){
            $config=@{runtimeOptions=@{tfm='net11.0';framework=@{name='Microsoft.NETCore.App';version='11.0.0'};configProperties=@{
                'System.GC.Server'=($gc -eq 'server');'System.GC.HeapCount'=$(if($gc -eq 'server'){4}else{1})
                'System.GC.DynamicAdaptationMode'=0;'System.Runtime.TieredCompilation'=$true;'System.Runtime.TieredPGO'=($mode -eq 'on')
            }}}
            $config|ConvertTo-Json -Depth 5|Set-Content "$folder/mode.json"
            continue
        }
        foreach($id in $policies|Where-Object {$_ -ne 'C'}){
            $dir="$out/solo/$id/checks/$gc/$mode"
            if($Stage -eq 'trace'){
                if([array]::IndexOf($policies,$id)%$Jobs -ne $Worker){continue}
                $dir="$out/solo/$id/detail/$gc/$mode"
                if(Test-Path "$dir/counts.csv"){continue}
                for($attempt=1;$attempt -le 3;$attempt++){
                    try{
                        & "$PSScriptRoot/../Routing/Solo/Trace.ps1" $out -Id $id -GCMode $gc -Mode $mode -Directory $dir -IncludeAncestry -ExtraShapes $extra
                        break
                    }catch{
                        if($attempt -eq 3 -or $_ -notmatch 'Missing Tier1'){throw}
                        Write-Warning "$dir not yet optimized, repeating in a fresh process"
                    }
                }
                continue
            }
            if($NativeOnly -and $mode -ne "native"){continue}
            $bin="$out/solo/$id"
            if($mode -eq "native"){
                # A different path length alone can shift the live heap sample.
                $image="$bin/net11.0/$gc/native/Native.exe"
                Copy-Item $image "$out/Probe.exe" -Force
                if((Get-FileHash "$out/Probe.exe").Hash -ne (Get-Content "$bin/net11.0/$gc/native/native.hash")){throw "Image mismatch"}
            }
            foreach($r in 0..4){
                $path="$out/measure"
                if($mode -eq 'native'){& "$out/Probe.exe" $gc $path measure}
                else{
                    $env:DOTNET_TieredPGO=[int]($mode -eq 'on')
                    $env:DOTNET_TC_CallCountingDelayMs='0'
                    dotnet exec --runtimeconfig "$folder/mode.json" "$bin/jit/Native.dll" $gc $path measure
                }
                if($LASTEXITCODE){throw "$id memory"}
                $null=New-Item -Type Directory -Force $dir
                Copy-Item "$path/phases.csv" "$dir/mem$r.csv" -Force
            }
        }
    }
}

