#requires -Version 7.2
# Build the solution first. Pass an optional directory of hashes from before the experiment.
param([Parameter(Mandatory)][string]$OutputDirectory,[string]$Baseline)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $OutputDirectory).Path
$root=Split-Path $PSScriptRoot
$lib="$root/../../src/TedToolkit.Raii/bin/Release"
$hashes=foreach($tfm in 'net8.0','net9.0','net10.0','net11.0'){
    $hash=(Get-FileHash "$lib/$tfm/TedToolkit.Raii.dll").Hash
    if($Baseline -and $hash -ne (Get-Content "$Baseline/$tfm.before.sha256")){throw "Changed production DLL $tfm"}
    $cross="$root/Cross/bin/Release/$tfm"
    if((Get-FileHash "$cross/TedToolkit.Raii.dll").Hash -ne $hash){throw 'Outdated Cross build'}
    foreach($gc in 'workstation','server'){
        $dir="$out/$tfm/$gc"
        dotnet exec --runtimeconfig "$dir/mode.json" "$cross/Cross.dll" --progress off *> "$dir/official.log"
        if($LASTEXITCODE -or !(Select-String -Quiet 'skipped: 0' "$dir/official.log")){throw "Tests failed in $dir"}
    }
    $x86="${env:ProgramFiles(x86)}/dotnet/dotnet.exe"
    if($IsWindows -and (Test-Path $x86) -and (& $x86 --list-runtimes | Select-String "^Microsoft.NETCore.App $($tfm.Substring(3))\.")){
        $folder=(New-Item -Type Directory -Force "$out/$tfm/x86").FullName
        & $x86 exec --runtimeconfig "$out/$tfm/workstation/mode.json" "$out/bin/$tfm/Overloads.dll" Check workstation $folder *> "$folder/Check.log"
        if($LASTEXITCODE){Get-Content "$folder/Check.log" -Tail 8;throw "x86 validation failed $tfm"}
    }
    "$tfm $hash"
}
$hashes | Set-Content "$out/production.txt"
$hashes
