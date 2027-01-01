$policies=@('B','C','K3','L2','M1','M2','M3','M4','M5')
$repeatPolicies=($policies | Where-Object {$_ -ne 'C'}) -join ','
