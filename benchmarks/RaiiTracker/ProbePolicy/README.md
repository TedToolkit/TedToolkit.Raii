# RaiiTracker H1–H5, B-X04 and Z1–Z3

[Offline heatmap](Results/Report.html) · [All tables](Results/Report.md) · [Periodic and targeted inputs](Results/Stress.csv) · [Worst timings](Results/Tails.csv) · [BenchmarkDotNet](Results/Benchmarks.csv) · [Independent repeat](Results/Confirm.csv) · [Machine code](Results/Footprint.csv) · [Working set](Results/Memory.csv)

## Decision

Keep B32 in the shipping library. H3.4 (H34 in the data) leads the primary three-rate registration score on JIT and Native AOT. It keeps both exact Defer checks and folds three slow helpers into their callers. It is the strongest follow-up candidate for a mixed workload. The JIT all-miss result still includes 25 of 48 comparisons where H34 tied or lost to B. The code and working set results below also matter for a small library.

| Warm array | JIT 0% | JIT 50% | JIT 100% | AOT 0% | AOT 50% | AOT 100% |
|---|---:|---:|---:|---:|---:|---:|
| X04 | +7.72% | −8.89% | −24.23% | −1.42% | −17.27% | −38.32% |
| B-X04 | 0.00% | +1.51% | +3.54% | −3.23% | −2.60% | −2.38% |
| H34 | +0.53% | −13.29% | −28.49% | −4.07% | −21.15% | −40.77% |
| Z1 | +10.28% | −9.09% | −25.00% | 0.00% | −15.87% | −37.16% |
| Z2 | +10.32% | −6.88% | −24.01% | +4.00% | −11.04% | −36.91% |
| Z3 | +9.27% | −7.41% | −24.07% | +4.21% | −12.32% | −34.17% |

Changes are relative to B32 in the same process. Negative means less time. A hit is an ordinary synchronous or asynchronous Defer wrapper. All policies retain the same public calls. Keep guards rooted for the desired lifetime.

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

See the [public guide](../../../README.md) for ownership and array calls.

## Implementation key

[Generate.ps1](Variants/Generate.ps1) derives distinct C# implementations from the [G controls](../HotPath/README.md). [Policies.ps1](Policies.ps1) defines the IDs. Selection happens in the harness. No strategy field, retained guard, extra thread cache, per-batch table or public switch is required.

| ID | Implementation |
|---|---|
| B, C | Current B32 and a diagnostic with prebuilt typed entries. Only the registration harness includes C. |
| X04, X10 | Joined append with outlined compaction, capacity and allocation. X04 uses a checked slot, X10 uses a range-guarded direct reference and an early return on allocation. |
| BX | B-X04 keeps the X04 storage and slow paths with B's generic validation. This isolates the effect of the exact checks and their downstream code generation. |
| H11–H14 | Probe a prefix, then probe at a fixed stride from its last element. Prefix/stride pairs are 3/3, 3/5, 4/3 and 4/5. Any exact hit enables full probing through the end of this chunk. |
| H15 | Shift the H11 mask right one bit per element. |
| H21–H25 | Start sparse probing after consecutive misses. Threshold/stride pairs are 2/3, 3/3, 4/3, 3/5 and 4/5. An exact hit resets the miss counter. |
| H26 | Encode H22 with a single integer for misses and skips. |
| H31–H34 | Fold the capacity helper into Add. H32 folds in allocation too, H33 folds in compaction, H34 folds in all three. Growth and overflow remain separate. Acquire a checked slot after any growth. |
| H41–H44 | Return the primary slot by reference. H42 inlines the in-range case, H43 uses Unsafe.Add inside that unsigned bounds check, H44 also joins overflow and preserves fresh overflow allocation. |
| H51–H54 | Constant chunk length in the private core, span foreach, shared rejection exit, and all three together. |
| Z1, Z2, Z3 | H15 + H31 + H51, H22 + H31 + H51, H15 + H42 + H51 respectively. |

Each chunk starts from a fresh local state. Skipping an exact check always takes the general validation path. Each element is read once, with null and supported-type checks, tracker state, self handling, user getter behavior and accepted-prefix semantics preserved. Compaction, weak handle reuse, expansion and count updates remain ordered.

## Periodic inputs and worst arrangements

[Schedules.cs](Schedules.cs) adds 225 inputs to the earlier 159. A period of 2, 3, 4, 5, 7 or 8 has one hit or one miss at every possible phase, over explicit state, From and derived guard families. This gives 174 cases. For example, P3H0 hits at indices divisible by three. P3M2 misses at indices congruent to two. A 32-item chunk can end with a partial period. [Phases.csv](Results/Phases.csv) separates equal hit counts and also pools all phases with the −1 marker.

The other 51 inputs cover alignment and avoidance of the all-miss probe positions, 8/16/24-hit adversarial schedules for nine distinct rules, and repeated avoidance at lengths 31, 32, 33, 63, 64 and 65. The [dynamic program](Schedules.cs) minimizes exact fast-path hits for every budget from 0 to 32. It tracks position, hits consumed and probe state, retaining the smaller mask on ties. [MatrixChecks.cs](MatrixChecks.cs) cross-checks all 4,096 length-12 sequences per rule, then exercises actual registration and cleanup on the extra inputs. [WorstMasks.csv](Results/WorstMasks.csv) and [Routes.csv](Results/Routes.csv) report modeled routing counts. CPU time is measured separately.

For example, `00011011011011011011011011011011` places 20 ordinary guards between the 12 probes of H11, H15 and all three Z variants. All 20 go through generic validation. On this exact input Z2 took 11.13% longer than B under JIT and 9.83% longer under AOT. H34 handled all 20 through the exact path and saved 16.11% and 26.45% respectively. H12 can hide as many as 24 hits.

[Timing tails](Results/Tails.csv) take the median change across configurations per input before ranking inputs. A maximum is the slowest relative change observed on that grid. It is neither a worst-case latency guarantee nor a percentile of individual calls. H34's median / p95 / maximum on periodic inputs was −16.27% / +0.63% / +2.53% on JIT and −23.79% / −7.50% / −5.15% on AOT. Z2 reached +20.55% and +11.48%. [RepeatStress.csv](Results/RepeatStress.csv) rechecks the original worst input and also finds the new maximum for .NET 11 only.

## What repeated

On .NET 11 alone, the JIT periodic median for H34 moved from −16.11% to −14.91%. Its maximum moved from +6.50% to +9.63% and the worst phase changed. Z2 reached +28.11% and +30.61%. The all-miss H34 repeat cost +6.52% JIT and +1.56% native. Across the original four frameworks the JIT all-miss changes for explicit state, From and derived guards were −3.75%, −0.04% and +4.71%. Exact checks still cost time on some misses.

| .NET 11 BenchmarkDotNet, H34 vs B | First | Repeat |
|---|---:|---:|
| Warm ordinary registration | −20.94% | −30.79% |
| Whole ordinary lifecycle | −2.38% | −1.05% |
| Whole lifecycle on H22Worst16 | +8.40% | +4.44% |
| Four writers, mixed input | −7.47% | −9.71% |
| Disposed ordinary guards | −66.32% | −67.26% |
| Disposed derived guards | +8.33% | +7.30% |

The cost of creating, invoking and releasing guards dilutes the ordinary registration gain. The cold result moved from −51.82% to −0.89% and several lifecycle results changed sign. Treat those rankings as inconclusive. There are 3,000 main BenchmarkDotNet cases and 1,700 repeats. The separate registration grid contains 2,571,264 primary round values and 642,816 confirmation values.

## Timing protocol

- Windows x64. [Validation.csv](Results/Validation.csv) records .NET 8.0.34, 9.0.23, 10.0.16 and 11.0.1, with one Workstation or four Server heaps. JIT tiering is enabled, call counting delay is zero and tiered PGO is explicitly on or off. Eight independently published Native AOT programs verify their runtime, GC mode and actual heap count. Tiered PGO does not apply to native code.
- [BenchmarkDotNet 0.15.8](Bench/Program.cs) measures 30 policies × 25 cases × four .NET 11 JIT configurations. An explicitly configured process runs each GC/PGO pair with InProcessEmit, MemoryDiagnoser, five warmups and 12 monitoring iterations, retaining outliers. Registration times 256 batches per iteration. One real registration takes a recycled array into each tracker before measurement. The next 31 guards fill the primary array. The overflow case adds 64 after the prefix. Cold adds 32 to fresh trackers without priming, so a previously recycled array may benefit the first tracker. Lifecycle covers 512 complete 32-guard batches. Contention uses four Parallel.For workers sharing one tracker with 128 batches and includes scheduling. ProbeOnly runs 2,048 real 32-item calls per iteration with already disposed guards across ten schedules. This removes live append work and retains locking, state checks and dispatch. BDN flagged short monitoring iterations. Inspect the exported distributions before interpreting small differences.
- [Study.cs](../HotPath/Study.cs) measures the actual 32-item warm registration API in all 24 configurations using the same statically compiled calls under Native AOT and JIT. It keeps construction, disposal, verification and allocation counter reads outside the timer. The common delegate and timer resolution matter at nanosecond scale. It uses processor 4 when available, five mixed training passes, three warmups and nine rotations with a five-position stride. Each rotation takes max(1, floor(512 / length)) samples per policy. Each call uses a new tracker. No allocation assertion covers guard creation or native handles. `cycle` includes the harness.
- [Patterns.cs](Patterns.cs) retains 159 cases with reproducible [bit masks](Results/Masks.csv). One means an exact ordinary wrapper hit. Zero means explicit integer state, From, or a user subclass. Sync and async alternate starting with sync except in the explicit ratio controls. Arrays test grouped hits first or last, evenly spaced hits in both phases, three seeded shuffles, and an isolated miss at either end. Controls include sync ratios, direct argument lists, large batches and an all-hit repeat. [Placement](Results/Placement.csv) and [controls](Results/Controls.csv) expose these cases separately.
- Percentages first compare medians against the matching B32 within each configuration and input. The three shuffles are collapsed into one placement category, then medians are taken across configurations, families and placements. [Rates](Results/Rates.csv) also counts wins on uncollapsed samples. The score gives equal geometric weight to all misses, half hits and all hits. It ranks only the tested grid. [PerCase](Results/PerCase.csv) gives absolute ns/guard, quartiles, maximum measured bytes, matched changes and paired-round sensitivity.
- Some initial processes overlapped compilation, memory probes or diagnostics on the same host. A fresh [confirmation run](Confirm.ps1) repeats the full .NET 11 registration grid in reverse GC/PGO order and runs 17 BenchmarkDotNet policies in fresh processes. These samples remain separate. Tiny differences, cache state, tier promotion and process placement limit confidence in strict rankings.

## Size and lifetime

- [MethodSizes.cs](../HotPath/Bench/MethodSizes.cs) and [CodeWorkload.cs](../HotPath/Bench/CodeWorkload.cs) collect runtime method-load events in separate processes. The JIT total sums the latest observed bodies for the tracker, entry owner and async state machine. The all-versions column includes distinct native addresses across tiers. Every candidate requires an optimized core. Unexecuted methods and shared runtime code are outside this total. Interleaved disassembly is supplementary.
- AOT totals sum tracker and nested MethodCode nodes in the ILC map, excluding the typed control's TryTrackEntriesCore from B. For .NET 11 Workstation, H34 grew the registration core from 627 to 733 bytes versus X04, while the combined methods fell from 3,731 to 3,619 bytes. B still used just 3,487 bytes. JIT with PGO on reported 11,644 bytes for H34 versus 8,137 for X04 and 8,219 for B on this configuration. With PGO off the same totals were 4,608, 4,634 and 4,618. [NativeCores.csv](Results/NativeCores.csv) gives ILC map hashes. H53 and X04 have matching core hashes on .NET 9–11. Small timing differences alone cannot establish a benefit from that source change.
- [Size.ps1](Size.ps1) publishes a separate [minimal program](../HotPath/Smoke/Program.cs) per finalist from the same measured assembly. All 17 .NET 11 Workstation [images](Results/Images.csv) had 1,474,048 file bytes and 875,008 PE SizeOfCode bytes. Linker decisions and alignment can mask small changes.
- [Resident.ps1](Resident.ps1) ran 2,160 fresh processes, one policy per process, three rounds per configuration with up to ten processes at once. [Diagnostics.cs](../HotPath/Diagnostics.cs) captures process working set before the workload and after two forced collections, private bytes and managed heap. H34's median matched working-set differences versus B were +104 KiB JIT and +84 KiB native. The median within-configuration ranges for H34 were 1,098 and 1,318 KiB. Subtracting initial process working sets first gives −80 and +78 KiB. These measures include the runtime, shared pages and harness. None establishes equal resident memory for a replacement.
- All four production DLLs matched their initial SHA-256 hashes. Original and generated regression runs passed 1,856 and 50,112 tests respectively across 16 JIT configurations. Checks on those configurations, eight native configurations and .NET 10/11 x86 cover both finalization modes, 18,720 races, 118,560 boundary checks and 175,500 extra schedule checks. JIT tracker and entry owner sizes were 40 / 32 bytes on x64 and 24 / 16 on x86. Each retained array had 32 slots and zero overflow capacity. All 279,744 warm registration rows at lengths up to 32 recorded zero managed allocation in the timed operation. This excludes guard construction and native handle costs.
- The [transition probe](../Fallback/Transitions/Program.cs) releases the previous root inside another getter. [Liveness.csv](Results/Liveness.csv) covers 12,000 observations at ten positions across eight Workstation JIT configurations. No previous target survived in these observations. Collection timing depends on the runtime.

## Reproduce

Use a fresh output folder, PowerShell 7.2+, Windows x64 with MSVC and Windows SDK, the repository SDK and .NET 8–11 runtimes. Run from the Raii repository root. The build and publish scripts accept `-Offline` for an already populated package cache. Keep separate framework publishes sequential because they share project assets. Run timing, validation and diagnostics serially when repeating the study. The build after publishing restores the full list of target frameworks.

```powershell
$lab = 'benchmarks/RaiiTracker/ProbePolicy'
$verify = 'benchmarks/RaiiTracker/Validation/Verify.ps1'
$out = 'output/probes-new'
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
