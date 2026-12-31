$policies=@('B','C','F2','J8','X1') + @(foreach($group in 'K6','L6','M6','N5','P5','Q8'){
    foreach($i in 1..([int]::Parse($group.Substring(1)))){"$($group[0])$i"}
}) + @('L6b','N3b','Q8b')
