#requires -Version 7.2
[CmdletBinding()]
param(
    [ValidateSet('Quick','Full','Parallel')][string] $Profile = 'Quick',
    [ValidateSet('net8.0','net9.0','net10.0','net11.0')][string[]] $Framework = @('net11.0'),
    [ValidateSet('C','D2','D3','Lock','Current','Reference','Cwt','Hybrid','Weak','Typed')]
    [ValidateCount(3,3)][string[]] $Variants = @('C','D3','Current'),
    [switch] $Validate,
    [switch] $Pin,
    [switch] $Tiered,
    [switch] $Offline
)
$ErrorActionPreference = 'Stop'
if (($Variants | Sort-Object -Unique).Count -ne 3) { throw 'Choose three distinct variants.' }
if ($Pin -and (!$IsWindows -or [Environment]::ProcessorCount -lt 9)) { throw 'Pin requires Windows and CPUs 2,4,6,8.' }
if ($Variants -contains 'Lock' -and $Framework -contains 'net8.0') { throw 'Lock requires .NET 9+.' }
if ($Validate -and $Variants -notcontains 'Current') { throw 'Validation requires Current.' }
$root = $PSScriptRoot
$out = Join-Path $root "../../output/tracker-$(Get-Date -Format yyyyMMdd-HHmmss-fff)"
$out = (New-Item -ItemType Directory $out).FullName
Write-Host "Results in $out"
$build = @('-c','Release','--disable-build-servers','-m:1','-v:q','-p:GeneratePackageOnBuild=false')
if ($Offline) { $build += @('--source',$out,'-p:NuGetAudit=false') }
function Build-Project([string] $name, [string[]] $extra = @()) {
    if ($Framework.Count -eq 1) { $extra += @('-f', $Framework[0]) }
    dotnet build "$root/$name/$name.csproj" @build @extra
    if ($LASTEXITCODE) { throw "Build failed for $name" }
}
function Invoke-Check([string] $name, [string] $log, [string[]] $extra = @(), [string] $hostPath = 'dotnet') {
    & $hostPath exec --runtimeconfig $config "$root/$name/bin/Release/$tfm/$name.dll" @extra *> $log
    if ($LASTEXITCODE) { Get-Content $log -Tail 30; throw "$name failed" }
}
Push-Location $out
try {
    dotnet build "$root/Reports/Reports.csproj" @build
    if ($LASTEXITCODE) { throw 'Report build failed' }
    Build-Project Probe
    Build-Project Runner
    if ($Validate) {
        foreach ($project in 'Cross','Stress','Layout') { Build-Project $project }
    }
    foreach ($v in $Variants) {
        New-Item -ItemType Directory $v | Out-Null
        if ($v -eq 'Current') {
            $bin = "$root/../../src/TedToolkit.Raii/bin/Release"
            Copy-Item "$root/../../src/TedToolkit.Raii/RaiiTracker.cs" "$v/Tracker.cs"
        } else {
            $bin = "$root/Baselines/bin/Release"
            $file = if ($v -in 'D2','Lock') { 'D3' } else { $v }
            $source = Get-Content "$root/Baselines/$file.cs" -Raw
            if ($v -eq 'D2') {
                $source = $source.Replace('INITIAL_OVERFLOW_CAPACITY = 4;', 'INITIAL_OVERFLOW_CAPACITY = 32;')
                if (!$source.Contains('INITIAL_OVERFLOW_CAPACITY = 32;')) { throw 'D2 mutation failed' }
            }
            if ($v -eq 'Lock') {
                # Diagnostic only. A separate gate costs an object plus a reference per tracker.
                $source = $source.Replace('private int _count;', "private readonly System.Threading.Lock _gate = new();`n    private int _count;").Replace('lock (_entries)', 'lock (_gate)')
                if (($source.Split('lock (_gate)').Length - 1) -ne 2) { throw 'Lock mutation failed' }
            }
            Set-Content "$v/Tracker.cs" $source -NoNewline
            # Rebuild even if an older snapshot's timestamp precedes an existing assembly.
            $extra = @('-t:Rebuild',"-p:TrackerSource=$out/$v/Tracker.cs")
            if ($v -eq 'Lock') { $extra += '-p:LockExperiment=true' }
            Build-Project Baselines $extra
        }
        foreach ($tfm in $Framework) {
            Copy-Item "$bin/$tfm/TedToolkit.Raii.dll" "$v/$tfm.dll"
            "$v $tfm $((Get-FileHash "$v/$tfm.dll").Hash)" | Add-Content hashes.txt
        }
    }
    foreach ($tfm in $Framework) {
        $runner = "$root/Runner/bin/Release/$tfm/Runner"
        $probe = "$root/Probe/bin/Release/$tfm/Probe.dll"
        foreach ($gc in 'workstation','server') {
            $folder = (New-Item -Type Directory "bench/$gc/$tfm" -Force).FullName
            $cfg = Get-Content "$runner.runtimeconfig.json" -Raw | ConvertFrom-Json -AsHashtable
            $props = $cfg.runtimeOptions.configProperties
            $props['System.GC.Server'] = $gc -eq 'server'
            $props['System.GC.HeapCount'] = if ($gc -eq 'server') { 4 } else { 1 }
            $props['System.GC.DynamicAdaptationMode'] = 0
            $props['System.Runtime.TieredCompilation'] = $Tiered.IsPresent
            $config = "$folder/mode.json"
            $cfg | ConvertTo-Json -Depth 20 | Set-Content $config
            if ($Validate) {
                Invoke-Check Cross "$folder/tests.log" @('--progress','off')
                Invoke-Check Stress "$folder/stress.log"
                $others = @($Variants | Where-Object { $_ -ne 'Current' } | ForEach-Object { "$_/$tfm.dll" })
                Invoke-Check Layout "$folder/layout.log" (@("Current/$tfm") + $others)
                $x86 = "${env:ProgramFiles(x86)}/dotnet/dotnet.exe"
                if ($IsWindows -and $gc -eq 'workstation' -and (Test-Path $x86) -and
                    (& $x86 --list-runtimes | Select-String "^Microsoft.NETCore.App $($tfm.Substring(3))\.")) {
                    Invoke-Check Layout "$folder/x86.log" @('Current/'+$tfm+'-x86') $x86
                }
            }
            Write-Host "$tfm $gc $Profile $Variants"
            dotnet exec --runtimeconfig $config "$runner.dll" $tfm $gc ($Variants -join ',') $Profile $Pin.IsPresent $probe > "$folder/results.csv" 2> "$folder/environment.log"
            if ($LASTEXITCODE) { Get-Content "$folder/environment.log"; throw 'Benchmark failed' }
        }
    }
    dotnet "$root/Reports/bin/Release/net11.0/Reports.dll" summary $out ($Variants -join ',') ($Framework -join ',') $Profile
    if ($LASTEXITCODE) { throw 'Summary failed' }
} finally {
    Pop-Location
}
