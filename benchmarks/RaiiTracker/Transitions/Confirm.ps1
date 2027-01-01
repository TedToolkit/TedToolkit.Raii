#requires -Version 7.2
param([Parameter(Mandatory)][string]$Root,[switch]$AnalyzeOnly)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $Root).Path
. "$PSScriptRoot/Policies.ps1"
$ids=@($policies|Where-Object {$_ -ne 'C'})
$env:DOTNET_TieredPGO='1'
$env:DOTNET_TieredCompilation='1'
$env:DOTNET_TC_CallCountingDelayMs='0'
$focus='ABThenPair','Plain','DeepPair','Period3','Rotate7','ABCCCC','Recover16','P1x32','P16x32'
$rows=foreach($trial in 0..2){
    foreach($gc in 'workstation','server'){
        $main="$out/net11.0/$gc/on/blend"
        $dir=if(!$trial){$main}else{(New-Item -Type Directory -Force "$out/repeat/$gc/$trial").FullName}
        if($trial -and !$AnalyzeOnly){
            $proc=[Diagnostics.Process]::GetCurrentProcess()
            $mask=$proc.ProcessorAffinity
            try{
                $proc.ProcessorAffinity=[intptr]0x154500
                dotnet exec --runtimeconfig "$main/mode.json" "$out/host/Native.dll" pairs $gc on $dir *> "$dir/repeat.log"
                if($LASTEXITCODE){throw $dir}
            }finally{$proc.ProcessorAffinity=$mask}
        }
        $data=@{}
        foreach($pass in 0,1){
            foreach($line in [IO.File]::ReadLines("$dir/pairs$pass.csv")){
                $name=$line.Substring(0,$line.IndexOf(','))
                if($name -notin $focus){continue}
                $v=$line.Split(',')
                $data["$name.$($v[1])"]+=@([double]$v[3])
            }
        }
        foreach($name in $focus){
            $base=$data["$name.B"]
            foreach($id in $ids){
                $v=$data["$name.$id"]
                if($v.Length -ne 32){throw "Missing $dir/$id/$name"}
                [double[]]$ratios=0..31|ForEach-Object {$v[$_]/$base[$_]}
                [array]::Sort($ratios)
                [pscustomobject]@{gc=$gc;mode='on';trial=$trial;input=$name;policy=$id
                    pct=[math]::Round(50*($ratios[15]+$ratios[16])-100,3)}
            }
        }
    }
}
$rows|Export-Csv "$PSScriptRoot/Results/Repeat.csv" -UseQuotes AsNeeded
