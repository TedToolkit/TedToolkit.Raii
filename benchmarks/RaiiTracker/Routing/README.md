# RaiiTracker validation without a type cache

[Interactive tables](Results/Report.html) · [All 32 strategies](Results/Report.md) · [Summary](Results/Summary.csv) · [24 environments](Results/RepeatEnvironments.csv) · [Native AOT images](Results/Images.csv) · [Instruction counts](Results/Instructions.csv) · [Reproduction](#reproduce)

## Decision

Keep B32 in the package. No experimental implementation met all constraints. Public APIs, object layout and production binaries stayed unchanged.

| Strategy | Plain | Depth 16 | Poly 2–32 | Periodic | Four writers | Overall | AOT tracker |
|---|---:|---:|---:|---:|---:|---:|---:|
| B32 | 0 | 0 | 0 | 0 | 0 | 0 | 3,487 B |
| X1 | −28.29% | +0.97% | +0.62% | −0.82% | −0.11% | −1.01% | 3,643 B |
| Y7 | −28.43% | +1.88% | +1.62% | +0.47% | +1.14% | +0.01% | 3,644 B |
| W4 | −27.58% | −7.80% | +7.08% | +3.53% | +1.33% | +0.99% | 3,825 B |
| Y3 | −25.36% | −6.89% | +5.99% | +4.06% | +0.86% | +1.90% | 4,386 B |
| Y10 | −23.79% | −5.77% | +6.67% | +4.94% | +1.27% | +2.86% | 4,299 B |

X1 led the main 32-way test in both sweeps (−1.31%, −1.01%). It added 4.82% with PGO, saved 2.24% without PGO and saved 3.70% on Native AOT. Its forward and reverse repeat scores ranged from −2.11% to +0.16%. In the final serial BenchmarkDotNet jobs it won all four Plain cases but lost all four Poly cases by 1.1%–4.2%. The overall lead is too small to support a universal win. B32 led both PGO-on sweeps.

Y3 saved 18.26% on Async16 but lost 4.88% on Sync16. With Workstation PGO on, the alternating depth-16 batch took 48 class calls and 848 comparisons inside the helper on B32. Y3 took 33 calls and 563 helper comparisons, while its inline comparisons rose from 80 to 129. On aaEE the V5 bound reduced V4's 64 class calls to 49 compared with 48 for B32. V4's slowdown on that input fell from 28.28% to 12.34% with V5. One of the worst sequences for V5 was aaEaaaaa at +26.46%. A tighter bound on one kind of check still leaves prediction overhead.

### Correcting the low-level experiment

The original U1 and U2 have a runtime version guard. In .NET 11 Native AOT the disassembly of U1 shows construction of System.Version at the key read. The steady 32-element polymorphic batches allocated 1,024 B for U1 and 32 B for U2. The original probes cost far more on .NET 8, which makes those timing columns unsuitable for isolating pointer comparisons. The main and corrected cohorts are retained in full. All [corrected cells](Results/Preflight.csv) reported a median registration allocation of zero bytes per batch for U1R and U2R.

| Separate eight-way comparison | Plain | Depth 16 | Poly 2–32 | Overall | Single-candidate AOT tracker |
|---|---:|---:|---:|---:|---:|
| U1R | −29.98% | −31.21% | +12.00% | −8.22% | 3,737 B |
| U2R | −30.09% | +41.18% | +33.35% | +28.97% | 3,924 B |

U1R was the fastest experimental choice in this separate group. It still maintains two key slots. Its four-writer Deep time improved by 9.2%–18.1% across six configurations. Four-writer RoundRobin slowed down in five. In four extra BenchmarkDotNet jobs U1R lost the Poly case by 1.0%–39.5%. The [supplement](Results/ControlTimings.csv) also retimes all 25 witnesses. See [matched method sizes](Results/ControlCode.csv), [memory](Results/ControlMemory.csv), and [observed comparisons](Results/ControlInstructions.csv). These extra checks use three independent .NET 11 images per GC, 30 paired launches, 378 traced batches and 612 BDN cases. The control writers run in their own eight-policy assembly. On the measured x64 platform the raw key can avoid a Type object, but it neither removes cache maintenance nor establishes safety for untrusted loader lifetimes.

### Memory decision

With equal-length argument paths, median idle managed heaps for B32, X1, Y3, Y7 and Y10 were identical at 160,296 B on Workstation and 160,464 B on Server. P3 was 168 B above baseline in both cases. The 70 same-image controls each added 208 B at first GetType access and retained 168 B after collection at WarmPlain. Later dispatch growth sometimes changed the difference, so do not add 168 B to every type or instance. U3 had a 21–45 KiB larger median heap in the equal-length runs. No claim about a specific runtime table follows from heap deltas alone.

X1's equal-length idle working sets were 21,472 and 24,456 KiB compared with 21,528 and 23,740 KiB for B32. The shared JIT method totals were smaller with PGO on X1, but the .NET 11 AOT tracker grew by 156 B and the entire .text virtual size grew by 128 B. Working sets are noisy and do not give a hard upper bound.

## What was compiled

The [generator](Variants/Generate.ps1) specializes the actual lock, weak handles, disposal and compaction code before compiling. There is no strategy dispatch in the timed registration loop. The package continues to expose the [same calls](../../../README.md). These types are isolated in non-packable benchmark projects. C is a compatibility input to the original harness and excluded from timing. B represents B32. [L2](../Joined/README.md), [N1.3, N4.2 and P3](../Reuse/README.md) and [T4](../Adaptive/README.md) provide five additional controls.

| ID | Rule |
|---|---|
| U1 | P3 with two exact object type addresses. Reads the word before the first field on the lab's Windows x64 runtime. Keeps an integer per family per chunk. |
| U2 | N5.4's [bounded parent walk](../Reuse/Variants/Walk.cs) with the layout preflight on every call. Includes the existing GetType calls. |
| U3 | Two non-inlined calls to a generic `is T` helper. The inspected .NET 11 JIT used a shared canonical implementation with `CORINFO_HELP_ISINSTANCEOFANY`. |
| V1, V2 | Sync first or async first. The classified path shares one interface getter call and checks self only for async objects. |
| V3 | Try the family of the previous non-plain object first. |
| V4 | Independently remember the most recent non-plain family on even and odd indices. |
| V5 | V4 until the first failed async-first prediction on a sync object. Then use sync first for the rest of the chunk. |
| W1 | Sync-first prefix. Enter the V5 loop only after accepting a non-plain async object. |
| W2 | Expand the V5 loop two elements at a time with constant masks. Read the second element only after the first was accepted. |
| W3 | On the first wrong async-first prediction, transfer the unprocessed suffix to a separate V1 loop inside the same monitor. |
| W4 | Pack the two V5 lane bits and the disabled sentinel into one local integer. |
| W5 | Static switch on both supported base classes. Uses the original interface receiver in both arms. N1.3 uses pattern variables. Both inherit the inline append path. |
| X1 | L2 with an internal IsActive read equivalent to a volatile null test of _exitTask. No extra field. |
| X2 | Join the tracker gate after exact or base validation. Retain distinct ordinary disposed-state checks. |
| X3 | L2 with a non-inlined unsupported-input throw. |
| Y1–Y6 | V1, V5, W1, W2, W3 and W4 respectively combined with X1's active check. |
| Y7, Y8 | W5 with X1, then additionally outline the throw for Y8. |
| Y9 | U3 plus X1. |
| Y10 | W1 plus X1 and the non-inlined throw. [Selection](Variants/Choice.ps1) was frozen before both multiversion sweeps. |

[Matched changes](Results/RepeatContrasts.csv) show ratios between aggregate scores for closely related implementations. It is possible for different source forms to share machine code or show different PGO behavior. A small lead between two builds does not identify the cost of an instruction.

U1 and U2 use runtime-private layouts. U1 is valid only with the controlled, rooted types in this experiment. A raw type address cannot protect a collectible loader from unloading and address reuse. U2 checks known links before reading the parent chain. The normal library does not use either technique. The [follow-up control](Control/Variants/Generate.ps1) moves the version check to the host startup path before timing. U1R and U2R otherwise retain the same key and walk logic. Their [24-environment comparison](Results/Preflight.csv) includes the two original versions in the same process, with [separate scores](Results/PreflightSummary.csv). Keep this smaller comparison distinct from the initial 32-way test.

## Semantics and validation

* A batch keeps its original 32-item locking boundary. Plain sync and async sealed wrappers are always probed in that order in all fast variants. A plain hit leaves the prediction unchanged. Other elements use the absolute index within the chunk. Each chunk starts with a sync preference.
* A missing or unsupported input fails before the tracker gate. Each validated item checks whether disposal has started. Async self references skip the getter. Subclasses use `IRaiiGuard.IsDisposed`, preserving reimplementation, reentrancy and exceptions. Successful skips count toward the accepted prefix. Items are never pre-read, reordered or rooted in a type cache.
* Each V5-style policy does at most one extra base test per valid chunk compared with validating the same non-plain subsequence sync first. A correct async-first decision removes a test. A wrong one adds a test and disables both lanes. Failure of a sync-first probe incurs the same cost as the reference. This bound does not cover ordinary probes, PGO guards, parent comparisons or elapsed time.
* [Validation](Results/Validation.csv) covers 1,856 original and 57,536 adapted TUnit executions, 18,432 races, 116,736 boundary checks and 180,480 schedule checks. The ordinary TUnit suites use 16 JIT configurations. All 24 x64 configurations run the behavioral harness, including reimplemented getters, inheritance depths, prefix handling and cleanup. Two more x86 runs cover .NET 10 and 11. [Layout](Results/Layout.csv) verifies seven size windows and collectible unloads. The measured x64 sizes are 40 B per tracker and 32 B per owner. The x86 sizes are 24 B and 16 B. Four production DLLs matched their original SHA-256 values.
* The [instrumented build](Counters/Program.cs) also tests 65 exceptional or skipped prefix cases per policy, 2,080 in total. Instrumentation is compiled separately. All performance measurements use uninstrumented methods.

## Data and limits

The [pilot](Pilot.ps1) compared ten portable V/W rules on .NET 11 JIT with both GCs, PGO settings and orders. Each of Plain, depth 16, multi-type round robin and nine periodic cases has one quarter of the log weight. [W1 led](Results/Pilot.csv) at −6.16%. The pilot had 60 inputs and a provisional V5-based Y10, excluded from selection. Rerunning the pilot with the expanded 68-input harness uses the same 18 selection cases and can change training. The frozen pilot CSVs support exact selection replay.

The two full [sweeps](Sweep.cs) used 68 inputs, 32 policies, 32 rotating rounds per input, 20 batches of 32 live objects per round and both orders. Windows x64, .NET 8–11, Workstation and four-heap Server GC, JIT PGO on/off and Native AOT give 24 environments. AOT has no PGO toggle. Each sweep covers 104,448 cells. Setup and disposal are outside the registration stopwatch. The [initial](Results/Pairs.csv) and [repeat](Results/RepeatPairs.csv) cells retain ns and allocation totals across the measured intervals. The score takes the median of ratios to the same-round B, then the median over selected orders and environments per input, then the geometric mean over equally weighted inputs. Absolute ns use separate medians. Positive changes mean slower. The [repeat grid](Results/RepeatGrid.csv) drives the headline result. Timings overlapped other local jobs, including the version control sweep on some of the same cores. PGO history, CPU scheduling and executable layout affect rankings. These are descriptive runs without confidence intervals.

[Patterns](Patterns.cs) use A–E for sync classes with 1, 2, 4, 8 or 16 subclass edges and lowercase for async. X/x are ordinary Defer. The [search](Results/Search.csv) executes all 9,840 words of length 1–8 per alphabet over ABC, ABa, ABX, EeA, Eea, Eex, aeE and abE, including overlapping alphabets and shorter periods. Each word is repeated and truncated at 32. The harness asserts V5's bound on 78,720 words per policy. It keeps the first maximizers of key-plus-base tests and their excess over sync-first non-plain validation. B has no plain fast path, so its excess also includes classification of ordinary objects. U2 measures each explicit parent-to-base comparison. The [25 distinct witnesses](Results/Witnesses.csv) are timed on all policies with live inputs in 21 rounds of 24 batches for each .NET 11 environment. These are bounded search results, not a universal worst-case proof. [Training shifts](Results/Mismatch.csv) separately cover seven training profiles and ten subsequent inputs in two orders.

[Fixed writers](Results/Writers.csv) use a barrier with four long-lived workers sharing one tracker across 128 batches per round, 32 measured rounds and 14 input shapes. The overlap-only columns can sample different rounds for each policy. The main summary keeps all rounds. [BenchmarkDotNet](Results/Benchmarks.csv) covers 6,528 cases on .NET 11 JIT with four runtime configurations, 51 cases per strategy, five warmups and 12 measured iterations. In-process monitoring uses MemoryDiagnoser. Warm registration typically measures the remaining 31 items after one seed. Cold, overflow, lifecycle, probe and contention jobs exercise different work. [Confirmation](Results/Confirm.csv) and [final serial confirmation](Results/Serial.csv) each cover 1,428 cases on the same four logical processors, with the final confirmation started after the other timing jobs. Do not combine these different units and protocols into one ranking.

[Decisions](Results/Decisions.csv) counts evaluated conditions at source level. [Instruction hits](Results/Instructions.csv) are from 192 independent .NET 11 diagnostic processes, each with 21 marked inputs after mixed and polymorphic training. The trace distinguishes inline exact comparisons, repeated comparisons against the same target on one element, recognized helper calls and parent comparisons in selected helpers. Empty cells indicate unmeasured internals. PGO sometimes emits class-helper calls for cold sealed checks in a second loop. These calls delimit elements without being counted as inline comparisons. The U2 JIT filter excludes register comparisons for startup layout checks and the hand-written walk. [Duplicates](Results/Duplicates.csv) and the raw hit logs support audit. These metrics overlap. They exclude interface dispatch internals and cannot be added to source counts.

[Method sizes](Results/Methods.csv) aggregate the last observed JIT body per method ID or AOT MethodCode entries for each tracker and nested types. [Images](Results/Images.csv) gives independent tracker, whole-image method and PE .text sizes on .NET 11 AOT. [Resident samples](Results/Resident.csv) cover 2,304 fresh processes across the entire matrix. [Solo samples](Results/SoloSamples.csv) use 64 single-tracker images and 320 fresh launches, each paired with an instrumented replay at the same image base. One Y10 Server trace recorded the initial 128-slot creation twice. Its original log is retained. Replaying the same measurement executable produced the expected sequence and matched address, allocations and maxima. Of the 320 launches, 271 ended at 4,096 dispatch slots, 48 at 8,192 and one at 16,384. [Events](Results/CacheEvents.csv) attribute growth by stack. [Equal-length paths](Results/Balanced.csv) use another 320 fresh launches to control for argument string length. [First-access controls](Results/PrimeSummary.csv) add a single GetType call in 70 same-image pairs. Working set, managed heap after collection and per-operation allocation answer different questions.

## Reproduce

Run in the Raii repository on Windows x64 with the matching .NET SDKs, Native AOT toolchain, Windows debugger libraries and PowerShell 7.2 or later. Use a new output directory. Adapt CPU indices to the machine. Run each line after the preceding stage finishes to reduce background contention.

```powershell
$lab = 'benchmarks/RaiiTracker/Routing'
$out = 'output/routing-new'
$check = 'benchmarks/RaiiTracker/Validation/Verify.ps1'
dotnet build TedToolkit.Raii.slnx -c Release -m:3
& $check $out -Snapshot
& "$lab/Pilot.ps1" $out
Copy-Item "$out/pilot/Pilot.csv" $out
& "$lab/Run.ps1" $out -Stage Build
& "$lab/Publish.ps1" $out -Stage Build
& "$lab/Solo/PublishAll.ps1" $out -Width 5
& "$lab/Writers/Run.ps1" $out -BuildOnly
& "$lab/Control/Run.ps1" $out
dotnet build TedToolkit.Raii.slnx -c Release -m:3
& "$lab/Validate.ps1" $out -Stages Check,Tests,Regression,Events -Width 2
& "$lab/Matrix.ps1" $out -Stage Check -Modes native -CPU 4,6
& "$lab/Inspect/Run.ps1" $out
& $check $out -Fallback
dotnet "$lab/Counters/bin/Release/net11.0/Counters.dll" $out *> "$out/search.log"
& "$lab/Matrix.ps1" $out -Stage Pairs -CPU 10,12,14,18,20,22
& "$lab/Matrix.ps1" $out -Stage Pairs -CPU 22,20,18,14,12,10 -Reverse
& "$lab/Matrix.ps1" $out -Stage Shift -Framework net11.0 -CPU 18,20,22,24
& "$lab/Matrix.ps1" $out -Stage Shift -Framework net11.0 -CPU 24,22,20,18 -Reverse
& "$lab/Bench/Run.ps1" $out -CpuMask 0x154
& "$lab/Writers/Run.ps1" $out -SkipBuild -CpuMask 0x15400
& "$lab/Resident.ps1" $out -Runs 3 -Width 6
& "$lab/Repeat.ps1" $out
& "$lab/Solo/Paired.ps1" $out -Runs 5
& "$lab/Solo/Balanced.ps1" $out
& "$lab/Solo/Prime.ps1" $out
& "$lab/Solo/Run.ps1" $out -Stage Count -Width 5
& "$lab/Solo/Run.ps1" $out -Stage Count -Width 2 -Resume
pwsh -NoProfile -File "$lab/Bench/Confirm.ps1" $out
pwsh -NoProfile -File "$lab/Bench/Confirm.ps1" $out -FinalPass
& "$lab/Control/Extra.ps1" $out
dotnet "$lab/Analysis/bin/Release/net11.0/Analysis.dll" $out
& "$lab/Pack.ps1" $out
& "$lab/Replay.ps1" $out
```

[Pack](Pack.ps1) includes sources, generated loops, measurements, debugger evidence and maps. [Replay](Replay.ps1) uses the locally compiled analysis and counter tools, replays the archive and checks every frozen report against Results. A new measurement will differ from the frozen study. Update the snapshots intentionally before replaying a newly measured archive.
