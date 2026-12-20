"""From the extra directory, run python3 bench.py > timings.csv on macOS."""
from pathlib import Path
import os, subprocess, csv, sys, time, random, re

def measure(case, tool, pair, position):
    inputs=[case+'.cnf',case+'.bin']
    if tool!='isa':
        args=['../'+tool+'/out/tenetsat','check',*inputs,'--threads','1']
    else:
        args=['../isa/code/lrat_isa',*inputs]
    start=time.perf_counter_ns()
    with subprocess.Popen(args,stdout=subprocess.PIPE,stderr=subprocess.STDOUT) as proc:
        out=proc.stdout.read().decode()
        _, status, usage=os.wait4(proc.pid,0)
        proc.returncode=os.waitstatus_to_exitcode(status)
    wall=(time.perf_counter_ns()-start)/1e9
    expected='s VERIFIED' if tool!='isa' else 's VERIFIED UNSAT'
    if proc.returncode or expected not in out.splitlines() or (tool!='isa' and 'verified by streaming' not in out):
        raise RuntimeError((args,out))
    if pair==0: Path(case+'.'+tool+'.page.txt').write_text(out)
    return [case,Path(inputs[1]).stat().st_size,pair,position,tool,round(wall,6),
            round(usage.ru_utime+usage.ru_stime,6),round(usage.ru_maxrss/1048576,2),expected,usage.ru_minflt,usage.ru_majflt,usage.ru_nvcsw,usage.ru_nivcsw]

rng=random.Random(42119)
writer=csv.writer(sys.stdout)
writer.writerow('case bytes pair position tool elapsed_s cpu_s peak_mib verdict minor major voluntary involuntary'.split())
for case in [row.split()[0] for row in Path('inputs.tsv').read_text().splitlines()]:
    if not Path(case+'.log').read_text().rstrip().endswith('c exit 20'):
        raise RuntimeError('Incomplete solver run on '+case)
    if not Path(case+'.bin').stat().st_size: raise ValueError(case)
    order=['isa','page']
    rng.shuffle(order)
    for pair in range(7):
        for pos,tool in enumerate(order):
            writer.writerow(measure(case,tool,pair,pos))
            sys.stdout.flush()
        order=order[1:]+order[:1]
