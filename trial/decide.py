# Asks one decision model (llama-server, /v1/systemone) for the action of each phrase, in several ways. Usage: decide.py REPO FILTER SPLIT VARIANTS OUT [BUILD]
import json,sys,os,subprocess,time,urllib.request,tarfile,glob,re,random,collections
repo,flt,split,variants,out=sys.argv[1:6]; build=sys.argv[6] if len(sys.argv)>6 else 'b12939'
tok=os.environ.get('GITHUB_TOKEN','')
def get(u,h={}): return urllib.request.urlopen(urllib.request.Request(u,headers=dict({'User-Agent':'trial'},**h)),timeout=120)
def fetch(u,p):
    subprocess.run(['curl','-sSfL','--retry','4','-o',p,u],check=True)
info=json.load(get('https://huggingface.co/api/models/'+repo+'?blobs=true'))
files=[(s['rfilename'],s.get('size')) for s in info['siblings']]
print('REPO',repo,info.get('sha'),'licence',(info.get('cardData') or {}).get('license'),[f for f in files if f[0].endswith('.gguf')])
pick=[f for f in files if f[0].endswith('.gguf') and re.search(flt,f[0]) and 'mmproj' not in f[0].lower()]
name,size=pick[0]; print('MODEL',name,size)
rel='tags/'+build if build!='latest' else 'latest'
r=json.load(get('https://api.github.com/repos/ggml-org/llama.cpp/releases/'+rel,{'Authorization':'Bearer '+tok} if tok else {}))
a=[x for x in r['assets'] if re.search(r'bin-ubuntu-x64\.(tar\.gz|zip)$',x['name'])][0]; print('BUILD',r['tag_name'],a['name'])
os.makedirs('/tmp/ll',exist_ok=True); fetch(a['browser_download_url'],'/tmp/ll/a'); subprocess.run(['tar','xzf','/tmp/ll/a','-C','/tmp/ll'] if a['name'].endswith('gz') else ['unzip','-qo','/tmp/ll/a','-d','/tmp/ll'],check=True)
srv=glob.glob('/tmp/ll/**/llama-server',recursive=True)[0]; os.chmod(srv,0o755)
fetch('https://huggingface.co/%s/resolve/%s/%s'%(repo,info['sha'],name),'/tmp/m.gguf')
print('SHA256',name,size,subprocess.run(['sha256sum','/tmp/m.gguf'],capture_output=True,text=True).stdout[:64]); log=open('/tmp/server.log','w'); t0=time.time()
p=subprocess.Popen([srv,'-m','/tmp/m.gguf','--port','8099','-c','4096','-np','1','-b','2048','-ub','2048','-t','4']+os.environ.get('ARGS','').split(),stdout=log,stderr=log,env=dict(os.environ,LD_LIBRARY_PATH=os.path.dirname(srv)))
EXTRA={}
def ask(state,q,crit):
    b=json.dumps(dict(state=state,questions=dict(step=dict(type='choice',instructions=q,criteria=crit)),**EXTRA)).encode()
    x=json.load(urllib.request.urlopen(urllib.request.Request('http://127.0.0.1:8099/v1/systemone',b,{'Content-Type':'application/json'}),timeout=300))
    return x['answers']['step']['probabilities']
for i in range(300):
    if p.poll() is not None: print(open('/tmp/server.log').read()[-3000:]); sys.exit('server died')
    try: urllib.request.urlopen('http://127.0.0.1:8099/health',timeout=5); break
    except Exception: time.sleep(1)
print('LOADED %.1fs'%(time.time()-t0))
C=json.load(open('trial/catalogue.json')); SKIP={'press','type_text'}
load=lambda f:[json.loads(l) for l in open('tests/corpus/'+f,encoding='utf-8') if l.strip()]
ex=load('apps-examples.jsonl'); shots=collections.defaultdict(list)
for e in ex:
    if e['split']=='train': shots[e['app'],e['action']].append(e['text'])
cases={'dev':[e for e in ex if e['split']=='dev'],'blind':load('apps-blind.jsonl'),'apps':load('apps.jsonl')}[split]
sys.path.insert(0,'trial')
from short import Short
SH={a:Short([(t,k[1]) for k,L in shots.items() if k[0]==a and k[1]!='none' for t in L]+[(x[k],x['id']) for x in C[a]['actions'] if x['id'] not in SKIP for k in('it','en')]) for a in C}
NONE='anything else: conversation, a question, general knowledge, or something to do in another program'
def prompt(c,v):
    P=C[c['app']]; acts=[a for a in P['actions'] if a['id'] not in SKIP][:24]
    if 's' in v: acts=[a for a in acts if a['id'] in SH[c['app']].rank(c['text'])[:10]]
    st=c.get('state') or ''
    if P['documents'] and not st: st={'sheet':'Expenses: columns Name, City, Date, Amount; 12 rows','writer':'Lettera, 6 paragraphs, 90 words'}[c['app']]
    s='The user is working in '+P['about']+'.\n'+('On screen: '+st+'\n' if P['documents'] else '')+'The user says: '+c['text']
    def d(a):
        if 'i' in v and 'b' not in v: return a['it']
        t=a['en']+(' / '+a['it'] if 'b' in v else '')
        if 'x' in v: t+='. Examples: '+'; '.join(shots[c['app'],a['id']][:3])
        return t
    o=[(a['id'],d(a)) for a in acts]+[('none',NONE+('. Examples: '+'; '.join(shots[c['app'],'none'][:4]) if 'x' in v else ''))]
    if 'r' in v: o=o[::-1]
    if 'n' in v: o=[o[-1]]+o[:-1]
    return s,'Which action does the user ask for?',dict(o)
F=open(out,'w'); F.write(json.dumps(dict(repo=repo,sha=info['sha'],file=name,size=size,build=r['tag_name'],split=split))+'\n')
cases=cases[:int(os.environ.get('ONLY','9999'))]
for v in variants.split(','):
    ok=wrong=ask_=0; T=[]; EXTRA.clear()
    if v[-1]=='L': EXTRA['lora']=[dict(id=0,scale=1.0)]
    if os.environ.get('SCALES') and v[-1] in '01':
        t0=time.time(); x=urllib.request.urlopen(urllib.request.Request('http://127.0.0.1:8099/lora-adapters',json.dumps([dict(id=0,scale=float(v[-1]))]).encode(),{'Content-Type':'application/json'})); print('SWITCH %.4fs'%(time.time()-t0),v,x.status,x.read()[:200])
    for n,c in enumerate(cases):
        t=time.time()
        try: pr=ask(*prompt(c,v))
        except urllib.error.HTTPError as e: print('HTTP',e.code,e.read()[:500]); sys.exit(1)
        T.append(time.time()-t); b=max(pr,key=pr.get)
        good={c['action'],*c.get('also',[])}; g=b if pr[b]>=.5 else 'none'
        ok+=g in good; wrong+=g not in good and g!='none'
        F.write(json.dumps(dict(v=v,i=n,p={k:round(x,4) for k,x in pr.items() if x>=.003}))+'\n')
    T.sort(); print('RESULT %s %s %s v=%s right %d/%d wrong-action %d p50 %.2fs p95 %.2fs'%(repo,name,split,v,ok,len(cases),wrong,T[len(T)//2],T[len(T)*95//100]),flush=True)
import resource
print('RSS', re.findall(r'VmHWM:\s+(\d+)',open('/proc/%d/status'%p.pid).read()))
F.close(); p.terminate()
