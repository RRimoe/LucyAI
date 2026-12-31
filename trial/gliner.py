import json,sys,time
from gliner2 import AutoExtractor
split,out=sys.argv[1:3]; m='fastino/GLiNER2.5-multi-Decide'
load=lambda f:[json.loads(l) for l in open('tests/corpus/'+f,encoding='utf-8') if l.strip()]
C=json.load(open('trial/catalogue.json')); ex=load('apps-examples.jsonl')
cases={'dev':[e for e in ex if e['split']=='dev'],'blind':load('apps-blind.jsonl'),'apps':load('apps.jsonl')}[split]
M=AutoExtractor.from_pretrained(m)
for lang in('en','it'):
    ok=wr=0; T=[]
    for c in cases:
        L={x[lang]:x['id'] for x in C[c['app']]['actions'] if x['id'] not in('press','type_text')}; L['anything else: conversation or another program' if lang=='en' else 'altro: conversazione o un altro programma']='none'
        t=time.time(); r=M.classify_text(c['text'],{'action':list(L)}); T.append(time.time()-t)
        if len(T)==1: print(r)
        r=r['action']; r=r.get('label') if isinstance(r,dict) else r[0] if isinstance(r,list) else r
        if isinstance(r,dict): r=r.get('label')
        g=L.get(r,'none'); good={c['action'],*c.get('also',[])}; ok+=g in good; wr+=g not in good and g!='none'
    T.sort(); print('RESULT',m,split,lang,'right %d/%d wrong-action %d p50 %.2fs'%(ok,len(cases),wr,T[len(T)//2]),flush=True)
