# Single-thread binary LRAT on SAT Competition 2023

The benchmark compares the new Native AOT executable and LRAT-ISA on the same bytes. It does not compare a .NET JIT build or establish formal soundness.

## Inputs and scope

From the first four GBD identifiers in the repository benchmark list, the three binary proofs exceeding the experimental streaming prototype’s 512 MiB cutoff were retained for the timed comparison. The 218 MiB proof was used only in exploratory runs. No proof was selected by its timing. CaDiCaL 3.1.0 generated fresh binary LRAT. These are not the original text proofs. The formulas come from the [GBD main 2023 UNSAT query](https://benchmark-database.de/?query=track%3Dmain_2023%20and%20result%3Dunsat&context=cnf).

| GBD prefix | Family | File | Variables | Clauses |
|---|---|---|---:|---:|
| abe8 | Crafted equivalence checking | mp1-klieber2017s-1600-022-eq.cnf.xz | 9,383 | 28,084 |
| 65b1 | Hash-table safety | hash_table_find_safety_size_10.cnf.xz | 4,722,359 | 21,948,078 |
| 953e | Argumentation | WS_400_24_70_10.apx_1_DC-ST.cnf.xz | 800 | 15,601 |

## Method

The CSVs include all paired runs, with pair 0 reserved for warmup. To regenerate the summary, run
`python3 summary.py < timings.csv`. The harness expects a working directory containing the CNF and binary proof
named by the first four characters of each hash, with extensions `.cnf` and `.bin`. It checks the solver exit
line in the corresponding `.log`. Generate inputs with `cadical --lrat NAME.cnf NAME.bin > NAME.log`.
Check input identity with `shasum -a 256 -c inputs.sha256`. The two executable paths are relative to the
working directory and are listed in bench.py. Run `python3 bench.py > timings.csv` on macOS.

The test project targets .NET 10 with runtime roll-forward. The isolated native build retargets a copy to .NET 11 for the local AOT compiler, optimized for speed. The [ISA build](https://github.com/lammich/lrat_isa/tree/99b832b501f473f7890f20b99755b5ace86eae48) uses Apple clang 21 with -O3 and LTO, targeting arm64 macOS. Only its Boost input mapping wrapper was replaced with POSIX mmap. The generated LLVM checker is unchanged. We did not rebuild the Isabelle proofs.

For each instance, each checker needs to return success with an explicit verification line. Tenet must also report streaming. Pair zero warms the page cache and is excluded. Four measured pairs have two starts per tool in seeded randomized order. Each process runs to exit before the next starts. Wall time includes executable startup, CNF parsing, proof I/O, verification and shutdown. It excludes downloading, solving and compilation. CPU seconds and peak RSS come from wait4. Mapped files count toward RSS, which is distinct from private heap allocation. The host was neither isolated nor pinned. Four pairs give descriptive results, with insufficient precision for general claims. Positive paired savings mean Tenet was faster. Percentages are medians of within-pair differences divided by the ISA time.

## Implementation

One-thread binary checking now processes each step in file order regardless of the batch option. Deletions update ClauseDb immediately. Reusable buffers grow for long clauses and the general hint checker. A successful ordinary RUP step consumes hints directly. The dense assignment table can grow through variable 8,388,607. For larger variables, RAT, satisfied hints or ambiguous sums the existing step checker takes over within the stream. The proof is never restarted. The implementation retains normal parser, array, clause-ID and available memory limits. A slab cannot be recycled while even one clause in it remains live.

Streaming reports one combined check time for parsing, registration and checking. Text and multiple-thread checking still use the existing batch algorithm. The shared varint reader also rejects overflow in the tenth byte. The bundled tests cover long clauses, wide deletions, RAT, sparse variables, truncation, malformed inputs and 500 comparisons with the batch path. The separate differential test checks both executables on 12 valid proofs and 36 negative cases.

## Results on this host

LRAT-ISA won 12 of 12 measured pairs. Each row below shows the median elapsed seconds and median peak resident MiB from four measured runs per executable.

| Proof | Size (GB) | Tenet seconds | ISA seconds | Tenet MiB | ISA MiB |
|---|---:|---:|---:|---:|---:|
| abe8 | 0.598 | 3.631 | 3.061 | 793 | 41 |
| 65b1 | 1.141 | 5.298 | 4.334 | 2,144 | 1,404 |
| 953e | 2.610 | 18.227 | 12.559 | 2,585 | 160 |

Tenet memory-maps the proof. ISA reads it in blocks. Resident memory includes mapped file pages and should not be interpreted as private heap size. All three proofs recorded zero RAT steps. The results cover binary RUP on this host. They do not establish a ranking for parallel, text or RAT-heavy workloads. Use timings.csv for measured results.
