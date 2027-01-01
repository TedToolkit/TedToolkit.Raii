param([string]$Root,[string[]]$Names)
$ErrorActionPreference='Stop'
$env:DOTNET_TC_CallCountingDelayMs='40'
$env:DOTNET_TieredCompilation='1'
$env:DOTNET_JitDisasm='*Tracker*:*'
$ids=@('Before','Mix48','SplitLocal','M4','L2','G5','Legacy','Package')+$Names
try {
    foreach($mode in 'server-off','workstation-off','server-on','workstation-on'){
        $gc,$pgo=$mode.Split('-')
        $env:DOTNET_TieredPGO=[int]($pgo -eq 'on')
        $dir=(New-Item -Type Directory -Force "$Root/Jit/Trace/$mode").FullName
        $env:DOTNET_JitStdOutFile="$dir/disasm.txt"
        if(Test-Path $env:DOTNET_JitStdOutFile){Clear-Content $env:DOTNET_JitStdOutFile}
        dotnet exec --runtimeconfig "$Root/Jit/net11.0/$gc/$pgo/blend/mode.json" "$Root/Jit/host/Native.dll" $dir $gc $pgo trace ($ids -join ',') *> "$dir/run.log"
        if($LASTEXITCODE){throw $mode}
    }
}finally{$env:DOTNET_JitDisasm=$env:DOTNET_JitStdOutFile=$null}
