# Cost of entering the batch type cache

[Rankings](Results/Ranking.md) · [Offline explorer](Results/Report.html) · [By type count](Results/Diversity.csv) · [Production retest](../ReleaseCheck/README.md)

## Selection

We chose Duo for a production trial. In the ten-policy screen its geometric mean elapsed time relative to the original B32 fell 17.81% across 171 inputs and six environments. Exit2Split saved 9.36%. Duo accepts a second type from either guard family. That makes A/B/A/B cheap even when both types are synchronous. Replacing only the second slot once also preserves A when A/B/A settles into A/C.

* **Why allow a replacement?** Two saved 14.57% overall but took 7.32% longer on ABThenPair. Duo saved 26.77% on that input.
* **Why outline the loop?** EarlyInline saved 18.39% overall, with 6,989–7,744 B of latest JIT tracker code in the four PGO-on processes. Duo used 5,918–6,654 B. Early and EarlyGate added a third-item rule without a consistent gain. KeysFirst reduced the ordinary Defer gain from 22.40% to 16.10%.
* **Where is the cost?** Duo reduced the polymorphic mean by 1.45%. Two-type streams saved 14.33%, while streams of 4–32 types took 2.06% longer. Exit2Split cost 2.07% on the latter. Moving to two slots mostly helps repeated pairs. A highly diverse prefix still pays probes and the handoff before switching to generic validation.
* **What can vary?** [Order sensitivity](Results/Stability.csv) shows 157 sign changes among 1,026 paired cells for Duo. [Mismatch](Results/Api.csv) and [per-site diagnostics](Results/Sites.csv) come from separate processes. Code layout changes when the set of candidates changes.

## Candidates

[Generate.ps1](Variants/Generate.ps1) applies the following policies to the [loop template](Variants/Range.cs.txt) or the previous control. All specializations select a fixed 32-item generic loop when dynamic code is unavailable. B remains the original variable-chunk implementation called with 32.

| ID | Change on dynamic runtimes |
|---|---|
| B | Original B32 from the [historical range](../Batch/RangeBaseline.cs.txt) |
| Exit2Split | Separate sync and async slots, generic suffix on the second conflict |
| Outline | Prevent inlining the Exit2Split outer loop |
| Slim | Outlined loop with family slots and one conflict flag |
| Two | Two arbitrary types, exit on the first conflict with both occupied |
| Duo | As Two, allow one replacement of the second type before exit |
| Early | As Duo, exit immediately if the third item is already a third cacheable type |
| EarlyGate | Apply the early exit check before asking whether the new type is collectible |
| EarlyInline | Let the JIT decide whether to inline Early |
| KeysFirst | Probe Duo slots before checking the sealed Defer types |

## Reproduction

Use the [shared prerequisites and measurement protocol](../Specialization/README.md#replay) with a fresh output directory. Run from the repository root in PowerShell 7.2 or later. This screen omits the two additional Workstation repeats used in the production retest.

```powershell
$shared = 'benchmarks/RaiiTracker/Specialization'
$lab = 'benchmarks/RaiiTracker/AdmissionCost'
& "$shared/Run.ps1" output/admission-replay -Lab $lab -Jobs 5 -Stages Build,Check,Solo,Trace,Memory,Cache,Grid,Timing,Report
& "$lab/Diversity.ps1"
& "$shared/Test-Report.ps1" -Lab $lab
```
