#requires -Version 7.2
param([Parameter(Mandatory)][string]$Root,
      [ValidateSet('Isolated','Confirm','Shipping','Fresh')][string]$Stage='Isolated',
      [string[]]$Candidates,[ValidateRange(1,1000)][int]$Trials=1,[long]$Affinity=0x154500,
      [long]$ThreadMask=0x100,[string]$Controls=$Root,
      [ValidateSet('server','workstation')][string[]]$Collectors=@('server','workstation'))
$ErrorActionPreference='Stop'
$registers=$env:RAII_REGISTERS -eq '1'
if(!$Candidates){
    $list=if($env:RAII_REUSE -eq '1'){"$PSScriptRoot/../SlotReuse/Policies.ps1"}
          elseif($registers){"$PSScriptRoot/../Registers/Policies.ps1"}else{"$PSScriptRoot/Policies.ps1"}
    $Candidates=@(& $list)
}
if(!($ThreadMask -band $Affinity) -or ($ThreadMask -band ($ThreadMask-1))){throw 'Choose a single processor within the process mask'}
$rootPath=(Resolve-Path $Root).Path
$controlPath=(Resolve-Path $Controls).Path
if($Stage -in 'Shipping','Fresh'){
    $ids=@('Before','Package','Legacy','Twin','Replica')
    if($registers){$ids+='LegacyTwin'}
}else{
    $ids=@('Before')+$Candidates+@('Legacy','Twin')+@($Candidates|ForEach-Object {"Copy_$_"})
    if($registers){$ids+='LegacyTwin'}
}
if($env:RAII_REUSE -eq '1'){
    if(!$registers){throw 'Reuse requires RAII_REGISTERS=1'}
    $ids+=@('G5','G5Twin')
}
$newImage=$Stage -eq 'Fresh' -or ($registers -and $Stage -in 'Isolated','Confirm')
$parent=[Diagnostics.Process]::GetCurrentProcess()
$old=$parent.ProcessorAffinity
try{
    $parent.ProcessorAffinity=[intptr]$Affinity
    foreach($i in 1..$Trials){
        $order=@($ids)
        if($i%2 -eq 0){[array]::Reverse($order)}
        foreach($j in 0..($order.Count-1)){
            $id=$order[($j+[int][Math]::Floor(($i-1)/2))%$order.Count]
            $rootForId=if($id -in 'Package','Replica'){$rootPath}else{$controlPath}
            foreach($gc in $Collectors){
                $pub="$rootForId/single/$id/net11.0/$gc/native"
                if((Get-Content "$pub/verified.txt") -ne "$id-$gc"){throw $pub}
                $out=(New-Item -Type Directory "$rootPath/$Stage/$i/$gc/$id").FullName
                $exe="$pub/Native.exe"
                if($newImage){
                    # Preserve file content but give every launch a fresh Windows image.
                    Copy-Item -LiteralPath $exe -Destination "$out/Native.exe"
                    $exe="$out/Native.exe"
                    if((Get-FileHash $exe).Hash -ne (Get-Content "$pub/native.hash")){throw 'Copy mismatch'}
                }
                $psi=[Diagnostics.ProcessStartInfo]::new($exe)
                $psi.UseShellExecute=$false
                $psi.CreateNoWindow=$true
                $psi.RedirectStandardOutput=$true
                foreach($a in $out,$gc,'native','memory,solo','Package'){$psi.ArgumentList.Add($a)}
                $proc=[Diagnostics.Process]::Start($psi)
                try{
                    # The main thread runs the synchronous timing loop after the memory workload.
                    # Leave other cores available for Server GC.
                    $thread=$proc.Threads|Sort-Object StartTime|Select-Object -First 1
                    $thread.ProcessorAffinity=[intptr]$ThreadMask
                    $header=$proc.StandardOutput.ReadLine()
                    if($newImage){
                        $address=$proc.MainModule.BaseAddress.ToInt64()
                        if(!$address){throw 'Missing image address'}
                        "$gc,$i,$id,$j,$address"|Set-Content "$out/image.csv"
                    }
                    $log=$header+[Environment]::NewLine+$proc.StandardOutput.ReadToEnd()
                    $proc.WaitForExit()
                    "$Affinity,$ThreadMask,$($thread.Id),$j",$log|Set-Content "$out/run.log"
                    if($proc.ExitCode -or $log -notmatch "$gc native"){throw "$gc $id $i $log"}
                }finally{$proc.Dispose()}
            }
            Write-Host "$(Get-Date -Format T) $Stage $i $id"
        }
    }
}finally{$parent.ProcessorAffinity=$old}
