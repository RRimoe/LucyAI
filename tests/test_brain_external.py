"""Offline checks of the optional external brain (1.0): endpoint rules, key handling, fallback, fields."""
import atexit
import base64
import io
import json
import logging
import os
import queue
import shutil
import socket
import tempfile
import threading
import time
import unittest
from contextlib import redirect_stderr, redirect_stdout
from http.server import BaseHTTPRequestHandler, HTTPServer
from pathlib import Path
from unittest.mock import patch

from voice import brain, worker

# brain.log and brain-speed.json go to a scratch folder, never to the real %LOCALAPPDATA%\LucyAI.
os.environ["LOCALAPPDATA"] = tempfile.mkdtemp(prefix="lucy-test-")
atexit.register(shutil.rmtree, os.environ["LOCALAPPDATA"], True)

KEY = "sk-test-SECRET-1234567890"
REQUEST = {
    "lang": "it", "text": "dov'è il pulsante per esportare?", "app": "WINWORD",
    "elements": [{"id": "e1", "role": "tab", "name": "File"}, {"id": "e2", "role": "button", "name": "Esporta"}],
}
ANSWER = '{"action":"highlight","target":"e2","say":"Eccolo."}'


def handler():
    """A fake OpenAI-compatible server class with its own queue and log."""
    class Server(BaseHTTPRequestHandler):
        replies = queue.Queue()
        seen = []

        def do_POST(self):
            body = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
            Server.seen.append({"body": body, "headers": dict(self.headers), "path": self.path})
            try:
                reply = Server.replies.get_nowait()
            except queue.Empty:
                reply = 500
            if isinstance(reply, tuple):  # (status, error text)
                data = reply[1].encode()
                self.send_response(reply[0])
                self.send_header("Content-Length", str(len(data)))
                self.end_headers()
                self.wfile.write(data)
                return
            if isinstance(reply, int):
                self.send_response(reply)
                self.send_header("Location", "https://example.invalid/steal")
                self.send_header("Content-Length", "0")
                self.end_headers()
                return
            data = json.dumps({"choices": [{"message": {"content": reply}}]}).encode()
            self.send_response(200)
            self.send_header("Content-Type", "application/json")
            self.send_header("Content-Length", str(len(data)))
            self.end_headers()
            self.wfile.write(data)

        def log_message(self, *args):
            pass
    return Server


def closed_port():
    with socket.socket() as probe:
        probe.bind(("127.0.0.1", 0))
        return probe.getsockname()[1]


class ExternalBase(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.Remote, cls.Local = handler(), handler()
        cls.remote = HTTPServer(("127.0.0.1", 0), cls.Remote)
        cls.local = HTTPServer(("127.0.0.1", 0), cls.Local)
        for server in (cls.remote, cls.local):
            threading.Thread(target=server.serve_forever, daemon=True).start()
        cls.remote_url = f"http://127.0.0.1:{cls.remote.server_port}/v1"
        cls.local_url = f"http://127.0.0.1:{cls.local.server_port}/v1"

    @classmethod
    def tearDownClass(cls):
        for server in (cls.remote, cls.local):
            server.shutdown()
            server.server_close()

    def setUp(self):
        brain._COMPAT.clear()
        for side in (self.Remote, self.Local):
            side.seen.clear()
            while not side.replies.empty():
                side.replies.get_nowait()

    def external(self, key=KEY, fallback=True, **extra):
        config = {"url": self.remote_url, "model": "gpt-test", "external": True, **extra}
        if key:
            config["key"] = brain._Secret(key)
        config["fallback"] = {"url": self.local_url, "model": "qwen-local"} if fallback else None
        return config


class EndpointRuleTests(unittest.TestCase):
    def test_https_required_for_remote_hosts(self):
        for url in ("https://api.openai.com/v1", "https://openrouter.ai/api/v1", "https://example.com:8443/v1"):
            self.assertTrue(brain.allowed(url, True), url)
            self.assertFalse(brain.allowed(url, False), url)  # Never for the local model.
        for url in ("http://api.openai.com/v1", "http://192.168.1.10:11434/v1", "http://10.0.0.2/v1",
                    "http://0.0.0.0:11434/v1", "http://127.0.0.1.evil.com/v1"):
            self.assertFalse(brain.allowed(url, True), url)

    def test_loopback_http_allowed(self):
        for url in ("http://127.0.0.1:11434/v1", "http://localhost:1234/v1", "http://[::1]:8080/v1"):
            self.assertTrue(brain.allowed(url, True), url)
            self.assertTrue(brain.allowed(url, False), url)

    def test_other_schemes_and_tricks_refused(self):
        for url in ("file:///etc/passwd", "ftp://example.com/v1", "javascript:alert(1)", "gopher://x",
                    "https://user:pw@example.com/v1", "https://example.com/v1?x=1", "https://example.com/v1#f",
                    "https://exa mple.com/v1", "https://example.com/v1\r\nX: y", "https://", "", None, 42,
                    "https://example.com:99999/v1"):
            self.assertFalse(brain.allowed(url, True), repr(url))


class ConfigTests(unittest.TestCase):
    def write(self, folder, data, key=None):
        (Path(folder) / "brain.json").write_text(json.dumps(data) if not isinstance(data, str) else data,
                                                 encoding="utf-8")
        if key is not None:
            (Path(folder) / "brain.key").write_bytes(b"protected:" + key.encode())

    def test_external_only_when_chosen(self):
        fake = lambda data: data[len(b"protected:"):] if data.startswith(b"protected:") else None
        good = {"mode": "external", "url": "https://api.openai.com/v1/", "model": "gpt-4o-mini",
                "consent": "2026-12-19"}
        with tempfile.TemporaryDirectory() as folder, patch.object(brain, "_unprotect", side_effect=fake):
            self.assertIsNone(brain.load_external(folder))  # No file: local.
            self.write(folder, dict(good, mode="local"), KEY)
            self.assertIsNone(brain.load_external(folder))
            self.write(folder, good, KEY)
            config = brain.load_external(folder)
            self.assertEqual(config["url"], "https://api.openai.com/v1")
            self.assertEqual(config["model"], "gpt-4o-mini")
            self.assertEqual(config["key"].value, KEY)
            self.assertFalse(config["vision"])
            self.assertNotIn(KEY, repr(config))
            self.assertNotIn(KEY, str(config))
            for bad in (dict(good, url="http://api.openai.com/v1"), dict(good, url="file:///c:/x"),
                        dict(good, consent=""), dict(good, model=""), dict(good, model="a\nb"),
                        {k: v for k, v in good.items() if k != "consent"}, "not json", "[1]"):
                self.write(folder, bad)
                self.assertIsNone(brain.load_external(folder), bad)
            self.write(folder, dict(good, url="http://127.0.0.1:11434/v1", vision=True))
            (Path(folder) / "brain.key").unlink()
            config = brain.load_external(folder)
            self.assertNotIn("key", config)  # Ollama without a key: no header.
            self.assertTrue(config["vision"])

    def test_load_config_picks_external_with_local_fallback(self):
        with tempfile.TemporaryDirectory() as folder:
            llm = Path(folder) / "llm.json"
            llm.write_text(json.dumps({"url": "http://127.0.0.1:8081/v1", "model": "q", "ctx": 4096}), encoding="utf-8")
            self.write(folder, {"mode": "external", "url": "http://localhost:1234/v1", "model": "m", "consent": "x"})
            with patch.object(brain, "CONFIG", llm):
                config = brain.load_config(folder=folder)
                self.assertTrue(config["external"])
                self.assertEqual(config["fallback"], {"url": "http://127.0.0.1:8081/v1", "model": "q", "ctx": 4096})
                self.assertEqual(brain.load_config(llm), config["fallback"])  # A path is always the local file.
                with patch.dict(os.environ, {"APPDATA": str(Path(folder) / "none")}):
                    self.assertEqual(brain.load_config(), config["fallback"])

    def test_bad_keys_dropped(self):
        for key in ("", " ", "a b", "x\r\nHost: evil", "é", "k" * 600, None, 5):
            self.assertIsNone(brain.clean_key(key), repr(key))
        self.assertEqual(brain.clean_key("  sk-abc  "), "sk-abc")

    def test_unprotect_outside_windows(self):
        if os.name != "nt":
            self.assertIsNone(brain._unprotect(b"anything"))


class ExternalPlanTests(ExternalBase):
    def test_key_header_only_with_key_and_llama_fields_dropped(self):
        self.Remote.replies.put(ANSWER)
        self.assertEqual(brain.plan(REQUEST, self.external())["target"], "e2")
        sent = self.Remote.seen[0]
        self.assertEqual(sent["headers"].get("Authorization"), "Bearer " + KEY)
        self.assertNotIn("chat_template_kwargs", sent["body"])
        self.assertEqual(sent["body"]["model"], "gpt-test")
        self.assertGreaterEqual(sent["body"]["max_tokens"], brain.EXTERNAL_TOKENS)
        self.assertEqual(brain.last_brain, "external")
        self.assertEqual(self.Local.seen, [])
        self.Remote.replies.put(ANSWER)
        brain.plan(REQUEST, self.external(key=None))
        self.assertNotIn("Authorization", self.Remote.seen[1]["headers"])

    def test_local_model_never_gets_the_key(self):
        self.Remote.replies.put(401)
        self.Local.replies.put(ANSWER)
        self.assertEqual(brain.plan(REQUEST, self.external())["target"], "e2")
        local = self.Local.seen[0]
        self.assertNotIn("Authorization", local["headers"])
        self.assertEqual(local["body"]["model"], "qwen-local")
        self.assertEqual(local["body"]["chat_template_kwargs"], {"enable_thinking": False})
        self.assertEqual(brain.last_brain, "external-failed")

    def test_fallback_when_external_unreachable(self):
        config = self.external()
        config["url"] = f"http://127.0.0.1:{closed_port()}/v1"
        self.Local.replies.put(ANSWER)
        states = []
        with patch.object(brain, "on_status", states.append):
            self.assertEqual(brain.plan(REQUEST, config)["target"], "e2")
        self.assertEqual(states, ["external-failed"])
        self.assertEqual(config["error"], "network")

    def test_no_fallback_without_local_model(self):
        self.Remote.replies.put(403)
        self.assertIsNone(brain.plan(REQUEST, self.external(fallback=False)))
        self.assertEqual(brain.last_brain, "external-failed")

    def test_retry_uses_local_after_failure(self):
        self.Remote.replies.put(500)
        self.Local.replies.put("not json")
        self.Local.replies.put(ANSWER)
        self.assertEqual(brain.plan(REQUEST, self.external())["target"], "e2")
        self.assertEqual(len(self.Remote.seen), 1)
        self.assertEqual(len(self.Local.seen), 2)

    def test_redirect_not_followed_with_key(self):
        self.Remote.replies.put(302)
        self.assertIsNone(brain.plan(REQUEST, self.external(fallback=False)))
        self.assertEqual(len(self.Remote.seen), 1)

    def test_response_format_refused_once(self):
        # 1.1: json_schema first, then json_object, then no format at all; remembered per url and model.
        self.Remote.replies.put((400, '{"error":"response_format json_schema is not supported"}'))
        self.Remote.replies.put((400, '{"error":"response_format json_object is not supported"}'))
        self.Remote.replies.put(ANSWER)
        self.assertEqual(brain.plan(REQUEST, self.external())["target"], "e2")
        self.assertEqual(self.Remote.seen[0]["body"]["response_format"]["type"], "json_schema")
        self.assertEqual(self.Remote.seen[1]["body"]["response_format"], {"type": "json_object"})
        self.assertNotIn("response_format", self.Remote.seen[2]["body"])
        self.assertIn("temperature", self.Remote.seen[2]["body"])
        self.Remote.replies.put(ANSWER)  # Remembered for the next request.
        brain.plan(REQUEST, self.external())
        self.assertNotIn("response_format", self.Remote.seen[3]["body"])
        self.assertEqual(self.Local.seen, [])

    def test_schema_refused_keeps_json_object(self):
        self.Remote.replies.put((400, '{"error":{"message":"Invalid schema for response_format \'lucy_plan\'"}}'))
        self.Remote.replies.put(ANSWER)
        self.assertEqual(brain.plan(REQUEST, self.external())["target"], "e2")
        self.assertEqual(self.Remote.seen[1]["body"]["response_format"], {"type": "json_object"})
        self.Remote.replies.put(ANSWER)
        brain.plan(REQUEST, self.external())
        self.assertEqual(self.Remote.seen[2]["body"]["response_format"], {"type": "json_object"})

    def test_external_gets_the_schema_and_400_without_hint_steps_down(self):
        self.Remote.replies.put((400, "bad request"))
        self.Remote.replies.put(ANSWER)
        self.assertEqual(brain.plan(REQUEST, self.external())["target"], "e2")
        schema = self.Remote.seen[0]["body"]["response_format"]["json_schema"]
        self.assertEqual((schema["name"], schema["strict"]), ("lucy_plan", True))
        self.assertEqual(self.Remote.seen[1]["body"]["response_format"], {"type": "json_object"})

    def test_temperature_400_keeps_the_schema(self):
        self.Remote.replies.put((400, "Unsupported value: 'temperature' does not support 0"))
        self.Remote.replies.put(ANSWER)
        self.assertEqual(brain.plan(REQUEST, self.external())["target"], "e2")
        body = self.Remote.seen[1]["body"]
        self.assertNotIn("temperature", body)
        self.assertEqual(body["response_format"]["type"], "json_schema")

    def test_same_400_twice_gives_up(self):
        self.Remote.replies.put((400, "Unsupported value: 'temperature'"))
        self.Remote.replies.put((400, "Unsupported value: 'temperature'"))
        self.assertIsNone(brain.plan(REQUEST, self.external(fallback=False)))
        self.assertEqual(len(self.Remote.seen), 2)

    def test_reasoning_model_fields(self):
        self.Remote.replies.put((400, "Unsupported parameter: 'max_tokens'. Use 'max_completion_tokens'; "
                                      "unsupported value: 'temperature'"))
        self.Remote.replies.put("<think>hmm</think>" + ANSWER)
        self.assertEqual(brain.plan(REQUEST, self.external())["target"], "e2")
        body = self.Remote.seen[1]["body"]
        self.assertNotIn("max_tokens", body)
        self.assertNotIn("temperature", body)
        self.assertIn("max_completion_tokens", body)

    def test_answers_still_validated(self):
        self.Remote.replies.put('{"action":"invoke","target":"e99","say":"x"}')
        self.Remote.replies.put('{"action":"type","text":"rm -rf","say":"x"}')
        self.assertIsNone(brain.plan(REQUEST, self.external()))
        self.assertEqual(self.Local.seen, [])

    def test_remote_http_config_never_connects(self):
        config = self.external()
        config["url"] = "http://203.0.113.9/v1"
        with patch("urllib.request.OpenerDirector.open") as opened:
            self.assertIsNone(brain.plan(REQUEST, dict(config, fallback=None)))
            opened.assert_not_called()

    def test_no_key_in_output_or_logs(self):
        self.Remote.replies.put((401, '{"error":"bad key ' + KEY + '"}'))
        out, err = io.StringIO(), io.StringIO()
        with redirect_stdout(out), redirect_stderr(err), self.assertLogs(level="DEBUG") as logs:
            logging.getLogger("lucy-test").debug("marker")
            self.assertIsNone(brain.plan(REQUEST, self.external(fallback=False)))
        self.assertNotIn(KEY, out.getvalue() + err.getvalue() + "".join(logs.output))
        self.assertEqual(self.external()["key"].__repr__(), "<hidden>")

    def test_fallback_trimmed_to_small_context(self):
        many = dict(REQUEST, elements=[{"id": f"e{i}", "role": "button", "name": f"Comando numero {i}"}
                                       for i in range(1, 300)])
        config = self.external()
        config["fallback"]["ctx"] = 4096
        self.Remote.replies.put(500)
        self.Local.replies.put('{"action":"highlight","target":"e1","say":"Eccolo."}')
        self.assertEqual(brain.plan(many, config)["target"], "e1")
        local = self.Local.seen[0]["body"]["messages"]
        remote = self.Remote.seen[0]["body"]["messages"]
        size = lambda conversation: sum(len(m["content"]) for m in conversation)
        self.assertLessEqual(size(local), (4096 - 160 - 256) * 3)
        self.assertGreater(size(remote), size(local))
        self.assertTrue(local[1]["content"].rstrip().endswith(">>>"))
        self.assertIn('"id": "e1"', local[1]["content"])

    def test_fit_leaves_small_prompts_alone(self):
        conversation = [{"role": "system", "content": "x"}, {"role": "user", "content": "y"}]
        self.assertIs(brain.fit(conversation, 4096, 160), conversation)
        self.assertIs(brain.fit(conversation, None, 160), conversation)


class ProbeTests(ExternalBase):
    def test_probe_results(self):
        self.Remote.replies.put('{"ok":true}')
        self.assertEqual(brain.probe({"url": self.remote_url, "model": "m", "key": KEY}), "ok")
        self.assertEqual(self.Remote.seen[0]["headers"]["Authorization"], "Bearer " + KEY)
        self.Remote.replies.put(401)
        self.assertEqual(brain.probe({"url": self.remote_url, "model": "m", "key": KEY}), "auth")
        self.Remote.replies.put(404)
        self.assertEqual(brain.probe({"url": self.remote_url, "model": "m"}), "model")
        self.assertNotIn("Authorization", self.Remote.seen[2]["headers"])
        self.assertEqual(brain.probe({"url": "http://example.com/v1", "model": "m"}), "url")
        self.assertEqual(brain.probe({"url": "file:///x", "model": "m"}), "url")
        self.assertEqual(brain.probe({"url": self.remote_url, "model": ""}), "model")
        self.assertEqual(brain.probe({"url": f"http://127.0.0.1:{closed_port()}/v1", "model": "m"}), "network")
        self.assertEqual(brain.probe(None), "url")


class VisionTests(ExternalBase):
    PNG = (b"\x89PNG\r\n\x1a\n" + b"\x00\x00\x00\rIHDR" + (10).to_bytes(4, "big") + (10).to_bytes(4, "big")
           + b"\x08\x02\x00\x00\x00" + b"\x00" * 20)

    def test_vision_stays_local_unless_marked(self):
        self.Local.replies.put("Una finestra di Word.")
        self.assertEqual(brain.describe(self.PNG, "it", "", self.external()), "Una finestra di Word.")
        self.assertEqual(self.Remote.seen, [])
        self.Remote.replies.put("A Word window.")
        self.assertEqual(brain.describe(self.PNG, "en", "", self.external(vision=True)), "A Word window.")
        self.assertNotIn("chat_template_kwargs", self.Remote.seen[0]["body"])
        self.assertEqual(self.Local.seen[0]["body"]["chat_template_kwargs"], {"enable_thinking": False})


class Feed:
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


class WorkerProtocolTests(unittest.TestCase):
    def serve(self, line, count, module):
        feed, out = Feed(line), queue.Queue()
        with patch.object(worker, "requests", queue.Queue()), patch.object(worker, "current", None), \
                patch("sys.stdin", feed), patch.object(worker, "planner", return_value=module), \
                patch.object(worker, "emit", side_effect=lambda t, m: out.put((t, m))):
            serving = threading.Thread(target=worker.serve, daemon=True)
            serving.start()
            messages = [out.get(timeout=10) for _ in range(count)]
            feed.lines.put(None)
            serving.join(10)
        return [m for t, m in messages if t == "7"]

    def test_external_failed_reported_before_the_plan(self):
        class Module:
            on_status = None
            last_brain = "local"

            @classmethod
            def plan(cls, request):
                cls.on_status("external-failed")
                cls.on_status("external")  # Never forwarded early.
                cls.last_brain = "external-failed"
                return {"action": "answer", "say": "Ciao."}
        encoded = base64.b64encode(json.dumps(REQUEST).encode()).decode()
        messages = self.serve(f"7 think {encoded}\n", 2, Module)
        self.assertEqual(messages[0], "brain external-failed")
        self.assertTrue(messages[1].startswith("plan "))

    def test_external_used_reported(self):
        class Module:
            on_status = None
            last_brain = "external"
            plan = staticmethod(lambda request: None)
        encoded = base64.b64encode(json.dumps(REQUEST).encode()).decode()
        self.assertEqual(self.serve(f"7 think {encoded}\n", 2, Module), ["brain external", "plan-none invalid"])

    def test_probe_protocol_hides_everything_but_the_code(self):
        class Module:
            probe = staticmethod(lambda request: "auth" if request.get("key") == KEY else "ok")
        encoded = base64.b64encode(json.dumps({"url": "https://x.example/v1", "model": "m", "key": KEY}).encode()).decode()
        self.assertEqual(self.serve(f"7 probe {encoded}\n", 1, Module), ["probe-none auth"])

        class Weird:
            probe = staticmethod(lambda request: "Bearer " + KEY)
        self.assertEqual(self.serve(f"7 probe {encoded}\n", 1, Weird), ["probe-none server"])


if __name__ == "__main__":
    unittest.main()
