#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot/../../..").Path
$out=(Resolve-Path -LiteralPath $OutputDirectory).Path
$archive=Join-Path $out 'RaiiTracker-Overloads.zip'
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
    $patterns=@('Direct.csv','Direct.md','Checks.csv','Consumers.csv','Jit.csv','*.sha256','production.txt','solution.log',
        'net*/*/*.csv','net*/*/*.log','net*/*/*.env','net*/*/mode.json','net*/*/artifacts/results/*',
        'bin/net*/Overloads.dll','bin/net*/Variants.dll','assembly/net*/*.asm','assembly/net*/diagnostic.log')
    foreach($pattern in $patterns){
        foreach($file in Get-ChildItem "$out/$pattern" -File){Add-EvidenceFile $out $file.FullName 'measurements/'}
    }
    foreach($tfm in 'net8.0','net9.0','net10.0','net11.0'){
        $generated="$PSScriptRoot/obj/Release/$tfm/calls"
        Add-EvidenceFile $generated "$generated/Direct.g.cs" "generated/$tfm/"
    }
} finally { $zip.Dispose() }
Get-Item $archive | Select-Object FullName,Length
