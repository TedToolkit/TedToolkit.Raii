# Cost of leaving the two-type cache

[All candidates](Results/Ranking.md) · [Offline report](Results/Report.html) · [Paired comparisons](Results/Direct.csv) · [By depth and width](Results/Depth.csv) · [Shipping check](../TailCheck/README.md)

## Decision

The screen has 22 implementations. B is the [original B32](../Batch/RangeBaseline.cs.txt) and Duo is [7b42dc2](../ReleaseCheck/Variants/Duo.cs.txt). C is reserved by the common caller generator and excluded. We selected X3 and X8 for another run because both reduced the JIT size with PGO off below 4,400 B and improved the wide-input sweep. The [generator](Variants/Generate.ps1) only changes the benchmark copies.

The 24 wide inputs use six inheritance depths and 4, 8, 16 or 32 rotating synchronous types per 32-item chunk. In the four JIT environments Duo took 7.18% more time than B32. X3 cost 5.09% and X8 cost 6.02%. Against Duo directly X3 reduced the wide-input mean by 1.91% and X8 by 1.29%. X4 saved 2.12% but needed 4,696 B of PGO-off tracker code. B1 saved 1.95% overall on JIT while costing 0.50% on wide inputs.

### Effects of individual changes

| ID | Change |
|---|---|
| A1 | Use an unsigned limit check before indexing the remaining span |
| A2 | Process the validated current guard once and use foreach for the rest |
| A3 | Use a byref from MemoryMarshal.GetReference and a bounded Unsafe.Add |
| B1 | Exit after validation before checking collectibility when both slots and the replacement have been used |
| B2 | Let the suffix validate the handoff item before checking tracker state |
| B3 | Use one registration block with a prevalidated entry point and a validation back edge |
| C1 | Outline compaction and recalculation of the threshold |
| C2 | Outline first-time handle allocation |
| C3 | Inline reuse of an allocated primary handle and outline the general add path |
| C4 | Forbid inlining the entire append |
| D1 | Use a single loop and append site with a flag after handoff |
| D2 | Keep the separate suffix and share the cold path for compaction, growth and first use |

[Combinations](Policies.ps1) are X1 = A1+B2+B3, X2 = X1+C3, X3 = X1+D2, X4 = A2+B1+C3, X5 = A1+B1+C1+C2, X6 = A3+B2+B3+C3, X7 = D1+C3 and X8 = X2+C1. B2+B3 validates the current item and all subsequent items at the same point. A3 stays in the experiments. Its PGO-off tail saved just 8 B over A1, and its wide BenchmarkDotNet cases cost 10.54% more than Duo. D1 and C4 cut code further but cost 7.60% and 9.79% across JIT serial inputs.

## How to read the results

* [Direct.csv](Results/Direct.csv) recomputes medians against both references from the raw paired rounds. Negative means lower elapsed time. Select reference Duo, gc all and mode jit for a four-environment JIT summary. Mode all also includes both native collectors. [Depth.csv](Results/Depth.csv) retains both order effects and median nanosecond differences. Group means are geometric means of ratios.
* [BenchmarkDotNet](Results/Bdn.csv) measures four API routes on Plain, P16x1, P1x4, P16x4, P16x32, ABCCCC and Period3. Each measured iteration has 128 registrations with setup and disposal outside timing. Independent samples use a ratio of medians. The broader paired sweep recycles one owner at a time. Its warmer slots can favor different implementations. The two suites stay separate.
* The [sweep](Results/Timings.csv) includes 171 serial and 20 four-writer shapes in both collectors under JIT with PGO off/on and Native AOT. [Training](Results/Api.csv) varies pretraining independently. [Code](Results/Code.csv) measures isolated trackers including nested methods. [Memory](Results/Memory.csv) summarizes five launches per cell. [Observed tests](Results/Instructions.csv) cover eight representative batches per profile, not every wide input. The debugger follows AppendCold so the first slot also counts toward the 32 accepted items.
* These are short Windows x64 .NET 11.0.1 experiments. Timing and diagnostic processes ran on separate CPU masks during parts of screening. Shared machine load, candidate layout and PGO affect individual results. The replay below runs stages sequentially.

## Replay

Follow the [shared prerequisites](../Specialization/README.md#replay) with PowerShell 7.2+ and a new output directory for each command. Run from the repository root. Use `-ReportOnly` with an intact raw run to regenerate tables.

```powershell
$run = 'benchmarks/RaiiTracker/TailCost/Run.ps1'
& $run output/tail-screen-replay -Study Screen
& $run output/tail-gated-replay -Study Gated
& $run output/tail-shipping-replay -Study Shipping
```
