import csv,statistics
rows=list(csv.DictReader(open('page.csv')))
with open('summary.csv','w') as f:
    w=csv.writer(f)
    w.writerow('case tool median_s min_s max_s median_cpu_s median_peak_mib'.split())
    for name in ('953e','65b1','abe8'):
        for tool in ('widths','page','isa'):
            r=[x for x in rows if x['case']==name and x['tool']==tool and int(x['pair'])]
            assert len(r)==6
            def vals(k): return [float(x[k]) for x in r]
            t=vals('elapsed_s')
            w.writerow([name,tool,*[round(a,3) for a in (statistics.median(t),min(t),max(t),statistics.median(vals('cpu_s')),statistics.median(vals('peak_mib')))]])
with open('wins.csv','w') as f:
    w=csv.writer(f)
    w.writerow('case rival rounds wins median_paired_reduction_pct'.split())
    for name in ('953e','65b1','abe8'):
        def times(tool):
            return {int(x['pair']):float(x['elapsed_s']) for x in rows if x['case']==name and x['tool']==tool and int(x['pair'])}
        t=times('page')
        for rival in ('isa','widths'):
            base=times(rival)
            assert t.keys()==base.keys()==set(range(1,7))
            w.writerow([name,rival,len(t),sum(t[i]<base[i] for i in t),round(statistics.median(100*(1-t[i]/base[i]) for i in t),2)])
