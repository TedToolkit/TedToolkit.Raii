# RaiiTracker registration results

Measured on Windows x64 with 28 logical CPUs, Release, .NET 8.0.34, 9.0.23, 10.0.16 and 11.0.1. Workstation used one heap and Server requested four. Tiering and dynamic GC adaptation were disabled. All runs used fixed CPU affinity. [Commands and methodology](../README.md)

## What changed

The current tracker checks the primary array length before it considers overflow or resizing. It reuses a local reference for the handle read and update. The first registration can borrow an array, including one with unallocated slots after compaction. Only the slow path consults thread-local storage or resizes an array. Returning the primary array still clears active targets. The lock, weak handle types, compaction schedule, failure ordering and cache policy are unchanged from D3.

The optimization was selected for its consistent effect on registration with a warm primary array. A single registration still pays for the initial rental. Total time includes guard allocation, locking, finalizer suppression and disposal, so the percentage improvement in Track alone should not be applied to the full lifetime.

## Registration and the complete lifetime

The following rows use [Full.csv](Full.csv), which contains 1,360 comparisons from 60,768 raw measurements. Each configuration gets one vote, regardless of its throughput or sample count. The 16 configurations are the four frameworks, both GC modes and both tracker finalizer settings. Negative time changes favor Current. Percentages are the median of each configuration’s change against D3.

| Batch size | Track faster | Median Track change | Full cycle faster | Median full cycle change |
|---:|---:|---:|---:|---:|
| 1 | 7/16 | +0.15% | 7/16 | +0.55% |
| 8 | 16/16 | −3.29% | 8/16 | −0.07% |
| 16 | 16/16 | −3.40% | 9/16 | −0.10% |
| 31 | 15/16 | −3.85% | 10/16 | −0.17% |
| 32 | 16/16 | −3.50% | 10/16 | −0.43% |
| 33 | 14/16 | −2.54% | 11/16 | −0.29% |
| 64 | 16/16 | −2.61% | 12/16 | −0.41% |
| 4096 | 15/16 | −1.22% | 9/16 | −0.22% |

At 32 items, with tracker finalization enabled, these are the median nanoseconds per registration.

| Runtime | Workstation D3 | Current | Change | Server D3 | Current | Change |
|---|---:|---:|---:|---:|---:|---:|
| .NET 8 | 18.29 | 17.66 | −3.44% | 17.72 | 17.27 | −2.58% |
| .NET 9 | 18.25 | 17.38 | −4.78% | 18.77 | 18.16 | −3.25% |
| .NET 10 | 17.60 | 16.58 | −5.83% | 17.21 | 16.83 | −2.23% |
| .NET 11 | 23.56 | 22.83 | −3.08% | 21.10 | 20.67 | −2.03% |

The .NET 11 gap to C at 32 items remains. C used 19.74 ns on Workstation and 17.60 ns on Server in this run. At 33 items Current still takes advantage of D3 storage. Its full cycle was 16.86% faster than C on Workstation and 18.32% faster on Server.

## Why keep the monitor?

[Locks.csv](Locks.csv) and [LocksRepeat.csv](LocksRepeat.csv) compare D3 with a dedicated System.Threading.Lock and Current. The first run at 32 items with finalization enabled gave 19.68 → 16.65 ns on Workstation and 20.38 → 17.34 ns on Server for changing the lock alone. This accounts for most of the observed small-batch difference on .NET 11. That change would add a reference and a new lock object, increasing construction allocation by 48 B on x64. The production code keeps the stable, per-tracker storage object as the monitor. The diagnostic comparison is available for future budget decisions.

## Earlier decisions

| Evidence | Question | Interpretation |
|---|---|---|
| [References.csv](References.csv) | How much do separate weak wrappers and shared wrappers cost? | The table adds lookup and insertion work for unique children. Hybrid bypasses it only with tracker finalization disabled. These older strategies are historical controls. |
| [Caching.csv](Caching.csv) | Does changing the weak handle API remove repeated registration costs? | At 32 items, the two unpooled versions are close. Reusing empty weak handles in C avoids allocating and freeing one handle per registration. |
| [HandleCosts.csv](HandleCosts.csv) | How much of disposal is the handle release loop? | The untyped instrumented loop took 38.50 of 62.18 ns on Workstation and 30.87 of 54.09 ns on Server. These are ratios of medians from the instrumented unpooled implementation. They do not measure the cached path. |
| [Growth.csv](Growth.csv) and [repeat](GrowthRepeat.csv) | Why retain four slots on the first spill? | On x64, D3 saves 224 B per batch ending at 33–36 and spends an extra 56 B at 37 or more. The average allocation break-even is 20% of spills ending before 37, assuming one growth sequence per batch. |

## Memory and verification

The registration phase had identical median managed allocation in D3 and Current for every measured size and configuration. On x64, the tracker and its internal owner measured 40 B and 32 B. On x86 with .NET 10 and 11 they measured 24 B and 16 B. The per-thread cache still holds at most one primary array of 32 slots and no overflow array. These checks measure object footprint and retained slots. Working set depends on the workload and the runtime.

The main solution built with zero warnings and errors. All 105 tests passed in each of the eight runtime/GC environments. Layout checks compared public and protected APIs to C and D3. The finalization stress program passed 500/500 cases each for asynchronous LIFO cleanup, disabled finalization and weak orphans on each environment and .NET 11 Native AOT win-x64. Tracker ordering applies only to children reachable during cleanup.

The current tracker source SHA-256 at measurement was `429d83db1d16b6dc7b6368ee1ecb81b84af1ebde09d020368fdf66efaa57c23e` with the local checkout line endings. Compare variants within a single run. Absolute timings varied between runs, especially for four workers.

## Four independent workers

[Parallel.csv](Parallel.csv) contains 60 rounds per variant with about 65,536 registrations per round. The first full pass used about 16,384 per round. Across the 16 configurations the short pass at 32 items was 3.04% slower in the median. Here are the results from the larger samples. A win means lower elapsed time for Current.

| Size | Faster configurations | Median change vs D3 | Range | Median paired change | Wins across all pairs |
|---:|---:|---:|---:|---:|---:|
| 32 | 6/16 | +3.26% | -7.79% … +14.04% | +1.58% | 446/960 |
| 33 | 6/16 | +0.69% | -6.34% … +11.42% | -0.22% | 480/960 |
| 4096 | 8/16 | -0.01% | -14.26% … +18.66% | +1.07% | 479/960 |

The noisiest result on .NET 11 was the 4,096-item Workstation run with finalization enabled. The first medians were 269.88 ns for D3 and 685.76 ns for Current. In the longer run they were 429.22 and 441.07 ns. Current won 29 of 60 pairs. The extreme initial difference did not repeat. The .NET 11 Server rerun at the same size gave 81.11 and 78.96 ns, with Current winning 27 of 60 pairs. These measurements do not isolate runtime handle-table contention.
