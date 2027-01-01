#requires -Version 7.2
param([Parameter(Mandatory)][string]$Root,[string]$Lab=$PSScriptRoot,[switch]$Transitions)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $Root).Path
$dest=(New-Item -Type Directory -Force "$Lab/Results").FullName
foreach($name in 'Audit','Analysis'){
    $project=if($name -eq 'Audit'){"$Lab/$name"}else{"$PSScriptRoot/$name"}
    dotnet build $project -c Release -m:1 --source $out -p:NuGetAudit=false
    if($LASTEXITCODE){throw $name}
    [string[]]$parameters=if($name -eq 'Audit'){@($dest)}else{@($out,$dest)}
    if($Transitions -and $name -eq 'Analysis'){$parameters+='--transitions'}
    dotnet "$project/bin/Release/net11.0/$name.dll" @parameters
    if($LASTEXITCODE){throw $name}
}
# All embedded fields are generated benchmark names and numeric results.
$parts=foreach($file in 'Summary','Timings','Instructions','Memory','Code'){
    $csv=(Get-Content "$dest/$file.csv" -Raw).Trim()
    $file + ': parse(' + (ConvertTo-Json -InputObject ($csv -replace "`r",'') -Compress) + ')'
}
$template=Get-Content "$PSScriptRoot/Report.html" -Raw
$data="function parse(s){const [header,...rows]=s.split('\n');const keys=header.split(',');return rows.map(line=>Object.fromEntries(line.split(',').map((v,i)=>[keys[i],v])))}`nconst data={"+($parts -join ',')+'};'
$template.Replace('const data=DATA_HERE;',$data)|Set-Content "$dest/Report.html"

