# Action from the nearest example phrases, by multilingual embeddings; no generation. Usage: embed.py SPLIT OUT MODEL...
import json,sys,time,collections,numpy as np
from sentence_transformers import SentenceTransformer
split,out=sys.argv[1:3]
load=lambda f:[json.loads(l) for l in open('tests/corpus/'+f,encoding='utf-8') if l.strip()]
C=json.load(open('trial/catalogue.json')); ex=load('apps-examples.jsonl'); train=[e for e in ex if e['split']=='train']
cases={'dev':[e for e in ex if e['split']=='dev'],'blind':load('apps-blind.jsonl'),'apps':load('apps.jsonl')}[split]
F=open(out,'w')
from sklearn.linear_model import LogisticRegression
for m in sys.argv[3:]:
    try: M=SentenceTransformer(m,trust_remote_code='gte' in m,device='cpu')
    except Exception as e: print('SKIP',m,repr(e)[:200]); continue
    pre='query: ' if 'e5' in m else ''
    enc=lambda L:np.asarray(M.encode([pre+x for x in L],normalize_embeddings=True,batch_size=32))
    D=[(a,x['id'],x[k]) for a in C for x in C[a]['actions'] if x['id'] not in('press','type_text') for k in('it','en')]
    E=enc([e['text'] for e in train]); Ed=enc([d[2] for d in D]); Q=enc([c['text'] for c in cases])
    t=time.time(); [enc([c['text']]) for c in cases[:30]]; ms=(time.time()-t)/30*1000
    res=collections.defaultdict(lambda:[0,0,0,0])
    for j,c in enumerate(cases):
        good={c['action'],*c.get('also',[])}; I=[i for i,e in enumerate(train) if e['app']==c['app']]
        sim=collections.defaultdict(list)
        for i in I: sim[train[i]['action']].append(float(E[i]@Q[j]))
        zero=collections.defaultdict(float)
        for i,d in enumerate(D):
            if d[0]==c['app']: zero[d[1]]=max(zero[d[1]],float(Ed[i]@Q[j]))
        near={a:max(s) for a,s in sim.items()}; top2={a:float(np.mean(sorted(s)[-2:])) for a,s in sim.items()}
        res0={'descriptions':dict(zero),'nearest':near,'top2':top2}
        key=c['app']
        if key not in (LR:=globals().setdefault('LR_'+str(id(M)),{})):
            LR[key]=LogisticRegression(C=30,max_iter=2000,class_weight='balanced').fit(E[I],[train[i]['action'] for i in I])
        l=LR[key]; res0['logreg']=dict(zip(l.classes_,map(float,l.predict_proba(Q[j:j+1])[0])))
        for k,s in res0.items():
            r=sorted(s,key=s.get,reverse=True); q=res[k]; q[0]+=r[0] in good; q[1]+=r[0] not in good and r[0]!='none'
            q[2]+=bool(good&set(r[:5])) ; q[3]+=bool(good&set(r[:8]))
            F.write(json.dumps(dict(m=m,k=k,i=j,p={a:round(s[a],4) for a in r[:12]}))+'\n')
    for k,q in res.items(): print('RESULT %s %s %s right %d/%d wrong-action %d in-top5 %d in-top8 %d %.0f ms'%(m,split,k,q[0],len(cases),q[1],q[2],q[3],ms),flush=True)
