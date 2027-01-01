#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory,[switch]$AnalyzeOnly)
$ErrorActionPreference='Stop'
$root=(New-Item -Type Directory -Force "$OutputDirectory/pilot").FullName
if(!$AnalyzeOnly){
    $previous=$env:RAII_ROUTING_PILOT
    try {
        $env:RAII_ROUTING_PILOT='1'
        & "$PSScriptRoot/Run.ps1" $root -Stage Build -Framework net11.0
    } finally { $env:RAII_ROUTING_PILOT=$previous }
    & "$PSScriptRoot/Run.ps1" $root -Stage Check -Framework net11.0
    & "$PSScriptRoot/Matrix.ps1" $root -Stage Pairs -Framework net11.0 -Modes on,off -CPU 10,12,14,18
    & "$PSScriptRoot/Matrix.ps1" $root -Stage Pairs -Framework net11.0 -Modes on,off -CPU 18,14,12,10 -Reverse
}
# Equal log weight to plain, deep, polymorphic and periodic inputs. Only
# portable shapes are eligible. Y10 in this preliminary assembly is ignored.
$sets=@('Plain','Sync16 Async16 Mixed16','Poly2 Poly4 Poly8 Poly16 Poly32','AB ABC ABCC AABB ABBA ABAC SamePair HTrap HShift')
$keys=@{}
$files=0
foreach($file in Get-ChildItem "$root/net11.0/*/*/blend/Forward.csv","$root/net11.0/*/*/blend/Reverse.csv"){
    $files++
    $m=@{}
    foreach($line in [IO.File]::ReadLines($file.FullName)){
        $x,$id,$r,$ns,$bytes=$line.Split(',')
        if($x -notin ($sets -split ' ')){continue}
        $m["$x/$r/$id"]=[double]$ns
    }
    if($m.Count -ne 18*32*32){throw "Incomplete pilot $file"}
    foreach($key in $m.Keys){
        $x,$r,$id=$key.Split('/')
        $group=0
        while($x -notin $sets[$group].Split(' ')){$group++}
        $bucket="$group/$id"
        $keys[$bucket]+=[Math]::Log($m[$key]/$m["$x/$r/B"])
    }
}
if($files -ne 8){throw "Pilot coverage"}
$rows=foreach($id in 'V1','V2','V3','V4','V5','W1','W2','W3','W4','W5'){
    $values=0..3|ForEach-Object {$keys["$_/$id"]/(8*32*$sets[$_].Split(' ').Length)}
    [pscustomobject]@{shape=$id;score=[Math]::Round(100*([Math]::Exp(($values|Measure-Object -Average).Average)-1),4)}
}
$rows|Sort-Object score|Export-Csv "$root/Pilot.csv"
$rows|Sort-Object score


