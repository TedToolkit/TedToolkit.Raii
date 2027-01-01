#requires -Version 7.2
param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
& "$PSScriptRoot/../../ExitPolicy/Variants/Generate.ps1" $Destination
. "$PSScriptRoot/../Policies.ps1"
$dir=(New-Item -Type Directory -Force "$Destination/AdmissionCost").FullName
$control=(Get-Content "$Destination/ExitPolicy/Exit2Split.g.cs" -Raw).Replace("`r`n","`n")
$begin=$control.IndexOf('    private bool OptimizedRange(')
$end=$control.IndexOf('#pragma warning restore RCS1231',$begin)
if($begin -lt 0 -or $end -le $begin){throw 'Review Exit2Split template'}
$noinline='    [MethodImpl(MethodImplOptions.NoInlining)]'
$source=(Get-Content "$PSScriptRoot/Range.cs.txt" -Raw).Replace("`r`n","`n")
$family=@'
                        if (guard is RaiiGuard)
                        {
                            if (!key.IsCollectible)
                            {
                                if (first is null) first = key;
                                else if (conflict) goto Finish;
                                else conflict = true;
                            }
                        }
                        else if (guard is AsyncRaiiGuard)
                        {
                            if (!key.IsCollectible)
                            {
                                if (second is null) second = key;
                                else if (conflict) goto Finish;
                                else conflict = true;
                            }
                        }
                        else Reject();
'@
$dual=@'
                        if (guard is not RaiiGuard and not AsyncRaiiGuard) Reject();
                        if (!key.IsCollectible)
                        {
                            if (first is null) first = key;
                            else if (second is null) second = key;
                            else if (conflict) goto Finish;
                            else
                            {
                                second = key;
                                conflict = true;
                            }
                        }
'@
foreach($id in $policies){
    if($id -in 'B','C'){continue}
    if($id -eq 'Exit2Split'){
        Copy-Item "$Destination/ExitPolicy/Exit2Split.g.cs" $dir -Force
        continue
    }
    $test=$control.Substring($begin,$end-$begin)
    if($id -eq 'Outline'){
        $test="$noinline`n$test"
    }else{
        $admit=if($id -eq 'Slim'){$family}else{$dual}
        # No lookahead. A third distinct type on item three implies two misses
        # immediately after the seed. ABThenPair instead hits A on item three.
        if($id -in 'Early','EarlyInline','EarlyGate'){
            $admit=$admit.Replace('else if (conflict)', 'else if (index == 3 || conflict)')
        }
        if($id -eq 'Two'){
            $admit=$dual.Substring(0,$dual.IndexOf('else if (conflict)'))+"else goto Finish;`n                        }"
        }
        if($id -eq 'EarlyGate'){
            $admit=$admit.Replace('if (!key.IsCollectible)',"if (second is not null && (index == 3 || conflict)) goto Finish;`n                        if (!key.IsCollectible)").Replace('else if (index == 3 || conflict) goto Finish;','')
        }
        $test=$source.Replace('/* admission */',$admit)
        if($id -eq 'Two'){$test=$test.Replace('                bool conflict = false;', '')}
        if($id -eq 'EarlyInline'){$test=$test.Substring($test.IndexOf('    private bool OptimizedRange'))}
        if($id -eq 'KeysFirst'){
            $i=$test.IndexOf('                    if (RaiiGuard.Plain')
            $j=$test.IndexOf('                    Type key = guard.GetType();')
            $probe=$test.Substring($i,$j-$i)
            $test=$test.Remove($i,$j-$i).Replace($admit,$probe+$admit)
        }
    }
    $text=($control.Substring(0,$begin)+$test.TrimEnd()+"`n`n"+$control.Substring($end)).Replace('Exit2SplitTracker',$id+'Tracker')
    if($text.Contains('/* admission */') -or !$text.Contains("class $($id)Tracker")){throw "Template $id"}
    [IO.File]::WriteAllText("$dir/$id.g.cs",$text)
}
