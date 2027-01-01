#requires -Version 7.2
param([string]$Destination)
$ErrorActionPreference='Stop'
$dir=(New-Item -ItemType Directory -Force $Destination).FullName
$lf=[char]10
function Read-Body($file){(Get-Content "$PSScriptRoot/$file" -Raw).ReplaceLineEndings("$lf")}
. "$PSScriptRoot/../../LifetimeCost/Native/Shared.ps1"
$prior=Read-Body 'Prior.cs.txt'

function Set-IndexLoop($s){
    $s=Swap $s @'
                var remaining = chunk.Length;
                foreach (var guard in chunk)
                {
'@ @'
                for (var i = 0; i < chunk.Length; i++)
                {
                    var guard = chunk[i];
'@
    Swap $s 'guard, remaining--' 'guard, chunk.Length - i'
}

function Set-DelayedHint($s,[switch]$InsideAdd){
    # Reuse live loop operands. Materialize the difference only after reuse fails.
    $s=Set-IndexLoop $s
    $s=Swap $s 'guard, chunk.Length - i)' 'guard, chunk.Length, i)'
    $s=Swap $s 'guard, chunk.Length - index + 1' 'guard, chunk.Length, index - 1'
    $s=Swap $s 'current, guards.Length - index + 1' 'current, guards.Length + 1, index'
    $s=Swap $s 'int remaining = 1' 'int length = 1, int position = 0'
    $s=Swap $s 'TryAppendLocked(guard, remaining)' 'TryAppendLocked(guard, length, position)'
    $s=Swap $s 'TryAppendLocked(IRaiiGuard guard, int remaining)' 'TryAppendLocked(IRaiiGuard guard, int length, int position)'
    if($InsideAdd){
        $s=Swap $s 'Add(int index, IRaiiGuard guard, int remaining)' 'Add(int index, IRaiiGuard guard, int length, int position)'
        $s=Swap $s 'PrimarySize(remaining)' 'PrimarySize(length - position)'
        return Swap $s '_entries.Add(index, guard, remaining)' '_entries.Add(index, guard, length, position)'
    }
    Swap $s '_entries.Add(index, guard, remaining)' '_entries.Add(index, guard, length - position)'
}

function Set-Advance($s){
    $s=$s.Replace("$lf            guards = guards[chunk.Length..];$lf","$lf")
    $s.Replace('var chunk = guards[..Math.Min(guards.Length, 32)];',"var chunk = guards[..Math.Min(guards.Length, 32)];$lf            guards = guards[chunk.Length..];")
}

function Set-Slice($s){
    $s=Set-Advance $s
    $s=Swap $s @'
                var remaining = chunk.Length;
                foreach (var guard in chunk)
                {
'@ @'
                while (!chunk.IsEmpty)
                {
                    var guard = chunk[0];
'@
    $s=Swap $s 'guard, remaining--' 'guard, chunk.Length'
    Swap $s 'if (!TryTrackLocked(guard, chunk.Length))' ('var size = chunk.Length;'+$lf+'                    chunk = chunk[1..];'+$lf+'                    if (!TryTrackLocked(guard, size))')
}

function Set-ChunkHelper($s){
    $loop=Segment $s '                var remaining = chunk.Length;' "            }$lf$lf            guards = guards[chunk.Length..];"
    $s=Swap $s $loop ("                if (!TrackChunkLocked(chunk, ref processedCount)) return false;"+$lf)
    $helper="    [MethodImpl(MethodImplOptions.NoInlining)]$lf    private bool TrackChunkLocked(ReadOnlySpan<IRaiiGuard> chunk, ref int processedCount)$lf    {$lf"+$loop.Replace('nameof(guards)','"guards"')+"        return true;$lf    }$lf$lf"
    $anchor="    [MethodImpl(MethodImplOptions.NoInlining)]$lf    private bool OptimizedRange"
    Swap $s $anchor ($helper+$anchor)
}

function Set-FastReuse($s,[switch]$Separate){
    $hot=Segment $s '        if ((uint)index >= (uint)_compactionThreshold)' "    [MethodImpl(MethodImplOptions.NoInlining)]$lf    private bool CompactLocked"
    $next=@'
        if ((uint)index < (uint)_compactionThreshold && _entries.TryReuse(index, guard))
        {
            _count++;
            return true;
        }

        return AppendCold(index, guard, HINT);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool AppendCold(int index, IRaiiGuard guard, int remaining)
    {
        if (index < 0) return false;
        if (index >= _compactionThreshold)
        {
            if (!CompactLocked()) return false;
            index = _count;
            if (_entries.TryReuse(index, guard))
            {
                _count++;
                return true;
            }
        }

        _entries.Add(index, guard, remaining);
        _count++;
        return true;
    }
'@
    $hint=if($Separate){'length - position'}else{'remaining'}
    Swap $s $hot ($next.Replace('HINT',$hint)+"$lf$lf")
}

function Set-First($s){
    $a=Segment $s '            if (index == 0 && _handles.Length == 0)' '            if (index == _handles.Length)'
    $s=Swap $s $a @'
            if (index == 0 && _handles.Length == 0)
            {
                First(guard, remaining);
                return;
            }

'@
    $s=Swap $s 'var capacity = index == 0 ? PrimarySize(remaining) : index * 2;' 'var capacity = index * 2;'
    $s=Swap $s '        public void Clear(int index)' @'
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void First(IRaiiGuard guard, int remaining)
        {
            _cache ??= new();
            (_handles, _cache._handles) = (_cache._handles, _handles);
            if (TryReuse(0, guard)) return;
            if (_handles.Length == 0) _handles = new WeakGCHandle<IRaiiGuard>[PrimarySize(remaining)];
            _handles[0] = new(guard, trackResurrection: false);
        }

        public void Clear(int index)
'@
    $s
}

function Set-Return($s,$id){
    $start='            // Retain only the useful prefix'
    $end='            for (var i = 0; i < used; i++)'
    $block=Segment $s $start $end
    switch($id){
        G1 {
            $s=Swap $s $block ("            if (used <= handles.Length / 2 && !TryTrimPrimary(used)) return;$lf            handles = _handles;$lf$lf")
            Swap $s '            // Compaction can leave' ("            if (_handles.Length <= 4 || _handles[_handles.Length / 2].IsAllocated) return true;$lf            // Compaction can leave")
        }
        G2 {
            $s=Swap $s '            var size = PrimarySize(used);' ''
            $s=Swap $s $block @'
            var size = PrimarySize(used);
            if (size < handles.Length && !handles[handles.Length / 2].IsAllocated && !TryTrimPrimary(size))
                return;
            handles = _handles;

'@
            Swap $s 'bool TryTrimPrimary(int used)' 'bool TryTrimPrimary(int size)'
        }
        G3 {
            $helper=Segment $s '        private bool TryTrimPrimary(' '        public void RecyclePrimary('
            $local=$helper.Replace('var size = PrimarySize(used);',"var slots = _handles;$lf            var size = PrimarySize(used);").Replace('_handles.Length','slots.Length').Replace('_handles[i]','slots[i]')
            Swap $s $helper $local
        }
        G4 {
            $marker="            try$lf            {$lf                Array.Resize(ref _handles, size);"
            Swap $s $marker ("            return ResizePrimary(size);$lf        }$lf$lf        [MethodImpl(MethodImplOptions.NoInlining)]$lf        private bool ResizePrimary(int size)$lf        {$lf"+$marker)
        }
        G5 {
            # A shorter primary can share the usual success epilogue. All
            # exceptions still fall back to releasing the original handles.
            $s=Swap $s $block ("            if (used <= handles.Length / 2 && !TryTrimPrimary(used)) return;$lf$lf")
            $s=Swap $s '            // Compaction can leave' ("            if (_handles.Length == 4 || _handles[_handles.Length / 2].IsAllocated) return true;$lf            // Compaction can leave")
            $s=Swap $s 'handles[i].SetTarget(null!);' '_handles[i].SetTarget(null!);'
            Swap $s 'handles[i].Target = null;' '_handles[i].Target = null;'
        }
    }
}

function Set-JitIndex($s){
    $s=Swap $s "                var index = 0;$lf                while (index < chunk.Length)" '                for (var index = 0; index < chunk.Length; index++)'
    $s=Swap $s 'var guard = chunk[index++];' 'var guard = chunk[index];'
    $s=Swap $s 'chunk[index..]' 'chunk[(index + 1)..]'
    $s.Replace('guard, chunk.Length - index + 1','guard, chunk.Length - index').Replace('guard, chunk.Length, index - 1','guard, chunk.Length, index')
}

function Set-Loop($s,$id){
    switch($id){
        E1 { Set-IndexLoop $s }
        E2 { Set-DelayedHint $s }
        E3 { Set-DelayedHint $s -InsideAdd }
        E4 {
            $s=Swap $s @'
                var remaining = chunk.Length;
                foreach (var guard in chunk)
                {
'@ @'
                for (var remaining = chunk.Length; remaining > 0; remaining--)
                {
                    var guard = chunk[chunk.Length - remaining];
'@
            Swap $s 'guard, remaining--' 'guard, remaining'
        }
        E5 { Set-Advance $s }
        F1 { Set-JitIndex (Set-IndexLoop $s) }
        F2 { Set-Slice $s }
        F3 {
            $s=Set-Advance $s
            $part=Segment $s '    private bool GenericRange(' '    [MethodImpl(MethodImplOptions.NoInlining)]'
            $next=$part.Replace('var chunk = guards[..Math.Min(guards.Length, 32)];','var size = Math.Min(guards.Length, 32);'+$lf+'            var chunk = guards[..size];').Replace('guards[chunk.Length..]','guards[size..]')
            Swap $s $part $next
        }
        F4 { Set-FastReuse $s }
        F5 { Set-FastReuse (Set-DelayedHint $s) -Separate }
        F6 { Set-JitIndex (Set-DelayedHint (Set-ChunkHelper $s)) }
        H1 {
            $s=Set-DelayedHint $s
            $old=Segment $s '        if (!_entries.TryReuse(index, guard))' '        _count++;'
            $s=Swap $s $old ("        if (ReuseLocked(index, guard)) return true;$lf        _entries.Add(index, guard, length - position);$lf")
            $anchor="    [MethodImpl(MethodImplOptions.NoInlining)]$lf    private bool CompactLocked()"
            $inline="    [MethodImpl(MethodImplOptions.AggressiveInlining)]$lf    private bool ReuseLocked(int index, IRaiiGuard guard)$lf    {$lf        if (!_entries.TryReuse(index, guard)) return false;$lf        _count++;$lf        return true;$lf    }$lf$lf"
            Swap $s $anchor ($inline+$anchor)
        }
        H2 { Set-First $s }
        H3 {
            $s=Swap $s 'var remaining = chunk.Length;' 'var remaining = _count == 0 ? chunk.Length : 32;'
            $s=Swap $s 'var replaced = false;' ("var replaced = false;$lf                var needHint = _count == 0;")
            Swap $s 'guard, chunk.Length - index + 1' 'guard, needHint ? chunk.Length - index + 1 : 1'
        }
        H4 { Set-ChunkHelper $s }
    }
}

$variants=[ordered]@{
    Mix1='E2 F1'; Mix2='E2 E5'; Mix3='E2 F3'; Mix4='E3 F5'
    Mix5='F2 G1'; Mix6='E2 F3 G2'; Mix7='H1 H2'; Mix8='H4 G1 G3'
}
$ids=@('Before','Prior','Package')+@('E1','E2','E3','E4','E5','F1','F2','F3','F4','F5','F6','G1','G2','G3','G4','G5','H1','H2','H3','H4')+@($variants.Keys)
foreach($key in $ids){
    $s=switch($key){
        Before {Read-Body '../../LifetimeCost/Native/Before.cs.txt'}
        Prior {$prior}
        Package {
            # Reproduce the control slot used before shipping the winner.
            switch($env:RAII_HINT_LAYOUT_PACKAGE){
                Prior {$prior}
                E2 {Set-DelayedHint $prior}
                default {Read-Body '../../../../src/TedToolkit.Raii/RaiiTracker.cs'}
            }
        }
        Mix1 {Set-JitIndex (Set-DelayedHint $prior)}
        Mix2 {Set-Advance (Set-DelayedHint $prior)}
        Mix3 {Set-Loop (Set-DelayedHint $prior) F3}
        Mix4 {
            $code=Set-FastReuse (Set-DelayedHint $prior -InsideAdd) -Separate
            $code.Replace('AppendCold(index, guard, length - position)','AppendCold(index, guard, length, position)').Replace('AppendCold(int index, IRaiiGuard guard, int remaining)','AppendCold(int index, IRaiiGuard guard, int length, int position)').Replace('_entries.Add(index, guard, remaining)','_entries.Add(index, guard, length, position)')
        }
        Mix5 {Set-Return (Set-Slice $prior) G1}
        Mix6 {Set-Return (Set-Loop (Set-DelayedHint $prior) F3) G2}
        Mix7 {Set-First (Set-Loop $prior H1)}
        Mix8 {Set-Return (Set-Return (Set-ChunkHelper $prior) G3) G1}
        default {
            if($key.StartsWith('G')){Set-Return $prior $key}else{Set-Loop $prior $key}
        }
    }
    if(!$s -or ($key -notin 'Prior','Package' -and $s -eq $prior)){throw "Missing $key"}
    Write-Body $key $s
}
Write-Body Development (Read-Body '../../Recovery/Variants/Development.cs.txt')
Write-Dispatch
