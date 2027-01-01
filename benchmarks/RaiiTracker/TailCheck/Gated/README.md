# Discarded Native AOT gate

In this [six-way run](Results/Ranking.md), Package represents the intermediate append path from f4b3cfb. The [generator](../Variants/Generate.ps1) uses [the saved block](../Variants/Gated.cs.txt) for the Gated [replay](../../TailCost/README.md#replay). Its inline reuse check only ran on dynamic runtimes.

Across both Native AOT collectors the package took [11.00% longer than Duo](Results/Direct.csv) on the 171 serial inputs. The [shipping run](../README.md) re-enables reuse on both runtimes and measures the simplified production source independently.
