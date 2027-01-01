#requires -Version 7.2
param([Parameter(Mandatory)][string]$Root,[int]$Trials=3,[long]$Affinity=0x154500,
      [string]$OutputFile="$PSScriptRoot/Results/Repeat.csv",[string]$HostFolder='bench')
$ErrorActionPreference='Stop'
$out=(Resolve-Path $Root).Path
$env:DOTNET_TC_CallCountingDelayMs='0'
$env:DOTNET_TieredCompilation='1'
$rows=[Collections.Generic.List[string]]::new()
$rows.Add('mode,trial,test,input,pct,bytes')
function Get-Middle([double[]]$Values){
    [array]::Sort($Values)
    ($Values[15]+$Values[16])/2
}
$proc=[Diagnostics.Process]::GetCurrentProcess()
$old=$proc.ProcessorAffinity
try{
    if($Affinity){$proc.ProcessorAffinity=[intptr]$Affinity}
    foreach($trial in 1..$Trials){
        foreach($gc in 'workstation','server'){
            foreach($mode in 'off','on','native'){
                $base="$out/net11.0/$gc/$mode"
                $env:DOTNET_TieredPGO=[int]($mode -eq 'on')
                $dir=(New-Item -Type Directory -Force "$out/repeat/$trial/$gc-$mode").FullName
                if($mode -eq 'native'){
                    & "$base/Native.exe" $dir $gc $mode warm,writers *> "$dir/run.log"
                }else{
                    dotnet exec --runtimeconfig "$base/blend/mode.json" "$out/$HostFolder/Native.dll" $dir $gc $mode warm,writers *> "$dir/run.log"
                }
                if($LASTEXITCODE){throw "Recheck $dir"}
                foreach($test in 'warm','writers'){
                    $groups=Import-Csv "$dir/$test.csv" | Group-Object input
                    if($groups.Count -ne 16){throw "Missing shapes $dir"}
                    $log=0
                    foreach($group in $groups){
                        $a=@($group.Group | Where-Object policy -eq Before)
                        $b=@($group.Group | Where-Object policy -eq Package)
                        if($a.Count -ne 32 -or $b.Count -ne 32){throw 'Missing rounds'}
                        $ratios=for($i=0;$i -lt 32;$i++){
                            if($a[$i].round -ne $b[$i].round){throw 'Unpaired'}
                            [double]$b[$i].ns/[double]$a[$i].ns
                        }
                        $ratio=Get-Middle $ratios
                        $log+=[Math]::Log($ratio)
                        $bytes=if($test -eq 'warm'){Get-Middle $b.bytes}else{''}
                        $rows.Add("$gc-$mode,$trial,$test,$($group.Name),$([Math]::Round(100*($ratio-1),3)),$bytes")
                    }
                    $rows.Add("$gc-$mode,$trial,$test,all,$([Math]::Round(100*([Math]::Exp($log/16)-1),3)),")
                }
            }
        }
    }
    $rows|Set-Content $OutputFile
}finally{$proc.ProcessorAffinity=$old}
