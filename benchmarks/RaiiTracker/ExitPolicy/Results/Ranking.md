# Batch registration results

Times are relative to production B32. Negative values mean less time. Columns through All 171 summarize six runtime configurations. Four deep and Four all use the four-writer suite. BDN covers four JIT environments.

| ID | Plain | Deep | Poly | ABThenPair | Periodic | Changes | All 171 | Four deep | Four all | BDN |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| T4 | -33.55% | -35.45% | +6.60% | -32.62% | -19.24% | -7.69% | -11.86% | -14.34% | -1.90% | -17.49% |
| Exit2Split | -23.82% | -30.11% | +3.24% | -27.58% | -16.59% | -4.59% | -10.03% | -9.56% | -1.60% | -19.19% |
| Split | -22.34% | -29.73% | +4.10% | -26.62% | -15.56% | -6.23% | -9.73% | -8.67% | -1.93% | -16.53% |
| TV | -21.74% | -28.62% | +4.32% | -25.57% | -14.91% | -5.71% | -9.15% | -8.05% | -0.96% | -24.94% |
| Exit2 | -21.98% | -28.53% | +3.45% | -24.96% | -15.26% | -3.69% | -9.03% | -8.85% | -1.16% | -24.46% |
| V1 | -23.22% | -27.20% | +3.85% | -25.14% | -14.35% | -5.46% | -8.85% | -8.66% | -1.12% | -21.88% |
| Direct | -25.01% | +0.17% | +1.33% | -0.87% | -4.98% | -0.85% | -2.53% | -0.53% | -0.13% | -14.84% |
| Fixed | -0.25% | -0.86% | +0.12% | -0.67% | -1.13% | -0.83% | -0.75% | -1.90% | -0.79% | -1.79% |
| B | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% |

## PGO-on training mismatch and code costs

The four API columns use all sixteen actual inputs across both GC modes, excluding mixed and identical training. Exact and repeated comparisons are observed counts of recognized constant type tests for TrackRange on Period3 in the independent Workstation PGO-on diagnostic. Native bytes include all tracker methods, then tracker plus the measurement caller. See [measurement details](../README.md) for scope.

| ID | Track | Discard | Count | Partial | Four APIs | Exact | Repeats | AOT tracker B | AOT with caller B |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Exit2Split | -5.51% | -5.44% | -5.42% | +0.75% | -3.94% | 69 | 0 | 3472 | 5697 |
| Split | -4.31% | -3.99% | -4.04% | +0.96% | -2.87% | 70 | 26 | 3472 | 5697 |
| Exit2 | -2.96% | -3.47% | -3.40% | +0.50% | -2.35% | 69 | 0 | 3472 | 5697 |
| TV | -2.26% | -2.50% | -2.41% | +0.83% | -1.60% | 70 | 0 | 3472 | 5697 |
| Direct | -1.57% | -2.74% | -2.38% | +0.54% | -1.55% | 128 | 0 | 3485 | 5710 |
| T4 | -1.85% | -2.48% | -2.29% | +0.81% | -1.46% | 70 | 0 | 4325 | 6550 |
| V1 | -1.58% | -2.13% | -2.18% | +0.63% | -1.32% | 70 | 0 | 3472 | 5697 |
| B | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 64 | 0 | 3487 | 5730 |
| Fixed | +2.75% | +2.47% | +2.51% | +0.84% | +2.14% | 64 | 0 | 3473 | 5698 |

## Periodic families and robustness

Each periodic family contains 20 cases per runtime configuration. Wins count configurations with a lower geometric mean across all 171 inputs. Flips count sign changes between the two orders out of 1,026 paired cells. Peak identifies the single slowest relative input across configurations. Small changes near zero can easily reverse sign.

| ID | Sync | Async | Mixed | Defer | Stress | Wins | Flips | Peak | Increase |
|---|---:|---:|---:|---:|---:|---:|---:|---|---:|
| T4 | -5.60% | -10.11% | -28.49% | -29.89% | -5.93% | 6 | 50 | workstation on Cross4 | +40.49% |
| Exit2Split | -6.39% | -8.78% | -25.44% | -23.99% | -5.76% | 5 | 121 | workstation off From | +41.51% |
| Split | -5.80% | -8.09% | -24.22% | -22.51% | -5.04% | 5 | 152 | workstation on Cross4 | +40.59% |
| Exit2 | -5.79% | -7.53% | -24.06% | -22.05% | -4.74% | 4 | 127 | server on Cross3 | +41.41% |
| TV | -5.12% | -6.78% | -24.03% | -21.98% | -4.46% | 4 | 139 | workstation on Cross4 | +40.49% |
| V1 | -3.88% | -6.87% | -21.55% | -23.37% | -4.01% | 4 | 115 | workstation off State | +49.37% |
| Direct | +1.19% | +0.37% | +0.85% | -20.40% | -2.69% | 5 | 190 | workstation off From | +18.20% |
| Fixed | -0.74% | -0.40% | -0.95% | -2.44% | -0.75% | 6 | 272 | workstation off From | +16.25% |
| B | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0 | 0 | workstation off Plain | 0.00% |

## Observed PGO-on tests and JIT method bytes

Totals over two collectors, two diagnostic training profiles and eight batches of 32 items each. A repeat is an extra recognized comparison against the same target in one item. JIT sizes are the minimum and maximum total latest tracker bytes across those four diagnostic processes.

| ID | Exact | Repeats | Items with repeats | Class calls | Interface calls | Min JIT B | Max JIT B |
|---|---:|---:|---:|---:|---:|---:|---:|
| B | 2232 | 0 | 0 | 1282 | 907 | 6719 | 7438 |
| Direct | 3564 | 132 | 132 | 966 | 702 | 4574 | 5335 |
| Exit2 | 2126 | 10 | 10 | 546 | 438 | 5474 | 6677 |
| Exit2Split | 2372 | 10 | 10 | 546 | 438 | 7175 | 8288 |
| Fixed | 2232 | 0 | 0 | 1282 | 1024 | 6684 | 7395 |
| Split | 2384 | 91 | 91 | 544 | 436 | 7188 | 8303 |
| T4 | 2226 | 12 | 12 | 544 | 436 | 5788 | 6616 |
| TV | 2245 | 25 | 25 | 539 | 431 | 5753 | 6684 |
| V1 | 2226 | 12 | 12 | 544 | 752 | 7190 | 8155 |
