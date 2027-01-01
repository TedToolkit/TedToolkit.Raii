#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $OutputDirectory).Path
$dest=Join-Path $out ("replay-"+[guid]::NewGuid().ToString('N').Substring(0,8))
[IO.Compression.ZipFile]::ExtractToDirectory("$out/RaiiTracker-Routing.zip",$dest)
$lab="$dest/benchmarks/RaiiTracker/Routing"
$raw="$dest/measurements"
& "$PSScriptRoot/Repeat.ps1" $raw -AnalyzeOnly
& "$lab/Bench/Confirm.ps1" $raw -AnalyzeOnly
& "$lab/Bench/Confirm.ps1" $raw -AnalyzeOnly -FinalPass
& "$lab/Solo/Balanced.ps1" $raw -AnalyzeOnly
& "$lab/Control/Extra.ps1" $raw -AnalyzeOnly
& "$lab/Solo/Report.ps1" $raw
& "$lab/Solo/Prime.ps1" $raw -AnalyzeOnly
dotnet "$PSScriptRoot/Counters/bin/Release/net11.0/Counters.dll" $raw *> "$raw/search.log"
if($LASTEXITCODE){throw "Counter replay failed"}
& "$lab/Pilot.ps1" $raw -AnalyzeOnly | Out-Null
Copy-Item "$raw/pilot/Pilot.csv" "$raw/Pilot.csv" -Force
dotnet "$PSScriptRoot/Analysis/bin/Release/net11.0/Analysis.dll" $raw
if($LASTEXITCODE){throw "Analysis replay failed"}
$files=Get-ChildItem "$lab/Results" -File
foreach($f in $files){
    if((Get-FileHash "$raw/$($f.Name)").Hash -ne (Get-FileHash $f).Hash){throw "Replay mismatch $($f.Name)"}
}
foreach($doc in "$lab/README.md","$lab/Results/Report.md"){
    foreach($link in [regex]::Matches((Get-Content $doc -Raw),'\]\(([^)]+)\)')){
        if($link.Groups[1].Value.StartsWith('#')){continue}
        if(!(Test-Path "$(Split-Path $doc)/$($link.Groups[1].Value)")){throw "Broken $link"}
    }
}
"Verified $($files.Count) reports under $dest"



