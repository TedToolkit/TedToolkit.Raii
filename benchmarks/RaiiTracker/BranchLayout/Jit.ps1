param([string]$Root,[ValidateSet('P','E')][string]$Core,[switch]$Final,[switch]$Build,[switch]$Trace)
$ErrorActionPreference='Stop'
$hostDir=(New-Item -Type Directory -Force $Root).FullName
$b="$PSScriptRoot/.."
$env:RAII_FIRST_SCREEN=if(!$Final){'1'}else{$null}
$env:DOTNET_TieredCompilation='1'
$env:DOTNET_TC_CallCountingDelayMs='0'
if($Build){
    $env:RAII_ROTATE=if($Final){'1'}else{$null}
    & "$b/Admission/Observe.ps1" $hostDir config
    dotnet build "$b/FirstItem/Native" -c Release --source $hostDir -p:NuGetAudit=false -m:1 -o "$hostDir/host" *> "$hostDir/build.log"
    if($LASTEXITCODE){throw 'JIT host'}
}
$ids=@('Before','Mix52','Mix48','SplitLocal','M4','L2','G5','Legacy','Package')
if($env:RAII_BULK -eq '1'){
    $ids+='Tail'
    if($env:RAII_SUFFIX -eq '1'){
        $ids+='C6Base'
        if(!$Final){$ids+=@(& "$b/ScanDispatch/Policies.ps1")}
    }elseif(!$Final){$ids+=@(& "$b/BulkScan/Policies.ps1")}
}elseif(!$Final){$ids+=@(& "$PSScriptRoot/Policies.ps1")}
$proc=[Diagnostics.Process]::GetCurrentProcess()
$old=$proc.ProcessorAffinity
try{
    # Separate physical cores from the independent AOT runs.
    $mask=if($Core -eq 'P'){0x5500}else{0xF00000}
    $thread=if($Core -eq 'P'){0x100}else{0x100000}
    $proc.ProcessorAffinity=[intptr]$mask
    $blocks=if($Final -and !$Trace){$ids.Count}else{1}
    for($block=0;$block -lt $blocks;$block++){
        foreach($mode in 'server-off','workstation-on','server-on','workstation-off'){
            $gc,$pgo=$mode.Split('-')
            $env:DOTNET_TieredPGO=[int]($pgo -eq 'on')
            $stage=if($Trace){'Trace'}else{$Core}
            $path=(New-Item -Type Directory "$hostDir/$stage/$mode/$block").FullName
            $steps=if($Final){'matched,periods,study'}else{'check,hot,pulse,sift'}
            if($Trace){
                $env:DOTNET_TC_CallCountingDelayMs='40'
                $env:DOTNET_JitDisasm='*Tracker*:*'
                $env:DOTNET_JitStdOutFile="$path/code.txt"
                $steps='trace'
            }
            $order=@(0..($ids.Count-1)|ForEach-Object {$ids[($_+$block)%$ids.Count]})
            $psi=[Diagnostics.ProcessStartInfo]::new('dotnet')
            $psi.UseShellExecute=$false
            $psi.CreateNoWindow=$true
            $psi.RedirectStandardOutput=$true
            foreach($arg in 'exec','--runtimeconfig',"$hostDir/net11.0/$gc/$pgo/blend/mode.json","$hostDir/host/Native.dll",$path,$gc,$pgo,$steps,($order -join ',')){$psi.ArgumentList.Add($arg)}
            $child=[Diagnostics.Process]::Start($psi)
            try{
                ($child.Threads|Sort-Object StartTime|Select-Object -First 1).ProcessorAffinity=[intptr]$thread
                $log=$child.StandardOutput.ReadToEnd()
                $child.WaitForExit()
                $log|Set-Content "$path/run.log"
                if($child.ExitCode -or $log -notmatch "$gc $pgo"){throw "$mode $log"}
            }finally{$child.Dispose()}
            Write-Host "$(Get-Date -Format T) $stage $block $mode"
        }
    }
}finally{
    $proc.ProcessorAffinity=$old
    $env:RAII_FIRST_SCREEN=$env:RAII_ROTATE=$env:DOTNET_JitDisasm=$env:DOTNET_JitStdOutFile=$null
}
