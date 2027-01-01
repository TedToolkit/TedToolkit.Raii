#requires -Version 7.2
# Each excerpt starts with the Joined image hash and the matching instrumented Shift.csv row.
$ErrorActionPreference='Stop'
foreach($name in 'L2-132152','I41-132184','L1-132216'){
    $lines=Get-Content "$PSScriptRoot/$name.txt"
    $row=$lines[1] | ConvertFrom-Csv -Header train,input,policy,round,ns,bytes
    $readers=($lines -match '^OBJ ').Count
    $arrays=$lines -match '^ARR '
    if($lines[0] -ne 'B80305A6078E3968DCDD65E3EBC8892C2F3879B1C366654DE2E16FFBFFC6A288' -or
       $arrays.Count -ne 1 -or $arrays[0] -ne 'ARR 4097' -or
       ($lines -match 'CachedInterfaceDispatch_Key__IntPtr>__CreateCacheTable').Count -ne 1 -or
       ($lines -match 'NativeFormat_NativeReader::').Count -ne $readers -or
       ($lines -match '50000000 00000020').Count -ne $readers){throw "Unexpected trace $name"}
    $arrayBytes=24+4097*32
    $total=$arrayBytes+$readers*32
    if($total -ne [int]$row.bytes -or "$($row.policy)-$total" -ne $name){throw "Unexplained bytes in $name"}
    [pscustomobject]@{Policy=$row.policy;ArrayBytes=$arrayBytes;Readers=$readers;TotalBytes=$total}
}
