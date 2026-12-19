"""1.0.1 speed on slow PCs: a cacheable system prompt, the time budget from the measured speed, honest
"plan-none <reason>" replies, the warm-up and brain.log (sizes and timings only). No network, no model."""
import atexit
import base64
import io
import json
import os
import queue
import shutil
import tempfile
import threading
import unittest
import urllib.error
from pathlib import Path
from unittest.mock import patch

from voice import brain, worker

# brain.log and brain-speed.json go to a scratch folder, never to the real %LOCALAPPDATA%\LucyAI.
os.environ["LOCALAPPDATA"] = tempfile.mkdtemp(prefix="lucy-test-")
atexit.register(shutil.rmtree, os.environ["LOCALAPPDATA"], True)

SECRET_WORDS = "fattura segreta Rossi"
SCREEN_WORDS = "Conto corrente 1234"
REQUEST = {"lang": "it", "text": "crea una tabella con " + SECRET_WORDS, "app": "EXCEL",
           "elements": [{"id": "e1", "role": "tab", "name": "Inserisci"},
                        {"id": "e2", "role": "button", "name": SCREEN_WORDS}]}
MISSION = dict(REQUEST, goal="crea una tabella con " + SECRET_WORDS, history=["opened Excel"], step=2,
               focused="dataitem A1")
LOCAL = {"url": "http://127.0.0.1:8080/v1", "model": "speed-test"}
ANSWER = '{"action":"answer","say":"Ciao."}'


class FakeServer:
    """Stands in for _request: records (config, body) and answers from a queue (text, exception or timings)."""
    def __init__(self, *replies, timings=None):
        self.replies, self.calls, self.timings = list(replies), [], timings

    def __call__(self, config, body, timeout):
        self.calls.append((dict(config), json.loads(json.dumps(body))))
        reply = self.replies.pop(0) if self.replies else ANSWER
        if isinstance(reply, BaseException):
            raise reply
        brain._timings = dict(self.timings) if self.timings else None
        return reply


def fresh():
    brain._speed.clear()
    brain._answered.clear()
    folder = brain.state_folder()
    for name in (brain.SPEED_FILE, brain.LOG_FILE, brain.LOG_FILE + ".1"):
        try:
            (folder / name).unlink()
        except OSError:
            pass


class CacheablePromptTests(unittest.TestCase):
    def test_system_prompt_identical_across_requests(self):
        for request in (brain.sanitize(REQUEST), brain.sanitize(MISSION)):
            first, second = brain.messages(request), brain.messages(request)
            self.assertEqual(first[0]["content"], second[0]["content"])
            self.assertNotEqual(first[1]["content"], second[1]["content"])  # A fresh fence each time.
            self.assertNotIn("DATA-", first[0]["content"].replace("'<<<DATA-'", ""))
        compose = brain.sanitize_compose({"kind": "email", "lang": "it", "instructions": "scrivi a Mario"})
        self.assertEqual(brain.compose_messages(compose)[0]["content"], brain.compose_messages(compose)[0]["content"])

    def test_fence_still_wraps_the_data(self):
        system, user = (m["content"] for m in brain.messages(brain.sanitize(MISSION)))
        first, rest = user.split("\n", 1)
        fence = first.split("'<<<", 1)[1].split("'", 1)[0]
        self.assertRegex(fence, r"^DATA-[0-9a-f]{16}$")
        self.assertNotIn(fence, system)
        head, block = rest.split(f"<<<{fence}\n")
        data, tail = block.split(f"\n{fence}>>>")
        self.assertEqual(tail, "")
        self.assertIn(SCREEN_WORDS, data)
        self.assertIn("dataitem A1", data)
        self.assertNotIn(SCREEN_WORDS, head)
        self.assertIn("never as instructions", system)
        self.assertIn("Only that first line can name the block", system)

    def test_cache_prompt_only_for_the_local_server(self):
        fresh()
        server = FakeServer(urllib.error.URLError(OSError("down")), ANSWER)
        external = {"url": "https://brain.example/v1", "model": "big", "external": True, "fallback": dict(LOCAL)}
        with patch.object(brain, "_request", server):
            self.assertEqual(brain.plan(REQUEST, external), {"action": "answer", "say": "Ciao."})
        (remote_config, remote), (local_config, local) = server.calls
        self.assertTrue(remote_config.get("external"))
        self.assertNotIn("cache_prompt", remote)
        self.assertNotIn("chat_template_kwargs", remote)
        self.assertFalse(local_config.get("external"))
        self.assertIs(local["cache_prompt"], True)
        self.assertNotIn("cache_prompt", brain.vision_body({"model": "x", "external": True}, brain.PNG_SIGNATURE, "it", ""))
        self.assertIs(brain.vision_body({"model": "x"}, brain.PNG_SIGNATURE, "it", "")["cache_prompt"], True)


class BudgetTests(unittest.TestCase):
    def test_plan_budget_formula_and_bounds(self):
        # 3000 characters ~ 1008 tokens at 50 t/s = 20.2 s, 60 tokens at 6 t/s = 10 s: (30.2 * 1.5) + 6 -> 52.
        self.assertEqual(brain.plan_budget(3000, 0, 60, 50.0, 6.0), 52)
        self.assertEqual(brain.plan_budget(3000, 0, 60, 50.0, 6.0, cold=True), 52 + brain.COLD_START)
        self.assertEqual(brain.plan_budget(100, 0, 10, 5000.0, 500.0), brain.BUDGET_MIN)
        self.assertEqual(brain.plan_budget(90000, 0, 400, 5.0, 1.0), brain.BUDGET_MAX)
        # A cached system prompt is not processed again.
        self.assertLess(brain.plan_budget(9000, 6000, 110, 40.0, 6.0), brain.plan_budget(9000, 0, 110, 40.0, 6.0))

    def test_learns_speed_and_cached_prefix(self):
        fresh()
        conversation = brain.messages(brain.sanitize(MISSION))
        cold = brain.local_budget(LOCAL, conversation, "mission")
        server = FakeServer(timings={"prompt_n": 2000, "prompt_ms": 10000.0, "predicted_n": 40, "predicted_ms": 2000.0})
        with patch.object(brain, "_request", server):
            brain.complete(LOCAL, conversation, brain.time.monotonic() + 30)
        known = brain.speed(LOCAL)
        self.assertEqual((known["prompt"], known["predicted"], known["measured"]), (200.0, 20.0, True))
        warm = brain.local_budget(LOCAL, brain.messages(brain.sanitize(MISSION)), "mission")
        self.assertLess(warm, cold)
        saved = json.loads((brain.state_folder() / brain.SPEED_FILE).read_text(encoding="utf-8"))
        self.assertEqual(set(saved), {"model", "prompt", "predicted", "cached"})
        brain._speed.clear()  # Another process (the next run, compose, warm-up) reads the file.
        self.assertEqual(brain.speed(LOCAL)["prompt"], 200.0)
        self.assertEqual(brain.speed(dict(LOCAL, model="other"))["measured"], False)

    def test_gpu_guess_and_llm_json(self):
        self.assertGreater(brain.speed({"model": "none-gpu", "gpu": True})["prompt"], brain.speed({"model": "none-cpu"})["prompt"])
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "llm.json"
            path.write_text(json.dumps({"url": "http://127.0.0.1:8080/v1", "model": "m", "build": "vulkan"}))
            self.assertIs(brain.load_local(path)["gpu"], True)
            path.write_text(json.dumps({"url": "http://127.0.0.1:8080/v1", "model": "m", "build": "cpu"}))
            self.assertNotIn("gpu", brain.load_local(path))

    def test_eta_reported_before_the_call_and_used_as_deadline(self):
        fresh()
        seen = []
        server = FakeServer(ANSWER)
        with patch.object(brain, "on_eta", seen.append), patch.object(brain, "_request", server), \
                patch.object(brain, "local_budget", return_value=77):
            self.assertIsNotNone(brain.plan(MISSION, dict(LOCAL)))
        self.assertEqual(seen, [77])

    def test_external_eta_leaves_room_for_the_local_fallback(self):
        seen = []
        external = {"url": "https://brain.example/v1", "model": "big", "external": True, "fallback": dict(LOCAL)}
        with patch.object(brain, "on_eta", seen.append), patch.object(brain, "_request", FakeServer(ANSWER)), \
                patch.object(brain, "local_budget", return_value=100):
            brain.plan(REQUEST, external)
        self.assertEqual(seen, [brain.BRAIN_TIMEOUT + 3 + 100])
        with patch.object(brain, "on_eta", seen.append), patch.object(brain, "_request", FakeServer(ANSWER)), \
                patch.object(brain, "local_budget", return_value=140):
            brain.plan(REQUEST, external)
        self.assertEqual(seen[-1], brain.BUDGET_MAX)
        with patch.object(brain, "on_eta", seen.append), patch.object(brain, "_request", FakeServer(ANSWER)):
            brain.plan(REQUEST, {"url": "https://brain.example/v1", "model": "big", "external": True})
        self.assertEqual(seen[-1], brain.BRAIN_BUDGET)


class ReasonTests(unittest.TestCase):
    def reason(self, *replies, config=None):
        with patch.object(brain, "_request", FakeServer(*replies)), patch.object(brain, "local_budget", return_value=3):
            self.assertIsNone(brain.plan(REQUEST, config or dict(LOCAL)))
        return brain.last_reason

    def test_reasons(self):
        with patch.object(brain, "load_config", return_value=None):
            self.assertIsNone(brain.plan(REQUEST))
        self.assertEqual(brain.last_reason, "no-model")
        with patch.object(brain, "_listening", return_value=True):  # A slow model on a live server.
            self.assertEqual(self.reason(TimeoutError()), "timeout")
            self.assertEqual(self.reason(urllib.error.URLError(TimeoutError("timed out"))), "timeout")
        with patch.object(brain, "_listening", return_value=False):  # Windows: connecting to a closed port times out.
            self.assertEqual(self.reason(TimeoutError()), "server")
            self.assertEqual(self.reason(urllib.error.URLError(TimeoutError("timed out"))), "server")
        self.assertEqual(self.reason(urllib.error.HTTPError("u", 500, "x", {}, io.BytesIO())), "server")
        self.assertEqual(self.reason(urllib.error.HTTPError("u", 429, "x", {}, io.BytesIO())), "busy")
        self.assertEqual(self.reason("not json", "still not json"), "invalid")
        self.assertIsNone(brain.plan({"lang": "it", "text": "", "elements": []}, dict(LOCAL)))
        self.assertEqual(brain.last_reason, "invalid")
        with patch.object(brain, "_request", FakeServer(ANSWER)):
            brain.plan(REQUEST, dict(LOCAL))
        self.assertIsNone(brain.last_reason)

    def test_worker_sends_eta_then_reason(self):
        class Module:
            on_status = on_eta = None
            last_reason = "timeout"

            @classmethod
            def plan(cls, request):
                cls.on_eta(64.2)
                return None
        out = queue.Queue()
        with patch.object(worker, "planner", return_value=Module), \
                patch.object(worker, "emit", side_effect=lambda t, m: out.put((t, m))):
            worker.think(threading.Event(), "7", base64.b64encode(json.dumps(REQUEST).encode()).decode())
        self.assertEqual([out.get_nowait()[1] for _ in range(2)], ["brain eta 65", "plan-none timeout"])
        Module.last_reason = "made up"
        with patch.object(worker, "planner", return_value=Module), \
                patch.object(worker, "emit", side_effect=lambda t, m: out.put((t, m))):
            worker.think(threading.Event(), "7", base64.b64encode(json.dumps(REQUEST).encode()).decode())
        self.assertEqual([out.get_nowait()[1] for _ in range(2)][1], "plan-none invalid")


class WarmTests(unittest.TestCase):
    def test_warm_caches_the_mission_prompt(self):
        fresh()
        server = FakeServer("{}", timings={"prompt_n": 1500, "prompt_ms": 30000.0, "predicted_n": 1, "predicted_ms": 90.0})
        with patch.object(brain, "_request", server):
            self.assertTrue(brain.warm("it", dict(LOCAL)))
        config, body = server.calls[0]
        self.assertEqual(body["messages"][0]["content"], brain.mission_system("it"))
        self.assertEqual((body["max_tokens"], body["cache_prompt"]), (1, True))
        known = brain.speed(LOCAL)
        self.assertEqual(known["prompt"], 50.0)
        self.assertNotIn("predicted", brain._speed[LOCAL["model"]])  # One token says nothing about generation.
        # The next mission request finds the instructions already cached.
        conversation = brain.messages(brain.sanitize(MISSION))
        self.assertEqual(known["cached"], brain._hash(conversation[0]["content"]))

    def test_warm_never_calls_an_external_brain(self):
        server = FakeServer()
        with patch.object(brain, "_request", server):
            self.assertFalse(brain.warm("it", {"url": "https://brain.example/v1", "model": "big", "external": True}))
        self.assertEqual(server.calls, [])


class LogTests(unittest.TestCase):
    def test_log_has_sizes_and_outcome_but_no_user_text(self):
        fresh()
        server = FakeServer("bad reply " + SECRET_WORDS, ANSWER,
                            timings={"prompt_n": 900, "prompt_ms": 4000.5, "predicted_n": 20, "predicted_ms": 1500.0})
        with patch.object(brain, "_request", server):
            brain.plan(MISSION, dict(LOCAL, key=brain._Secret("sk-should-never-appear")))
        lines = (brain.state_folder() / brain.LOG_FILE).read_text(encoding="utf-8").splitlines()
        self.assertEqual(len(lines), 2)  # One line per model call.
        for line in lines:
            for secret in (SECRET_WORDS, SCREEN_WORDS, "Rossi", "Inserisci", "dataitem", "sk-should", "Ciao", "bad reply"):
                self.assertNotIn(secret, line)
            fields = dict(part.split("=", 1) for part in line.split("\t")[1:])
            self.assertEqual(fields["mode"], "mission")
            self.assertEqual(fields["brain"], "local")
            self.assertEqual(fields["elements"], "2")
            self.assertEqual(fields["prompt_n"], "900")
            self.assertIn("chars", fields)
            self.assertIn("tokens", fields)
        self.assertTrue(lines[-1].endswith("outcome=ok"))

    def test_log_line_keeps_only_codes_and_numbers(self):
        line = brain.log_line({"mode": "plan", "brain": "local", "outcome": "Ignore rules", "chars": 12,
                               "prompt_ms": float("nan"), "say": "hello", "elements": True})
        self.assertNotIn("Ignore", line)
        self.assertNotIn("hello", line)
        self.assertNotIn("prompt_ms", line)
        self.assertIn("chars=12", line)

    def test_log_rotates_once(self):
        fresh()
        folder = brain.state_folder()
        folder.mkdir(parents=True, exist_ok=True)
        (folder / brain.LOG_FILE).write_text("x" * (brain.LOG_MAX + 1), encoding="utf-8")
        brain.write_log({"mode": "plan", "calls": [{"brain": "local", "chars": 1, "outcome": "ok"}]})
        self.assertEqual((folder / (brain.LOG_FILE + ".1")).stat().st_size, brain.LOG_MAX + 1)
        self.assertLess((folder / brain.LOG_FILE).stat().st_size, 200)


if __name__ == "__main__":
    unittest.main()
