#requires -Version 7.2
# Run from a developer shell with Native AOT prerequisites for the selected RID.
param(
    [Parameter(Mandatory)][string] $OutputDirectory,
    [string] $Runtime = 'win-x64',
    [switch] $Offline
)
$ErrorActionPreference = 'Stop'
$out = (Resolve-Path -LiteralPath $OutputDirectory).Path
foreach ($name in 'Current','CasC','D4') {
    $dir = (New-Item -ItemType Directory -Force "$out/native/$name").FullName
    if ((Get-FileHash "$out/$name/net11.0.dll").Hash -ne (Get-Content "$out/$name/net11.0.sha256")) {
        throw "Unexpected $name assembly"
    }
    Copy-Item "$out/$name/net11.0.dll" "$dir/TedToolkit.Raii.dll" -Force
    Copy-Item "$PSScriptRoot/../Stress/Program.cs" $dir -Force
    @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
    <OutputType>Exe</OutputType>
    <PublishAot>true</PublishAot>
    <ImplicitUsings>enable</ImplicitUsings>
    <GenerateDocumentationFile>false</GenerateDocumentationFile>
  </PropertyGroup>
  <ItemGroup>
    <Reference Include="TedToolkit.Raii" HintPath="TedToolkit.Raii.dll" />
    <PackageReference Include="TedToolkit.Annotations.Lifetime" ExcludeAssets="analyzers" />
  </ItemGroup>
</Project>
"@.Trim() | Set-Content "$dir/Verify.csproj"
    $extra = if ($Offline) { @('--source',$out,'-p:NuGetAudit=false') } else { @() }
    dotnet publish "$dir/Verify.csproj" -c Release -r $Runtime -o "$dir/publish" --disable-build-servers -m:1 @extra *> "$dir/build.log"
    if ($LASTEXITCODE) { Get-Content "$dir/build.log" -Tail 8; throw "Native build failed" }
    $exe = if ($IsWindows) { 'Verify.exe' } else { 'Verify' }
    & "$dir/publish/$exe" > "$dir/verify.log"
    if ($LASTEXITCODE -or !(Select-String 'DynamicCode=False' "$dir/verify.log" -Quiet)) { throw "$name failed" }
    Get-Content "$dir/verify.log"
}
