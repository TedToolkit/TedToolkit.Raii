$policies=@('B','C','X1','K1','Q1','P4') + @(foreach($group in 'R5','S6','T4','U6','V4','W12'){
    foreach($i in 1..([int]::Parse($group.Substring(1)))){"$($group[0])$i"}
}) + @('U5a','U5b','U5c','U5d')
