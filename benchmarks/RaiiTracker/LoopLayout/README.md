# Loop layout, progress reporting and profile changes

[Interactive comparison](Results/Report.html) · [Rankings](Results/Ranking.md) · [Main sweep](Results/Summary.csv) · [Per-case times](Results/Timings.csv) · [API comparisons](Results/Api.csv) · [Training sensitivity](Results/Sensitivity.csv)

**Keep B32 in the package.** None of the tested variants demonstrated a consistent improvement across polymorphism, changes in distribution and different API usage while keeping the resident memory budget. The package sources and public API are unchanged. All experimental code lives under benchmarks.

## Findings

K1, which lets the runtime decide whether to inline the core, led the serial 103-input sweep at −2.30%. K2 was close at −2.09%. Both lost on diverse inputs and retained 168 B more than B32 in the median Native AOT host. K1 was faster on five configurations but slower on Workstation PGO on (+12.08%). With Server PGO on it measured −7.08%. These observations combine GC choice, code placement and training. They cannot isolate a GC effect.

| ID | Plain | Deep | Poly | ABThenPair | Periodic | Changes | All 103 | Four deep | Four all | BDN |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| F2 | -33.13% | -30.18% | +7.18% | -26.56% | +3.04% | -3.48% | -0.95% | -11.73% | -0.70% | -6.72% |
| K1 | -33.53% | -31.86% | +6.17% | -28.50% | +1.05% | -4.80% | -2.30% | -12.56% | -1.60% | -10.29% |
| K2 | -34.97% | -31.47% | +6.79% | -28.45% | +1.14% | -4.84% | -2.09% | -13.39% | -1.01% | -14.51% |
| L3 | -33.62% | -31.88% | +8.50% | -28.95% | +1.97% | -4.24% | -1.22% | -12.60% | -1.61% | -18.88% |
| N4 | -32.06% | -32.23% | +7.66% | -29.03% | +2.31% | -4.48% | -1.63% | -12.81% | -0.84% | -12.92% |
| Q1 | -33.55% | -30.45% | +7.65% | -27.27% | +3.85% | -3.86% | -0.88% | -11.72% | -1.87% | -15.93% |
| P2 | -32.52% | -19.58% | +6.27% | -18.15% | +4.64% | -1.35% | +0.72% | -8.67% | -1.08% | -18.94% |
| P4 | -21.48% | -20.89% | +5.16% | -19.66% | +3.56% | -1.74% | +0.01% | -9.80% | -0.96% | -17.93% |
| Q8 | -32.37% | -22.63% | +8.76% | -20.61% | +3.62% | -2.30% | +0.59% | -9.92% | -1.76% | -15.00% |
| Q8b | -32.58% | -21.92% | +7.61% | -20.02% | +3.38% | -2.18% | +0.12% | -9.22% | -1.16% | -16.75% |

The main sweep measures TrackRange. The narrower BenchmarkDotNet job covers four APIs on four inputs. Its fastest mean was L4 at −21.77%, while the same implementation measured +0.07% in the main sweep. The suites differ in setup, pretraining, data lifetime and timed operations. They are not pooled. [Pilot.csv](Results/Pilot.csv) records the exploratory pass that partially overlapped debugger work on separate CPU masks. That pass ranked K2 ahead of K1. All published main, four-writer and BDN rankings use a fresh serial pass after profiling. The margin between K1 and K2 is too small to claim a stable winner.

The API grid ran in a separate series of 40 fresh processes. It favored Q1 under mismatched PGO training. Q8 kept the ordinary Defer benefit, but its AOT-only deep group was +1.17% against B32 compared with −28.22% for F2. Across both PGO-on GCs the 20 periodic inputs measured +12.37% for F2, +8.29% for K1, +12.45% for Q1 and +10.76% for Q8. No tested combination solved both problems.

### The same input under different training

Q1 led the 12-input mismatched training grid at −5.67% across the four APIs. The counted and discard paths behaved differently from Track, and partial failure spent much of the interval disposing a prefix.

| PGO on, both GCs, unmatched training | TrackRange | Try discard | Try count | Try partial | Mean |
|---|---:|---:|---:|---:|---:|
| F2 | −3.38% | −4.36% | −3.33% | +0.33% | −2.70% |
| K2 | −4.06% | −4.58% | −4.09% | +0.08% | −3.18% |
| Q1 | −6.89% | −7.92% | −6.84% | −0.85% | −5.67% |
| Q8 | −6.62% | −3.79% | −2.60% | +0.45% | −3.17% |
| Q8b | −6.83% | −3.42% | −2.85% | +0.49% | −3.19% |

Restricting both groups to the same seven actual inputs changes the Q1 mean to +0.58% for matched training and −12.24% for the other six profiles per input. These are ratios to B32 trained the same way. A faster baseline can make a candidate look worse even if its own elapsed time does not change. The reversal alone cannot isolate the cause.

| Q1 TrackRange, both GCs | Matched | Other six profiles | Most costly different training | Change vs B32 there |
|---|---:|---:|---|---:|
| P16x1 | +19.28% | −20.14% | Period3 | +26.22% |
| P16x32 | +4.73% | +13.57% | Plain | +26.42% |
| Period3 | +20.96% | +6.53% | P16x1 | +30.30% |
| ABThenPair | −15.43% | −28.75% | DeepPair | −13.81% |
| Recover16 | +12.01% | +12.16% | DeepPair | +28.03% |

For P16x1 training followed by Period3, Q1 cuts the F2 regression from +57.34% to +30.30%. K2 still takes +57.68%. For DeepPair followed by Recover16, the changes are +46.83% on F2, +44.24% on K2 and +28.03% on Q1. Tail isolation helps these cases without fixing them.

### What the machine executed

The following counts are for a 32-item Period3 batch under Workstation PGO on. The registration instructions column covers TrackRange and the measured tracker helpers. The last three columns count the register-indirect memory increment used for progress on this target.

| ID | Registration instructions | Jump instructions | Class helper calls | Track inc | Discard inc | Count inc |
|---|---:|---:|---:|---:|---:|---:|
| B32 | 1,652 | 398 | 32 | 0 | 32 | 32 |
| F2 | 1,998 | 486 | 30 | 32 | 32 | 32 |
| K2 | 2,019 | 485 | 30 | 0 | 32 | 32 |
| Q1 | 1,939 | 489 | 30 | 26 | 32 | 32 |
| Q8 | 1,973 | 499 | 30 | 0 | 32 | 32 |

K2 removed 32 progress increments but executed 21 more instructions than F2. With Q1 the inlined prefix avoids the store and the separate tail still writes progress for the remaining 26 items. On ABThenPair, Q1 stays in the prefix and drops all 32 progress increments. Its four class helper calls replace B32's 47. The instruction counts above exclude the work inside those runtime helpers.

### Code footprint and memory

| ID | JIT Workstation PGO on | AOT tracker | AOT with caller | Workstation AOT idle managed delta | Server AOT idle managed delta |
|---|---:|---:|---:|---:|---:|
| B32 | 7,328 B | 3,487 B | 5,380 B | 0 B | 0 B |
| F2 | 6,403 B | 4,164 B | 6,039 B | +168 B | +168 B |
| K2 | 9,865 B | 2,937 B | 9,718 B | +168 B | +168 B |
| Q1 | 9,166 B | 4,319 B | 6,194 B | +131,240 B | +168 B |
| P2 | 6,397 B | 3,643 B | 5,518 B | 0 B | 0 B |
| P4 | 6,404 B | 3,472 B | 5,347 B | 0 B | 0 B |
| Q8 | 7,831 B | 4,357 B | 6,217 B | 0 B | 0 B |
| Q8b | 7,773 B | 4,358 B | 6,218 B | 0 B | 0 B |

K2 inlined three entry paths into the AOT diagnostic caller. Its standalone tracker saves 550 B while its tracker plus caller grows by 4,338 B. P4 comes closest to the baseline code budget by falling back to the generic loop. Q8 retained the baseline AOT managed heap in both GCs. Its median working sets were 22,687,744 and 23,633,920 B compared with B32 at 22,581,248 and 23,056,384 B. All 258 configurations recorded a zero median for the last 4,096 steady registrations. This does not remove the cold or resident costs.

The [dispatch cache experiment](Cache.ps1) separately traced the runtime table creation calls for all 86 AOT images. In the [cache traces](Results/Cache.csv), Workstation Q1 grew from 4,096 to 8,192 slots at Warm512. B32 stopped at 4,096. The table size difference was 131,072 B. Together with the 168 B cold type cost, this accounts for the observed 131,240 B gap in that diagnostic pair. In these separate launches F2 also reached 8,192, while Server J8 stayed at 4,096. The five-launch medians differ for these two candidates. Table growth depends on the launch and workload. It is unsafe to assign every candidate a fixed surcharge.

## Implementations

[Generate.ps1](Variants/Generate.ps1) starts from the locked 32-item F2 chunk. The classes are generated under `obj`, compiled into the laboratory assembly and selected before each measurement. Every new candidate uses the same storage as B32. There is no new field, static cache or run-time policy selector in a tracker. The admission test only retains noncollectible managed types within a chunk. The test harness carries the shared Admission preflight. None of the new algorithms reads a private MethodTable layout.

| ID | Difference from F2 |
|---|---|
| B, X1, F2, J8 | Production B32, ordinary Defer specialization, split-loop managed cache and single-loop JIT cache with an AOT fallback. C is the shared caller generator's reserved entry. |
| K1, K2 | Let the runtime decide whether to inline the core, or request aggressive inlining. |
| K3 | Pass a constant reporting flag from the two public entries. The core retains the default F2 inlining barrier, so the flag can remain a branch. |
| K4 | Specialize on two empty value types. Try requests the counted instantiation. |
| K5 | Emit both loops from a single template. Remove all progress stores from the Track copy. |
| K6 | Give Track a dedicated no-count loop and retain the original F2 Try implementation. For F2 alone this duplicates K5 by design. Its role in the Q combinations is to limit JIT changes to the Track loop. |
| L1 | Move the suffix to a non-inlined helper receiving the chunk and current index. |
| L2, L3 | Pass only the remaining span. L2 forbids inlining, L3 leaves that decision to the compiler. |
| L4 | Keep one append site. After exit, skip both plain probes and cached classification. |
| L5 | Outline compaction and first slot allocation. Growth and overflow were already outlined. |
| L6, L6b | Compare a zero-based index on the suffix with a bounded Unsafe.Add loop. L2 supplies the foreach control. |
| M1, M2 | Outline the entire miss including base checks, or only the type admission update. |
| M3 | Share the non-plain getter. |
| M4, M5 | Isolate the getter in a non-inlined method, with default tiering or AggressiveOptimization respectively. M5 affects the non-plain prefix, including misses. |
| M6 | Apply AggressiveOptimization to the entire core. |
| N1 | Test the budget only on eligible misses and end the prefix by shortening its local limit. |
| N2 | Complete the third conflict using TryTrackLocked and leave the loop directly. |
| N3, N3b | Async-first and most-recent-family-first comparisons. F2 is sync-first. |
| N4, N5 | Jump directly to validated sync/async branches. N5 also uses N1. |
| P1–P5 | Use the F2 prefix and tail when dynamic code is supported. Otherwise use J8's cache-free branch, X1, X1 with outlined throw and cold methods, the generic B32 loop, or plain specialization with a shared generic getter. P3 also outlines cold methods on JIT. |
| Q1, Q2, Q3 | K1 + L2, K3 + L2 + L5, K6 + L2 + L5. |
| Q4, Q5 | L2 + N5 with M1 or M2. |
| Q6, Q7 | K6 + Q4, or K6 + Q5 + L5. |
| Q8, Q8b | Q7 on JIT. On AOT both public entries use P2 or P3 respectively. |

The inline choice in K1/K2 is a request to the compiler. Both public APIs retain the original signatures. Only the void entry may unconditionally omit progress. Try must expose the accepted prefix even when a user getter throws. All paths process elements in order without lookahead, preserve exception parameter names, read the user interface getter and keep the original lock through the switch to the tail. A callback may rewrite an upcoming element or dispose the tracker. No optimized path may skip revalidation of that state.

## Measurement design

* The paired [main sweep](Native/Program.cs) uses [103 inputs](../Transitions/README.md), two orderings, 16 rounds per ordering and 24 registrations per policy per round. Registration excludes preparation and cleanup. The ratio is the median of within-round ratios to B32. Median elapsed times are separate statistics. A negative change means less time. Summary columns use equal-weight geometric means of ratios. Plain is one input. Deep groups P16x1, DeepPair and DeepAsync. Poly covers the 30 multi-type grids. Periodic covers Period and Rotate at ten lengths each. Changes includes 42 other sequences including the 30 phase changes. Repeated equivalent inputs are kept to preserve the existing corpus.
* [Four writers](../Admission/Native/Writers.cs) share one tracker for 128 batches per round using persistent threads and 16 input shapes. The overlap column counts measured rounds in which all four registration intervals overlapped. The scheduler can serialize a round. FourDeep uses DeepPair. FourAll covers all 16 shapes.
* [API tests](Api.cs) run direct generated calls selected outside the timed interval. Track is TrackRange, Discard is TryTrackRange with out _, Count consumes the returned progress. Partial uses a getter on item 16 that disposes the owner reentrantly and returns true. The next valid item must be refused, progress must equal 16 and the suffix must stay live. This column includes the cost of disposing the accepted prefix. It must be compared to B32 Partial.
* [Grid.ps1](Grid.ps1) starts a fresh process per GC, execution mode, training profile and order. Two opposing orders each supply ten measured rounds of 24 calls for four APIs and 12 real inputs. Four pretraining passes alternate DeepPair, P16x32, Plain and Period3 for Mixed, or repeat a single shape. Tiered PGO on adds seven single-shape profiles. Off and Native AOT have the mixed control. Each process measures every real input after training, so later cases can continue to influence runtime behavior. The reverse pass reverses candidates, APIs and inputs. AOT has no dynamic tiered PGO.
* [Grid.csv](Results/Grid.csv) stores every training/input cell and both orders. [Api.csv](Results/Api.csv) groups ratios by actual input and API before averaging. Mismatch excludes mixed training and identical train/test shapes. Matched contains only the seven shapes with matching training. Mismatch7 restricts mismatches to those same seven shapes. [Sensitivity.csv](Results/Sensitivity.csv) compares the ratio against B32 under matched training with the geometric mean under the other six training distributions for the same input and API. A ratio shift includes changes in both the candidate and B32. WorstPct in the Mismatch summary is the highest **training-averaged** input/API ratio. The maximum individual cell can be higher.
* [BenchmarkDotNet](Bench/Program.cs) runs the 43 policies across four APIs and Plain, ABThenPair, Period3 and Recover16 in four JIT modes. One pre-trained in-process job per environment uses six warmups and twelve measurements of 128 precreated owners per iteration. Each invocation stores the result for subsequent verification. Setup and cleanup are outside the interval. Partial still disposes during registration. Compare medians only within the same suite. The BDN memory diagnoser and the per-call allocation counter have different boundaries. [Iteration samples](Results/Bdn.csv) are retained.
* [Instruction profiles](Results/Instructions.csv) come from a separately warmed [diagnostic executable](Solo.ps1) for one candidate at a time. [Trace.ps1](Trace.ps1) disassembles the loaded code, sets breakpoints on straight-line block entries and weights instructions by observed hits. The four shapes use 32 elements for each of Track, Discard and Count. Partial has callbacks, exceptions and cleanup which make the straight-line return assumption unsuitable. Its timing is covered by both suites. Workstation PGO on records full registration blocks and jump counts. Other profiles record selected executed instructions only. Blank cells indicate an unmeasured quantity. Counts are scoped to the listed registration and helper methods. They exclude runtime, class helper internals, GC and user bodies and are different from whole-process hardware retired instructions. K2 AOT includes the portion of Measure between the debug markers, including clock reads. Comparisons of K2 calls with other AOT methods include that overhead.
* In the instruction table, increments counts x64 memory inc instructions with a register-only address. In these images this pattern identifies the progress update separately from the tracker count at offset 18h. It omits initialization and other store encodings. Interface, class-helper and immediate type-test counts use the instruction patterns documented in Trace.ps1. They do not include every possible compiler representation. Tail is the dynamic instruction count inside separately emitted Remaining methods. Zero can indicate inlining.
* [Code.csv](Results/Code.csv) reports emitted tracker and nested method bytes. For JIT each method ID contributes the last body captured in the independent diagnostic run. AllTiers sums all its observed versions. The AOT map includes only a single tracker per executable. Compare TrackerPlusMeasure as well as .text because a method can move into the caller. An absent standalone method contributes zero. The PGO profile of this host differs from the timing drivers.
* [Memory](Results/Memory.csv) uses five isolated launches per candidate and mode. [Samples](Results/Samples.csv) retain working set, private bytes, post-GC managed heap and allocations by phase. The last 4,096 batches exercise 512 closed types before returning to Plain and taking the idle sample. A stable allocation count of zero does not establish a bound on resident memory. Native host address placement and runtime dispatch tables can affect both peak and retained bytes. The independent [GetType experiment](../Transitions/Results/TypeCostSummary.csv) previously measured 168 retained bytes on this runtime.
* [Checks](Results/Checks.csv) combine 152 boundaries, 24 disposal races, 103 lifecycle inputs and [300 transition checks](Native/TransitionChecks.cs) for each policy/environment. Both Track and counted Try see throwing getters and reentrant array replacement. Layout measurements run on JIT. [Collectible loader cases](Results/Loader.csv) are JIT-only and require all contexts to unload after the call. A temporary JIT root during a callback can affect the during column.

## Replay

Use PowerShell 7.2+, Windows x64 .NET 11.0.1, SDK 11.0.101, restored packages, MSVC and the Windows SDK debugger. Use a new output root after changes to any template or host. CPU masks assume the original machine's 28 logical processors.

```powershell
$lab = 'benchmarks/RaiiTracker/LoopLayout'
pwsh -NoProfile -File "$lab/Run.ps1" output/layout-replay -Jobs 6
```

Use the Build, Check, Solo, Trace, Cache, Memory, Grid, Timing and Report stages in order. Trace resumes completed diagnostic images. Grid and Timing accept -Resume. The default replay separates diagnostic and timed stages. Reports contain static data and can be opened offline. Binary images, PDBs, generated source, maps, breakpoint logs and raw timing rounds stay in the local output directory. The generators and analysis use C# and PowerShell.
