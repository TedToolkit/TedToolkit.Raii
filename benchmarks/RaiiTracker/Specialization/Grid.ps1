#requires -Version 7.2
param([Parameter(Mandatory)][string]$Root,[switch]$Resume)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $Root).Path
$env:DOTNET_TC_CallCountingDelayMs='0'
$env:DOTNET_TieredCompilation='1'
$proc=[Diagnostics.Process]::GetCurrentProcess()
$mask=$proc.ProcessorAffinity
try{
    $proc.ProcessorAffinity=[intptr]0x154500
    foreach($mode in 'on','off','native'){
        $training=if($mode -eq 'on'){'Mixed','Plain','DeepPair','P16x32','P16x1','Period3','ABThenPair','Recover16','Async3','Mix3','Defer3'}else{'Mixed'}
        foreach($train in $training){
            foreach($gc in 'workstation','server'){
                $dir="$out/net11.0/$gc/$mode/blend"
                foreach($pass in 0,1){
                    $tag="$dir/grid-$train-$pass"
                    if($Resume -and (Test-Path "$tag.ok")){continue}
                    $env:DOTNET_TieredPGO=[int]($mode -eq 'on')
                    if($mode -eq 'native'){
                        & "$dir/../Native.exe" grid $gc $mode $dir $train $pass *> "$tag.log"
                    }else{
                        dotnet exec --runtimeconfig "$dir/mode.json" "$out/host/Native.dll" grid $gc $mode $dir $train $pass *> "$tag.log"
                    }
                    if($LASTEXITCODE){Get-Content "$tag.log" -Tail 8;throw $tag}
                    Get-Date -Format o|Set-Content "$tag.ok"
                }
                Write-Host "$(Get-Date -Format T) $gc/$mode/$train"
            }
        }
    }
}finally{$proc.ProcessorAffinity=$mask}
