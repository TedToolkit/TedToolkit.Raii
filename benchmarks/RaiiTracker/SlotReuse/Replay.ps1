#requires -Version 7.2
param([Parameter(Mandatory)][string]$Screen,[Parameter(Mandatory)][string]$Final,
      [Parameter(Mandatory)][string]$Balanced,[Parameter(Mandatory)][string]$Winner,
      [Parameter(Mandatory)][string[]]$Shortlist,
      [ValidateSet('Build','Preview','Rank','Confirm','Production','Holdout','Balanced','Shared','Matched','Verify','Evidence')]
      [string[]]$Stages=@('Build','Preview','Rank','Confirm','Production','Holdout','Balanced','Shared','Matched','Verify','Evidence'),
      [string]$Results="$PSScriptRoot/Results",[int]$Jobs=7,[long]$Affinity=0xAA1055,[long]$ThreadMask=0x10)
$ErrorActionPreference='Stop'
$env:RAII_REUSE='1'
$env:RAII_REGISTERS='1'
$first="$PSScriptRoot/../FirstItem"
$compact="$PSScriptRoot/../CompactRange"
$register="$PSScriptRoot/../Registers"
$all=@(& "$PSScriptRoot/Policies.ps1")
$publish=@('Audit','RaceM4','RaceMix31','Before','Twin','Legacy','LegacyTwin','G5','G5Twin')+$all+@($all|ForEach-Object {"Copy_$_"})
$policies='Before,Twin,Legacy,LegacyTwin,G5,G5Twin,Package,Replica'
$dest=(New-Item -ItemType Directory -Force $Results).FullName
foreach($stage in $Stages){
    switch($stage){
        Build { & "$compact/Build.ps1" $Screen -Ids $publish -Jobs $Jobs -Affinity 0xFEABAFF }
        Preview {
            & "$first/Run.ps1" $Screen -FrozenScreen -Stages Build,Trace,Screen
            & "$compact/Report.ps1" $Screen -Results $dest -Stages Screen,Trace
        }
        Rank {
            & "$register/Pairs.ps1" $Screen
            & "$compact/Report.ps1" $Screen -Results $dest -Stages Isolated
        }
        Confirm {
            & "$register/Pairs.ps1" $Screen -Stage Confirm -Candidates $Shortlist -Trials 5
            & "$compact/Report.ps1" $Screen -Results $dest -Stages Confirm
        }
        Production {
            & "$first/Run.ps1" $Final -Stages Build,Trace
            & "$compact/Build.ps1" $Final -Ids Package,Replica
        }
        Holdout {
            foreach($stageName in 'Shipping','Fresh'){
                & "$register/Pairs.ps1" $Final -Stage $stageName -Controls $Screen -Trials 8
            }
            & "$compact/Report.ps1" $Screen $Final -Results $dest -Stages Shipping,Fresh -Winner $Winner
            dotnet "$Screen/analysis/Analysis.dll" $Screen Registers $dest $Final $Winner
            if($LASTEXITCODE){throw 'Machine code mismatch'}
            dotnet "$Screen/analysis/Analysis.dll" $Final Trace "$Final/results"
            if($LASTEXITCODE){throw 'Missing optimized body'}
            Copy-Item "$Final/results/TraceCode.csv" "$dest/ProductionTrace.csv"
        }
        Balanced {
            New-Item -ItemType Directory -Path "$Balanced/single" | Out-Null
            foreach($id in 'Package','Replica'){
                Copy-Item -LiteralPath "$Final/single/$id" -Destination "$Balanced/single/$id" -Recurse
            }
            & "$compact/Dual.ps1" $Balanced -Stage Fresh -Controls $Screen -Trials 16 -Affinity $Affinity -ThreadMask $ThreadMask
            & "$compact/Report.ps1" $Screen $Balanced -Results "$dest/Balanced" -Stages Fresh -ShippingTrials 16
        }
        Shared {
            & "$first/Run.ps1" $Final -Stages Final,Trial1,Trial2,Trial3,Bench -Finalists $policies
            & "$PSScriptRoot/../LifetimeCost/Inspect.ps1" $Final -HostFolder host -ResultsPath $dest -Policies Before,Twin,Package,Replica
            & "$compact/Report.ps1" $Screen $Final -Results $dest -Stages Final,Trials,Bench,Memory
        }
        Matched { & "$PSScriptRoot/MatchedMemory.ps1" $Screen $Final -Results $dest }
        Verify {
            pwsh -NoProfile -File "$compact/Verify.ps1" -Root $Final
            if($LASTEXITCODE){throw 'Regression tests failed'}
        }
        Evidence {
            & "$register/Evidence.ps1" $Final -Results $dest
            & "$PSScriptRoot/Paths.ps1" -Results $dest
            & "$PSScriptRoot/Residency.ps1" -Results $dest
            $logs=foreach($gc in 'workstation','server'){
                $path="$Screen/single/Audit/net11.0/$gc/native"
                $log=Get-Content "$path/check.log"
                if($log -notcontains 'Verified 192 compaction cases' -or $log -notcontains 'Package ok'){throw $gc}
                "$gc,$(Get-Content "$path/native.hash"),192"
            }
            @('gc,sha256,checkedCases')+$logs|Set-Content "$dest/Audit.csv"
            $races=foreach($gc in 'workstation','server'){
                foreach($candidate in 'M4','Mix31'){
                    $path="$Screen/single/Race$candidate/net11.0/$gc/native"
                    $log=Get-Content "$path/check.log"
                    $expected=$candidate -eq 'Mix31'
                    if($log -notcontains "Retry publication -1 to 1, overwrite trapped = $expected, retry passed" -or
                       $log -notcontains 'Package ok'){throw "Expected race result missing for $candidate $gc"}
                    "$gc,$candidate,$(Get-Content "$path/native.hash"),$expected,True"
                }
            }
            @('gc,id,sha256,overwriteTrapped,retryPassed')+$races|Set-Content "$dest/RetryPublication.csv"
        }
    }
}
