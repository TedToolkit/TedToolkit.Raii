# IDs Qij stand for Qi.j. Identical controls are compiled separately.
$policies='B','C','L2','N42','P3',
    'Q11','Q12','Q13','Q14','Q15','Q21','Q22','Q23','Q24',
    'Q31','Q32','Q33','Q34','Q35','Q41','Q42','Q43','Q44','Q45',
    'Q51','Q52','Q53','Q54','Q55','R1','R21','R22','R3',
    'R41','R42','R43','R44','R45','R46','S1','S2','S3',
    'T1','T2','T3','T4','T5','T6','T7','T8','T9','T10'
$repeatPolicies=($policies|Where-Object {$_ -ne 'C'}) -join ','
