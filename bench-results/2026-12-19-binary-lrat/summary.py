import sys,csv,statistics as st
data=[r for r in csv.DictReader(sys.stdin) if r['pair']!='0']
w=csv.writer(sys.stdout, lineterminator='\n')
w.writerow('case binary_bytes tenet_seconds isa_seconds tenet_mib isa_mib tenet_wins median_paired_percent_saved'.split())
for case in dict.fromkeys(r['case'] for r in data):
    rows=[r for r in data if r['case']==case]
    if len(rows)!=8: continue
    def vals(tool,field):
        by_pair={int(r['pair']):float(r[field]) for r in rows if r['tool']==tool}
        return [by_pair[i] for i in range(1,5)]
    deltas=[100*(1-a/b) for a,b in zip(vals('tenet','elapsed_s'),vals('isa','elapsed_s'))]
    w.writerow([case,rows[0]['bytes'],*[round(st.median(vals(t,f)),3) for f in ('elapsed_s','peak_mib') for t in ('tenet','isa')],sum(v>0 for v in deltas),round(st.median(deltas),2)])
