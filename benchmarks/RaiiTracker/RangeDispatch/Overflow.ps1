# The confirmation leader kept the direct overflow call. Test it against both
# controls at all five placements in separate, complete mirrored rotations.
param([string]$Root,[string]$Results,[int]$Jobs=3)
$ErrorActionPreference='Stop'
$env:RAII_FOCUS='1'
$base="$PSScriptRoot/.."
try {
    foreach($pad in 0,4,13,37,73){
        $source=if($pad){"$Root/pad$pad"}else{$Root}
        $path=(New-Item -Type Directory -Force "$Root/overflow$pad/single").Parent.FullName
        $target=(New-Item -Type Directory -Force "$Results/Overflow$pad").FullName
        $ids=@('Before','SplitLocal')
        if($pad){
            $env:RAII_PAD=$pad
            & "$base/CompactRange/Build.ps1" $path -Ids A2,Copy_A2 -Jobs $Jobs -Affinity 0xFA00000
        }else{$ids+='A2'}
        $limit=[DateTime]::UtcNow.AddMinutes(5)
        while(!(Test-Path "$source/single/Copy_SplitLocal/net11.0/workstation/native/verified.txt")){
            if([DateTime]::UtcNow -gt $limit){throw "Missing matched controls $pad"}
            Start-Sleep -Seconds 3
        }
        foreach($id in $ids){
            foreach($image in $id,"Copy_$id"){
                Copy-Item -LiteralPath "$source/single/$image" -Destination "$path/single/$image" -Recurse
            }
        }
        dotnet "$Root/dispatch/Analysis.dll" $path HotRange $target Inspect ''
        if($LASTEXITCODE){throw "Overflow inspect $pad"}
        & "$base/HotRange/Run.ps1" $path Direct @('A2') -Trials 6 -Affinity 0x154500 -ThreadMask 0x4000
        dotnet "$Root/dispatch/Analysis.dll" $path HotRange $target Direct ''
        if($LASTEXITCODE){throw "Overflow ranking $pad"}
    }
}finally{$env:RAII_FOCUS=$env:RAII_PAD=$null}
