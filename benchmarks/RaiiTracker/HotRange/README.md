# Hot registration on Native AOT

This study now replays the frozen SplitLocal implementation. The [follow-up](../Spill/README.md) measures the current source and fixes the two-policy writer order. The historical writer deltas below used a fixed starting policy.

[Production](../../../src/TedToolkit.Raii/RaiiTracker.cs) · [All candidates](Results/ScreenRank.csv) · [Final comparison](Results/ProductionComparison.csv) · [Machine code](Results/Linked.csv) · [Reproduction](#reproduction)

## Decision

Ship **SplitLocal** (Q4 + R5). It combines a local weak handle with an out-of-line scan and insertion. In independent Server GC images the 32-item ordinary Defer batch improved for all three APIs. In the earlier warm TrackRange protocol it took 8.72% less time than L2 and 8.73% less than M4, winning all ten blocks against both. The cost is 90 B more tracker code than M4. No public signature, storage field, lock boundary, cache limit, finalizer policy or JIT registration algorithm changes.

### Four baselines and three APIs

The [production ranking](Results/ProductionRank.csv) uses ten fresh process blocks per collector, two independent copies of each of the four references and the shipping source. Each of the 200 [image records](Results/ProductionImages.csv) has a hash, timing thread mask and launch position. Timings are from the same binary cohort. Each row shows a percentage change in time. Negative values are faster. Track, Discard and Count use the same alternating 32 ordinary Defer guards. First and P16x32 combine all three APIs. First also combines both sync and async first registrations. P16x32 uses 32 concrete synchronous types at inheritance depth 16.

| GC | Reference | Track | Discard | Count | First | P16x32 | Tail31 | Score |
|---|---|---:|---:|---:|---:|---:|---:|---:|
| Server | M4 | −5.77 | −6.52 | −5.37 | −5.20 | −2.73 | −8.98 | −4.54 |
| Server | L2 | −11.18 | −10.89 | −10.93 | −1.69 | −1.39 | −8.29 | −6.95 |
| Server | G5 | −5.33 | −6.63 | −6.37 | −0.84 | −2.26 | −7.17 | −4.07 |
| Server | Mix1 | −42.44 | −43.06 | −42.61 | −9.00 | +2.47 | −50.71 | −31.95 |
| Workstation | M4 | −6.43 | −5.73 | −5.63 | +0.32 | +3.36 | −4.82 | −2.66 |
| Workstation | L2 | −4.83 | −5.01 | −3.93 | +0.70 | −0.84 | −4.25 | −2.89 |
| Workstation | G5 | −3.86 | −4.55 | −4.22 | +0.70 | −3.09 | −3.59 | −3.37 |
| Workstation | Mix1 | −43.69 | −44.08 | −43.64 | −8.89 | −1.42 | −48.17 | −30.51 |

Server Track medians were 186.22 ns for L2, 182.73 ns for M4 and 173.38 ns for production. The ratios are calculated inside each block before taking the median, so they differ from dividing these three medians. Production won 8/10 blocks against both. The [cell data](Results/ProductionCells.csv) includes both replicas. The three-API measurements and the previous warm protocol use different input factories and training order. Do not add these changes to historical percentage changes.

Compared with M4, the earlier warm Plain protocol measured −5.38% on Workstation and −8.73% on Server. Cold Plain was −0.35% and −1.45% respectively. In the size sweep, Workstation 33 and 4096 items cost +4.63% and +4.92%, while Server showed −1.22% and −1.54%. The polymorphic lead depends on the reference and host. First registration is near parity with G5 on Workstation. The combined time score improves 3.92% over M4, with twice the weight on Server. This score is specific to the chosen mix.

## Selection

The [screen](Results/ScreenRank.csv) ran two reversed blocks per collector. It included all 27 requested candidates plus three combinations that check whether we can simplify Mix39. Q1, Q3, R2, R3, S4, Mix36 and Mix37 all produced the same range bytes as M4 in this host. They still had different timings. The paired comparison is particularly important at differences of one or two percent.

The [six-block confirmation](Results/ConfirmRank.csv) retained fast candidates, native indexing, cold helpers and the smallest loops. Values are weighted changes in elapsed time against M4, in percent. The last column compares Server Track with L2.

| Candidate | Track | Plain | First | P16x32 | Tail31 | Score | Server Track vs L2 |
|---|---:|---:|---:|---:|---:|---:|---:|
| R5 | −4.85 | −4.82 | −3.74 | +1.20 | −6.05 | −3.97 | −5.36 |
| S3 | −0.86 | −0.65 | −1.17 | +0.85 | −0.09 | −0.90 | −3.44 |
| T1 | −0.80 | −0.46 | +0.31 | −0.64 | −0.56 | −0.47 | −3.12 |
| Q4 | −0.18 | −0.17 | +0.30 | −1.00 | −1.11 | −0.21 | −1.11 |
| R4 | +0.38 | +0.86 | −2.67 | +0.15 | +0.49 | −0.02 | −0.34 |
| S1 | +0.80 | +0.89 | −1.14 | +1.29 | +1.13 | +0.46 | −1.11 |
| LocalSlice | +1.07 | +1.35 | −1.36 | +1.64 | +1.84 | +0.69 | −0.75 |
| Slice | +0.88 | +0.67 | +0.82 | +2.79 | +1.84 | +0.80 | −0.67 |

R5 won all six Server Plain blocks for all three APIs against M4 and L2. Its polymorphic input was less convincing. Q4 removed a redundant memory access and had a better P16x32 result. This motivated a [four-block follow-up](Results/LayoutRank.csv) combining both, with and without slice changes.

| Candidate | Track | Plain | First | P16x32 | Tail31 | Score | Server Track vs L2 |
|---|---:|---:|---:|---:|---:|---:|---:|
| **SplitLocal** | −7.63 | −7.43 | −3.67 | −0.74 | −8.02 | **−5.36** | −9.30 |
| SplitSlice | −5.60 | −5.64 | −3.53 | +1.41 | −4.65 | −3.39 | −7.09 |
| R5 | −4.08 | −4.01 | −4.34 | +0.41 | −3.13 | −2.85 | −5.24 |
| Q4 | +1.04 | +0.66 | +1.16 | −1.59 | +0.13 | +0.91 | +0.11 |
| LocalSlice | +1.73 | +1.61 | −0.64 | +1.65 | +3.09 | +1.56 | +0.44 |
| InlineSplit | +2.49 | +2.30 | +1.35 | −0.37 | +3.75 | +1.69 | +1.23 |

Only the independent production launches are used for the final recommendation. The [screen cells](Results/ScreenCells.csv), [confirmation pairs](Results/ConfirmComparison.csv) and [follow-up pairs](Results/LayoutComparison.csv) retain all input shapes.

## Why the production code changes

[GenericRange](../../../src/TedToolkit.Raii/RaiiTracker.cs) still validates the current guard before any attempt to append. A custom getter may mutate the input or start disposal. Read the count once after that getter. The unsigned bounds check rejects a negative count. On .NET 10 and later the Native AOT loop copies the already allocated weak handle locally for the allocation check and target update. The array slot remains the sole owner. The local never frees the handle. Earlier runtimes keep the existing GCHandle path. Scalar registration, the optimized JIT loop and first cache rental continue to use the original TryReuse.

An ordinary miss appends directly. A threshold miss calls RangeScanAdd without inlining. The helper rejects negative counts, propagates interrupted compaction and reads the updated count only after a successful scan. Such a scan covers all 32 primary positions, leaving either a free insertion slot or a position outside the primary array. Only the caller increments the count. A failed asynchronous release can publish its retry list while the monitor is held. Reloading the count after an ordinary miss would reintroduce the [Mix31 overwrite](../SlotReuse/README.md#why-mix31-was-excluded).

| Policy | GenericRange B | Tracker B | Static instructions in GenericRange |
|---|---:|---:|---:|
| Mix1 | 460 | 4,032 | 145 |
| G5 | 622 | 4,194 | 183 |
| L2 | 630 | 4,202 | 184 |
| M4 | 570 | 4,142 | 169 |
| LocalSlice | 555 | 4,127 | 163 |
| SplitLocal | 585 | 4,232 | 168 |

Both GC builds of the production program have the same linked range and entire .text SHA-256 as their respective SplitLocal candidates. Compared with M4 the range grew 15 B, the helper adds 75 B and host .text grew 96 B. LocalSlice had a smaller method but lost time on the priority workload. The new loop has an extra register move on the hit path. It avoids the memory comparison before SetTarget and falls through from the call into the count update. The target setter remains a runtime call. This is a plausible explanation for the timing differences. Placement and branch prediction were not measured separately.

[Static instruction walks](Results/Paths.csv) from the guard load to the loop branch count each call once, excluding callees. For a reusable slot, synchronous, asynchronous and custom synchronous guards went from 31/35/43 instructions in M4 to 30/34/42. The first-item paths also went from 31/35/43 to 30/34/42. No per-item threshold test is needed on a hit. These are observations of this x64 binary. They do not measure retired instructions.

## Regression and memory checks

The [main suite and cross-target runs](Results/Tests.csv) passed 190/190 on .NET 11 and the same cases on each of .NET 8 through 11. [Trimmed Native AOT smoke tests](Results/Smoke.txt) passed on all four frameworks. The added tests alternate synchronous and asynchronous registrations at cache and chunk boundaries, check accepted lengths and validate LIFO disposal. [Instrumented probes](Results/Probes.csv) check 192 compaction cases per collector and force a failed asynchronous release to publish its retry list immediately after a miss. Both collectors rejected the stale append with zero progress, then completed a retry. Hooks are absent from the timed builds.

The [resident memory medians](Results/Resident.csv) cover 20 processes per policy per collector. Each tracker and holder still cost 72 B together. The managed heap after cleanup was identical across all policies for a given GC. Every tested hot registration cell had zero median managed allocation. These samples bound neither the working set in other applications nor the native code pages the OS may retain.

| GC | Heap B | M4 working set KiB | Production KiB | M4 private KiB | Production KiB |
|---|---:|---:|---:|---:|---:|
| Workstation | 68,784 | 30,274 | 30,240 | 22,908 | 22,900 |
| Server | 68,936 | 48,824 | 48,200 | 48,578 | 48,190 |

## Shared host and BenchmarkDotNet

The [JIT screen](Results/Jit.csv) covers the 27 requested variants and the first three combinations with both GC modes and Tiered PGO on and off. At this exploratory stage Package still used M4. All variants run the same JIT loop. The [final shared-host data](Results/Shared.csv) uses production Package. The first pass runs policies sequentially, so startup and tier changes can strongly affect their relative times. For example, Workstation AOT Plain Track was +8.37% in that pass. We repeated the comparison with [four reversed-order pairs](Results/Warm.csv), using one policy per process in the same multi-policy executable and identical training. [Partial8](Partial.cs.txt) seeds eight reusable handles before registering 32 items. All partial cells in the first pass used 432 B per timed registration. See the [partial data](Results/Partial.csv).

| GC | Runtime | Warmed Track | Discard | Count | Partial8 Track | Cycle | Sustained | Four writers |
|---|---|---:|---:|---:|---:|---:|---:|---:|
| Workstation | JIT PGO off | −4.69 | −0.49 | −2.06 | −7.86 | +0.71 | −1.91 | −1.29 |
| Workstation | JIT PGO on | −2.98 | −1.41 | −3.17 | −0.71 | −0.61 | −0.63 | −1.78 |
| Server | JIT PGO off | −3.81 | −2.79 | −3.68 | −0.12 | +0.59 | −7.28 | +1.05 |
| Server | JIT PGO on | −1.42 | +0.50 | −4.40 | −14.42 | +0.29 | +2.05 | +1.21 |
| Workstation | Native AOT | +2.27 | +2.71 | +2.30 | −3.28 | +1.35 | −0.54 | +2.90 |
| Server | Native AOT | −2.43 | −0.45 | −0.86 | −3.65 | +0.77 | −0.20 | +2.36 |

The first four metrics use the [warmed pairs](Results/WarmSummary.csv) against M4. The last three come from the separate [lifecycle and contention checks](Results/Checks.csv). The multi-policy image has different layout and dispatch code. The direction for Workstation hot calls changes across hosts. The JIT rows show variation even with unchanged source. With PGO off, [traced code](Results/TraceCode.csv) was identical in size (828 B range, 4,655 B total). With PGO on, Tier 1 ranges were 1,006 / 1,022 B on Workstation and 1,010 / 1,010 B on Server. Tier 1 totals depend on which methods were promoted.

[BenchmarkDotNet](Results/Bench/Paired.csv) measured cold registration in seven cases per JIT configuration. Time changes against M4 were +2.30% and +0.66% for Workstation PGO off and on, −0.32% and +0.53% for Server, +0.79% overall. Allocations matched for all [252 paired observations](Results/BenchRounds.csv). Use the standalone AOT programs to evaluate a single linked policy.

## Candidates and controls

[Variant.ps1](Variant.ps1) composes the alternatives. All use the same validation contract and lock granularity. The low-level candidates still guard the index before any element access.

| Candidate | Change from M4 |
|---|---|
| Q1, Q2 | Pass a uint or a zero-extended nuint to the slot lookup. |
| Q3 | Keep the signed count for the miss and use an unsigned array subscript on a hit. |
| Q4, Q5 | Hold the weak handle by value or by reference. |
| R1 | Return a slot value or default and place the miss first. |
| R2 | Return a Boolean and a slot value, then perform SetTarget at the call site. |
| R3 | Branch to the miss and return to a common increment. |
| R4 | Move only the scan to a non-inlined helper. |
| R5 | Move the scan and post-scan insertion to a non-inlined helper. |
| S1, S2 | Avoid a short-span slice or split the remaining input before the lock. |
| S3 | Finish the last chunk without building an empty span. |
| S4, S5 | Share the failure return or use early continues and a common append label. |
| T1, T2 | Use checked bounds followed by Unsafe.Add with an int or native index. |
| T3, T4 | Take a slot reference from the span or inline a setter on a copied handle. |
| Mix35, Mix36 | Q2 + R1, Q3 + R2 |
| Mix37, Mix38 | Q4 + R2, Q2 + R2 + S1 |
| Mix39, Mix40 | Q3 + R2 + S1 + S3, Q5 + R3 + S4 |
| Mix41, Mix42 | T1 + R2 + S1, T2 + R2 + S3 + S5 |
| Slice, LocalHead, LocalSlice | S1 + S3, Q4 + S1, Q4 + S1 + S3 |
| SplitLocal, SplitSlice | Q4 + R5, Q4 + R5 + S1 + S3 |
| InlineSplit | Q4 + S1 + S3 with separate inline inserts for ordinary and scan misses |

The two slice changes alone produced exactly the same range code as Mix39. InlineSplit and LocalSlice also matched. That equivalence is specific to the observed toolchain.

## Method

[Variant generation](Variant.ps1) uses the [frozen M4 loop](M4.cs.txt) from 6850f51, [L2](../SlotReuse/L2.ps1), [G5](../Registers/G5.ps1) and [Mix1](../FirstItem/Native/Mix1.cs.txt). Before denotes M4, Legacy denotes Mix1 and Package uses the production file. The benchmarks use the FirstItem projects in the solution. Each standalone Windows x64 publish contains a single tracker policy named PackageTracker. The two copies per policy and GC are independent compiles. We require matching range bytes within each pair. The [map and PDB extractor](Symbols.ps1) saves the relevant map records and the verified section offset before removing the intermediate symbol files. [Report.cs](Report.cs) decodes the linked code with Iced, checks the image hashes and counts the full method including cold branches. See the [linked listings](Results/Native.asm.txt) and [code sizes](Results/Code.csv). Instruction counts here are static.

[Run.ps1](Run.ps1) pins the synchronous timing thread to logical CPU 4 inside process affinity mask 0xAA1055, leaving other cores available for GC. Both collectors run sequentially in alternating order. Each launch gets a fresh executable with a verified hash at a path of equal length within the collector. The two copies start half an order apart. Each pair of blocks reverses the order and advances the rotation. The production run covers every launch position equally often for every image and GC. A single screen or shortlist block is only exploratory.

[Matched.cs.txt](Matched.cs.txt) uses one call site, the same owner factory, input generation and postconditions for TrackRange, TryTrackRange(out _) and TryTrackRange(out count). The three delegates rotate through every order over six rounds. Preparation, disposal and verification are outside the timer. The timing covers one call per timestamp pair. Each round averages 64 calls or 192 for single items. Six warm-up rounds precede 12 measured rounds in screening and 24 in confirmation and production. Each shape runs in a fixed order. Plain alternates ordinary synchronous and asynchronous Defer starting with sync. Reverse starts with async. Random replays the same seeded masks. FirstSync and FirstAsync time one guard after warming the thread cache. Tail31 times the remaining 31 after an untimed sync registration. The public Track and Discard adapters return a constant success sentinel. Count verifies the exact processed length. All three verify disposal of every item.

Each cell uses the median of round means. The per-block ratio divides the geometric mean of the two candidate times by that of the two baseline times. Each change in the tables is a median of paired ratios, with negative values indicating less elapsed time. The time score gives two votes to Plain Track, one to the three-API Plain geometric mean and one each to first, P16x32, Tail31 and the other six shapes. The combined score weights Server twice as much as Workstation. No code size bonus enters the score. Look at the separate cells and A/A columns for uncertainty. Small percentage differences can flip with binary layout or scheduling.

## Reproduction

Use a fresh PowerShell 7.2+ process from the repository root. The recorded runs used Windows x64, .NET 11.0.1 and SDK 11.0.101 with MSVC and the Windows SDK. Restore the required packages first. Builds use offline sources. Choose unused scratch directories with several GB of space and adjust the affinity masks for the machine.

```powershell
$lab='benchmarks/RaiiTracker/HotRange'
& "$lab/Replay.ps1" -Root output/hot-replay -Final output/hot-final-replay -Results output/hot-reports
```

[Replay.ps1](Replay.ps1) can run a subset with `-Stages`. The sequential replay avoids resource overlap. The recorded two-block screen overlapped the exploratory JIT run. Production overlapped regression checks and the shared host on separate affinity masks. System resources were still shared. For further machine-specific comparisons, repeat Production in an unused directory with all other benchmarks idle. [Paths.ps1](../SlotReuse/Paths.ps1) checks branch offsets specific to this compiler. Review the new disassembly before changing offsets on another SDK.

The screen and later runs use separate fresh processes. The [older warm and cold protocol](../HintLayout/Native/Matrix.cs) performs a warm batch and a cold block in the same round. The [split protocol](../FirstItem/Native/First.cs) uses the count-returning API for sizes 1 to 4096. Both are included as independent checks after the matched tests. The hot ratio for a single call is sensitive to the preceding workload. Compare each implementation with its controls in the same run.
