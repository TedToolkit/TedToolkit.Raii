#requires -Version 7.2
param(
    [ValidateSet('All','Build','Pairs','Validate','Bdn','Factories')][string]$Stage='All',
    [ValidateSet('net8.0','net9.0','net10.0','net11.0')][string[]]$Framework=@('net11.0','net10.0','net9.0','net8.0'),
    [string]$OutputDirectory,
    [switch]$Offline,
    [switch]$Resume,
    [switch]$Pin
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$repo = Split-Path (Split-Path $root)
$bdn = 'TedToolkit.Raii.Benchmarks'
$variants = 'Current','CasC','D4'
if (!$OutputDirectory) { $OutputDirectory = "$repo/output/sync-$(Get-Date -Format yyyyMMdd-HHmmss-fff)" }
$out = (New-Item -ItemType Directory -Force $OutputDirectory).FullName
Write-Host "Results in $out"
$build = @('-c','Release','--disable-build-servers','-m:1','-v:q','-p:GeneratePackageOnBuild=false')
if ($Offline) { $build += @('--source',$out,'-p:NuGetAudit=false') }
function Build-ExperimentProject([string]$path,[string[]]$extra=@()) {
    dotnet build $path @build @extra
    if ($LASTEXITCODE) { throw "Build failed for $path" }
}
function Invoke-CheckedHost([string]$exe,[string[]]$arguments,[string]$log) {
    & $exe @arguments *> $log
    if ($LASTEXITCODE) { Get-Content $log -Tail 16; throw "Failed, see $log" }
}
Push-Location $out
try {
    if ($Stage -in 'Build','All') {
        if (Test-Path "$out/bench") { throw 'Use a fresh output directory when rebuilding the measured binaries.' }
        & "$PSScriptRoot/Generate.ps1" "$out/gen"
        foreach ($name in 'Probe','Runner') { Build-ExperimentProject "$root/$name/$name.csproj" }
        foreach ($v in $variants) {
            New-Item -ItemType Directory -Force $v | Out-Null
            $bin = "$repo/src/TedToolkit.Raii/bin/Release"
            if ($v -ne 'Current') {
                $symbol = if ($v -eq 'CasC') {'CAS_C'} else {'D4'}
                Build-ExperimentProject "$PSScriptRoot/Sync.csproj" @('-t:Rebuild',"-p:GeneratedDir=$out/gen","-p:Strategy=$symbol")
                $bin = "$PSScriptRoot/bin/Release"
            }
            foreach ($tfm in $Framework) {
                Copy-Item "$bin/$tfm/TedToolkit.Raii.dll" "$v/$tfm.dll" -Force
                (Get-FileHash "$v/$tfm.dll").Hash | Set-Content "$v/$tfm.sha256"
            }
        }
    }
    if ($Stage -in 'Pairs','Validate','Factories') {
        foreach ($name in 'Probe','Runner') { Build-ExperimentProject "$root/$name/$name.csproj" }
    }
    if ($Stage -in 'Validate','All') {
        foreach ($name in 'Cross','Layout','Stress','SyncChecks') { Build-ExperimentProject "$root/$name/$name.csproj" }
    }
    if ($Stage -in 'Bdn','All') {
        Build-ExperimentProject "$repo/benchmarks/$bdn/$bdn.csproj"
        foreach ($tfm in $Framework) {
            $work = "$out/tools/$tfm/bdn"
            New-Item -ItemType Directory -Force $work | Out-Null
            Copy-Item "$repo/benchmarks/$bdn/bin/Release/$tfm/*" $work -Recurse -Force
        }
    }
    if ($Stage -in 'All','Bdn','Factories','Pairs') {
        Build-ExperimentProject "$root/Reports/Reports.csproj"
        $report = "$root/Reports/bin/Release/net11.0/Reports.dll"
    }
    $rotation = 0
    foreach ($tfm in $Framework) {
        $runner = "$root/Runner/bin/Release/$tfm/Runner"
        $probe = "$root/Probe/bin/Release/$tfm/Probe.dll"
        foreach ($v in $variants) {
            if ((Get-FileHash "$v/$tfm.dll").Hash -ne (Get-Content "$v/$tfm.sha256")) { throw 'Assembly changed' }
        }
        foreach ($mode in 'workstation','server') {
            $folder = (New-Item -Type Directory -Force "bench/$mode/$tfm").FullName
            $config = "$folder/mode.json"
            $template = if ($Stage -eq 'Bdn') { "$out/tools/$tfm/bdn/$bdn.runtimeconfig.json" } else { "$runner.runtimeconfig.json" }
            $cfg = Get-Content $template -Raw | ConvertFrom-Json -AsHashtable
            $props = $cfg.runtimeOptions.configProperties
            $props['System.GC.Server'] = $mode -eq 'server'
            $props['System.GC.HeapCount'] = if ($mode -eq 'server') {4} else {1}
            $props['System.GC.DynamicAdaptationMode'] = 0
            $props['System.Runtime.TieredCompilation'] = $false
            $cfg | ConvertTo-Json -Depth 16 | Set-Content $config
            if ($Stage -in 'Validate','All') {
                foreach ($name in 'Cross','Layout','Stress','SyncChecks') {
                    $work = "$out/tools/$tfm/$name"
                    New-Item -ItemType Directory -Force $work | Out-Null
                    Copy-Item "$root/$name/bin/Release/$tfm/*" $work -Recurse -Force
                    foreach ($v in $variants) {
                        Copy-Item "$v/$tfm.dll" "$work/TedToolkit.Raii.dll" -Force
                        $argsList = @('exec','--runtimeconfig',$config,"$work/$name.dll")
                        if ($name -eq 'Cross') { $argsList += @('--progress','off') }
                        if ($name -eq 'Layout') { $argsList += @("Current/$tfm-$v","Current/$tfm.dll") }
                        if ($name -eq 'SyncChecks') { $argsList += @($v,$mode) }
                        Invoke-CheckedHost dotnet $argsList "$folder/$v-$name.log"
                        $x86 = "${env:ProgramFiles(x86)}/dotnet/dotnet.exe"
                        if ($name -in 'Layout','SyncChecks' -and $IsWindows -and $mode -eq 'workstation' -and
                            (Test-Path $x86) -and (& $x86 --list-runtimes | Select-String "^Microsoft.NETCore.App $($tfm.Substring(3))\.")) {
                            Invoke-CheckedHost $x86 $argsList "$folder/$v-$name-x86.log"
                        }
                    }
                }
                Write-Host "Validation passed $tfm $mode"
            }
            if ($Stage -in 'Pairs','All') {
                Write-Host "Paired $tfm $mode"
                dotnet exec --runtimeconfig $config "$runner.dll" $tfm $mode ($variants -join ',') Sync $Pin.IsPresent $probe > "$folder/results.csv" 2> "$folder/environment.log"
                if ($LASTEXITCODE) { Get-Content "$folder/environment.log"; throw 'Paired benchmark failed' }
            }
            if ($Stage -in 'Factories','All') {
                $factory = (New-Item -Type Directory -Force "factories/bench/$mode/$tfm").FullName
                Write-Host "Factory pairs $tfm $mode"
                dotnet exec --runtimeconfig $config "$runner.dll" $tfm $mode ($variants -join ',') Factories $Pin.IsPresent $probe > "$factory/results.csv" 2> "$factory/environment.log"
                if ($LASTEXITCODE) { Get-Content "$factory/environment.log"; throw 'Factory pairs failed' }
            }
            if ($Stage -in 'Bdn','All') {
                $work = "$out/tools/$tfm/bdn"
                for ($i = 0; $i -lt 3; $i++) {
                    $v = $variants[($i + $rotation) % 3]
                    if ($Resume -and (Test-Path "$folder/$v/complete.sha256") -and
                        (Get-Content "$folder/$v/complete.sha256") -eq (Get-Content "$v/$tfm.sha256")) { continue }
                    Write-Host "BenchmarkDotNet $tfm $mode $v"
                    Copy-Item "$v/$tfm.dll" "$work/TedToolkit.Raii.dll" -Force
                    Invoke-CheckedHost dotnet @('exec','--runtimeconfig',$config,"$work/$bdn.dll",$mode,$v,"$folder/$v") "$folder/$v-bdn.log"
                    Copy-Item "$v/$tfm.sha256" "$folder/$v/complete.sha256" -Force
                }
                $rotation++
            }
        }
    }
    if ($Stage -in 'Pairs','All') {
        dotnet $report summary $out ($variants -join ',') ($Framework -join ',') Sync
        if ($LASTEXITCODE) { throw 'Summary failed' }
    }
    if ($Stage -in 'Factories','All') {
        dotnet $report summary "$out/factories" ($variants -join ',') ($Framework -join ',') Factories
        if ($LASTEXITCODE) { throw 'Factory summary failed' }
    }
    if ($Stage -in 'Bdn','All','Factories') {
        if ($Stage -eq 'Factories' -and !(Test-Path "$out/Bdn.csv")) { return }
        dotnet $report analyze $out ($Framework -join ',')
        if ($LASTEXITCODE) { throw 'Analysis failed' }
    }
} finally {
    Pop-Location
}
