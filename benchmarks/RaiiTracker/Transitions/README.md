# Managed type caches and distribution changes

[Offline filterable comparison](Results/Report.html) · [Aggregate ratios](Results/Summary.csv) · [Individual cases](Results/Timings.csv) · [Fresh PGO processes](Results/Repeat.csv) · [BDN samples](Results/Bdn.csv)

**Keep the package on B32.** The suite measures 23 managed candidates and three controls on Windows x64 .NET 11.0.1. It changes no shipping type or public signature. The new cache experiments can recover from a short anomalous prefix. Sustained diversity and a late switch remain distinct problems.

## Results

F2 is the strongest new candidate on the 103-input mean after excluding E1 for its loader behavior. F2 still costs 1.62% more than B32 overall. Its separate fallback loop helps compared with J2, which uses the same admission rule. F2 reduces ordinary Defer time by 32.16%, depth-16 time by 26.93% and four-writer deep time by 10.84%. Its periodic regression and cold Native AOT overhead prevent adoption.

The table shows elapsed time relative to B32. Negative values mean less time. Columns through All 103 combine six environments. Four deep uses the four-writer suite. BDN covers the 16 BenchmarkDotNet inputs in four JIT environments. AOT bytes include all emitted tracker methods. Each suite has its own baseline.

| ID | Plain | Depth 16 | ABThenPair | Periodic | Changes | Poly | Four deep | All 103 | BDN | AOT tracker B |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| B32 | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 3487 |
| X1 | -31.80% | -1.04% | -0.67% | +7.63% | -1.16% | +3.61% | -1.65% | +1.95% | -4.52% | 3643 |
| D4 | -33.26% | -36.12% | +20.38% | +14.10% | +6.63% | +4.79% | -13.56% | +3.45% | -7.73% | 4342 |
| E1 | -32.16% | -27.99% | -23.54% | +2.55% | -8.58% | +18.51% | -14.91% | -0.16% | -12.55% | 3741 |
| E2 | -30.57% | -26.89% | -22.56% | +4.26% | -7.01% | +23.43% | -12.42% | +2.30% | -10.58% | 3741 |
| E3 | -30.25% | -24.56% | -20.55% | +4.52% | -5.89% | +23.92% | -10.91% | +3.19% | -10.47% | 3749 |
| F1 | -33.99% | -27.41% | -22.72% | +10.09% | +2.72% | +6.98% | -9.74% | +3.07% | -5.90% | 4183 |
| F2 | -32.16% | -26.93% | -22.52% | +10.01% | -0.14% | +6.18% | -10.84% | +1.62% | -6.41% | 4164 |
| F3 | -28.92% | -19.67% | -13.85% | +26.41% | +2.97% | +33.70% | -11.43% | +14.13% | -2.83% | 4001 |
| F4 | -30.34% | -24.00% | -21.55% | +11.47% | +3.15% | +7.67% | -10.49% | +4.06% | -7.14% | 4231 |
| G1 | -29.93% | -21.53% | +23.94% | +27.94% | +12.80% | +19.93% | -12.71% | +14.88% | -0.69% | 3885 |
| G2 | -29.70% | -21.63% | +17.44% | +22.78% | +9.03% | +16.39% | -15.25% | +11.43% | -6.70% | 3815 |
| G3 | -30.85% | -19.14% | +23.80% | +26.65% | +12.83% | +18.51% | -10.77% | +14.38% | -1.06% | 4031 |
| G4 | -29.95% | -18.48% | +27.64% | +29.47% | +15.33% | +20.83% | -10.19% | +16.66% | -0.68% | 3853 |
| H1 | -32.04% | -24.43% | -21.86% | +10.77% | -0.50% | +17.64% | -13.24% | +5.30% | -8.73% | 3819 |
| H2 | -31.23% | -15.85% | +13.58% | +16.02% | +8.15% | +14.83% | -7.54% | +9.48% | -4.55% | 3657 |
| H3 | -31.09% | -25.86% | -19.66% | +4.90% | -6.31% | +23.90% | -8.99% | +2.92% | -8.20% | 3802 |
| J1 | -29.81% | -22.09% | -17.56% | +15.28% | +6.27% | +22.24% | -10.66% | +10.47% | -2.60% | 3923 |
| J2 | -28.93% | -22.85% | -18.89% | +13.66% | +2.64% | +20.61% | -10.69% | +8.20% | -4.80% | 3893 |
| J3 | -32.38% | -24.99% | -21.42% | +14.62% | -0.93% | +17.98% | -11.33% | +5.87% | -9.18% | 3819 |
| J4 | -30.38% | -22.18% | -16.18% | +14.87% | +3.36% | +20.24% | -8.53% | +8.63% | -5.15% | 4032 |
| J5 | -30.26% | -20.52% | -17.07% | +20.48% | +4.67% | +22.98% | -11.47% | +10.93% | -5.62% | 3861 |
| J6 | -31.07% | -20.03% | -15.04% | +27.01% | +2.67% | +34.91% | -11.15% | +14.32% | -4.16% | 3969 |
| J7 | -31.71% | -23.55% | -21.32% | +6.03% | +0.37% | +15.41% | -13.66% | +4.37% | -8.61% | 3872 |
| J8 | -29.49% | -17.45% | -15.70% | +14.47% | +0.36% | +18.18% | -7.59% | +6.99% | -5.31% | 3657 |
| J9 | -31.44% | -19.61% | -13.94% | +15.61% | +0.54% | +35.43% | -9.71% | +11.53% | -6.05% | 3941 |

### Where the aggregate hides a regression

| F2 environment | ABThenPair | Periodic | Changes | All 103 |
|---|---:|---:|---:|---:|
| Workstation, PGO off | −31.64% | −0.56% | −7.24% | −3.06% |
| Server, PGO off | −33.33% | −5.38% | −9.06% | −5.28% |
| Workstation, PGO on | −1.98% | +44.65% | +19.69% | +17.84% |
| Server, PGO on | −13.16% | +41.47% | +15.50% | +13.28% |
| Workstation, AOT | −22.39% | −2.99% | −6.56% | −4.49% |
| Server, AOT | −28.11% | −5.13% | −9.00% | −5.95% |

In the main paired sweep, F2 won ABThenPair in every environment. Three PGO-on launches per GC (including the main sweep) put F2 between −40.31% and −1.52%. D4 regressed in all six launches, from +4.43% to +78.89%. J2 had a small reversal of +0.67% in one. The earlier D4 result of +33.53% came from a different cohort. These results support the direction of the D4 problem in the paired driver. They do not establish a fixed magnitude or isolate PGO training from code placement.

The same six launches consistently showed F2 losing on Period3 (+5.29% to +44.88%) and Recover16 (+11.99% to +46.33%). Period16 reached +65.81% on Server PGO-on despite 15 hits. The second conflict installs the rare type and the next ordinary element forces exit. Recover4 exhausts the budget on element five and leaves 45 base tests. Preserving the first key across the first conflict helps ABThenPair but provides no general recovery after shutdown.

The narrower BenchmarkDotNet suite measured ABThenPair at −10.97% for D4 and −23.95% for F2. D4 therefore changes sign across drivers. BenchmarkDotNet uses precreated owners and a different warmup and execution order. The main paired driver rotates policies within a much wider workload. Pooling their scores would conceal that disagreement.

### Why ABThenPair matters

A and B denote two distinct 16-level synchronous subclasses. Lowercase a denotes a 16-level async subclass. ABThenPair begins with A, B and then repeats A, a for 30 items. D4 abandons the cache at B. J2 retains A, hits at the very next element and admits a on its first visit. F2, J2, J3, J4 and J5 each recorded 29 trusted hits and four logical base tests. The original loop used 47 base tests. On Workstation PGO-on, the debugger counted 47 class helper calls with 829 comparisons inside the helpers on D4, versus four calls with 70 internal comparisons on J2. F2 made the same four calls with 70 internal comparisons. Inline type comparisons rose from 37 on D4 to 100 on F2 and 103 on J2. Counting one category alone would misrepresent the cost.

In ABCCCC the second conflict allows J2 to install C and reuse it 29 times. Period3 needed six identity reads before J2 shut down. For Recover16 it already shut down on item five, hit just once and performed 39 class tests. J6 still reached eight hits in that case, at the cost of 32 identity reads. See [source counters](Results/Probes.csv) and [instruction counters](Results/Instructions.csv).

### Memory and lifetime

The [GetType control](Results/TypeCostSummary.csv) measured 208 extra allocated bytes and 168 extra retained bytes on the first Native AOT lookup. The increase stayed at 168 B after 512 distinct closed types. Both the IsCollectible and RuntimeTypeHandle arms reproduced it. Neither JIT profile showed a delta in this control. These figures describe the specific cold host. They cannot be multiplied by the number of registrations or treated as universal runtime constants.

E1 held collectible Type references during the callback in all 12 loader cases. All 312 contexts were eventually released. Admission excludes collectible types in the remaining new variants. The caller can still observe transient JIT roots. Native AOT does not load collectible plugins. H2 and J8 eliminate identity reads on the AOT branch. Their 3,657 B tracker bodies are smaller than D4's 4,342 B and larger than B32's 3,487 B. Both measured the same Native AOT idle managed heaps as B32 in the five-launch medians. F2 added 168 B in both GC modes. Its median working sets grew from 21,663,744 to 22,634,496 B on Workstation and from 23,764,992 to 24,436,736 B on Server. J8 measured 22,630,400 and 23,425,024 B respectively. Stable managed size does not imply identical process working sets.

### Tracker code size

| Workstation GC | B32 | D4 | F2 | J8 |
|---|---:|---:|---:|---:|
| JIT, PGO off | 3,843 B | 4,989 B | 4,724 B | 4,182 B |
| JIT, PGO on | 7,331 B | 6,614 B | 6,178 B | 5,845 B |
| Native AOT | 3,487 B | 4,342 B | 4,164 B | 3,657 B |

F2 saves 178 B relative to D4 on AOT but still adds 677 B to B32. On JIT with PGO enabled, the latest F2 bodies are smaller than B32. The sum across all recorded tiers is larger (20,707 vs 18,792 B). See [code by GC and mode](Results/Code.csv) for both totals.

## Variants and controls

[Generate.ps1](Variants/Generate.ps1) specializes the loops at build time. All new candidates are outside the package. They use no object-header reads or private MethodTable layout. D4 is the pinned Windows x64 .NET 11.0.1 control from [Admission](../Admission/README.md). The benchmark host calls its layout preflight. B is the existing production B32 algorithm, X1 is the ordinary Defer fast path without a type cache. The shared caller generator reserves C and excludes it from measurements.

A slot records an exact, previously validated type, never a guard, its state or a getter result. Slots start empty inside each locked 32-item chunk. A conflict is a different type in an occupied slot of the same family. A first fill is free. The ordinary sealed Defer paths precede identity lookup. Generic validation checks the two supported base classes before admission, reads the current tracker state and calls the actual interface getter, including explicit reimplementations. An async self reference is skipped. The split-loop variants complete the conflict element before switching to the B32 tail. No variant reads future elements ahead of a user getter.

| ID | Experiment |
|---|---|
| E1 | Unrestricted managed Type identity replacement. Lifetime control only. |
| E2 | Admit only noncollectible Type objects. Replace immediately on conflict. |
| E3 | Managed RuntimeTypeHandle slots with E2 admission. No raw handle values. |
| F1 | Hold the first key on conflict, exit at the second conflict into a separate B32 loop. |
| F2 | Hold the first key, replace on the second conflict, exit on the third into a separate B32 loop. Ordinary hits do not reset the budget. |
| F3 | Independent two-bit phases in one local integer. Each family follows F2. Stop GetType only when both families have stopped. |
| F4 | Keep the first key, allow a single same-family hit recovery, then exit on the next conflict. Split tail. |
| G1 | E2, disable on the first conflict with a single loop. Retain plain probes after exit. |
| G2 / G3 | G1 with an outlined update by reference / returning the new slot and counter. |
| G4 | G1 with a shared non-plain IsDisposed call site. |
| H1 | E2, F2 rules, one loop, by-reference update. Independent duplicate of J3. |
| H2 | G1 on JIT. On AOT fold out type caching, retaining ordinary Defer specialization. |
| H3 | Require two observations of a noncollectible key before admission. No exit. |
| J1 / J2 | F1 / F2 with one loop and inline updates. |
| J3 / J4 | J2 with the by-reference / returned-value update. |
| J5 | J2 with one shared non-plain getter. |
| J6 | F3 with one shared non-plain getter. |
| J7 | F4 with one loop and an outlined by-reference update. |
| J8 | J2 on JIT, the H2 cache-free branch on AOT. |
| J9 | Shared getter, delayed admission and F2 conflict rules. Second conflict starts a new observation. |

All F–J variants skip collectible admission. H2 and J8 use RuntimeFeature.IsDynamicCodeSupported to drop the optimization whenever dynamic code is unavailable. This is an optimization choice and does not infer loader safety. The unoptimized branch always checks both supported families as needed. The cold-path group has no strategy switch on the hot path. H1/J3 duplication provides a check on sensitivity to code placement.

## What the measurements cover

* The [shared input generator](../Admission/Cases.cs) supplies 53 workloads including 36 depth/diversity combinations. [Extra.cs](Extra.cs) adds 20 periodic and 30 transition cases. PeriodN inserts a different synchronous type at offset 1, RotateN at offset N−1. Both use depth 16 and N in 2, 3, 4, 5, 7, 8, 15, 16, 17, 31. At N=2 they coincide by construction. Recover switches from AB alternation to stable sync/async pairs. Burst reverses this direction. Cross switches from four synchronous types to one asynchronous type. The ten positions are 2, 3, 4, 6, 8, 12, 16, 24, 28 and 31. Recover2 reproduces ABThenPair. Duplicate shapes stay in the aggregate as separately timed cases.
* All 103 paired inputs have 16 rounds of 24 calls in each of two orders. Positions rotate between policies. Preparation and cleanup are outside registration timing. The percentage is the median of 32 within-round ratios. The time is a separate median. Group scores are equal-weight geometric means of these ratios. The all-input score excludes the contention and BenchmarkDotNet suites.
* [Four writers](../Admission/Native/Writers.cs) register 128 batches on one tracker with four persistent threads. The 16 inputs include ABThenPair and late shifts. Each row retains the overlap count for 32 rounds. Scheduling can serialize some attempts.
* [BenchmarkDotNet](../Admission/Bench/Program.cs) runs 16 inputs with pretraining, six warmups and 12 measured iterations of 256 precreated owners in each of four JIT configurations. It measures batches that coexist until cleanup. Compare the resulting medians within this suite only. The paired driver also runs on two separately published Native AOT hosts. AOT has no tiered PGO setting.
* [Instructions](Results/Instructions.csv) are debugger breakpoint hits in independent optimized images. Per batch the columns distinguish inlined comparisons against type constants, class helper calls and comparisons inside these helpers, restricted to direct calls from the traced method. Counts are checked against helper entry hits. The inline count may include PGO guards on runtime types. A helper call is not an extra comparison. [Probes](Results/Probes.csv) uses a separate instrumented build to count source-level lookups and hits on all inputs. Its route column selects the JIT or AOT branch in the audit. It is not an instruction trace. Switch16 in the debugger is the synchronous Shift pattern in the main sweep.
* [Code](Results/Code.csv) reports the core and tracker total including nested types. JIT uses the last recorded body for each observed method ID and includes a separate sum across tiers. Native totals come from the linker map for one tracker per image. The PE .text column includes other runtime and host code. Comparisons between cohorts can include changes in host size.
* [Memory](Results/Memory.csv) and [samples](Results/Samples.csv) cover five process launches per policy and configuration. AOT executables are copied to the same path. Median post-collection managed heap, working set and private bytes are separate measures. Address placement and runtime table growth can shift these numbers. A zero steady allocation count cannot establish a bound on resident memory.
* [GetType control](Cost/Native/Program.cs) uses identical executables in four fresh processes per round with equal-length arm names, rotating order and matching AOT image bases. Empty stores the existing object reference, types obtains the Type, admit also reads IsCollectible, token obtains a RuntimeTypeHandle. Before collection all sinks are cleared. [Raw controls](Results/TypeCost.csv) and [medians](Results/TypeCostSummary.csv) subtract the empty arm. Retained bytes also subtract each arm's own initial heap. Stages are cumulative. The first call examines one closed generic guard type, then repeats, expands through 512 types and finally visits both plain guards.
* [Checks](Results/Checks.csv) include the layout probes on JIT, 152 boundary cases and 24 disposal races per configuration and policy. [Loader](Results/Loader.csv) covers collectible sync and async subclasses and closed generics in four JIT configurations. [Transition checks](Results/Transitions.csv) invoke reentrant and throwing getters before and after cache and chunk transitions, in a separate instrumented executable across both branch choices. [Verify.ps1](Verify.ps1) validates coverage.

## Replay

Use the repository root, PowerShell 7, SDK 11.0.101, Windows x64 runtime 11.0.1, a restored NuGet cache, MSVC and the Windows SDK with debugger support. The measured host has 28 logical processors. Adjust CPU masks in the shared scripts on other machines. Use a new output directory when changing a candidate.

```powershell
$lab = 'benchmarks/RaiiTracker/Transitions'
pwsh -NoProfile -File "$lab/Run.ps1" output/transitions-replay
```

The stages are Build, Check, Solo, Memory, Trace, Timing, Confirm and Report. Solo builds 26 JIT hosts and 52 single-candidate native images. Trace accepts independent workers. Timing is sequential. Confirm repeats the entire PGO-on paired grid twice per GC and extracts nine inputs from all three independent launches. The report stage repeats the untimed audit, validates the saved evidence and produces an offline HTML file and CSVs. Keep local logs, PDBs, maps and disassembly in the output directory.
