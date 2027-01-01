param([Parameter(Mandatory)][string]$Root,[Parameter(Mandatory)][string]$Winner,
    [string]$Results="$PSScriptRoot/Results")
$ErrorActionPreference='Stop'
$rows=foreach($gc in 'server','workstation'){
    $ids=@('Before','SplitLocal','M4','G5','Legacy','L2',$Winner,'Package')
    if($env:RAII_RANGE -eq '1'){$ids+='Mix48'}
    if($env:RAII_BRANCH -eq '1'){$ids+='Mix52'}
    if($env:RAII_BULK -eq '1'){$ids+='Tail'}
    if($env:RAII_SUFFIX -eq '1'){$ids+='C6Base'}
    foreach($id in $ids){
        $file="$id/net11.0/$gc/native/tracker.txt"
        $original=Get-Content "$Root/single/$file"
        if(Compare-Object $original (Get-Content "$Root/single/Copy_$file")){throw "Replica $file"}
        if($id -eq 'Package'){
            if(Compare-Object $original (Get-Content "$Root/single/$Winner/net11.0/$gc/native/tracker.txt")){
                throw "Inspect method changes $file"
            }
        }
        foreach($line in $original){
            $method=([xml]$line).MethodCode
            "$gc,$id,$($method.Name.Replace('Native_TedToolkit_Raii_PackageTracker_','')),$($method.Length),$($method.Hash)"
        }
    }
}
@('gc,id,method,bytes,ilcHash')+$rows|Set-Content "$Results/Methods.csv"
