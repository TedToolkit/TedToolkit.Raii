# Sharing the registration fast path

The [next study](../BranchLayout/README.md) freezes FuseTailInline as its parent and changes the inlining boundary for primary writes.

[Production source](../../../src/TedToolkit.Raii/RaiiTracker.cs) · [Seven baselines](Results/Release/ProductionRank.csv) · [Per API](Results/Release/ProductionComparison.csv) · [Layouts](Results/Tail/Matched/Sensitivity.csv) · [Replay](Replay.ps1)

## Decision

We selected **FuseTailInline** with a direct JIT write for primary misses. Server GC hot registration was the main selection criterion. The primary handle check and count update now live in `TryAppendLocked` for scalar, JIT batch, suffix and Native AOT batch registration. A hit skips the threshold check. The out-of-line `AppendMiss` handles a negative count, scanning and insertion. It selects the array once and inlines overflow writes. JIT can call the primary writer directly below index 32. The Native AOT compiler removes this JIT-only branch. The JIT validation loop and the Native AOT segment scanner keep their previous behavior. No public signatures, object fields, per-thread storage, handle lifetimes or lock boundaries changed.

A reusable slot must have an unsigned index below the primary length, at most 32. The scan threshold is at least 32. A negative snapshot fails the unsigned range check and the miss path rejects it even when asynchronous retry publishes a new count. The snapshot follows the user getter. Only a successful scan can refresh the insertion index. At the scan threshold the primary array is full, and compaction frees or moves the entire discarded suffix, including nested appends. Its next slot cannot own a cached handle. First acquisition still checks the swapped array again. [Regression tests](../../../tests/TedToolkit.Raii.Tests/Recovery/TrackerRecoveryTests.cs) exercise the transition from scalar to batch and back across both array boundaries.

## Native AOT results

[Paired changes](Results/Release/ProductionRank.csv) in elapsed time, in percent. Negative values indicate faster execution. These are independent publications of the final source.

| Reference | GC | Plain | First | P16x32 | Spill | Scan | Sizes | Four | Score |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|
| Mix52 | Server | −6.24 | +1.74 | −1.56 | −1.27 | +1.54 | +1.07 | −1.07 | −1.78 |
| Mix52 | Workstation | +3.21 | +1.25 | +0.72 | +5.37 | +3.06 | +3.06 | −4.53 | +0.09 |
| Mix52 | Both | −1.63 | +1.50 | −0.42 | +1.99 | +2.30 | +2.06 | −2.82 | −0.85 |
| Mix48 | Server | −6.23 | +1.21 | +1.47 | −0.07 | −5.09 | −1.74 | −3.36 | −3.40 |
| Mix48 | Workstation | +3.15 | −0.02 | −2.68 | +4.81 | −1.42 | −0.89 | −2.50 | −1.24 |
| Mix48 | Both | −1.65 | +0.59 | −0.62 | +2.34 | −3.27 | −1.32 | −2.93 | −2.33 |
| SplitLocal | Server | −3.30 | −0.28 | +0.01 | −7.62 | −11.97 | −9.74 | −3.63 | −3.90 |
| SplitLocal | Workstation | +1.96 | +1.97 | −1.06 | −3.74 | −8.30 | −9.04 | −8.13 | −2.43 |
| SplitLocal | Both | −0.71 | +0.84 | −0.53 | −5.70 | −10.16 | −9.39 | −5.90 | −3.17 |
| M4 | Both | −7.52 | +2.14 | −0.50 | −3.32 | −8.19 | −6.56 | −6.89 | −6.12 |
| L2 | Both | −11.63 | −0.01 | −3.10 | −2.89 | −11.52 | −9.46 | −8.60 | −7.37 |
| G5 | Both | −10.51 | +1.83 | −1.25 | −5.19 | −10.45 | −7.88 | −6.24 | −6.77 |
| Mix1 | Both | −41.61 | −6.21 | +0.62 | −7.72 | −10.92 | −16.41 | −13.97 | −22.91 |

[Server Plain](Results/Release/ProductionComparison.csv) took 163.27 ns for Track, 163.42 ns for Discard and 164.84 ns for Count per 32 guards. Paired improvements vs Mix52 were 5.79%, 6.32% and 6.00%. [Plain won 16 of 16 blocks](Results/Release/Spread.csv) on Server, with 0.90% median absolute A/A and 2.52% B/B differences. On Workstation it won 1 of 16, with 1.20% A/A and 1.90% B/B. Server 96+32 changed by −1.38% and 4,096 by +2.19%. Workstation spill and first use remain trade-offs. The pooled score favors production by 0.85% with the stated weights. There is no universal speedup.

[Four writers](Results/Release/Overlap.csv) are particularly noisy. The four-writer group won 10 of 16 blocks on each collector. Only 136/768 Server and 200/768 Workstation Plain rounds had four-way overlap for production. In the [separate concurrency sweep](Results/Release/Lanes.csv), Server shared-four Plain P99 rose from 38.25 to 48.60 µs per batch even as throughput increased. Workstation P99 fell from 42.80 to 39.20 µs. The shared executable showed slower four-writer results on Native AOT. These results do not establish lower tail latency.

## JIT and BenchmarkDotNet

[Fresh process blocks](Results/Release/JitPaired.csv) compare production to Mix52. The [last column](Results/Release/JitPairedMix48.csv) uses Mix48 to check the earlier Server regression. [Per-API timings](Results/Release/JitApi.csv) show median ns per batch and wins in 18 paired blocks. The [shared host](Results/Release/SharedComparison.csv) includes all seven controls in all six modes.

| GC / Tiered PGO | Plain | First | P16x32 | Spill | Scan | Four | Plain vs Mix48 |
|---|---:|---:|---:|---:|---:|---:|---:|
| Server off | −1.79 | −0.54 | −2.045 | −5.57 | −1.295 | −6.16 | −1.36 |
| Server on | −2.535 | +0.235 | +0.165 | −5.88 | +0.145 | −5.645 | −2.88 |
| Workstation off | −2.7 | +0.735 | −1.7 | −5.305 | +0.33 | −6.945 | −2.67 |
| Workstation on | −2.005 | −0.83 | −0.165 | −3.735 | +1.67 | −4.145 | −2.665 |

[BenchmarkDotNet](Results/Release/Bench/Paired.csv) checks cold and partially cached registration with identical inputs for Mix52 and production. One invocation alternates 192 paired blocks. Three warmups precede nine measured iterations per workload. Nested clocks isolate registration while the outer clock covers setup, disposal and verification. [Raw iterations](Results/Release/BenchRounds.csv) include both time and allocated bytes.

Server cold Plain changes for Track, Discard and Count were −0.44%, −0.88%, −0.59% without PGO and −0.28%, −0.16%, −0.31% with PGO. Workstation ranged from −1.81% to +0.09%. Allocations matched in each paired Plain case. On Workstation the partial-progress case added about 15% in both modes. [Reversing the two implementations](Results/Release/PartialSummary.csv) still made the second position slower by 16.04% and 16.20%. The B/B control also showed +15.64% without PGO. The effect follows measurement position, so those samples do not isolate an implementation regression.

The [shared stress run](Results/Release/Checks.csv) showed +22.42% in Server Native AOT time per guard across sizes. [96 additional independent launches](Results/Release/StressSummary.csv) compared two replicas per version over 12 balanced blocks on each collector. Each process used three timed windows of 131,072 items per size. Changes for 32, 128, 4,096 and 16,384 guards were −3.25%, −1.27%, −1.85% and −1.87% on Server, and −1.42%, −0.50%, −0.32% and +0.96% on Workstation. Allocation medians matched. See [individual windows](Results/Release/Stress.csv), [lifetime checks](Results/Release/FinalChecks.csv) and the [larger input grid](Results/Release/FinalSummary.csv).

## Machine code and memory

| Windows x64, .NET 11.0.1 | Mix52 | Production |
|---|---:|---:|
| Native AOT mapped tracker methods | 4,412 B | 4,304 B |
| GenericRange | 610 B | 555 B |
| Static instructions / register moves / branches | 174 / 16 / 35 | 160 / 12 / 31 |
| Scan entry / segment loop | 264 / 160 B | 264 / 160 B |
| JIT optimized methods, PGO off, either GC | 5,047 B | 4,829 B |
| JIT optimized methods, Server PGO on | 7,078 B | 6,784 B |
| JIT optimized methods, Workstation PGO on | 6,986 B | 6,760 B |
| OptimizedRange PGO off / Server on / Workstation on | 828 / 1,022 / 1,010 B | 811 / 997 / 997 B |

[ILC map comparison](Results/Release/Methods.csv) checks every mapped method length and compiler hash across the candidate, production and both replicas per collector. [Linked bytes](Results/Release/Linked.csv) match for the candidate and package registration loop. Other bytes in the executable can differ. The code section shrank by 160 B for each GC. SplitLocal still has a smaller tracker at 4,232 B. [Iced listing](Results/Release/Native.asm.txt) counts static instructions including exits. The [optimized JIT trace](Results/Release/Shipping/Sizes.csv) sums observed optimized bodies. Server with PGO compiled 20 methods for Mix52 and 21 for Package. Each other comparison includes 21 on each side. Stack-addressing lines excluding LEA in OptimizedRange fell from 31 to 30. These are static counts. They do not measure executed instructions or prove register spills. [Tier detail](Results/Release/Shipping/Tiers.csv) shows which methods reached optimization.

[Isolated processes](Results/Release/Resident.csv) reported 72 B for the tracker and its entries holder in all 512 launches. Post-drain managed heap medians matched at 69,048 B on Server and 68,904 B on Workstation. The median working set changed by −20 KiB and −2 KiB, private bytes by −36 KiB and +6 KiB. Median hot registration allocations were zero. [Shared-host medians](Results/Release/MemoryMedian.csv) show 0–8 B higher managed heaps and working-set differences from −120 KiB to +724 KiB. Storage bounds are unchanged. Process residency fluctuates and is not guaranteed to stay flat.

## Which alternatives mattered

[Variant.ps1](Variant.ps1) generates the requested 31 candidates from [Mix52](Mix52.cs.txt). [Fuse.ps1](Fuse.ps1) tests sharing after the initial screen. Variant selection occurs at build time. The library contains only the selected implementation.

| IDs | Changes in order |
|---|---|
| A1–A6 | Restore SplitLocal registration with the current scan, use the general writer for primary misses, outline primary/overflow selection, outline the entire miss, check primary capacity first, return a post-scan index |
| B1–B5 | One writer for both arrays, primary forwarding method, separate growth on JIT, optimize Add from first use, direct JIT overflow plus one primary writer |
| C1–C5 | JIT batch reuse first, local handle after threshold, local handle before threshold, outline miss, return early on reuse |
| D1–D5 | Move rare validation to the end, join successful validation, outline generic validation, reorder generic validation, share the failure exit |
| Mix59–63 | A1+A2, A1+A2+B3, A5+B2, A1+A2+C1, A1+A2+C2 |
| Mix64–68 | A1+A2+C3+C4, A1+A2+B3+C3+C5, Mix64+D1, Mix64+D3, Mix64+D4+D5 |
| Fuse / FuseCold / FuseOverflow / FuseCompact | Share reuse and append across all callers, outline its miss, keep direct overflow, combine shared append with D4+D5 |
| FuseInline | Force the sole general writer into FuseCold's outlined miss |
| FuseTail / FuseTailInline | Select the array inside AppendMiss, then additionally inline the overflow writer |

The [initial AOT screen](Results/ScreenRank.csv) ran 304 launches. C2 led the score at −3.54% vs Mix52, but both C2 and C4 generated the same Server code-section hash as Mix52. They only change JIT code. A5 added 5.98% to Plain across collectors. A2 led the [four-block confirmation](Results/ConfirmRank.csv) at −4.33% across collectors. In [another six blocks](Results/Overflow0/DirectRank.csv) its Server Plain time increased 1.69% and the [JIT rotation](Results/RotatedRank.csv) showed +4.94% with Server PGO off. The other A2 runs are [4](Results/Overflow4/DirectRank.csv), [13](Results/Overflow13/DirectRank.csv), [37](Results/Overflow37/DirectRank.csv) and [73](Results/Overflow73/DirectRank.csv).

The [12-block hot-only rotation](Results/DirectRank.csv) favored FuseCold for Server Plain at −2.88% vs Mix52 and +1.79% vs SplitLocal. Fuse, Mix64 and Mix68 took 0.93%, 0.93% and 2.56% longer than Mix52. Fuse had the best five-layout overall score at −1.23%. FuseCold scored +0.45% but led that shortlist on Server Plain in the default hot-only comparison and reduced the code in both runtimes. This led to a first complete run with FuseCold.

[Forcing inlining](Results/Inline/ConfirmRank.csv) saved another 22 B and brought first use within 0.03% of Mix52 across both collectors. Spill still cost 5.79% more and scan rose 5.99%. In the [six-position JIT rotation](Results/Inline/RotatedRank.csv), Server Plain was +1.26% without PGO and +2.45% with PGO, compared with −0.34% and −0.26% for FuseCold. This follow-up used 128 AOT launches.

### Why the first candidate changed

[FuseCold in 512 launches](Results/ProductionRank.csv) beat Mix52 on Server Plain in [all 16 blocks](Results/Spread.csv) by a median 4.73%. But it lost every spill block on both collectors. For Server, 96+32 was +15.79% and 4,096 was +13.87%. It added 2.84% to the time score across collectors. The first JIT comparison shows [hot registration](Results/JitPaired.csv) at −2.35% and −2.19% on Server with PGO off and on. [Cold Track](Results/Bench/Paired.csv) increased 6.96% and 6.62%. This path went from AppendMiss through Add before reaching the array-specific writer.

The [next 288 launches](Results/Tail/ConfirmRank.csv) rotated four alternatives and two references through every position. FuseOverflow won the pooled score by a narrow margin over FuseTailInline (−1.07% vs −0.99%). On Server, FuseTailInline led both Plain (−5.35% vs +0.10%) and the time score (−2.90% vs −1.35%). Its Workstation Plain time was +3.88%. It used 4,304 B against 4,427 B for FuseOverflow. This determined the AOT choice. The [eight-position JIT test](Results/Tail/RotatedRank.csv) showed mixed results, including +7.88% Server Plain with PGO. In [the same 12 AOT blocks](Results/Tail/ConfirmComparison.csv) all three Plain APIs beat Mix52 on Server in every block. The 96+32 case was −0.25% and 4,096 was −1.92%. The production code sends JIT primary misses directly to AddPrimary to remove one cold call. The final JIT and BenchmarkDotNet runs above include this change. All AOT method hashes and linked range bytes still match FuseTailInline.

## Placement and measurement limits

[Matched five-layout check](Results/Tail/Matched/AcrossLayouts.csv) for FuseTailInline. All five placements used logical CPU 24, six mirrored blocks, two copies of each of three policies per GC and 360 launches in total. The table shows Server GC elapsed time changes in percent.

| Startup steps | Range RVA | Plain vs Mix52 | Plain vs SplitLocal | First vs Mix52 | Spill vs Mix52 | Four vs Mix52 |
|---|---|---:|---:|---:|---:|---:|
| 0 | CFA0 | +0.93 | +2.29 | +2.74 | −3.87 | +2.86 |
| 4 | D1C0 | +3.71 | +2.67 | +3.41 | +0.06 | +1.01 |
| 13 | D220 | +0.68 | −1.23 | +3.31 | −1.66 | +5.06 |
| 37 | D340 | +1.01 | −0.26 | +2.92 | +0.55 | +0.78 |
| 73 | D4E0 | +0.88 | +1.11 | +4.37 | +3.39 | +0.52 |

Server Plain was 1.44% slower than Mix52 and 0.91% slower than SplitLocal on average on this processor. The [original comparison](Results/Tail/AcrossLayouts.csv) used CPU 4 for the default placement and CPU 24 for the shifted runs. Even at CFA0 the direction changed between processor groups. The 6.24% gain in the full CPU 4 production rotation does not generalize to CPU 24. The matched comparison uses a smaller set of controls and fewer blocks. The data cannot attribute the difference to alignment alone. The JIT results and smaller methods favor this implementation, with a measurable risk on Native AOT workloads like the CPU 24 runs.

### Earlier layout screen

[Five placements](Results/AcrossLayouts.csv) used the same source with unrelated startup padding outside the timer. The linked loop occupied the same address for both implementations within each placement. [Operand changes](Results/OperandChanges.csv) include shifted instructions and changed jump targets. The table compares FuseCold with Mix52 on Server GC.

| Startup steps | Range RVA | Plain | First | Spill | Scan | Four |
|---|---|---:|---:|---:|---:|---:|
| 0 | CFA0 | −2.37 | +1.71 | +5.65 | −9.92 | −11.01 |
| 4 | D1C0 | +0.32 | +4.12 | +4.01 | −2.16 | −0.22 |
| 13 | D220 | −4.55 | −0.65 | +2.23 | −17.56 | −13.62 |
| 37 | D340 | +0.91 | +2.94 | +9.59 | +28.95 | −22.44 |
| 73 | D4E0 | −7.71 | +2.60 | +15.47 | +21.73 | −3.26 |

Server Plain averaged −2.73% vs Mix52 and +1.22% vs SplitLocal across the five placements. The scan result varies sharply, even with the same scanner. The default confirmation used logical CPU 10, the four added placements used CPU 24. Padding also moves unrelated code. These runs cannot separate alignment, thread scheduling and clock variation. The speed advantage over SplitLocal remains sensitive to the executable and host.

### Definitions and coverage

* The seven baselines are Mix52 (`Before`), Mix48, SplitLocal, M4, L2, G5 and Mix1 (`Legacy`). During JIT screening `Package` is a duplicate Mix52. The first full run used FuseCold. Results under [Release](Results/Release) use the final production file.
* [Plain](../HotRange/Matched.cs.txt) registers 32 alternating ordinary synchronous and asynchronous Defer guards with warm handles. Track, Discard and Count use TrackRange, TryTrackRange ignoring progress, and TryTrackRange reading progress. First measures one guard. Tail31 measures the next 31. Construction and disposal surround the timer. Every measured call checks disposal and progress where applicable.
* [Native AOT](../HotRange/Run.ps1) uses separate publishes with one policy under a common type name. The initial 38 subjects produced 152 images including replicas and both collectors. Four follow-ups added 16 images. The [confirmation](Results/ConfirmImages.csv) used 304 launches, [hot-only](Results/DirectImages.csv) 288, alternate placements 384 and the A2 check 360. Screens and short confirmations use mirrored orders and cover a subset of positions.
* [Production](Results/Release/ProductionImages.csv) uses all 16 positions once per image per collector, 512 fresh launches on CPU 4. Per-process medians feed a geometric mean of two copies within each block. The [analysis](../HotRange/Report.cs) takes the median of paired block ratios. Pooled GC ratios use equal geometric weights. The time score weights Plain three times, four writers twice and each remaining category once. Size here means elapsed time for 33, 129 and 4,096 guards. Machine code size has no weight.
* [JIT screen](Results/HotRank.csv) and [follow-ups](Results/Fuse/HotRank.csv) use four fresh launches per subject and mode. [Same-host rotation](Results/Rotated.csv) puts 14 subjects in every position. [JIT final](Results/Release/JitBlocks.csv) uses three fresh processes per block and every permutation three times in each mode on CPU 24. Tiered PGO applies to JIT only. Shared-host runs and exploratory builds overlapped some timings. Final AOT, shared-host and JIT pair timings used separate processor masks but share physical resources. Reproduction runs stages sequentially.

## Verification and reproduction

[Main and cross-target suites](Results/Release/Tests.csv) each passed 209 tests, including .NET 8–11. [Native AOT smoke tests](Results/Release/Smoke.txt) cover those four runtimes. [Separate instrumented probes](Results/Release/Probes.csv) exercise 192 compaction cases per collector and force the asynchronous retry count to change after a miss. Checks and timing use separate executables.

Use PowerShell 7.2+ at the repository root with restored packages, Windows x64 MSVC, the Windows SDK and .NET 8–11 AOT tools. Choose fresh directories with several GB free. Adapt the affinity masks for the machine.

```powershell
$study = 'benchmarks/RaiiTracker/RangeDispatch'
& "$study/Replay.ps1" -Root output/range-replay -Final output/range-release -Results output/range-reports
```

The Release stage reuses the seven pairs of control images per GC, publishes the final source twice per GC and repeats verification and measurement in fresh directories. Select stages with `-Stages` to resume an existing run. [Check.ps1](Check.ps1) verifies complete position coverage in the final AOT and JIT comparisons. [DispatchReport.cs](DispatchReport.cs) summarizes the JIT traces and hot screens in the existing FirstItem analysis project.
