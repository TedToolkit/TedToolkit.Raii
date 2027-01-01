$counts=@{A=8;B=7;C=6;D=6}
foreach($group in 'A','B','C','D'){1..$counts[$group]|ForEach-Object {"$group$_"}}
69..80|ForEach-Object {"Mix$_"}
