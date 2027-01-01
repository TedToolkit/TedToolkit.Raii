param([Parameter(Mandatory)][string]$Root,[Parameter(Mandatory)][string]$Shipping,
    [string]$Results="$PSScriptRoot/Results/Shipping")
$ErrorActionPreference='Stop'
$rows=foreach($gc in 'server','workstation'){
    foreach($id in 'Before','M4','G5','Legacy','L2','Package'){
        $file="$id/net11.0/$gc/native/tracker.txt"
        $original=Get-Content "$Root/single/$file"
        foreach($copy in $file,"Copy_$file"){
            if(Compare-Object $original (Get-Content "$Shipping/single/$copy")){
                throw "Method mismatch $copy"
            }
        }
        foreach($line in $original){
            $method=([xml]$line).MethodCode
            "$gc,$id,$($method.Name.Replace('Native_TedToolkit_Raii_PackageTracker_','')),$($method.Length),$($method.Hash)"
        }
    }
}
@('gc,id,method,bytes,ilcHash')+$rows|Set-Content "$Results/Methods.csv"
