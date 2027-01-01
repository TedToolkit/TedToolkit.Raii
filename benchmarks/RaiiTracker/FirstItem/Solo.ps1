#requires -Version 7.2
param([Parameter(Mandatory)][string]$Root,[string[]]$Ids,[int]$Trials=1,[long]$Affinity=0x154500,
      [string]$Stage='Isolated',[string]$ControlRoot=$Root,[int]$StartTrial=1)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $Root).Path
$control=(Resolve-Path $ControlRoot).Path
if(!$Ids){$Ids=@(Get-ChildItem "$out/single" -Directory -Name|Sort-Object)}
$proc=[Diagnostics.Process]::GetCurrentProcess()
$old=$proc.ProcessorAffinity
try{
    if($Affinity){$proc.ProcessorAffinity=[intptr]$Affinity}
    for($i=$StartTrial;$i -le $Trials;$i++){
        $order=@($Ids)
        if($i%2 -eq 0){[array]::Reverse($order)}
        for($j=0;$j -lt $Ids.Count;$j++){
            $id=$order[($j+[int][Math]::Floor(($i-1)/2))%$Ids.Count]
            foreach($gc in 'server','workstation'){
                $source=if($id -eq 'Package'){$out}else{$control}
                $base="$source/single/$id/net11.0/$gc/native"
                if((Get-Content "$base/verified.txt") -ne "$id-$gc"){throw $id}
                $dir=(New-Item -Type Directory -Force "$out/$Stage/$i/$gc/$id").FullName
                & "$base/Native.exe" $dir $gc native memory,solo Package *> "$dir/run.log"
                if($LASTEXITCODE){Get-Content "$dir/run.log" -Tail 8;throw "$i $id $gc"}
            }
            Write-Host "$(Get-Date -Format T) $i $id"
        }
    }
}finally{$proc.ProcessorAffinity=$old}
