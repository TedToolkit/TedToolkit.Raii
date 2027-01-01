param([Parameter(Mandatory)][string]$Root,[Parameter(Mandatory)][string]$Results)
$ErrorActionPreference='Stop'
$rows=foreach($file in Get-ChildItem "$Root/Stress/*/*/*/image.csv"){
    $block,$gc,$id,$position,$rest=(Get-Content $file).Split(',')
    $samples=Import-Csv "$($file.DirectoryName)/stress.csv"
    if($samples.Count -ne 12){throw $file}
    foreach($x in $samples){
        "$block,$gc,$id,$position,$($x.size),$($x.round),$($x.ns),$($x.drainedNs),$($x.bytes),$($x.retained),$($x.workingSet)"
    }
}
@('block,gc,id,position,size,round,ns,drainedNs,bytes,retained,workingSet')+$rows|Set-Content "$Results/Stress.csv"
$data=Import-Csv "$Results/Stress.csv"
if($data.Count -ne 96*12){throw 'Incomplete stress run'}
foreach($group in ($data|Group-Object gc,id,position)){if($group.Count -ne 36){throw $group.Name}}
function Get-Middle([double[]]$Numbers){
    [Array]::Sort($Numbers)
    ($Numbers[($Numbers.Length-1) -shr 1]+$Numbers[$Numbers.Length -shr 1])/2
}
$summary=foreach($group in ($data|Group-Object gc,size)){
    foreach($metric in 'ns','drainedNs','bytes'){
        $ratios=foreach($block in ($group.Group|Group-Object block)){
            $times=@{}
            foreach($sample in ($block.Group|Group-Object id)){
                if($sample.Count -ne 3){throw $sample.Name}
                $times[$sample.Name]=Get-Middle $sample.Group.$metric
            }
            [Math]::Sqrt(($times.Package*$times.Copy_Package)/($times.Before*$times.Copy_Before))
        }
        if($ratios.Count -ne 12){throw $group.Name}
        $wins=@($ratios|Where-Object {$_ -lt 1}).Count
        "$($group.Name.Replace(', ',',')),$metric,$([Math]::Round(100*(Get-Middle $ratios)-100,3)),$wins"
    }
}
@('gc,size,metric,medianPct,wins')+$summary|Set-Content "$Results/StressSummary.csv"
