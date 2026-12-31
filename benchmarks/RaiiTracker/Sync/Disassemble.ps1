#requires -Version 7.2
# Capture code from the identical binary, outside timed measurements.
param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$out = (Resolve-Path -LiteralPath $OutputDirectory).Path
$previousFilter = $env:DOTNET_JitDisasm
$previousFile = $env:DOTNET_JitStdOutFile
try {
    $env:DOTNET_JitDisasm = 'TedToolkit.Raii.RaiiTracker:TryTrackCore TedToolkit.Raii.RaiiTracker:TrackUnderMonitor TedToolkit.Raii.RaiiTracker:CloseGate'
    foreach ($name in 'Current','CasC','D4') {
        $target = (New-Item -Type Directory "$out/assembly/$name" -Force).FullName
        Copy-Item "$out/tools/net11.0/SyncChecks/*" $target -Force -Recurse
        Copy-Item "$out/$name/net11.0.dll" "$target/TedToolkit.Raii.dll" -Force
        $env:DOTNET_JitStdOutFile = "$target/registration.asm"
        Set-Content $env:DOTNET_JitStdOutFile '' -NoNewline
        dotnet exec --runtimeconfig "$out/bench/workstation/net11.0/mode.json" "$target/SyncChecks.dll" $name workstation > "$target/verify.log"
        if ($LASTEXITCODE -or !(Select-String 'TryTrackCore' $env:DOTNET_JitStdOutFile -Quiet)) { throw "No assembly for $name" }
        Write-Host $name
        Select-String 'Total bytes of code' $env:DOTNET_JitStdOutFile | ForEach-Object Line
    }
} finally {
    $env:DOTNET_JitDisasm = $previousFilter
    $env:DOTNET_JitStdOutFile = $previousFile
}
