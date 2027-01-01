# RaiiTracker synchronization experiments

Keep the production Monitor. Both candidates reduce registration time for small groups of built-in guards. Neither gives a general improvement for callers using custom guards or sharing a tracker. These implementations live only in the benchmark tree. The production package has no strategy switch or BenchmarkDotNet dependency.

[All scenarios, with GC breakdown](Results/Sync.md) · [BenchmarkDotNet](Results/Bdn.csv) · [Paired phases and stress cases](Results/Paired.csv) · [Paired lifetimes](Results/Factories.csv) · [Validation](Results/Checks.csv)

## What changed

[Generate.ps1](Generate.ps1) derives both test assemblies from the [production source](../../../src/TedToolkit.Raii/RaiiTracker.cs). [Registration.cs](Registration.cs) implements the registration protocol and disposal snapshot. The same weak handle storage, ownership, cache, release loop and rollback code run in both. An internal marker identifies the four sealed sync and async implementations behind `From` and `Defer`. This metadata is visible to reflection. An arbitrary implementation of `IRaiiGuard.IsDisposed` can throw, block or reenter, so it runs under the reentrant monitor.

- **Current** takes the monitor on the existing entries object.
- **CasC** uses compare-and-exchange and `SpinWait` to serialize built-in registrations, including allocation and growth. It releases the gate before taking the monitor for compaction. The older `C` in the array experiments names a different strategy.
- **D4** attempts a single CAS at the initial threshold. Only a previously allocated, non-first slot in the 32-slot primary array can finish on that path. A cold slot, overflow, compaction or custom guard goes through the monitor. An observed busy gate or monitor contention can keep the tracker on the monitor permanently. Merely growing beyond 32 precludes the fast path while the threshold stays above 32.

The existing compaction threshold encodes idle (`+N`), one CAS writer (`0`, with N on its stack), or monitor mode (`-N`). A nested monitor entry leaves the outer gate closed. Writers recheck state after acquisition and publish changes in a finally block. Disposal publishes the disposing state before waiting for an in-flight writer and taking its count snapshot. No gate spans an await. No extra lock object, per-thread state or handle pool is introduced.

## Results on this machine

Windows x64, .NET SDK 11.0.101, runtimes 8.0.34, 9.0.23, 10.0.16 and 11.0.1, Release, tiering off. Workstation uses one heap and Server uses four with dynamic adaptation disabled. Both tracker finalizer settings were measured. Each cell is the median of eight percentage changes in elapsed time versus Current, one for each runtime and finalizer setting. Negative values are faster. **Shared 4096** uses elapsed-time multiples instead of percentages.

| Workload | WS CasC | WS D4 | Server CasC | Server D4 |
|---|---:|---:|---:|---:|
| Paired Defer registration, 32 | -35.41% | -25.19% | -34.86% | -26.04% |
| Paired custom registration, 32 | +47.13% | +47.44% | +46.17% | +47.09% |
| Paired Defer lifetime, 32 | -6.73% | -4.57% | -5.94% | -3.68% |
| Paired From lifetime, 32 | -7.81% | -6.11% | -7.85% | -5.33% |
| Paired async TryTrack lifetime, 32 | -2.94% | -1.62% | -4.46% | -1.99% |
| Paired custom lifetime, 32 | +13.76% | +13.84% | +12.97% | +13.23% |
| Paired Defer registration, 4096 | -19.65% | +27.37% | -18.13% | +24.90% |
| BDN independent, 4096 | -9.56% | -1.44% | -0.89% | +6.02% |
| **BDN shared, 4096** | **21.05×** | **1.21×** | **21.32×** | **1.00×** |

CasC lost all 16 shared 4096 comparisons. The independent control has the same registration count and no comparable slowdown. Contending for the same CAS word across allocation and expansion, and waiting for descheduled writers, are plausible explanations. These timings do not isolate scheduler, cache coherence or runtime handle table costs. D4 limits the time spent spinning, but loses its advantage on larger trackers. Custom guards pay for the extra gate protocol on top of the existing monitor. Both candidates lost all 16 custom registration comparisons at size 32.

### How to read the measurements

- [BenchmarkDotNet 0.15.8](../../TedToolkit.Raii.Benchmarks/Program.cs) runs in a fresh process for each binary, GC and runtime. InProcessEmit preserves the exact DLL selected by the driver. Each case has four warm-ups and twelve measured batches. The monitoring job keeps outliers. SHA-256 and module IDs connect the runs to the tested binaries.
- [Lifetimes](../../TedToolkit.Raii.Benchmarks/Lifetimes.cs) includes construction, registration and release of 32,768 rooted children per batch, with a short final group for size 33. Async completion is synchronous. Primitive controls exercise Monitor, SpinLock, CAS and, on .NET 9+, Lock. The controls use identical code across variants and expose inter-process noise.
- [Workers](../../TedToolkit.Raii.Benchmarks/Workers.cs) registers 16,384 distinct children on four persistent threads. Each group has 32 or 4096 children. Shared splits each tracker across four workers. Independent assigns each tracker to one worker. The timing includes the two barriers and excludes setup, disposal and verification. Small groups may see little overlap. The process-wide Monitor contention counter includes harness activity and warm-ups in its summary and misses CAS retries. ThreadingDiagnoser was unavailable for this .NET 11 run.
- [Runner](../Runner/Program.cs) rotates all six orders in one process using separate load contexts. CPU affinity was set for these paired runs. Six warm-up rounds precede 24 measured rounds on .NET 11 or 12 on earlier versions, with six measured forced-GC rounds. `leafTrack` and `track` time pre-created Defer and custom guards respectively. `share4` registers the same children with four trackers sequentially. `parallel` uses independent trackers. The Factories suite cross-checks the four lifetime cases.
- The three CSVs contain 478 BDN, 2,032 paired and 384 factory comparisons. Read `CasCpct` and `D4pct` against Current. The older `vsCurrent` and `vsCasC` columns compare the last variant (D4) to each reference. Inspect medians, quartiles and allocations within a configuration. Some BDN batches fall below the recommended iteration length. Small differences and inconsistent signs across methods deserve caution. For example BDN measured -6.84% and -3.53% for the two Defer lifetimes at size 32 across both GCs, versus -6.16% and -4.57% paired.

## Correctness and space

All 24 x64 runs passed 105 tests each with no skips. [Additional checks](../SyncChecks/Program.cs) exercise reentry, exceptions, promotion, growth, retries and 320 writer/disposer races per configuration. Six additional x86 Workstation configurations on .NET 10 and 11 bring the race total to 9,600. [Finalizer stress](../Stress/Program.cs) passed 500/500 cases each for enabled LIFO, disabled cleanup and orphan collection in each x64 JIT run and each of three .NET 11 win-x64 Native AOT builds. The probe deliberately abandons guards, which can produce TAL004 during AOT publishing. These checks do not establish ordering for unrelated finalizers.

[Layout checks](../Layout/Program.cs) matched the public API and measured 40 B per tracker plus 32 B for its entries owner on x64, and 24 + 16 B on x86. The per-thread cache still holds at most one cleared 32-slot primary array with no overflow retained. The paired registration and BDN lifetime allocation medians were unchanged. No claim is made about identical process working sets. On .NET 11 x64 the JIT emitted 371, 455 and 442 bytes for `TryTrackCore` respectively. CasC and D4 also emitted 446/483 bytes for `TrackUnderMonitor` and 90/104 for `CloseGate`. Keeping Current avoids deploying the extra code and marker metadata.

## Reproduce

Run from the Raii root with PowerShell 7.2+, the repository SDK and installed target runtimes. Run one measurement at a time. Use a new directory under `output` for each build. Omit `-Pin` outside Windows or without access to CPUs 2, 4, 6 and 8. Add `-Offline` only with a populated package cache.

~~~powershell
# Ordinary BenchmarkDotNet CLI for the current production implementation
dotnet run --project benchmarks/TedToolkit.Raii.Benchmarks -c Release -f net11.0 -- --filter '*Lifetimes*' --memory

# Full build, validation, paired phases, factory lifetimes and BDN
./benchmarks/RaiiTracker/Sync/Run.ps1 -OutputDirectory output/sync-new -Pin

# Optional .NET 11 diagnostics after validation
./benchmarks/RaiiTracker/Sync/Disassemble.ps1 -OutputDirectory output/sync-new
# Run the next command in a developer shell with the Native AOT prerequisites
./benchmarks/RaiiTracker/Sync/RunNative.ps1 -OutputDirectory output/sync-new

# Regenerate the comparison from the saved run
dotnet run --project benchmarks/RaiiTracker/Reports -c Release -f net11.0 -- analyze output/sync-new net11.0,net10.0,net9.0,net8.0
~~~

[Run.ps1](Run.ps1) also accepts `-Framework net11.0` for a single runtime, or separate `-Stage Build`, `Validate`, `Pairs`, `Factories` and `Bdn` invocations using the same directory and framework selection. Use `-Stage Bdn -Resume` after interruption with unchanged sources. The [analyzer](../Reports/Sync.cs) checks samples, GC settings, DLL hashes, and available validation logs. In the evidence archive use `measurements` as the analysis directory. The archive includes the measured assemblies for hash verification, per-iteration CSV files, BDN reports, validation logs and disassembly.


To verify the archived four-runtime run against the checked-in reports, extract the ZIP and run the following from its root. [The replay command](../Reports/Sync.cs) rebuilds both paired summaries and the BDN analysis in a temporary directory, without executing the archived binaries.

~~~powershell
dotnet run --project benchmarks/RaiiTracker/Reports -c Release -f net11.0 -- replay measurements benchmarks/RaiiTracker/Sync/Results
~~~
