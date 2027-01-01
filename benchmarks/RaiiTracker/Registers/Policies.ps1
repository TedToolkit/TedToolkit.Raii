foreach($family in 'I','J','K','L'){
    $count=@{I=6;J=5;K=5;L=4}[$family]
    foreach($n in 1..$count){"$family$n"}
}
19..26|ForEach-Object {"Mix$_"}
