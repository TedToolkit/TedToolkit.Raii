#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory,[switch]$Offline,[switch]$BuildOnly,[switch]$SkipBuild,[long]$CpuMask=0)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $OutputDirectory).Path
$root="$out/writers"
$lab=(Resolve-Path "$PSScriptRoot/..").Path
. "$lab/Policies.ps1"
$ids=@($policies|Where-Object {$_ -ne 'C'})
function Invoke-Writers {
    $previous=$env:MeasuredVariants
    try {
        if($CpuMask){$hostProcess=[Diagnostics.Process]::GetCurrentProcess();$oldMask=$hostProcess.ProcessorAffinity;$hostProcess.ProcessorAffinity=[intptr]$CpuMask}
        $env:MeasuredVariants="$out/bin/net11.0/Variants.dll"
        if((Get-FileHash $env:MeasuredVariants).Hash -ne (Get-Content "$out/net11.0.hash")[1]){throw 'Variant assembly changed'}
        $opts=if($Offline){@('--source',$out,'-p:NuGetAudit=false')}
        New-Item -ItemType Directory -Force $root|Out-Null
        $exe="$PSScriptRoot/Native/bin/Release/net11.0/Native.dll"
        if(!$SkipBuild){
            dotnet build "$PSScriptRoot/Native/Native.csproj" -c Release -m:1 @opts *> "$root/build.log"
            if($LASTEXITCODE){Get-Content "$root/build.log" -Tail 12;throw 'Writers build'}
            foreach($gc in 'workstation','server'){
                & "$lab/../../Validation/Publish.ps1" $root -Framework net11.0 -Lab -BuildOnly -Server:($gc -eq 'server') -Offline:$Offline -ProjectRoot $PSScriptRoot
            }
        }
        if((Get-FileHash "$PSScriptRoot/Native/bin/Release/net11.0/Variants.dll").Hash -ne (Get-Content "$out/net11.0.hash")[1]){throw 'Writer assembly mismatch'}
        if($BuildOnly){return}
        foreach($gc in 'workstation','server'){
            foreach($mode in 'on','off','native'){
                $dir=(New-Item -ItemType Directory -Force "$root/net11.0/$gc/$mode").FullName
                $p=[Diagnostics.ProcessStartInfo]::new()
                $p.UseShellExecute=$false
                $p.CreateNoWindow=$true
                if($mode -eq 'native'){
                    if((Get-FileHash "$dir/Native.exe").Hash -ne (Get-Content "$dir/native.hash")){throw "Writer image mismatch"}
                    $p.FileName="$dir/Native.exe"
                }else{
                    $p.FileName=(Get-Command dotnet).Source
                    $p.Environment['DOTNET_TieredPGO']=[int]($mode -eq 'on')
                    $p.Environment['DOTNET_TC_CallCountingDelayMs']='0'
                    foreach($arg in 'exec','--runtimeconfig',"$out/net11.0/$gc/$mode/blend/mode.json",$exe){$p.ArgumentList.Add($arg)}
                }
                foreach($arg in $gc,$mode,"$dir/rows.csv","$out/../Search.csv"){$p.ArgumentList.Add($arg)}
                $proc=[Diagnostics.Process]::Start($p)
                $proc.WaitForExit()
                if($proc.ExitCode){throw $dir}
                $proc.Dispose()
                Write-Host "$(Get-Date -Format T) $gc $mode"
            }
        }
    } finally {
        if($CpuMask){$hostProcess.ProcessorAffinity=$oldMask;$hostProcess.Dispose()}
        $env:MeasuredVariants=$previous
    }
}
Invoke-Writers

