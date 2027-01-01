#requires -Version 7.2
param([string]$Root,[switch]$SkipBuild)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $Root).Path
$dir=(New-Item -Type Directory -Force "$out/cost").FullName
$env:MeasuredVariants="$out/bin/net11.0/Variants.dll"
if(!$SkipBuild){
    dotnet build "$PSScriptRoot/Native" -c Release -m:1 -o "$dir/jit" --source $out -p:NuGetAudit=false *> "$dir/build.log"
    if($LASTEXITCODE){throw 'Cost build'}
    foreach($gc in 'workstation','server'){
        & "$PSScriptRoot/../../Validation/Publish.ps1" $dir -Framework net11.0 -Lab -BuildOnly -Offline -Server:($gc -eq 'server') -ProjectRoot $PSScriptRoot
    }
}
$arms='empty','types','admit','token'
$names='base','first','repeat','two','32','512','warm512','plain','plainAsync','warmPlain'
$rows=foreach($gc in 'workstation','server'){
    foreach($mode in 'on','off','native'){
        $env:DOTNET_TieredPGO=[int]($mode -eq 'on')
        foreach($r in 0..4){
            $trial=(New-Item -Type Directory -Force "$dir/$gc/$mode/$r").FullName
            $values=@{}
            foreach($i in 0..3){
                $arm=$arms[($r+$i)%4]
                $file="$trial/$arm.csv"
                if($mode -eq 'native'){
                    & "$dir/net11.0/$gc/native/Native.exe" $gc $mode $arm $file
                }else{
                    dotnet exec --runtimeconfig "$out/net11.0/$gc/$mode/blend/mode.json" "$dir/jit/Native.dll" $gc $mode $arm $file
                }
                if($LASTEXITCODE){throw "$trial/$arm"}
                $values[$arm]=@(Import-Csv $file)
                if($values[$arm].Count -ne $names.Count){throw $trial}
            }
            foreach($arm in $arms){
                $samples=$values[$arm]
                if($mode -eq 'native' -and $samples[0].image -ne $values.empty[0].image){throw "Unmatched AOT placement $trial"}
                foreach($i in 0..($names.Count-1)){
                    $sample=$samples[$i]
                    $base=$values.empty[$i]
                    [pscustomobject]@{gc=$gc;mode=$mode;run=$r;arm=$arm;phase=$names[$i];allocated=$sample.bytes;live=$sample.live
                        extraBytes=([long]$sample.bytes-[long]$base.bytes)
                        extraLive=([long]$sample.live-[long]$samples[0].live-[long]$base.live+[long]$values.empty[0].live)}
                }
            }
        }
    }
}
$rows|Export-Csv "$PSScriptRoot/../Results/TypeCost.csv" -UseQuotes AsNeeded
