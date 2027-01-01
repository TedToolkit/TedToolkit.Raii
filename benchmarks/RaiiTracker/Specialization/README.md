# Batch registration, type specialization and PGO training

[Offline explorer](Results/Report.html) · [All rankings](Results/Ranking.md) · [Case timings](Results/Timings.csv) · [Training](Results/Grid.csv) · [Worst cases](Results/Stability.csv) · [Code, comparisons and memory](Results/Evidence.csv)

The experiment builds 37 named alternatives and four extra U5 thresholds against five controls. All live in benchmark assemblies. B is the package's B32 implementation. The existing public methods, instance layout, synchronization and production code remain unchanged.

## Decision

**Keep B32 in production.** U5c led the 171-input serial sweep and W3 led the API mismatch sweep. Both regressed on polymorphic inputs and grew the standalone Native AOT code. A smaller AOT path exists, but the measurements do not establish unchanged resident memory for a replacement. These are measurements from one Windows x64 host with .NET 11.0.1. No result establishes a universal optimum.

| ID | Serial | Periodic | Multi-type | PGO mismatch | Exact | Repeats | PGO tracker B | AOT incl. caller B |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| B | 0 | 0 | 0 | 0 | 2,232 | 0 | 6,739–7,436 | 5,730 |
| K1 | −11.72% | −18.29% | +3.99% | −1.24% | 2,147 | 12 | 7,183–8,155 | 6,389 |
| Q1 | −10.33% | −16.83% | +4.65% | −2.32% | 2,384 | 12 | 8,038–9,144 | 6,544 |
| T1 | −8.70% | −14.67% | +6.60% | +0.35% | 730 | 12 | 5,824–6,765 | 6,532 |
| T4 | −10.92% | −17.27% | +3.70% | −1.00% | 2,305 | 12 | 5,759–6,622 | 6,550 |
| U5b | −11.97% | −19.02% | +6.59% | −2.58% | 2,384 | 12 | 7,786–8,770 | 6,915 |
| U5c | −12.33% | −19.51% | +6.34% | −2.27% | 2,384 | 12 | 7,815–8,778 | 6,915 |
| V1 | −8.23% | −12.71% | +1.27% | −1.61% | 2,305 | 91 | 7,215–8,162 | 5,697 |
| W3 | −10.91% | −17.77% | +4.74% | −4.41% | 2,384 | 91 | 6,880–8,249 | 6,693 |
| W10 | −4.42% | −8.11% | +9.90% | +0.53% | 1,830 | 208 | 8,908–10,199 | 5,728 |
| W11 | −7.69% | −11.98% | +7.62% | −2.06% | 1,836 | 214 | 7,606–8,578 | 5,728 |

Exact and Repeats sum the four PGO-on diagnostic processes per policy, 1,024 registrations in total. PGO tracker bytes show the range of latest observed method totals. AOT includes the measurement caller to account for inlining. Both collectors gave the same tracker-plus-caller sizes. [Code](Results/Code.csv) also reports the entire executable code section. For example, V1 reduced .text by 32 B with either GC while U5c added 1,184 B.

### What changed the outcome

* **Tail length.** The five U5 cutoffs at 2, 4, 8, 12 and 16 items changed serial time by −8.89%, −11.97%, −10.78%, −12.33% and −10.69%. All five had the same AOT tracker-plus-caller size and the same total observed PGO repeats. U5c reduced sync periodic time by 9.03%, async by 9.86%, mixed by 26.90% and Defer by 29.99%. In Workstation AOT its sync periodic time rose 6.41%. K1 had a smaller polymorphic penalty and a stronger ordinary Defer result. The margin between the top two cutoffs was less than the spread between equivalent K1 and U1.
* **Training.** W3 averaged −3.54% on matched profiles and −10.34% on other profiles with the same ten inputs. Adding six other inputs yielded −4.41% across all mismatches. Count on AsyncRestart averaged +23.91% under mismatched training. The single Server Discard case trained on DeepPair and measured on AsyncRestart rose 173.58%, with +41.78% and +212.78% in opposite orders. Report both orders before treating an extreme as stable. [Grid](Results/Grid.csv) retains the raw ratios.
* **Repeated tests.** The two PGO-on profiles gave 1,673 and 1,479 observed repeats across the 46 policies. The corresponding counts were zero on PGO off and AOT within the recognized patterns. W10 on Workstation with ABThenPair training reached the outlined tail after six Async3 items. For each of the remaining 26 items three distinct sites in RemainingLocked compared the same target. This produced 52 repeats. B32 had no repeats in the main PGO sample but had 32 on Plain in a Workstation ABThenPair pilot. Code shape can change across processes and pretraining. Low repeat counts alone did not predict lower elapsed time.
* **Footprint.** JIT layout checks gave 40 B for every tracker, 32 B for its entries owner and 32 cached primary slots. The median Stable512 allocation was zero in all 276 cells. In separate AOT diagnostics, 74 of 92 processes reached 4,096 dispatch slots and 18 reached 8,192. The corresponding reported table sizes were 131,128 and 262,200 B. B32 itself reached both sizes. These runtime tables, code placement and process-level variation confound small working-set differences. V1 avoids the explicit GetType path under AOT. No production storage or cache was added.

* **Four writers.** U1 (−2.44%) and T4 (−2.38%) had the lowest all-input means. U5c measured −8.70% on DeepPair but −1.01% over 20 shapes. Among 5,520 cells, 51 had no paired round with four-way overlap on both sides. [Overlap sensitivity](Results/OverlapSummary.csv) shows three cutoffs. For example, 98 of U5c's 120 cells had at least eight such rounds. Their mean change was −0.85% for the overlapping subset and −0.63% for all rounds in the same cells. Subsets differ between policies, so use the unrestricted results for ranking.
* **BenchmarkDotNet.** T1 led the 28 API/input combinations at −18.52%. It used the fewest constant comparisons among the candidates shown here, but checking the dynamic type key is outside that count. T1 regressed 6.60% on the multi-type grid and 0.35% on the broader API mismatch suite. T4 reached −16.00% in BDN and −2.38% for four writers, at an AOT cost of 820 B including the caller. V1 had the smallest aggregate multi-type regression (+1.27%) among all alternatives. No alternative beat B32 on that aggregate.
* **Fresh-process rechecks.** [Recheck](Results/Recheck.csv) retains the original Workstation PGO-on sweep and two new runs of the same host, each in forward and reverse order. U5c on State (closure-free Defer) went from +336.54% and −8.05% in trial 0 to −8.06% and +6.33% in trial 1, then −10.80% and +5.01% in trial 2. The large initial slowdown did not repeat. Cross4 remained slower in all six passes, ranging from +0.13% to +38.40%. Trial 1 began while the offline report was being generated. Absolute times varied considerably across processes. Keep the rechecks separate from the original rankings. The experiment cannot isolate tiering, scheduling and code placement as causes.

## What the candidates change

[Generate.ps1](Variants/Generate.ps1) emits a tracker per policy, using the [previous generator](../LoopLayout/Variants/Generate.ps1) as its source. The measured loop never switches on a policy ID. The non-caching path validates the two supported guard families and calls the interface getter. An explicitly reimplemented getter can throw, mutate the input array or dispose the owner. Reading ahead across that call would change semantics. Every variant checks each item in order, counts the accepted prefix, preserves self handling and resets local state for each chunk of up to 32 items. No policy persists a type key on the owner, in static state or in a thread cache. Only validated, non-collectible types can seed the slots. No candidate reads a runtime type layout.

| Policy | Hypothesis and implementation |
| --- | --- |
| B, X1 | Production B32, then a control with two sealed ordinary Defer paths and no type cache. |
| K1, Q1, P4 | K1 lets the JIT inline the core. It recognizes ordinary Defer first, then keeps one Type per family. The first conflicting key is ignored, the second replaces its slot and the third ends specialization. Q1 outlines the generic suffix. P4 combines the previous F2 strategy with a generic AOT branch. |
| R1, R2 | R1 validates the family on every custom item and feeds that typed receiver to the interface getter. R2 has separate getter sites for two hits and two validated misses. Both preserve explicit interface dispatch. |
| R3, R4, R5 | R3 updates after the getter, R4 shares TryTrackLocked, R5 moves the custom path into a non-inlined method with by-reference locals. |
| S1, S2, S3 | S1 admits the first eligible async guard. S2 and S3 can also admit a run of two or three matching sync keys. Failed sync probation disables further admission for S2 and S3. |
| S4, S5, S6 | S4 still accepts a later async key after sync probation fails. S5 allows one fresh async admission after cache exit. S6 uses one active slot until the opposite family appears. |
| T1, T2, T3, T4 | Try the key before ordinary Defer once a slot is populated, after the first hit, or in a second loop after admission. T4 skips comparisons against empty slots. Earlier GetType calls can make an ordinary Defer more expensive after custom inputs. |
| U1, U2, U3, U4 | U1 and U2 repeat the inline and outlined K1/Q1 layouts. U3 outlines a suffix with X1 specialization. U4 separates family validation from the remaining generic loop. |
| U5a, U5b, U5, U5c, U5d, U6 | Inline suffixes of at most 2, 4, 8, 12 or 16 elements and outline longer ones. U6 expands the last one to three operations straight through and otherwise keeps a loop. |
| V1–V4 | Select once using RuntimeFeature.IsDynamicCodeSupported. Use K1 where supported. Otherwise use B32 with constant chunk size, B32 with the chunk argument, X1, or ordinary specialization with a shared generic append path. Dynamic code can also be unavailable outside AOT. |
| W1–W4 | R1, R2, R2 + U2, R3 + T1. |
| W5–W8 | S1 + U2, S4, S4 + T3 + U2, S5 + T1 + U3. S4/S5 own the admission rule in combined versions. |
| W9–W12 | S4 + R2 + T3 + U5, W7 + V2, W9 + V2, W7 + V4. V selects the fallback, leaving the combined JIT path intact. |

U1/K1, U2/Q1, W1/R1, W2/R2 and W6/S4 intentionally repeat algorithms under distinct method identities. Their spread is a useful check on code placement, tiering and noise. Treat small rank differences with caution.

## Reading the comparisons

* [Inputs](Patterns.cs) extend the [common 53](../Admission/Cases.cs) with 80 periodic inputs, 30 phase changes and eight stress sequences. The grid covers depth 1, 2, 4, 8, 16 and 32 and one to 32 distinct types. Periods are 2, 3, 4, 5, 7, 8, 15, 16, 17 and 31. A rare item occurs at offset 1 or period minus one. The offsets coincide at period 2. Period/Rotate alternate two sync types, Async/LateAsync two async types, Mix/LateMix switch family and Defer/LateDefer interrupt ordinary sync/async Defer with a custom sync guard. Recover, Burst and Cross switch distribution after 2, 3, 4, 6, 8, 12, 16, 24, 28 or 31 items.
* [Main sweep](../LoopLayout/Native/Program.cs) measures registration with work outside the timed call to create, fill and release items. Two orders each collect 16 measured rounds of 24 calls. Each ratio is the median of round-wise ratios to B32. Negative percentages indicate lower elapsed time. The separate median times need not divide to that ratio. [Summary](Results/Summary.csv) uses equal-weight geometric means. Deep combines DeepPair, DeepAsync and P16x1. Poly covers 30 multi-type grid cases. Changes covers 42 sequences. The eight stress sequences are separate. The worst aggregated input can differ from the worst single environment in [Stability](Results/Stability.csv), which also counts sign reversals across orders.
* [Four writers](../Admission/Native/Writers.cs) share a tracker across 128 batches per round and 20 shapes with 32 measured rounds. Overlap counts rounds in which all four registration intervals intersected. Scheduling can serialize part of a run. [Overlap](Results/Overlap.csv) also filters to rounds in which both B32 and the candidate had all four intervals intersect. Retain the sample count. Conditioning on overlap can favor slower operations and sparse cells can be unstable. The ranking includes all rounds.
* [BenchmarkDotNet](../LoopLayout/Bench/Program.cs) runs 5,152 cases in four dedicated JIT processes. Each uses in-process Emit, Monitoring, six warmups, 12 measured iterations of 128 batches, MemoryDiagnoser and no outlier removal. The fixture keeps 128 owners alive until iteration cleanup. They cannot all reuse the same cached entries owner. Compare the reported allocation per operation separately from the single-owner steady-state probe. The seven inputs are Plain, ABThenPair, Period3, Async3, Mix3, Defer3 and Recover16. [Iteration data](Results/Bdn.csv) use ns per batch. Native AOT uses the compiled direct-call harness. Debugger counts and targeted pretraining require separate runs. The suites have different weightings and lifetimes, so they are reported separately.
* [API calls](../LoopLayout/Api.cs) cover TrackRange, TryTrackRange with out _, consumed progress and partial failure. In Partial the sixteenth getter disposes the owner and returns true. The next valid item must be refused with progress 16 and an untouched suffix. This case includes disposal cost.
* [Grid](Grid.ps1) launches 52 processes across both collectors. Mixed training uses DeepPair, P16x32, Plain and Period3. PGO on adds ten single-input profiles. PGO off and AOT use the mixed control. Each process measures all 16 actual inputs and four APIs, so tiering can continue after training. Two opposite orders reverse policies, inputs and APIs, ten measured rounds per order and 24 calls per round. [API summary](Results/Api.csv) groups by input and API before averaging. Mismatch excludes mixed and identical profiles. Matched and Mismatch10 both restrict the comparison to the ten inputs with matching training. [Sensitivity](Results/Sensitivity.csv) compares each matched ratio with the geometric mean of the other nine training ratios. A change can reflect either side of the B32 comparison. WorstPct in the API summary averages over training before taking an extreme. Stability retains the single worst mismatch.

## What the runtime actually executed

[Trace.ps1](Trace.ps1) attaches the local Windows debugger to a single-candidate executable. It disassembles the last observed JIT bodies or the AOT tracker and measurement caller. Each trace measures TrackRange on eight named inputs with 32 distinct live guards per input. An observed increment of the entries count closes an item. The analyzer rejects any trace with fewer or more than 32 boundaries. No breakpoint run contributes to the timing results.

[Instructions](Results/Instructions.csv) counts executions of recognized constant-address type tests. The x64 matcher requires a move of a type-sized immediate or an AOT vftable address load immediately before a comparison using that register. A repeat is another recognized comparison with the same target within that item's registration. A third test contributes a second repeat. The objects column counts affected items once. [Repeated](Results/Repeated.csv) keeps the zero-based item index and both instruction addresses. [Sites](Results/Sites.csv) verifies the target and identifies the containing method for both addresses. Addresses are meaningful only within the same policy, GC, mode and training process. They are never dereferenced by the library.

The counts cover only the listed instruction patterns. Dynamic slot comparisons, class-helper internals, hoisted constants and unrecognized instruction sequences are outside its scope. Class-helper and interface calls have their own pattern counts. The experiment cannot identify why the JIT chose a specific comparison solely from an instruction hit.

The diagnostic host trains each of three successful API forms in five passes of 640 primary calls and 128 Poly calls. It uses ABThenPair in every mode plus P16x1 in PGO on. The last two JIT passes each add 128 Async3 calls per API to compile otherwise cold outlined suffixes before collecting code addresses. [Pilot](Results/Pilot.csv) preserves B, K1 and Q1 without this extra training. The pilot was incomplete for other policies and excluded from the main analysis. It can be reproduced in a separate output root with Solo.ps1 -Pilot, followed by Trace.ps1 for the three controls, both collectors and both PGO-on profiles, then Sites.ps1 -Pilot. The diagnostic training differs from the API timing grid.

[Code](Results/Code.csv) sums observed tracker and nested method sizes. JIT uses the last observed body per method ID after ABThenPair training. AllTiersB counts all events. [Evidence](Results/Evidence.csv) includes the second PGO profile and totals comparisons over eight inputs. AOT builds a separate executable per policy and GC. It uses map MethodCode lengths, including nested methods, plus a separate tracker-with-caller total and PE .text virtual size. A folded method has no standalone bytes. The total is specific to this reachable host.

[Memory](Results/Memory.csv) reports five fresh launches per configuration. [Samples](Results/Samples.csv) keeps managed heap, working set, private bytes and allocations by phase. After 4,096 steady batches with 512 closed types the host returns to Plain and samples the idle process. [Cache](Results/Cache.csv) follows runtime dispatch-table expansions in 92 additional AOT launches. Cache capacity and idle managed bytes in this file belong to those separate launches. They cannot be subtracted from a different process's idle sample to calculate the cost of GetType.

[Checks](Results/Checks.csv) include 152 boundary tests, 24 disposal races with finalization enabled and disabled, 171 lifecycle inputs and [300 transition checks](../LoopLayout/Native/TransitionChecks.cs) per configuration and policy. Both Track and counted Try cover throwing getters and reentrant replacement. JIT also checks tracker and entries layout and [collectible contexts](Results/Loader.csv). Each loader must unload after registration. A temporary root during a callback is permitted.

## Replay

Use PowerShell 7.2+, Windows x64, .NET 11.0.1, SDK 11.0.101, restored packages, MSVC and the Windows SDK debugger. The affinity masks target the original 28-logical-processor machine. Server GC uses four heaps with dynamic adaptation disabled. Use a new root after modifying templates or hosts.

```powershell
$lab = 'benchmarks/RaiiTracker/Specialization'
pwsh -NoProfile -File "$lab/Run.ps1" output/specialization-replay -Jobs 6
```

Run stages Build, Check, Solo, Trace, Cache, Memory, Grid, Timing, Recheck and Report in order. Grid, Timing and Recheck accept -Resume. A rerun writes Results in this directory. Generated tracker sources, image hashes, raw timing rounds, PDBs, ILC maps, disassembly, breakpoint hits and BenchmarkDotNet artifacts remain under the output and intermediate build directories. The optional Test-Report.ps1 script uses Node to exercise the HTML filters, sorting and policy coverage offline.
