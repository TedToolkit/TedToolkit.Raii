#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot/../../..").Path
$out=(Resolve-Path $OutputDirectory).Path
& "$PSScriptRoot/Audit.ps1" $out
$archive=Join-Path $out 'RaiiTracker-ProbePolicy.zip'
$zip=[IO.Compression.ZipFile]::Open($archive,[IO.Compression.ZipArchiveMode]::Create)
function Add-EvidenceFile([string]$base,[string]$path,[string]$prefix){
    $relative=[IO.Path]::GetRelativePath($base,$path).Replace('\','/')
    if($relative.StartsWith('../')){throw "Unexpected path $relative"}
    [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$path,$prefix+$relative)
}
try {
    $sources=git -C $root ls-files --cached --others --exclude-standard -- src tests benchmarks .agents/skills/use-raii-guards Directory.Build.props Directory.Packages.props global.json NuGet.Config .editorconfig COPYING COPYING.LESSER README.md TedToolkit.Raii.slnx
    if($LASTEXITCODE){throw 'Cannot enumerate sources'}
    foreach($source in $sources){
        $path=Join-Path $root $source
        if(Test-Path -LiteralPath $path -PathType Leaf){Add-EvidenceFile $root $path ''}
    }
    $patterns=@('*.csv','Report.md','Report.html','*.before','*.hash','compile.log','solution.log','Bench-build.log','Transitions.log','Regression.log','reports.log','production.txt',
        'net*/*/*/*/*.csv','net*/*/*/*/*.log','net*/*/*/*/*.env','net*/*/*/*/mode.json','net*/*/*/*/core.asm',
        'net*/*/*/*/diag/Code.env','net*/*/*/*/artifacts/results/*','net*/*/native/*.csv','net*/*/native/*.log','net*/*/native/*.env',
        'net*/*/native/native.hash','net*/*/native/Native.map.xml','net*/x86/off/Check.*',
        'confirm/net*/*/*/*.csv','confirm/net*/*/*/*.env','confirm/net*/*/*/*.log','confirm/net*/*/*/artifacts/results/*',
        'images/*/net*/Smoke/*.csv','images/*/net*/Smoke/*.log','images/*/net*/Smoke/*.map.xml',
        'bin/net*/Fallback.dll','bin/net*/Variants.dll')
    foreach($pattern in $patterns){
        if(Test-Path "$out/$pattern"){
            foreach($file in Get-ChildItem "$out/$pattern" -File){Add-EvidenceFile $out $file.FullName 'measurements/'}
        }
    }
    foreach($tfm in 'net8.0','net9.0','net10.0','net11.0'){
        $generated="$PSScriptRoot/obj/Release/$tfm"
        Add-EvidenceFile $generated "$generated/Calls.g.cs" "generated/$tfm/"
        $base="$PSScriptRoot/Variants/obj/Release/$tfm/matrix"
        foreach($file in Get-ChildItem "$base/*.g.cs" | Where-Object {$_.Name -match '^(B|BX|Entry|X04|X10|[HZ]\d+|(?:Async)?RaiiGuard)\.g\.cs$'}){
            Add-EvidenceFile $base $file.FullName "generated/$tfm/"
        }
    }
}finally{$zip.Dispose()}
Get-Item $archive|Select-Object FullName,Length
