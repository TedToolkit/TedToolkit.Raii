#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
. "$PSScriptRoot/Policies.ps1"
$out=(Resolve-Path $OutputDirectory).Path
$code=foreach($tfm in 'net11.0','net8.0'){
    foreach($profile in 'on','off'){
        $parts=(Get-Content "$out/$tfm/workstation/$profile/blend/core.asm" -Raw) -split '; Assembly listing for method '
        foreach($policy in $policies){
            $class=if($policy -in 'B','C'){'RaiiTracker'}else{$policy+'Tracker'}
            $method=if($policy -eq 'C'){'TryTrackEntriesCore'}else{'TryTrackRangeCore'}
            $body=$parts | Where-Object {$_.StartsWith("TedToolkit.Raii.${class}:$method(") -and $_ -match '^[^\n]+\(Tier1\)'}|Select-Object -Last 1
            if(!$body){throw "Missing Tier1 assembly $tfm $profile $policy"}
            $size=[regex]::Match($body,'Total bytes of code (\d+)').Groups[1].Value
            if(!$size){throw "Truncated $tfm $profile $policy"}
            [pscustomobject]@{tfm=$tfm;profile=$profile;policy=$policy;coreBytes=$size
                pgo=if($body -match 'optimized using (\w+) PGO'){$Matches[1]}else{'None'}
                classCalls=[regex]::Matches($body,'call.*ISINSTANCEOFCLASS').Count
                getters=[regex]::Matches($body,'call.*IRaiiGuard:get_IsDisposed').Count
                appendCalls=[regex]::Matches($body,'call.*AppendLiveLocked').Count
                helperCalls=[regex]::Matches($body,'call.*TryTrackLocked').Count}
        }
    }
}
$code|Export-Csv "$out/Jit.csv"
$witness=foreach($tfm in 'net8.0','net9.0','net10.0','net11.0'){
    foreach($profile in 'on','off'){
        $samples=Import-Csv "$out/$tfm/workstation/$profile/blend/Witness.csv"
        if($samples.Count -ne $policies.Length-1){throw "Incomplete witness $tfm $profile"}
        foreach($sample in $samples){
            [pscustomobject]@{tfm=$tfm;profile=$profile;policy=$sample.policy;alive=$sample.alive;attempts=$sample.attempts}
        }
    }
}
$witness|Export-Csv "$out/Witness.csv"
foreach($tfm in 'net8.0','net9.0','net10.0','net11.0'){
    if(Compare-Object (Get-FileHash "$out/bin/$tfm/Fallback.dll","$out/bin/$tfm/Variants.dll").Hash (Get-Content "$out/$tfm.hash")){throw "Changed $tfm"}
    if("$tfm $(Get-Content "$out/$tfm.before")" -notin (Get-Content "$out/production.txt")){throw "Production DLL $tfm"}
}
$transitions=foreach($tfm in 'net8.0','net9.0','net10.0','net11.0'){
    foreach($profile in 'on','off'){
        $data=Import-Csv "$out/$tfm/workstation/$profile/blend/Transitions.csv"
        if($data.Count -ne 110){throw "Incomplete transition samples $tfm $profile"}
        foreach($sample in $data){
            [pscustomobject]@{tfm=$tfm;profile=$profile;policy=$sample.policy;miss=$sample.miss;alive=$sample.alive;attempts=$sample.attempts}
        }
    }
}
$transitions|Export-Csv "$out/Transitions.csv"
