foreach($family in 'Q','R','S','T'){
    $n=if($family -eq 'T'){4}else{5}
    1..$n|ForEach-Object {"$family$_"}
}
35..42|ForEach-Object {"Mix$_"}
