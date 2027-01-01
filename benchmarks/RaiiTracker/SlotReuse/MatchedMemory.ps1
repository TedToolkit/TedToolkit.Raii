#requires -Version 7.2
param([Parameter(Mandatory)][string]$Screen,[Parameter(Mandatory)][string]$Final,
      [string]$Results="$PSScriptRoot/Results",[long]$Affinity=0xF000000)
# The native memory workload includes strings such as the path in the measured heap.
# Give every image and every output folder equal-width numeric names within a GC.
$ErrorActionPreference='Stop'
$controls=(Resolve-Path $Screen).Path
$shipping=(Resolve-Path $Final).Path
$ids='Before','Package','G5','Legacy','Twin','Replica','G5Twin','LegacyTwin'
$process=[Diagnostics.Process]::GetCurrentProcess()
$old=$process.ProcessorAffinity
try{
    $process.ProcessorAffinity=[intptr]$Affinity
    $lines=foreach($gc in 'workstation','server'){
        $slots=foreach($i in 0..7){
            $id=$ids[$i]
            $base=if($id -in 'Package','Replica'){$shipping}else{$controls}
            $dir="$base/single/$id/net11.0/$gc/native"
            $test=(New-Item -Type Directory -Path "$shipping/Matched/$gc/$i").FullName
            Copy-Item -LiteralPath "$dir/Native.exe" -Destination "$test/Native.exe"
            $hash=(Get-FileHash "$test/Native.exe").Hash
            if($hash -ne (Get-Content "$dir/native.hash")){throw "Changed binary $id"}
            [pscustomobject]@{Id=$id;Path=$test;Hash=$hash}
        }
        foreach($trial in 0..7){
            foreach($order in 0..7){
                $slot=$slots[($trial+$order)%8]
                $out=(New-Item -Type Directory -Path "$($slot.Path)/$trial").FullName
                & "$($slot.Path)/Native.exe" $out $gc native memory Package *> "$out/run.log"
                if($LASTEXITCODE -or !(Select-String -Path "$out/run.log" -SimpleMatch "$gc native" -Quiet)){throw $out}
                $sample=(Get-Content "$out/memory.csv").Split(',')
                if($sample[1] -ne 72){throw $out}
                "$gc,$trial,$order,$($slot.Id),$($sample[1..4] -join ','),$($slot.Hash)"
            }
        }
    }
    @('gc,trial,order,id,ownerBytes,heap,workingSet,privateBytes,sha256')+$lines|Set-Content "$Results/MatchedMemory.csv"
}finally{
    $process.ProcessorAffinity=$old
}
