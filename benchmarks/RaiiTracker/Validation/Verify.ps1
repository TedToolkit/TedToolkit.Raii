#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory,[switch]$Snapshot,[switch]$Fallback)
$ErrorActionPreference='Stop'
$out=(New-Item -ItemType Directory -Force $OutputDirectory).FullName
$root=(Resolve-Path "$PSScriptRoot/../../..").Path
$results=foreach($tfm in 'net8.0','net9.0','net10.0','net11.0'){
    $file="$root/src/TedToolkit.Raii/bin/Release/$tfm/TedToolkit.Raii.dll"
    $hash=(Get-FileHash $file).Hash
    if($Snapshot){
        if(Test-Path "$out/$tfm.before"){throw "Snapshot exists for $tfm"}
        $hash|Set-Content "$out/$tfm.before"
        continue
    }
    $copies="$out/$tfm.before"
    if((Test-Path $copies) -and $hash -ne (Get-Content $copies)){throw "Production changed $tfm"}
    if((Get-FileHash "$PSScriptRoot/../Cross/bin/Release/$tfm/TedToolkit.Raii.dll").Hash -ne $hash){throw "Stale tests $tfm"}
    $x86="${env:ProgramFiles(x86)}/dotnet/dotnet.exe"
    if($IsWindows -and (Test-Path $x86) -and (& $x86 --list-runtimes | Where-Object {$_.StartsWith("Microsoft.NETCore.App "+$tfm.Substring(3)+".")})){
        $dir=(New-Item -ItemType Directory -Force "$out/$tfm/x86/off").FullName
        $config=if($Fallback){"$out/$tfm/workstation/off/blend/mode.json"}else{"$out/$tfm/workstation/off/mode.json"}
        $runner=if($Fallback){"$out/bin/$tfm/Fallback.dll"}else{"$out/bin/$tfm/Validation.dll"}
        $previousPGO=$env:DOTNET_TieredPGO
        $previousTier=$env:DOTNET_TieredCompilation
        try{
            $env:DOTNET_TieredPGO='0'
            $env:DOTNET_TieredCompilation='1'
            & $x86 exec --runtimeconfig $config $runner Check workstation off $dir *> "$dir/Check.log"
            if($LASTEXITCODE){Get-Content "$dir/Check.log" -Tail 10;throw "x86 failed $tfm"}
        }finally{
            $env:DOTNET_TieredPGO=$previousPGO
            $env:DOTNET_TieredCompilation=$previousTier
        }
    }
    "$tfm $hash"
}
if(!$Snapshot){$results|Set-Content "$out/production.txt"; $results}
