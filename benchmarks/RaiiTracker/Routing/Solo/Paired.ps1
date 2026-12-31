#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory,[int]$Runs=5,[switch]$Resume,[string]$Lab="$PSScriptRoot/..")
$ErrorActionPreference='Stop'
$out=(Resolve-Path $OutputDirectory).Path
. "$Lab/Policies.ps1"
$ids=@($policies|Where-Object {$_ -ne 'C'})
# Windows may recycle an ASLR placement when many images are launched.
# Pair each unobserved sample immediately with a traced replay of the same file.
foreach($r in 0..($Runs-1)){
    foreach($gc in 'workstation','server'){
        for($i=0;$i -lt $ids.Length;$i++){
            $id=$ids[($i+$r)%$ids.Length]
            $root="$out/solo/$id"
            $bin="$root/net11.0/$gc/native"
            $dir="$root/runs/$gc/$r"
            if($Resume -and (Test-Path "$dir/paired.ok")){continue}
            if((Get-FileHash "$bin/Native.exe").Hash -ne (Get-Content "$bin/native.hash")){throw $bin}
            for($attempt=1;$attempt -le 5;$attempt++){
                if(Test-Path "$dir/phases.csv"){
                    Rename-Item -LiteralPath $dir -NewName "$r-previous-$([guid]::NewGuid().ToString('N').Substring(0,8))"
                }
                $null=New-Item -Type Directory -Force $dir
                $image="$dir/Native.exe"
                Copy-Item "$bin/Native.exe" $image -Force
                & $image $gc $dir measure
                if($LASTEXITCODE){throw $dir}
                try {
                    & "$PSScriptRoot/Trace.ps1" $out -Id $id -Mode native -GCMode $gc -Command cache -Directory "$dir/trace" -Image $image
                }catch{
                    if($attempt -eq 5){throw}
                    Write-Warning "Incomplete trace $dir attempt $attempt $_"
                    continue
                }
                if((Get-Content "$dir/identity.txt") -eq (Get-Content "$dir/trace/identity.txt")){
                    Get-Date -Format o|Set-Content "$dir/paired.ok"
                    break
                }
                Write-Warning "Placement changed $dir attempt $attempt"
                if($attempt -eq 5){throw "Unmatched $dir"}
            }
            if($i%10 -eq 0){Write-Host "$(Get-Date -Format T) $gc $r $id"}
        }
    }
}
& "$PSScriptRoot/../../Shared/Solo/Report.ps1" $out -Lab $Lab -Runs $Runs -MemoryOnly

