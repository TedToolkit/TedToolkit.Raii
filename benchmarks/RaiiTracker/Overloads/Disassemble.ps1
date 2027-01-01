#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory,
    [string[]]$Framework=@('net11.0','net10.0','net9.0','net8.0'))
$ErrorActionPreference='Stop'
$out=(Resolve-Path $OutputDirectory).Path
$previous=$env:DOTNET_JitDisasm
$previousFile=$env:DOTNET_JitStdOutFile
try {
    $env:DOTNET_JitDisasm='Direct:* TedToolkit.Raii.D3Extensions:TrackRange *:TryTrackRangeCore *:TryTrackEntriesCore'
    $records=foreach($tfm in $Framework){
        $dir=(New-Item -Type Directory -Force "$out/assembly/$tfm").FullName
        $bin="$out/bin/$tfm"
        if(Compare-Object (Get-FileHash "$bin/Overloads.dll","$bin/Variants.dll").Hash (Get-Content "$out/$tfm.sha256")){throw 'Changed assembly'}
        $env:DOTNET_JitStdOutFile="$dir/registration.asm"
        Set-Content $env:DOTNET_JitStdOutFile '' -NoNewline
        dotnet exec --runtimeconfig "$out/$tfm/workstation/mode.json" "$bin/Overloads.dll" Pairs workstation $dir *> "$dir/diagnostic.log"
        if($LASTEXITCODE){throw "JIT diagnostic failed on $tfm"}
        $asm=Get-Content "$dir/registration.asm" -Raw
        $methods=@{}
        foreach($section in ($asm -split '; Assembly listing for method ')){
            if($section -match '^Direct:(\w+_\w+)\('){
                $name=$Matches[1]
                if($section -notmatch 'Total bytes of code (\d+)'){throw $name}
                $methods[$name]=[pscustomobject]@{
                    tfm=$tfm; caller=$name; machineBytes=[int]$Matches[1]
                    extensionCall=($section -match 'call.*D3Extensions:TrackRange')
                    wrapperConversionCall=($section -match 'call.*RaiiGuardEntry:op_Implicit')
                    rangeCoreCall=($section -match 'call.*TryTrack(Entries|Range)Core')
                }
            }
        }
        if($methods.Count -ne 133){throw "Missing callers on $tfm, found $($methods.Count)"}
        $methods.Values | Sort-Object caller
    }
    $records | Export-Csv "$out/Jit.csv"
} finally {
    $env:DOTNET_JitDisasm=$previous
    $env:DOTNET_JitStdOutFile=$previousFile
}
