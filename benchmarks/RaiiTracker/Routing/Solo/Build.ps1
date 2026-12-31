#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory,[string[]]$Ids,[switch]$Offline,[switch]$Resume,[switch]$AllowFoldedCore)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $OutputDirectory).Path
. "$PSScriptRoot/../Policies.ps1"
if(!$Ids){$Ids=@($policies|Where-Object {$_ -ne 'C'})}
$oldObj=$env:BaseIntermediateOutputPath
$oldBin=$env:BaseOutputPath
$measured=$env:MeasuredVariants
$tracker=$env:TrackerType
try {
    $env:MeasuredVariants="$out/bin/net11.0/Variants.dll"
    if((Get-FileHash $env:MeasuredVariants).Hash -ne (Get-Content "$out/net11.0.hash")[1]){throw 'Stale binary'}
    foreach($id in $Ids){
        $env:TrackerType=if($id -eq 'B'){'RaiiTracker'}else{$id+'Tracker'}
        $root=(New-Item -ItemType Directory -Force "$out/solo/$id").FullName
        $env:BaseIntermediateOutputPath="$root/obj/"
        $env:BaseOutputPath="$root/bin/"
        $opts=if($Offline){@('--source',$out,'-p:NuGetAudit=false')}
        if(!$Resume -or !(Test-Path "$root/jit/Native.dll")){
            dotnet build "$PSScriptRoot/Native/Native.csproj" -f net11.0 -c Release -m:1 -o "$root/jit" @opts *> "$root/build.log"
            if($LASTEXITCODE){Get-Content "$root/build.log" -Tail 12;throw $id}
            if((Get-FileHash "$root/jit/Variants.dll").Hash -ne (Get-Content "$out/net11.0.hash")[1]){throw "JIT $id"}
        }
        foreach($gc in 'workstation','server'){
            $dir="$root/net11.0/$gc/native"
            if($Resume -and (Test-Path "$dir/Native.map.xml")){continue}
            & "$PSScriptRoot/../../Validation/Publish.ps1" $root -Framework net11.0 -ProjectRoot $PSScriptRoot -Lab -BuildOnly -Offline:$Offline -Server:($gc -eq 'server')
            Copy-Item "$root/obj/Release/net11.0/win-x64/native/Native.map.xml" "$dir/Native.map.xml"
            # A fully inlined range core has no symbol. Check every tracker root in that case.
            $pattern=if($AllowFoldedCore){'<MethodCode Name="Variants_TedToolkit_Raii_(\w+Tracker)__'}else{'<MethodCode Name="Variants_TedToolkit_Raii_(\w+Tracker)__TryTrackRangeCore"'}
            $types=@(Select-String -Path "$dir/Native.map.xml" -Pattern $pattern | ForEach-Object {$_.Matches[0].Groups[1].Value}|Sort-Object -Unique)
            if($types.Count -ne 1 -or $types[0] -ne $env:TrackerType){throw "AOT $id $gc $types"}
            Write-Host "$(Get-Date -Format T) $id $gc"
        }
    }
}finally{$env:BaseOutputPath=$oldBin;$env:BaseIntermediateOutputPath=$oldObj;$env:TrackerType=$tracker;$env:MeasuredVariants=$measured}

