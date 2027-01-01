#requires -Version 7.2
param([Parameter(Mandatory)][string]$ScreenRoot,[string]$FinalRoot,
      [string]$Results="$PSScriptRoot/Results",
      [string[]]$Stages=@('Screen','Trace','Isolated','Confirm','Final','Trials','Shipping','Fresh','Bench','Memory'),
      [int]$ConfirmTrials=5,[int]$ShippingTrials=8,[string]$Winner)
$ErrorActionPreference='Stop'
$screen=(Resolve-Path $ScreenRoot).Path
$final=if($FinalRoot){(Resolve-Path $FinalRoot).Path}else{$screen}
$dest=(New-Item -Type Directory -Force $Results).FullName
$first="$PSScriptRoot/../FirstItem"
$registers=$env:RAII_REGISTERS -eq '1'
dotnet build "$first/Analysis" -c Release --source $screen -p:NuGetAudit=false -m:1 -o "$screen/analysis" -v:q
if($LASTEXITCODE){throw 'Analysis'}
function Get-Middle([double[]]$a){
    [array]::Sort($a)
    ($a[($a.Length-1) -shr 1]+$a[$a.Length -shr 1])/2
}
foreach($stage in $Stages){
    $root=if($stage -in 'Screen','Trace','Isolated','Confirm'){$screen}else{$final}
    if($stage -eq 'Bench'){
        dotnet build "$first/../LifetimeCost/Analysis" -c Release --source $root -p:NuGetAudit=false -m:1 -o "$root/bench-analysis" -v:q
        if($LASTEXITCODE){throw 'Bench analysis'}
        dotnet "$root/bench-analysis/Analysis.dll" $root Bench $dest
        if($LASTEXITCODE){throw 'Bench results'}
        continue
    }
    if($stage -eq 'Memory'){
        $stats=foreach($g in (Import-Csv "$dest/Memory.csv"|Group-Object mode,policy)){
            if($g.Count -ne 7){throw $g.Name}
            $v=$g.Group
            [pscustomobject]@{mode=$v[0].mode;id=$v[0].policy;owner=Get-Middle $v.ownerWithEntries
                heap=Get-Middle $v.heap;workingSet=Get-Middle $v.workingSet;privateBytes=Get-Middle $v.privateBytes}
        }
        $stats|Export-Csv "$dest/MemoryMedian.csv" -UseQuotes AsNeeded
        continue
    }
    dotnet "$screen/analysis/Analysis.dll" $root $stage $dest $screen
    if($LASTEXITCODE){throw $stage}
    if($stage -in 'Isolated','Confirm','Shipping','Fresh','Trials'){
        $count=switch($stage){Isolated{1} Confirm{$ConfirmTrials} Shipping{$ShippingTrials} Fresh{$ShippingTrials} Trials{3}}
        dotnet "$screen/analysis/Analysis.dll" $root Dual $dest $stage $count
        if($LASTEXITCODE){throw "Dual $stage"}
    }
    if($stage -eq 'Fresh' -or ($registers -and $stage -in 'Isolated','Confirm')){
        $images=@(Get-ChildItem "$root/$stage/*/*/*/image.csv"|ForEach-Object {Get-Content $_.FullName})
        if($images.Count -ne @(Import-Csv "$dest/${stage}Memory.csv").Count){throw 'Missing image logs'}
        @('gc,trial,id,order,baseAddress')+$images|Set-Content "$dest/${stage}Images.csv"
        if($registers -and $stage -eq 'Fresh' -and (Test-Path "$dest/ShippingCells.csv")){
            dotnet "$screen/analysis/Analysis.dll" $root Dual $dest Combined ($ShippingTrials*2)
            if($LASTEXITCODE){throw 'Combined'}
        }
    }
    if($stage -eq 'Shipping'){
        if(!$Winner){throw 'Specify the policy implemented in production'}
        $matrix=Import-Csv "$dest/ConfirmMemory.csv"
        $shipping=Import-Csv "$dest/ShippingMemory.csv"
        foreach($mode in 'server-native','workstation-native'){
            $policy=@($matrix|Where-Object {$_.mode -eq $mode -and $_.id -eq $Winner -and $_.trial -eq 1})
            if($policy.Count -ne 1){throw "Unknown $Winner"}
            foreach($row in $shipping|Where-Object {$_.mode -eq $mode -and $_.id -in 'Package','Replica'}){
                if($row.rangeHash -ne $policy[0].rangeHash){throw "Production range differs from $Winner in $mode"}
            }
        }
    }
    if($stage -eq 'Final'){
        $samples=Import-Csv "$dest/FinalChecks.csv"|Where-Object {$_.id -eq 'Package' -and $_.metric -in 'ns','track','dispose','drainedNs' -and $_.vsBeforePct -ne ''}
        $rows=foreach($mode in @('all')+@($samples.mode|Sort-Object -Unique)){
            $cells=if($mode -eq 'all'){$samples}else{$samples|Where-Object mode -eq $mode}
            foreach($g in ($cells|Group-Object workload,metric)){
                $sum=0
                foreach($v in $g.Group.vsBeforePct){$sum+=[Math]::Log(1+$v/100)}
                [pscustomobject]@{mode=$mode;workload=$g.Group[0].workload;metric=$g.Group[0].metric
                    vsBeforePct=[Math]::Round(100*([Math]::Exp($sum/$g.Count)-1),2)}
            }
        }
        if($rows.Count -ne 49){throw 'Incomplete checks'}
        $label=if($env:RAII_SPILL -eq '1'){'vsSplitLocalPct'}elseif($env:RAII_HOT -eq '1'){'vsM4Pct'}elseif($env:RAII_REUSE -eq '1'){'vsL2Pct'}elseif($registers){'vsG5Pct'}else{'vsC4Pct'}
        if($env:RAII_FOOTPRINT -eq '1'){$label='vsMix48Pct'}
        if($env:RAII_RANGE -eq '1'){$label='vsMix52Pct'}
        if($env:RAII_BRANCH -eq '1'){$label='vsFuseTailInlinePct'}
        if($env:RAII_BULK -eq '1'){$label='vsC6ParentPct'}
        if($env:RAII_SUFFIX -eq '1'){$label='vsFirstSyncPct'}
        $rows|Select-Object mode,workload,metric,@{Name=$label;Expression={$_.vsBeforePct}}|Export-Csv "$dest/Checks.csv" -UseQuotes AsNeeded
    }
}
