#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory,[string[]]$Ids=@('B','X04','BX','H15','H22','H26','H31','H33','H44','H52','H53','H34','H42','H51','Z1','Z2','Z3'),[switch]$Offline)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $OutputDirectory).Path
$oldType=$env:TrackerType
$oldAssembly=$env:MeasuredVariants
try {
    $env:MeasuredVariants="$out/bin/net11.0/Variants.dll"
    foreach($id in $Ids){
        $env:TrackerType=if($id -eq 'B'){'RaiiTracker'}else{$id+'Tracker'}
        $base="$out/images/$id"
        & "$PSScriptRoot/../Validation/Publish.ps1" $base -Framework net11.0 -Offline:$Offline -ProjectRoot $PSScriptRoot
        $dir="$base/net11.0/Smoke"
        if((Get-Content "$dir/test.log" -Raw).Trim() -ne "$($env:TrackerType) 3"){throw "Stale candidate $id"}
        Copy-Item "$PSScriptRoot/Smoke/obj/Release/net11.0/win-x64/native/Smoke.map.xml" "$dir/Smoke.map.xml"
        $exe=Get-Item "$dir/Smoke.exe"
        $stream=[IO.BinaryReader]::new($exe.OpenRead())
        try {
            $stream.BaseStream.Position=60
            $offset=$stream.ReadInt32()
            $stream.BaseStream.Position=$offset+28
            $bytes=$stream.ReadUInt32()
            "$id,$($exe.Length),$bytes,$((Get-FileHash $exe).Hash)"|Set-Content "$dir/image.csv"
        }finally{$stream.Dispose()}
    }
}finally{
    $env:MeasuredVariants=$oldAssembly
    $env:TrackerType=$oldType
}
