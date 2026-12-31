# FLEURS (Google, CC-BY-4.0): word errors, speed and memory of today's model and the candidates on the same machine.
import glob, io, os, re, sys, tarfile, time, unicodedata, urllib.request
import numpy as np, psutil, sherpa_onnx, soundfile as sf
lang, part = sys.argv[1], int(sys.argv[2])
base = f'https://huggingface.co/datasets/google/fleurs/resolve/main/data/{lang}/'
refs = {l.split('\t')[1]: l.split('\t')[2] for l in urllib.request.urlopen(base + 'test.tsv').read().decode().splitlines()}
clips = []
with urllib.request.urlopen(base + 'audio/test.tar.gz') as web, tarfile.open(fileobj=web, mode='r|gz') as tar:
    n = 0
    for m in tar:
        if not m.isfile() or not m.name.endswith('.wav'): continue
        n += 1
        if (n - 1) // 100 < part: continue
        if (n - 1) // 100 > part: break
        a, rate = sf.read(io.BytesIO(tar.extractfile(m).read()), dtype='float32')
        assert rate == 16000
        clips.append((refs[os.path.basename(m.name)], a))
def norm(t): return re.sub(r'[^\w]+', ' ', unicodedata.normalize('NFC', t.lower())).split()
def errors(a, b):
    row = list(range(len(b) + 1))
    for i, x in enumerate(a, 1):
        corner, row[0] = row[0], i
        for j, y in enumerate(b, 1): corner, row[j] = row[j], min(row[j] + 1, row[j - 1] + 1, corner + (x != y))
    return row[-1]
def rss(): return psutil.Process().memory_info().rss >> 20
seconds = sum(len(a) for _, a in clips) / 16000
HOT = 'Continua/Cerca/Leggi/Salva/Avanti/Indietro/Aiuto/Grazie/Basta/Conferma/Pausa/Apri/Chiudi/Annulla/Va bene/Scrivi/Stop/Ferma/Invia'
for name, beam in [('v3', False), ('ultra', False), ('ultra', True), ('redux', False), ('v3', False), ('ultra', False)]:
    d = f'sherpa-onnx-nemo-parakeet-tdt-0.6b-{name}-int8'
    if not os.path.isdir(d):
        with urllib.request.urlopen(f'https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/{d}.tar.bz2') as web, tarfile.open(fileobj=web, mode='r|bz2') as tar: tar.extractall('.')
    more = dict(decoding_method='modified_beam_search', hotwords_score=1.5, modeling_unit='bpe', bpe_vocab=d + '/bpe.vocab') if beam else {}
    before = rss()
    r = sherpa_onnx.OfflineRecognizer.from_transducer(encoder=d + '/encoder.int8.onnx', decoder=d + '/decoder.int8.onnx', joiner=d + '/joiner.int8.onnx', tokens=d + '/tokens.txt', model_type='nemo_transducer', num_threads=2, **more)
    wrong = words = 0
    start = time.time()
    for ref, a in clips:
        s = r.create_stream(hotwords=HOT) if beam else r.create_stream()
        s.accept_waveform(16000, np.concatenate([np.zeros(3200, np.float32), a, np.zeros(3200, np.float32)]))
        r.decode_stream(s)
        w = norm(ref); words += len(w); wrong += errors(w, norm(s.result.text))
    spent = time.time() - start
    print(f'LAB {lang} part {part} {name}{" beam+commands" if beam else ""}: word errors {100 * wrong / words:.2f}% ({wrong}/{words}), {seconds / spent:.1f}x real time, +{rss() - before} MB, {len(clips)} clips', flush=True)
    del r
