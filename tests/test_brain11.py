"""1.1 brain: schema-constrained replies, confidence, escalation to the external brain, the stuck flag and
the measurement corpus. No network, no model: _request is replaced by a fake server."""
import atexit
import base64
import importlib.util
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

os.environ["LOCALAPPDATA"] = tempfile.mkdtemp(prefix="lucy-test-")
atexit.register(shutil.rmtree, os.environ["LOCALAPPDATA"], True)

ROOT = Path(__file__).resolve().parents[1]
spec = importlib.util.spec_from_file_location("measure_brain", ROOT / "scripts" / "measure_brain.py")
measure = importlib.util.module_from_spec(spec)
spec.loader.exec_module(measure)

REQUEST = {"lang": "it", "text": "clicca su esporta", "app": "WINWORD",
           "elements": [{"id": "e1", "role": "tab", "name": "File"}, {"id": "e2", "role": "button", "name": "Esporta"}]}
MISSION = dict(REQUEST, text="", goal="salva il documento", history=["opened Word"], step=2, focused="document Documento")
LOCAL = {"url": "http://127.0.0.1:8080/v1", "model": "local-test"}
EXTERNAL = {"url": "https://brain.example/v1", "model": "big", "external": True}


def hybrid():
    """load_config()'s answer for "local first, external brain when needed"."""
    return dict(LOCAL, escalate=dict(EXTERNAL))


class FakeServer:
    """Stands in for _request: separate reply queues for the local and the external server."""
    def __init__(self, local=(), external=()):
        self.replies = {"local": list(local), "external": list(external)}
        self.calls = []

    def __call__(self, config, body, timeout):
        side = "external" if config.get("external") else "local"
        self.calls.append((side, json.loads(json.dumps(body))))
        if not self.replies[side]:
            raise urllib.error.URLError(OSError("nothing queued"))
        reply = self.replies[side].pop(0)
        if isinstance(reply, BaseException):
            raise reply
        brain._timings = None
        return reply

    def sides(self):
        return [side for side, _ in self.calls]


def fresh():
    brain._speed.clear()
    brain._answered.clear()
    brain._COMPAT.clear()


class SchemaTests(unittest.TestCase):
    def test_single_step_schema(self):
        schema = brain.plan_schema(brain.sanitize(REQUEST))
        actions = [choice["properties"]["action"]["enum"][0] for choice in schema["anyOf"]]
        self.assertEqual(actions, ["highlight", "invoke", "answer"])
        for choice in schema["anyOf"]:
            self.assertIs(choice["additionalProperties"], False)
            self.assertEqual(choice["properties"]["say"]["maxLength"], brain.MAX_SAY)
            self.assertEqual(choice["properties"]["confidence"]["enum"], ["high", "medium", "low"])
            self.assertNotIn("confidence", choice["required"])
            self.assertEqual(choice["required"][0], "action")
        self.assertEqual(schema["anyOf"][0]["properties"]["target"], {"type": "string", "enum": ["e1", "e2"]})

    def test_schema_follows_the_request(self):
        other = dict(REQUEST, elements=[{"id": "e7", "role": "button", "name": "Stampa"}])
        self.assertEqual(brain.plan_schema(brain.sanitize(other))["anyOf"][0]["properties"]["target"]["enum"], ["e7"])
        empty = brain.plan_schema(brain.sanitize(dict(REQUEST, elements=[])))
        self.assertEqual([c["properties"]["action"]["enum"] for c in empty["anyOf"]], [["answer"]])
        many = dict(REQUEST, elements=[{"id": f"e{i}", "role": "button", "name": f"B{i}"} for i in range(1, 260)])
        target = brain.plan_schema(brain.sanitize(many))["anyOf"][0]["properties"]["target"]
        self.assertEqual(target, {"type": "string", "pattern": brain.ID_PATTERN})
        self.assertTrue(brain.conforms({"action": "highlight", "target": "e250", "say": "x"}, brain.plan_schema(brain.sanitize(many))))

    def test_mission_schema(self):
        schema = brain.plan_schema(brain.sanitize(MISSION))
        by_action = {c["properties"]["action"]["enum"][0]: c for c in schema["anyOf"]}
        self.assertEqual(sorted(by_action), sorted(["highlight", "invoke", "answer", "done", "wait", "keys", "open", "type"]))
        self.assertEqual(by_action["keys"]["properties"]["keys"]["enum"], list(brain.KEYS))
        self.assertEqual(len(brain.KEYS), 31)
        self.assertEqual(by_action["type"]["properties"]["text"]["maxLength"], brain.MAX_TYPE)
        self.assertEqual(by_action["type"]["required"], ["action", "text", "say"])
        self.assertEqual(by_action["type"]["properties"]["target"]["enum"], ["e1", "e2"])
        self.assertEqual(by_action["open"]["properties"]["app"]["maxLength"], brain.MAX_APP)

    def test_conforms_matches_validate(self):
        ids = {"e1", "e2"}
        for mission, schema in ((False, brain.plan_schema(brain.sanitize(REQUEST))),
                                (True, brain.plan_schema(brain.sanitize(MISSION)))):
            good = [{"action": "highlight", "target": "e2", "say": "Eccolo."},
                    {"action": "invoke", "target": "e1", "say": "Premo.", "confidence": "low"},
                    {"action": "answer", "say": "Non lo vedo.", "confidence": "high"}]
            bad = [{"action": "highlight", "target": "e9", "say": "x"}, {"action": "highlight", "target": "e2"},
                   {"action": "answer", "say": "x", "extra": 1}, {"action": "answer", "say": "x", "confidence": "sure"},
                   {"action": "answer", "say": "x" * 201}, {"action": "answer", "say": ""}, {"action": "click", "say": "x"}]
            if mission:
                good += [{"action": "keys", "keys": "ctrl+s", "say": "Salvo."}, {"action": "done", "say": "Fatto."},
                         {"action": "type", "text": "ciao\n", "say": "Scrivo."},
                         {"action": "type", "text": "ciao", "target": "e2", "say": "Scrivo."},
                         {"action": "open", "app": "Blocco note", "say": "Apro."}, {"action": "wait", "say": "Aspetto."}]
                bad += [{"action": "keys", "keys": "alt+f4", "say": "x"}, {"action": "type", "text": "x" * 501, "say": "x"}]
            else:
                bad += [{"action": "done", "say": "x"}, {"action": "keys", "keys": "ctrl+s", "say": "x"}]
            for plan in good:
                self.assertTrue(brain.conforms(plan, schema), plan)
                self.assertIsNotNone(brain.validate(json.dumps(plan), ids, mission), plan)
            for plan in bad:
                self.assertFalse(brain.conforms(plan, schema), plan)
                self.assertIsNone(brain.validate(json.dumps(plan), ids, mission), plan)

    def test_compose_schemas(self):
        email = brain.compose_schema("email")
        self.assertTrue(brain.conforms({"subject": "Ciao", "body": "Testo"}, email))
        self.assertTrue(brain.conforms({"refuse": "no"}, email))
        self.assertFalse(brain.conforms({"subject": "Ciao", "body": "Testo", "to": "x@y"}, email))
        self.assertFalse(brain.conforms({"subject": "x" * 151, "body": "Testo"}, email))
        self.assertNotIn("maxLength", email["anyOf"][0]["properties"]["body"])  # Too long for a grammar: validate() checks.
        table = brain.compose_schema("table")
        self.assertTrue(brain.conforms({"columns": ["Voce", "Importo"], "rows": [["Affitto", 800], ["Luce", 60.5]]}, table))
        self.assertFalse(brain.conforms({"columns": [], "rows": [["a"]]}, table))
        self.assertFalse(brain.conforms({"columns": ["a"], "rows": [[True]]}, table))
        text = brain.compose_schema("text")
        self.assertTrue(brain.conforms({"title": "", "body": "Nota"}, text))
        self.assertFalse(brain.conforms({"title": "", "body": ""}, text))

    def test_compose_sends_its_schema(self):
        server = FakeServer(local=['{"columns":["A"],"rows":[["1"]]}'])
        with patch.object(brain, "_request", server):
            result, reason = brain.compose({"kind": "table", "lang": "it", "instructions": "una tabella"}, dict(LOCAL))
        self.assertIsNone(reason)
        form = server.calls[0][1]["response_format"]
        self.assertEqual((form["type"], form["json_schema"]["name"], form["json_schema"]["strict"]),
                         ("json_schema", "lucy_table", True))
        self.assertEqual(form["json_schema"]["schema"], brain.compose_schema("table"))

    def test_schema_on_the_wire_and_prompt_unchanged(self):
        fresh()
        server = FakeServer(local=['{"action":"answer","say":"Ciao."}'] * 2)
        other = dict(REQUEST, elements=[{"id": "e5", "role": "button", "name": "Stampa"}])
        with patch.object(brain, "_request", server):
            brain.plan(REQUEST, dict(LOCAL))
            brain.plan(other, dict(LOCAL))
        (_, first), (_, second) = server.calls
        self.assertEqual(first["messages"][0]["content"], second["messages"][0]["content"])
        self.assertNotIn("json_schema", first["messages"][0]["content"])
        self.assertEqual(first["response_format"]["json_schema"]["schema"]["anyOf"][0]["properties"]["target"]["enum"], ["e1", "e2"])
        self.assertEqual(second["response_format"]["json_schema"]["schema"]["anyOf"][0]["properties"]["target"]["enum"], ["e5"])
        self.assertIs(first["cache_prompt"], True)

    def test_warm_and_probe_keep_json_object(self):
        fresh()
        server = FakeServer(local=["{}"])
        with patch.object(brain, "_request", server):
            brain.warm("it", dict(LOCAL))
        self.assertEqual(server.calls[0][1]["response_format"], {"type": "json_object"})


class ConfidenceTests(unittest.TestCase):
    def test_validate_confidence(self):
        ids = {"e2"}
        self.assertEqual(brain.validate('{"action":"highlight","target":"e2","say":"x","confidence":"low"}', ids),
                         {"action": "highlight", "target": "e2", "say": "x", "confidence": "low"})
        self.assertEqual(brain.validate('{"action":"answer","say":"x"}', ids), {"action": "answer", "say": "x"})
        for value in ('"unsure"', '"LOW"', "1", '["low"]', "null", '{"a":1}'):
            self.assertIsNone(brain.validate('{"action":"answer","say":"x","confidence":%s}' % value, ids), value)
        self.assertIsNone(brain.validate('{"action":"answer","say":"x","confidence":"low","why":"?"}', ids))

    def test_prompts_ask_for_confidence(self):
        for lang in ("it", "en"):
            self.assertIn(brain.CONFIDENCE_RULE, brain.plan_system(lang))
            self.assertIn(brain.CONFIDENCE_RULE, brain.mission_system(lang))
        self.assertIn("say low when unsure which control fits or the goal is unclear", brain.CONFIDENCE_RULE)

    def test_low_confidence_never_acts_without_external(self):
        fresh()
        cases = [('{"action":"invoke","target":"e2","say":"Forse questo.","confidence":"low"}',
                  {"action": "highlight", "target": "e2", "say": "Forse questo.", "confidence": "low"}),
                 ('{"action":"highlight","target":"e2","say":"Forse.","confidence":"low"}',
                  {"action": "highlight", "target": "e2", "say": "Forse.", "confidence": "low"}),
                 ('{"action":"invoke","target":"e2","say":"Premo.","confidence":"high"}',
                  {"action": "invoke", "target": "e2", "say": "Premo.", "confidence": "high"}),
                 ('{"action":"invoke","target":"e2","say":"Premo."}', {"action": "invoke", "target": "e2", "say": "Premo."})]
        for reply, expected in cases:
            states = []
            with patch.object(brain, "_request", FakeServer(local=[reply])), patch.object(brain, "on_status", states.append):
                self.assertEqual(brain.plan(REQUEST, dict(LOCAL)), expected)
            self.assertEqual(states, [])

    def test_worker_passes_confidence(self):
        result = {"action": "highlight", "target": "e2", "say": "Forse.", "confidence": "low"}
        module = type("Module", (), {"plan": staticmethod(lambda request: result), "last_brain": "local"})
        out = []
        with patch.object(worker, "planner", return_value=module), patch.object(worker, "emit", lambda t, m: out.append(m)):
            worker.think(threading.Event(), "3", base64.b64encode(json.dumps(REQUEST).encode()).decode())
        self.assertEqual(json.loads(base64.b64decode(out[-1].split(" ", 1)[1])), result)


class EscalationTests(unittest.TestCase):
    def setUp(self):
        fresh()

    def plan(self, request, server, config=None):
        states = []
        with patch.object(brain, "_request", server), patch.object(brain, "on_status", states.append):
            result = brain.plan(request, config or hybrid())
        return result, states

    def test_load_config_local_first(self):
        with tempfile.TemporaryDirectory() as folder:
            Path(folder, "brain.json").write_text(json.dumps({"mode": "external", "url": "https://brain.example/v1",
                                                              "model": "big", "consent": "2026-12-19", "escalate": True}))
            with patch.object(brain, "load_local", return_value=dict(LOCAL)):
                config = brain.load_config(folder=folder)
            self.assertEqual(config["url"], LOCAL["url"])
            self.assertNotIn("external", config)
            self.assertEqual((config["escalate"]["url"], config["escalate"]["external"]), ("https://brain.example/v1", True))
            self.assertNotIn("escalate", config["escalate"])
            with patch.object(brain, "load_local", return_value=None):  # No local model: the external brain answers.
                config = brain.load_config(folder=folder)
            self.assertTrue(config["external"])
            self.assertNotIn("escalate", config)
            Path(folder, "brain.json").write_text(json.dumps({"mode": "external", "url": "https://brain.example/v1",
                                                              "model": "big", "consent": "2026-12-19"}))
            with patch.object(brain, "load_local", return_value=dict(LOCAL)):
                config = brain.load_config(folder=folder)
            self.assertTrue(config["external"])
            self.assertEqual(config["fallback"], LOCAL)

    def test_confident_local_answer_stays_local(self):
        server = FakeServer(local=['{"action":"invoke","target":"e2","say":"Premo.","confidence":"high"}'])
        result, states = self.plan(REQUEST, server)
        self.assertEqual(result["action"], "invoke")
        self.assertEqual(server.sides(), ["local"])
        self.assertEqual(states, [])

    def test_low_confidence_escalates_with_the_same_request(self):
        server = FakeServer(local=['{"action":"invoke","target":"e1","say":"Forse.","confidence":"low"}'],
                            external=['{"action":"invoke","target":"e2","say":"Premo Esporta.","confidence":"high"}'])
        etas = []
        with patch.object(brain, "on_eta", etas.append):
            result, states = self.plan(REQUEST, server)
        self.assertEqual(result, {"action": "invoke", "target": "e2", "say": "Premo Esporta.", "confidence": "high"})
        self.assertEqual(server.sides(), ["local", "external"])
        self.assertEqual(states, ["escalated", "external"])
        self.assertEqual(server.calls[0][1]["messages"], server.calls[1][1]["messages"])
        self.assertEqual(server.calls[1][1]["response_format"], server.calls[0][1]["response_format"])
        self.assertNotIn("cache_prompt", server.calls[1][1])
        self.assertEqual(etas[-1], brain.ESCALATE_BUDGET)
        self.assertEqual(brain.last_brain, "external")

    def test_invalid_twice_escalates(self):
        server = FakeServer(local=["nope", '{"action":"highlight","target":"e9","say":"x"}'],
                            external=['{"action":"highlight","target":"e2","say":"Eccolo."}'])
        result, states = self.plan(REQUEST, server)
        self.assertEqual(result, {"action": "highlight", "target": "e2", "say": "Eccolo."})
        self.assertEqual(server.sides(), ["local", "local", "external"])
        self.assertEqual(states[0], "escalated")
        self.assertIsNone(brain.last_reason)

    def test_invalid_twice_and_external_invalid(self):
        server = FakeServer(local=["nope", "nope"], external=["still nope"])
        result, _ = self.plan(REQUEST, server)
        self.assertIsNone(result)
        self.assertEqual(brain.last_reason, "invalid")

    def test_stuck_goes_to_the_external_brain_first(self):
        stuck = dict(MISSION, stuck=True, history=["pressed button Salva: failed", "pressed button Salva: failed"], step=3)
        server = FakeServer(external=['{"action":"keys","keys":"ctrl+s","say":"Provo con la tastiera."}'])
        result, states = self.plan(stuck, server)
        self.assertEqual(result["keys"], "ctrl+s")
        self.assertEqual(server.sides(), ["external"])
        self.assertEqual(states, ["escalated", "external"])
        self.assertIn(brain.STUCK_NOTE, server.calls[0][1]["messages"][1]["content"])

    def test_stuck_falls_back_to_local_when_external_fails(self):
        stuck = dict(MISSION, stuck=True)
        server = FakeServer(local=['{"action":"answer","say":"Non riesco: mi aiuti?"}'], external=[urllib.error.URLError(OSError("down"))])
        result, states = self.plan(stuck, server)
        self.assertEqual(result["action"], "answer")
        self.assertEqual(server.sides(), ["external", "local"])
        self.assertEqual(states, ["escalated", "external-failed"])

    def test_external_failure_keeps_the_local_answer_but_never_acts(self):
        server = FakeServer(local=['{"action":"invoke","target":"e2","say":"Forse.","confidence":"low"}'],
                            external=[urllib.error.URLError(OSError("down"))])
        result, states = self.plan(REQUEST, server)
        self.assertEqual(result, {"action": "highlight", "target": "e2", "say": "Forse.", "confidence": "low"})
        self.assertEqual(states, ["escalated", "external-failed"])

    def test_external_also_unsure_is_downgraded(self):
        server = FakeServer(local=['{"action":"invoke","target":"e1","say":"Forse.","confidence":"low"}'],
                            external=['{"action":"invoke","target":"e2","say":"Credo questo.","confidence":"low"}'])
        result, _ = self.plan(REQUEST, server)
        self.assertEqual((result["action"], result["target"]), ("highlight", "e2"))

    def test_external_first_mode_never_escalates(self):
        config = dict(EXTERNAL, fallback=dict(LOCAL))
        server = FakeServer(external=['{"action":"invoke","target":"e2","say":"Forse.","confidence":"low"}'])
        result, states = self.plan(REQUEST, server, config)
        self.assertEqual(result["action"], "highlight")
        self.assertEqual(server.sides(), ["external"])
        self.assertEqual(states, ["external"])

    def test_stuck_without_external_brain(self):
        server = FakeServer(local=['{"action":"answer","say":"Mi sono bloccata: cosa faccio?"}'])
        result, states = self.plan(dict(MISSION, stuck=True), server, dict(LOCAL))
        self.assertEqual(result["action"], "answer")
        self.assertEqual(states, [])
        self.assertIn(brain.STUCK_NOTE, server.calls[0][1]["messages"][1]["content"])

    def test_stuck_flag_sanitized(self):
        self.assertTrue(brain.sanitize(dict(MISSION, stuck=True))["stuck"])
        for value in ("true", 1, None, False):
            self.assertNotIn("stuck", brain.sanitize(dict(MISSION, stuck=value)))
        self.assertNotIn("stuck", brain.sanitize(dict(REQUEST, stuck=True)))  # Single steps: never.
        user = brain.messages(brain.sanitize(MISSION))[1]["content"]
        self.assertNotIn(brain.STUCK_NOTE, user)

    def test_escalation_logged_without_words(self):
        brain.write_log({"mode": "plan", "calls": [{"brain": "external", "chars": 10, "outcome": "ok"}], "escalated": 1})
        line = (brain.state_folder() / brain.LOG_FILE).read_text(encoding="utf-8").splitlines()[-1]
        self.assertIn("escalated=1", line)

    def test_worker_reports_escalated_before_the_plan(self):
        server = FakeServer(local=['{"action":"invoke","target":"e1","say":"Forse.","confidence":"low"}'],
                            external=['{"action":"highlight","target":"e2","say":"Eccolo."}'])
        out = []
        encoded = base64.b64encode(json.dumps(REQUEST).encode()).decode()
        with patch.object(worker, "planner", return_value=brain), patch.object(brain, "load_config", return_value=hybrid()), \
                patch.object(brain, "_request", server), patch.object(worker, "emit", lambda t, m: out.append(m)):
            worker.think(threading.Event(), "5", encoded)
        brain.on_status = brain.on_eta = None
        kinds = [m if not m.startswith("brain eta") else "brain eta" for m in out]
        self.assertEqual(kinds[:3], ["brain eta", "brain escalated", "brain eta"])
        self.assertEqual(kinds[3], "brain external")
        self.assertTrue(kinds[4].startswith("plan "))
        self.assertEqual(int(out[2].split()[-1]), brain.ESCALATE_BUDGET)


class CorpusTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.cases = measure.load_corpus()

    def test_corpus_shape(self):
        self.assertGreaterEqual(len(self.cases), 200)
        self.assertEqual(len({c["id"] for c in self.cases}), len(self.cases))
        self.assertEqual({c["lang"] for c in self.cases}, {"it", "en"})
        self.assertEqual({c["kind"] for c in self.cases}, {"plan", "mission"})
        apps = {c["request"]["app"] for c in self.cases}
        self.assertGreaterEqual(len(apps), 10)
        actions = {a for c in self.cases for a in c["expect"]["actions"]}
        self.assertEqual(actions, {"highlight", "invoke", "answer", "open", "wait", "type", "keys", "done"})
        self.assertTrue(any(c["request"].get("stuck") for c in self.cases))

    def test_every_expected_answer_is_valid_and_fits_the_schema(self):
        for case in self.cases:
            request = brain.sanitize(case["request"])
            self.assertIsNotNone(request, case["id"])
            mission = brain.is_mission(request)
            self.assertEqual(mission, case["kind"] == "mission", case["id"])
            ids = {item["id"] for item in request["elements"]}
            self.assertEqual(len(ids), len(case["request"]["elements"]), case["id"])  # Nothing dropped by sanitize.
            answer = case["answer"]
            self.assertEqual(brain.validate(json.dumps(answer, ensure_ascii=False), ids, mission), answer, case["id"])
            self.assertTrue(brain.conforms(answer, brain.plan_schema(request)), case["id"])
            self.assertTrue(all(measure.judge(case, answer).values()), case["id"])
            for target in case["expect"].get("targets", []):
                self.assertIn(target, ids, case["id"])
            for key in case["expect"].get("keys", []):
                self.assertIn(key, brain.KEYS, case["id"])

    def test_measure_against_a_perfect_fake(self):
        rows = []
        for case in self.cases[::7]:
            server = FakeServer(local=[json.dumps(case["answer"], ensure_ascii=False)])
            with patch.object(brain, "_request", server):
                rows += measure.run(brain, [case], dict(LOCAL))
        summary = measure.summarize(rows)
        self.assertEqual(summary["valid"], len(rows))
        self.assertEqual(summary["action"], (len(rows), len(rows)))
        self.assertEqual(summary["target"][0], summary["target"][1])
        out = io.StringIO()
        measure.report(summary, out)
        self.assertIn("valid plans      %d/%d (100.0%%)" % (len(rows), len(rows)), out.getvalue())
        wrong = measure.judge(self.cases[0], {"action": "answer", "say": "x"})
        self.assertFalse(wrong["action"])

    def test_measure_counts_escalations_and_failures(self):
        case = next(c for c in self.cases if c["kind"] == "plan" and "targets" in c["expect"])
        server = FakeServer(local=['{"action":"answer","say":"Boh.","confidence":"low"}'], external=[json.dumps(case["answer"])])
        with patch.object(brain, "_request", server):
            rows = measure.run(brain, [case], hybrid())
        server = FakeServer(local=["x", "x"])
        with patch.object(brain, "_request", server):
            rows += measure.run(brain, [case], dict(LOCAL))
        summary = measure.summarize(rows)
        self.assertEqual((summary["escalated"], summary["valid"], summary["reasons"]), (1, 1, {"invalid": 1}))


if __name__ == "__main__":
    unittest.main()


class LocalSchemaFallbackTests(unittest.TestCase):
    def test_local_400_on_schema_steps_down_to_json_object(self):
        sent = []

        def fake(config, body, timeout):
            sent.append((body.get("response_format") or {}).get("type"))
            if sent[-1] == "json_schema":
                raise urllib.error.HTTPError(config["url"], 400, "bad schema", {}, io.BytesIO(b""))
            return '{"ok": true}'

        config = {"url": "http://127.0.0.1:59999/v1/chat/completions", "model": "m"}
        brain._LOCAL_NO_SCHEMA.discard(config["url"])
        body = {"response_format": brain.schema_format("t", {"type": "object"})}
        with patch.object(brain, "_request", fake):
            import time
            self.assertEqual(brain._local(config, body, time.monotonic() + 5, 5), '{"ok": true}')
            self.assertEqual(sent, ["json_schema", "json_object"])
            brain._local(config, body, time.monotonic() + 5, 5)  # Remembered: no second 400.
            self.assertEqual(sent, ["json_schema", "json_object", "json_object"])
        brain._LOCAL_NO_SCHEMA.discard(config["url"])
