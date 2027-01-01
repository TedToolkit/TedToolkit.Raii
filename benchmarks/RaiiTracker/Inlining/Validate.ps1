#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory,[string[]]$Stages=@('Check','Tests','Regression','Events'),[int]$Width=1,
      [string]$ProjectRoot=$PSScriptRoot)
$ErrorActionPreference='Stop'
$lab=$ProjectRoot
$out=(Resolve-Path $OutputDirectory).Path
# Separate pwsh processes prevent job-specific DOTNET_* settings leaking between jobs.
'net11.0','net10.0','net9.0','net8.0'|ForEach-Object -Parallel {
    $ErrorActionPreference='Stop'
    foreach($stage in $using:Stages){
        & pwsh -NoProfile -File "$using:lab/Run.ps1" $using:out -Stage $stage -Framework $_
        if($LASTEXITCODE){throw "$_ $stage"}
    }
} -ThrottleLimit $Width
