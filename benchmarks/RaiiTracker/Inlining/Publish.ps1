#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory,[string[]]$Framework=@('net11.0','net10.0','net9.0','net8.0'),
    [string[]]$GCMode=@('workstation','server'),[switch]$Offline,[ValidateSet('Build','Run','All')][string]$Stage='All',
      [string]$ProjectRoot=$PSScriptRoot)
$ErrorActionPreference='Stop'
foreach($tfm in $Framework){
    foreach($mode in $GCMode){
        $dir=(New-Item -Type Directory -Force "$OutputDirectory/$tfm/$mode/native").FullName
        Write-Host "$(Get-Date -Format T) $tfm $mode $Stage"
        if($Stage -ne 'Run'){
            & "$ProjectRoot/../Validation/Publish.ps1" $OutputDirectory -Framework $tfm -Lab -BuildOnly -Server:($mode -eq 'server') -Offline:$Offline -ProjectRoot $ProjectRoot
            $map="$ProjectRoot/Native/obj/Release/$tfm/win-x64/native/Native.map.xml"
            Copy-Item $map "$dir/Native.map.xml"
        }
        if($Stage -ne 'Build'){
            if((Get-FileHash "$dir/Native.exe").Hash -ne (Get-Content "$dir/native.hash")){throw "Different image $tfm $mode"}
            foreach($step in 'Check','Pairs'){
                & "$dir/Native.exe" $step $mode native $dir *> "$dir/$step.log"
                if($LASTEXITCODE){Get-Content "$dir/$step.log" -Tail 10;throw "$step failed for $tfm $mode"}
            }
        }
    }
}
