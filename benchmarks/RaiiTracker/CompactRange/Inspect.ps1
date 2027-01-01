#requires -Version 7.2
# Verify the actual linked Windows code in addition to ILC's per-method hashes.
param([Parameter(Mandatory)][string]$ScreenRoot,[string]$FinalRoot,[string]$Winner,
      [string]$Results="$PSScriptRoot/Results")
$ErrorActionPreference='Stop'
Add-Type -Path "$ScreenRoot/analysis/Iced.dll"
function Read-Range([string]$folder,[int]$expected){
    $pdb=[IO.File]::ReadAllBytes("$folder/Native.pdb")
    $name='Native_TedToolkit_Raii_PackageTracker__GenericRange'
    $at=[Text.Encoding]::Latin1.GetString($pdb).IndexOf($name,[StringComparison]::Ordinal)
    if($at -lt 39 -or [BitConverter]::ToInt32($pdb,$at-23) -ne $expected -or [BitConverter]::ToUInt16($pdb,$at-3) -ne 1){
        throw "Unexpected S_GPROC32 in $folder"
    }
    $stream=[IO.File]::OpenRead("$folder/Native.exe")
    $pe=[System.Reflection.PortableExecutable.PEReader]::new($stream)
    try{
        $rva=$pe.PEHeaders.SectionHeaders[0].VirtualAddress+[BitConverter]::ToInt32($pdb,$at-7)
        $bytes=[byte[]]$pe.GetSectionData($rva).GetContent(0,$expected)
        $code=[byte[]]$pe.GetSectionData('.text').GetContent()
    }finally{$pe.Dispose();$stream.Dispose()}
    $decoder=[Iced.Intel.Decoder]::Create(64,$bytes)
    $decoder.IP=$rva
    $body=while($decoder.IP -lt $rva+$expected){$decoder.Decode()}
    $branches=@($body|Where-Object FlowControl -eq ConditionalBranch)
    $back=$branches|Where-Object {$_.NearBranchTarget -ge $rva -and $_.NearBranchTarget+80 -lt $_.IP}|Select-Object -First 1
    if(!$back){throw "Missing inner loop in $folder"}
    $inner=@($body|Where-Object {$_.IP -ge $back.NearBranchTarget -and $_.IP -le $back.IP})
    [pscustomobject]@{
        rva=$rva;instructions=$body.Count;conditional=$branches.Count
        loopInstructions=$inner.Count
        stackOps=@($inner|Where-Object {$_.Mnemonic -ne 'Lea' -and $_.MemoryBase -in 'RSP','RBP'}).Count
        rangeSHA256=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
        textBytes=$code.Length;textSHA256=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($code))
    }
}

$screen=(Resolve-Path $ScreenRoot).Path
$stages=@('Isolated')
if($FinalRoot){$final=(Resolve-Path $FinalRoot).Path;$stages+=@('Confirm','Shipping')}
$memory=foreach($stage in $stages){Import-Csv "$Results/${stage}Memory.csv"}
$rows=foreach($group in $memory|Group-Object mode,id){
    $sample=$group.Group[0]
    $id=$sample.id
    $root=if($id -in 'Package','Replica'){$final}else{$screen}
    $gc=$sample.mode.Split('-')[0]
    $folder="$root/single/$id/net11.0/$gc/native"
    if((Get-FileHash "$folder/Native.exe").Hash -ne $sample.sha256){throw "Executable mismatch $id"}
    $range=Read-Range $folder $sample.rangeBytes
    $policy=switch($id){Twin{'Before'} Replica{'Package'} default{$id -replace '^Copy_',''}}
    [pscustomobject]@{gc=$gc;policy=$policy;id=$id;rva=$range.rva;rangeBytes=$sample.rangeBytes;trackerBytes=$sample.trackerBytes
        instructions=$range.instructions;conditional=$range.conditional;loopInstructions=$range.loopInstructions;stackOps=$range.stackOps
        rangeSHA256=$range.rangeSHA256;textBytes=$range.textBytes;textSHA256=$range.textSHA256}
}
foreach($pair in $rows|Group-Object gc,policy){
    if(@($pair.Group.rangeSHA256|Sort-Object -Unique).Count -ne 1){throw "Linked ranges differ for $($pair.Name)"}
}
if($FinalRoot){
    foreach($gc in 'workstation','server'){
        $check=@($rows|Where-Object {$_.gc -eq $gc -and $_.id -in $Winner,'Package'})
        if($check.Count -ne 2 -or $check[0].rangeSHA256 -ne $check[1].rangeSHA256){throw "Linked winner mismatch $gc"}
    }
}
$rows|Export-Csv "$Results/LinkedCode.csv" -UseQuotes AsNeeded
