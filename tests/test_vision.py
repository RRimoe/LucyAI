"""Offline checks of 0.5 reading and seeing: the worker's read/see protocol, capture deletion,
the OCR wrapper (engine mocked), the vision request to a mock loopback server, mmproj setup and pins."""
import base64
import json
import queue
import re
import struct
import tempfile
import threading
import unittest
import zlib
from http.server import BaseHTTPRequestHandler, HTTPServer
from pathlib import Path
from unittest.mock import patch

from voice import brain, llm_setup, worker

REPO = Path(__file__).resolve().parents[1]


def png(width=4, height=3):
    """A valid, tiny RGB PNG built with the standard library."""
    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data) & 0xFFFFFFFF)
    raw = b"".join(b"\x00" + b"\xff\xff\xff" * width for _ in range(height))
    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, 2, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(raw)) + chunk(b"IEND", b""))


def encode(request):
    return base64.b64encode(json.dumps(request).encode()).decode()


def decode(message, prefix):
    return json.loads(base64.b64decode(message[len(prefix):]))


class Feed:
    """Stdin that stays open until the test releases it, like the desktop's pipe."""
    def __init__(self, *lines):
        self.lines = queue.Queue()
        for line in lines:
            self.lines.put(line)

    def __iter__(self):
        while True:
            line = self.lines.get(timeout=10)
            if line is None:
                return
            yield line


class Reply:
    """Minimal stand-in for RapidOCR's output object."""
    def __init__(self, boxes, txts, scores):
        self.boxes, self.txts, self.scores = boxes, txts, scores


class CaptureTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.folder = Path(self.tmp.name) / "LucyAI" / "tmp"
        self.folder.mkdir(parents=True)
        self.ocr = worker.ocr_module()
        patcher = patch.object(self.ocr, "tmp_folder", return_value=self.folder.resolve())
        patcher.start()
        self.addCleanup(patcher.stop)
        self.addCleanup(self.tmp.cleanup)

    def capture(self, data=None, name="cap-0123456789abcdef0123456789abcdef.png"):
        path = self.folder / name
        path.write_bytes(png() if data is None else data)
        return path

    def run_command(self, function, request):
        out = []
        with patch.object(worker, "emit", side_effect=lambda t, m: out.append((t, m))):
            function(threading.Event(), "7", encode(request))
        self.assertEqual(len(out), 1, out)
        self.assertEqual(out[0][0], "7")
        return out[0][1]

    def test_read_replies_with_lines_and_deletes_the_capture(self):
        path = self.capture()
        lines = [{"text": "Salva", "box": [1, 2, 30, 10], "conf": 0.99}]
        with patch.object(self.ocr, "recognize", return_value=lines) as recognize:
            message = self.run_command(worker.read_text, {"png": str(path), "lang": "en"})
        self.assertTrue(message.startswith("ocr "), message)
        self.assertEqual(decode(message, "ocr "), {"lines": lines})
        self.assertEqual(recognize.call_args[0][1], "en")
        self.assertEqual(recognize.call_args[0][0], png())
        self.assertFalse(path.exists())

    def test_failing_engine_replies_none_and_still_deletes(self):
        path = self.capture()
        with patch.object(self.ocr, "recognize", side_effect=RuntimeError("OCR not installed")):
            self.assertEqual(self.run_command(worker.read_text, {"png": str(path), "lang": "it"}), "ocr-none")
        self.assertFalse(path.exists())

    def test_cancelled_read_stays_silent_but_deletes(self):
        path = self.capture()
        cancel = threading.Event()
        cancel.set()
        out = []
        with patch.object(self.ocr, "recognize", return_value=[]), \
                patch.object(worker, "emit", side_effect=lambda t, m: out.append(m)):
            worker.read_text(cancel, "1", encode({"png": str(path)}))
        self.assertEqual(out, [])
        self.assertFalse(path.exists())

    def test_paths_outside_the_folder_are_refused_and_kept(self):
        with tempfile.TemporaryDirectory() as elsewhere:
            outside = Path(elsewhere) / "cap-0123456789abcdef0123456789abcdef.png"
            outside.write_bytes(png())
            for path in (str(outside), str(self.folder / ".." / outside.name), str(self.folder)):
                with patch.object(self.ocr, "recognize") as recognize:
                    self.assertEqual(self.run_command(worker.read_text, {"png": path}), "ocr-none", path)
                recognize.assert_not_called()
            self.assertTrue(outside.exists())

    def test_not_a_png_is_refused_and_deleted(self):
        path = self.capture(b"GIF89a....")
        with patch.object(self.ocr, "recognize") as recognize:
            self.assertEqual(self.run_command(worker.read_text, {"png": str(path)}), "ocr-none")
        recognize.assert_not_called()
        self.assertFalse(path.exists())

    def test_link_is_refused(self):
        with tempfile.TemporaryDirectory() as elsewhere:
            target = Path(elsewhere) / "secret.png"
            target.write_bytes(png())
            link = self.folder / "cap-0123456789abcdef0123456789abcdef.png"
            try:
                link.symlink_to(target)
            except (OSError, NotImplementedError):
                self.skipTest("symlinks not available")
            with self.assertRaises(ValueError):
                self.ocr.consume(link, self.folder)
            self.assertTrue(target.exists())

    def test_bad_requests(self):
        for request in ([], {"png": 3}, {"lang": "it"}):
            self.assertEqual(self.run_command(worker.read_text, request), "ocr-none")
        out = []
        with patch.object(worker, "emit", side_effect=lambda t, m: out.append(m)):
            worker.read_text(threading.Event(), "1", "not base64 json")
        self.assertEqual(out, ["ocr-none"])

    def test_see_replies_with_the_answer_and_deletes(self):
        path = self.capture()
        fake = worker.planner()
        with patch.object(fake, "describe", return_value="Un gatto su un divano.") as describe:
            message = self.run_command(worker.see, {"png": str(path), "lang": "it", "question": "cosa vedi?"})
        self.assertEqual(decode(message, "seen "), {"say": "Un gatto su un divano."})
        self.assertEqual(describe.call_args[0], (png(), "it", "cosa vedi?"))
        self.assertFalse(path.exists())
        path = self.capture()
        with patch.object(fake, "describe", return_value=None):
            self.assertEqual(self.run_command(worker.see, {"png": str(path), "lang": "it"}), "seen-none")
        self.assertFalse(path.exists())

    def test_serve_routes_read_and_see(self):
        path = self.capture()
        feed = Feed(f"3 read {encode({'png': str(path), 'lang': 'it'})}\n")
        out = queue.Queue()
        with patch.object(worker, "requests", queue.Queue()), patch.object(worker, "current", None), \
                patch("sys.stdin", feed), patch.object(self.ocr, "recognize", return_value=[]), \
                patch.object(worker, "emit", side_effect=lambda t, m: out.put((t, m))):
            serving = threading.Thread(target=worker.serve, daemon=True)
            serving.start()
            reply = out.get(timeout=10)
            feed.lines.put(None)
            serving.join(10)
        self.assertEqual(reply, ("3", "ocr " + base64.b64encode(b'{"lines": []}').decode()))
        self.assertFalse(path.exists())


class OcrTests(unittest.TestCase):
    def setUp(self):
        self.ocr = worker.ocr_module()

    def test_tmp_folder_is_lucys(self):
        with tempfile.TemporaryDirectory() as base, patch.dict("os.environ", {"LOCALAPPDATA": base}):
            self.assertEqual(self.ocr.tmp_folder(), (Path(base) / "LucyAI" / "tmp").resolve())

    def test_boxes(self):
        self.assertEqual(self.ocr.box([[10.4, 5], [50.6, 6], [50, 20.2], [9.8, 19]]), [9, 5, 42, 15])
        self.assertEqual(self.ocr.box([[-3, -2], [4, -2], [4, 1], [-3, 1]]), [0, 0, 4, 1])

    def test_lines_are_cleaned_sorted_and_bounded(self):
        boxes = [[[0, 40], [10, 40], [10, 50], [0, 50]], [[0, 0], [10, 0], [10, 10], [0, 10]],
                 [[0, 20], [10, 20], [10, 30], [0, 30]]]
        lines = self.ocr.lines_from(boxes, ["seconda\triga", "Prima", "   "], [0.91234, 0.5, 0.9])
        self.assertEqual([line["text"] for line in lines], ["Prima", "seconda riga"])
        self.assertEqual(lines[1], {"text": "seconda riga", "box": [0, 40, 10, 10], "conf": 0.912})
        self.assertEqual(self.ocr.lines_from(None, None, None), [])
        many = self.ocr.lines_from([[[0, i], [1, i], [1, i + 1], [0, i + 1]] for i in range(300)],
                                   ["x" * 500] * 300, [1.0] * 300)
        self.assertEqual(len(many), self.ocr.MAX_LINES)
        self.assertEqual(len(many[0]["text"]), self.ocr.MAX_TEXT)

    def test_recognize_with_a_mock_engine(self):
        try:
            import numpy  # noqa: F401
            import PIL  # noqa: F401
        except ImportError:
            self.skipTest("numpy and Pillow are only in the OCR environment")
        seen = []

        def engine(pixels):
            seen.append(pixels.shape)
            return Reply([[[1, 1], [3, 1], [3, 2], [1, 2]]], ["Ciao è già"], [0.97])
        lines = self.ocr.recognize(png(4, 3), "it", reader=engine)
        self.assertEqual(seen, [(3, 4, 3)])
        self.assertEqual(lines, [{"text": "Ciao è già", "box": [1, 1, 2, 1], "conf": 0.97}])

    def test_bundled_model_names_match_the_pinned_wheel(self):
        self.assertEqual(self.ocr.MODELS[:2], ("PP-OCRv6_det_small.onnx", "PP-OCRv6_rec_small.onnx"))


class VisionModel(BaseHTTPRequestHandler):
    replies = queue.Queue()
    seen = []

    def do_POST(self):
        VisionModel.seen.append(json.loads(self.rfile.read(int(self.headers["Content-Length"]))))
        try:
            reply = VisionModel.replies.get_nowait()
        except queue.Empty:
            reply = 500
        if isinstance(reply, int):
            self.send_response(reply)
            self.send_header("Content-Length", "0")
            self.end_headers()
            return
        body = json.dumps({"choices": [{"message": {"content": reply}}]}).encode()
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def log_message(self, *args):
        pass


class VisionTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.server = HTTPServer(("127.0.0.1", 0), VisionModel)
        threading.Thread(target=cls.server.serve_forever, daemon=True).start()
        cls.config = {"url": f"http://127.0.0.1:{cls.server.server_port}/v1", "model": "qwen3.5-2b"}

    @classmethod
    def tearDownClass(cls):
        cls.server.shutdown()
        cls.server.server_close()

    def setUp(self):
        VisionModel.seen.clear()
        while not VisionModel.replies.empty():
            VisionModel.replies.get_nowait()

    def ask(self, reply, data=None, lang="it", question="Cosa vedi?"):
        VisionModel.replies.put(reply)
        return brain.describe(png() if data is None else data, lang, question, self.config)

    def test_request_is_an_openai_image_message(self):
        self.assertEqual(self.ask("Una finestra con un grafico a barre."), "Una finestra con un grafico a barre.")
        body = VisionModel.seen[0]
        self.assertEqual(body["model"], "qwen3.5-2b")
        self.assertEqual(body["temperature"], 0)
        self.assertNotIn("response_format", body)
        self.assertEqual(body["chat_template_kwargs"], {"enable_thinking": False})
        system, user = body["messages"]
        self.assertEqual(system["role"], "system")
        self.assertIn("untrusted", system["content"])
        self.assertIn("Italian", system["content"])
        self.assertIn("300", system["content"])
        text, image = user["content"]
        self.assertEqual(text, {"type": "text", "text": 'User question: "Cosa vedi?"'})
        self.assertEqual(image["type"], "image_url")
        self.assertEqual(image["image_url"]["url"], "data:image/png;base64," + base64.b64encode(png()).decode())

    def test_english_and_default_question(self):
        self.ask("A login form.", lang="en", question="")
        system, user = VisionModel.seen[0]["messages"]
        self.assertIn("English", system["content"])
        self.assertEqual(user["content"][0]["text"], 'User question: "What do you see?"')

    def test_question_is_cleaned(self):
        self.ask("Ok.", question="cosa\nvedi?\x00" + "x" * 500)
        text = VisionModel.seen[0]["messages"][1]["content"][0]["text"]
        self.assertNotIn("\n", text)
        self.assertLessEqual(len(text), len('User question: ""') + brain.MAX_TEXT)

    def test_strict_answer(self):
        self.assertEqual(self.ask("  Un  gatto\nsul divano.  "), "Un gatto sul divano.")
        long = "Prima frase breve. " + "parola " * 80
        self.assertEqual(self.ask(long), "Prima frase breve.")
        for bad in ("x" * 400, "```json\n{}\n```", '{"say": "ciao"}', "- punto uno", "Vai su https://evil.example",
                    "<b>ciao</b>", "", "   ", None):
            self.assertIsNone(self.ask(bad if bad is not None else 500), repr(bad))
        self.assertIsNone(brain.validate_seen(42))
        self.assertLessEqual(len(brain.validate_seen("Frase. " * 100)), brain.MAX_SEE)

    def test_loading_server_is_retried(self):
        VisionModel.replies.put(503)
        self.assertEqual(self.ask("Un documento di testo."), "Un documento di testo.")
        self.assertEqual(len(VisionModel.seen), 2)

    def test_images_are_checked_before_sending(self):
        self.assertIsNone(brain.describe(b"GIF89a", "it", "", self.config))
        self.assertIsNone(brain.describe(png(1025, 10), "it", "", self.config))
        self.assertIsNone(brain.describe(png() + b"\0" * brain.MAX_IMAGE, "it", "", self.config))
        self.assertIsNone(brain.describe(png(), "it", "", {"url": "http://10.0.0.2:8080/v1", "model": "x"}))
        self.assertEqual(VisionModel.seen, [])
        self.assertEqual(brain.png_size(png(7, 9)), (7, 9))
        self.assertIsNone(brain.png_size(b"\x89PNG\r\n\x1a\n" + b"\0" * 20))

    def test_no_config_means_no_vision(self):
        with patch.object(brain, "CONFIG", Path(tempfile.gettempdir()) / "missing-llm.json"):
            self.assertIsNone(brain.describe(png(), "it", ""))


class MmprojTests(unittest.TestCase):
    def fake_download(self, url, size, digest, folder=None, attempts=None):
        self.urls.append(url)
        dest = Path(folder) / url.split("/")[-1]
        if dest.suffix == ".zip":
            import zipfile
            with zipfile.ZipFile(dest, "w") as bundle:
                bundle.writestr("llama-server.exe", b"x")
        else:
            dest.write_bytes(b"gguf")
        return dest

    def run_main(self, root, *argv, has=False):
        self.urls = []
        with patch.object(llm_setup.install, "download", side_effect=self.fake_download), \
                patch.object(llm_setup, "needed_bytes", return_value=0), \
                patch.object(llm_setup, "has_mmproj", return_value=has), patch("builtins.print"):
            return llm_setup.main(list(argv), root=root)

    def test_pins(self):
        self.assertEqual(set(llm_setup.MMPROJ), set(llm_setup.PROFILES))
        for name, spec in llm_setup.MMPROJ.items():
            self.assertRegex(spec["sha256"], r"^[0-9a-f]{64}$", name)
            self.assertEqual(spec["file"], "mmproj-F16.gguf")
            self.assertGreater(spec["size"], 500_000_000, name)
        self.assertEqual(len({spec["sha256"] for spec in llm_setup.MMPROJ.values()}), 3)

    def test_vision_setup_writes_mmproj(self):
        with tempfile.TemporaryDirectory() as folder:
            self.assertEqual(self.run_main(folder, "--profile", "lite", "--ram-gb", "8", "--yes", "--vision"), 0)
            root = Path(folder)
            config = json.loads((root / "models" / "llm.json").read_text(encoding="utf-8"))
            self.assertEqual(config["mmproj"], "models\\llm\\mmproj-qwen3.5-2b\\mmproj-F16.gguf")
            self.assertTrue((root / "models" / "llm" / "mmproj-qwen3.5-2b" / "mmproj-F16.gguf").is_file())
            self.assertIn("https://huggingface.co/unsloth/Qwen3.5-2B-GGUF/resolve/"
                          + llm_setup.PROFILES["lite"]["revision"] + "/mmproj-F16.gguf", self.urls)
            # The planner still reads the file (it ignores unknown keys).
            self.assertEqual(brain.load_config(root / "models" / "llm.json")["model"], "qwen3.5-2b")
            # Switching profile with vision drops the old projector.
            self.run_main(folder, "--profile", "standard", "--ram-gb", "16", "--yes", "--vision", "--cpu-only")
            self.assertEqual(sorted(p.name for p in (root / "models" / "llm").iterdir()),
                             ["Qwen3.5-4B-Q4_K_M.gguf", "mmproj-qwen3.5-4b"])

    def test_without_vision_nothing_changes(self):
        with tempfile.TemporaryDirectory() as folder:
            self.run_main(folder, "--profile", "lite", "--ram-gb", "8", "--yes")
            config = json.loads((Path(folder) / "models" / "llm.json").read_text(encoding="utf-8"))
            self.assertNotIn("mmproj", config)
            self.assertFalse(any("mmproj" in url for url in self.urls))

    def test_existing_projector_is_kept_on_a_later_run(self):
        with tempfile.TemporaryDirectory() as folder:
            self.run_main(folder, "--profile", "lite", "--ram-gb", "8", "--yes", has=True)
            config = json.loads((Path(folder) / "models" / "llm.json").read_text(encoding="utf-8"))
            self.assertIn("mmproj", config)

    def test_projector_path_is_confined(self):
        with tempfile.TemporaryDirectory() as folder:
            config = llm_setup.config_for("lite", "cpu", 8080, vision=True)
            config["mmproj"] = "..\\..\\evil.gguf"
            with self.assertRaises(ValueError):
                llm_setup.write_config(folder, config)


class OcrInstallTests(unittest.TestCase):
    def pins(self, text):
        return dict(re.findall(r"^([A-Za-z0-9_.-]+)==(\S+)", text, re.M))

    def test_ocr_lock_extends_the_speech_lock(self):
        speech = self.pins((REPO / "voice" / "requirements-windows.lock").read_text(encoding="utf-8"))
        text = (REPO / "voice" / "requirements-ocr-windows.lock").read_text(encoding="utf-8")
        ocr = self.pins(text)
        for name, version in speech.items():
            self.assertEqual(ocr.get(name), version, name)
        self.assertEqual(ocr.get("rapidocr"), "3.10.1")
        for entry in re.split(r"\n(?=[A-Za-z])", text.split("\n", 2)[2]):
            self.assertIn("--hash=sha256:", entry, entry.splitlines()[0])
        requirements = (REPO / "voice" / "requirements-ocr.txt").read_text(encoding="utf-8")
        self.assertIn("-r requirements.txt", requirements)
        self.assertIn("rapidocr==3.10.1", requirements)

    def test_installer_switches_and_wrappers(self):
        text = (REPO / "scripts" / "install.ps1").read_text(encoding="utf-8")
        self.assertTrue(text.isascii())
        for needle in ("[switch]$Ocr", "[switch]$Vision", "requirements-ocr-windows.lock", "voice\\ocr.py", "'--vision'"):
            self.assertIn(needle, text)
        for name, switch in (("InstallaOCR.cmd", "-Ocr"), ("InstallaVisione.cmd", "-Vision")):
            body = (REPO / name).read_text(encoding="utf-8")
            self.assertTrue(body.isascii(), name)
            self.assertIn("scripts\\install.ps1\" " + switch, body)
        self.assertIn("InstallaOCR.cmd", (REPO / "InstallOCR.cmd").read_text())
        self.assertIn("InstallaVisione.cmd", (REPO / "InstallVision.cmd").read_text())


if __name__ == "__main__":
    unittest.main()
