# Overflow registration, compaction and concurrent writers

This historical study replays [Mix48](../Footprint/Mix48.cs.txt). The [follow-up](../Footprint/README.md) compares it with the current implementation under three code layouts.

[Production source](../../../src/TedToolkit.Raii/RaiiTracker.cs) · [Five references](Results/Shipping/ProductionRank.csv) · [Paired measurements](Results/Shipping/ProductionComparison.csv) · [Reproduction](#reproduction)

## Decision

Ship **Mix48 on Native AOT** (V2 + X2 + X4). Native AOT still reuses a primary slot first. After a miss it checks the scan threshold, including the negative release sentinel. If no scan ran and the observed index is at least 32, the loop calls the overflow writer directly. A scan can move the next slot back to primary storage, so that path still uses the general writer. Array growth stays out of line. Native AOT scans the two arrays separately. JIT keeps the original single scan. This trades some machine code for speed.

The public API, chunk length, monitor, handle lifetime, array capacities and per-thread cache limit are unchanged. No additional fields or caches. The two Native AOT scan loops deliberately repeat the callback checks. Each fetch reacquires the current array because a custom getter may reenter and grow storage. Both loops check for a reentrant disposal immediately after the getter, before clearing a handle. They visit the original prefix once and compact the current live range, including nested appends. The negative count read after validation still stops the append even if a failed asynchronous disposal publishes a retry count.

## Shipping results

Elapsed time changes in percent versus SplitLocal, with negative values indicating faster registration. The aggregate weights the workloads described below.

| Native AOT | Plain | First | P16x32 | Overflow | Scan | Sizes | Four writers | Score |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| Server | +2.67 | −2.35 | +0.15 | −8.27 | −8.60 | −9.08 | −4.41 | −3.96 |
| Workstation | −2.00 | +0.29 | −0.78 | −8.47 | −7.18 | −8.16 | −7.59 | −3.76 |
| Equal GC weights | +0.31 | −1.04 | −0.32 | −8.37 | −7.89 | −8.62 | −6.02 | −3.86 |

The combined score also improved against M4 (4.57%), G5 (5.82%), L2 (6.31%) and Mix1 (15.34%). The primary trade-off is plain Server registration. It lost all 12 blocks against SplitLocal, while the four-writer group won 11 on Server and all 12 on Workstation. Single-writer polymorphism is inconclusive. Server P16x32 won six blocks against SplitLocal and was 0.13% slower than Mix1. Workstation P16x32 was 1.39% slower than M4. The choice favors overflow, scans and concurrent registration.

| Registration case | Server | Workstation |
|---|---:|---:|
| Append 3 after 33, no growth | −6.82 | −7.73 |
| Append 1 after 36, grow overflow | −4.75 | −3.23 |
| Append 24 after 40 | −10.99 | −10.11 |
| Append 32 after 96 | −12.11 | −10.22 |
| Scan 32, no holes / every eighth / every second | −8.03 / −8.79 / −6.42 | −7.52 / −3.51 / −3.16 |
| Scan 128, same hole schedules | −13.87 / −7.15 / −7.38 | −7.11 / −8.69 / −8.82 |
| Register 4096 | −10.20 | −11.09 |
| Four writers, Plain / P16x32 / ABThenPair | −2.73 / −3.56 / −4.17 | −7.11 / −7.12 / −7.49 |

In the separate instrumented four-writer Plain test, Server throughput rose from 711,210 to 758,406 batches/s. P95 rose from 15.15 to 15.45 µs and P99 fell from 70.70 to 67.05 µs. Workstation rose from 793,429 to 867,650 batches/s, with P95 falling from 12.35 to 10.15 µs and P99 from 65.60 to 60.10 µs.

## What changed after confirmation

The initial [Mix48 production run](Results/ProductionRank.csv) improved the combined Native AOT score by 3.63% versus SplitLocal, with 8.19% less time in overflow, 4.59% less in scanning and 4.83% less with four writers. Its plain Server time increased 4.56%. The [first JIT pairs](Results/JitPaired.csv) exposed a separate problem. With Tiered PGO enabled, splitting the scan increased elapsed time by 14.32% on Server and 17.40% on Workstation.

The shipping version uses the same runtime feature check as range dispatch. It keeps one scan for JIT and specializes both array reads for Native AOT. The [fresh JIT pairs](Results/Shipping/JitPaired.csv) run only one policy per process with matching warm-up inputs, a pinned main timing thread and three starts in each order. The table reports the median change in elapsed time over six pairs. The [individual blocks](Results/Shipping/JitBlocks.csv) include reversals in direction.

| GC | Tiered PGO | Plain | First | P16x32 | Overflow | Scan | Four writers |
|---|---|---:|---:|---:|---:|---:|---:|
| Server | off | −0.13 | −4.66 | −1.25 | +5.47 | +1.55 | +1.44 |
| Server | on | +6.05 | +1.07 | −2.18 | +2.76 | +2.98 | −1.30 |
| Workstation | off | −2.03 | −1.88 | −4.39 | −2.61 | +0.40 | +7.19 |
| Workstation | on | −0.37 | −0.42 | +1.92 | −3.49 | −1.54 | −6.73 |

[Shared-host results](Results/Shipping/SharedComparison.csv) include another policy order and a different training history. The JIT hot path still uses OptimizedRange. Small changes on unchanged paths warrant caution. In the [six-mode lifecycle checks](Results/Shipping/Checks.csv), elapsed time across full cycles changed by −0.58%, disposal by +0.10%, sustained stress by −1.25% and stress including the final drain by −0.91%.

The first [BenchmarkDotNet run](Results/Shipping/Bench/Paired.csv) reported +1.26% across cold inputs. A [reverse mode order repeat](Results/Shipping/Repeat/Bench/Paired.csv) gave +1.33%. Workstation Partial_P16x4 dominated the difference at +13.93% to +15.07%. This input disposes the owner during the sixteenth getter, validates partial progress and never appends to overflow.

In the [position control](Results/Shipping/PartialSummary.csv), A is SplitLocal and B is the shipping source. Positive values mean the right-hand fixture cost more, regardless of which policy occupied it. With Workstation PGO off, AA measured +16.20%, AB +15.76%, BA +15.80% and BB +15.56%. The penalty followed fixture position even with identical code and alternating execution order. With PGO on, BA and BB showed a similar penalty while AA and AB did not. The [raw rounds](Results/Shipping/PartialControl.csv) retain this variation. The unadjusted BenchmarkDotNet totals include the biased cell. They cannot establish a 14–16% implementation regression. The source of the fixture asymmetry remains unresolved.

## Code and memory

The [JIT trace](Results/Shipping/TraceCode.csv) measured 828 B for both range loops without PGO and 1,010 B for both with PGO. The traced method set can differ between JIT processes. On Native AOT the total of mapped tracker methods grew from 4,232 to 4,428 B. GenericRange grew from 585 to 610 B, CompactLocked from 274 to 423 B and AddOverflow shrank from 130 to 74 B plus a 78 B growth helper. The executable code section grew by 192 B. The 196 B increase in tracker code buys the split scan and direct overflow write. No additional storage is retained by the tracker or its cache.

The [independent samples](Results/Shipping/Resident.csv) show 72 B per owner including its entries holder and identical post-drain managed heap medians (69,024 B Server, 68,872 B Workstation). Matched hot registration allocated 0 B at the median. Process working set changed by +74 KiB on Server and −16 KiB on Workstation. Private bytes changed by +38 KiB and 0 respectively. In the [first run](Results/Resident.csv) Server working set fell 374 KiB. [Shared-host memory](Results/Shipping/MemoryMedian.csv) also moves in both directions. The data supports unchanged object and cache sizes. It cannot establish a hard ceiling on process residency.

## Candidate selection

[Variant.ps1](Variant.ps1) applies checked source substitutions to [SplitLocal](SplitLocal.cs.txt) with its [local reuse method](ReuseAt.cs.txt). The five references are SplitLocal (`Before` in raw files), M4, L2, G5 and Mix1 (`Legacy`). The JIT screen also includes a duplicate SplitLocal as `Package`. The first comparison under Results used Mix48 with the split scan on both runtimes. Results/Shipping contains the measurements of the final source. In each cohort `Package` names the version under test.

| Family | Experiments in numeric order |
|---|---|
| U1–U5 | Fall through from generic validation to append, async first, common self check, sync base before async specialization, move self and unsupported cases to the end |
| V1–V5 | Primary bounds first, direct overflow after a miss, split primary helper, direct primary and overflow helpers, unsigned overflow interval |
| W1–W5 | Boolean scan helper, index-returning helper, shared append after inline threshold check, index-returning compactor, common failure label |
| X1–X4 | Check overflow before reuse, out-of-line growth, early continue for live entries, separate primary and overflow scans |
| Mix43–46 | U1 + U5, V1 + V2, V2 + V4, W1 + W3 |
| Mix47–50 | U1 + V2 + W1, V2 + X2 + X4, U1 + V2 + W2 + X4, U5 + V4 + W3 + X3 |

The [two-block screen](Results/ScreenRank.csv) covered all 27 candidates. The [four-block confirmation](Results/ConfirmRank.csv) compared 11 including compact alternatives. Each phase used 256 fresh processes. Mix49 led screening but cost 3.47% on plain input and 0.82% on P16x32 in confirmation. Mix48 had the best confirmation score against SplitLocal (−5.99%), followed by Mix49 (−4.09%), V4 (−3.81%) and V2 (−3.69%). W3 reduced tracker code by 92 B but added 10.52% on plain input. These comparisons depend on the chosen workloads. Screening and confirmation only partially rotate positions. Each of the two subsequent comparisons uses 288 fresh processes and a complete rotation.

### Timing and uncertainty

[Run.ps1](../HotRange/Run.ps1) uses two independent publishes per policy per collector. Each single-policy binary contains one tracker implementation under the same name. [Linked.csv](Results/Linked.csv) records 132 images with method and image hashes. The final [shipping builds](Results/Shipping/Linked.csv) use fresh Package executables and the same verified references. All 21 [mapped tracker methods](Results/Shipping/Methods.csv) match Mix48 by length and compiler hash. The linked range matches byte for byte within each GC. The complete PE section hashes differ. [ProductionImages.csv](Results/Shipping/ProductionImages.csv) checks the executable hash, load address and launch position. The 12 blocks cover all 12 positions exactly once per image and collector, reversing order in pairs. The two copies are half a rotation apart. Both collectors alternate. The main timing thread uses logical CPU 4 inside process mask 0xAA1055. Worker and GC threads can use other CPUs in that mask.

[Matched.cs.txt](../HotRange/Matched.cs.txt) rotates TrackRange, TryTrackRange discarding the count and TryTrackRange reading the count. Plain alternates ordinary sync and async Defer. First combines single sync and async calls. P16x32 uses 32 concrete synchronous types at depth 16. Other includes Sync, Async, Reverse, Tail31, Random, Period3 and ABThenPair. [Measure.cs.txt](Measure.cs.txt) times the count-returning call for spill, scan and size. Input creation, hole disposal, tracker disposal and verification are outside the timer. The size sweep starts with an empty owner on a warmed thread. The three shapes scored for size are 33, 129 and 4096.

Each [cell](Results/Shipping/ProductionCells.csv) is the median of round means. Matched uses 12/24/24 rounds for screen, confirmation and production. Spill, scan, size and four writers use 8/16/24. Within a block, divide the geometric mean of both candidate copies by the corresponding mean of both reference copies. The score uses geometric means of elapsed time ratios with two votes each for P16x32 and four writers and one each for plain, first, other, spill, scan and size. Each GC uses the median of block scores. The combined score weights both GCs equally. Negative percentages mean less elapsed time.

[Blocks](Results/Shipping/Blocks.csv) and [spread](Results/Shipping/Spread.csv) show wins, third and tenth ordered ratios among 12 blocks and median absolute deviations between identical-source copies. These are descriptive ranges. Clock speed, scheduling and code placement can move small deltas. The score excludes latency and code size. Do not add percentages from earlier cohorts.

### Four writers

In the old paired [writer benchmark](../Admission/Native/Writers.cs), reversing the order and changing the offset on every round canceled each other for two policies. The new schedule rotates after each forward/reverse pair. With A and B it produces AB, BA, BA, AB, repeated eight times per input. [WriterPairs.csv](Results/Shipping/WriterPairs.csv) preserves both positions and overlap indicators. [WriterOrder.csv](Results/Shipping/WriterOrder.csv) verifies 16 starts per policy for each of 16 inputs in all six modes and a Server JIT PGO-off A/A control. The control compiles identical SplitLocal bodies under separate policy types. It measured −3.05% on Plain and −2.72% on P16x32, with much larger discrepancies on some transition inputs. Treat the shared process as a diagnostic. Equal position counts alone cannot remove tiering and scheduler effects.

The independent **four** test has four workers registering 128 batches of 32 on one tracker, measuring wall time from earliest start to latest finish divided by 128. It times the team without per-call timestamps. [Overlap](Results/Shipping/Overlap.csv) separately reports the intersection of all worker intervals divided by their total span and a sensitivity check limited to positive overlap. [ProductionTeam.csv](Results/Shipping/ProductionTeam.csv) keeps all rounds, including serialized schedules. A separate [lane sweep](Results/Shipping/Lanes.csv) uses 1, 2, 4 and 8 workers with either one shared owner or one owner per worker, holding total work constant. This sweep includes per-call timestamps. [Latency](Results/Shipping/ProductionLatency.csv) retains nearest-rank quantiles of 1,536 batch latencies per launch. The summary takes medians of launch quantiles. Values are ns per 32-guard call. Throughput is batches per second.

## Correctness and runtime coverage

[Tests](Results/Shipping/Tests.csv) cover 193 tests on .NET 11 and the same 193 on each cross-target build from .NET 8 through 11. [Native smoke tests](Results/Shipping/Smoke.txt) use public calls on all four runtimes. [Recovery tests](../../../tests/TedToolkit.Raii.Tests/Recovery/TrackerRecoveryTests.cs) grow storage from a getter at index 32 during a scan of 64, append 96 nested guards and verify the outer count and reverse release order with 0, 32 and 48 holes. [Instrumented probes](Results/Shipping/Probes.csv) run 192 compaction cases per collector and force the release retry race separately from timing.

The [JIT screen](Results/Jit.csv), [overflow](Results/Jit-spill.csv) and [team](Results/Jit-team.csv) results cover all policies under both GCs and Tiered PGO on and off. JIT uses OptimizedRange and shares storage and handle movement with AOT. Native AOT has no Tiered PGO switch. [Shared host](Results/Shipping/Shared.csv), [partial cache](Results/Shipping/Shared-partial.csv), [spill](Results/Shipping/Shared-spill.csv), [writers](Results/Shipping/Shared-team.csv), [lifecycle](Results/Shipping/FinalChecks.csv) and [BenchmarkDotNet pairs](Results/Shipping/Bench/Paired.csv) are separate cross-checks. BenchmarkDotNet uses nine pairs for seven cold inputs per JIT mode. The custom harness controls single-policy AOT linking, core placement, prepared prefixes and concurrent barriers.

## Reproduction

Use PowerShell 7.2+ from the repository root on Windows x64 with .NET SDK 11.0.101, the .NET 8–11 runtimes and Native AOT toolchains, MSVC, the Windows SDK and restored packages. The scripts build offline. Choose unused directories with several GB free. Adjust the affinity masks if needed.

```powershell
$lab='benchmarks/RaiiTracker/Spill'
& "$lab/Replay.ps1" -Root output/spill-replay -Final output/spill-checks -Results output/spill-reports
```

[Replay.ps1](Replay.ps1) accepts individual stages. [Shipping.ps1](Shipping.ps1) retests the selected policy with the original JIT scan in a third directory. The optional partial-progress control uses mask 0xF000000. Reproduce sequentially for quieter measurements. The exploratory screen overlapped other work in the recorded run. Production overlapped validation and shared-host timing on separate processor masks. Power, caches and memory bandwidth are shared. All results describe this machine and compiler.
