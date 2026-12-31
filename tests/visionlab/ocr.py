import asyncio, os, subprocess, sys, time, unicodedata
import numpy as np, psutil
from PIL import Image
from pages import PAGES, page, lines
def distance(a, b):
    row = list(range(len(b) + 1))
    for i, x in enumerate(a, 1):
        corner, row[0] = row[0], i
        for j, y in enumerate(b, 1): corner, row[j] = row[j], min(row[j] + 1, row[j - 1] + 1, corner + (x != y))
    return row[-1]
def clean(t): return ' '.join(unicodedata.normalize('NFC', t).replace('’', "'").split())
def inside(ref, text):  # Edits needed to find ref anywhere in the text that was read.
    row = [0] * (len(text) + 1)
    for i, x in enumerate(ref, 1):
        corner, row[0] = row[0], i
        for j, y in enumerate(text, 1): corner, row[j] = row[j], min(row[j] + 1, row[j - 1] + 1, corner + (x != y))
    return min(row)
edge = next(p for p in (r'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe', r'C:\Program Files\Microsoft\Edge\Application\msedge.exe') if os.path.exists(p))
shots = []
for scale in (1, 1.5):
    for name in PAGES:
        source, target = os.path.abspath(name + '.html'), os.path.abspath(f'{name}-{scale}.png')
        open(source, 'w', encoding='utf-8').write(page(name))
        subprocess.run([edge, '--headless=new', '--disable-gpu', '--hide-scrollbars', f'--force-device-scale-factor={scale}', '--window-size=860,560', '--screenshot=' + target, 'file:///' + source], timeout=60, capture_output=True)
        shots.append((name, scale, Image.open(target).convert('RGB')))
from winrt.windows.media.ocr import OcrEngine
from winrt.windows.graphics.imaging import SoftwareBitmap, BitmapPixelFormat
from winrt.windows.globalization import Language
from winrt.windows.storage.streams import DataWriter
print('Windows OCR languages:', [l.language_tag for l in OcrEngine.available_recognizer_languages])
engine = OcrEngine.try_create_from_language(Language('it-IT')) or OcrEngine.try_create_from_language(Language('en-US'))
def windows(image, zoom):
    if zoom != 1: image = image.resize((int(image.width * zoom), int(image.height * zoom)), Image.BICUBIC)
    w = DataWriter(); w.write_bytes(image.convert('RGBA').tobytes('raw', 'BGRA'))
    bitmap = SoftwareBitmap.create_copy_from_buffer(w.detach_buffer(), BitmapPixelFormat.BGRA8, image.width, image.height)
    async def go(): return await engine.recognize_async(bitmap)
    return [l.text for l in asyncio.run(go()).lines]
from rapidocr import RapidOCR
import logging; logging.disable(logging.CRITICAL)
def rss(): return psutil.Process().memory_info().rss >> 20
before = rss()
small = RapidOCR(params={'Global.use_cls': False, 'Global.log_level': 'critical', 'EngineConfig.onnxruntime.intra_op_num_threads': 2})
def paddle(image, zoom):
    if zoom != 1: image = image.resize((int(image.width * zoom), int(image.height * zoom)), Image.BICUBIC)
    r = small(np.array(image)[:, :, ::-1]); return list(r.txts or [])
def run(title, read, zoom):
    for scale in (1, 1.5):
        exact = total = wrong = chars = 0; spent = 0; bad = []
        for name, s, image in shots:
            if s != scale: continue
            start = time.time(); got = [clean(t) for t in read(image, zoom)]; spent += time.time() - start
            text = ' '.join(got)
            for ref in map(clean, lines(name)):
                e = inside(ref, text); total += 1; exact += e == 0; wrong += e; chars += len(ref)
                if e: bad.append(ref)
        print(f'LAB ocr {title} zoom {zoom} screen {scale}: lines read exactly {exact}/{total}, wrong characters {100 * wrong / chars:.1f}%, {spent / len(PAGES):.2f} s a screen', bad[:5], flush=True)
for zoom in (1, 2): run('Windows', windows, zoom)
for zoom in (1, 2): run('PP-OCRv6 small', paddle, zoom)
print('LAB ocr PP-OCRv6 small memory +%d MB' % (rss() - before))
