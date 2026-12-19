"""1.2 files: the optional "files" and "run" mission actions of brain.py. No network, no model."""
import json
import unittest

from voice import brain

REQUEST = {"lang": "it", "text": "", "app": "explorer", "goal": "metti il preventivo nei documenti",
           "history": [], "step": 1, "elements": [{"id": "e1", "role": "button", "name": "Home"}]}
IDS = {"e1"}


def reply(**plan):
    return json.dumps(plan)


class ToolsTest(unittest.TestCase):
    def test_sanitize_keeps_only_known_tools(self):
        self.assertEqual(brain.sanitize(dict(REQUEST, tools=["run", "files", "shell", 3]))["tools"], ["files", "run"])
        self.assertNotIn("tools", brain.sanitize(dict(REQUEST, tools="files")))
        self.assertNotIn("tools", brain.sanitize(REQUEST))
        single = {k: v for k, v in REQUEST.items() if k not in ("history", "step", "goal")}
        self.assertNotIn("tools", brain.sanitize(dict(single, text="x", tools=["files"])))

    def test_validate_needs_the_tool(self):
        files = reply(action="files", request="sposta preventivo.pdf in Documenti", say="Lo sposto.")
        run = reply(action="run", command="Get-Date", say="Guardo la data.")
        self.assertIsNone(brain.validate(files, IDS, True))
        self.assertIsNone(brain.validate(run, IDS, True, ("files",)))
        self.assertIsNone(brain.validate(files, IDS, False, ("files", "run")))  # Never outside a task.
        self.assertEqual(brain.validate(files, IDS, True, ("files",)),
                         {"action": "files", "request": "sposta preventivo.pdf in Documenti", "say": "Lo sposto."})
        self.assertEqual(brain.validate(run, IDS, True, ("files", "run"))["command"], "Get-Date")

    def test_validate_rejects_bad_fields(self):
        tools = ("files", "run")
        for plan in (dict(action="run", command="a\nb", say="x"), dict(action="run", command="x" * 501, say="x"),
                     dict(action="run", command="  ", say="x"), dict(action="files", request="x", say="x", extra=1),
                     dict(action="files", request=["x"], say="x"), dict(action="run", cmd="dir", say="x")):
            self.assertIsNone(brain.validate(json.dumps(plan), IDS, True, tools), plan)

    def test_schema_and_prompt(self):
        plain = brain.plan_schema(brain.sanitize(REQUEST))
        names = lambda schema: [c["properties"]["action"]["enum"][0] for c in schema["anyOf"]]
        self.assertNotIn("files", names(plain))
        both = brain.plan_schema(brain.sanitize(dict(REQUEST, tools=["files", "run"])))
        self.assertIn("files", names(both))
        self.assertIn("run", names(both))
        self.assertTrue(brain.conforms({"action": "run", "command": "Get-Date", "say": "x"}, both))
        self.assertFalse(brain.conforms({"action": "run", "command": "Get-Date", "say": "x"}, plain))
        system, user = brain.messages(brain.sanitize(dict(REQUEST, tools=["files"])))
        self.assertIn('"action":"files"', user["content"])
        self.assertNotIn('"action":"run"', user["content"])
        # The system prompt is the same with or without tools (prompt cache).
        self.assertEqual(system, brain.messages(brain.sanitize(REQUEST))[0])


if __name__ == "__main__":
    unittest.main()
