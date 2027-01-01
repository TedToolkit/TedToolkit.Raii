# C is a pre-typed control and shares B storage.
$policies=@('B','C','K1','K3','I41','L0','L1','L2')
$repeatPolicies=($policies | Where-Object {$_ -ne 'C'}) -join ','
