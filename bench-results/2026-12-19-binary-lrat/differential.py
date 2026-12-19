"""Cross-check both native executables on independent unit propagation cases."""
from pathlib import Path
from tempfile import TemporaryDirectory
import csv,sys,subprocess

def num(v):
    x=v*2
    while x>=128:
        yield (x&127)|128
        x>>=7
    yield x
def proof(n,hints):
    buf=bytearray(b'a')
    buf.extend(num(n+2))
    buf.append(0)
    for h in hints: buf.extend(num(h))
    buf.append(0)
    return buf

w=csv.writer(sys.stdout, lineterminator='\n')
w.writerow(['length','mutation','expected','tenet','isa'])
with TemporaryDirectory() as td:
    f,p=[Path(td)/s for s in ('test.cnf','test.bin')]
    for n in [63,64,511,512,1023,1024,1025,8191,8192,32768,100001,250000]:
        units=''.join(f'{v} 0\n' for v in range(1,n+1))
        conflict=' '.join(str(-v) for v in range(1,n+1))+' 0\n'
        for variant in ['valid','missing-unit','missing-conflict','satisfiable']:
            clause=conflict if variant!='satisfiable' else conflict[1:]
            f.write_text(f'p cnf {n} {n+1}\n'+units+clause)
            hints=range(1+(variant=='missing-unit'), n+2-(variant=='missing-conflict'))
            p.write_bytes(proof(n,hints))
            expected=variant=='valid'
            answers=[]
            for args,line in [(['../wide/out/tenetsat','check',f,p,'--threads','1'],'s VERIFIED'),
                              (['../isa/code/lrat_isa',f,p],'s VERIFIED UNSAT')]:
                run=subprocess.run(args,text=True,capture_output=True)
                if run.returncode<0 or run.returncode>1: raise RuntimeError((args,run))
                accepted=line in run.stdout.splitlines()
                if (run.returncode==0)!=accepted or accepted!=expected: raise ValueError((variant,n,run))
                answers.append(accepted)
            w.writerow([n,variant,expected,*answers])
