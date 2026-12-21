"""python3 bench.py original_exe candidate_exe proof_work_dir repo > timings.csv"""
import csv,os,sys,hashlib,re,subprocess,time
from pathlib import Path
before,after,root,repo=map(Path,sys.argv[1:])
w=csv.writer(sys.stdout)
w.writerow('proof pair position build wall_s parse_s check_s register_s cnf_s cpu_s peak_MiB major_faults reparses verdict'.split())
ref=repo/'bench-results/2026-12-19-binary-lrat'
hashes={n:h for path in [ref/'inputs.sha256',ref/'extended/inputs.sha256'] for h,n in map(str.split,path.read_text().splitlines())}
for index,c in enumerate('3ff1 20ca abe8 0845 57c3 2ef0 a552 65b1 953e'.split()):
 folder=root/('competition' if c in ['abe8','65b1','953e'] else 'extra')
 paths=[folder/(c+s) for s in ('.cnf','.bin')]
 for path in paths:
  h=hashlib.sha256()
  with path.open('rb') as f:
   while b:=f.read(4<<20):h.update(b)
  if h.hexdigest()!=hashes[path.name]:raise ValueError(path)
 stats=None
 for pair in range(4):
  order=[('original',before),('candidate',after)]
  if (index+pair)%2:order.reverse()
  for pos,(build,exe) in enumerate(order):
   start=time.perf_counter()
   with subprocess.Popen([exe,'check',*paths,'--threads','8'],stdout=subprocess.PIPE,stderr=subprocess.STDOUT) as p:
    out=p.stdout.read().decode()
    _,status,u=os.wait4(p.pid,0)
    p.returncode=os.waitstatus_to_exitcode(status)
   wall=time.perf_counter()-start
   counts=tuple(re.findall(r'^c (?:original clauses|additions|deletion steps|peak live clauses).*$',out,re.M))
   if stats is None:stats=counts
   if p.returncode or 's VERIFIED' not in out.splitlines() or len(counts)!=4 or counts!=stats or not re.search(r'batch bytes\s+67108864',out):raise ValueError(out)
   phases=[re.search(r'\b'+k+r' ([0-9.]+)s',out)[1] for k in 'parse check register cnf'.split()]
   w.writerow([c,pair+1,pos,build,round(wall,5),*phases,round(u.ru_utime+u.ru_stime,5),round(u.ru_maxrss/1048576,2),u.ru_majflt,re.search(r'binary reparses\s+(\d+)',out)[1],'s VERIFIED'])
   sys.stdout.flush()
 print(c,file=sys.stderr,flush=True)
