$counts=@{A=8;B=7;C=8;D=8}
foreach($family in 'A','B','C','D'){1..$counts[$family]|ForEach-Object {"$family$_"}}
81..92|ForEach-Object {"Mix$_"}
