if($env:RAII_TAIL -eq '1'){
    'FuseCold','FuseOverflow','FuseTail','FuseTailInline'
    return
}
if($env:RAII_FUSE -eq '1'){
    'Fuse','FuseCold','FuseOverflow','FuseCompact'
    return
}
if($env:RAII_DUEL -eq '1'){
    if($env:RAII_INLINE -eq '1'){
        'FuseCold','FuseInline'
        return
    }
    'Mix59','Mix62','Mix64','Mix68','Fuse','FuseCold','FuseCompact','FuseOverflow','A2','A6'
    return
}
foreach($family in 'A','B','C','D'){
    $count=if($family -eq 'A'){6}else{5}
    1..$count|ForEach-Object {"$family$_"}
}
59..68|ForEach-Object {"Mix$_"}
