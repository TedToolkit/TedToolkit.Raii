# Batch registration results

Times are relative to the original B32. Negative values mean less time. Columns through All 171 summarize six runtime configurations. Four deep and Four all use the four-writer suite. BDN covers four JIT environments.

| ID | Plain | Deep | Poly | ABThenPair | Periodic | Changes | All 171 | Four deep | Four all | BDN |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| X3 | -26.98% | -28.08% | -3.47% | -25.49% | -25.48% | -15.09% | -18.53% | -3.12% | -0.73% | -2.45% |
| X8 | -27.13% | -28.04% | -3.11% | -25.10% | -25.54% | -15.00% | -18.48% | -6.13% | -3.60% | -5.61% |
| Duo | -25.02% | -26.62% | -0.38% | -24.07% | -23.96% | -13.95% | -16.78% | -6.24% | -5.13% | -5.77% |
| Y1 | -22.98% | -26.87% | +1.76% | -24.22% | -22.94% | -12.76% | -15.55% | -0.24% | -0.11% | -5.07% |
| Package | -22.33% | -26.37% | +1.50% | -23.99% | -22.57% | -12.53% | -15.29% | -5.21% | -0.91% | -5.81% |
| B | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% |

## PGO-on training mismatch and code costs

The four API columns use all sixteen actual inputs across both GC modes, excluding mixed and identical training. Exact and repeated comparisons are observed counts of recognized constant type tests for TrackRange on Period3 in the independent Workstation PGO-on diagnostic. Native bytes include all tracker methods, then tracker plus the measurement caller. See [measurement details](../README.md) for scope.

| ID | Track | Discard | Count | Partial | Four APIs | Exact | Repeats | AOT tracker B | AOT with caller B |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| X8 | -17.46% | -17.49% | -17.40% | -1.16% | -13.65% | 96 | 0 | 3553 | 5778 |
| Package | -17.04% | -17.23% | -16.76% | -0.64% | -13.19% | 96 | 0 | 3513 | 5738 |
| Duo | -16.77% | -17.13% | -16.54% | -0.97% | -13.11% | 96 | 0 | 3487 | 5712 |
| Y1 | -17.06% | -17.19% | -16.18% | -0.66% | -13.04% | 96 | 0 | 3513 | 5738 |
| X3 | -16.77% | -16.80% | -16.49% | -0.44% | -12.89% | 96 | 0 | 3573 | 5798 |
| B | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 64 | 0 | 3487 | 5730 |

## Periodic families and robustness

Each periodic family contains 20 cases per runtime configuration. Wins count configurations with a lower geometric mean across all 171 inputs. Flips count sign changes between the two orders out of 1,026 paired cells. Peak identifies the single slowest relative input across configurations. Small changes near zero can easily reverse sign.

| ID | Sync | Async | Mixed | Defer | Stress | Wins | Flips | Peak | Increase |
|---|---:|---:|---:|---:|---:|---:|---:|---|---:|
| X8 | -20.14% | -32.60% | -23.03% | -25.81% | -13.75% | 6 | 79 | workstation on Cross4 | +40.00% |
| X3 | -20.09% | -32.77% | -23.04% | -25.41% | -13.98% | 6 | 84 | workstation on Cross3 | +40.88% |
| Duo | -18.49% | -31.75% | -21.58% | -23.37% | -12.27% | 6 | 73 | workstation on Cross4 | +42.42% |
| Y1 | -17.64% | -31.84% | -20.41% | -21.08% | -10.38% | 4 | 46 | workstation native Mix8 | +45.36% |
| Package | -17.23% | -31.36% | -19.56% | -21.34% | -10.28% | 4 | 47 | workstation native Mix8 | +45.55% |
| B | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0 | 0 | workstation off Plain | 0.00% |

## Observed PGO-on tests and JIT method bytes

Totals over two collectors, two diagnostic training profiles and eight batches of 32 items each. A repeat is an extra recognized comparison against the same target in one item. JIT sizes are the minimum and maximum total latest tracker bytes across those four diagnostic processes.

| ID | Exact | Repeats | Items with repeats | Class calls | Interface calls | Min JIT B | Max JIT B |
|---|---:|---:|---:|---:|---:|---:|---:|
| B | 2232 | 0 | 0 | 1282 | 907 | 6710 | 7436 |
| Duo | 2762 | 0 | 0 | 68 | 812 | 6301 | 6993 |
| Package | 2762 | 0 | 0 | 68 | 812 | 5414 | 6126 |
| X3 | 2776 | 14 | 14 | 62 | 695 | 5418 | 6111 |
| X8 | 2762 | 0 | 0 | 68 | 812 | 5397 | 6359 |
| Y1 | 2762 | 0 | 0 | 68 | 695 | 5445 | 6170 |
