# Models that look at pictures, through the llama.cpp that Lucy installs. Questions in Italian.
import base64, io, json, os, re, subprocess, sys, time, urllib.request, zipfile
import psutil
from PIL import Image
which = sys.argv[1]
H = 'https://huggingface.co/'
MODELS = {
 'qwen3.5-2b': (H + 'unsloth/Qwen3.5-2B-GGUF/resolve/f6d5376be1edb4d416d56da11e5397a961aca8ae/', 'Qwen3.5-2B-Q4_K_M.gguf', 'mmproj-F16.gguf'),
 'minicpm-v-4.6': (H + 'openbmb/MiniCPM-V-4.6-gguf/resolve/ac0c3e0252360919973176bf63a2dbffdc67d6bd/', 'MiniCPM-V-4_6-Q4_K_M.gguf', 'mmproj-model-f16.gguf'),
 'gemma4-e2b': (H + 'unsloth/gemma-4-E2B-it-qat-GGUF/resolve/66a399f68ddd113b06dff02fca9523e55465d11d/', 'gemma-4-E2B-it-qat-UD-Q4_K_XL.gguf', None),
 'gemma4-e4b': (H + 'unsloth/gemma-4-E4B-it-qat-GGUF/resolve/8c5a9e4fd5482e2be20fe0bf013b4c262a8f4265/', 'gemma-4-E4B-it-qat-UD-Q4_K_XL.gguf', None),
}
base, model, eye = MODELS[which]
tree = json.load(urllib.request.urlopen(base.replace('.co/', '.co/api/models/').replace('/resolve/', '/tree/')))
eyes = [f for f in tree if 'mmproj' in f['path']]
for f in eyes: print('  projector', f['path'], f['size'], f.get('lfs', {}).get('oid'))
eye = eye or next(f['path'] for f in eyes if 'F16' in f['path'] and 'BF16' not in f['path'])
for f in (model, eye): urllib.request.urlretrieve(base + f, f)
urllib.request.urlretrieve('https://github.com/ggml-org/llama.cpp/releases/download/b13852/llama-b13852-bin-win-vulkan-x64.zip', 'l.zip')
zipfile.ZipFile('l.zip').extractall('llama')
import skimage.data as sk
def photo(name): return Image.fromarray(getattr(sk, name)())
def screen(name): return Image.open(name + '-1.png').convert('RGB')
CASES = [
 (photo('chelsea'), 'Cosa vedi?', r'gatt'), (photo('coffee'), 'Cosa vedi?', r'caff|tazz'), (photo('astronaut'), 'Cosa vedi?', r'astronaut|tuta'),
 (screen('errore'), 'Che problema c’è?', r'(?=.*(apert|in uso|altro programma))'), (screen('errore'), 'Qual è il codice di errore?', r'0x80070020'),
 (screen('tabella'), 'Qual è il saldo di marzo?', r'734[.,]20'), (screen('tabella'), 'In quale mese le uscite sono più alte?', r'febbraio'),
 (screen('scuro'), 'Chi mi ha scritto per la cucina?', r'marta|bianchi'), (screen('impostazioni'), 'La luce notturna è attiva?', r'disattiv|non è attiv|^no'),
 (screen('terminale'), 'Perché la compilazione non è riuscita?', r'conteggio'),
 (screen('fattura'), 'Quanto è l’IVA?', r'30[.,]99'), (screen('fattura'), 'Quante cartucce sono state comprate?', r'\b(3|tre)\b'),
 (screen('accesso'), 'Perché non riesco a entrare?', r'password'), (screen('english'), 'Perché l’aggiornamento non è riuscito?', r'spazio'), (screen('articolo'), 'Di cosa parla?', r'botteg|negoz|comuni|attività|città'),
]
from rapidocr import RapidOCR
import numpy as np
reader = RapidOCR(params={'Global.use_cls': False, 'Global.log_level': 'critical'})
def hint(image):  # What Lucy's own reader finds, given to the model beside the picture.
    lines = [t for t, p in zip(reader(np.array(image)[:, :, ::-1]).txts or [], reader(np.array(image)[:, :, ::-1]).scores or []) if len(t) > 1]
    return 'Testo letto nell’immagine:\n' + '\n'.join(lines)[:1500] + '\n\n' if lines else ''
hints = [hint(c[0]) for c in CASES]
for limit in (0, 256, 257):
    args = ['llama/llama-server.exe', '-m', model, '--mmproj', eye, '-c', '4096', '--port', '8099', '--host', '127.0.0.1', '-t', '4', '--reasoning-budget', '0'] + (['--image-max-tokens', '256'] if limit else [])
    server = subprocess.Popen(args, stdout=open(f'{which}-{limit}.log', 'w'), stderr=subprocess.STDOUT)
    start = time.time()
    while True:
        try: urllib.request.urlopen('http://127.0.0.1:8099/health'); break
        except Exception:
            if server.poll() is not None or time.time() - start > 180: print(open(f'{which}-{limit}.log').read()[-1500:]); sys.exit(1)
            time.sleep(1)
    good = 0; times = []
    for (image, question, want), extra in zip(CASES, hints):
        image.thumbnail((1024, 1024)); b = io.BytesIO(); image.save(b, 'PNG')
        body = {'messages': [{'role': 'system', 'content': 'Sei Lucy. Rispondi in italiano, con una o due frasi brevi, solo su ciò che si vede.'}, {'role': 'user', 'content': [
            {'type': 'image_url', 'image_url': {'url': 'data:image/png;base64,' + base64.b64encode(b.getvalue()).decode()}}, {'type': 'text', 'text': (extra if limit == 257 else '') + question}]}],
            'max_tokens': 90, 'temperature': 0, 'chat_template_kwargs': {'enable_thinking': False}}
        t = time.time()
        r = json.load(urllib.request.urlopen(urllib.request.Request('http://127.0.0.1:8099/v1/chat/completions', json.dumps(body).encode(), {'Content-Type': 'application/json'}), timeout=300))
        times.append(time.time() - t); text = r['choices'][0]['message']['content'] or ''
        ok = bool(re.search(want, text.lower())); good += ok
        print(f'  {"ok " if ok else "NO "} {times[-1]:.0f}s {question} -> {text!r}', flush=True)
    memory = psutil.Process(server.pid).memory_info().peak_wset >> 20
    print(f'LAB see {which} {'default tokens' if not limit else '256 tokens' if limit == 256 else '256 tokens and the text read'}: right {good}/{len(CASES)}, {sum(times) / len(times):.0f} s an answer, peak {memory} MB, download {sum(os.path.getsize(f) for f in (model, eye)) >> 20} MB', flush=True)
    server.kill(); server.wait()
