import json, urllib.request
def get(u): return json.load(urllib.request.urlopen(urllib.request.Request(u, headers={'User-Agent': 'lab'})))
for q in ['parakeet-tdt-0.6b-ultra', 'sherpa-onnx-supertonic-3', 'supertonic-3-tts-int8', 'PP-OCRv6_small_rec_onnx', 'PP-OCRv6_small_det_onnx', 'PP-OCRv6_tiny_rec_onnx', 'Qwen3.5-2B-GGUF', 'LFM3-VL-2B-GGUF', 'MiniCPM-V-4.6-gguf']:
    print('==', q)
    for m in get('https://huggingface.co/api/models?limit=12&search=' + q):
        if not any(o in m['id'].lower() for o in ('csukuangfj', 'k2-fsa', 'paddle', 'unsloth', 'liquid', 'openbmb', 'supertone')): print('  .', m['id']); continue
        d = get('https://huggingface.co/api/models/' + m['id'] + '?blobs=true')
        print('  *', m['id'], d['sha'], d.get('cardData', {}).get('license'))
        for s in d['siblings']:
            if s.get('size', 0) > 5000: print('      ', s['rfilename'], s['size'], (s.get('lfs') or {}).get('sha256', ''))
