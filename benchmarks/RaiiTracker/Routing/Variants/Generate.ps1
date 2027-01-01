#requires -Version 7.2
param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
& "$PSScriptRoot/../../Adaptive/Variants/Generate.ps1" -Destination $Destination
. "$PSScriptRoot/../Policies.ps1"
. "$PSScriptRoot/Choice.ps1"
$dest=(New-Item -Type Directory -Force "$Destination/Routing").FullName
function Read-Loop($id){(Get-Content "$Destination/$id.g.cs" -Raw).Replace("`r`n","`n")}
function Get-Part($text,$first,$after){
    $i=$text.IndexOf($first,[StringComparison]::Ordinal)
    $j=$text.IndexOf($after,$i,[StringComparison]::Ordinal)
    if($i -lt 0 -or $j -le $i){throw "Expected $first .. $after"}
    $text.Substring($i,$j-$i)
}
function Add-Helper($text,$body){$text.Insert($text.LastIndexOf('}'),$body+"`n")}
$gate='State != RaiiGuardState.Active || _count < 0'
$reject='throw new ArgumentException("Each element must derive from RaiiGuard or AsyncRaiiGuard.", nameof(guards));'
$base=Read-Loop L2
$old=Get-Part $base '                foreach (var guard in chunk)' "`n            }`n`n            guards ="
$plain=Get-Part $old 'ArgumentNullException.ThrowIfNull' 'else if (guard is RaiiGuard)'
$active=(Read-Loop AsyncRaiiGuard).Replace('private Task? _exitTask;', "private Task? _exitTask;`n    internal bool IsActive => Volatile.Read(ref _exitTask) is null;")
if(!$active.Contains('internal bool IsActive')){throw 'Missing state'}
[IO.File]::WriteAllText("$Destination/AsyncRaiiGuard.g.cs",$active)
$walk=(Get-Content "$PSScriptRoot/../../Reuse/Variants/Walk.cs" -Raw).Replace('N54Tracker','U2Tracker')
[IO.File]::WriteAllText("$dest/Walk.g.cs",$walk)
$rules=@{Y1='V1';Y2='V5';Y3='W1';Y4='W2';Y5='W3';Y6='W4';Y7='W5';Y8='W5';Y9='U3';Y10=$chosen}
# Expand distinct loops ahead of time. No strategy selection in measured code.
function New-Element($rule,$label,$lane,$after){
    $accepted="Done$label"
    $fast=$plain.Replace('Accepted',$accepted)
    $fallback=switch($rule){
        V1 { 'if (guard is RaiiGuard) { } else if (guard is AsyncRaiiGuard) asyncFamily = true; else REJECT' }
        V2 { 'if (guard is AsyncRaiiGuard) asyncFamily = true; else if (!(guard is RaiiGuard)) REJECT' }
        U3 { 'if (Matches<RaiiGuard>(guard)) { } else if (Matches<AsyncRaiiGuard>(guard)) asyncFamily = true; else REJECT' }
        default {
            $bit=if($rule -eq 'V3'){'1'}else{$lane}
            $positive='mask |= bit;'
            $negative='mask &= ~bit;'
            if($rule -notin 'V3','V4'){
                $positive='if (!blocked) mask |= bit;'
                $negative='blocked = true; mask = 0;'
            }
            if($rule -eq 'W4'){
                $positive='if (mask != 4) mask |= bit;'
                $negative='mask = 4;'
            }
            if($rule -eq 'Prefix'){
                "if (guard is RaiiGuard) { } else if (guard is AsyncRaiiGuard) { asyncFamily = true; mask = $bit; } else REJECT"
            }else{
                @"
int bit = $bit;
                        if ((mask & bit) != 0)
                        {
                            if (guard is AsyncRaiiGuard) asyncFamily = true;
                            else if (guard is RaiiGuard) { $negative }
                            else REJECT
                        }
                        else if (guard is RaiiGuard) { }
                        else if (guard is AsyncRaiiGuard) { asyncFamily = true; $positive }
                        else REJECT
"@
            }
        }
    }
    $fallback=$fallback.Replace('REJECT',"{ $reject }")
    @"
                {
                    var guard = chunk[index++];
                    $fast
                    else
                    {
                        bool asyncFamily = false;
                        $fallback
                        if ($gate) return false;
                        if (asyncFamily && ReferenceEquals(guard, this)) goto $accepted;
                        if (guard.IsDisposed) goto $accepted;
                    }
                    AppendLiveLocked(guard);
                ${accepted}:
                    processedCount++;
                    $after
                }
"@
}
foreach($id in ($policies|Where-Object {$_ -match '^[UVWXY]'})){
    $rule=if($rules.ContainsKey($id)){$rules[$id]}else{$id}
    $text=$base
    switch($rule){
        U1 {
            $text=(Read-Loop P3).Replace('Type? lastSync = null, lastAsync = null;','nint lastSync = 0, lastAsync = 0;')
            $text=$text.Replace('Type type = guard.GetType();','nint type = Key(guard);')
            $text=Add-Helper $text @"
    // Diagnostic only. Raw identities require the fixed, rooted type set of
    // the benchmark. Do not use across loader unloads or for arbitrary callers.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static nint Key(object value)
    {
        if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64 ||
            Environment.Version.Major is < 8 or > 11) return value.GetType().TypeHandle.Value;
        ref byte data = ref Unsafe.As<Payload>(value).Data;
        nint result = Unsafe.Subtract(ref Unsafe.As<byte, nint>(ref data), 1);
        GC.KeepAlive(value);
        return result;
    }
    private sealed class Payload { public byte Data = 0; }
"@
        }
        U2 {$text=Read-Loop N54}
        W5 {
            $text=Read-Loop N13
            $text=$text.Replace('((IRaiiGuard)s).IsDisposed','guard.IsDisposed').Replace('((IRaiiGuard)a).IsDisposed','guard.IsDisposed')
            $text=$text.Replace('case RaiiGuard s:', 'case RaiiGuard:').Replace('case AsyncRaiiGuard a:', 'case AsyncRaiiGuard:').Replace('ReferenceEquals(a, this)','ReferenceEquals(guard, this)')
        }
        X1 {}
        X2 {
            $code=@"
                foreach (var guard in chunk)
                {
                    ArgumentNullException.ThrowIfNull(guard, nameof(guards));
                    var sync = RaiiGuard.Plain(guard);
                    var asyncGuard = sync is null ? AsyncRaiiGuard.PlainAsync(guard) : null;
                    if (sync is null && asyncGuard is null && !(guard is RaiiGuard) && !(guard is AsyncRaiiGuard))
                    { $reject }
                    if ($gate) return false;
                    if (sync != null ? sync.IsDisposed : asyncGuard != null ? asyncGuard.IsDisposed :
                        ReferenceEquals(guard, this) || guard.IsDisposed) goto Accepted;
                    AppendLiveLocked(guard);
                Accepted:
                    processedCount++;
                }
"@
            $text=$text.Replace($old,$code)
        }
        X3 {}
        default {
            $decl='int index = 0;'
            if($rule -notin 'V1','V2','U3'){$decl+=' int mask = 0;'}
            if($rule -in 'V5','W1','W2','W3'){$decl+=' bool blocked = false;'}
            $before='';$after='';$post=''
            $bit='1 << ((index - 1) & 1)'
            if($rule -eq 'W1'){
                $before="while (index < chunk.Length)`n"+(New-Element Prefix Start $bit 'if (mask != 0) break;')
            }
            if($rule -eq 'W3'){
                $post='if (blocked) break;'
                $after="while (index < chunk.Length)`n"+(New-Element V1 Tail 1 '')
            }
            $body=New-Element $rule Main $bit $post
            if($rule -eq 'W2'){
                $body="{`n"+(New-Element W2 Even 1 'if (index == chunk.Length) break;')+"`n"+(New-Element W2 Odd 2 '')+"`n                }"
            }
            $code="                $decl`n                $before`n                while (index < chunk.Length)`n$body`n                $after"
            $text=$text.Replace($old,$code)
            if($rule -eq 'U3'){
                $text=Add-Helper $text @"
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool Matches<T>(IRaiiGuard guard) where T : class => guard is T;
"@
            }
        }
    }
    if($id -match '^Y|^X1$'){
        $text=$text.Replace($gate,'!IsActive || _count < 0')
    }
    if($id -in 'X3','Y8','Y10'){
        $text=Add-Helper ($text.Replace($reject,'Unsupported(); return false;')) @"
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Unsupported() => $($reject.Replace('nameof(guards)','"guards"'))
"@
    }
    $text=$text -creplace '(L2|N13|P3|N54)Tracker',($id+'Tracker')
    if(!$text.Contains("class ${id}Tracker")){throw "Missing candidate $id"}
    [IO.File]::WriteAllText("$dest/$id.g.cs",$text)
}

