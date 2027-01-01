# Batch registration results

Times are relative to the original B32. Negative values mean less time. Columns through All 171 summarize six runtime configurations. Four deep and Four all use the four-writer suite. BDN covers four JIT environments.

| ID | Plain | Deep | Poly | ABThenPair | Periodic | Changes | All 171 | Four deep | Four all | BDN |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Prior | -24.59% | -27.36% | -2.15% | -24.08% | -24.65% | -14.18% | -17.59% | -2.58% | +0.32% | -2.23% |
| Package | -26.92% | -27.39% | -1.44% | -25.01% | -24.49% | -14.36% | -17.42% | -7.02% | -5.13% | -3.82% |
| Duo | -21.94% | -26.79% | -0.22% | -24.19% | -23.68% | -13.63% | -16.45% | -7.60% | -4.92% | -5.29% |
| Eager | -22.11% | -26.23% | +1.85% | -22.80% | -22.30% | -12.70% | -15.18% | -9.15% | -7.68% | -7.89% |
| Split | -14.74% | -19.81% | +9.68% | -17.42% | -16.17% | -7.05% | -8.68% | -11.66% | -7.74% | -2.78% |
| B | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% |

## PGO-on training mismatch and code costs

The four API columns use all sixteen actual inputs across both GC modes, excluding mixed and identical training. Exact and repeated comparisons are observed counts of recognized constant type tests for TrackRange on Period3 in the independent Workstation PGO-on diagnostic. Native bytes include all tracker methods, then tracker plus the measurement caller. See [measurement details](../README.md) for scope.

| ID | Track | Discard | Count | Partial | Four APIs | Exact | Repeats | AOT tracker B | AOT with caller B |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Package | -16.64% | -16.23% | -15.86% | -2.36% | -12.97% | 96 | 0 | 3559 | 5784 |
| Eager | -16.40% | -16.13% | -15.79% | -2.16% | -12.82% | 96 | 0 | 3542 | 5767 |
| Prior | -16.43% | -16.27% | -15.75% | -0.39% | -12.46% | 96 | 0 | 3573 | 5798 |
| Duo | -15.87% | -15.89% | -15.85% | -1.22% | -12.42% | 96 | 0 | 3487 | 5712 |
| Split | -9.80% | -9.50% | -9.11% | +0.41% | -7.09% | 96 | 0 | 3702 | 5870 |
| B | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 64 | 0 | 3487 | 5730 |

## Periodic families and robustness

Each periodic family contains 20 cases per runtime configuration. Wins count configurations with a lower geometric mean across all 171 inputs. Flips count sign changes between the two orders out of 1,026 paired cells. Peak identifies the single slowest relative input across configurations. Small changes near zero can easily reverse sign.

| ID | Sync | Async | Mixed | Defer | Stress | Wins | Flips | Peak | Increase |
|---|---:|---:|---:|---:|---:|---:|---:|---|---:|
| Prior | -19.00% | -31.89% | -22.72% | -24.39% | -12.44% | 6 | 110 | server on Cross3 | +42.08% |
| Package | -18.84% | -31.56% | -21.94% | -25.04% | -12.25% | 6 | 93 | workstation on Cross3 | +41.45% |
| Duo | -18.36% | -31.39% | -22.34% | -22.02% | -11.33% | 5 | 85 | workstation on Cross4 | +40.66% |
| Eager | -16.48% | -29.66% | -20.48% | -21.96% | -10.62% | 4 | 110 | server on Cross3 | +40.49% |
| Split | -9.54% | -25.12% | -15.14% | -14.10% | -3.62% | 4 | 13 | server on Cross3 | +47.68% |
| B | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0 | 0 | workstation off Plain | 0.00% |

## Observed PGO-on tests and JIT method bytes

Totals over two collectors, two diagnostic training profiles and eight batches of 32 items each. A repeat is an extra recognized comparison against the same target in one item. JIT sizes are the minimum and maximum total latest tracker bytes across those four diagnostic processes.

| ID | Exact | Repeats | Items with repeats | Class calls | Interface calls | Min JIT B | Max JIT B |
|---|---:|---:|---:|---:|---:|---:|---:|
| B | 2232 | 256 | 256 | 1165 | 907 | 6728 | 7415 |
| Duo | 2762 | 0 | 0 | 68 | 812 | 6293 | 7011 |
| Eager | 2762 | 0 | 0 | 68 | 812 | 5394 | 6063 |
| Package | 2762 | 0 | 0 | 68 | 812 | 5295 | 5950 |
| Prior | 2762 | 0 | 0 | 68 | 812 | 5228 | 5903 |
| Split | 2762 | 0 | 0 | 68 | 812 | 5529 | 5965 |
