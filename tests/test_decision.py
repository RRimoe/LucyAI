"""No downloads, microphone, ONNX Runtime or NumPy required by the ordinary CI job."""
import base64
import contextlib
import importlib.util
import io
import json
from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[1]
spec = importlib.util.spec_from_file_location("decision", ROOT / "voice" / "decision.py")
decision = importlib.util.module_from_spec(spec)
spec.loader.exec_module(decision)


class Query:
    def __matmul__(self, vector):
        return vector


class Fake:
    def encode(self, text):
        return Query()

    def example(self, text):
        return {"aiuto": .9, "help": .7, "ora": .4, "time": .5, "invalid": float("nan")}[text]


class DecisionTests(unittest.TestCase):
    def test_best_example_and_order(self):
        options = [["clock", "ora", "time"], ["help", "aiuto", "help"]]
        self.assertEqual(decision.rank({"text": "test", "options": options}, Fake()), [("help", .9), ("clock", .5)])

    def test_bad_options(self):
        choice = ["help", "aiuto", "help"]
        for options in ([], [choice] * 2, [choice] * 7, [choice + ["execute"]],
                        [["help", "help", "invalid"]], [["id\nrun", "aiuto", "help"]]):
            with self.assertRaises(ValueError):
                decision.rank({"text": "test", "options": options}, Fake())

    def test_bad_text(self):
        for text in ("", None, " " * 10, "x" * 161):
            with self.assertRaises(ValueError):
                decision.rank({"text": text, "options": [["help", "help", "aiuto"]]}, Fake())

    def test_one_reply_per_request_and_no_echo(self):
        payload = {"text": "secret query", "options": [["help", "help", "aiuto"]]}
        stream = [b"invalid", b"a" * 16385, base64.b64encode(json.dumps(payload).encode())]
        with contextlib.redirect_stdout(io.StringIO()) as out:
            decision.serve(stream, Fake())
        self.assertEqual([json.loads(s) for s in out.getvalue().splitlines()], [[], [], [["help", .9]]])

    def test_install_is_explicit(self):
        self.assertIn('if /i "%%~a"=="decision" set "part=-Decision"', (ROOT / "Installa.cmd").read_text())
        script = (ROOT / "scripts" / "install.ps1").read_text()
        self.assertIn("requirements-decision-windows.lock", script)
        self.assertIn("if ($Decision)", script)
        self.assertIn("--require-hashes", script)
        for size, digest in decision.FILES.values():
            self.assertGreater(size, 0)
            self.assertRegex(digest, "^[0-9a-f]{64}$")
