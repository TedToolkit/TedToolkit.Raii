$policies='B','C','K3','L2','M2','M5',
    'N11','N12','N13','N21','N22','N23','N31','N32','N33','N34',
    'N41','N42','N43','N44','N51','N52','N53','N54',
    'P1','P2','P3','P4','P5','P6'
$repeatPolicies=($policies|Where-Object {$_ -ne 'C'}) -join ','
