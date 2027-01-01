#requires -Version 7.2
param([Parameter(Mandatory)][string]$Root,[int]$Trials=7,[long]$Affinity=0x154500,
      [string]$HostFolder='bench',[string]$ResultsPath="$PSScriptRoot/Results",[string[]]$Policies=@('Before','Package'))
$ErrorActionPreference='Stop'
$out=(Resolve-Path $Root).Path
$env:DOTNET_TC_CallCountingDelayMs='0'
$env:DOTNET_TieredCompilation='1'
$proc=[Diagnostics.Process]::GetCurrentProcess()
$old=$proc.ProcessorAffinity
$memory=[Collections.Generic.List[string]]::new()
$memory.Add('mode,round,policy,ownerWithEntries,heap,workingSet,privateBytes')
$code=[Collections.Generic.List[string]]::new()
$code.Add('mode,policy,methods,bodyBytes')
try{
    if($Affinity){$proc.ProcessorAffinity=[intptr]$Affinity}
    foreach($gc in 'workstation','server'){
        foreach($mode in 'off','on','native'){
            $base="$out/net11.0/$gc/$mode"
            $env:DOTNET_TieredPGO=[int]($mode -eq 'on')
            $ids=@($Policies)
            foreach($trial in 0..$Trials){
                [array]::Reverse($ids)
                foreach($id in $ids){
                    $dir=(New-Item -Type Directory -Force "$out/inspect/$gc-$mode/$trial/$id").FullName
                    if(!$trial -and $mode -ne 'native'){
                        $env:DOTNET_JitDisasm='*Tracker*:*'
                        $env:DOTNET_JitStdOutFile="$dir/jit.log"
                    }else{
                        $env:DOTNET_JitDisasm=$null
                        $env:DOTNET_JitStdOutFile=$null
                    }
                    if($mode -eq 'native'){
                        & "$base/Native.exe" $dir $gc $mode memory $id *> "$dir/run.log"
                    }else{
                        dotnet exec --runtimeconfig "$base/blend/mode.json" "$out/$HostFolder/Native.dll" $dir $gc $mode memory $id *> "$dir/run.log"
                    }
                    if($LASTEXITCODE){throw "Memory $dir"}
                    if($trial){
                        $sample=Get-Content "$dir/memory.csv"
                        if(!$sample.StartsWith("$id,72,")){throw "Unexpected owner + entries allocation: $sample"}
                        $memory.Add("$gc-$mode,$trial,$sample")
                    }else{
                        $bytes=@{}
                        if($mode -eq 'native'){
                            $map="$PSScriptRoot/Native/obj/Release/net11.0/win-x64/native/Native.map.xml"
                            if(Test-Path "$base/Native.map.xml"){$map="$base/Native.map.xml"}
                            foreach($line in [IO.File]::ReadLines($map)){
                                if($line -match ('<MethodCode Name="(Native_TedToolkit_Raii_'+$id+'Tracker_[^"]+)" Length="(\d+)"')){
                                    $bytes[$Matches[1]]=[int]$Matches[2]
                                }
                            }
                        }else{
                            $method=''
                            foreach($line in [IO.File]::ReadLines("$dir/jit.log")){
                                if($line -match ('^; Assembly listing for method (TedToolkit.Raii.'+$id+'Tracker.*) \(')){
                                    $method=$Matches[1]
                                }elseif($line.StartsWith('; Assembly listing')){$method=''}
                                elseif($method -and $line -match '^; Total bytes of code (\d+)'){$bytes[$method]=[int]$Matches[1]}
                            }
                        }
                        if($bytes.Count -lt 8){throw "Missing methods $id"}
                        $code.Add("$gc-$mode,$id,$($bytes.Count),$(($bytes.Values|Measure-Object -Sum).Sum)")
                    }
                }
            }
        }
    }
    $memory|Set-Content "$ResultsPath/Memory.csv"
    $code|Set-Content "$ResultsPath/Code.csv"
}finally{
    $proc.ProcessorAffinity=$old
    $env:DOTNET_JitDisasm=$null
    $env:DOTNET_JitStdOutFile=$null
}
