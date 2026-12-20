# Adaptive hint lookahead

Use tenet-sat commit `2774264` for the compact baseline and `0528fa7` for adaptive lookahead. The CSV files label LRAT-ISA as `isa`.

The checker selects a specialized propagation loop after inserting each clause. Up to variable 131071 the centered assignment array uses roughly 1 MiB or less. In this range the checker resolves the next hint before propagating the current one. Above it the checker resolves hints on demand. Both preserve proof order and validate the conflict tail. There is no new hint buffer.

The cutoff is a heuristic chosen after observing earlier results on these same three proofs. These measurements cannot establish generalization or an optimal cutoff. The host was shared. Use the per-process CPU times alongside elapsed times to see scheduling variability.

All 69 Release tests passed. Both native checkers returned the expected verdicts on 56 generated cases, including sizes either side of the cutoff.

## Reproduction
Use the three competition inputs documented under bench-results/2026-12-19-binary-lrat in the repository. Check the CNF and proof hashes with `shasum -a 256 -c inputs.sha256` using the [parent manifest](../inputs.sha256). In a parent folder with two disposable checkouts named compact and adaptive run bash buildnative.sh compact and bash buildnative.sh adaptive on Apple Silicon. These scripts retarget to .NET 11 for Native AOT. The regular test suite ran on the original net10.0 target with runtime roll-forward. LRAT-ISA 99b832b uses the POSIX mapping wrapper (run `git apply isa-mac.patch` from the LRAT-ISA root), with the generated LLVM unchanged. In isa/code use clang++ -std=c++20 -O3 -flto lib_isabelle_llvm.cpp main.cpp lrat_isa_export.ll -o lrat_isa.

From the sibling competition directory containing solver logs, CNFs and binary proofs run python3 check_adaptive.py > check_adaptive.csv and python3 adaptive.py > adaptive.csv. Run python3 summary.py alongside the CSV. Pair 0 warms up each process type and is excluded. Three measured rounds rotate launch order. Wall time includes process startup and shutdown. CPU time and peak RSS come from wait4 on macOS. Mapped pages contribute to peak RSS. All three tools must verify every proof. This host was not isolated. Timing variability and only three rounds limit confidence in rank and speedup.
