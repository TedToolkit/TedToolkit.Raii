# Batch registration

[Full comparison by GC](Results/Batch.md) · [Per-runtime medians, quartiles and bytes](Results/Batch.csv) · [Race checks](Results/Checks.csv) · [Production code](../../../src/TedToolkit.Raii/RaiiTracker.cs) · [Regression tests](../../../tests/TedToolkit.Raii.Tests/TrackRangeTests.cs)

## Decision

Ship **B32** with the existing single-item API. Keep **C** as a tested prototype. A caller holding a mixed array can pass it directly to B. C removes two per-element type tests and accepts only conversions from the supported guard classes, but it requires a new public element type and callers holding an existing array must prepare a different buffer. In the prebuilt-input tests, C32 was usually faster at size 32. This test does not charge C for converting an existing application buffer.

~~~csharp
tracker.TrackRange(first, second, asyncGuard);
if (!tracker.TryTrackRange(existingGuards, out int processedCount))
{
    // The first unaccepted guard has index processedCount.
}
~~~

Use either call for a given group. C# 13 supports the expanded argument form. For slices of a covariant array, view the array as `ReadOnlySpan<IRaiiGuard>` and use `Slice`. Calling `AsSpan` on an interface array backed by a derived array can throw when creating the writable span, before registration.

## Why this implementation

- [Before](Before.cs) freezes the pre-change tracker. [Prepare.ps1](Prepare.ps1) renames it and opens the chunk parameter on the current source only in the benchmark executable. `Single` is the revised single-item implementation. Both use the same guard classes. This lets us check whether sharing the locked helper regresses existing callers. [Disassemble.ps1](Disassemble.ps1) observed matching .NET 11 x64 single-registration instructions after normalizing the type name and runtime addresses. Both bodies were 371 bytes. B and C range cores were 655 and 540 bytes respectively.
- One existing monitor acquisition per nonempty chunk replaces one per item. B32 needs one acquisition at 32 and 128 at 4096, absent reentry. This bounds work between opportunities for other writers to enter. It provides no fairness or time guarantee. At size 32 BAll, B32, B64 and B128 take the same path. Their timing spread helps estimate noise. Larger chunks won some larger cases. No single size won across all loads.
- The current tracker only accepts the two guard hierarchies. `IRaiiGuard` alone promises no disposal method. B validates the input on each visit. [C](Entry.cs) uses a readonly, single-reference wrapper and checks its default value. The prototype uses `TrackEntries` and `TryTrackEntries` to avoid overload ambiguity with B.
- Both call the same locked insertion logic as `Track`. Disposal can publish its state while a writer holds the monitor. Each element therefore checks state before accepting it. The completed prefix survives invalid inputs, callback failures and disposal races. Self and disposed inputs count as processed. Empty input succeeds. A range is not transactional. A reentrant getter or another writer at a chunk boundary can affect the actual registration order.
- Existing compaction and growth rules use the accepted live contents. Pre-sizing by input length could grow storage for skipped elements. No new instance or static fields, caches, lock owners or pools are needed. The caller owns input storage and must retain strong references for deterministic cleanup.

## Evidence

Windows x64, Release, .NET 8.0.34, 9.0.23, 10.0.16 and 11.0.1, tiering disabled, Workstation one heap, Server four heaps with dynamic adaptation disabled. Negative numbers indicate lower elapsed time. Each configuration contributes one percentage change relative to its own Before median. The detailed CSV also uses Single as a second reference and includes median paired changes where applicable.

| Scenario | Workstation B32 | Workstation C32 | Server B32 | Server C32 |
|---|---:|---:|---:|---:|
| Sync registration, 32 | -46.54% | -57.04% | -48.01% | -51.65% |
| Mixed registration, 32 | -46.25% | -56.71% | -41.00% | -52.56% |
| Custom registration, 32 | -44.42% | -53.17% | -49.80% | -57.22% |
| Sync registration, 4096 | -28.10% | -27.66% | -29.79% | -27.13% |
| Pinned lifetime, 32 | -9.98% | -17.64% | -7.15% | -12.00% |
| Pinned shared, 4096 | +9.56% | -26.83% | -43.65% | -41.61% |

Both B32 and C32 won all 16 sync registration comparisons at size 32. Use `Track` for one item. B32 cost 12.14% more for a single prebuilt item. Four direct arguments including params construction gave +4.45% for B32 and -0.08% for C32 across GCs. Four items in a prebuilt buffer gave -24.62% and -27.37%. The direct control uses four explicit calls. The prebuilt control loops over a span.

### Interpreting the suites

- [Pairs](Experiments.cs) times registration of pre-created rooted children with both tracker finalizer settings. Three warm-up rounds precede twelve rotating rounds. Each timed group is followed by untimed cleanup to warm the thread cache. Sync, Async, Mixed and Custom separate guard types. Churn pre-disposes three quarters of the inputs. Params measures four direct arguments. Short groups include timer and dispatch overhead.
- [BenchmarkDotNet 0.15.8](Program.cs) uses an isolated process per runtime and GC mode, InProcessEmit, four warm-ups, twelve monitored iterations, no forced GC or outlier deletion, and MemoryDiagnoser. [Cycles and Contention](Benchmarks.cs) use 16,384 registrations per sample with the tracker finalizer enabled. Lifetime includes guard creation and release with reusable input buffers. Workers use four threads with different children. Shared splits each tracker across four workers. At size 32 each worker submits only eight items, so chunk sizes cannot differ in actual locking. Independent uses separate trackers. Setup and release are outside the timed barriers. Each cleanup checks all children.
- [Pinned](Repeat.cs) uses the same workloads with one persistent worker group across all policies, CPUs 2/4/6/8 and coordinator CPU 0. Three warm-up rounds and twelve position-balanced rounds. This is a separate build with affinity support. It cross-checks scheduling noise. The BDN independent 4096 Workstation control changed by +101.29% even for Single. Pinned changed by -30.26%. Treat this case as inconclusive. The BDN 32-item lifetime changes were -1.68% and -9.39% across GCs. Pinned measured -8.46% and -14.50%. Many short iterations and four-runtime aggregates cannot support a universal optimum.
- All 480 paired and 64 BDN groups had equal median allocated bytes across policies. In four pinned .NET 11 shared groups, process-wide counters varied by less than 0.03 B per registration. Managed allocation, retained handle capacity and process working set are distinct metrics. New methods add JIT code. Caller-owned wrapper arrays can also cost memory.
- [Check](Check.cs) covers both finalizer settings and all ten policies. It checks the default wrapper, partial acceptance, exception recovery, self tracking, reentry, duplicate failures, retry and per-writer LIFO. 5,120 races and 1,920 forced mid-registration disposal cases passed. Release-to-join timings include OS thread scheduling and joins. They verify the fence and cannot rank chunk latency.
- [Validate.ps1](Validate.ps1) tests production DLLs with SHA-256 checks. Eight x64 runs passed 116 tests each. Each finalizer stress case passed 500/500 per run. Layout checks measured tracker plus owner as 40 + 32 B on x64 and 24 + 16 B on x86 (.NET 10 and 11 Workstation). A cleared primary buffer of at most 32 handles remains available per thread. The overflow is detached.

## Reproduce

Run with PowerShell 7.2+, the repository SDK and runtimes from the repository root, one suite at a time. Pick a fresh directory under `output`. Add `-Offline` to the build driver when packages are cached. The solution builds the reporting tool. A full report requires all four runtimes.

~~~powershell
dotnet build TedToolkit.Raii.slnx -c Release -m:1
$run = 'output/batch-new'
$lab = 'benchmarks/RaiiTracker/Batch'
& "$lab/Run.ps1" -OutputDirectory $run
& "$lab/Validate.ps1" -OutputDirectory $run
& "$lab/Disassemble.ps1" -OutputDirectory $run

# Optional cross-check on Windows with access to logical CPUs 0,2,4,6,8
& "$lab/Run.ps1" -Stage Build -OutputDirectory "$run/pinned"
& "$lab/Run.ps1" -Stage Repeat -OutputDirectory "$run/pinned"

dotnet benchmarks/RaiiTracker/Reports/bin/Release/net11.0/Reports.dll batch $run
~~~

[Run.ps1](Run.ps1) supports individual Build, Check, Pairs and Bdn stages with the same directory. Use `-Framework net11.0` for a reduced run. [The C# report tool](../Reports/Batch.cs) verifies scenario sets, policies, rounds, configuration, module IDs within the main run, and check logs. It reads the optional pinned run separately. To replay from the archive, use `measurements` as the run directory and run just the report command after building Reports.

[Pack.ps1](Pack.ps1) collects sources, raw observations, validation logs, BDN reports and disassembly. Pass the original synchronization run as `-SyncRun` to include its raw data under `legacy`. For that archive the migration check is `dotnet benchmarks/RaiiTracker/Reports/bin/Release/net11.0/Reports.dll replay legacy benchmarks/RaiiTracker/Sync/Results`. Replay reads the historical libraries only to check hashes.
