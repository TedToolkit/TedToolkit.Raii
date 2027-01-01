param([string]$Results,[string]$Winner='LocalRead')
# The selected helper moved from the benchmark base to the sealed nested type.
# Verify all ILC method hashes separately in Footprint/Methods.ps1. Compare
# every linked range instruction and record each relocated type reference.
$ErrorActionPreference='Stop'
$lines=Get-Content "$Results/Native.asm.txt"
function Get-Range([string]$gc,[string]$id){
    $start=($lines|Select-String "^; $gc $id ").LineNumber
    if(!$start){throw "$gc $id"}
    for($i=$start;$i -lt $lines.Count -and !$lines[$i].StartsWith(';');$i++){$lines[$i]}
}
$changes=foreach($gc in 'server','workstation'){
    $a=@(Get-Range $gc $Winner)
    $b=@(Get-Range $gc Package)
    if($a.Count -ne $b.Count){throw 'Instruction count'}
    for($i=0;$i -lt $a.Count;$i++){
        if($a[$i] -eq $b[$i]){continue}
        $pat='^(\+[0-9A-F]+  lea rcx,\[)([0-9A-F]+)h\]$'
        if($a[$i] -notmatch $pat){throw $a[$i]}
        $prefix=$Matches[1]
        $old=[Convert]::ToInt32($Matches[2],16)
        if($b[$i] -notmatch $pat -or $Matches[1] -ne $prefix){throw $b[$i]}
        $new=[Convert]::ToInt32($Matches[2],16)
        [pscustomobject]@{gc=$gc;offset=$prefix.Split(' ')[0];candidate=$old;package=$new;delta=$new-$old}
    }
}
$changes|Export-Csv "$Results/Relocations.csv" -UseQuotes AsNeeded
