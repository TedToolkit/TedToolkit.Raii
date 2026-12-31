#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $OutputDirectory).Path
$dest=Join-Path $out ("replay-"+[guid]::NewGuid().ToString('N').Substring(0,8))
[IO.Compression.ZipFile]::ExtractToDirectory("$out/RaiiTracker-Reuse.zip",$dest)
$lab="$dest/benchmarks/RaiiTracker/Reuse"
$raw="$dest/measurements"
& "$lab/Solo/Report.ps1" $raw
& "$PSScriptRoot/Repeat.ps1" $raw -AnalyzeOnly
& "$lab/Bench/Confirm.ps1" $raw -AnalyzeOnly
dotnet "$PSScriptRoot/Analysis/bin/Release/net11.0/Analysis.dll" $raw
if($LASTEXITCODE){throw "Analysis replay failed"}
$files=Get-ChildItem "$lab/Results" -File
foreach($f in $files){
    if((Get-FileHash "$raw/$($f.Name)").Hash -ne (Get-FileHash $f).Hash){throw "Replay mismatch $($f.Name)"}
}
foreach($doc in "$lab/README.md","$lab/Results/Report.md"){
    foreach($link in [regex]::Matches((Get-Content $doc -Raw),'\]\(([^)]+)\)')){
        if(!(Test-Path "$(Split-Path $doc)/$($link.Groups[1].Value)")){throw "Broken $link"}
    }
}
"Verified $($files.Count) reports under $dest"
