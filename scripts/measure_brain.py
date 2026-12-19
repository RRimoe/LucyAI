"""Measures the planner (voice/brain.py) on tests/corpus/plans.jsonl against a real model server.

    python scripts/measure_brain.py                      # the local model in models/llm.json
    python scripts/measure_brain.py --url http://127.0.0.1:8080/v1 --model qwen
    python scripts/measure_brain.py --brain              # what Lucy uses now (brain.json, escalation included)
    python scripts/measure_brain.py --limit 40 --lang it --kind mission --verbose

Prints: valid-plan rate, action / target / keys accuracy, median and 95th-percentile latency, escalations.
The corpus is synthetic (made-up screens and requests), so nothing personal is sent. brain.log and
brain-speed.json go to a scratch folder unless --keep-state is given. Standard library only.
For an external https server, the API key (if any) is read from the LUCY_MEASURE_KEY environment variable.
"""
import argparse
import importlib.util
import json
import os
import shutil
import statistics
import sys
import tempfile
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
CORPUS = ROOT / "tests" / "corpus" / "plans.jsonl"


def load_brain():
    spec = importlib.util.spec_from_file_location("lucy_brain_measure", ROOT / "voice" / "brain.py")
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def load_corpus(path=CORPUS):
    cases = []
    with open(path, encoding="utf-8") as lines:
        for line in lines:
            if line.strip():
                cases.append(json.loads(line))
    return cases


def judge(case, result):
    """{"action": bool, "target": bool|None, "keys": bool|None, ...} for one plan (None: not applicable)."""
    expect = case["expect"]
    verdict = {"action": result is not None and result["action"] in expect["actions"]}
    action = result["action"] if result else None
    if "targets" in expect and action in ("highlight", "invoke"):
        verdict["target"] = result.get("target") in expect["targets"]
    if "keys" in expect and action == "keys":
        verdict["keys"] = result.get("keys") in expect["keys"]
    if "apps" in expect and action == "open":
        verdict["app"] = result.get("app", "").lower() in (a.lower() for a in expect["apps"])
    if "text_contains" in expect and action == "type":
        text = result.get("text", "").lower()
        verdict["text"] = any(word.lower() in text for word in expect["text_contains"])
    return verdict


def percentile(values, share):
    if not values:
        return 0.0
    ordered = sorted(values)
    return ordered[min(len(ordered) - 1, int(round(share * (len(ordered) - 1))))]


def summarize(rows):
    total = len(rows)
    summary = {"cases": total, "valid": sum(1 for r in rows if r["result"] is not None)}
    for key in ("action", "target", "keys", "app", "text"):
        judged = [r["verdict"][key] for r in rows if r["verdict"].get(key) is not None]
        summary[key] = (sum(judged), len(judged))
    latencies = [r["seconds"] for r in rows]
    summary["median"] = statistics.median(latencies) if latencies else 0.0
    summary["p95"] = percentile(latencies, 0.95)
    summary["escalated"] = sum(1 for r in rows if r["escalated"])
    summary["reasons"] = {}
    for r in rows:
        if r["result"] is None:
            summary["reasons"][r["reason"]] = summary["reasons"].get(r["reason"], 0) + 1
    summary["low"] = sum(1 for r in rows if r["result"] and r["result"].get("confidence") == "low")
    return summary


def report(summary, out=sys.stdout):
    def rate(pair):
        hit, n = pair
        return f"{hit}/{n} ({100.0 * hit / n:.1f}%)" if n else "-"
    total = summary["cases"]
    out.write(f"cases            {total}\n")
    out.write(f"valid plans      {rate((summary['valid'], total))}\n")
    out.write(f"action accuracy  {rate(summary['action'])}\n")
    out.write(f"target accuracy  {rate(summary['target'])}\n")
    out.write(f"keys accuracy    {rate(summary['keys'])}\n")
    out.write(f"open app         {rate(summary['app'])}\n")
    out.write(f"typed text       {rate(summary['text'])}\n")
    out.write(f"latency median   {summary['median']:.1f} s, 95th percentile {summary['p95']:.1f} s\n")
    out.write(f"confidence low   {summary['low']}\n")
    out.write(f"escalated        {summary['escalated']}\n")
    if summary["reasons"]:
        out.write("no plan          " + ", ".join(f"{k} {v}" for k, v in sorted(summary["reasons"].items())) + "\n")


def run(brain, cases, config, verbose=False, out=sys.stdout):
    rows = []
    for case in cases:
        states = []
        brain.on_status = states.append
        brain.on_eta = None
        started = time.monotonic()
        result = brain.plan(json.loads(json.dumps(case["request"])), dict(config))  # complete() marks its config
        seconds = time.monotonic() - started
        row = {"id": case["id"], "result": result, "seconds": seconds, "reason": brain.last_reason or "invalid",
               "escalated": "escalated" in states, "verdict": judge(case, result)}
        rows.append(row)
        if verbose:  # Case ids and fixed codes only.
            got = result["action"] if result else "none:" + row["reason"]
            out.write(f"{case['id']:<32} {got:<14} {'ok' if row['verdict']['action'] else 'MISS':<5} {seconds:5.1f}s"
                      f"{'  escalated' if row['escalated'] else ''}\n")
            out.flush()
    brain.on_status = None
    return rows


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    parser.add_argument("--corpus", default=str(CORPUS))
    parser.add_argument("--llm-json", help="an llm.json (default: models/llm.json)")
    parser.add_argument("--url", help="an OpenAI-compatible /v1 endpoint instead of llm.json")
    parser.add_argument("--model", default="", help="model name for --url")
    parser.add_argument("--brain", action="store_true", help="use Lucy's current brain choice (brain.json)")
    parser.add_argument("--limit", type=int, default=0)
    parser.add_argument("--lang", choices=("it", "en"))
    parser.add_argument("--kind", choices=("plan", "mission"))
    parser.add_argument("--verbose", action="store_true")
    parser.add_argument("--json", action="store_true", help="also print the summary as JSON")
    parser.add_argument("--keep-state", action="store_true", help="use the real brain.log and brain-speed.json")
    args = parser.parse_args(argv)

    scratch = None
    if not args.keep_state:
        scratch = tempfile.mkdtemp(prefix="lucy-measure-")
        os.environ["LOCALAPPDATA"] = scratch
    try:
        brain = load_brain()
        if args.url:
            url = args.url.rstrip("/")
            if brain.loopback(url):
                config = {"url": url, "model": args.model}
            else:
                key = brain.clean_key(os.environ.get("LUCY_MEASURE_KEY", ""))
                config = {"url": url, "model": args.model, "external": True,
                          **({"key": brain._Secret(key)} if key else {})}
                if not brain.allowed(url, True):
                    parser.error("the url must be https, or http on this PC")
        elif args.brain:
            config = brain.load_config()
        else:
            config = brain.load_local(args.llm_json)
        if not config:
            parser.error("no model configured: give --url, --llm-json or install the local model")
        cases = [c for c in load_corpus(args.corpus)
                 if (not args.lang or c["lang"] == args.lang) and (not args.kind or c["kind"] == args.kind)]
        if args.limit > 0:
            cases = cases[:args.limit]
        summary = summarize(run(brain, cases, config, args.verbose))
        report(summary)
        if args.json:
            print(json.dumps(summary))
        return 0
    finally:
        if scratch:
            shutil.rmtree(scratch, ignore_errors=True)


if __name__ == "__main__":
    sys.exit(main())
