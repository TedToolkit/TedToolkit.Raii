param([string]$File)
$ErrorActionPreference='Stop'
$source=Get-Content "$PSScriptRoot/../../../Routing/Solo/Native/Program.cs" -Raw
$i=$source.IndexOf('private static RaiiGuard Family<T>')
$j=$source.IndexOf('private static IRaiiGuard Item(')
if($i -lt 0 -or $j -lt $i){throw 'Type list moved'}
('using TedToolkit.Raii; internal static partial class Cost {'+$source.Substring($i,$j-$i)+'}')|Set-Content $File
