# Which way the server starts with the adapter off, and what it answers to a switch without one. Args: server binary from decide.py's download.
import json,os,subprocess,sys,time,urllib.request,urllib.error,glob
U='http://127.0.0.1:8098'
srv=glob.glob('/tmp/**/llama-server',recursive=True)[0]
def call(path,body=None):
    t=time.time()
    try:
        r=urllib.request.urlopen(urllib.request.Request(U+path,None if body is None else json.dumps(body).encode(),{'Content-Type':'application/json'})); return r.status,json.loads(r.read()),time.time()-t
    except urllib.error.HTTPError as e: return e.code,e.read()[:200].decode(),time.time()-t
Q=['apri un foglio nuovo','metti in grassetto il titolo','torna alla pagina di prima','cerca la parola fattura nel pdf','che tempo fa domani','ingrandisci la foto']
C=dict(a='open a new empty sheet',b='make the text bold',c='go back one page in the browser',d='find a word in the PDF',e='zoom in the picture',none='none of these')
def ask():
    out=[]
    for q in Q:
        s,r,t=call('/v1/systemone',dict(state='The user said: '+q,questions=dict(step=dict(type='choice',instructions='Which action did the user ask for?',criteria=C))))
        p=r['answers']['step']['probabilities']; out.append([round(p[k],4) for k in C])
    return out
L=os.getcwd()+'/resources/lucy-steps-lora.gguf'
base=None
for name,args in [('none',[]),('without-apply',['--lora-init-without-apply','--lora',L]),('scaled0',['--lora-scaled',L+':0']),('plain',['--lora',L])]:
    p=subprocess.Popen([srv,'-m','/tmp/m.gguf','--port','8098','-c','4096','-np','1','-t','4']+args,stdout=open('/tmp/s.log','w'),stderr=subprocess.STDOUT,env=dict(os.environ,LD_LIBRARY_PATH=os.path.dirname(srv)))
    for _ in range(120):
        try:
            if call('/health')[0]==200: break
        except Exception: pass
        time.sleep(1)
    else: print('STATE',name,'did not start',open('/tmp/s.log').read()[-600:]); p.kill(); continue
    a=ask()
    if name=='none': base=a
    print('STATE',name,call('/lora-adapters')[:2],'same as no adapter:',a==base)
    for v in (1,0):
        r=call('/lora-adapters',[dict(id=0,scale=v)]); b=ask(); print('STATE',name,'set',v,r[:2],'%.4fs'%r[2],'same as no adapter:',b==base)
    p.kill(); p.wait()
