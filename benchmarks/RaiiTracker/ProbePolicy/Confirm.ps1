#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory,[string[]]$Framework=@('net11.0'),
    [string[]]$Shortlist=@('B','X04','BX','H15','H22','H26','H31','H33','H44','H52','H53','H34','H42','H51','Z1','Z2','Z3'),[switch]$BdnOnly)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $OutputDirectory).Path
$prev=@{}
foreach($key in 'RAII_SET','DOTNET_TieredPGO','DOTNET_TieredCompilation','DOTNET_TC_CallCountingDelayMs','RAII_TRAIN'){
    $prev[$key]=[Environment]::GetEnvironmentVariable($key)
}
try {
    $env:DOTNET_TieredCompilation='1'
    $env:DOTNET_TC_CallCountingDelayMs='0'
    $env:RAII_SET=$Shortlist -join ','
    $env:RAII_TRAIN='blend'
    foreach($tfm in $Framework){
        $bin="$out/bin/$tfm"
        $bench="$PSScriptRoot/Bench/bin/Release/$tfm"
        if((Get-FileHash "$bench/Variants.dll").Hash -ne (Get-Content "$out/$tfm.hash")[1]){throw "Assembly mismatch"}
        foreach($gc in 'server','workstation'){
            foreach($profile in 'native','off','on'){
                $d=(New-Item -ItemType Directory -Force "$out/confirm/$tfm/$gc/$profile").FullName
                Write-Host "$(Get-Date -Format T) $d"
                if($profile -eq 'native'){
                    if($BdnOnly){continue}
                    $base="$out/$tfm/$gc/native"
                    if((Get-FileHash "$base/Native.exe").Hash -ne (Get-Content "$base/native.hash")){throw $base}
                    & "$base/Native.exe" Pairs $gc native $d *> "$d/Pairs.log"
                    if($LASTEXITCODE){throw $d}
                    continue
                }
                $cfg="$out/$tfm/$gc/$profile/blend/mode.json"
                $env:DOTNET_TieredPGO=[int]($profile -eq 'on')
                if(!$BdnOnly){
                    dotnet exec --runtimeconfig $cfg "$bin/Fallback.dll" Pairs $gc $profile $d *> "$d/Pairs.log"
                    if($LASTEXITCODE){throw $d}
                }
                dotnet exec --runtimeconfig $cfg "$bench/Bench.dll" Bench $gc $profile $d *> "$d/Bench.log"
                if($LASTEXITCODE){throw $d}
            }
        }
    }
}finally{
    foreach($k in $prev.Keys){[Environment]::SetEnvironmentVariable($k,$prev[$k])}
}
