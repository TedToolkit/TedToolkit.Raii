#requires -Version 7.2
param([Parameter(Mandatory)][string]$OutputDirectory,
      [string[]]$Framework=@('net11.0','net10.0','net9.0','net8.0'),
      [string]$Rid='win-x64',[switch]$Offline,[switch]$Lab,[switch]$BuildOnly,[switch]$Server,[string]$ProjectRoot=$PSScriptRoot)
$ErrorActionPreference='Stop'
$out=(New-Item -ItemType Directory -Force $OutputDirectory).FullName
$env:DOTNET_CLI_USE_MSBUILD_SERVER='0'
$savedPath=$env:Path; $savedLib=$env:LIB
try {
if($IsWindows -and $Rid -eq 'win-x64' -and !(Get-Command link.exe -ErrorAction SilentlyContinue)){
    $vs=& "${env:ProgramFiles(x86)}/Microsoft Visual Studio/Installer/vswhere.exe" -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
    if(!$vs){throw 'MSVC x64 tools required'}
    $vc=(Get-ChildItem "$vs/VC/Tools/MSVC" -Directory | Sort-Object {[version]$_.Name} -Descending | Select-Object -First 1).FullName
    $kit=(Get-ChildItem "${env:ProgramFiles(x86)}/Windows Kits/10/Lib" -Directory | Where-Object {Test-Path "$_/um/x64/kernel32.lib"} | Sort-Object {[version]$_.Name} -Descending | Select-Object -First 1).FullName
    if(!$kit){throw 'Windows SDK required'}
    $env:Path="$vc\bin\Hostx64\x64;$env:ProgramFiles\dotnet;$PSHOME;$env:windir\system32;$env:windir;$env:ProgramFiles\Git\cmd"
    $env:LIB="$vc\lib\x64;$kit\um\x64;$kit\ucrt\x64"
}
$app=if($Lab){'Native'}else{'Smoke'}
foreach($tfm in $Framework){
    $mode=if($Server){'server'}else{'workstation'}
    $target=if($Lab){"$out/$tfm/$mode/native"}else{"$out/$tfm/$app"}
    $dir=(New-Item -ItemType Directory -Force $target).FullName
    $opts=@()
    if($Offline){
        $opts+=@('--source',$out,'-p:NuGetAudit=false')
    }
    if($Lab){$opts+="-p:ServerGarbageCollection=$($Server.IsPresent.ToString().ToLowerInvariant())"}
    dotnet publish "$ProjectRoot/$app/$app.csproj" -c Release -r $Rid -f $tfm -p:PublishAot=true -p:TargetFrameworks=$tfm -p:IlcTreatWarningsAsErrors=true -p:ILLinkTreatWarningsAsErrors=true -m:1 -o $dir @opts *> "$dir/publish.log"
    if($LASTEXITCODE){Get-Content "$dir/publish.log" -Tail 12;throw "Publish $app $tfm"}
    $exe=if($IsWindows){"$dir/$app.exe"}else{"$dir/$app"}
    if($Lab){
        (Get-FileHash $exe).Hash | Set-Content "$dir/native.hash"
        if($BuildOnly){continue}
        foreach($step in 'Check','Pairs'){
            & $exe $step $mode native $dir *> "$dir/$step.log"
            if($LASTEXITCODE){Get-Content "$dir/$step.log" -Tail 10;throw "$step failed for $tfm $mode"}
        }
        Get-Content "$dir/Pairs.env"
    }else{
        & $exe native *> "$dir/test.log"
        if($LASTEXITCODE){Get-Content "$dir/test.log";throw "Run $app $tfm"}
        Get-Content "$dir/test.log"
    }
}


} finally { $env:Path=$savedPath; $env:LIB=$savedLib }
