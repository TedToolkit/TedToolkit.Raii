#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $OutputDirectory).Path
$rows=foreach($tfm in 'net11.0','net8.0'){
    foreach($profile in 'on','off','flat'){
        if($tfm -eq 'net8.0' -and $profile -eq 'flat'){continue}
        $path="$out/$tfm/workstation/$profile/core.asm"
        $text=Get-Content $path -Raw
        $parts=$text -split '; Assembly listing for method '
        foreach($policy in 'B','C','D4','E1','E21','E22','E23','E3','E5','E6'){
            $name=if($policy -in 'B','C'){'RaiiTracker'}else{$policy+'Tracker'}
            $method=if($policy -in 'C','D4'){'TryTrackEntriesCore'}else{'TryTrackRangeCore'}
            $part=$parts|Where-Object { $_.StartsWith("TedToolkit.Raii.${name}:$method(") -and $_ -match '(?m)^.*\(Tier1\)|^.*\(FullOpts\)' }|Select-Object -Last 1
            if(!$part){throw "No optimized body $policy $profile $tfm"}
            $code=[regex]::Match($part,'Total bytes of code (\d+)').Groups[1].Value
            if(!$code){throw "Incomplete assembly $policy $profile $tfm"}
            [pscustomobject]@{tfm=$tfm;profile=$profile;policy=$policy;bytes=$code
                pgoData=if($part -match 'optimized using (\w+) PGO'){$Matches[1]}else{'None'}
                classCalls=[regex]::Matches($part,'call.*ISINSTANCEOFCLASS').Count
                getTypeCalls=[regex]::Matches($part,'call.*(GetType\(|GETCLASS|GetRuntimeType)').Count
                getterCalls=[regex]::Matches($part,'call.*IRaiiGuard:get_IsDisposed').Count}
        }
    }
}
$rows|Export-Csv "$out/Jit.csv"
$witness=foreach($tfm in 'net11.0','net8.0'){
    foreach($profile in 'on','off','flat'){
        if($tfm -eq 'net8.0' -and $profile -eq 'flat'){continue}
        $samples=Import-Csv "$out/$tfm/workstation/$profile/Witness.csv"
        if($samples.Count -ne 8){throw "Missing witness results $tfm $profile"}
        foreach($sample in $samples){
            [pscustomobject]@{tfm=$tfm;profile=$profile;policy=$sample.policy;alive=$sample.alive;attempts=$sample.attempts}
        }
    }
}
$witness|Export-Csv "$out/Witness.csv"
