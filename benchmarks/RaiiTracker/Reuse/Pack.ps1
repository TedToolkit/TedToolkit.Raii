#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $OutputDirectory).Path
$root=(Resolve-Path "$PSScriptRoot/../../..").Path
. "$PSScriptRoot/Policies.ps1"
$archive=Join-Path $out 'RaiiTracker-Reuse.zip'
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
        foreach($file in Get-ChildItem "$base/*.g.cs"){
            if($file.Name -in 'RaiiGuard.g.cs','AsyncRaiiGuard.g.cs','Entry.g.cs' -or ($file.Name -replace '\.g\.cs$','') -in $policies){
                Add-StudyFile $base $file.FullName "generated/$tfm/"
            }
        }
        Add-StudyFile "$PSScriptRoot/obj/Release/$tfm" "$PSScriptRoot/obj/Release/$tfm/Calls.g.cs" "generated/$tfm/"
    }
    $base="$PSScriptRoot/Control/Native/obj/Release/net11.0/confirm/chosen"
    foreach($file in Get-ChildItem "$base/*.cs"){Add-StudyFile $base $file.FullName 'generated/preflight/'}
    # No toolchain, copies of the runtime, symbol files or user profile data.
    foreach($pattern in @('*.csv','Report.md','Report.html','*.before','*.hash','*.log','production.txt','walk/*.*',
        'bin/net*/Fallback.dll','bin/net*/Variants.dll',
        'net*/x86/off/Check.*','net*/*/*/blend/*.csv','net*/*/*/blend/*.env','net*/*/*/blend/*.log',
        'net*/*/*/blend/mode.json','net*/*/*/blend/artifacts/results/*','net*/*/*/blend/rss/*/resident.csv',
        'net*/*/native/*.csv','net*/*/native/*.env','net*/*/native/*.log','net*/*/native/native.hash',
        'net*/*/native/Native.map.xml','net*/*/native/rss/*/resident.csv',
        'shift*/net*/*/*/*/Shift.csv','shift*/net*/*/*/*/Shift.env','shift*/net*/*/*/*/Shift.log',
        'repeat/net*/*/*/blend/*.csv','repeat/net*/*/*/blend/*.log','repeat/net*/*/*/blend/*.env',
        'repeat/net*/*/native/*.csv','repeat/net*/*/native/*.log','repeat/net*/*/native/*.env',
        'confirm/net*/*/*/blend/*.csv','confirm/net*/*/*/blend/*.log','confirm/net*/*/*/blend/artifacts/results/*',
        'preflight/build.log','preflight/net*/*/*/blend/*.csv','preflight/net*/*/*/blend/*.log',
        'preflight/net*/*/*/blend/*.env','preflight/net*/*/native/*.csv','preflight/net*/*/native/*.log',
        'preflight/net*/*/native/*.env','preflight/net*/*/native/native.hash','preflight/net*/*/native/Native.map.xml',
        'solo/*/build.log','solo/*/net11.0/*/native/Native.map.xml','solo/*/net11.0/*/native/native.hash',
        'solo/*/net11.0/*/native/publish.log','solo/*/checks/*/*/*.*',
        'solo/*/runs/*/*/identity.txt','solo/*/runs/*/*/phases.csv','solo/*/runs/*/*/trace/*.*')){
        if(Test-Path "$out/$pattern"){
            foreach($file in Get-ChildItem "$out/$pattern" -File){Add-StudyFile $out $file.FullName 'measurements/'}
        }
    }
}finally{$zip.Dispose()}
Get-Item $archive|Select-Object FullName,Length
