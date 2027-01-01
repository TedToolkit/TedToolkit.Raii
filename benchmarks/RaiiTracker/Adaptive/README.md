# Adaptive type validation in RaiiTracker

[Interactive results](Results/Report.html) · [All candidates](Results/Report.md) · [Summary](Results/Summary.csv) · [Environments](Results/Environments.csv) · [BenchmarkDotNet](Results/Benchmarks.csv) · [Reproduction](#reproduce)

## Decision

Keep B32 in the package. These 47 experimental implementations add no fields, public APIs or persistent cache containers, but none demonstrates a safe across-the-board improvement under the memory constraint. Existing calls and behavior remain as shown in the [package documentation](../../../README.md).

The first sweep placed T4 first among the new candidates. It saved 25.87% on ordinary Defer but lost 13.17% on two to 32 round-robin sync types. Its net time was 3.89% higher than B32. T5 was only 0.08 percentage points behind. That gap is smaller than the spread of independently emitted equivalent bodies.

The separate training experiment reinforces this trade-off. Taking the median of the 12 configuration and order medians for mismatched pairs, the changes were +0.70% for L2, +3.53% for P3, +9.43% for T2, +8.40% for T4 and +5.26% for T9. A single extreme mismatch is especially sensitive to PGO history and scheduling.

The [repeat](Results/RepeatScores.csv) again put B32 first. R41 and T4 implement the same cumulative four-miss limit. They finished at +4.04% and +4.19%. The six-miss T5 was between them at +4.07%. That order cannot justify choosing four over six for all workloads. R41/T4 is the smallest new AOT option alongside R42/T5 and R43. The four-miss rule provides the tighter upper bound on failed lookups.

| Elapsed time versus B32 | Plain | Depth 16 | Poly 2–32 | Periodic | Within-batch changes | Four writers | Overall |
|---|---:|---:|---:|---:|---:|---:|---:|
| L2 | −26.60% | +2.15% | +3.21% | +1.48% | −0.38% | −0.18% | +0.73% |
| N42 | −26.95% | −24.03% | +17.94% | +11.79% | −6.71% | −0.81% | +1.38% |
| P3 | −27.04% | −23.09% | +18.53% | +11.78% | −6.60% | −0.63% | +1.62% |
| T2 | −24.92% | −17.00% | +15.31% | +14.02% | +8.92% | +2.12% | +7.87% |
| T4 | −27.89% | −21.24% | +14.31% | +10.55% | +6.73% | +2.42% | +4.19% |
| T6 | −25.92% | −16.95% | +15.92% | +14.48% | +8.92% | +1.27% | +7.85% |
| T7 | −26.26% | −17.78% | +20.99% | +17.04% | +4.74% | +0.87% | +8.55% |

Overall covers the 60 single-threaded inputs only. The four-writer column uses a separate experiment. Across the repeat, B led with PGO on, P3 with PGO off (−1.84%) and L2 under Native AOT (−5.04%). T4 took 8.55%, 1.99% and 1.99% longer in those groups. B32 is the most defensible choice here. Different application weights can change the ranking.

### Where the time went

* T4 was 8.21% faster on HTrap. It still lost 14.79% on ABCC. Its worst of the 60 cases was Poly4 at +16.04%. Across the 38 separately timed witnesses the largest median regression was +20.05% on aBAA. The exact key-count cap does not cap fallback, state or dispatch cost.
* T6 hits 30 times on AB and still loses 16.38% to B32. The two shallow synchronous classes are cheap to validate. Additional comparisons, bookkeeping and code layout can cost more than the saved class walks. The experiment does not attribute a specific cycle count to any one instruction.
* T4 loses 10.25% on FamilyLast. T7's one recovery brings this case to −10.92%, but LateSame remains +19.33%. The six-miss T5 handles LateSame at +2.37% by staying live through the four-element prefix.
* T4 wins all six fixed-writer Deep cells, ranging from −10.64% to −5.18%. It loses all six ABCC cells, from +0.80% to +22.13%. It improves five of six Plain cells. The concurrency advantage depends on the workload and scheduling.

### Independent BenchmarkDotNet confirmation

The full BenchmarkDotNet pass had high variance and sometimes reversed the sign of a change. A [separate serial run](Results/Confirm.csv) after the other study processes finished used B32, L2, P3, T4 and T7 across all 51 cases in each of the four JIT environments, adding 1,020 reports. In that run T4 was faster on Plain and A16 and slower on Poly, FamilyLast and LateSame in all four configurations. The difference between T7's two phase transitions reproduced in all four. HTrap and ABCC were more variable.

| .NET 11 environment | T4 plain | T4 A16 | T4 Poly | T4 FamilyLast | T7 FamilyLast | T7 LateSame |
|---|---:|---:|---:|---:|---:|---:|
| Workstation PGO on | −13.84% | −52.34% | +16.67% | +2.36% | −35.34% | +27.49% |
| Workstation PGO off | −25.12% | −53.66% | +12.41% | +11.32% | −21.97% | +22.51% |
| Server PGO on | −4.63% | −46.89% | +14.79% | +11.64% | −26.99% | +16.78% |
| Server PGO off | −25.15% | −50.95% | +10.95% | +16.51% | −22.22% | +32.06% |

## What changes inside a chunk

The [generator](Variants/Generate.ps1) starts from the [N4.2 and P3 loops](../Reuse/Variants/Generate.ps1). The experiment references the same public inputs as the package. No runtime-private offsets or added interfaces are enabled. Candidate names exist only in benchmark assemblies.

* Each batch retains the 32-item locking boundary. The local type slots, replacement bits, and counters are reset under the monitor at each boundary. They contain no guards, delegates or disposed-state results.
* The two ordinary Defer checks stay on every element, in sync then async order. An ordinary hit bypasses the type cache. There is no periodic resampling. A miss below means a non-plain input whose exact runtime type is absent from all eligible slots. The first fill counts unless noted.
* Base validation precedes tracker state checks. Synchronous instances cannot be the tracker. Async instances check for self before invoking the getter. User getters still run through IRaiiGuard, including explicit implementations. A null, unsupported type or throwing getter leaves the exact accepted prefix. Live registrations follow the original weak-handle, compaction and disposal path.
* B represents the package's B32 algorithm. L2 retains ordinary probes without a local cache. N42 shares the fallback getter site. P3 separates the sites by family and outlines the unsupported-type throw. C is a typed harness control excluded from all scores.

## All experiments

Compact IDs use Qij for Qi.j and Rij for Ri.j. Unless indicated, the starting point is P3 with a sync slot and an async slot. An exhausted budget disables cache lookup for the rest of the current chunk. Plain fast paths remain active.

| IDs | Local rules |
|---|---|
| Q11–Q15 | Stop after 2, 3, 4, 6 or 8 consecutive misses. A cache hit resets the streak. |
| Q21–Q24 | Start at the cap of 2, 4, 6 or 8. Subtract one per miss and restore one per hit up to the cap. |
| Q31–Q35 | Choose (cap, sync gain, async gain, miss cost) of (4,1,1,1), (4,1,2,1), (6,1,2,2), (6,1,3,2), (8,2,3,2). Exit at or below zero. |
| Q41–Q45 | Two flexible slots holding type and family, using Q22 credit. Alternate slots, evict least recently used, alternate until both families appear then replace within family, fill empty first then prefer the matching family, or pin the first type to hit and use LRU before pinning. |
| Q51–Q53 | Keep Q22's permanent exit, restart once on a previously unseen family, or restart once on a family switch after exit. A restart seeds the new type with three credits left. |
| Q54–Q55 | Each family has its own four credits. Q55 can also restart each exhausted family once after a change in family. A still-active opposite slot can cost a lookup even for a disabled family. |
| R1, R21, R22 | Integer branch, Math.Min, or add (7 − credit) >> 2. The arithmetic expression is valid for a live counter in [1,4]. |
| R3 | Q42 with a uint for credit (bits 0–3), the two family tags (4 and 5) and recency (6). Empty slots have null type references. |
| R41–R43, R44–R46 | Cumulative limits 4, 6, 8 with no per-hit update. The last three waive each family's first fill. |
| S1, S2, S3 | Inline cache-disabled branch, a second L2 loop inside the same lock, or a single non-inlined Finish call on the unconsumed suffix. The latter two check for exhaustion after accepting an element. |
| T1, T2, T3 | N42 + Q22, P3 + Q22, P3 + Q32. |
| T4, T5 | P3 + R41 or R42. |
| T6, T7 | P3 + Q44 + Q22, P3 + Q22 + Q52. |
| T8, T9, T10 | P3 + Q22 + S3, P3 + Q44 + R41 + S3, N42 + R41 + S3. |

[Replicas](Results/Replicas.csv) measure how much independently emitted equivalents differ in this particular experiment. Q22, Q31, Q51, R1, S1 and T2 have the same rule. R41 and T4, R42 and T5, Q32 and T3, Q44 and T6, Q52 and T7, S3 and T8 are additional copies. Layout, PGO histories and scheduling can move a policy in the ranking. These ranges are descriptive, not confidence intervals.

## Periods and phase changes

[Sequences](Patterns.cs) use uppercase sync and lowercase async subclasses. A through E represent depths 1, 2, 4, 8 and 16. X and x are ordinary sync and async Defer. Words repeat and truncate at 32. HTrap maps the previous H-series blind spot to 20 ordinary and 12 other elements. HShift changes the phase. All fast variants still see every ordinary hit. SamePair covers two families. AB covers two types of one family. RoundRobin and Grouped use the same four types and histogram. StableFirst, StableLast, FamilyLast, BothLast, LateSame, LateOther and the plain transitions distinguish recovery from exit cost.

[The instrumented build](Counters/Generate.ps1) executes copies of the generated methods with counters added at each plain probe, cache key equality and base test. [Decisions](Results/Decisions.csv) separates key hits and extra key comparisons for recency. It measures source decisions. It excludes slot metadata, null and self tests and JIT speculation. Only the uninstrumented assembly enters timings. [The search](Counters/Program.cs) repeats disposed objects, keeping the real locking and validation paths. Each candidate executes every word of length 1–8 over ABC, ABa and ABX, 9,840 words per alphabet. The search includes repeated phases, non-primitive periods and overlaps across alphabets. It records the first maximizer of failed lookups and of key plus base tests separately in [Search](Results/Search.csv). Every candidate then registers fresh live guards for all 38 distinct witnesses in [a second timing experiment](Results/Witnesses.csv). These maxima are bounded by the chosen alphabets, periods and metrics. They do not establish the globally slowest input.

* For ABCC the repeated hit resets Q13 before its fourth consecutive miss. P3 and Q13 do 56 key comparisons, T2 does 11, T4 does 9. T2 misses five times over six attempted lookups. ABAA reaches 17 failed lookups for T2. With four starting credits, misses cannot exceed hits plus four, giving an absolute bound of 18 misses in 32 inputs. T4 bounds them at four.
* On AB, T6 can hold both sync classes and hits 30 times. T4 falls back after four failures. FamilyLast restores 19 hits for T7. LateSame remains in the same family and supplies no free restart signal. Earlier exit can therefore sacrifice most of a later stable run.

## Timing protocol

[Paired cells](Results/Pairs.csv) cover .NET 8, 9, 10 and 11 on Windows x64. Each uses Workstation and four-heap Server GC, JIT Tiered PGO on and off or Native AOT. Tiered PGO has no AOT setting. [Sweep](Sweep.cs) warms five blend blocks, registers arrays of 32 in 51 measured rounds of 20 batches per policy, rotates every policy through every position and repeats in a fresh process with reversed case and policy order. Setup and disposal are outside the registration stopwatch. Each measured call must finish cleanup. Bytes in Pairs are summed across the measured intervals. They can include runtime initialization.

For each environment, order, input and policy use the median of the 51 ratios to B in the same round. Then take the median across selected environments and orders for each input. [Grid](Results/Grid.csv) includes the median ns and the separately aggregated percentage. Cross-input scores use a geometric mean with equal weights. The overall includes 15 depth cases, 6 type-count cases, 9 regular shapes and 30 extra sequences. Poly summaries exclude Poly1. Depth 16 covers sync, async and mixed. [Scores](Results/Scores.csv) includes both orders separately. [Environment scores](Results/Environments.csv) retain all 24 configurations. [Analysis](Analysis/Program.cs) lists every group explicitly.

[Distribution shifts](Results/Training.csv) use the [existing training runner](../Inlining/Shift.cs). Each .NET 11 process is trained on Plain, State, From, Custom, Equal, Poly or Blend and then sees ten inputs in rotation. Each cell uses 13 rounds of 32 batches per policy and measures ns per element. [Mismatch](Results/Mismatch.csv) keeps all 63 unequal pairs in each order, environment and policy. These are initial training profiles. Tiered compilation may continue during measurement.

[BenchmarkDotNet](Results/Benchmarks.csv) runs all 51 policies across 51 cases and four .NET 11 JIT configurations. There are 5 warmups and 12 measured iterations per in-process Monitoring job, with MemoryDiagnoser. The [shared harness](../Inlining/Bench/Program.cs) enables additional patterns only for ADAPTIVE. Registration normally seeds one item and times 31 more, Cold and Overflow time 32 and 64. Lifecycle includes creation and cleanup. ProbeOnly registers disposed inputs. Contention uses Parallel.For with four workers. [Suite summaries](Results/BenchSummary.csv) use the median time divided by the baseline median per case. Startup and allocation noise differ from the paired runs.

[Fixed writers](Writers/Native/Program.cs) also run on Native AOT. A barrier synchronizes four long-lived threads on one tracker. Each registers 32 batches of 32 items. The measured duration from first start to last finish is divided by 128. [Writers](Results/Writers.csv) includes wins and the number of rounds with overlapping intervals on all four workers. The pairedOverlap and percentPairedOverlap columns restrict the comparison to rounds where both B and the candidate show four overlapping intervals. This subset is sensitive to selection and can be small. Overall scores keep every round. [Witness timing](Writers/Native/Worst.cs) follows the writers and uses 21 rounds of 24 calls in a single thread. Neither timing includes object construction or disposal.

The initial matrix used logical processors 10, 12, 14, 16, 18 and 20, reversing the CPU list with the input order. The lane bound to 16 took substantially longer than peers. [A full repeat](Repeat.ps1) used 10, 12, 14, 18, 20 and 22 in both directions. The [repeated input grid](Results/RepeatGrid.csv), [round-matched cells](Results/RepeatPairs.csv), [scores](Results/RepeatScores.csv), [replica spread](Results/RepeatReplicas.csv) and [environment breakdown](Results/RepeatEnvironments.csv) are retained alongside the initial sweep. The interactive report defaults to the repeat.

The first BenchmarkDotNet pilot repeatedly applied the same power scheme. It was stopped and excluded. The final run used DontEnforcePowerPlan and a single serial lane pinned to 2, 4, 6 and 8. The training jobs used 18, 22 and 24. Some runs overlapped local compilation, memory measurement or diagnostics. The fixed writers ran between the two sweeps, using CPUs 10, 12, 14 and 16. The second sweep avoided builds and memory diagnostics, with BenchmarkDotNet still active on other logical processors. Core sharing, CPU frequency and GC scheduling remain possible sources of noise. Small differences should be read in light of the replica spread and direction changes.

## Machine code and executed type checks

[Code](Results/Code.csv) and [Methods](Results/Methods.csv) sum tracker and nested methods, including each emitted Finish and cold path, excluding the unrelated typed TrackEntries control. JIT sums the latest observed body by method ID after exercising registration, growth, throws and the adaptive tail. Native AOT sums MethodCode map sizes. This measures tracker code, excluding unrelated runtime libraries and metadata. [SoloCode](Results/SoloCode.csv) additionally checks that each .NET 11 AOT image contains just one tracker. [Image totals](Results/Images.csv) additionally sum every MethodCode row in each standalone program and read the PE .text virtual and aligned file sizes. T4 added 405 bytes of tracker code, 399 bytes of program-wide MethodCode and 384 bytes of virtual .text compared with B in both GC modes. File alignment and the linked native runtime contribute to these different totals. A larger body can fit an existing code page. Working set must be measured separately.

[Trace](Solo/Trace.ps1) attaches DbgEng to separate .NET 11 x64 diagnostic children only. It warms 1,280 blended and 256 polymorphic batches in each of five blocks, then captures 17 marked inputs of length 32 for every candidate and configuration. [Duplicates](Results/Duplicates.csv) counts actual executions of recognized inline comparisons against constant type pointers. Core and Finish addresses are both included. A repetition means the same exact target on the same element. The first ordinary type constant is visited exactly 32 times in fast variants, including the second loop. B has no ordinary fast check. B's distinct targets are counted separately. When no exact instructions are emitted its count is zero even though base validation still runs.

The diagnostic counts exclude variable cache-key equality, self checks, class-helper ancestry traversal, interface dispatch internals and null checks. Source counters include base decisions regardless of JIT lowering. These views overlap and must not be added together. The recognizer is specific to the inspected compiler and target. Timings exclude debugger and instrumented processes. Initial captures covering only the core of the four outlined policies were rejected and recaptured with the helper included.

On 32 distinct synchronous classes, P3 checks the two keys 64 times and T4 checks them 8 times. Both perform 32 synchronous base decisions. In both PGO-on captures the inline exact counts are 128 and 124 respectively. In the PGO-off and AOT captures both have 64 inline comparisons. With the chosen warmup, plain Defer produces 48 comparisons and zero duplicates in all fast candidates. Results are sensitive to PGO history, so the numbers should not be combined with the differently trained N study.

## Correctness and memory

[Validation](Results/Validation.csv) records 1,856 original and 92,800 adapted TUnit executions across the 16 JIT environments. The 24 x64 configurations also cover 29,376 races, 186,048 boundary checks, 287,640 schedule checks, [reimplemented getters](../Joined/Writers/Native/GetterChecks.cs) and depth 1–16 disposal. Additional x86 checks cover .NET 10 and 11. The four production DLLs match the hashes recorded before this study.

[The counter harness](Counters/Program.cs) adds 65 prefix checks per candidate after a high-diversity prefix, including after the exit threshold and around the 32 and 64 boundaries. It covers null, an unsupported object with a hostile getter, repeated explicit getter calls throwing on the second access, self and disposed input. The test checks both processedCount and disposal of each item.

[Layout](Results/Layout.csv) measures seven independent windows of 4,096 uninitialized instances per type and requires at least five exact-size windows. All 1,632 x64 groups passed. Tracker and entries owner remain 40 and 32 bytes on x64 and 24 and 16 on x86. The original 32-entry array remains the sole retained buffer after overflow. A collectible load context containing a registered subclass unloaded in every inspection.

[Resident](Results/Resident.csv) records working set, private bytes and managed heap after collection in 3,672 fresh processes across the 24 environments. Each process exercises one policy in the shared image. [SoloMemory](Results/SoloMemory.csv) and [SoloSamples](Results/SoloSamples.csv) use 102 .NET 11 AOT images with just one tracker each. Five fresh placements per image cover 12 phases from startup and ordinary Defer through 32 and 512 distinct concrete types, return to plain and idle. Private bytes, managed heap and working set answer different questions. A lower working-set median alone does not prove a hard memory bound.

[Paired replay](Solo/Paired.ps1) checks the unobserved sample against the traced launch of the exact same image file. A first run separated measurement and replay. Windows reassigned 382 of 510 addresses. Those samples were discarded for the decision. The replacement protocol immediately replays each sample. A failed trace or changed placement is retained under a separate directory. The verifier checks identical addresses and matching allocation totals and maxima per phase, then matches each table to its call stack. [Cache events](Results/CacheEvents.csv) record Native AOT cached interface dispatch growth. The 4,096-slot table alone costs 131,128 bytes here, separate from other allocations in a registration. Thread allocation is not synonymous with retained tracker state.

StablePoly and Stable512 each had zero registration allocation in all 510 measurements. The median final table capacity was 4,096 for every policy and GC. In 77 individual launches it reached 8,192. T4's idle working-set medians were 21,184 KiB on Workstation and 22,456 KiB on Server. B32 recorded 20,452 and 23,492 KiB respectively. Their ranges overlap. T4's median collected managed heap, however, was 176 bytes higher in both modes.

### First GetType call

[Prime](Solo/Prime.ps1) tests whether the additional managed bytes follow the first GetType call. Within each of B, L2, P3 and T4, two fresh processes launch the exact same image at the same address, in alternating order. One arm evaluates GC.KeepAlive(items[0].GetType()) on the first warmed ordinary batch. Names of command arguments and directories are equal in length to avoid confounding the result with retained argument strings. The [40 pairs](Results/Prime.csv) and [phase medians](Results/PrimeSummary.csv) cover both GC modes and five placements. An earlier unequal-length pilot is excluded.

* WarmPlain allocated 208 additional bytes and the post-collection heap increased by 168 bytes in **all 40 pairs**.
* FirstPoly then allocated 208 fewer bytes in all 20 P3 and T4 pairs. At this phase and at idle their heap deltas were zero. For B and L2 the allocation delta was zero at FirstPoly and the 168-byte heap difference remained in all 20 pairs at this phase.
* This isolates a one-time runtime cost of accessing type objects in this Native AOT program. It accounts for 168 bytes of the median gap. The remaining 8 bytes were already present at startup in the Workstation comparison. In a process that has already initialized the same runtime facilities the marginal cost can differ. This experiment does not identify the retained objects or prove an invariant across runtimes.

## Reproduce

Use the repository SDK on Windows x64 with .NET 8–11, PowerShell 7.2+, MSVC, Windows SDK and local dbgeng.dll. Set CPU indices for the machine. Run from the Raii root and use a fresh output directory. The study used offline restores with an already populated package cache. A normal restore can be used on a connected machine. The commands below separate building, timing, tracing and validation. Keep the generated images until verification completes.

```powershell
$lab = 'benchmarks/RaiiTracker/Adaptive'
$verify = 'benchmarks/RaiiTracker/Validation/Verify.ps1'
$out = 'output/adaptive-new'
dotnet build TedToolkit.Raii.slnx -c Release -m:3
& $verify $out -Snapshot
& "$lab/Run.ps1" $out -Stage Build
& "$lab/Publish.ps1" $out -Stage Build
& "$lab/Solo/PublishAll.ps1" $out -Width 4
& "$lab/Writers/Run.ps1" $out -BuildOnly
dotnet build TedToolkit.Raii.slnx -c Release -m:3
& "$lab/Run.ps1" $out -Stage Check
& "$lab/Matrix.ps1" $out -Stage Check -Modes native -CPU 2,4
& "$lab/Validate.ps1" $out -Stages Tests,Regression,Events
& "$lab/Inspect/Run.ps1" $out
& $verify $out -Fallback
dotnet "$lab/Counters/bin/Release/net11.0/Counters.dll" $out *> "$out/search.log"
& "$lab/Matrix.ps1" $out -Stage Pairs -CPU 10,12,14,16,18,20
& "$lab/Matrix.ps1" $out -Stage Pairs -CPU 20,18,16,14,12,10 -Reverse
& "$lab/Matrix.ps1" $out -Stage Shift -Framework net11.0 -CPU 18,22,24
& "$lab/Matrix.ps1" $out -Stage Shift -Framework net11.0 -CPU 24,22,18 -Reverse
& "$lab/Bench/Run.ps1" $out -CpuMask 0x154
& "$lab/Writers/Run.ps1" $out -SkipBuild -CpuMask 0x15400
& "$lab/Resident.ps1" $out -Runs 3 -Width 6
& "$lab/Repeat.ps1" $out
& "$lab/Solo/Paired.ps1" $out -Runs 5
& "$lab/Solo/Prime.ps1" $out
& "$lab/Solo/Run.ps1" $out -Stage Count -Width 5
& "$lab/Solo/Run.ps1" $out -Stage Count -Width 2 -Resume
pwsh -NoProfile -File "$lab/Bench/Confirm.ps1" $out
dotnet "$lab/Analysis/bin/Release/net11.0/Analysis.dll" $out
& "$lab/Pack.ps1" $out
```

[Pack](Pack.ps1) keeps the sources, generated methods, measurement tables, maps and diagnostic logs. [Replay](Replay.ps1) verifies the frozen Results against the raw archive. For a fresh benchmark, regenerate the snapshots before comparing hashes. Neither script publishes data or modifies production code.
