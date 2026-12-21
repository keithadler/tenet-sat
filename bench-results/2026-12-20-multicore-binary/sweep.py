"""python3 sweep.py PREVIOUS_WORK_DIR REPO_DIR > timings.csv (macOS)"""
from pathlib import Path
import csv,os,random,subprocess,sys,time,re,hashlib
base,repo=map(Path,sys.argv[1:])
ref=repo/'bench-results/2026-12-19-binary-lrat'
for folder,manifest in [('extra',ref/'extended/binaries.sha256'),('extra',ref/'extended/inputs.sha256'),('competition',ref/'inputs.sha256')]:
 for line in manifest.read_text().splitlines():
  want,name=line.split()
  h=hashlib.sha256()
  with open(base/folder/name,'rb') as f:
   for b in iter(lambda:f.read(4194304),b''): h.update(b)
  if h.hexdigest()!=want: raise ValueError(name)
print('Hashes verified',file=sys.stderr)
rng=random.Random(20261222)
w=csv.writer(sys.stdout)
w.writerow('case round position threads batch_MiB bytes wall_s cpu_s rss_MiB parse_s register_s check_s sequential_s cnf_s gc_pause_s reparses verdict'.split())
for case in '3ff1 20ca abe8 0845 57c3 2ef0 a552 65b1 953e'.split():
 d=base/('competition' if case in ['abe8','65b1','953e'] else 'extra')
 assert (d/(case+'.log')).read_text().strip().endswith('c exit 20')
 inputs=[str(d/(case+s)) for s in ['.cnf','.bin']]
 modes=[(n,b) for n in range(4,9) for b in (32,64,128)]
 rng.shuffle(modes)
 for r in range(3):
  for pos,(n,m) in enumerate(modes[5*r:]+modes[:5*r]):
   cmd=[base/'page/out/tenetsat','check',*inputs,'--threads',str(n),'--batch-mb',str(m)]
   t=time.perf_counter()
   with subprocess.Popen(cmd,stdout=subprocess.PIPE,stderr=subprocess.STDOUT) as p:
    out=p.stdout.read().decode()
    _,status,u=os.wait4(p.pid,0)
    p.returncode=os.waitstatus_to_exitcode(status)
   wall=time.perf_counter()-t
   verdict='s VERIFIED'
   if p.returncode or verdict not in out.splitlines() or not re.search(rf'(?m)^c threads\s+{n}$',out) or 'binary LRAT' not in out:raise ValueError((cmd,out))
   def get(pat):
    a=re.search(pat,out)
    return a[1] if a else ''
   metrics=[get(r'\b'+k+r' ([0-9.]+)s') for k in 'parse register check sequential cnf paused'.split()]
   w.writerow([case,r+1,pos,n,m,os.stat(inputs[1]).st_size,round(wall,5),round(u.ru_utime+u.ru_stime,5),round(u.ru_maxrss/1048576,2),*metrics,get(r'binary reparses\s+(\d+)'),verdict])
   sys.stdout.flush()
  print(case,r+1,file=sys.stderr,flush=True)
