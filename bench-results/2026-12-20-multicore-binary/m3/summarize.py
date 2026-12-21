"""Run in the directory containing timings.csv."""
import statistics as s,csv
from collections import defaultdict
data=defaultdict(lambda:defaultdict(list))
for row in csv.DictReader(open('timings.csv')):
 data[row['case']][row['mode']].append(row)
modes=['1','2','4','8','8x64','isa']
cases=list(data)
assert len(cases)==9
for c in cases:
 assert set(data[c])==set(modes)
 for m in modes:
  runs=data[c][m]
  assert sorted(r['round'] for r in runs)==['1','2','3']
  assert all(r['verdict']==('s VERIFIED UNSAT' if m=='isa' else 's VERIFIED') for r in runs)
def med(c,m,k='wall_s'):
 return s.median(float(r[k]) for r in data[c][m]) if data[c][m][0][k] else None
def ratio(a,b,k='wall_s'):
 return s.geometric_mean(med(c,a,k)/med(c,b,k) for c in cases)
with open('summary.csv','w') as f:
 w=csv.writer(f,lineterminator='\n')
 keys='wall_s cpu_s rss_MiB parse_s register_s check_s sequential_s cnf_s gc_pause_s reparses'.split()
 w.writerow(['case','mode',*['median_'+k for k in keys],'min_wall_s','max_wall_s','speedup_vs_stream','speedup_vs_isa'])
 for c in cases:
  print(c,*[round(med(c,m),3) for m in modes], 'MiB',*[round(med(c,m,'rss_MiB')) for m in modes])
  for m in modes:
   times=[float(r['wall_s']) for r in data[c][m]]
   w.writerow([c,m,*[med(c,m,k) for k in keys],min(times),max(times),round(med(c,'1')/med(c,m),4),round(med(c,'isa')/med(c,m),4)])
if cases:
 for m in modes:
  print(m,'speedups vs stream, ISA, 8 threads at 1024 MiB, MiB max, CPU total',*[round(ratio(a,m),3) for a in ['1','isa','8']],max(med(c,m,'rss_MiB') for c in cases),round(sum(med(c,m,'cpu_s') for c in cases),1))
 print('8x64 / 8 RSS',ratio('8x64','8','rss_MiB'))
