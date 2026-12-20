# Single-thread binary LRAT comparison

| CSV label | Directory | Revision |
|---|---|---|
| page | page | tenet-sat `7cef129` with direct first-page lookup |
| widths | widths | tenet-sat `711ed04` with adaptive hint decoding |
| isa | isa | LRAT-ISA `99b832b` with the [macOS wrapper](../adaptive/isa-mac.patch) |

On argumentation, reusing the first clause page reduced median wall time from 10.847 s to 10.268 s.
The new build beat the previous build in all six rounds. The two builds had the same median time
on equivalence to three decimal places. Their ranking on hash-table safety reversed in a separate
repeat, so these measurements show no reliable advantage between the two builds on that input.

[Main measurements](page.csv) · [Medians](summary.csv) · [Paired wins](wins.csv) ·
[Hash-table repeat](hash_repeat.csv) · [Repeat medians](repeat_summary.csv) · [Repeat wins](repeat_wins.csv)

## Method

The three executables ran separately on a shared Apple Silicon host. Round zero warmed up each
executable and is excluded. Six measured rounds covered every launch order. Each run had to verify
the proof. Elapsed time includes startup and file I/O. CPU time, peak resident memory, page faults
and context switches come from macOS `wait4`. Paired reductions compare times within each round
and can differ from the ratio of medians. These three RUP-only inputs informed tuning.

## Reproduce

Use sibling directories named as above and a competition directory with the [inputs](../),
solver logs and [hash manifest](../inputs.sha256). Follow the [LRAT-ISA build steps](../adaptive/#reproduction).
Copy the scripts here to the locations indicated below. Use disposable tenet-sat checkouts because
the build script retargets the projects to .NET 11 for Native AOT.

From the parent directory, run

```bash
bash buildnative.sh widths
bash buildnative.sh page
```

From competition, run

```bash
shasum -a 256 -c inputs.sha256
python3 check_page.py > check_page.csv
python3 page.py > page.csv
python3 summary.py
python3 hash_repeat.py > hash_repeat.csv
python3 repeat_summary.py
```

The Release test suite passed 93 tests. Both native checkers returned the expected verdicts on
[56 generated cases](check_page.csv).
