#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory,[string[]]$Ids,[switch]$Offline,
      [string]$ProjectRoot=$PSScriptRoot)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $OutputDirectory).Path
$oldType=$env:TrackerType
$oldAssembly=$env:MeasuredVariants
try {
    $env:MeasuredVariants="$out/bin/net11.0/Variants.dll"
    . "$ProjectRoot/Policies.ps1"
    if(!$Ids){$Ids=@($policies|Where-Object {$_ -ne "C"})}
    foreach($id in $Ids){
        Write-Host "$(Get-Date -Format T) $id"
        $env:TrackerType=if($id -eq 'B'){'RaiiTracker'}else{$id+'Tracker'}
        $base="$out/images/$id"
        & "$ProjectRoot/../Validation/Publish.ps1" $base -Framework net11.0 -Offline:$Offline -ProjectRoot $ProjectRoot
        $dir="$base/net11.0/Smoke"
        if((Get-Content "$dir/test.log" -Raw).Trim() -ne "$($env:TrackerType) 3"){throw "Stale candidate $id"}
        Copy-Item "$ProjectRoot/Smoke/obj/Release/net11.0/win-x64/native/Smoke.map.xml" "$dir/Smoke.map.xml"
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
