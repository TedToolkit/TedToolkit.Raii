#requires -Version 7.2
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [ValidateSet('Build','Bdn','Pairs','Check','Repeat','All')][string]$Stage='All',
    [string[]]$Framework=@('net11.0','net10.0','net9.0','net8.0'),
    [switch]$Offline
)
$ErrorActionPreference='Stop'
$out=(New-Item -ItemType Directory -Force $OutputDirectory).FullName
if($Stage -in 'Build','All'){
    if(Test-Path "$out/bin"){throw 'Build into a new directory to preserve measured binaries.'}
    $options=if($Offline){ @('--source',$out,'-p:NuGetAudit=false') }
    dotnet build "$PSScriptRoot/Batch.csproj" -c Release -m:1 --disable-build-servers -v:q @options
    if($LASTEXITCODE){throw 'Batch build failed'}
    foreach($tfm in $Framework){
        $bin=New-Item -Type Directory -Force "$out/bin/$tfm"
        Copy-Item "$PSScriptRoot/bin/Release/$tfm/*" $bin.FullName -Recurse -Force
        (Get-FileHash "$bin/Batch.dll").Hash | Set-Content "$out/$tfm.sha256"
    }
    if($Stage -eq 'Build'){return}
}
$stages=if($Stage -eq 'All'){'Check','Pairs','Bdn'}else{$Stage}
foreach($step in $stages){
    foreach($tfm in $Framework){
        $bin="$out/bin/$tfm"
        if((Get-FileHash "$bin/Batch.dll").Hash -ne (Get-Content "$out/$tfm.sha256")){throw 'Changed benchmark'}
        foreach($gc in 'workstation','server'){
            $folder=(New-Item -ItemType Directory -Force "$out/$tfm/$gc").FullName
            $cfg=Get-Content "$bin/Batch.runtimeconfig.json" -Raw | ConvertFrom-Json -AsHashtable
            $props=$cfg.runtimeOptions.configProperties
            $props['System.GC.Server']=$gc -eq 'server'
            $props['System.GC.HeapCount']=if($gc -eq 'server'){4}else{1}
            $props['System.GC.DynamicAdaptationMode']=0
            $props['System.Runtime.TieredCompilation']=$false
            $cfg | ConvertTo-Json -Depth 20 | Set-Content "$folder/mode.json"
            Write-Host "$(Get-Date -Format T) $tfm $gc $step"
            dotnet exec --runtimeconfig "$folder/mode.json" "$bin/Batch.dll" $step $gc $folder *> "$folder/$step.log"
            if($LASTEXITCODE){Get-Content "$folder/$step.log" -Tail 16;throw "$step failed"}
        }
    }
}
