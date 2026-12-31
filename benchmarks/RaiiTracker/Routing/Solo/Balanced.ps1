#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory,[switch]$AnalyzeOnly)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $OutputDirectory).Path
. "$PSScriptRoot/../Policies.ps1"
$ids=@($policies|Where-Object {$_ -ne 'C'})
# Keep paths and arguments exactly as long for B as for each other candidate.
# Windows retains strings passed on the command line. Never select samples by size.
$records=foreach($r in 0..4){
    foreach($gc in 'workstation','server'){
        for($i=0;$i -lt $ids.Count;$i++){
            $id=$ids[($i+$r)%$ids.Count]
            $dir="$out/balanced/$($id.PadLeft(3,'_'))/$gc/$r"
            $src="$out/solo/$id/net11.0/$gc/native"
            if(!$AnalyzeOnly){
                $null=New-Item -ItemType Directory -Force $dir
                Copy-Item "$src/Native.exe" "$dir/Native.exe" -Force
                if((Get-FileHash "$dir/Native.exe").Hash -ne (Get-Content "$src/native.hash")){throw $dir}
                & "$dir/Native.exe" $gc $dir measure
                if($LASTEXITCODE){throw $dir}
            }
            $identity=(Get-Content "$dir/identity.txt").Split(',')
            $expected=if($id -eq 'B'){'RaiiTracker'}else{$id+'Tracker'}
            if($identity[0] -ne $expected -or $identity[1] -ne $gc -or $identity[3] -ne 'False'){throw $dir}
            $data=Import-Csv "$dir/phases.csv"
            if($data.Count -ne 12){throw $dir}
            foreach($row in $data){
                [pscustomobject]@{gc=$gc;policy=$id;run=$r;phase=$row.phase;managedB=$row.managed;workingKiB=[long]$row.working/1024;privateKiB=[long]$row.private/1024;allocatedB=$row.bytes}
            }
        }
    }
}
$records|Export-Csv "$out/BalancedSamples.csv"
$values=foreach($group in $records|Group-Object gc,policy,phase){
    if($group.Count -ne 5){throw $group.Name}
    $first=$group.Group[0]
    $values=@{gc=$first.gc;policy=$first.policy;phase=$first.phase}
    foreach($field in 'managedB','workingKiB','privateKiB','allocatedB'){
        [long[]]$sorted=$group.Group.$field
        [array]::Sort($sorted)
        $values[$field]=$sorted[2]
        if($field -eq 'managedB'){$values['minB']=$sorted[0];$values['maxB']=$sorted[4]}
    }
    [pscustomobject]$values|Select-Object gc,policy,phase,managedB,minB,maxB,workingKiB,privateKiB,allocatedB
}
$values|Export-Csv "$out/Balanced.csv"
