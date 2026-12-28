"""Local, suggestion-only multilingual encoder. Only --install uses the network."""
import base64
import functools
import importlib.util
import json
import math
import os
from pathlib import Path
import re
import sys

ROOT = Path(__file__).resolve().parents[1]
MODELS = ROOT / "models" / "decision"
BASE = ("https://huggingface.co/Xenova/paraphrase-multilingual-MiniLM-L12-v2/"
        "resolve/2c4055b12046f11709e9df2c122e59ffbdc2f900/")
FILES = {
    "tokenizer.json": (17_082_913, "b60b6b43406a48bf3638526314f3d232d97058bc93472ff2de930d43686fa441"),
    "onnx/model_quantized.onnx": (118_308_126, "66fc00f5f29afcaff34092e1bdd20008ca3918265a82fb9695a551e510cc4ebc"),
}


def setup():
    spec = importlib.util.spec_from_file_location("lucy_install", Path(__file__).with_name("install.py"))
    installer = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(installer)
    MODELS.mkdir(parents=True, exist_ok=True)
    ready = MODELS / "ready"
    ready.unlink(missing_ok=True)
    for name, (size, digest) in FILES.items():
        installer.download(BASE + name, size, digest, MODELS)
    engine = Encoder()
    if rank({"text": "help", "options": [["help", "aiuto", "help"]]}, engine)[0][1] < .99:
        raise ValueError("encoder self-test")
    ready.write_text("minilm-v1", encoding="ascii")


class Encoder:
    def __init__(self):
        # tokenizers is installed separately from the speech lock. No hub client is needed.
        sys.path.insert(0, str(ROOT / "tools" / "decision"))
        os.environ["TOKENIZERS_PARALLELISM"] = "false"
        import onnxruntime as ort
        from tokenizers import Tokenizer
        self.tokenizer = Tokenizer.from_file(str(MODELS / "tokenizer.json"))
        opts = ort.SessionOptions()
        opts.intra_op_num_threads = 2
        opts.inter_op_num_threads = 1
        self.session = ort.InferenceSession(str(MODELS / "model_quantized.onnx"), opts,
                                            providers=["CPUExecutionProvider"])

    def encode(self, text):
        import numpy as np
        item = self.tokenizer.encode(text)
        if len(item.ids) > 96:
            raise ValueError("too long")
        inputs = {"input_ids": item.ids, "attention_mask": item.attention_mask,
                  "token_type_ids": item.type_ids}
        output = self.session.run(None, {k: np.asarray([v], dtype=np.int64) for k, v in inputs.items()})
        # Single unpadded sentence, all tokens attended. Mean pooling, then L2 normalization.
        embedding = output[0][0].mean(axis=0)
        norm = np.linalg.norm(embedding)
        if not math.isfinite(norm) or norm <= 0:
            raise ValueError("bad embedding")
        return embedding / norm

    @functools.lru_cache(maxsize=128)
    def example(self, text):
        return self.encode(text)  # cache only trusted catalog phrases, never the user's query


def rank(request, encoder):
    text, options = request["text"], request["options"]
    if not isinstance(text, str) or not text.strip() or len(text) > 160:
        raise ValueError("bad query")
    if not isinstance(options, list) or not 1 <= len(options) <= 6:
        raise ValueError("bad list")
    scores = {}
    query = encoder.encode(text)
    for entry in options:
        if not isinstance(entry, list) or len(entry) != 3:
            raise ValueError("bad option")
        key, *examples = entry
        if key in scores or not re.fullmatch(r"[a-z][a-z.-]{0,39}", key):
            raise ValueError("bad id")
        if not all(isinstance(s, str) and 0 < len(s) <= 128 for s in examples):
            raise ValueError("bad examples")
        similarities = [float(query @ encoder.example(s)) for s in examples]
        if not all(map(math.isfinite, similarities)):
            raise ValueError("bad score")
        score = max(similarities)
        scores[key] = max(-1., min(1., score))
    return sorted(scores.items(), key=lambda pair: -pair[1])


def serve(stream, engine):
    for line in stream:
        try:
            if len(line) > 16384:
                raise ValueError("large request")
            request = json.loads(base64.b64decode(line.strip(), validate=True))
            result = rank(request, engine)
        except Exception:
            result = []
        print(json.dumps(result, allow_nan=False), flush=True)


if __name__ == "__main__":
    if sys.argv[1:] == ["--install"]:
        setup()
    elif sys.argv[1:] == []:
        serve(sys.stdin.buffer, Encoder())
    else:
        sys.exit(2)
