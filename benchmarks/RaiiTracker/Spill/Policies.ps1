foreach($family in 'U','V','W','X'){
    $n=if($family -eq 'X'){4}else{5}
    1..$n|ForEach-Object {"$family$_"}
}
43..50|ForEach-Object {"Mix$_"}
