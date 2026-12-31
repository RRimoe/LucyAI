"""Plays Lucy's own requests (requests.jsonl) to one model through llama-server and checks the answers.
usage: run.py <name> <repo> <file> [minutes] [talk]  (talk: only conversation and summaries, today's instructions against the new ones)
    Runs in GitHub Actions; standard library only."""
import json, os, re, subprocess, sys, time, urllib.parse, urllib.request
name, repo, file = sys.argv[1:4]
limit = float(sys.argv[4]) * 60 if len(sys.argv) > 4 else 2400
here = os.path.dirname(os.path.abspath(__file__))
HF = "https://huggingface.co/"
BASE = ("unsloth/Qwen3.5-2B-GGUF", "Qwen3.5-2B-Q4_K_M.gguf")
def sh(cmd): subprocess.run(cmd, check=True)
def fetch(repo, file):
    path = os.path.basename(file)
    if not os.path.exists(path): sh(["curl", "-sSfL", "--retry", "3", "-o", path, HF + repo + "/resolve/main/" + file])
    return path
def post(url, body, form=False, timeout=900):
    data = urllib.parse.urlencode(body).encode() if form else json.dumps(body).encode()
    r = urllib.request.Request(url, data, {} if form else {"Content-Type": "application/json"})
    with urllib.request.urlopen(r, timeout=timeout) as reply: return json.load(reply)
def ready(url, seconds):
    end = time.time() + seconds
    while time.time() < end:
        try: urllib.request.urlopen(url, timeout=3); return True
        except Exception: time.sleep(1)
    return False
def bench(path):
    out = subprocess.run([tool("llama-bench"), "-m", path, "-p", "256", "-n", "32", "-r", "2", "-o", "json"], capture_output=True, text=True)
    try: return [round(t["avg_ts"], 1) for t in json.loads(out.stdout)]
    except Exception: return [out.stderr[-600:]]
def tool(t): return subprocess.run(["find", "llama", "-name", t, "-type", "f"], capture_output=True, text=True).stdout.split("\n")[0]
def grammar(text):
    try: found = post("http://127.0.0.1:8081/v2/check", {"language": "it", "text": text, "disabledCategories": "TYPOGRAPHY,CASING,STYLE,REDUNDANCY"}, True, 60)["matches"]
    except Exception as e: return ["?" + str(e)[:80]]
    return [m["rule"]["id"] + ":" + m["context"]["text"][m["context"]["offset"]:][:m["context"]["length"]] for m in found]

model = fetch(repo, file)
if "-00001-of-" in file: fetch(repo, file.replace("-00001-of-", "-00002-of-"))
speed = {"candidate": bench(model)}
base = fetch(*BASE); speed["qwen3.5-2b"] = bench(base) if base != model else speed["candidate"]
log = open("server.log", "w")
server = subprocess.Popen([tool("llama-server"), "-m", model, "--host", "127.0.0.1", "--port", "8080", "-c", "4096", "-np", "1", "--no-webui"] + os.environ.get("EXTRA", "").split(), stdout=log, stderr=log)
if not ready("http://127.0.0.1:8080/health", 420):
    print("FAILED TO LOAD", name, open("server.log").read()[-3000:]); sys.exit(1)
talk = "talk" in sys.argv[4:]
def lines(file, tag=""): return [dict(json.loads(l), tag=tag) for l in open(here + "/" + file, encoding="utf-8")]
cases = {c["id"]: c for c in lines("cases-talk.jsonl" if talk else "cases.jsonl")}
requests = lines("requests-talk-old.jsonl", "@old") + lines("requests-talk-new.jsonl", "@new") if talk else lines("requests.jsonl")
start, rows = time.time(), []
for seed in (1, 2, 3) if talk else (1, 2):
    for r in requests:
        case = cases[r["id"]]
        if seed == 2 and case["kind"] in ("mail", "table"): continue # Almost greedy: a second run says the same.
        if time.time() - start > limit: break
        body = dict(r["body"], seed=seed, model=name)
        t = time.time()
        try:
            reply = post("http://127.0.0.1:8080/v1/chat/completions", body)
            text, timing = reply["choices"][0]["message"].get("content") or "", reply.get("timings", {})
            thought = len(reply["choices"][0]["message"].get("reasoning_content") or "")
        except Exception as e: text, timing, thought = "ERROR " + str(e), {}, 0
        if "</think>" in text: thought, text = len(text), text[text.rindex("</think>") + 8:]
        text = text.strip()
        if case["kind"] == "mail":
            try: m = json.loads(text); text = m["subject"] + "\n" + m["body"]
            except Exception: text = "INVALID " + text
        elif case["kind"] == "table":
            try:
                m = json.loads(text)
                if any(len(x) != len(m["columns"]) for x in m["rows"]): text = "INVALID " + text
            except Exception: text = "INVALID " + text
        flags = re.I | re.M
        lost = [p for p in case["keep"] if not re.search(p, text, flags)]
        bad = [p for p in case["avoid"] if re.search(p, text, flags)]
        ok = bool(text) and not lost and not bad and not text.startswith(("INVALID", "ERROR"))
        lt = grammar(text) if case["kind"] != "table" and r["id"] != "mail-english" else []
        rows.append(dict(id=r["id"] + r["tag"], kind=case["kind"], seed=seed, ok=ok, lost=lost, bad=bad, lt=lt, words=len(text.split()), s=round(time.time() - t, 1),
                         pps=round(timing.get("prompt_per_second") or 0, 1), tps=round(timing.get("predicted_per_second") or 0, 1), thought=thought, text=text))
        print("ROW " + json.dumps(dict(rows[-1], model=name), ensure_ascii=False), flush=True)
status = open("/proc/%d/status" % server.pid).read()
peak = int(re.search(r"VmHWM:\s+(\d+)", status).group(1)) / 1e6
server.kill()
kinds = {k: "%d/%d" % (sum(r["ok"] for r in rows if r["kind"] == k), sum(r["kind"] == k for r in rows)) for k in ("mail", "prose", "chat", "sum", "table")}
for tag in ("@old", "@new") if talk else (): kinds[tag] = "%d/%d" % (sum(r["ok"] for r in rows if r["id"].endswith(tag)), sum(r["id"].endswith(tag) for r in rows))
words = sum(r["words"] for r in rows if r["kind"] != "table" and r["id"] != "mail-english")
print(subprocess.run([tool("llama-server"), "--version"], capture_output=True, text=True).stderr[:200])
print("TOTAL " + json.dumps(dict(model=name, extra=os.environ.get("EXTRA", ""), repo=repo, file=file, gb=round(os.path.getsize(model) / 1e9, 2), ok=sum(r["ok"] for r in rows), of=len(rows), kinds=kinds,
      lt_per_100_words=round(100 * sum(len(r["lt"]) for r in rows) / max(1, words), 2), words=words, thought=sum(r["thought"] for r in rows), rss_gb=round(peak, 2), bench=speed,
      seconds=round(time.time() - start))))
