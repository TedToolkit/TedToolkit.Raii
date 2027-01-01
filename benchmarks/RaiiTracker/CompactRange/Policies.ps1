foreach($f in 'E','F','G','H'){
    $n=@{E=5;F=6;G=5;H=4}[$f]
    foreach($i in 1..$n){"$f$i"}
}
11..18|ForEach-Object {"Mix$_"}
