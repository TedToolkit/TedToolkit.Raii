#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory,
      [Parameter(Mandatory)][ValidateSet('Build','Check','Pairs','Regression','Tests','Disasm','Bench','Events')][string]$Stage,
      [string[]]$Framework=@('net11.0','net10.0','net9.0','net8.0'),
      [string[]]$GCMode=@('workstation','server'),[string[]]$Profile=@('on','off'),
      [ValidateSet('blend','hit','miss')][string]$Train='blend',[switch]$Offline,
      [string]$ProjectRoot=$PSScriptRoot)
$ErrorActionPreference='Stop'
$out=(New-Item -ItemType Directory -Force $OutputDirectory).FullName
$env:DOTNET_CLI_USE_MSBUILD_SERVER='0'
if($Stage -eq 'Build'){
    if(Test-Path "$out/bin"){throw 'Use a new directory'}
    $opts=if($Offline){@('--source',$out,'-p:NuGetAudit=false')}
    dotnet build "$ProjectRoot/Fallback.csproj" -c Release -m:1 @opts *> "$out/compile.log"
    if($LASTEXITCODE){throw 'Build failed'}
    foreach($tfm in $Framework){
        $bin=New-Item -Type Directory -Force "$out/bin/$tfm"
        Copy-Item "$ProjectRoot/bin/Release/$tfm/*" $bin.FullName -Recurse
        (Get-FileHash "$bin/Fallback.dll","$bin/Variants.dll").Hash|Set-Content "$out/$tfm.hash"
    }
    return
}
$old=@{}
foreach($k in 'DOTNET_TieredCompilation','DOTNET_TieredPGO','DOTNET_TC_CallCountingDelayMs','DOTNET_JitDisasm','DOTNET_JitStdOutFile','DOTNET_JitDisasmOnlyOptimized','RAII_TRAIN'){
    $old[$k]=[Environment]::GetEnvironmentVariable($k)
}
try {
    $env:DOTNET_TieredCompilation=1
    $env:DOTNET_TC_CallCountingDelayMs=0
    $env:RAII_TRAIN=$Train
    foreach($tfm in $Framework){
        $bin="$out/bin/$tfm"
        if(Compare-Object (Get-FileHash "$bin/Fallback.dll","$bin/Variants.dll").Hash (Get-Content "$out/$tfm.hash")){throw "Hash $tfm"}
        foreach($gc in $GCMode){
            foreach($mode in $Profile){
                $dir=(New-Item -ItemType Directory -Force "$out/$tfm/$gc/$mode/$Train").FullName
                $cfg=Get-Content "$bin/Fallback.runtimeconfig.json" -Raw|ConvertFrom-Json -AsHashtable
                $props=$cfg.runtimeOptions.configProperties
                $props['System.GC.Server']=$gc -eq 'server'
                $props['System.GC.HeapCount']=if($gc -eq 'server'){4}else{1}
                $props['System.GC.DynamicAdaptationMode']=0
                $props['System.Runtime.TieredCompilation']=$true
                $props['System.Runtime.TieredPGO']=$mode -eq 'on'
                $cfg|ConvertTo-Json -Depth 15|Set-Content "$dir/mode.json"
                $env:DOTNET_TieredPGO=[int]($mode -eq 'on')
                Write-Host "$(Get-Date -Format T) $tfm $gc $mode $Train $Stage"
                $exe="$bin/Fallback.dll"
                $arguments=@($Stage,$gc,$mode,$dir)
                if($Stage -in 'Bench','Events'){
                    $bench="$ProjectRoot/Bench/bin/Release/$tfm"
                    if((Get-FileHash "$bench/Variants.dll").Hash -ne (Get-Content "$out/$tfm.hash")[1]){throw "Bench assembly mismatch"}
                    $exe="$bench/Bench.dll"
                }elseif($Stage -in 'Tests','Regression'){
                    $arguments=@('--progress','off')
                    if($Stage -eq 'Tests'){$exe="$ProjectRoot/../Cross/bin/Release/$tfm/Cross.dll"}
                    else{
                        $reg="$ProjectRoot/Regression/bin/Release/$tfm"
                        $exe="$reg/Regression.dll"
                        if((Get-FileHash "$reg/Variants.dll").Hash -ne (Get-Content "$out/$tfm.hash")[1]){throw "Regression hash $tfm"}
                    }
                }elseif($Stage -eq 'Disasm'){
                    $env:DOTNET_JitDisasm='*Tracker*:*'
                    $env:DOTNET_JitDisasmOnlyOptimized='0'
                    if(Test-Path "$dir/core.asm"){Rename-Item -LiteralPath "$dir/core.asm" -NewName "core-$(Get-Date -Format yyyyMMdd-HHmmss).asm"}
                    $env:DOTNET_JitStdOutFile="$dir/core.asm"
                    $diag=(New-Item -Type Directory -Force "$dir/diag").FullName
                    $arguments=@('Code',$gc,$mode,$diag)
                }
                dotnet exec --runtimeconfig "$dir/mode.json" $exe @arguments *> "$dir/$Stage.log"
                if($LASTEXITCODE){Get-Content "$dir/$Stage.log" -First 12;throw "Failed $dir"}
                if($Stage -eq 'Events'){
                    . "$ProjectRoot/Policies.ps1"
                    for($retry=0;$retry -lt 4;$retry++){
                        $count=@(Select-String -Path "$dir/Events.csv" -Pattern '(?:I22Tracker,TryTrackRange,|,TryTrackRangeCore,).+,520$').Count
                        if($count -eq $policies.Length-1){break}
                        if($retry -eq 3){throw "Tier promotion incomplete in $dir"}
                        dotnet exec --runtimeconfig "$dir/mode.json" $exe @arguments *> "$dir/$Stage.log"
                        if($LASTEXITCODE){throw "Diagnostic retry failed"}
                    }
                }
            }
        }
    }
}finally{foreach($k in $old.Keys){[Environment]::SetEnvironmentVariable($k,$old[$k])}}
