# Memory and shared-prefix probes for a decision model.
import json,subprocess,time,urllib.request,os,re,glob,sys
tok=os.environ.get('GITHUB_TOKEN','')
def get(u,h={}): return urllib.request.urlopen(urllib.request.Request(u,headers=dict({'User-Agent':'trial'},**h)),timeout=120)
def fetch(u,p): subprocess.run(['curl','-sSfL','--retry','4','-o',p,u],check=True)
for r in('vllm-sr/d3-nano-GGUF','vllm-sr/d3-lite-GGUF','vllm-sr/d3-mini-GGUF'):
    try: i=json.load(get('https://huggingface.co/api/models/'+r+'?blobs=true')); print('FILES',r,i['sha'],(i.get('cardData') or {}).get('license'),[(s['rfilename'],s.get('size')) for s in i['siblings'] if s['rfilename'].endswith('gguf')])
    except Exception as e: print('FILES',r,e)
os.makedirs('/tmp/ll',exist_ok=True)
fetch('https://github.com/ggml-org/llama.cpp/releases/download/b12939/llama-b12939-bin-ubuntu-x64.tar.gz','/tmp/ll/a'); subprocess.run(['tar','xzf','/tmp/ll/a','-C','/tmp/ll'],check=True)
srv=glob.glob('/tmp/ll/**/llama-server',recursive=True)[0]; bindir=os.path.dirname(srv); env=dict(os.environ,LD_LIBRARY_PATH=bindir)
fetch('https://huggingface.co/ggml-org/vllm-d3-nano-GGUF/resolve/f2256dfaff5b8337e8bf67ca064aeef18ee14a79/vllm-d3-nano-Q8_0.gguf','/tmp/n8.gguf')
q=glob.glob('/tmp/ll/**/llama-quantize',recursive=True); print('quantize',bool(q))
if q:
    fetch('https://huggingface.co/ggml-org/vllm-d3-nano-GGUF/resolve/f2256dfaff5b8337e8bf67ca064aeef18ee14a79/vllm-d3-nano-BF16.gguf','/tmp/nf.gguf')
    print(subprocess.run([q[0],'/tmp/nf.gguf','/tmp/n4.gguf','Q4_K_M'],env=env,capture_output=True,text=True).stderr[-300:]); os.remove('/tmp/nf.gguf')
fetch('https://huggingface.co/ggml-org/vllm-d3-lite-GGUF/resolve/0d544132bc35075d6346013f56454ea6dc19e640/vllm-d3-lite-Q8_0.gguf','/tmp/l8.gguf')
names='Salva,Apri,Nuovo,Stampa,Annulla,Ripeti,Taglia,Copia,Incolla,Trova,Sostituisci,Grassetto,Corsivo,Sottolineato,Inserisci,Layout,Riferimenti,Revisione,Visualizza,Guida,Condividi,Commenti,Home,Disegno,Progettazione,Zoom,Tabella,Immagine,Forme,Icone,Grafico,Collegamento,Intestazione,Data,Simbolo,Equazione,Lingua,Conta parole,Dettatura,Editor'.split(',')
ctl={'e%d'%i:'button "%s"'%n for i,n in enumerate(names)}
keys={'ctrl+s':'save the document','ctrl+p':'print','ctrl+z':'undo','ctrl+b':'bold','ctrl+f':'find text','none':'no shortcut does this'}
need={'command':'use a command of the application','write':'write words in the document','ask':'something is missing','open':'open another application'}
def qs(goal,shared):
    base='Application: Word\n'+('Controls:\n'+'\n'.join(k+' '+v for k,v in ctl.items())+'\n' if shared else '')+'Goal: '+goal
    o={k:None for k in ctl} if shared else dict(ctl); o['none']='nothing listed helps with the goal'
    return base,[dict(type='choice',instructions='Which control carries out the goal?',criteria=o),dict(type='choice',instructions='Which keyboard shortcut carries out the goal?',criteria=keys),dict(type='choice',instructions='What does the goal need first?',criteria=need)]
def run(model,extra,label):
    p=subprocess.Popen([srv,'-m',model,'--port','8099','-c','8192','-b','2048','-ub','2048']+extra,stdout=open('/tmp/s.log','w'),stderr=subprocess.STDOUT,env=env)
    def ask(state,Q):
        b=json.dumps(dict(state=state,questions={'q%d'%i:x for i,x in enumerate(Q)})).encode()
        return json.load(urllib.request.urlopen(urllib.request.Request('http://127.0.0.1:8099/v1/systemone',b,{'Content-Type':'application/json'}),timeout=300))
    for i in range(200):
        try: urllib.request.urlopen('http://127.0.0.1:8099/health',timeout=5); break
        except Exception:
            if p.poll() is not None: print('DIED',label,open('/tmp/s.log').read()[-400:]); return
            time.sleep(1)
    ask('warm up',qs('x',False)[1][2:]); R=[]
    for shared in(False,True):
        for joint in(False,True):
            ts=[];ans=[]
            for g in('salva il documento','mettilo in grassetto','annulla quello che ho fatto'):
                s,Q=qs(g,shared); t=time.time()
                if joint: a=ask(s,Q); ans.append([a['answers']['q%d'%i]['choice'] for i in range(3)])
                else: ans.append([ask(s,[x])['answers']['q0']['choice'] for x in Q])
                ts.append(time.time()-t)
            R.append('%s/%s %.2fs %s'%('controls in state' if shared else 'as today','one request' if joint else '3 requests',sorted(ts)[1],ans))
    st=open('/proc/%d/status'%p.pid).read(); m={k:int(v)//1024 for k,v in re.findall(r'(VmHWM|RssAnon|RssFile):\s+(\d+)',st)}
    print('PROBE',label,m); [print('   ',x) for x in R]; sys.stdout.flush(); p.terminate(); p.wait()
print(open('/proc/cpuinfo').read().split('model name')[1].split('\n')[0], 'avx512' in open('/proc/cpuinfo').read())
run('/tmp/l8.gguf',['-np','1'],'lite np1'); run('/tmp/l8.gguf',['-np','4','--kv-unified'],'lite np4')
run('/tmp/n8.gguf',['-np','1'],'nano Q8 np1'); run('/tmp/n8.gguf',['-np','1','--no-mmap'],'nano Q8 no-mmap'); run('/tmp/n8.gguf',['-np','1','--no-repack'],'nano Q8 no-repack')
if q: run('/tmp/n4.gguf',['-np','1'],'nano Q4 np1'); run('/tmp/n4.gguf',['-np','1','--no-mmap'],'nano Q4 no-mmap')
