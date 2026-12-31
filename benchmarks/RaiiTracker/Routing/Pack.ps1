#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $OutputDirectory).Path
$root=(Resolve-Path "$PSScriptRoot/../../..").Path
. "$PSScriptRoot/Policies.ps1"
$archive=Join-Path $out 'RaiiTracker-Routing.zip'
$zip=[IO.Compression.ZipFile]::Open($archive,[IO.Compression.ZipArchiveMode]::Create)
function Add-StudyFile([string]$base,[string]$path,[string]$prefix){
    $key=[IO.Path]::GetRelativePath($base,$path).Replace('\','/')
    if($key.StartsWith('../')){throw "Unexpected path $key"}
    [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$path,$prefix+$key,[IO.Compression.CompressionLevel]::Fastest)
}
try {
    $sources=git -C $root ls-files --cached --others --exclude-standard -- src tests benchmarks Directory.Build.props Directory.Packages.props global.json NuGet.Config .editorconfig COPYING COPYING.LESSER README.md TedToolkit.Raii.slnx
    if($LASTEXITCODE){throw 'Source enumeration'}
    foreach($source in $sources){
        $path=Join-Path $root $source
        if(Test-Path -LiteralPath $path -PathType Leaf){Add-StudyFile $root $path ''}
    }
    foreach($tfm in 'net8.0','net9.0','net10.0','net11.0'){
        $base="$PSScriptRoot/Variants/obj/Release/$tfm/matrix"
        foreach($file in Get-ChildItem "$base/*.g.cs","$base/Adaptive/T4.g.cs","$base/Routing/*.g.cs"){
            if($file.Name -in 'RaiiGuard.g.cs','AsyncRaiiGuard.g.cs','Entry.g.cs','Walk.g.cs' -or ($file.Name -replace '\.g\.cs$','') -in $policies){
                Add-StudyFile $base $file.FullName "generated/$tfm/"
            }
        }
        $controls="$PSScriptRoot/Control/Variants/obj/Release/$tfm/matrix/Control"
        foreach($file in Get-ChildItem "$controls/*.g.cs"){Add-StudyFile $controls $file.FullName "generated/$tfm/Control/"}
        Add-StudyFile "$PSScriptRoot/obj/Release/$tfm" "$PSScriptRoot/obj/Release/$tfm/Calls.g.cs" "generated/$tfm/"
    }
    $base="$PSScriptRoot/Counters/obj/Release/net11.0/matrix/count"
    foreach($file in Get-ChildItem "$base/*.cs"){Add-StudyFile $base $file.FullName 'generated/counters/'}
    # No toolchain, copies of the runtime, symbol files or user profile data.
    $patterns=@('*.csv','Report.md','control/net*/*/*/blend/*.csv','control/net*/*/*/blend/*.env','control/net*/*/*/blend/*.log',
        'control/net*/*/native/*.csv','control/net*/*/native/*.env','control/net*/*/native/*.log','control/net*/*/native/Native.map.xml',
        'control/writers/net11.0/*/*/*.csv','control/writers/net11.0/*/native/native.hash',
        'control/solo/*/net11.0/*/native/Native.map.xml','control/solo/*/net11.0/*/native/native.hash',
        'control/solo/*/checks/*/*/*.*','control/solo/*/runs/*/*/paired.ok','control/solo/*/runs/*/*/identity.txt',
        'control/solo/*/runs/*/*/phases.csv','control/solo/*/runs/*/*/trace/*.*',
        'control/*.hash','control/net*/*/native/native.hash','solo/*/runs/*/*/trace-duplicate/*.*','Report.html','*.before','*.hash','*.log','production.txt','balanced/*/*/*/identity.txt','balanced/*/*/*/phases.csv','pilot/*.csv','pilot/*.hash','pilot/net11.0/*/*/blend/*.csv','pilot/net11.0/*/*/blend/*.env','writers/net11.0/*/*/*.csv',
        'bin/net*/Fallback.dll','bin/net*/Variants.dll',
        'net*/x86/off/Check.*','net*/*/*/blend/*.csv','net*/*/*/blend/*.env','net*/*/*/blend/*.log',
        'net*/*/*/blend/mode.json','net*/*/*/blend/artifacts/results/*','net*/*/*/blend/rss/*/resident.csv',
        'net*/*/native/*.csv','net*/*/native/*.env','net*/*/native/*.log','net*/*/native/native.hash',
        'net*/*/native/Native.map.xml','net*/*/native/rss/*/resident.csv',
        'shift*/net*/*/*/*/Shift.csv','shift*/net*/*/*/*/Shift.env','shift*/net*/*/*/*/Shift.log',
        'repeat/net*/*/*/blend/*.csv','repeat/net*/*/*/blend/*.log','repeat/net*/*/*/blend/*.env',
        'repeat/net*/*/native/*.csv','repeat/net*/*/native/*.log','repeat/net*/*/native/*.env',
        'serial/net*/*/*/blend/*.csv','serial/net*/*/*/blend/*.log','serial/net*/*/*/blend/artifacts/results/*','confirm/net*/*/*/blend/*.csv','confirm/net*/*/*/blend/*.log','confirm/net*/*/*/blend/artifacts/results/*',
        'prime/Control.cs','prime/solo/*/*/*/*/phases.csv','prime/solo/*/*/*/*/identity.txt',
        'prime/solo/*/net11.0/*/native/native.hash','writers/build.log','writers/net11.0/*/native/native.hash',
        'solo/*/build.log','solo/*/net11.0/*/native/header.bin','solo/*/net11.0/*/native/Native.map.xml','solo/*/net11.0/*/native/native.hash',
        'solo/*/net11.0/*/native/publish.log','solo/*/checks/*/*/*.*',
        'solo/*/runs/*/*/paired.ok','solo/*/runs/*/*/identity.txt','solo/*/runs/*/*/phases.csv','solo/*/runs/*/*/trace/*.*')
    # Traverse only matching path components. Avoid touching obj trees with tens
    # of thousands of compiler outputs for each sample-pattern expansion.
    function Add-Matching([string]$folder,[string[]]$patterns) {
        foreach($pat in ($patterns|Where-Object {!$_.Contains('/')})){
            foreach($path in [IO.Directory]::EnumerateFiles($folder,$pat)){
                Add-StudyFile $out $path 'measurements/'
            }
        }
        foreach($group in ($patterns|Where-Object {$_.Contains('/')}|Group-Object {$_.Split('/')[0]})){
            $parts=[string[]]($group.Group|ForEach-Object {$_.Substring($_.IndexOf('/')+1)})
            foreach($sub in [IO.Directory]::EnumerateDirectories($folder,$group.Name)){
                Add-Matching $sub $parts
            }
        }
    }
    Add-Matching $out $patterns
}finally{$zip.Dispose()}
Get-Item $archive|Select-Object FullName,Length



