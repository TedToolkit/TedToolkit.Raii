#requires -Version 7.2
# Run after a Release solution build. Verify the packaged implementation, independently
# of the combined executable used for the prototype matrix.
param([Parameter(Mandatory)][string]$OutputDirectory,
    [string[]]$Framework=@('net11.0','net10.0','net9.0','net8.0'))
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
$repo=Split-Path (Split-Path $root)
$out=(Resolve-Path $OutputDirectory).Path
$evidence=New-Item -Type Directory -Force "$out/validation"
Push-Location $evidence
try {
    New-Item -ItemType Directory -Force Current | Out-Null
    foreach($tfm in $Framework){
        $expected=(Get-FileHash "$repo/src/TedToolkit.Raii/bin/Release/$tfm/TedToolkit.Raii.dll").Hash
        $expected | Set-Content "Current/$tfm.sha256"
        foreach($gc in 'workstation','server'){
            $cfg="$out/$tfm/$gc/mode.json"
            $folder=(New-Item -ItemType Directory -Force "$tfm/$gc").FullName
            foreach($name in 'Cross','Layout','Stress','SyncChecks'){
                $bin="$root/$name/bin/Release/$tfm"
                if((Get-FileHash "$bin/TedToolkit.Raii.dll").Hash -ne $expected){throw "Stale $bin"}
                $arguments=@('exec','--runtimeconfig',$cfg,"$bin/$name.dll")
                if($name -eq 'Cross'){$arguments+=@('--progress','off')}
                if($name -eq 'Stress'){$arguments+='--batch'}
                if($name -eq 'Layout'){$arguments+=@("Current/$tfm-$gc","$root/Baselines/bin/Release/$tfm/TedToolkit.Raii.dll")}
                if($name -eq 'SyncChecks'){$arguments+=@('Current',$gc)}
                dotnet @arguments *> "$folder/$name.log"
                if($LASTEXITCODE){Get-Content "$folder/$name.log" -Tail 18;throw "$name failed"}
                $x86="${env:ProgramFiles(x86)}/dotnet/dotnet.exe"
                if($IsWindows -and $name -eq 'Layout' -and $gc -eq 'workstation' -and
                    (Test-Path $x86) -and (& $x86 --list-runtimes | Select-String "^Microsoft.NETCore.App $($tfm.Substring(3))\.")){
                    & $x86 @arguments *> "$folder/Layout-x86.log"
                    if($LASTEXITCODE){throw 'x86 layout failed'}
                }
            }
            if(!(Select-String -Quiet 'skipped: 0' "$folder/Cross.log")){throw "Skipped tests in $folder"}
            Write-Host "$tfm $gc verified"
        }
    }
} finally { Pop-Location }
