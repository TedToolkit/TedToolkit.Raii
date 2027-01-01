#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
. "$PSScriptRoot/Policies.ps1"
$out=(Resolve-Path $OutputDirectory).Path
foreach($tfm in 'net8.0','net9.0','net10.0','net11.0'){
    if("$tfm $(Get-Content "$out/$tfm.before")" -notin (Get-Content "$out/production.txt")){throw "Production changed $tfm"}
    $hashes=Get-Content "$out/$tfm.hash"
    if(Compare-Object (Get-FileHash "$out/bin/$tfm/Fallback.dll","$out/bin/$tfm/Variants.dll").Hash $hashes){throw "Measured assemblies changed $tfm"}
    if(Test-Path "$out/$tfm/x86/off/Check.log"){
        $log=Get-Content "$out/$tfm/x86/off/Check.log"
        foreach($id in $policies | Where-Object {$_ -ne 'C'}){
            if("Layout $id tracker=24 owner=16 cache=32 overflow=0" -notin $log -or
               "Boundaries $id passed=152" -notin $log){throw "x86 $tfm $id"}
        }
    }
    foreach($gc in 'workstation','server'){
        foreach($profile in 'on','off'){
            $base="$out/$tfm/$gc/$profile/blend"
            $cfg=(Get-Content "$base/mode.json" -Raw | ConvertFrom-Json).runtimeOptions.configProperties
            if(!$cfg.'System.Runtime.TieredCompilation' -or $cfg.'System.Runtime.TieredPGO' -ne ($profile -eq 'on') -or
                $cfg.'System.GC.Server' -ne ($gc -eq 'server')){throw $base}
            if($tfm -eq 'net11.0'){
                $log=Get-Content "$base/Bench.log" -Raw
                if($log -notmatch "GC=Concurrent $gc" -or $log -match 'Benchmarks with issues'){throw "BenchmarkDotNet $base"}
            }
        }
        $native="$out/$tfm/$gc/native"
        if(Test-Path "$native/Native.exe"){
            if((Get-FileHash "$native/Native.exe").Hash -ne (Get-Content "$native/native.hash")){throw "Image hash $native"}
        }
    }
}
"Verified $($policies.Length) policies across four frameworks."
