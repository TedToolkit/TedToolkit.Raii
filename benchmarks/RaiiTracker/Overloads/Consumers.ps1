#requires -Version 7.2
using namespace Microsoft.CodeAnalysis
using namespace Microsoft.CodeAnalysis.CSharp
using namespace Microsoft.CodeAnalysis.CSharp.Syntax
param([Parameter(Mandatory)][string]$OutputDirectory,
      [string[]]$Framework=@('net11.0','net10.0','net9.0','net8.0'))
$ErrorActionPreference='Stop'
$out=(Resolve-Path -LiteralPath $OutputDirectory).Path
if('CSharp14' -notin [enum]::GetNames([LanguageVersion])){throw 'Use a PowerShell host with Roslyn supporting C# 14.'}
$sdk=Split-Path (Get-Command dotnet).Source
$cache=if($env:NUGET_PACKAGES){$env:NUGET_PACKAGES}else{"$HOME/.nuget/packages"}
$cases=[ordered]@{
    Direct='t.TrackRange(a,b)'
    Interface='t.TrackRange(x,y)'
    Fake='t.TrackRange(new Fake())'
    Array='t.TrackRange(items)'
    Span='t.TrackRange(span)'
    Collection='t.TrackRange([a,b])'
    Empty='t.TrackRange([])'
    EmptyCall='t.TrackRange()'
    NullLiteral='t.TrackRange(a,null!,a)'
    TypedNull='t.TrackRange(a,(RaiiGuard)null!,a)'
    Default='t.TrackRange(default)'
    TrySpan='t.TryTrackRange(span,out _)'
    TryDirect='t.TryTrackRange(out _,a,b)'
}
function Get-Resolution([string]$variant,[string]$lang,[MetadataReference[]]$refs){
    $type=if($variant -eq 'B'){'RaiiTracker'}else{"${variant}Tracker"}
    $statements=($cases.Values | ForEach-Object {"$_;"}) -join "`n"
    $code=@"
using System;
using TedToolkit.Raii;
class Fake : IRaiiGuard { public bool IsDisposed => false; }
class Consumer {
 void Use($type t, RaiiGuard a, AsyncRaiiGuard b, IRaiiGuard x, IRaiiGuard y, IRaiiGuard[] items, ReadOnlySpan<IRaiiGuard> span) {
$statements
 }
}
"@
    $tree=[CSharpSyntaxTree]::ParseText($code,[CSharpParseOptions]::Default.WithLanguageVersion($lang))
    $cc=[CSharpCompilation]::Create('Consumer',[SyntaxTree[]]@($tree),$refs,[CSharpCompilationOptions]::new([OutputKind]::DynamicallyLinkedLibrary))
    $model=[CSharpCompilation].GetMethod('GetSemanticModel',[type[]]@([SyntaxTree],[bool])).Invoke($cc,@($tree,$true))
    $errors=@($cc.GetDiagnostics() | Where-Object Severity -eq Error)
    $index=0
    foreach($node in $tree.GetRoot().DescendantNodes() | Where-Object {$_ -is [InvocationExpressionSyntax]}){
        $name=@($cases.Keys)[$index++]
        $ids=@($errors | Where-Object {$node.FullSpan.Contains($_.Location.SourceSpan)} | ForEach-Object {$_.Id} | Sort-Object -Unique)
        $result=if($ids.Count){$ids -join '|'}else{
            $symbol=[Microsoft.CodeAnalysis.CSharp.CSharpExtensions]::GetSymbolInfo($model,[ExpressionSyntax]$node,[Threading.CancellationToken]::None).Symbol
            if(!$symbol){throw "Missing binding for $node"}
            if($symbol.ToString().Contains('RaiiGuardEntry')){'C'}else{'B'}
        }
        [pscustomobject]@{tfm=$tfm;language=$lang;variant=$variant;expression=$name;binding=$result}
    }
    if($index -ne $cases.Count){throw 'Lost consumer calls'}
}
$rows=foreach($tfm in $Framework){
    $major=$tfm.Split('.')[0].Substring(3)
    $pack=Get-ChildItem "$sdk/packs/Microsoft.NETCore.App.Ref","$cache/microsoft.netcore.app.ref" -Directory -Filter "$major.*" -ErrorAction SilentlyContinue |
        Where-Object {Test-Path "$($_.FullName)/ref/$tfm/System.Runtime.dll"} | Sort-Object {[version]$_.Name} -Descending | Select-Object -First 1
    if(!$pack){throw "No reference pack for $tfm"}
    $refs=[MetadataReference[]]@(
        Get-ChildItem "$($pack.FullName)/ref/$tfm/*.dll" | ForEach-Object {[MetadataReference]::CreateFromFile($_.FullName)}
        [MetadataReference]::CreateFromFile("$out/bin/$tfm/Variants.dll")
    )
    foreach($lang in 'CSharp12','CSharp13','CSharp14'){
        foreach($variant in 'B','D3','D4'){Get-Resolution $variant $lang $refs}
    }
}
$rows | Export-Csv "$out/Consumers.csv"
foreach($row in $rows){
    $modern=$row.language -ne 'CSharp12'
    $d3=$row.variant -eq 'D3'
    $d4=$row.variant -eq 'D4'
    $expected=switch($row.expression){
        {$_ -in 'Array','Span','TrySpan'} {'B';break}
        {$_ -in 'Collection','Empty','Default'} {if($d4){if($modern){'C'}else{'CS0121'}}else{'B'};break}
        {$_ -in 'Interface','Fake'} {if($modern -and !$d3){'B'}else{'error'};break}
        'NullLiteral' {if($modern -and !$d3 -and !$d4){'B'}else{'error'};break}
        'TryDirect' {if($modern -and ($d3 -or $d4)){'C'}else{'error'};break}
        default {if(!$modern){'error'}elseif($d3 -or $d4){'C'}else{'B'}}
    }
    if($row.binding -ne $expected -and !($expected -eq 'error' -and $row.binding -match '^CS(1501|1503|0037|7036|1615|0121)')){
        throw "Expected $expected, got $row"
    }
}
Write-Host "$($rows.Count) consumer bindings checked with Roslyn $([CSharpCompilation].Assembly.GetName().Version)"
