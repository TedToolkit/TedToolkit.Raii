$policies='B','C','L2','N42','P3','T4','N13',
    'U1','U2','U3','V1','V2','V3','V4','V5','W1','W2','W3','W4','W5',
    'X1','X2','X3','Y1','Y2','Y3','Y4','Y5','Y6','Y7','Y8','Y9','Y10'
$repeatPolicies=($policies|Where-Object {$_ -ne 'C'}) -join ','
