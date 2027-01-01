# T4 with a fixed AOT path and earlier cache exit

[Complete rankings](Results/Ranking.md) · [Offline explorer](Results/Report.html) · [All timing cells](Results/Timings.csv) · [PGO training](Results/Grid.csv) · [Code and observed tests](Results/Evidence.csv) · [Idle memory](Results/Memory.csv)

## Decision

**Keep B32 in the package.** Exit2Split is the strongest follow-up if the aim is to reduce both TV's polymorphic penalty and its sensitivity to training while keeping a fixed AOT fallback. It retains substantial JIT wins, but polymorphism still costs time. Its JIT footprint also grows. The study does not establish unchanged resident memory. The package gained regression tests for replacing and throwing getters on either side of a 32-item boundary.

| Policy | 171 shapes | Polymorphic | Periodic | Four writers | Mismatched training | BDN | PGO repeats | AOT incl. caller B |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| B | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 5,730 |
| T4 | −11.86% | +6.60% | −19.24% | −1.90% | −1.46% | −17.49% | 12 | 6,550 |
| TV | −9.15% | +4.32% | −14.91% | −0.96% | −1.60% | −24.94% | 25 | 5,697 |
| Exit2 | −9.03% | +3.45% | −15.26% | −1.16% | −2.35% | −24.46% | 10 | 5,697 |
| Split | −9.73% | +4.10% | −15.56% | −1.93% | −2.87% | −16.53% | 91 | 5,697 |
| Exit2Split | −10.03% | +3.24% | −16.59% | −1.60% | −3.94% | −19.19% | 10 | 5,697 |

* **JIT.** With PGO on, Exit2Split reduced ordinary Defer time by 39.77%, deep inheritance by 43.24%, periodic inputs by 26.89% and four-writer time by 1.01%. With PGO off the reductions were 26.24%, 39.96%, 21.07% and 2.80%. Its polymorphic penalty was 3.58% with PGO on and 5.11% with PGO off. Direct reduced the overall polymorphic penalty to 1.33%, but deep inheritance lost its benefit. The seven-shape BDN suite favored TV. The main sweep measures more input distributions.
* **Mismatch.** [API results](Results/Api.csv) put Exit2Split at −5.41% on matched training and −10.18% with other training for the same ten inputs. Including all sixteen inputs reduced the advantage to 3.94%. Count on AsyncRestart still averaged +29.56%. [Individual cells](Results/Grid.csv) show substantial order effects. Server Discard with Defer3 training and Recover4 input measured +4.99% and +201.43% in the two orders. No single extreme should be treated as a stable prediction.
* **Comparisons and size.** [PGO totals](Results/Ranking.md) cover 1,024 item registrations per policy. TV recorded 2,245 recognized exact comparisons with 25 repeats, Exit2Split recorded 2,372 with 10 repeats. Avoiding some repeats can increase the total. The latest JIT tracker methods totaled 5,753–6,684 B for TV and 7,175–8,288 B for Exit2Split across two profiles and collectors. AOT eliminated the optimized path and reduced the full PE code section by 32 B relative to B. Its serial mean for Exit2Split was +0.50%. Small differences between the equivalent AOT paths can arise from layout and measurement noise.
* **Memory and safety.** The [54 behavior checks](Results/Checks.csv) cover each policy and execution environment, including finalization, partial progress, unsupported elements and reentrancy. The [108 unload cases](Results/Loader.csv) passed. JIT measurements preserved the 40 B tracker, 32 B entries owner and initial 32-slot cache. All 54 stable allocation medians were zero in [270 separate launches](Results/Samples.csv). Exit2Split's idle working-set median under Server PGO on was 524,288 B above B in this run. That process-level delta does not isolate retained bytes per tracker. These measurements cannot guarantee no additional residency.
* **Scope.** 11,322 timing summaries include 1,008 BenchmarkDotNet cases, plus 14,976 training/API cells and 576 traced batches. The [overlap analysis](Results/OverlapSummary.csv) gives −1.24% for Exit2Split when both sides have four-way overlap, using all 120 cells with at least eight paired rounds. All direct timings exclude debugger work. The unit test build and run took place during part of the later timing campaign with a separate CPU mask. Treat small differences conservatively.

## What was compared

[Generate.ps1](Variants/Generate.ps1) builds a small independent matrix from the [specialization study](../Specialization/README.md). Re-measure controls in this host. Changing the set of methods changes layout and tiering. Percentages from the earlier 46-policy run cannot predict this nine-policy run.

| ID | Dynamic code supported | Dynamic code unavailable, including Native AOT |
| --- | --- | --- |
| B | Original 32-item chunk passed into the generic core | Same |
| T4 | Ordinary Defer, then non-empty type slots, inline suffix after conflict three | Same |
| V1 | K1 cache policy | Fixed 32-item generic loop |
| TV | T4 | Fixed 32-item generic loop |
| Exit2 | TV, but stop after the second conflict, omitting the now dead replacement | Fixed 32-item generic loop |
| Split | TV with the remaining generic suffix in a separate non-inlined method | Fixed 32-item generic loop |
| Exit2Split | Earlier exit plus the separate suffix | Fixed 32-item generic loop |
| Fixed | Generic core with a constant 32 instead of a size parameter | Same |
| Direct | Ordinary Defer specializations, no custom type slots | Fixed 32-item generic loop |

A conflict occurs when a validated non-collectible type disagrees with the occupied slot for its own family. In ABThenPair, the second synchronous type conflicts once. Keeping the first slot allows the following stable sync/async pair to hit. On a stream of unrelated sync types the second conflict arrives on the third item. Exit2 starts generic validation one item earlier. It cannot avoid the work already done to detect polymorphism. A separate suffix gives the JIT an independent profile for its type tests and getter, at the cost of a call and another body. None of these policies examines future elements before invoking a getter.

[Measurements and limitations](../Specialization/README.md) apply here. Both GC modes ran with PGO off, PGO on and Native AOT. The paired sweep covers 171 shapes including 80 periodic shapes, four writers cover 20 shapes, and BenchmarkDotNet covers seven shapes and four APIs on both JIT settings and both collectors. The training grid includes ten individual profiles plus mixed training. Matched and Mismatch10 test the same ten actual shapes. Mismatch includes all sixteen. Negative changes mean lower elapsed time.

[Code](Results/Code.csv) sums the tracker and its nested methods. On AOT include the measurement caller and compare the PE code section as well. [Repeated](Results/Repeated.csv) and [Sites](Results/Sites.csv) identify extra recognized constant type comparisons per item in separate debugger processes. Slot comparisons and the internals of runtime helpers are outside the count. [Cache](Results/Cache.csv) and [Samples](Results/Samples.csv) use separate launches. The runtime dispatch table is distinct from the tracker's recycled handles.

## Reproduction

Use the same Windows x64 SDK, debugger and restored dependencies as the [original experiment](../Specialization/README.md#replay). Run from the repository root in PowerShell 7.2 or later with a fresh output directory.

```powershell
$shared = 'benchmarks/RaiiTracker/Specialization'
$lab = 'benchmarks/RaiiTracker/ExitPolicy'
& "$shared/Run.ps1" output/exit-replay -Lab $lab -Jobs 4 -Stages Build,Check,Solo,Trace,Memory,Cache,Grid,Timing,Report
& "$shared/Test-Report.ps1" -Lab $lab
```

The shared runner checks the candidate names against the policy manifest. The optional offline report test uses Node. No timing run uses breakpoints.
