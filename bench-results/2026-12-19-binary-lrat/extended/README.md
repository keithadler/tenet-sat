# Additional single-thread binary LRAT benchmarks

We selected six additional SAT Competition 2023 main-track UNSAT formulas by application and prior text-proof size from the [solved list](../../2026-11-24-c7a.48xlarge/solved.txt) before timing either checker. Some share families with the three tuning inputs. CaDiCaL generated fresh binary proofs from the competition formulas.

[Inputs](inputs.tsv) · [Raw timings](timings.csv) · [Medians and wins](summary.csv) · [Interactive report](report.html) (download and open locally)

## Reproduce

Use Apple Silicon macOS with Python 3, curl, xz, CaDiCaL 3.1.0, Apple clang 21 and the .NET 11 Native AOT toolchain. Use sibling directories page, isa and extra. Copy this directory into `extra` along with the [macOS wrapper patch](../adaptive/isa-mac.patch).

* Use a disposable checkout of [tenet-sat f842cb7](https://github.com/keithadler/tenet-sat/tree/f842cb7) in page. Run `bash extra/buildnative.sh page` to retarget a local copy to net11.0 and publish. The benchmark reused the page Native AOT build. Its CLI and core C# sources matched the checkout.
* Use [LRAT-ISA 99b832b](https://github.com/lammich/lrat_isa/tree/99b832b501f473f7890f20b99755b5ace86eae48) in isa. Apply `git apply ../extra/isa-mac.patch` from isa. From isa/code compile with `clang++ -std=c++20 -O3 -flto lib_isabelle_llvm.cpp main.cpp lrat_isa_export.ll -o lrat_isa`. This replaces the Boost input mapping wrapper with a POSIX mapping. The generated LLVM checker is unchanged.
* From extra use `bash fetch.sh` to retrieve the formulas from [GBD](https://benchmark-database.de/?query=track%3Dmain_2023%20and%20result%3Dunsat&context=cnf). Use `while read -r name rest; do bash generate.sh "$name"; done < inputs.tsv` and verify the generated inputs with `shasum -a 256 -c inputs.sha256` before running the benchmark. No generation or compilation is timed.
* From extra run `python3 bench.py > timings.csv`, `python3 analyze.py`, then `python3 report.py`. Binaries are identified by SHA-256 in binaries.sha256. Local rebuilds may have different binary digests.

## Method

Each formula gets one excluded warmup pair then six measured pairs on a shared host. The seeded initial order alternates to give each tool three first starts. All launches are serial and fresh. Elapsed time covers startup, file I/O, verification and shutdown. CPU seconds and peak resident memory in MiB come from macOS wait4. Peak RSS includes mapped pages. Minor and major are page faults. Voluntary and involuntary are context switch counts. Neither CPU affinity nor cache state was controlled. The harness requires solver exit 20 and a successful exit and explicit verification verdict from each checker. Tenet-SAT must report streaming with --threads 1.

In summary.csv, times and peak RSS are per-tool medians. Reduction = 100 × (1 − tenet median / ISA median). Positive values favor tenet-sat. Wins count lower elapsed time in the same pair. RSS wins use peak resident memory. These are descriptive measurements. The six repetitions per proof do not constitute six independent benchmark instances.

## Results

Open report.html locally for round-level comparisons. Tenet-SAT had a lower median time on five formulas and won 28/36 pairs. The pipeline proof split 3/3. The argumentation proof favored LRAT-ISA by median time. Excluding that 482 MiB proof under the previous 512 MiB threshold leaves 26/30 wins across five proofs. Tenet-SAT had lower peak RSS in all 36 pairs. Every proof verified successfully in both tools. All six used RUP only. Large inputs and executable binaries are omitted.
