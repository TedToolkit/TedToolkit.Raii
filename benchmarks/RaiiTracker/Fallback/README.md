# Fallback strategies for batch registration

[Open the self-contained heatmap](Results/Fallback.html) · [Comparison tables](Results/Fallback.md) · [Per-pattern medians](Results/Cases.csv) · [All environments](Results/Fallback.csv) · [Wins and ranges](Results/Summary.csv)

## Using the library

Application code needs no strategy selection. Pass ordinary guards directly in C# 13 or later. Keep the outer references alive so the weak tracker can dispose them in reverse order. The following example prints `3,2,1` with the same public code on JIT and Native AOT.

```csharp
using TedToolkit.Raii;

List<int> trace = [];
using var a = RaiiGuard.Defer(() => trace.Add(1));
using var b = RaiiGuard.Defer(trace, static log => log.Add(2));
await using var c = AsyncRaiiGuard.Defer(() =>
{
    trace.Add(3);
    return ValueTask.CompletedTask;
});
await using (var tracker = new RaiiTracker())
{
    tracker.TrackRange(a, b, c);
}
Console.WriteLine(string.Join(",", trace));
```

For an existing array, replace the call with `tracker.TrackRange(items)` or use `tracker.TryTrackRange(items.AsSpan(), out int processed)` when disposal may interrupt registration. The accepted prefix includes self and already-disposed guards. An invalid element throws at its position. Do not retry the accepted prefix blindly. The [public guide](../../../README.md) covers ownership and finalization.

## Decision for this run

Keep B32 in the library. F1 merits further work for mixed and ordinary batches, but still makes the all-miss JIT case slower. The more aggressive fallback loops can also extend temporary object lifetimes. The experiments introduce no production option, per-instance field or persistent policy cache. The production assembly hashes matched the pre-experiment snapshots for all four targets.

| 32-item input | E5 JIT | F1 JIT | F1 Native AOT | F42 JIT | F42 Native AOT |
|---|---:|---:|---:|---:|---:|
| All misses | +18.04% | +7.79% | +0.70% | +7.39% | +3.98% |
| Half hits | +0.40% | -5.42% | -11.60% | -2.96% | -9.61% |
| All hits | -20.43% | -20.91% | -28.26% | -19.82% | -31.91% |

These changes measure registration time per guard relative to B32. Negative means faster. The JIT all-miss F1 costs were +5.45% for explicit state, +8.70% for From and +8.89% for derived guards. At 50% hits F1 reduced the median in all four GC and PGO groupings. This does not establish a universal break-even rate. In the .NET 11 BenchmarkDotNet lifecycle run the F1 all-hit change was only -4.42%, and a half-hit batch with From items last measured +2.29%.

Order matters even at 31 hits out of 32. Moving the sole miss from the first slot to the last changed F2 from +5.18% to -17.50% on JIT. The early miss disables all remaining probes. F1 measured -22.23% and -20.49% respectively. F42 kept probing after the isolated miss and measured -22.51% and -21.15%. Shorter F5 windows recover some later hits but all three windows cost more than B32 at 50% on JIT. The [route counts](Results/Routes.csv) make this observable without relying on timing.

### Correctness and memory

- The [test matrix](Results/Evidence.csv) covers 16 JIT configurations, with 116 production tests and 1,044 variant tests per configuration. All 24 x64 configurations including eight published Native AOT binaries ran the race and boundary checks. Extra x86 checks ran on .NET 10 and 11. The test logs in the archive include the layout readings. JIT tracker and owner sizes stayed at 40 and 32 bytes on x64 and 24 and 16 bytes on x86. The retained array capacity stayed at 32 with no retained overflow. Warm registration through 32 items reported zero managed bytes in the measured interval. Creation, disposal and native handle costs are outside that allocation claim.
- The [first-slot probe](Results/Witness.csv) and [transition probe](Transitions/Program.cs) remove the previous slot's last external reference inside the next interface getter and force collection. This deliberately mutates input during registration. On Workstation JIT across four runtimes and both PGO settings, B32, E5 and F1 observed zero survivors at all ten tested positions. F2, F3 and all F5 variants observed 40 of 40 survivors at position 1. F41 and F43 observed 40 of 40 at position 2 and F42 at position 4. All of those fallback variants also observed 40 of 40 at position 32. See [results by position](Results/Transitions.csv). Temporary reachability can differ even when all normal regression tests pass. This diagnostic does not establish a permanent leak or guarantee collection timing on other runtimes.
- The [disassembly summary](Results/Jit.csv) shows 655 bytes for the B32 core and 1,212 for F1 on .NET 11 with PGO off. With PGO enabled the readings were 1,059 and 1,718 bytes. Larger native code can cost memory even with identical object layouts. These measurements cannot guarantee unchanged process working set for a replacement.

## Implementations

[Generate.ps1](Variants/Generate.ps1) starts from the same tracker source and ordinary callback recognizers as the [earlier E study](../Validation/README.md). It emits a separate class per policy. The timed loops have no runtime policy selection. Each tracker still locks its storage once per 32 items, validates elements in order, checks the active state before observing disposal and retains only weak handles. The current item is read once. A triggering miss is processed and counted before changing paths. No input is pre-scanned under or outside the lock.

| ID | Probe rule within one 32-item lock chunk |
|---|---|
| B | Production B32 interface validation |
| C | Typed control. Existing-array registration receives prebuilt entries, so conversion cost is excluded there |
| E5 | Check both known ordinary callback types as applicable and merge their state handling with the generic path |
| F1 | Split the two exact matches from generic validation and call the common append helper on live hits |
| F2 | Stop probing after the first miss |
| F3 | Stop probing only if the first item misses. After an initial hit, keep trying through the chunk |
| F41 | Stop after two consecutive misses |
| F42 | Stop after four consecutive misses |
| F43 | Stop after two misses in total |
| F54, F58, F516 | Restart F2 every 4, 8 or 16 items inside the same lock. A 32-item window equals F2 |

A hit means an exact match to the sealed callback wrapper for `Action` or `Func<ValueTask>`. A captured delegate can hit and a static callback with explicit integer state misses. The measured State case uses `Defer<int>`. The From case wraps a resource implementing both disposal interfaces. The Custom case uses two user-style derived types. Each family alternates sync and async, starting with sync. Early rejection does not read the rejected guard's state. Unknown subclasses continue to use interface dispatch, including reimplemented getters.

## How to read the data

[Patterns.cs](Patterns.cs) defines 143 cases per registration run. [Masks.csv](Results/Masks.csv) preserves the exact bit sequences. One is an eligible ordinary callback. Zero is a valid guard that misses the fast path. [Routes.csv](Results/Routes.csv) independently models probe counts and effective hits from those bits. These counts describe algorithm behavior, not hardware branch counters.

- The main matrix uses 32-item interface arrays. It contains one all-hit case, three all-miss cases, five intermediate rates × seven orders × three miss families, and the first/last singleton miss for each family. A second all-hit case at the end checks drift and stays out of the main aggregate.
- Front groups the hits first. Back groups them last. Even spaces hits from a leading miss. Reverse mirrors Even, giving a miss every fourth or eighth position at 75% or 87.5%. At 50% switching phase also swaps which sync/async type hits. The Random category collapses three fixed shuffles to one median per runtime, GC, PGO, family and hit count before aggregating across orders. The same masks are used in every process.
- The extra controls use actual expanded mixed arguments at lengths 1, 2, 3, 4, 8, 16 and 32. All-hit and all-miss paths cover each length. Intermediate mixed calls start at two arguments. Additional controls cover sync-only and async-only calls and 31, 33, 64, 128 and 4096 element arrays. [Calls.ps1](Calls.ps1) reuses the previous no-inline call generator.
- [Study.cs](Study.cs) measures registration, including a common delegate and wrapper. New guards are created for every call. Setup, disposal and verification lie outside the registration interval. The `cycleNs` diagnostic includes those costs plus clocks and checks. Each case has three warmups and twelve rounds. Policy order rotates through every starting position. Each round uses max(1, floor(768 / N)) calls per policy. The measurement thread is pinned to logical processor 4 on this machine. These are single-writer performance tests.
- On each .NET 8–11 JIT runtime, Workstation and Server are crossed with tiered PGO on and off. Tiering stays enabled and the call counting delay is zero. Dynamic heap adaptation is disabled. Each configuration has a fresh process. The main training workload is 50% State with a fixed shuffle. Five 1,536-call passes and interleaved waits allow tier promotion. Separate .NET 11 runs use all hits or all custom misses with both PGO settings. Each direct call stub receives additional warmup. A first pilot showed unusually slow initial samples and was excluded before the longer warmup protocol.
- [BenchmarkDotNet](Bdn.cs) 0.15.8 runs six representative 32-item end-to-end cases on .NET 11 with both GCs and PGO settings. InProcessEmit runs in an explicitly configured process with MemoryDiagnoser, five warmup and twelve monitoring iterations of 32,768 guards per policy. Creation, registration and disposal are included. Async callbacks complete immediately. BDN keeps outliers and reports short iterations. Small differences and order effects require caution. For C, lifecycle setup also populates typed entries.
- The [reporter](../Reports/Fallback.cs) takes the median ns per guard per configuration. Percentages compare these medians with the matching B32 in each configuration before aggregation. The CSV also gives quartiles, managed bytes per guard, changes against E5 and C, paired-round changes, and PGO-on versus the same policy with PGO off. Wins count negative deltas, not significance. Each placement category gets equal weight within a rate. Different rates have different case counts. Do not average the rates to predict an application without its input distribution.
- [Checks.cs](../Validation/Checks.cs) covers weak collection, duplicates, retry, reimplemented interface getters, mutation, overflow and four-writer races under both finalizer settings. [Boundaries.cs](Boundaries.cs) adds null and unsupported items at 19 positions, each with four miss intervals. It checks the prefix, getter count, LIFO and untouched suffix. The [regression project](Regression/Regression.csproj) changes only namespaces and tracker identifiers in the existing test sources. Lifetime analyzer exclusions are scoped to negative tests and timing harnesses. Production code and AOT analysis stay enabled.
- [Witness.cs](Witness.cs) observes an unusual reentrant array mutation, outside the normal stable-input contract. It is a lifetime diagnostic. [Audit.ps1](Audit.ps1) summarizes independent Workstation JIT disassembly runs. Static call sites and core bytes do not measure dynamic branch execution, the full native binary or process working set.

## Reproduction

Run from the Raii repository root on Windows x64 with PowerShell 7.2+, the repository SDK, .NET 8 through 11, MSVC x64 tools and the Windows SDK. Use a fresh output directory. The optional `-Offline` build and publish switches require a populated package cache. Run timing jobs serially.

```powershell
$lab = 'benchmarks/RaiiTracker/Fallback'
$shared = 'benchmarks/RaiiTracker/Validation'
$run = 'output/fallback-new'
dotnet build TedToolkit.Raii.slnx -c Release -m:1
& "$shared/Verify.ps1" $run -Snapshot
& "$lab/Run.ps1" $run -Stage Build
& "$lab/Run.ps1" $run -Stage Pairs
foreach ($training in 'hit','miss') {
    & "$lab/Run.ps1" $run -Stage Pairs -Framework net11.0 -Train $training
}
& "$lab/Run.ps1" $run -Stage Bdn -Framework net11.0
foreach ($server in $false,$true) {
    & "$shared/Publish.ps1" $run -Lab -ProjectRoot (Resolve-Path $lab).Path -Server:$server
}
dotnet build TedToolkit.Raii.slnx -c Release -m:1
& "$shared/Verify.ps1" $run -Fallback
foreach ($stage in 'Check','Tests','Regression') {
    & "$lab/Run.ps1" $run -Stage $stage
}
& "$lab/Run.ps1" $run -Stage Witness -GCMode workstation
& "$lab/Run.ps1" $run -Stage Disasm -GCMode workstation -Framework net11.0,net8.0
& "$lab/Transitions/Run.ps1" $run
& "$lab/Audit.ps1" $run
dotnet benchmarks/RaiiTracker/Reports/bin/Release/net11.0/Reports.dll fallback $run
& "$lab/Pack.ps1" $run
```

For a registration-only JIT report run `fallback-jit` after all 24 JIT registration processes finish. The full `fallback` report also validates native and regression evidence. To replay an archive, build the Reports project and pass the extracted `measurements` folder to `fallback` and [Audit.ps1](Audit.ps1). [Pack.ps1](Pack.ps1) includes generated source, the measured managed assemblies, native hashes, raw samples, timing settings, BDN exports and test logs.
