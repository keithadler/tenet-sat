from pathlib import Path
import csv,statistics as st,math
rows=list(csv.DictReader(open('timings.csv')))
cases=[s.split()[0] for s in Path('inputs.tsv').read_text().splitlines()]
assert len(rows)==len(cases)*14
with open('summary.csv','w') as f:
 w=csv.writer(f)
 w.writerow('case proof_MB tenet_s isa_s time_reduction_pct wins tenet_MiB isa_MiB rss_reduction_pct rss_wins tenet_cpu_s isa_cpu_s'.split())
 for case in cases:
    def data(tool):
        d=[r for r in rows if r['case']==case and r['tool']==tool]
        assert [int(r['pair']) for r in d]==list(range(7))
        assert all(r['verdict']==('s VERIFIED' if tool=='page' else 's VERIFIED UNSAT') for r in d)
        assert sum(int(r['position']) for r in d[1:])==3
        return d[1:]
    a,b=data('page'),data('isa')
    assert all(x['bytes']==y['bytes'] and x['position']!=y['position'] for x,y in zip(a,b))
    def metric(k):
        x,y=([float(r[k]) for r in d] for d in (a,b))
        m,n=st.median(x),st.median(y)
        return [round(m,3),round(n,3),round(100*(1-m/n),2),sum(v<u for v,u in zip(x,y))]
    w.writerow([case,round(int(a[0]['bytes'])/1e6,1),*metric('elapsed_s'),*metric('peak_mib'),*metric('cpu_s')[:2]])
