#requires -Version 7.2
param([switch] $Offline, [switch] $Pin)
$ErrorActionPreference = 'Stop'
$prototypes = (New-Item -Type Directory "$PSScriptRoot/obj/prototypes" -Force).FullName
$out = (New-Item -Type Directory "$PSScriptRoot/../../../output/handle-costs-$(Get-Date -Format yyyyMMdd-HHmmss-fff)").FullName
$src = Get-Content -Raw "$PSScriptRoot/../Baselines/Weak.cs"
# Derive all release-loop experiments from the same unpooled snapshot.
function Write-CaseSource($name, $code) {
    ("#nullable enable" + [Environment]::NewLine + $code.Replace('RaiiTracker',$name)) | Set-Content "$prototypes/$name.cs"
}
Write-CaseSource Previous (Get-Content -Raw "$PSScriptRoot/../Baselines/Hybrid.cs")
function Set-Timer($code) {
    $code.Replace('    private const int INITIAL','    public static long Ticks; private const int INITIAL').Replace('for (var i = 0; i < Count; i++)','var start = System.Diagnostics.Stopwatch.GetTimestamp(); for (var i = 0; i < Count; i++)').Replace('_handles = Array.Empty<','Ticks += System.Diagnostics.Stopwatch.GetTimestamp() - start; _handles = Array.Empty<')
}
Write-CaseSource Untyped $src
Write-CaseSource Timed (Set-Timer $src)
$typed = $src.Replace('GCHandle[]','WeakGCHandle<IRaiiGuard>[]').Replace('Array.Empty<GCHandle>()','Array.Empty<WeakGCHandle<IRaiiGuard>>()').Replace('GCHandle.Alloc(guard, GCHandleType.Weak)','new WeakGCHandle<IRaiiGuard>(guard, trackResurrection: false)').Replace('var guard = (IRaiiGuard?)_handles[index].Target;', '_handles[index].TryGetTarget(out var guard);').Replace('.Free();','.Dispose();')
Write-CaseSource Typed $typed
Write-CaseSource TypedTimed (Set-Timer $typed)
Write-CaseSource SpanLoop ($src.Replace('for (var i = 0; i < Count; i++)','foreach (ref var handle in _handles.AsSpan(0, Math.Max(0,Count)))').Replace('_handles[i].Free();','handle.Free();'))
Write-CaseSource ReverseLoop ($src.Replace('for (var i = 0; i < Count; i++)','for (var i = Count - 1; i >= 0; i--)'))

$extra = if ($Offline) { @('--source', $out, '-p:NuGetAudit=false') } else { @() }
dotnet build "$PSScriptRoot/HandleCosts.csproj" -c Release --disable-build-servers -m:1 -p:GeneratePackageOnBuild=false @extra
if ($LASTEXITCODE) { throw 'Build failed' }
foreach ($mode in 'workstation', 'server') {
    $project = "$PSScriptRoot/bin/Release/net11.0/HandleCosts"
    $config = Get-Content "$project.runtimeconfig.json" -Raw | ConvertFrom-Json -AsHashtable
    $props = $config.runtimeOptions.configProperties
    $props['System.GC.Server'] = $mode -eq 'server'
    $props['System.GC.HeapCount'] = if ($mode -eq 'server') { 4 } else { 1 }
    $props['System.GC.DynamicAdaptationMode'] = 0
    $config | ConvertTo-Json -Depth 20 | Set-Content "$out/$mode.json"
    dotnet exec --runtimeconfig "$out/$mode.json" "$project.dll" 42 $mode $Pin.IsPresent > "$out/$mode.csv" 2> "$out/$mode.log"
    if ($LASTEXITCODE) { Get-Content "$out/$mode.log"; throw 'Handle measurement failed' }
    Import-Csv "$out/$mode.csv" | Group-Object name,phase | ForEach-Object {
        $times = @($_.Group | ForEach-Object { [double]$_.ns } | Sort-Object)
        $mid = $times.Count / 2
        [pscustomobject]@{ GC=$mode; Scenario=$_.Name; MedianNs=($times[$mid-1] + $times[$mid]) / 2 }
    } | Export-Csv "$out/summary.csv" -Append
}
Write-Host "Results in $out"
