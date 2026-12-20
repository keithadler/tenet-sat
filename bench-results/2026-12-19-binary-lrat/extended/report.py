import csv,html,statistics
from pathlib import Path
rows=list(csv.DictReader(open('summary.csv')))
runs=list(csv.DictReader(open('timings.csv')))
labels=['Circuit miter','Pipeline verification','IBM hardware verification','Argumentation','Hash-table safety','Floating-point arithmetic']
assert [r['case'] for r in rows]==['57c3','2ef0','a552','3ff1','0845','20ca']
s="""<!doctype html><html lang=en><meta charset=utf-8><meta name=viewport content="width=device-width,initial-scale=1"><title>Binary LRAT comparison</title>
<style>body{font:16px/1.5 system-ui;color:#152d41;max-width:990px;padding:4vw;margin:auto;background:#fafbfd}h1{line-height:1.1;font-size:clamp(28px,5vw,46px);letter-spacing:-.04em;margin:.4em 0}header{color:#167166;font-weight:bold;letter-spacing:.09em;font-size:13px}details{border-top:1px solid #cddae2;padding:15px 0}summary{cursor:pointer;font-weight:650}small{color:#4a6274}section{display:grid;grid-template-columns:repeat(auto-fit,minmax(255px,1fr));gap:20px;margin:8px 0}i{display:inline-block;height:10px;border-radius:2px;margin-right:10px}b{color:#086962}em{color:#6245ac;font-style:normal;font-weight:700}table{font-size:14px;border-collapse:collapse;width:100%;text-align:right}td,th{padding:5px;border-bottom:1px solid #d8e1e8}p{max-width:78ch}a{color:#126259}</style>
<header>SAT COMPETITION 2023 &nbsp; / &nbsp; SINGLE THREAD</header><h1>Six more binary LRAT proofs</h1>
<p><b>Tenet-SAT</b> and <em>LRAT-ISA</em> each verified identical proofs on Apple Silicon. Bars show per-proof medians over six rounds. Shorter is better. Each chart has its own scale. Expand a proof to inspect paired results.</p>"""
for name,r in zip(labels,rows):
 n=r['case']
 s+=f'<details><summary>{name} · {n} &nbsp; <small>{r["proof_MB"]} MB · Tenet-SAT faster in {r["wins"]}/6 rounds</small></summary>'
 chart='<section>'
 for l,k in [('Wall time (s)','s'),('Peak resident memory (MiB)','MiB')]:
  v=[float(r[t+'_'+k]) for t in ('tenet','isa')]
  chart+=f'<div><small>{l}</small>'
  for x,color,t in zip(v,['#08776e','#7857bc'],['Tenet-SAT','LRAT-ISA']):
   chart+=f'<div title="{t}"><i style="width:{x/max(v)*70:.2f}%;background:{color}"></i>{x:.3f}</div>'
  chart+='</div>'
 chart+='</section>'
 s+='<table><tr><th>Round</th><th>First</th><th>Tenet s</th><th>ISA s</th><th>Tenet MiB</th><th>ISA MiB</th></tr>'
 for j in range(1,7):
  a,b=[next(x for x in runs if x['case']==n and x['pair']==str(j) and x['tool']==t) for t in ['page','isa']]
  s+='<tr>'+''.join('<td>'+str(y)+'</td>' for y in [j,'Tenet' if a['position']=='0' else 'ISA',round(float(a['elapsed_s']),3),round(float(b['elapsed_s']),3),a['peak_mib'],b['peak_mib']])+'</tr>'
 s+='</table></details>'+chart
s+='<p>CaDiCaL 3.1.0 generated the proofs. An excluded warmup preceded six alternating pairs. Time includes startup and I/O. This shared host and selected sample limit generalization. The argumentation proof is below the earlier 512 MiB cutoff.</p></html>'
Path('report.html').write_text(s)
