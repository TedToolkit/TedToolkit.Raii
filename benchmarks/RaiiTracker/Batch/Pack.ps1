#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory,[string]$SyncRun)
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot/../../..").Path
$out=(Resolve-Path -LiteralPath $OutputDirectory).Path
$archive=Join-Path $out 'RaiiTracker-Batch.zip'
if($SyncRun){ $SyncRun=(Resolve-Path -LiteralPath $SyncRun).Path }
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
    $patterns=@('Batch.csv','Batch.md','Checks.csv','*.sha256','rebuild.log','official-tests.log',
        'net*/*/*.csv','net*/*/*.log','net*/*/*.env','net*/*/mode.json','net*/*/artifacts/results/*',
        'bin/net*/Batch.dll','pinned/bin/net*/Batch.dll','pinned/*.sha256','pinned/net*/*/Repeat.*',
        'pinned/net*/*/mode.json','assembly/*.asm','assembly/comparison.txt','validation/Current/*','validation/net*/*/*.log')
    foreach($pattern in $patterns){
        foreach($file in Get-ChildItem "$out/$pattern" -File){Add-EvidenceFile $out $file.FullName 'measurements/'}
    }
    if($SyncRun){
        foreach($pattern in '*/net*.dll','*/net*.sha256','bench/*/*/*.log','bench/*/*/results.csv',
                'bench/*/*/*/samples.csv','bench/*/*/*/monitor.csv','bench/*/*/*/environment.log',
                'factories/bench/*/*/results.csv','factories/bench/*/*/environment.log'){
            foreach($file in Get-ChildItem "$SyncRun/$pattern" -File){Add-EvidenceFile $SyncRun $file.FullName 'legacy/'}
        }
    }
} finally { $zip.Dispose() }
Get-Item $archive | Select-Object FullName,Length
