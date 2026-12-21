# Multicore binary LRAT on Apple M3

All 549 runs verified the same nine CaDiCaL RUP-only binary proofs used in the
[original three](../2026-12-19-binary-lrat/) and [six additional](../2026-12-19-binary-lrat/extended/)
single-thread measurements. The shared Mac had four performance cores, four efficiency cores and
16 GiB RAM. We used .NET 11 Native AOT with speed optimization.

## Choosing a batch size

The [thread sweep](threads.csv) used the earlier page executable with C# sources matching
`158c065`. Each proof ran three rounds of 4–8 threads at 32, 64 and 128 MiB. We shuffled
the 15 settings per proof with a fixed seed and rotated by five positions per round.
Eight threads had the lowest median on every proof for at least one batch size.
At eight threads, 128 MiB reduced wall time by 1.5% compared with 64 MiB but increased
peak RSS by 10.4%. We chose 64 MiB as the multithreaded binary default to save memory.
The best setting may differ on other machines.

## Optimizations

| Raw measurements | Baseline | Candidate | Wall time reduction | Faster pairs |
|---|---|---|---:|---:|
| [Varint decoding](varint.csv) | `ceae3b1` | `065e584` (packed) | 4.6% | 28/36 |
| [Propagation and lookahead](propagate.csv) | `065e584` | `9a77052` (ahead) | 11.0% | 32/36 |

Each experiment used eight threads and 64 MiB batches. Each pair ran two fresh processes
serially, alternating launch order over four pairs per proof. All rounds count. Wall time
includes launch, input, verification and shutdown. Phase times come from the checker.
Peak RSS includes resident mapped pages. We did not pin cores or control background activity
or cache state. The harness read each input to verify its hash before starting the pairs.

We compare the medians per proof and report one minus the geometric mean of the candidate
to baseline ratios. A paired win means lower elapsed time in the same round. Varint decoding
reduced median parsing time on all nine proofs, but median wall time rose on 3ff1 and 2ef0.
Propagation reduced median wall time on all nine. The experiments ran in separate sessions
and the shared baseline varied between them. Use the comparisons within each session.

## Reproduction

Run `python3 summarize.py` to recalculate the results from the committed data.
To record new measurements, use the input layout from the linked experiments. Under
`$DATA`, put the three original .cnf, .bin and .log files in `competition/` and the six
additional sets in `extra/`. The sweep also expects the original binaries at
`page/out/tenetsat` and `isa/code/lrat_isa` for hash verification. Only Tenet runs in the sweep.

Set `REPO` to the absolute path of a current checkout. From an empty scratch directory
use the following commands. The build script retargets only the extracted copies to .NET 11.
The paired harness labels new builds original and candidate.

```bash
set -eo pipefail
tools="$REPO/bench-results/2026-12-20-multicore-binary"
for rev in ceae3b1 065e584 9a77052; do
    mkdir "$rev"
    git -C "$REPO" archive "$rev" src | tar -x -C "$rev"
    bash "$REPO/bench-results/2026-12-19-binary-lrat/extended/buildnative.sh" "$rev"
done
python3 "$tools/sweep.py" "$DATA" "$REPO" > threads.csv
python3 "$tools/bench.py" ceae3b1/out/tenetsat 065e584/out/tenetsat "$DATA" "$REPO" > varint.csv
python3 "$tools/bench.py" 065e584/out/tenetsat 9a77052/out/tenetsat "$DATA" "$REPO" > propagate.csv
cp "$tools/summarize.py" .
python3 summarize.py
```
