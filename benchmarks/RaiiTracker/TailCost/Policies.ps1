# C is reserved for the shared caller generator.
$combinations=[ordered]@{
    X1='A1 B2 B3'
    X2='A1 B2 B3 C3'
    X3='A1 B2 B3 D2'
    X4='A2 B1 C3'
    X5='A1 B1 C1 C2'
    X6='A3 B2 B3 C3'
    X7='D1 C3'
    X8='A1 B2 B3 C1 C3'
}
$policies=@('B','C','Duo','A1','A2','A3','B1','B2','B3','C1','C2','C3','C4','D1','D2')+@($combinations.Keys)
