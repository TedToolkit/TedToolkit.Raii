#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $OutputDirectory).Path
$rows=foreach($mode in 'on','off'){
    $asm=[IO.File]::ReadAllText("$out/net11.0/workstation/$mode/blend/core.asm")
    foreach($id in 'Raii','K3','L2','M1','M2','M3','M4','M5'){
        $methods=[regex]::Matches($asm,"(?ms)^; Assembly listing for method TedToolkit\.Raii\.${id}Tracker:TryTrackRangeCore\([^\n]+\(Tier1\)\r?\n.*?^; Total bytes of code (\d+)")
        if(!$methods.Count){throw "$id $mode Tier1 assembly missing"}
        $body=$methods[-1].Value
        # Diagnostic for this x64 JIT only. Count pointer-immediate loads immediately
        # compared against the same register's operand. Inspect core.asm to identify types.
        $comparisons=[regex]::Matches($body,'(?im)^ +mov +(?<reg>r\w+), (?<imm>0x[0-9A-F]{9,})\s+cmp +[^,\r\n]+, \k<reg>\s*$')
        $pointers=@($comparisons|ForEach-Object {$_.Groups['imm'].Value})
        [pscustomobject]@{
            mode=$mode
            policy=if($id -eq 'Raii'){'B'}else{$id}
            core=[int]$methods[-1].Groups[1].Value
            pointerComparisons=$pointers.Count
            repeatedImmediates=$pointers.Count-@($pointers|Sort-Object -Unique).Count
            getterCalls=([regex]::Matches($body,'call[^\n]*IRaiiGuard:get_IsDisposed')).Count
            classHelpers=([regex]::Matches($body,'call[^\n]*ISINSTANCEOFCLASS')).Count
            addCalls=([regex]::Matches($body,'call[^\n]*GuardEntries:Add\(')).Count
            appendCalls=([regex]::Matches($body,'call[^\n]*:AppendLiveLocked\(')).Count
            branches=([regex]::Matches($body,'(?m)^ +j(?!mp)\w+ +')).Count
        }
    }
}
$rows|Export-Csv "$out/Disassembly.csv"
$rows
