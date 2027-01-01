#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory,
      [string]$ProjectRoot=$PSScriptRoot)
$ErrorActionPreference='Stop'
. "$ProjectRoot/Policies.ps1"
$out=(Resolve-Path $OutputDirectory).Path
foreach($tfm in 'net8.0','net9.0','net10.0','net11.0'){
    if("$tfm $(Get-Content "$out/$tfm.before")" -notin (Get-Content "$out/production.txt")){throw "Production changed $tfm"}
    $hashes=Get-Content "$out/$tfm.hash"
    if(Compare-Object (Get-FileHash "$out/bin/$tfm/Fallback.dll","$out/bin/$tfm/Variants.dll").Hash $hashes){throw "Measured assemblies changed $tfm"}
    if(Test-Path "$out/$tfm/x86/off/Check.log"){
        $log=Get-Content "$out/$tfm/x86/off/Check.log"
        foreach($id in $policies | Where-Object {$_ -ne 'C'}){
            if("Layout $id tracker=24 owner=16 cache=32 overflow=0" -notin $log -or
               "Boundaries $id passed=152" -notin $log -or "Schedules $id passed=235" -notin $log -or
               "PASS $id finalizer=True races=12" -notin $log -or "PASS $id finalizer=False races=12" -notin $log){throw "x86 $tfm $id"}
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
$allTrains='Plain','State','From','Custom','Equal','Poly','Blend'
foreach($tfm in 'net8.0','net9.0','net10.0','net11.0'){
    foreach($gc in 'workstation','server'){
        foreach($mode in 'native','off','on'){
            $base=if($mode -eq 'native'){"$out/$tfm/$gc/native"}else{"$out/$tfm/$gc/$mode/blend"}
            foreach($step in 'Check','Pairs'){
                if(!(Test-Path "$base/$step.env")){throw "$base $step"}
            }
            foreach($pass in 0,1){
                foreach($train in $allTrains){
                    $dir="$out/shift$pass/$tfm/$gc/$mode/$train"
                    if(!(Test-Path "$dir/Shift.csv") -or (Get-Content "$dir/Shift.env" -Raw) -ne (Get-Content "$base/Pairs.env" -Raw)){throw $dir}
                }
            }
            if($tfm -eq 'net11.0' -and $mode -ne 'native'){
                $log=Get-Content "$out/confirm/$tfm/$gc/$mode/Bench.log" -Raw
                if($log -notmatch "GC=Concurrent $gc" -or $log -match 'Benchmarks with issues'){throw "BDN confirmation $mode $gc"}
            }
        }
    }
}
foreach($id in $policies|Where-Object {$_ -ne 'C'}){
    $dir="$out/images/$id/net11.0/Smoke"
    $image=(Get-Content "$dir/image.csv").Split(',')
    if($image[0] -ne $id -or !(Test-Path "$dir/Smoke.map.xml")){throw $dir}
    if((Test-Path "$dir/Smoke.exe") -and (Get-FileHash "$dir/Smoke.exe").Hash -ne $image[3]){throw $id}
}
"Verified $($policies.Length) policies and both training passes across four frameworks."
