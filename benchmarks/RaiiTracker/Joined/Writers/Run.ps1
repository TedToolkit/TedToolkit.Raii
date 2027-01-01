#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory,[switch]$Offline,[switch]$AnalyzeOnly)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $OutputDirectory).Path
$root="$out/writers"
$lab=(Resolve-Path "$PSScriptRoot/..").Path
. "$lab/Policies.ps1"
$ids=@($policies|Where-Object {$_ -ne 'C'})
function Invoke-Writers {
    $previous=$env:MeasuredVariants
    try {
        $env:MeasuredVariants="$out/bin/net11.0/Variants.dll"
        if((Get-FileHash $env:MeasuredVariants).Hash -ne (Get-Content "$out/net11.0.hash")[1]){throw 'Variant assembly changed'}
        $opts=if($Offline){@('--source',$out,'-p:NuGetAudit=false')}
        New-Item -ItemType Directory -Force $root|Out-Null
        dotnet build "$PSScriptRoot/Native/Native.csproj" -c Release -m:1 @opts *> "$root/build.log"
        if($LASTEXITCODE){Get-Content "$root/build.log" -Tail 12;throw 'Writers build'}
        $exe="$PSScriptRoot/Native/bin/Release/net11.0/Native.dll"
        if((Get-FileHash "$PSScriptRoot/Native/bin/Release/net11.0/Variants.dll").Hash -ne (Get-Content "$out/net11.0.hash")[1]){throw 'Writer assembly mismatch'}
        foreach($gc in 'workstation','server'){
            & "$lab/../Validation/Publish.ps1" $root -Framework net11.0 -Lab -BuildOnly -Server:($gc -eq 'server') -Offline:$Offline -ProjectRoot $PSScriptRoot
        }
        foreach($gc in 'workstation','server'){
            foreach($mode in 'on','off','native'){
                $dir=(New-Item -ItemType Directory -Force "$root/net11.0/$gc/$mode").FullName
                $p=[Diagnostics.ProcessStartInfo]::new()
                $p.UseShellExecute=$false
                $p.CreateNoWindow=$true
                if($mode -eq 'native'){
                    $p.FileName="$dir/Native.exe"
                }else{
                    $p.FileName=(Get-Command dotnet).Source
                    $p.Environment['DOTNET_TieredPGO']=[int]($mode -eq 'on')
                    $p.Environment['DOTNET_TC_CallCountingDelayMs']='0'
                    foreach($arg in 'exec','--runtimeconfig',"$out/net11.0/$gc/$mode/blend/mode.json",$exe){$p.ArgumentList.Add($arg)}
                }
                foreach($arg in $gc,$mode,"$dir/rows.csv"){$p.ArgumentList.Add($arg)}
                $proc=[Diagnostics.Process]::Start($p)
                $proc.WaitForExit()
                if($proc.ExitCode){throw $dir}
                $proc.Dispose()
                Write-Host "$(Get-Date -Format T) $gc $mode"
            }
        }
    } finally { $env:MeasuredVariants=$previous }
}
if(!$AnalyzeOnly){Invoke-Writers}
function Get-Middle([double[]]$Values){
    [Array]::Sort($Values)
    [Math]::Round(($Values[13]+$Values[14])/2,3)
}
$summary=foreach($gc in 'workstation','server'){
    foreach($mode in 'on','off','native'){
        $rows=Import-Csv "$root/net11.0/$gc/$mode/rows.csv"
        if($rows.Count -ne 28*7*$ids.Count){throw "$gc $mode incomplete"}
        $cases=$rows|Group-Object -Property input,policy -AsHashTable -AsString
        foreach($inputName in 'Blend','Plain','State','From','Custom','SyncOnly','AsyncOnly'){
            $baseline=$cases["$inputName, B"]
            foreach($id in $ids){
                $data=$cases["$inputName, $id"]
                if($data.Count -ne 28){throw "$inputName $id"}
                $ratios=for($i=0;$i -lt 28;$i++){
                    $row=$data[$i]
                    if($row.gc -ne $gc -or $row.mode -ne $mode -or [int]$row.round -ne $i -or [double]$row.nsPerBatch -le 0){throw "$inputName $id $i"}
                    100*([double]$row.nsPerBatch/[double]$baseline[$i].nsPerBatch-1)
                }
                [pscustomobject]@{gc=$gc;mode=$mode;input=$inputName;policy=$id
                    nsPerBatch=Get-Middle $data.nsPerBatch
                    pairedVsB=Get-Middle $ratios
                    wins=@($ratios|Where-Object {$_ -lt 0}).Count
                    overlap=@($data|Where-Object overlap -eq 'True').Count}
            }
        }
    }
}
$summary|Export-Csv "$out/Writers.csv"
