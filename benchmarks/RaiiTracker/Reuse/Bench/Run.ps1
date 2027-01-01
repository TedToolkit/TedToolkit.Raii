#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory,[int]$Width=1,[string]$Selection,[int]$Lane=-1)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $OutputDirectory).Path
if($Lane -ge 0){
    if([Environment]::ProcessorCount -ge 24){
        [Diagnostics.Process]::GetCurrentProcess().ProcessorAffinity=[intptr](0x55L -shl (8*($Lane%2)+2))
    }
    $matrix='workstation,on','workstation,off','server,on','server,off'
    $gc,$mode=$matrix[$Lane].Split(',')
    $env:RAII_SET=if($Selection){$Selection}else{$null}
    & "$PSScriptRoot/../Run.ps1" $out -Stage Bench -Framework net11.0 -GCMode $gc -Profile $mode
    return
}
$file=$PSCommandPath
0..1|ForEach-Object -Parallel {
    $ErrorActionPreference='Stop'
    [array]$opts=@()
    if($using:Selection){$opts=@('-Selection',$using:Selection)}
    foreach($i in $_,($_+2)){
        & pwsh -NoProfile -File $using:file $using:out -Lane $i @opts
        if($LASTEXITCODE){throw "BDN lane $i"}
    }
} -ThrottleLimit ([Math]::Min(2,$Width))
