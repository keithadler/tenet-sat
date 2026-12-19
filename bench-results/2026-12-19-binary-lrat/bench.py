"""From the competition directory, run python3 bench.py > timings.csv on macOS."""
from pathlib import Path
import os, subprocess, csv, sys, time, random, re

def measure(case, tool, pair, position):
    inputs=[case+'.cnf',case+'.bin']
    if tool=='tenet':
        args=['../wide/out/tenetsat','check',*inputs,'--threads','1']
    else:
        args=['../isa/code/lrat_isa',*inputs]
    start=time.perf_counter_ns()
    with subprocess.Popen(args,stdout=subprocess.PIPE,stderr=subprocess.STDOUT) as proc:
        out=proc.stdout.read().decode()
        _, status, usage=os.wait4(proc.pid,0)
        proc.returncode=os.waitstatus_to_exitcode(status)
    wall=(time.perf_counter_ns()-start)/1e9
    expected='s VERIFIED' if tool=='tenet' else 's VERIFIED UNSAT'
    if proc.returncode or expected not in out.splitlines() or (tool=='tenet' and 'verified by streaming' not in out):
        raise RuntimeError((args,out))
    if pair==0: Path(case+'.'+tool+'.txt').write_text(out)
    return [case,Path(inputs[1]).stat().st_size,pair,position,tool,round(wall,6),
            round(usage.ru_utime+usage.ru_stime,6),round(usage.ru_maxrss/1048576,2),expected]

rng=random.Random(2312)
writer=csv.writer(sys.stdout, lineterminator='\n')
writer.writerow('case bytes pair position tool elapsed_s cpu_s peak_mib verdict'.split())
for case in ('abe8','65b1','953e'):
    if not Path(case+'.log').read_text().rstrip().endswith('c exit 20'):
        raise RuntimeError('Incomplete solver run on '+case)
    order=[0,0,1,1]
    rng.shuffle(order)
    for pair,reverse in enumerate([0]+order):
        for pos,tool in enumerate(['isa','tenet'][::(-1)**reverse]):
            writer.writerow(measure(case,tool,pair,pos))
            sys.stdout.flush()
