"""From the competition directory, run python3 adaptive.py > adaptive.csv on macOS."""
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
    if pair==0: Path(case+'.'+tool+'.adaptive.txt').write_text(out)
    return [case,Path(inputs[1]).stat().st_size,pair,position,tool,round(wall,6),
            round(usage.ru_utime+usage.ru_stime,6),round(usage.ru_maxrss/1048576,2),expected]

rng=random.Random(2819)
writer=csv.writer(sys.stdout)
writer.writerow('case bytes pair position tool elapsed_s cpu_s peak_mib verdict'.split())
for case in ('953e','65b1','abe8'):
    if not Path(case+'.log').read_text().rstrip().endswith('c exit 20'):
        raise RuntimeError('Incomplete solver run on '+case)
    order=['isa','adaptive','compact']
    rng.shuffle(order)
    for pair in range(len(order)+1):
        for pos,tool in enumerate(order):
            writer.writerow(measure(case,tool,pair,pos))
            sys.stdout.flush()
        order=order[1:]+order[:1]
