#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory,[switch]$Offline,[switch]$AnalyzeOnly)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $OutputDirectory).Path
$base="$out/prime"
$ids='B','P3','U1','U3','Y3','Y7','Y10'
if(!$AnalyzeOnly){
    $null=New-Item -ItemType Directory -Force "$base/bin/net11.0"
    Copy-Item "$out/net11.0.hash" $base
    Copy-Item "$out/bin/net11.0/Variants.dll" "$base/bin/net11.0/"
    # Compile a control program with a single extra GetType call. Both arms
    # launch the very same image. The main JIT and native builds never use it.
    # Match argument and directory lengths to avoid string padding differences.
    $source=Get-Content "$PSScriptRoot/Native/Program.cs" -Raw
    $source=$source.Replace('bool trace=false)','bool trace=false,bool touch=false)')
    $source=$source.Replace('command!="measure" &&','command!="measure" && command!="priming" &&')
    $source=$source.Replace('Measure(phase,shape,batches,width);','Measure(phase,shape,batches,width,touch:command=="priming");')
    $source=$source.Replace('long time=Stopwatch.GetTimestamp();',@"
if (touch && phase=="WarmPlain" && batch==0) GC.KeepAlive(items[0].GetType());
            long time=Stopwatch.GetTimestamp();
"@)
    if(!$source.Contains('touch:command') -or !$source.Contains('items[0].GetType()')){throw 'Template drift'}
    $source|Set-Content "$base/Control.cs"
    $old=$env:AdaptiveProgram
    try{
        $env:AdaptiveProgram="$base/Control.cs"
        & "$PSScriptRoot/Build.ps1" $base -Ids $ids -Offline:$Offline
    } finally { $env:AdaptiveProgram=$old }
}
$rows=foreach($id in $ids){
    foreach($gc in 'workstation','server'){
        $root="$base/solo/$id"
        $bin="$root/net11.0/$gc/native"
        foreach($r in 0..4){
            $dir="$root/$gc/$r"
            $image="$dir/Native.exe"
            if(!$AnalyzeOnly){
                $null=New-Item -Type Directory -Force $dir
                Copy-Item "$bin/Native.exe" $image -Force
                if((Get-FileHash $image).Hash -ne (Get-Content "$bin/native.hash")){throw $image}
                $order=if($r%2){'priming','measure'}else{'measure','priming'}
                foreach($arm in $order){
                    & $image $gc "$dir/$arm" $arm
                    if($LASTEXITCODE){throw "$dir $arm"}
                }
            }
            $identity=Get-Content "$dir/measure/identity.txt"
            if($identity -ne (Get-Content "$dir/priming/identity.txt")){throw "ASLR $dir"}
            $before=Import-Csv "$dir/measure/phases.csv"
            $after=Import-Csv "$dir/priming/phases.csv"
            if($before.Count -ne 12 -or $after.Count -ne 12){throw $dir}
            for($i=0;$i -lt 12;$i++){
                $b=$before[$i];$a=$after[$i]
                if($a.phase -ne $b.phase){throw $dir}
                [pscustomobject]@{gc=$gc;policy=$id;run=$r;phase=$a.phase;base=$identity.Split(',')[-1]
                    bytes=[long]$b.bytes;primedBytes=[long]$a.bytes;deltaBytes=[long]$a.bytes-[long]$b.bytes
                    heap=[long]$b.managed;primedHeap=[long]$a.managed;deltaHeap=[long]$a.managed-[long]$b.managed}
            }
        }
    }
}
$rows|Export-Csv "$out/Prime.csv"

