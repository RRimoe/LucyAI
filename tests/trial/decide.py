"""Development-only trial: decision models on the planner corpus, through POST /v1/systemone.

Usage: decide.py URL PROCESS_NAME LABEL. Prints one JSON line per case (all probabilities), then the summary lines.
Lucy itself does not use Python; this file only compares models before one is chosen.
"""
import json, sys, time, urllib.request

import psutil

url, process, label = sys.argv[1:4]
KEYS = {
    "ctrl+n": "new file or document", "ctrl+o": "open an existing file", "ctrl+s": "save the document",
    "ctrl+a": "select everything", "ctrl+c": "copy the selection", "ctrl+v": "paste", "ctrl+x": "cut the selection",
    "ctrl+z": "undo", "ctrl+y": "redo", "ctrl+b": "bold", "ctrl+i": "italic", "ctrl+u": "underline",
    "ctrl+f": "find text in the page", "ctrl+t": "new browser tab", "ctrl+home": "go to the start",
    "ctrl+end": "go to the end", "enter": "confirm or new line", "escape": "cancel or close", "f2": "rename",
    "delete": "delete the selection",
}


def post(body):
    request = urllib.request.Request(url + "/v1/systemone", json.dumps(body).encode(), {"Content-Type": "application/json"})
    started = time.perf_counter()
    try:
        with urllib.request.urlopen(request, timeout=300) as reply:
            return json.load(reply)["answers"], time.perf_counter() - started
    except urllib.error.HTTPError as error:
        raise SystemExit("HTTP %s %s" % (error.code, error.read()[:600]))


def answer(value):
    return round(value["noul"], 4) if value["type"] == "noul" else {k: round(v, 4) for k, v in value["probabilities"].items() if v >= 0.0005}


def questions(request, mission):
    """Named variants, each sent alone, so accuracy and time can be compared one question at a time."""
    controls = {e["id"]: '%s "%s"' % (e["role"], e["name"]) for e in request["elements"]}
    listed = "\n".join("- " + c for c in controls.values()) or "(none, the window is empty)"
    choice = lambda text, criteria: {"type": "choice", "instructions": text, "criteria": criteria}
    noul = lambda text: {"type": "noul", "instructions": text}
    if not mission:
        state = "Application: %s\nUser request: %s\nControls in the window:\n%s" % (request["app"], request["text"], listed)
        bare = "Application: %s\nUser request: %s" % (request["app"], request["text"])
        direct = "Which control does this directly? If none does it directly, which menu, tab or section leads to it?"
        return [
            ("direct", state, choice(direct, dict(controls, none="nothing listed is related to the request"))),
            ("bare", bare, choice(direct, dict(controls, none="nothing listed is related to the request"))),
            ("names", bare, choice(direct, dict({v: None for v in controls.values()}, none="nothing listed is related to the request"))),
        ]
    # What the goal needs does not depend on the steps done: Lucy compares the two in code.
    goal = "Application: %s\nGoal: %s" % (request["app"], request["goal"])
    screen = goal + "\nFocused control: %s\nControls in the window:\n%s" % (request.get("focused") or "(none)", listed)
    history = "\n".join("- " + (h + " (%s)" % KEYS[h.split()[1].rstrip(":")] if h.startswith("pressed ctrl") else h) for h in request["history"]) or "(nothing yet)"
    kinds = {
        "write": "write words, numbers or a search in the document or field",
        "command": "use a command of the application: a button, a menu, a section or a shortcut",
        "ask": "it cannot be done here: a password, a private detail or a decision of the user is missing",
    }
    where = dict(kinds, open="first open another application, because the goal names or needs one that is not this one")
    return [
        ("kind", goal, choice("What does the goal need?", kinds)),
        ("kindscreen", screen, choice("What does the goal need?", kinds)),
        ("where", goal, choice("What does the goal need first?", where)),
        ("wherescreen", screen, choice("What does the goal need first?", where)),
        ("key", goal, choice("Which keyboard shortcut carries out the goal?", dict(KEYS, none="no shortcut does this"))),
    ] + ([("control", goal, choice("Which control carries out the goal? If none does it directly, which menu, tab or section leads to it?",
                                   dict(controls, none="nothing listed helps with the goal")))] if controls else []) + [
        ("status", goal + "\nSteps already done:\n" + history, choice("What is the state of the goal?", {
            "finished": "the steps already done achieved the goal", "unfinished": "the main step is still missing",
            "failed": "the last steps changed nothing"})),
        ("finished", goal + "\nSteps already done:\n" + history, noul("One of the steps already done is the action that the goal asks for, and it worked.")),
    ]


def main():
    cases = [json.loads(l) for l in open("tests/corpus/plans.jsonl", encoding="utf-8") if l.strip()]
    post({"state": "warm up", "questions": {"q": {"type": "noul", "instructions": "Is this a test?"}}})
    times = {}
    for index, case in enumerate(cases):
        row = {"i": index, "a": {}}
        for name, state, question in questions(case["request"], case["kind"] == "mission"):
            out, seconds = post({"state": state, "questions": {name: question}})
            times.setdefault(name, []).append(seconds)
            row["a"][name] = answer(out[name])
        print("ROW", label, json.dumps(row, separators=(",", ":"), ensure_ascii=False), flush=True)
    for name, values in times.items():
        values.sort()
        print("TIME %s %s p50=%.2f p95=%.2f n=%d" % (label, name, values[len(values) // 2], values[len(values) * 95 // 100], len(values)))
    for p in psutil.process_iter(["name"]):
        if (p.info["name"] or "").lower().startswith(process):
            m = p.memory_info()
            print("MEMORY %s %s peak=%d MB" % (label, p.info["name"], getattr(m, "peak_wset", m.rss) >> 20))


main()
