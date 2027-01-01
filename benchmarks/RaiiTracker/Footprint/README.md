# Hot registration and Native AOT code layout

[Implementation](../../../src/TedToolkit.Raii/RaiiTracker.cs) · [Final comparisons](Results/ProductionComparison.csv) · [Three layouts](Results/AcrossLayouts.csv) · [Method sizes](Results/Methods.csv) · [Replay](#verification-and-reproduction)

The [next study](../RangeDispatch/README.md) freezes this version as Mix52 and measures the current implementation against it.

## Decision

Ship **Mix52 (A2 + B3) with the [JIT cold-path adjustment](#shipping-jit-adjustment)**. If a Native AOT range misses primary reuse, its threshold check still runs before any write. A negative count stops registration. When the index is already known to be in the primary array, call AddPrimary directly. Keep the direct overflow write. Move growth back into AddOverflow. After compaction use the general writer because the surviving prefix may end in either array. JIT keeps its existing profiled registration and scan loops.

Native AOT now calls the same non-inlined scanner once for each populated segment. It takes a managed reference to the array field, so a getter that replaces overflow storage during a scan cannot leave the next iteration reading a stale array. The scan length stays fixed. The getter can append, start disposal or throw. The implementation still reads the ownership sentinel after each getter, before clearing a slot, and compacts the current prefix including nested appends. No new lock, field, thread cache, public overload or runtime layout assumption.

### Full Native AOT comparison

[Full rotation](Results/ProductionRank.csv) on the default layout. Changes are elapsed time in percent, with negative values indicating faster registration. The last four rows use equal weights for both collectors. These 392 launches used Mix52 before a JIT-only adjustment. [All 22 mapped methods and the linked range bytes](Results/Direct/Verified.csv) matched after that adjustment in both independently published copies for each GC.

| Reference | GC | Plain | First | P16x32 | Overflow | Scan | Sizes | Four | Score |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|
| Mix48 | Server | −1.07 | −2.12 | −0.80 | −2.25 | −10.46 | −5.69 | −1.71 | −1.64 |
| Mix48 | Workstation | −0.15 | −2.36 | −2.47 | −0.12 | −7.07 | −3.87 | −1.98 | −1.88 |
| Mix48 | Both | −0.61 | −2.24 | −1.64 | −1.19 | −8.78 | −4.79 | −1.84 | −1.76 |
| SplitLocal | Server | +2.08 | −0.55 | +1.66 | −8.14 | −11.39 | −11.06 | −7.30 | −3.50 |
| SplitLocal | Workstation | −1.64 | −2.41 | −4.73 | −12.31 | −16.92 | −15.38 | −8.88 | −8.12 |
| M4 | Both | −8.29 | −0.72 | −5.81 | −7.70 | −15.18 | −11.94 | −7.80 | −8.42 |
| L2 | Both | −11.12 | −2.39 | −3.98 | −8.29 | −14.00 | −11.40 | −7.76 | −8.64 |
| G5 | Both | −10.07 | −3.56 | −5.41 | −8.05 | −11.44 | −9.76 | −7.81 | −8.12 |
| Mix1 | Both | −41.69 | −10.66 | −3.29 | −11.74 | −12.86 | −18.25 | −9.84 | −23.26 |

Server Plain won 10 of 14 blocks against Mix48, Workstation 7 of 14. Median absolute A/A differences were 4.30% and 5.36%. On Server, Track, Discard and Count took 1.47%, 1.25% and 1.02% less time in paired blocks. Against SplitLocal they cost 2.39%, 1.37% and 1.40% more. The [previous +2.67% result](../Spill/README.md) was a different run. The gap has not been reliably eliminated. In the [shared executable](Results/SharedComparison.csv) Server Plain was +9.07% vs Mix48. Small gains should be treated as tentative.

### Final hot registration check

[Another 392 launches](Results/Direct/DirectImages.csv) repeated the full rotation with two new independent publishes per GC, the six original baseline pairs and only the matched registration inputs. [Final results](Results/Direct/DirectRank.csv) and [API breakdown](Results/Direct/DirectComparison.csv) show the following elapsed time changes in percent.

| Reference | GC | Plain | First | P16x32 | Other |
|---|---|---:|---:|---:|---:|
| Mix48 | Server | −1.42 | −1.12 | +3.30 | −0.44 |
| Mix48 | Workstation | −0.08 | −2.56 | +0.29 | +0.06 |
| SplitLocal | Server | +2.93 | −2.23 | −2.29 | +1.32 |
| SplitLocal | Workstation | −0.66 | +0.44 | −0.19 | +0.93 |

Server Plain took 169.1–170.3 ns per 32 guards. Track, Discard and Count won 10, 11 and 10 of 14 blocks against Mix48, but each won just two against SplitLocal. Both rotations favored Mix52 over Mix48 on Plain. P16x32 changed direction, so there is no reliable polymorphic win. The earlier rotation also measured the concurrent cases below.

With four writers on Plain the Server P99 fell from 66.35 to 63.35 µs per batch. Workstation rose from 60.20 to 60.40 µs. Only 536/672 Server and 465/672 Workstation team rounds for Mix52 Plain had simultaneous activity by all four workers.

## What the code-size experiment showed

| Mapped Native AOT methods | Mix48 | Mix52 | Change |
|---|---:|---:|---:|
| GenericRange | 610 B | 610 B | 0 B |
| CompactLocked plus ScanPart | 423 B | 264 + 160 B | +1 B |
| Add plus AddPrimary | 349 B | 30 + 324 B | +5 B |
| AddOverflow plus Grow | 74 + 78 B | 130 B | −22 B |
| All tracker methods | 4,428 B | 4,412 B | −16 B |

Sharing the scan saved much less space than expected. The net saving came from combining overflow growth with its caller. In both collectors the [linked registration loop](Results/Native.asm.txt) still has 174 static instructions, 16 register moves and 35 branches. These counts describe the entire method, including slow paths. They do not count executed instructions. The total executable code section stayed the same size. [Methods.ps1](Methods.ps1) checks all mapped lengths and compiler hashes for the winning candidate, the package and their replicas. [Report.cs](../HotRange/Report.cs) checks the linked loop bytes with the PDB location and map size. The whole executable hashes can differ. [Operand comparison](Results/OperandChanges.csv) found the same six differences in all three layouts on both collectors. Four LEA targets and two direct call destinations changed. The branch sequence and register choices stayed the same. There is no evidence of fewer instructions on a successful reuse hit.

[Independent images](Results/Resident.csv) reported 72 B per tracker including its entries holder. Post-drain managed heap medians matched at 69,008 B on Server and 68,864 B on Workstation. Hot registration allocated 0 B at the median. Process working set medians fell by 16 and 4 KiB respectively. Server private bytes rose by 10 KiB, Workstation stayed flat. In the final hot-only rotation the heaps also matched, with working set changes of +20 KiB Server and −8 KiB Workstation. The [final shared-host measurements](Results/Direct/MemoryMedian.csv) matched object and heap sizes in all six modes. Working sets moved from −376 to +640 KiB relative to Mix48. The storage and thread-cache bounds are unchanged. These samples cannot guarantee a fixed process working set.

## Selection and sensitivity

[Variant.ps1](Variant.ps1) transforms a [frozen copy of Mix48](Mix48.cs.txt) using checked source anchors. Each AOT executable contains one policy under the same type name. The six controls are Mix48 (`Before`), SplitLocal, M4, L2, G5 and Mix1 (`Legacy`). The JIT screen labels its extra Mix48 control `Package`. In Production, `Package` is the selected source before the JIT adjustment. In Direct it is the shipping implementation.

| Candidates | Strategies in order |
|---|---|
| A1–A5 | Fold growth into the overflow writer, split primary and fold growth, split primary with separate growth, encourage overflow inlining, extract cache acquisition |
| B1–B6 | Share per-item callback checks, scan a segment by index, scan by reference to the field, return a three-state result, separate hole clearing, share one two-pass loop |
| C1–C5 | Move rare validation to the end, join successful validation, async first, outline generic validation, continue after a reuse hit |
| D1–D4 | Share primary sizing and growth in a helper, common failure label, join insertion after scanning, force separate overflow calls and inline growth |
| Mix51–54 | A1+B3, A2+B3, A3+B3, A2+B4 |
| Mix55–58 | A2+B6, A2+B3+C1, A2+B3+C3, A2+B3+C2+D2 |
| Follow-up | Slim uses A2 with the original single scan. SlimJoin adds D3. SplitJoin combines A2+D3. LoopJoin combines A2+B6+D3. ColdJoin combines A1+D3. |

The [screen](Results/ScreenRank.csv) ran 28 candidates and six controls in two blocks (272 launches). The [confirmation](Results/ConfirmRank.csv) ran nine from the screen plus five follow-ups against all six references in four blocks (320 launches). Mix54 led screening. Mix52 led the default confirmation, improving the weighted score by 1.89% relative to Mix48. The smallest follow-up, SlimJoin, reduced the tracker to 4,177 B but added 4.33% to the confirmation time score. Code size does not enter the score.

[Layout.ps1](Layout.ps1) changes unrelated startup code outside the timer. [Ten finalists](Results/Sensitivity.csv) and two controls were each independently published twice per GC in two more layouts. Four blocks each gave 384 additional process launches. The same sources produced three distinct registration addresses. The comparison changes other addresses as well. It cannot isolate cache alignment, clock variation or the branch predictor as the cause.

| Mix52 vs Mix48 | Range RVA | Server Plain | Workstation Plain | Server scan | Workstation scan |
|---|---|---:|---:|---:|---:|
| [Default](Results/Layout.csv) | CFA0 | −1.92% | −2.41% | −5.34% | −3.24% |
| [4 steps](Results/Pad4/Layout.csv) | D1C0 | −0.54% | −4.97% | −11.32% | −5.83% |
| [37 steps](Results/Pad37/Layout.csv) | D340 | −0.18% | −1.71% | +15.38% | −8.33% |

Mix52 was the only finalist with all six Plain point estimates below Mix48. [Across layouts](Results/AcrossLayouts.csv) its Server Plain geometric mean was −0.88% vs Mix48 and −0.96% vs SplitLocal. The latter comparison still ranged from −3.98% to +3.06%. Scan, overflow and four writers averaged −3.47%, −1.25% and −2.60% vs Mix48 across both collectors. The slow scan in the third Server layout warrants caution.

Mix58 led the three-layout time score (−2.63% vs −1.61% for Mix52), but cost +2.39% overall in the default confirmation and +1.16% on overflow across layouts. Slim improved Server Plain by 4.44% at a 9.48% scan penalty. Mix54 added 35 B and lost on Plain in two cells. Selection prioritizes repeatability on ordinary hot registration and preserving performance on overflow, scans and writers. The differences are estimates from a screen with many comparisons.

### Measurement protocol

- Win-x64, SDK 11.0.101, runtime 11.0.1. Two independent publishes per policy and collector with image hashes checked at launch. Both [GC modes](Results/ProductionImages.csv) alternate. Main timing thread pinned to logical CPU 4 inside mask 0xAA1055. Worker threads can use the other allowed processors. Each block uses a mirrored order in the next block. Copies are half a rotation apart. Short screens only partially cover positions. The 14 blocks in each final rotation cover all 14 positions once per collector and image (392 fresh processes).
- [Matched registration](../HotRange/Matched.cs.txt) rotates TrackRange, TryTrackRange discarding progress and TryTrackRange reading progress at one call site. Plain alternates ordinary synchronous and asynchronous Defer starting with sync. Reverse starts with async. Tail31 primes the owner before timing. First combines one sync and one async registration. P16x32 uses 32 different sync types at depth 16.
- [Overflow, scans and writers](../Spill/Measure.cs.txt) prepare all guards outside the timer and verify release afterwards. Overflow uses 33+3, 36+1, 40+24 and 96+32. Scans use prefixes of 32 and 128 with no holes or one hole every eighth or second entry. The scored sizes are 33, 129 and 4096. Four workers share a tracker for 128 batches of 32. The team clock includes the time from the first worker starting until the last finishes. [Overlap](Results/Overlap.csv) reports how often all workers overlapped.
- [Lanes](Results/Lanes.csv) separately measure shared and private owners with 1, 2, 4 and 8 workers and per-call timestamps. Median launch P50, P95 and P99 are nanoseconds per batch, from 1,536 observations per launch and shape. [Writer order](Results/WriterOrder.csv) checks both starts occur 16 times per input across 32 rounds, including an A/A control. All [pairs](Results/WriterPairs.csv) are retained.
- Each [cell](Results/ProductionCells.csv) is the median of round means. Matched uses 12/24/24 rounds and overflow, scan and team use 8/16/24 for screen/confirmation/production. Within a block we compare geometric means of the two copies of each implementation. The score gives three votes to Plain, two to four writers and one each to first, P16x32, the other seven matched shapes, overflow, scan and size. Per-GC results are medians of the block ratios. The combined result weights both GCs equally. Negative percentages mean less elapsed time. Ratios of separately reported median times can differ. [Spread](Results/Spread.csv) includes block wins, ordered ratios three and twelve and absolute A/A deviations.

### JIT, cold registration and sustained use

These first two passes measured Mix52 with an extra call on a JIT cache miss. The [JIT screen](Results/Jit.csv), [spill](Results/Jit-spill.csv), [four writers](Results/Jit-team.csv) and [follow-ups](Results/Followup/Jit.csv) cover both collectors with Tiered PGO on and off. Native AOT has no Tiered PGO switch. Each [paired JIT pass](Results/JitPaired.csv) starts one process per side for each of six blocks, with three starts in each order. Both sides train on the same inputs. The [repeat](Results/Recheck/JitPaired.csv) ran after production timing. Percentages below are elapsed time relative to Mix48.

| JIT GC / PGO | Plain, first pass | Plain, repeat | First item, repeat | Overflow, repeat | Scan, repeat | Four, repeat | Tracker bytes, traced |
|---|---:|---:|---:|---:|---:|---:|---:|
| Server off | −1.83 | −1.45 | +1.42 | −5.64 | +3.18 | −0.13 | 4678 → 4661 |
| Server on | +2.58 | +0.93 | +0.42 | −5.04 | −2.13 | −5.39 | 6542 → 6595 |
| Workstation off | +1.32 | −1.93 | +3.39 | −0.55 | −2.57 | −1.30 | 4596 → 4661 |
| Workstation on | +2.88 | +1.70 | −1.10 | −3.04 | −1.75 | +5.99 | 6491 → 6585 |

The [JIT code samples](Results/TraceCode.csv) cover the methods compiled in each run. The set and tier can vary. With PGO off the range method stayed at 828 B. With PGO on it stayed at 1,010 B on Server and went from 1,013 to 1,010 B on Workstation. All four samples retained 31 stack operations. The JIT scan and validation algorithms are unchanged. The shared general writer can take an extra call to AddPrimary on a miss. [Shared-host checks](Results/FinalSummary.csv) also showed a 4.52% increase in the JIT first-item group and a 2.55% increase in its broader score. Fresh-process ratios vary considerably.

[BenchmarkDotNet](Results/Bench/Paired.csv) measured seven cold inputs in nine paired iterations per mode. The aggregate was +1.60%, then +0.41% in the [reverse mode order](Results/Repeat/Bench/Paired.csv). All three Plain APIs cost 0.23–2.36% more across the two passes, with the same allocated bytes. The [isolated Count_Plain fixture](Results/PlainSummary.csv) reproduced a +2.80% to +3.92% cost for the new version and the opposite sign when reversed. This prompted the final JIT adjustment.

Workstation Partial_P16x4 moved from +16.31% / +16.59% to +0.38% / −13.13% (PGO off / on). In the [isolated partial control](Results/PartialSummary.csv), the right fixture took 17.63–18.06% longer even for Mix48 vs itself and 15.87–16.54% longer for Mix52 vs itself. Within each iteration execution order alternates. This fixture asymmetry remains unresolved.

[Lifecycle checks](Results/Checks.csv) across the six modes changed by −0.54% per cycle, +0.02% for disposal, −1.65% under sustained load, −2.84% including drain and −2.06% for writers. The size grid rose 0.83%. [Shared-host results](Results/SharedComparison.csv) use different linking and warmup from the single-policy launches.

### Shipping JIT adjustment

Keep the same out-of-line AOT entry, but let JIT inline WritePrimary into the general writer. The [isolated cold test](Results/Direct/PlainSummary.csv) now shows −1.73% to +0.40% with Mix52 on the right and −0.37% to +0.43% with Mix48 on the right. The [seven-input BenchmarkDotNet aggregate](Results/Direct/Bench/Paired.csv) was +0.14%. The table shows [six fresh pairs per mode](Results/Direct/JitPaired.csv) alongside the cold test and [trace sizes](Results/Direct/TraceCode.csv). These are new measurements against Mix48.

| GC / PGO | Plain | First | Overflow | Scan | Four | Cold BDN | Traced bytes |
|---|---:|---:|---:|---:|---:|---:|---:|
| Server off | +2.60 | −2.97 | −3.71 | −3.42 | −2.93 | +0.08 | 4596 → 5047 |
| Server on | +1.89 | +1.77 | +4.28 | −3.90 | +3.35 | +0.47 | 6544 → 6970 |
| Workstation off | −0.13 | −0.72 | −4.07 | −0.20 | −2.44 | −0.04 | 4596 → 5047 |
| Workstation on | −0.71 | −0.04 | +2.60 | +2.70 | −0.58 | +0.06 | 6536 → 6596 |

The JIT trade-off is more compiled code in these traces. For example, Server without PGO compiled both the helper and its inlined caller. Range code alone stayed at 828 B without PGO and was 1,010 B with PGO. Server hot registration remains a concern. The cold fix does not imply a general JIT speedup.

## Verification and reproduction

[Regression reports](Results/Direct/Tests.csv), [Native AOT smoke tests](Results/Direct/Smoke.txt) and [instrumented ownership probes](Results/Direct/Probes.csv) are separate from timing. The main .NET 11 suite and each cross-target suite on .NET 8–11 run 202 tests. The extra cases compact 128 guards to prefixes including 31, 32, 33, 36 and 37 and refill with 65 guards. Smoke tests cover the same boundaries. Existing tests exercise growth during a getter, exceptions, retry, interleaved disposal and reverse release order. Audit checks 192 cases per collector. Race forces asynchronous retry publication after observing the negative count.

Use PowerShell 7.2+ from the repository root with MSVC, Windows SDK, .NET 8–11 AOT tools and restored packages. Choose fresh scratch directories and several GB of free space. Adapt the processor masks to the machine. Run with a fresh shell to isolate build flags.

```powershell
$lab='benchmarks/RaiiTracker/Footprint'
& "$lab/Replay.ps1" -Root output/foot-replay -Final output/foot-final-replay -Results output/foot-reports
```

[Replay.ps1](Replay.ps1) also accepts individual stages. Direct builds the shipping source. Other stages use the earlier Mix52 writer to preserve the cold comparison. Sequential replay minimizes interference. During collection the exploratory screens overlapped other builds. The fresh production runs overlapped shared-host checks on separate processor masks. Clocks and memory bandwidth are shared. The ratios depend on this host, workload and compiler.
