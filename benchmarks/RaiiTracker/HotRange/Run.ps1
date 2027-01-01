#requires -Version 7.2
param([Parameter(Mandatory)][string]$Root,[Parameter(Mandatory)][string]$Stage,
    [string[]]$Candidates,[int]$Trials=2,[long]$Affinity=0xAA1055,[long]$ThreadMask=0x10,
    [switch]$AwaitPublication,[ValidateSet('server','workstation')][string]$OnlyGc)
$ErrorActionPreference='Stop'
if(!($Affinity -band $ThreadMask) -or ($ThreadMask -band ($ThreadMask-1))){throw 'Choose one timing processor'}
$rootPath=(Resolve-Path $Root).Path
$spill=$env:RAII_SPILL -eq '1'
$ids=if($spill){@('Before','M4','L2','G5','Legacy')+$Candidates}else{@('Before','L2','G5','Legacy')+$Candidates}
if($env:RAII_FOOTPRINT -eq '1'){
    $ids=if($env:RAII_FOCUS -eq '1'){@('Before','SplitLocal')+$Candidates}else{@('Before','SplitLocal','M4','L2','G5','Legacy')+$Candidates}
}
if($env:RAII_RANGE -eq '1' -and $env:RAII_FOCUS -ne '1'){
    $ids=@('Before','Mix48','SplitLocal','M4','L2','G5','Legacy')+$Candidates
}
$branch=$env:RAII_BRANCH -eq '1' -and $Stage -match '^[PE]-(Screen|Select|Final|Layout|Check|Resident)(-Repeat)?$'
if($branch){$ids=$Candidates}
if($Stage -eq 'Stress'){$ids=@('Before','Package')}
$ids+=@($ids|ForEach-Object {"Copy_$_"})
# Use a constant length for all process paths. Rotate copies halfway round the order.
$out=(New-Item -ItemType Directory "$rootPath/$Stage" -Force:([bool]$OnlyGc)).FullName
$steps=switch($Stage){
    Screen {'memory,hot'}
    Confirm {'memory,matched'}
    Layout {'memory,matched'}
    default {'memory,matched,solo'}
}
if($branch){
    $steps=switch($Stage.Substring(2).Replace('-Repeat','')){
        Screen {'memory,hot,pulse,sift'}
        Select {'memory,matched,pulse,study'}
        Final {'memory,matched,periods,ship'}
        Layout {'memory,matched,pulse'}
        Check {'memory,matched,study'}
        Resident {'memory'}
    }
}elseif($spill){
    $steps=switch($Stage){
        Screen {'memory,hot,sift'}
        Confirm {'memory,matched,study'}
        Direct {'memory,matched'}
        Production {'memory,matched,ship,lanes'}
        Stress {'stress'}
        default {throw "Unsupported spill stage $Stage"}
    }
}
$proc=[Diagnostics.Process]::GetCurrentProcess()
$old=$proc.ProcessorAffinity
try{
    $proc.ProcessorAffinity=[intptr]$Affinity
    for($i=0;$i -lt $Trials;$i++){
        $order=@($ids)
        if($i%2){[array]::Reverse($order)}
        # Even and odd rotations are paired with their reversal. For a full cycle
        # use the same even rotation twice, once forwards and once backwards.
        $shift=2*[int][Math]::Floor($i/2)
        for($j=0;$j -lt $order.Count;$j++){
            $id=if($i%2){$order[($j+$order.Count-($shift%$order.Count))%$order.Count]}else{$order[($j+$shift)%$order.Count]}
            $collectors=@('server','workstation')
            if(($i+$j)%2){[array]::Reverse($collectors)}
            foreach($gc in $collectors){
                if($OnlyGc -and $gc -ne $OnlyGc){continue}
                $pub="$rootPath/single/$id/net11.0/$gc/native"
                if($AwaitPublication -and ($Stage -eq 'Screen' -or $branch)){
                    $deadline=[DateTime]::UtcNow.AddMinutes(8)
                    while(!(Test-Path "$pub/verified.txt")){
                        if([DateTime]::UtcNow -ge $deadline){throw "Missing publication $pub"}
                        Start-Sleep -Milliseconds 500
                    }
                }
                if((Get-Content "$pub/verified.txt") -ne "$id-$gc"){throw $pub}
                $path=(New-Item -ItemType Directory ("$out/{0:D3}/$gc/{1:D2}" -f $i,$j)).FullName
                $exe="$path/Native.exe"
                Copy-Item -LiteralPath "$pub/Native.exe" -Destination $exe
                $sha=(Get-FileHash -LiteralPath $exe).Hash
                if($sha -ne (Get-Content "$pub/native.hash")){throw 'Image mismatch'}
                $psi=[Diagnostics.ProcessStartInfo]::new($exe)
                $psi.UseShellExecute=$false
                $psi.CreateNoWindow=$true
                $psi.RedirectStandardOutput=$true
                foreach($arg in $path,$gc,'native',$steps,'Package'){$psi.ArgumentList.Add($arg)}
                $child=[Diagnostics.Process]::Start($psi)
                try{
                    $thread=$child.Threads|Sort-Object StartTime|Select-Object -First 1
                    $thread.ProcessorAffinity=[intptr]$ThreadMask
                    $header=$child.StandardOutput.ReadLine()
                    $child.Refresh()
                    $base=$child.MainModule.BaseAddress.ToInt64()
                    $log=$header+[Environment]::NewLine+$child.StandardOutput.ReadToEnd()
                    $child.WaitForExit()
                    $log|Set-Content "$path/run.log"
                    if(!$base -or $child.ExitCode -or $log -notmatch "$gc native"){throw "$id $gc $log"}
                    "$i,$gc,$id,$j,$Affinity,$ThreadMask,$base,$sha"|Set-Content "$path/image.csv"
                }finally{$child.Dispose()}
                Remove-Item -LiteralPath $exe
            }
        }
        Write-Host "$(Get-Date -Format T) $Stage $($i+1)/$Trials"
    }
}finally{$proc.ProcessorAffinity=$old}
