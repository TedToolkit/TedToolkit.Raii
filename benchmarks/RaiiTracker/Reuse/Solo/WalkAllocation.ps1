#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $OutputDirectory).Path
$bin="$out/solo/N54/net11.0/workstation/native"
$dir=(New-Item -Type Directory -Force "$out/walk").FullName
if((Get-FileHash "$bin/Native.exe").Hash -ne (Get-Content "$bin/native.hash")){throw 'Mismatched probe'}
$env:_NT_SYMBOL_PATH=$bin
$env:_NT_ALT_SYMBOL_PATH=''
if(!('SoloDebugger' -as [type])){Add-Type -CompilerOptions /unsafe -Path "$PSScriptRoot/../../Shared/Solo/Debugger.cs"}
$e=[SoloDebugger]::new()
try {
    $e.Launch('"'+$bin+'/Native.exe" workstation "'+$dir+'" count')
    if(!$e.Next()){throw 'First marker'}
    $e.Open("$dir/walk.log")
    $e.Command("uf Native!Variants_TedToolkit_Raii_N54Tracker__Supported")
    $e.Command('bp Native!RhpNewFast ".echo ALLOCATION;ln @rcx;dd @rcx L2;k 12;gc"')
    if(!$e.Next()){throw 'Second marker'}
    $e.Command('bc *')
    $e.Close()
    while($e.Next()){}
}finally{$e.Dispose()}
Get-Content "$dir/walk.log"|Select-String 'Version|RhpNewFast|__Supported\+'|Select-Object -Last 10
