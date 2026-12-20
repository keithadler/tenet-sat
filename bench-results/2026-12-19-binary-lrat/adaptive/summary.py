import csv,statistics
rows=list(csv.DictReader(open('adaptive.csv')))
with open('summary.csv','w') as f:
    w=csv.writer(f)
    w.writerow('case tool median_s min_s max_s median_cpu_s median_peak_mib'.split())
    for name in ('953e','65b1','abe8'):
        for tool in ('adaptive','compact','isa'):
            r=[x for x in rows if x['case']==name and x['tool']==tool and int(x['pair'])]
            assert len(r)==3
            def vals(k): return [float(x[k]) for x in r]
            t=vals('elapsed_s')
            w.writerow([name,tool,*[round(a,3) for a in (statistics.median(t),min(t),max(t),statistics.median(vals('cpu_s')),statistics.median(vals('peak_mib')))]])
