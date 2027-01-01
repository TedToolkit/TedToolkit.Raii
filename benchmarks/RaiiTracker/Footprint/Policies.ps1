if($env:RAII_FOLLOWUP -eq '1'){
    'Slim','SlimJoin','SplitJoin','LoopJoin','ColdJoin'
    return
}
foreach($family in 'A','B','C','D'){
    $count=switch($family){B{6} D{4} default{5}}
    1..$count|ForEach-Object {"$family$_"}
}
51..58|ForEach-Object {"Mix$_"}
