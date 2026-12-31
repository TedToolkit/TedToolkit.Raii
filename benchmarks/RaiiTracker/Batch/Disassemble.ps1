#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $OutputDirectory).Path
$dir=(New-Item -Type Directory -Force "$out/assembly").FullName
$cfg="$out/net11.0/workstation/mode.json"
$bin="$out/bin/net11.0/Batch.dll"
if((Get-FileHash $bin).Hash -ne (Get-Content "$out/net11.0.sha256")) {throw 'Assembly changed'}
$previous=$env:DOTNET_JitDisasm
$previousFile=$env:DOTNET_JitStdOutFile
try {
    $env:DOTNET_JitDisasm="*:TryTrackCore *:TryTrackLocked *:TryTrackRangeCore *:TryTrackEntriesCore Experiments:Direct"
    $env:DOTNET_JitStdOutFile="$dir/registration.asm"
    Set-Content $env:DOTNET_JitStdOutFile '' -NoNewline
    # Run the same DLL in a separate process. These diagnostic samples are excluded from reports.
    dotnet exec --runtimeconfig $cfg $bin Pairs workstation $dir
    if($LASTEXITCODE){throw 'Diagnostic run failed'}
    $asm=Get-Content $env:DOTNET_JitStdOutFile -Raw
    foreach($name in 'PreviousTracker:TryTrackCore','RaiiTracker:TryTrackCore','TryTrackEntriesCore','TryTrackRangeCore'){
        if(!$asm.Contains($name)){throw "Missing method $name"}
    }
    $blocks=$asm -split '; Assembly listing for method '
    function Get-TrackInstructions([string]$type) {
        $block=@($blocks | Where-Object { $_.StartsWith("TedToolkit.Raii.${type}:TryTrackCore(") })
        if($block.Count -ne 1){throw "Unexpected registration listings for $type"}
        # Normalize the renamed baseline and runtime dispatch-cell addresses. Retain offsets and all branches.
        ($block[0].Replace('PreviousTracker','RaiiTracker') -split '\r?\n' |
            Where-Object { $_.Trim() -and !$_.StartsWith(';') } |
            ForEach-Object { $_ -replace '0x[0-9A-Fa-f]{10,16}', '<address>' }) -join "`n"
    }
    $same=(Get-TrackInstructions 'PreviousTracker') -ceq (Get-TrackInstructions 'RaiiTracker')
    "Normalized single-registration instructions match: $same" | Tee-Object "$dir/comparison.txt"
    Select-String -Path $env:DOTNET_JitStdOutFile -Pattern 'Assembly listing for|Total bytes of code' | ForEach-Object {$_.Line}
} finally {
    $env:DOTNET_JitDisasm=$previous
    $env:DOTNET_JitStdOutFile=$previousFile
}
