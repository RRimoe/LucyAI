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
    controls = {e["id"]: '%s "%s"' % (e["role"], e["name"]) for e in request["elements"]}
    listed = "\n".join("- " + c for c in controls.values()) or "(none, the window is empty)"
    if not mission:
        state = "Application: %s\nUser request: %s\nControls in the window:\n%s" % (request["app"], request["text"], listed)
        which = "Which control does what the user asks, or is the menu, tab or section where it is usually found?"
        return state, {
            "control": {"type": "choice", "instructions": which, "criteria": dict(controls, none="no control here can lead to it")},
            "related": {"type": "noul", "instructions": "The user request is about something that can be done with one of these controls."},
        }, None
    history = "\n".join("- " + h for h in request["history"]) or "(nothing yet)"
    state = "Application now open: %s\nGoal: %s\nSteps already done:\n%s\nFocused control: %s\nControls in the window:\n%s" % (
        request["app"], request["goal"], history, request.get("focused") or "(none)", listed)
    if request.get("stuck"):
        state += "\nThe last steps were repeated and changed nothing."
    actions = {
        "open": "open or switch to another application, because the goal needs an application that is not the one open now",
        "type": "type the text that the goal asks to write",
        "press": "press one of the controls in the window",
        "keys": "press a keyboard shortcut, such as save, select all, copy, undo or bold",
        "ask": "ask the user, because something needed is missing, private, or impossible here",
        "done": "nothing: the steps already done complete the goal",
    }
    staged = {
        "done": {"type": "noul", "instructions": "The steps already done complete the whole goal. Nothing is left to do."},
        "otherapp": {"type": "noul", "instructions": "The goal needs an application different from the one open now."},
        "action": {"type": "choice", "instructions": "What is the next step towards the goal?", "criteria": actions},
        "key": {"type": "choice", "instructions": "Which keyboard shortcut carries out the goal?", "criteria": dict(KEYS, none="no shortcut does this")},
    }
    if controls:
        staged["control"] = {"type": "choice", "instructions": "Which control should be pressed next to reach the goal?",
                             "criteria": dict(controls, none="no control here helps")}
    flat = {k: v for k, v in actions.items() if k not in ("press", "keys")}
    flat.update({k: "press the shortcut: " + v for k, v in KEYS.items()})
    flat.update({k: "press the " + v for k, v in controls.items()})
    return state, staged, {"next": {"type": "choice", "instructions": "What is the single next step towards the goal?", "criteria": flat}}


def main():
    cases = [json.loads(l) for l in open("tests/corpus/plans.jsonl", encoding="utf-8") if l.strip()]
    post({"state": "warm up", "questions": {"q": {"type": "noul", "instructions": "Is this a test?"}}})
    times = {}
    for index, case in enumerate(cases):
        mission = case["kind"] == "mission"
        state, first, second = questions(case["request"], mission)
        out, seconds = post({"state": state, "questions": first})
        times.setdefault(case["kind"] + " staged", []).append(seconds)
        row = {"i": index, "s": round(seconds, 2), "a": {k: answer(v) for k, v in out.items()}}
        if second:
            out, seconds = post({"state": state, "questions": second})
            times.setdefault("mission flat", []).append(seconds)
            row["a"].update({k: answer(v) for k, v in out.items()})
        print("ROW", label, json.dumps(row, separators=(",", ":")), flush=True)
    for name, values in times.items():
        values.sort()
        print("TIME %s %s p50=%.2f p95=%.2f n=%d" % (label, name, values[len(values) // 2], values[len(values) * 95 // 100], len(values)))
    for p in psutil.process_iter(["name"]):
        if (p.info["name"] or "").lower().startswith(process):
            m = p.memory_info()
            print("MEMORY %s %s peak=%d MB" % (label, p.info["name"], getattr(m, "peak_wset", m.rss) >> 20))


main()
