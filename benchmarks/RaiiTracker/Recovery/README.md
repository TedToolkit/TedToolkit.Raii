# Registration during cleanup and retry after a failing getter

[Source](../../../src/TedToolkit.Raii/RaiiTracker.cs) · [Tests](../../../tests/TedToolkit.Raii.Tests/Recovery/TrackerRecoveryTests.cs) · [Offline report](Results/Report.html) · [Paired comparisons](Results/Direct.csv) · [Lifecycle](Results/Lifecycle.csv)

This experiment uses the [frozen 3dcff69 tracker](../LifetimeCost/Native/Before.cs.txt) for Package. The [next study](../LifetimeCost/README.md) compares it with the current implementation.

## What changed

A custom guard can reimplement `IRaiiGuard.IsDisposed`. Its getter can call back into the same tracker while the monitor is held. A monitor permits that call. The previous tracker could append to a completed cleanup or accept a guard after an asynchronous cleanup had captured its last index.

The tracker now saves the count locally and closes registration under the monitor before running any child code. The unsigned limit check in the append path also catches the negative count. An unregistered live item does not advance the accepted prefix. Previously accepted items, self references and disposed items keep their existing semantics.

During compaction, nested registrations may append without starting another scan. The first pass clears targets but keeps every handle allocated. A reentrant disposal can still walk the full array. It resets the scan threshold, causing the outer scan to stop even if cleanup failed synchronously. A second pass moves handles only if there are holes and invokes no user code.

Cleanup tests identity against prior failures before reading the getter. The first error from a getter or release is recorded without another read in the catch block. Cleanup continues in LIFO order. Failed weak registrations are compacted in registration order and published before the guard base class reopens the tracker. Neither the public surface nor the set of fields changed from 4905315.

## Performance decision

Negative percentages mean lower elapsed time. **Prior** is the [pre-review tracker](Variants/PR21.cs.txt) at 4905315. **Package** is the shipping source in the final study. **Duo** is the 7b42dc2 tracker. **B** supplies the original B32 batch loop. The [development tracker](Variants/Development.cs.txt) at aa79737 has only single-item registration. All versions use the same guard implementations.

The final implementation keeps eager handle storage. Empty cleanup completes synchronously. An ordinary append checks the primary slot once. Only borrowing a different array needs another reuse check. Overflow and growth stay outside the inlined reuse path.

| Workload vs Prior | Workstation off | Workstation on | Server off | Server on | Workstation AOT | Server AOT | Combined |
|---|---:|---:|---:|---:|---:|---:|---:|
| 171 serial shapes | +0.96% | +1.35% | −1.09% | −0.06% | +0.02% | +0.25% | +0.24% |
| 4 to 32 rotating types | +4.69% | −1.35% | +3.15% | −2.58% | +0.82% | +1.57% | +1.02% |
| Plain Defer | −3.64% | −2.08% | 0.00% | −4.12% | −6.74% | −1.33% | −3.01% |
| Four writers | −4.93% | −4.76% | −4.71% | −6.52% | −5.82% | −4.47% | −5.21% |
| BenchmarkDotNet | −5.35% | −3.31% | +5.52% | −3.00% | — | — | −1.62% |

The [four-writer measurement](Results/Writers.csv) uses one tracker across 128 batches of 32 guards. Among the 75 cells with at least eight rounds where both policies showed simultaneous worker activity, [63 improved](Results/OverlapPrior.csv) and the geometric mean time fell 5.41%. Against Duo the complete writer sweep is still +0.26% and BenchmarkDotNet is +1.56%. PGO-off wide inputs and fresh Server registrations remain sensitive to code layout. See [PGO mismatch results](Results/Api.csv), [Workstation repeats](Results/Trials.csv) and [Server repeats](Results/ServerTrials.csv).

### Single-item Track repeated on one owner

[Measurements](Results/LifecycleSummary.csv) include construction of the tracker, registration of already created synchronous guards and explicit disposal. The comparison against development includes its managed weak-reference implementation. The older implementation leaves some reclamation to the runtime. The current design frees unpooled overflow handles synchronously.

| Guards | Total vs Prior | Disposal vs Prior | Total vs development | Disposal vs development |
|---:|---:|---:|---:|---:|
| 0 | −4.55% | −7.73% | +6.28% | +0.08% |
| 1 | −2.16% | −3.05% | −6.34% | +5.84% |
| 4 | −2.47% | −3.56% | −27.32% | −3.84% |
| 32 | −4.18% | −6.77% | −44.74% | −9.02% |
| 33 | −6.47% | −6.22% | −43.90% | −7.83% |
| 128 | −4.95% | −4.28% | −19.78% | +27.43% |
| 4,096 | −4.48% | −3.73% | +13.90% | +113.46% |

[Lazy publication](Lazy/Results/Direct.csv) saved [22.71% on empty lifetimes](Lazy/Results/LifecycleSummary.csv) but cost 11.41% on warm registration. [Moving the limit check into the cold helper](Cold/Results/Direct.csv) saved 0.25% on warm inputs and 4.02% with four writers. We selected the shorter shipping path for its four-writer and lifetime results. Eager and Split are additional controls for inlining and allocation. Each study compares with its own Prior. Small differences across runs are uncertain.

## Code and memory

* [Tracker code](Results/Code.csv) fell from 4,366 to 4,070 bytes with PGO off. With PGO on, the latest tracker bodies across the two training sets and two collectors ranged from 5,295 to 5,950 bytes, compared with 5,228 to 5,903. Native tracker methods fell from 3,573 to 3,559 bytes. Total native text grew 32 bytes and executable sizes were unchanged. Both versions recorded [2,762 recognized exact checks and zero repeats](Results/Ranking.md) in the PGO-on traces.
* [Layout checks](Results/Checks.csv) confirmed 40-byte tracker and 32-byte holder instances on x64 JIT. One primary array of up to 32 slots per thread remains the retention limit. [Stable registration medians](Results/Memory.csv) were zero allocated bytes. Across six configurations the median idle process working-set differences ranged from −180,224 to +708,608 bytes. This measures the whole process and cannot establish a hard RSS limit.
* [Native cache trials](Results/CacheTrials.csv) use nine independent launches per image and collector. Package reached 4,096 runtime dispatch entries on both collectors. Prior reached 8,192 on Workstation and 4,096 on Server. The dispatch table depends on image layout and is separate from tracker storage.

## Replay

Use the [shared prerequisites](../Specialization/README.md#replay) on Windows x64 with .NET 11.0.1 and PowerShell 7.2+. Run from the repository root in a fresh directory for each study. Use `-ReportOnly` to regenerate reports from intact run directories.

```powershell
$run = 'benchmarks/RaiiTracker/Recovery/Run.ps1'
& $run output/replay-lazy -Study Lazy
& $run output/replay-cold -Study Cold
& $run output/replay-shipping
```

[Lifetime.cs](Native/Lifetime.cs) rotates order for eight warmup rounds and 24 timed rounds. [Analysis](../TailCost/Analysis/Program.cs) uses median paired ratios within each cell. [Summarize.ps1](Summarize.ps1) takes geometric means across configurations. The [raw lifecycle samples](Results/LifecycleSamples.csv) include timers and calling-thread managed allocations. BenchmarkDotNet uses 128 fresh trackers per iteration and independent medians for four API forms in four JIT configurations. The serial sweep reuses warm slots. Native AOT uses published executables. These are separate measurements. The [production smoke test](../Validation/Smoke/RecoveryChecks.cs) exercises both fixes without reflection or generated tracker copies.
