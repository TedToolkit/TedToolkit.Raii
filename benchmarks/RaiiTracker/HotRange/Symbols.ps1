# Extract the PDB location while the independent publish still owns the symbol files.
param([string]$Directory)
$ErrorActionPreference='Stop'
$map="$Directory/Native.map.xml"
$pdb="$Directory/Native.pdb"
$bytes=[IO.File]::ReadAllBytes($pdb)
$name='Native_TedToolkit_Raii_PackageTracker__GenericRange'
$i=[Text.Encoding]::Latin1.GetString($bytes).IndexOf($name,[StringComparison]::Ordinal)
$lines=Select-String -LiteralPath $map -Pattern '<MethodCode Name="Native_TedToolkit_Raii_PackageTracker[_][^"]*" Length="(\d+)"'
$range=@($lines|Where-Object {$_.Line.Contains('"'+$name+'"')})
if($i -lt 39 -or $range.Count -ne 1 -or [BitConverter]::ToUInt16($bytes,$i-3) -ne 1 -or
   [BitConverter]::ToInt32($bytes,$i-23) -ne [int]$range[0].Matches[0].Groups[1].Value){throw "Unexpected PDB $Directory"}
$lines.Line | Set-Content "$Directory/tracker.txt"
if($env:RAII_BULK -eq '1'){
    $symbols=[Text.Encoding]::Latin1.GetString($bytes)
    $entries=foreach($line in $lines.Line){
        $method=([xml]$line).MethodCode
        $pos=$symbols.IndexOf($method.Name,[StringComparison]::Ordinal)
        if($pos -ge 39 -and [BitConverter]::ToUInt16($bytes,$pos-3) -eq 1 -and [BitConverter]::ToInt32($bytes,$pos-23) -eq $method.Length){
            "$($method.Name.Replace('Native_TedToolkit_Raii_PackageTracker_','')),$([BitConverter]::ToInt32($bytes,$pos-7)),$($method.Length),$($method.Hash)"
        }
    }
    @('method,offset,bytes,hash')+$entries|Set-Content "$Directory/locations.csv"
}
[BitConverter]::ToInt32($bytes,$i-7) | Set-Content "$Directory/offset.txt"
Remove-Item -LiteralPath $pdb,$map
