param([string]$Root,[string]$Results,[switch]$Memory,[switch]$EqualPath)
$ErrorActionPreference='Stop'
$proc=[Diagnostics.Process]::GetCurrentProcess()
$old=$proc.ProcessorAffinity
try{
    $proc.ProcessorAffinity=[intptr]0xF0000
    $sub=if($Memory){'resident'}else{'touch'}
    $dir=(New-Item -Force -Type Directory "$Root/$sub").FullName
    $env:RAII_OBSERVE_JIT=if($Memory){'1'}else{$null}
    $env:RAII_TOUCH='1'
    $env:DOTNET_TC_CallCountingDelayMs='0'
    $env:DOTNET_TieredCompilation='1'
    $names='Before','Package','Eager'
    foreach($name in $names){
        if($EqualPath){
            if(!$Memory){throw 'Use the existing memory builds'}
            $target=New-Item -ItemType Directory "$dir/$($name.PadRight(8,'_'))"
            foreach($file in 'Native.dll','Native.deps.json','Native.runtimeconfig.json','TedToolkit.Annotations.Lifetime.dll'){
                Copy-Item -LiteralPath "$dir/$name/$file" -Destination $target.FullName
            }
            continue
        }
        $env:RAII_FIRST_SINGLE=if($name -eq 'Before'){'Before'}else{'Package'}
        $env:RAII_EAGER=if($name -eq 'Eager'){'1'}else{$null}
        dotnet build "$PSScriptRoot/../FirstItem/Native" -c Release --source $dir -p:NuGetAudit=false -m:1 -o "$dir/$name" *> "$dir/$name.log"
        if($LASTEXITCODE){Get-Content "$dir/$name.log" -Tail 7;throw $name}
    }
    $rows=foreach($mode in 'server-off','workstation-on','server-on','workstation-off'){
        $gc,$pgo=$mode.Split('-')
        $env:DOTNET_TieredPGO=[int]($pgo -eq 'on')
        foreach($block in 0..11){
            foreach($pos in 0..2){
                $index=($pos+[int][Math]::Floor($block/2))%3
                $name=$names[$(if($block%2){2-$index}else{$index})]
                $psi=[Diagnostics.ProcessStartInfo]::new('dotnet')
                $psi.UseShellExecute=$false
                $psi.RedirectStandardOutput=$true
                $psi.CreateNoWindow=$true
                $folder=if($EqualPath){$name.PadRight(8,'_')}else{$name}
                foreach($arg in 'exec','--runtimeconfig',"$Root/finaljit/net11.0/$gc/$pgo/blend/mode.json","$dir/$folder/Native.dll"){$psi.ArgumentList.Add($arg)}
                $child=[Diagnostics.Process]::Start($psi)
                try{
                    ($child.Threads|Sort-Object StartTime|Select-Object -First 1).ProcessorAffinity=[intptr]0x10000
                    $line=$child.StandardOutput.ReadToEnd().Trim()
                    $child.WaitForExit()
                    $server,$values=$line.Split(',')
                    if($child.ExitCode -or $server -ne [string]($gc -eq 'server') -or $values.Count -ne (2+[int]$Memory.IsPresent)){throw "$name $line"}
                    "$mode,$block,$pos,$name,$($values -join ',')"
                }finally{$child.Dispose()}
            }
        }
    }
    if($Memory){
        $output=if($EqualPath){'JitMemoryAligned'}else{'JitMemory'}
        @('mode,block,position,id,heap,workingSet,privateBytes')+$rows|Set-Content "$Results/$output.csv"
    }
    else{@('mode,block,position,id,firstUs,steadyNs')+$rows|Set-Content "$Results/FirstTouch.csv"}
}finally{
    $env:RAII_FIRST_SINGLE=$env:RAII_TOUCH=$env:RAII_EAGER=$env:RAII_OBSERVE_JIT=$null
    $proc.ProcessorAffinity=$old
}
