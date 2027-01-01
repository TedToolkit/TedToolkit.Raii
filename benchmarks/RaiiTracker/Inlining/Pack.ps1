#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory,
      [string]$ProjectRoot=$PSScriptRoot)
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$ProjectRoot/../../..").Path
$out=(Resolve-Path $OutputDirectory).Path
& "$ProjectRoot/Audit.ps1" $out
. "$ProjectRoot/Policies.ps1"
$archive=Join-Path $out "RaiiTracker-$(Split-Path $ProjectRoot -Leaf).zip"
$zip=[IO.Compression.ZipFile]::Open($archive,[IO.Compression.ZipArchiveMode]::Create)
function Add-EvidenceFile([string]$base,[string]$path,[string]$prefix){
    $relative=[IO.Path]::GetRelativePath($base,$path).Replace('\','/')
    if($relative.StartsWith('../')){throw "Unexpected path $relative"}
    [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$path,$prefix+$relative,[IO.Compression.CompressionLevel]::Fastest)
}
try {
    $sources=git -C $root ls-files --cached --others --exclude-standard -- src tests benchmarks .agents/skills/use-raii-guards Directory.Build.props Directory.Packages.props global.json NuGet.Config .editorconfig COPYING COPYING.LESSER README.md TedToolkit.Raii.slnx
    if($LASTEXITCODE){throw 'Cannot enumerate sources'}
    foreach($source in $sources){
        $path=Join-Path $root $source
        if(Test-Path -LiteralPath $path -PathType Leaf){Add-EvidenceFile $root $path ''}
    }
    $patterns=@('*.csv','Report.md','Report.html','*.before','*.hash','compile.log','solution.log','normal.log','Bench-build.log','Transitions.log','Regression.log','reports.log','production.txt',
        'net*/*/*/*/*.csv','net*/*/*/*/*.log','net*/*/*/*/*.env','net*/*/*/*/mode.json','net*/*/*/*/core.asm',
        'net*/*/*/*/diag/Code.env','net*/*/*/*/artifacts/results/*','net*/*/native/*.csv','net*/*/native/*.log','net*/*/native/*.env',
        'net*/*/native/native.hash','net*/*/native/Native.map.xml','net*/x86/off/Check.*',
        'shift*/net*/*/*/*/Shift.csv','shift*/net*/*/*/*/Shift.env','shift*/net*/*/*/*/Shift.log',
        'confirm/net*/*/*/*.csv','confirm/net*/*/*/*.env','confirm/net*/*/*/*.log','confirm/net*/*/*/artifacts/results/*',
        'images/*/net*/Smoke/*.csv','images/*/net*/Smoke/*.log','images/*/net*/Smoke/*.map.xml',
        'alloc-replay/*/*/*/Shift.env','alloc-replay/*/*/*/Shift.csv',
        'writers/net*/*/*/rows.csv','writers/net*/*/*/publish.log','writers/net*/*/*/native.hash','writers/build.log',
        'bin/net*/Fallback.dll','bin/net*/Variants.dll')
    if(Test-Path "$ProjectRoot/Solo/Report.ps1"){
        & "$ProjectRoot/Solo/Report.ps1" $out
        $patterns+=@('solo/*/build.log','solo/*/net11.0/*/native/Native.map.xml','solo/*/net11.0/*/native/native.hash',
            'solo/*/net11.0/*/native/publish.log','solo/*/checks/*/*/*.*',
            'solo/*/runs/*/*/identity.txt','solo/*/runs/*/*/phases.csv','solo/*/runs/*/*/trace/*.*')
    }
    foreach($pattern in $patterns){
        if(Test-Path "$out/$pattern"){
            foreach($file in Get-ChildItem "$out/$pattern" -File){Add-EvidenceFile $out $file.FullName 'measurements/'}
        }
    }
    foreach($tfm in 'net8.0','net9.0','net10.0','net11.0'){
        $generated="$ProjectRoot/obj/Release/$tfm"
        Add-EvidenceFile $generated "$generated/Calls.g.cs" "generated/$tfm/"
        $base="$ProjectRoot/Variants/obj/Release/$tfm/matrix"
        foreach($file in Get-ChildItem "$base/*.g.cs" | Where-Object {
            $_.Name -in 'Entry.g.cs','RaiiGuard.g.cs','AsyncRaiiGuard.g.cs' -or
                ($_.Name -replace '\.g\.cs$','') -in $policies
        }){
            Add-EvidenceFile $base $file.FullName "generated/$tfm/"
        }
    }
}finally{$zip.Dispose()}
Get-Item $archive|Select-Object FullName,Length
