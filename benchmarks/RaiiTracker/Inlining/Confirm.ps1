#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory,[int[]]$CPU=@(4),[switch]$BdnOnly,[switch]$ShiftOnly,
      [string]$ProjectRoot=$PSScriptRoot)
$ErrorActionPreference='Stop'
if($ShiftOnly -and $BdnOnly){throw 'Select one or both studies'}
$out=(Resolve-Path $OutputDirectory).Path
. "$ProjectRoot/Policies.ps1"
if(!$BdnOnly){& "$ProjectRoot/Matrix.ps1" $out -Stage Shift -CPU $CPU -Reverse}
if($ShiftOnly){return}
$bin="$ProjectRoot/Bench/bin/Release/net11.0"
if((Get-FileHash "$bin/Variants.dll").Hash -ne (Get-Content "$out/net11.0.hash")[1]){throw 'Bench hash'}
foreach($gc in 'server','workstation'){
    foreach($mode in 'off','on'){
        $dir=(New-Item -Type Directory -Force "$out/confirm/net11.0/$gc/$mode").FullName
        $config="$out/net11.0/$gc/$mode/blend/mode.json"
        $psi=[Diagnostics.ProcessStartInfo]::new()
        $psi.FileName=(Get-Command dotnet).Source
        $psi.UseShellExecute=$false
        $psi.CreateNoWindow=$true
        $psi.RedirectStandardOutput=$true
        $psi.RedirectStandardError=$true
        $psi.Environment['DOTNET_TieredPGO']=[int]($mode -eq 'on')
        $psi.Environment['DOTNET_TieredCompilation']='1'
        $psi.Environment['DOTNET_TC_CallCountingDelayMs']='0'
        $psi.Environment['RAII_SET']=$repeatPolicies
        foreach($v in 'exec','--runtimeconfig',$config,"$bin/Bench.dll",'Bench',$gc,$mode,$dir){$psi.ArgumentList.Add($v)}
        $proc=[Diagnostics.Process]::Start($psi)
        $stdout=$proc.StandardOutput.ReadToEndAsync()
        $stderr=$proc.StandardError.ReadToEndAsync()
        $proc.WaitForExit()
        $stdout.Result+$stderr.Result|Set-Content "$dir/Bench.log"
        if($proc.ExitCode){throw $dir}
        $proc.Dispose()
        Write-Host "$(Get-Date -Format T) $dir"
    }
}
