"""Optional local OCR fallback for the desktop (install.ps1 -Ocr, InstallaOCR.cmd / InstallOCR.cmd).

Lucy reads screen text first with the OCR built into Windows (Windows.Media.Ocr, in the desktop app);
this module is used only when Windows has no OCR language for Italian or English. It wraps RapidOCR
(ONNX Runtime) with the PP-OCRv6 detection and recognition models that ship inside the ``rapidocr``
wheel (one multilingual Latin model, Italian and English included). The wheel is pinned with
SHA-256 in voice/requirements-ocr-windows.lock, so nothing is downloaded at run time: model paths
are explicit and RapidOCR's own downloader is disabled.

The image arrives as a private temporary PNG written by the desktop; it is deleted right after it is
read, whatever happens (``consume``). Recognized text is returned, never logged.
"""
import importlib.util
import os
from pathlib import Path

MAX_PNG = 16 << 20       # A 4K screen PNG is well below this.
MAX_SIDE = 2600          # Same bound as Windows OCR; larger captures are refused by the desktop.
MAX_LINES = 200
MAX_TEXT = 200
PNG = b"\x89PNG\r\n\x1a\n"
MODELS = ("PP-OCRv6_det_small.onnx", "PP-OCRv6_rec_small.onnx", "ch_ppocr_mobile_v2.0_cls_mobile.onnx")
engine = None


def tmp_folder():
    """%LOCALAPPDATA%\\LucyAI\\tmp: the only folder the desktop writes captures to."""
    base = os.environ.get("LOCALAPPDATA") or str(Path.home())
    return (Path(base) / "LucyAI" / "tmp").resolve()


def consume(path, folder=None):
    """Bytes of a capture PNG inside the private tmp folder; the file is deleted in every case.

    Raises ValueError for a path outside the folder, a link, an oversized file or a non-PNG.
    """
    folder = Path(folder or tmp_folder()).resolve()
    candidate = Path(str(path))
    try:
        if (not candidate.name.endswith(".png") or candidate.is_symlink()
                or candidate.resolve().parent != folder):
            raise ValueError("capture outside the private folder")
        if candidate.stat().st_size > MAX_PNG:
            raise ValueError("capture too large")
        data = candidate.read_bytes()
    finally:
        # Only a file of ours is ever removed: never follow a path the folder does not hold.
        try:
            if candidate.resolve().parent == folder and not candidate.is_symlink():
                candidate.unlink(missing_ok=True)
        except OSError:
            pass
    if not data.startswith(PNG):
        raise ValueError("not a PNG")
    return data


def available():
    return importlib.util.find_spec("rapidocr") is not None


def load():
    """RapidOCR with the bundled models only. Raises if the optional OCR is not installed."""
    global engine
    if engine is None:
        spec = importlib.util.find_spec("rapidocr")
        if spec is None or not spec.origin:
            raise RuntimeError("OCR not installed")
        models = Path(spec.origin).parent / "models"
        det, rec, cls = (models / name for name in MODELS)
        if not (det.is_file() and rec.is_file() and cls.is_file()):
            raise RuntimeError("OCR models missing")
        from rapidocr import RapidOCR
        from rapidocr.utils import download_file

        def refuse(*args, **kwargs):
            raise RuntimeError("RapidOCR tried to download at run time")
        download_file.DownloadFile.run = classmethod(refuse)  # Offline by construction.
        engine = RapidOCR(params={
            "Global.log_level": "error", "Global.use_cls": False,
            "Global.model_root_dir": str(models),
            "Det.model_path": str(det), "Rec.model_path": str(rec), "Cls.model_path": str(cls),
        })
    return engine


def box(points):
    """Axis-aligned [x, y, w, h] (ints, never negative) of a quadrilateral."""
    xs = [float(p[0]) for p in points]
    ys = [float(p[1]) for p in points]
    x, y = max(0, int(min(xs))), max(0, int(min(ys)))
    return [x, y, max(1, int(round(max(xs))) - x), max(1, int(round(max(ys))) - y)]


def clean(text):
    return " ".join("".join(c if c.isprintable() else " " for c in str(text)).split())[:MAX_TEXT]


def lines_from(boxes, texts, scores):
    """RapidOCR output -> [{"text", "box": [x, y, w, h], "conf"}], top to bottom, bounded."""
    lines = []
    if boxes is None or texts is None or scores is None:
        return lines
    for points, text, score in zip(boxes, texts, scores):
        text = clean(text)
        if text:
            lines.append({"text": text, "box": box(points), "conf": round(float(score), 3)})
    lines.sort(key=lambda line: (line["box"][1], line["box"][0]))
    return lines[:MAX_LINES]


def recognize(data, lang="it", reader=None):
    """Lines of text in a PNG (bytes). ``lang`` is accepted for the protocol: the model is multilingual."""
    import numpy as np
    from PIL import Image
    import io
    with Image.open(io.BytesIO(data)) as image:
        if max(image.size) > MAX_SIDE:
            raise ValueError("image too large")
        pixels = np.asarray(image.convert("RGB"))[:, :, ::-1].copy()  # BGR, like OpenCV.
    result = (reader or load())(pixels)
    return lines_from(getattr(result, "boxes", None), getattr(result, "txts", None),
                      getattr(result, "scores", None))


def check(models=None):
    """Installer self-test: the engine loads offline and reads a synthetic image. Writes models/ocr-ready."""
    import io
    import numpy as np
    from PIL import Image
    pixels = np.full((48, 160, 3), 255, dtype=np.uint8)
    pixels[20:28, 20:140] = 0  # A dark bar: enough to run detection end to end.
    buffer = io.BytesIO()
    Image.fromarray(pixels).save(buffer, "PNG")
    lines = recognize(buffer.getvalue(), "it")
    if not isinstance(lines, list):
        raise ValueError("OCR self-test failed")
    folder = Path(models or Path(__file__).resolve().parents[1] / "models")
    folder.mkdir(exist_ok=True)
    (folder / "ocr-ready").write_text("rapidocr", encoding="ascii")
    print("OCR ready / OCR pronto", flush=True)


if __name__ == "__main__":
    import sys
    if "--check" in sys.argv:
        try:
            check()
        except Exception as error:  # Shown by the installer; the text of the screen is never involved.
            print("ERROR / ERRORE:", type(error).__name__, error, file=sys.stderr, flush=True)
            sys.exit(1)
