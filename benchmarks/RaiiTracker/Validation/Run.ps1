#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory,
    [ValidateSet('Build','Check','Pairs','Bdn','Tests','Regression','Balanced','Witness','Disasm')][string]$Stage,
    [string[]]$Framework=@('net11.0','net10.0','net9.0','net8.0'),
    [string[]]$Profile=@('on','off','flat'),[string[]]$GCMode=@('workstation','server'),[switch]$Offline)
$ErrorActionPreference='Stop'
$out=(New-Item -ItemType Directory -Force $OutputDirectory).FullName
$env:DOTNET_CLI_USE_MSBUILD_SERVER='0'
if($Stage -eq 'Build'){
    $opts=if($Offline){@('--source',$out,'-p:NuGetAudit=false')}
    if(Test-Path "$out/bin"){throw 'Use a fresh directory'}
    dotnet build "$PSScriptRoot/Validation.csproj" -c Release -m:1 @opts *> "$out/compile.log"
    if($LASTEXITCODE){throw 'Build failed'}
    foreach($tfm in $Framework){
        $dir=New-Item -Type Directory -Force "$out/bin/$tfm"
        Copy-Item "$PSScriptRoot/bin/Release/$tfm/*" $dir.FullName -Recurse
        (Get-FileHash "$dir/Validation.dll","$dir/Variants.dll").Hash|Set-Content "$out/$tfm.hash"
    }
    return
}
$keys='DOTNET_TieredCompilation','DOTNET_TieredPGO','DOTNET_TC_CallCountingDelayMs','DOTNET_JitDisasm','DOTNET_JitStdOutFile'
$old=@{}
foreach($k in $keys){$old[$k]=[Environment]::GetEnvironmentVariable($k)}
try {
foreach($tfm in $Framework){
    $bin="$out/bin/$tfm"
    if(Compare-Object (Get-FileHash "$bin/Validation.dll","$bin/Variants.dll").Hash (Get-Content "$out/$tfm.hash")){throw "Changed binaries $tfm"}
    foreach($gc in $GCMode){
        foreach($mode in $Profile){
            if($mode -eq 'flat' -and $tfm -ne 'net11.0'){continue}
            $dir=(New-Item -ItemType Directory -Force "$out/$tfm/$gc/$mode").FullName
            $cfg=Get-Content "$bin/Validation.runtimeconfig.json" -Raw|ConvertFrom-Json -AsHashtable
            $props=$cfg.runtimeOptions.configProperties
            $props['System.GC.Server']=$gc -eq 'server'
            $props['System.GC.HeapCount']=if($gc -eq 'server'){4}else{1}
            $props['System.GC.DynamicAdaptationMode']=0
            $props['System.Runtime.TieredCompilation']=$mode -ne 'flat'
            $props['System.Runtime.TieredPGO']=$mode -eq 'on'
            $cfg |ConvertTo-Json -Depth 15|Set-Content "$dir/mode.json"
            $env:DOTNET_TieredCompilation=[int]($mode -ne 'flat')
            $env:DOTNET_TieredPGO=[int]($mode -eq 'on')
            $env:DOTNET_TC_CallCountingDelayMs=0
            Write-Host "$(Get-Date -Format T) $Stage $tfm $gc $mode"
            if($Stage -eq 'Witness'){
                $bal="$PSScriptRoot/Balanced/bin/Release/$tfm"
                if((Get-FileHash "$bal/Variants.dll").Hash -ne (Get-Content "$out/$tfm.hash")[1]){throw 'Witness binary mismatch'}
                dotnet exec --runtimeconfig "$dir/mode.json" "$bal/Balanced.dll" witness $dir *> "$dir/Witness.log"
            }elseif($Stage -eq 'Balanced'){
                $bal="$PSScriptRoot/Balanced/bin/Release/$tfm"
                if(Compare-Object (Get-FileHash "$bal/Validation.dll","$bal/Variants.dll").Hash (Get-Content "$out/$tfm.hash")){throw 'Different BDN assembly'}
                dotnet exec --runtimeconfig "$dir/mode.json" "$bal/Balanced.dll" $dir *> "$dir/Balanced.log"
            }elseif($Stage -eq 'Regression'){
                $reg="$PSScriptRoot/Regression/bin/Release/$tfm"
                if((Get-FileHash "$reg/Variants.dll").Hash -ne (Get-Content "$out/$tfm.hash")[1]){throw 'Regression binary mismatch'}
                dotnet exec --runtimeconfig "$dir/mode.json" "$reg/Regression.dll" --progress off *> "$dir/Regression.log"
            }elseif($Stage -eq 'Tests'){
                dotnet exec --runtimeconfig "$dir/mode.json" "$PSScriptRoot/../Cross/bin/Release/$tfm/Cross.dll" --progress off *> "$dir/Tests.log"
            }elseif($Stage -eq 'Disasm'){
                $env:DOTNET_JitDisasm='*:TryTrackRangeCore *:TryTrackEntriesCore'
                $env:DOTNET_JitStdOutFile="$dir/core.asm"
                $diag=(New-Item -Type Directory -Force "$dir/diag").FullName
                dotnet exec --runtimeconfig "$dir/mode.json" "$bin/Validation.dll" Pairs $gc $mode $diag *> "$dir/Disasm.log"
            }else{
                dotnet exec --runtimeconfig "$dir/mode.json" "$bin/Validation.dll" $Stage $gc $mode $dir *> "$dir/$Stage.log"
            }
            if($LASTEXITCODE){Get-Content "$dir/$Stage.log" -Tail 10;throw "Failed $dir"}
        }
    }
}
}finally{foreach($k in $keys){[Environment]::SetEnvironmentVariable($k,$old[$k])}}


