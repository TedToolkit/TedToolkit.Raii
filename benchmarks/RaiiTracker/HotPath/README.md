# RaiiTracker G1–G5 experiments

[Offline heatmap](Results/Report.html) · [Full tables](Results/Report.md) · [BenchmarkDotNet](Results/Benchmarks.csv) · [Fresh processes](Results/Confirm.csv) · [Code totals](Results/Footprint.csv) · [Working set](Results/Memory.csv)

## Decision

Retain B32 in the library. X04 is the leading safe C# combination on the primary JIT score. X10 leads on Native AOT. The JIT scores of X04, X02 and G12 differ by less than 0.1 percentage point. These are candidates for an input-specific workload, with no reliable winner for every configuration.

| 32-element array | JIT 0% | JIT 50% | JIT 100% | AOT 0% | AOT 50% | AOT 100% |
|---|---:|---:|---:|---:|---:|---:|
| F1 | +7.14% | −2.92% | −19.68% | +0.78% | −8.20% | −27.02% |
| G12 | +3.01% | −10.95% | −29.81% | +2.27% | −14.81% | −35.10% |
| X04 | +3.73% | −12.00% | −29.62% | +1.45% | −15.90% | −35.23% |
| X10 | +4.23% | −11.73% | −29.04% | −2.78% | −19.02% | −37.73% |

Negative values mean less registration time per guard relative to B32. At 50% hits X04 won 328 of 336 JIT pattern/configuration pairs and 168 of 168 native pairs. At zero hits it won only 12 of 48 JIT pairs. X10 still lost 9 of 24 all-miss Native AOT comparisons. No public flag, overload or strategy choice is required.

```csharp
using TedToolkit.Raii;

List<int> log = [];
using var first = RaiiGuard.Defer(() => log.Add(1));
using var second = RaiiGuard.Defer(log, static items => items.Add(2));
await using var third = AsyncRaiiGuard.Defer(() =>
{
    log.Add(3);
    return ValueTask.CompletedTask;
});
await using (var tracker = new RaiiTracker())
{
    tracker.TrackRange(first, second, third);
}
Console.WriteLine(string.Join(",", log)); // 3,2,1
```

Keep the guards rooted for the intended lifetime. Existing arrays can use `TrackRange(guards)` or `TryTrackRange(guards.AsSpan(), out int processed)`. See the [public guide](../../../README.md).

X04 reduces the JIT explicit-state median by 1.45% but adds 4.73% for From and 6.13% for custom guards. X10 still adds 2.38%, 3.86% and 7.66% respectively. In the Native AOT aggregate X10 reduces those medians by 1.60%, 3.66% and 5.42%. Warm registration intervals up to 32 guards recorded zero managed allocations.

Fresh .NET 11 processes confirmed the JIT tradeoff. At zero, half and full hits X04 measured +8.84%, −12.51% and −36.23%. For X10 the changes were +4.19%, −11.70% and −25.04%. The Native AOT Workstation repeat took 46 seconds versus 18 seconds on Server and showed drift near the end. Avoid inferring a precise native ranking from that repeat.

BenchmarkDotNet also shows why a library-wide substitution would be premature. Ordinary X04 registration after a prefix took 29.10% less time initially and 16.87% less on repeat, but the full lifecycle changed from +7.23% to −10.31%. X10 mixed four-worker registration measured −21.66% and −19.22%. The timing includes scheduling and overflow. Per-iteration samples, warnings and the full environment breakdown are retained.

## What the identifiers mean

The [source generator](Variants/Generate.ps1) starts from the [F study](../Fallback/README.md) and emits separate types. No policy branch is placed in the timed tracker. `B` is the existing 32-item locking implementation. The `C` diagnostic uses prebuilt typed entries for arrays. C is present only in the raw comparison and rate data and is excluded from selection, validation and memory comparisons. F1 tests the exact sealed sync and async ordinary Defer wrappers and has separate appends for both hits and the generic path.

| ID | Change |
|---|---|
| G11, G12 | Complete the state check inside each branch, then converge on a single append. G11 uses a boolean, G12 skips the append with a local jump. |
| G21, G22, G23 | Outline compaction and threshold update, capacity miss, or initial allocation respectively. |
| G24, G25 | Outline all three, then also move the unsupported-element exception to a non-inlined helper. |
| Y21–Y25 | Repeat G2 on the original B loop with no exact Defer probes. |
| G31 | Let the compiler decide for AppendLiveLocked and GuardEntries.Add. Keep the original TryTrackLocked annotation. |
| G32–G35 | Use G24 with append/add inlining set to aggressive/default, default/aggressive, never/aggressive or aggressive/aggressive. G35 intentionally replicates G24 under a different type name to show variation. |
| G41, G42, G43 | Interleave sync first, interleave async first, or test the base class before the exact wrapper. |
| G51, G52 | Use a checked slot reference or a proven in-range Unsafe.Add. G52 uses checked access after growth. |
| G53, G54 | Outline capacity misses and return early on first allocation, with checked or unchecked in-range access. |
| G55 | Use span foreach in place of the explicit post-increment index. |

| Combination | Dispatch | Slow paths | Slot | Inlining |
|---|---|---|---|---|
| X01 / X02 | G11 / G12 | G24 | Original | Both aggressive |
| X03 / X04 | G11 / G12 | G24 | G51 | Both aggressive |
| X05 / X06 | G11 / G12 | G24 | G52 | Both aggressive |
| X07 / X08 | G11 / G12 | G24 | G53 | Both aggressive |
| X09 / X10 | G11 / G12 | G24 | G54 | Both aggressive |
| X11 / X12 | G11 / G12 | G25 | G54 | G32 |
| X13 / X14 | G11 / G12 | G25 | G54 | G33 |
| X15 / X16 / X17 | G41 / G42 / G43 | G25 | G54 | Both aggressive |
| X18 | F1 | G25 | G54 | Both aggressive |

G54 uses `MemoryMarshal.GetArrayDataReference` and `Unsafe.Add` only after an unsigned index comparison against the current array length. Capacity changes use a new checked reference. Custom types still go through interface dispatch. Each version reads an input element once and preserves null and base validation, active checks, self handling, getter effects, compaction, add, then count updates. No cached guard, field, additional retained slot or new static cache is needed.

## Timing protocol

- Windows x64. [Validation.csv](Results/Validation.csv) records .NET 8.0.34, 9.0.23, 10.0.16 and 11.0.1, with one Workstation or four Server heaps. JIT tiering is enabled, call counting delay is zero and tiered PGO is explicitly on or off. Eight independently published Native AOT programs verify their runtime, GC mode and actual heap count. Tiered PGO does not apply to native code.
- [BenchmarkDotNet 0.15.8](Bench/Program.cs) measures 45 policies × 11 cases × four .NET 11 JIT configurations. An explicitly configured process runs each GC/PGO pair with InProcessEmit, MemoryDiagnoser, five warmups and 12 monitoring iterations, retaining outliers. Registration times 256 batches per iteration. One real registration takes a recycled array into each tracker before measurement. The next 31 guards fill the primary array. The overflow case adds 64 after the prefix. Cold adds 32 to fresh trackers without priming, so a previously recycled array may benefit the first tracker. Lifecycle covers 512 complete 32-guard batches. Contention uses four Parallel.For workers sharing one tracker with 128 batches and includes scheduling. These are short monitoring iterations. Inspect the exported distributions before interpreting small differences.
- [Study.cs](Study.cs) measures the actual 32-item warm registration API in all 24 configurations using the same statically compiled calls under Native AOT and JIT. It keeps construction, disposal, verification and allocation counter reads outside the timer. The common delegate and timer resolution matter at nanosecond scale. It uses processor 4 when available, five mixed training passes, three warmups and nine rotations with a five-position stride. Each rotation takes max(1, floor(512 / length)) samples per policy. Each call uses a new tracker. No allocation assertion covers guard creation or native handles. `cycle` includes the harness.
- [Patterns.cs](Patterns.cs) defines 159 cases with reproducible [bit masks](Results/Masks.csv). One means an exact ordinary wrapper hit. Zero means explicit integer state, From, or a user subclass. Sync and async alternate starting with sync except in the explicit ratio controls. Arrays test grouped hits first or last, evenly spaced hits in both phases, three seeded shuffles, and an isolated miss at either end. Controls include sync ratios, direct argument lists, large batches and an all-hit repeat. [Placement](Results/Placement.csv) and [controls](Results/Controls.csv) expose these cases separately.
- Percentages first compare medians against the matching B32 within each configuration and input. The three shuffles are collapsed into one placement category, then medians are taken across configurations, families and placements. [Rates](Results/Rates.csv) also counts wins on uncollapsed samples. The score gives equal geometric weight to all misses, half hits and all hits. It ranks only the tested grid. [PerCase](Results/PerCase.csv) gives absolute ns/guard, quartiles, maximum measured bytes, matched changes and paired-round sensitivity.
- Some initial processes overlapped compilation, memory probes or diagnostics on the same host. A fresh [confirmation run](Confirm.ps1) repeats the full .NET 11 registration grid in reverse GC/PGO order and runs a shorter BenchmarkDotNet candidate list. These samples remain separate. Tiny differences, cache state, tier promotion and process placement limit confidence in strict rankings.

## Size and lifetime

- [MethodSizes.cs](Bench/MethodSizes.cs) listens to runtime method-load events in a separate process. Include the tracker, entry owner and async state machine. Count the last emitted body per method and separately all distinct native addresses, including tiered versions. [CodeWorkload.cs](Bench/CodeWorkload.cs) exercises successful registration, compaction, expansion, cleanup and the invalid-item throw. The report requires an optimized core for every candidate. Retry a diagnostic process if any tier is missing. Interleaved disassembly text can omit method ends, so the text dumps are supplemental. Counts depend on the observed workload. Shared framework methods and uncalled code are outside these totals.
- Native totals sum tracker and nested MethodCode entries in ILC maps, excluding the C control's TryTrackEntriesCore from B. The map describes emitted code before final linking. [Size.ps1](Size.ps1) publishes a separate [minimal program](Smoke/Program.cs) from the same measured assembly for seven finalists. [Images.csv](Results/Images.csv) records exact file sizes, PE SizeOfCode and SHA-256 values. With .NET 11 Workstation, X04 and X10 added 244 and 241 bytes of attributed AOT method code relative to B. Both final images remained 1,474,048 bytes with SizeOfCode 875,008. Alignment and linker decisions can hide small changes.
- [Resident.ps1](Resident.ps1) starts 3,240 fresh processes, one policy per process, three rounds per configuration. [Diagnostics.cs](Diagnostics.cs) records process working set before the workload and after two post-warmup forced collections, private bytes and managed heap. The [memory table](Results/Memory.csv) includes ranges and baseline-adjusted values. The launcher for this run allowed ten parallel processes. Initial timed-out diagnostics were discarded and the full set was rerun. Working set includes shared pages, the host, JIT and the common test executable. Median paired differences for X04 were −14 KiB JIT and +122 KiB native, with typical within-configuration ranges of 838 and 1,112 KiB. These data cannot guarantee equal resident memory for a replacement.
- Original and generated tests check the same ownership, order, exceptions, rollback, finalization, weak handles, mutation, reimplementation of interface getters and concurrent access. In addition to x64 we checked layout, races and boundaries on the installed .NET 10 and .NET 11 x86 runtimes. Every JIT tracker and owner measured 40 / 32 bytes on x64 and 24 / 16 on x86. Each retained array held 32 slots, with zero retained overflow capacity. All four shipped assemblies matched their initial SHA-256 hashes.
- The [transition probe](../Fallback/Transitions/Program.cs) releases the previous root inside another getter. [Liveness.csv](Results/Liveness.csv) includes 18,000 observations across ten positions in eight Workstation JIT configurations. There were zero surviving targets in these observations. Collection timing on other runtimes remains implementation-dependent.

## Reproduce

Use a fresh output folder, PowerShell 7.2+, Windows x64 with MSVC and Windows SDK, the repository SDK and .NET 8–11 runtimes. Run from the Raii repository root. The build and publish scripts accept `-Offline` for an already populated package cache. Keep separate framework publishes sequential because they share project assets. Run timing, validation and diagnostics serially when repeating the study. The build after publishing restores the full list of target frameworks.

```powershell
$lab = 'benchmarks/RaiiTracker/HotPath'
$verify = 'benchmarks/RaiiTracker/Validation/Verify.ps1'
$out = 'output/hotpath-new'
dotnet build TedToolkit.Raii.slnx -c Release -m:1
& $verify $out -Snapshot
& "$lab/Run.ps1" $out -Stage Build
& "$lab/Run.ps1" $out -Stage Pairs
& "$lab/Publish.ps1" $out
dotnet build TedToolkit.Raii.slnx -c Release -m:1
& $verify $out -Fallback
& "$lab/Run.ps1" $out -Stage Bench -Framework net11.0
& "$lab/Confirm.ps1" $out
foreach ($stage in 'Tests','Regression','Check','Events') {
    & "$lab/Run.ps1" $out -Stage $stage
}
& "$lab/Run.ps1" $out -Stage Disasm -Framework net11.0 -GCMode workstation
& "$lab/Transitions/Run.ps1" $out
& "$lab/Resident.ps1" $out -Width 10
& "$lab/Size.ps1" $out
& "$lab/Audit.ps1" $out
dotnet "$lab/Analysis/bin/Release/net11.0/Analysis.dll" $out
& "$lab/Pack.ps1" $out
```

[Analysis/Program.cs](Analysis/Program.cs) validates row counts, sample order, masks, environments, test totals, optimized cores and memory coverage. Run it against the extracted `measurements` directory to replay a captured study. The ZIP also contains generated C# source, the measured managed tracker and replay assemblies, BDN exports, maps and raw evidence. The repository [Results](Results) directory is the frozen comparison. For a new run the new tables remain under the chosen output path.
