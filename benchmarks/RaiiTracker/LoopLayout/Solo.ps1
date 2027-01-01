#requires -Version 7.2
param([string]$Root,[int]$Jobs=4,[int]$Worker=-1)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $Root).Path
. "$PSScriptRoot/Policies.ps1"
$ids=@($policies | Where-Object {$_ -ne 'C'})
if($Worker -ge 0){
    $group=for($k=$Worker;$k -lt $ids.Length;$k+=$Jobs){$ids[$k]}
    $env:AdaptiveProgram="$out/TransitionHost.cs"
    & "$PSScriptRoot/../Routing/Solo/Build.ps1" $out -Ids $group -Offline -Resume -AllowFoldedCore
    return
}
$source=Get-Content "$PSScriptRoot/../Routing/Solo/Native/Program.cs" -Raw
# The extra trace cases have the exact closed generic types used in Cases.cs.
$cases=Get-Content "$PSScriptRoot/../Admission/Cases.cs" -Raw
$nested=$cases.Substring($cases.IndexOf('private class S1<T>'),$cases.IndexOf('private static RaiiGuard Make<T>')-$cases.IndexOf('private class S1<T>'))
$source=$source.Replace('private static IRaiiGuard Item(', $nested + 'private static IRaiiGuard Item(')
$source=$source.Replace('if (shape.StartsWith("Deep"',@"
if (shape=="ABThenPair") return i==1 ? new S16<long>() : (i%2==0 ? new S16<int>() : new A16());
        if (shape=="Period3") return i%3==1 ? new S16<long>() : new S16<int>();
        if (shape=="Switch16") return i<16 && i%2!=0 ? new S16<long>() : new S16<int>();
        if (shape=="ABCCCC") return i==0 ? new S16<int>() : i==1 ? new S16<long>() : new S16<float>();
        if (shape.StartsWith("Deep"
"@)
$source=$source.Replace('if(!Sequences.Cases.ContainsKey(shape)', 'if(shape is not ("ABThenPair" or "Period3" or "Switch16" or "ABCCCC") && !Sequences.Cases.ContainsKey(shape)')
$source=$source.Replace('"AltDeep","Revert"','"AltDeep","Revert","ABThenPair","Period3","Switch16","ABCCCC"')
if(!$source.Contains('new S16<long>()') -or !$source.Contains('"Revert","ABThenPair"')){throw 'Trace template drift'}
$source=$source.Replace('int width=1,bool trace=false','int width=1,bool trace=false,int api=0').Replace('owner.TrackRange(items);',@'
if(api==0)owner.TrackRange(items);
            else if(api==1){if(!owner.TryTrackRange(items,out _))throw new Exception();}
            else if(!owner.TryTrackRange(items,out var count) || count!=32)throw new Exception();
'@)
$source=$source.Replace('Measure("warm","Blend",1280); Measure("warm","Poly",256);',
'for(int a=0;a<3;a++){Measure("warm","Blend",512,1,false,a); Measure("warm","Poly",320,1,false,a);}')
$source=$source.Replace('if (shape=="Period3")','if (shape=="Recover16") return i<16 ? (i%2==0 ? new S16<int>() : new S16<long>()) : (i%2==0 ? new S16<int>() : new A16());
        if (shape=="Period3")').Replace('if(shape is not ("ABThenPair"', 'if(shape is not ("Recover16" or "ABThenPair"')
$i=$source.IndexOf('foreach(string input in new[]')
$j=$source.IndexOf('return;',$i)
$source=$source.Substring(0,$i)+'for(int a=0;a<3;a++)
                foreach(string input in new[]{"Plain","ABThenPair","Period3","Recover16"})
                    Measure(input,input,1,1,true,a);
            '+$source.Substring($j)

$source|Set-Content "$out/TransitionHost.cs"
$tasks=foreach($i in 0..($Jobs-1)){
    Start-Process pwsh -WindowStyle Hidden -PassThru -ArgumentList "-NoProfile -File `"$PSCommandPath`" -Root `"$out`" -Jobs $Jobs -Worker $i" -RedirectStandardOutput "$out/worker$i.log" -RedirectStandardError "$out/worker$i.err"
}
foreach($job in $tasks){$job.WaitForExit();if($job.ExitCode){throw 'See worker logs'}}
