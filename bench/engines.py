"""Replays Lucy's own recorded requests against several llama-server builds and flag sets on one machine.
Usage: engines.py <work folder> <x64|arm64>. Runs in GitHub Actions only; nothing here ships with Lucy."""
import http.server, io, json, os, re, socketserver, statistics, subprocess, sys, threading, time, urllib.request, zipfile
import psutil

ROOT, ARCH = os.path.abspath(sys.argv[1]), sys.argv[2]
OLD = "b12939"
D3 = "https://huggingface.co/ggml-org/vllm-d3-lite-GGUF/resolve/0d544132bc35075d6346013f56454ea6dc19e640/vllm-d3-lite-Q8_0.gguf"
QWEN = "https://huggingface.co/unsloth/Qwen3.5-2B-GGUF/resolve/f6d5376be1edb4d416d56da11e5397a961aca8ae/Qwen3.5-2B-Q4_K_M.gguf"
MTP = "unsloth/Qwen3.5-2B-MTP-GGUF"
PORT, PROXY = 8130, 8131

def get(url, data=None, timeout=300, headers=None):
    head = {"User-Agent": "engines-bench", **(headers or {})}
    if data is not None: head["Content-Type"] = "application/json"
    with urllib.request.urlopen(urllib.request.Request(url, data, head), timeout=timeout) as r: return r.read()

def fetch(url, folder):
    os.makedirs(folder, exist_ok=True)
    path = os.path.join(folder, url.rsplit("/", 1)[1])
    if not os.path.exists(path):
        with urllib.request.urlopen(urllib.request.Request(url, headers={"User-Agent": "engines-bench"}), timeout=120) as r, open(path, "wb") as f:
            while True:
                block = r.read(1 << 20)
                if not block: break
                f.write(block)
    print("file", os.path.basename(path), os.path.getsize(path), flush=True)
    return path

def build(tag, kind):
    folder = os.path.join(ROOT, "tools", tag + "-" + kind)
    if not os.path.exists(os.path.join(folder, "llama-server.exe")):
        z = fetch(f"https://github.com/ggml-org/llama.cpp/releases/download/{tag}/llama-{tag}-bin-win-{kind}.zip", os.path.join(ROOT, "zips"))
        with zipfile.ZipFile(z) as f: f.extractall(folder)
    return os.path.join(folder, "llama-server.exe")

class Server:
    def __init__(self, exe, model, flags, name="run"):
        self.log = open(os.path.join(ROOT, re.sub(r"\W+", "-", name) + ".log"), "wb")
        begin = time.time()
        self.p = subprocess.Popen([exe, "-m", model, "--host", "127.0.0.1", "--port", str(PORT), "-c", "4096", "-np", "1", *flags], stdout=self.log, stderr=subprocess.STDOUT)
        while True:
            if self.p.poll() is not None or time.time() - begin > 180: self.stop(); raise RuntimeError("no start: " + self.tail())
            try: get(f"http://127.0.0.1:{PORT}/health", timeout=5); break
            except Exception: time.sleep(.05)
        self.load = time.time() - begin
    def tail(self): return open(self.log.name, errors="replace").read()[-1500:]
    def memory(self):
        m = psutil.Process(self.p.pid).memory_info()
        return f"peak {getattr(m, 'peak_wset', m.rss) >> 20} MB, private {getattr(m, 'private', m.vms) >> 20} MB"
    def stop(self):
        if self.p.poll() is None: self.p.kill(); self.p.wait()
        self.log.close()
    def __enter__(self): return self
    def __exit__(self, *a): self.stop()

recorded = []
class Proxy(http.server.BaseHTTPRequestHandler):
    def do_POST(self):
        body = self.rfile.read(int(self.headers["Content-Length"]))
        recorded.append((self.path, body))
        try: status, out = 200, get(f"http://127.0.0.1:{PORT}{self.path}", body)
        except urllib.error.HTTPError as e: status, out = e.code, e.read()
        self.send_response(status); self.send_header("Content-Type", "application/json"); self.send_header("Content-Length", str(len(out))); self.end_headers(); self.wfile.write(out)
    def log_message(self, *a): pass

def record(run, exe, model, flags):
    recorded.clear()
    with Server(exe, model, flags):
        print(subprocess.run(run, capture_output=True, text=True, errors="replace").stdout[-1500:], flush=True)
    return list(recorded)

def tops(raw):
    return {k: (max(v["probabilities"], key=v["probabilities"].get), v["probabilities"]) for k, v in json.loads(raw)["answers"].items()}

truth = {}
def replay(name, requests, exe, model, flags, kind):
    try:
        with Server(exe, model, flags, name) as s:
            times, out, same, drift = [], [], 0, 0.0
            sums = dict.fromkeys(["cache_n", "prompt_n", "prompt_ms", "predicted_n", "predicted_ms", "draft_n", "draft_n_accepted"], 0)
            for path, body in requests:
                t = time.time(); raw = get(f"http://127.0.0.1:{PORT}{path}", body); times.append(time.time() - t)
                reply = json.loads(raw)
                if kind == "decide":
                    out.append(tops(raw)["step"])
                else:
                    out.append(reply["choices"][0]["message"]["content"])
                    for k in sums: sums[k] += (reply.get("timings") or {}).get(k, 0)
            base = truth.setdefault(kind, out)
            if kind == "decide":
                same = sum(a[0] == b[0] for a, b in zip(out, base))
                drift = max(abs(a[1][k] - b[1][k]) for a, b in zip(out, base) for k in a[1])
                extra = f"same answer {same}/{len(out)}, biggest probability change {drift:.3f}"
            else:
                extra = (f"prompt {sums['prompt_n']} read at {sums['prompt_n'] * 1000 / max(1, sums['prompt_ms']):.0f}/s, {sums['cache_n']} reused; "
                         f"written {sums['predicted_n']} at {sums['predicted_n'] * 1000 / max(1, sums['predicted_ms']):.1f}/s; drafts {sums['draft_n_accepted']}/{sums['draft_n']}")
            print(f"RESULT {kind} | {name} | load {s.load:.1f}s | total {sum(times):.1f}s p50 {statistics.median(times):.2f}s | {extra} | {s.memory()}", flush=True)
    except Exception as e:
        print(f"RESULT {kind} | {name} | FAILED {str(e)[-900:]}", flush=True)

def grouped(name, requests, exe, model, flags):
    """Consecutive questions about the same state: one request each, or all in one request."""
    groups = {}
    for path, body in requests:
        b = json.loads(body); groups.setdefault(b["state"], []).append(b["questions"]["step"])
    groups = [(s, q) for s, q in groups.items() if len(q) > 1][:12]
    print("groups", len(groups), "questions", sum(len(q) for _, q in groups), flush=True)
    with Server(exe, model, flags) as s:
        url = f"http://127.0.0.1:{PORT}/v1/systemone"
        t, apart = time.time(), []
        for state, qs in groups:
            for q in qs: apart.append(tops(get(url, json.dumps({"state": state, "questions": {"q": q}}).encode()))["q"])
        a = time.time() - t; t, joined = time.time(), []
        for state, qs in groups:
            r = tops(get(url, json.dumps({"state": state, "questions": {f"q{i}": q for i, q in enumerate(qs)}}).encode()))
            joined += [r[f"q{i}"] for i in range(len(qs))]
        b = time.time() - t
        drift = max(abs(x[1][k] - y[1][k]) for x, y in zip(apart, joined) for k in x[1])
        print(f"RESULT grouped | {name} | apart {a:.1f}s | together {b:.1f}s | same {sum(x[0] == y[0] for x, y in zip(apart, joined))}/{len(apart)}, drift {drift:.3f}", flush=True)

def newest():
    token = {"Authorization": "Bearer " + os.environ["GITHUB_TOKEN"]}
    new = json.loads(get("https://api.github.com/repos/ggml-org/llama.cpp/releases?per_page=10", headers=token))
    new = next(r for r in new if any(a["name"].endswith("bin-win-cpu-x64.zip") for a in r["assets"]))
    for a in new["assets"]:
        if "-win-" in a["name"]: print("asset", a["name"], a["size"], a.get("digest"))
    return new["tag_name"]

def mixed():
    """Lucy's own requests with the four instruction texts in turns, as in a working day."""
    tests, models = os.path.join("bin", "Tests.exe"), os.path.join(ROOT, "models", "llm")
    qwen, old = fetch(QWEN, models), build(OLD, "cpu-x64")
    url = f"http://127.0.0.1:{PROXY}/v1"
    threading.Thread(target=socketserver.ThreadingTCPServer(("127.0.0.1", PROXY), Proxy).serve_forever, daemon=True).start()
    a = record([tests, "--plans", url, "9", "0", "unseen.jsonl"], old, qwen, ["--no-webui"])
    b = record([tests, "--plans", url, "25", "0", "plans.jsonl"], old, qwen, ["--no-webui"])
    c = record([tests, "--mails", url], old, qwen, ["--no-webui"])[:8]
    out = []
    while a or b or c:
        for part in (a, c, b):
            if part: out.append(part.pop(0))
    print("recorded", len(out), flush=True)
    return old, qwen, models, out

def second(which):
    print("cpu", os.environ.get("PROCESSOR_IDENTIFIER"), psutil.cpu_count(False), psutil.cpu_count(), flush=True)
    new = newest(); old, qwen, models, out = mixed(); cur = build(new, "cpu-x64"); ui = ["--no-webui"]
    if which == "cache":
        for name, flags in [("default", []), ("cram 0", ["-cram", "0"]), ("cram 256", ["-cram", "256"]), ("cram 512", ["-cram", "512"]),
                            ("cram 512, 4 checkpoints", ["-cram", "512", "-ctxcp", "4"]), ("default again", [])]:
            replay("b12939 " + name, out, old, qwen, ui + flags, "chat")
    elif which == "mtp":
        # Same file name as the plain model: it needs a folder of its own.
        mtp = fetch(f"https://huggingface.co/{MTP}/resolve/main/Qwen3.5-2B-Q4_K_M.gguf", os.path.join(models, "mtp"))
        d3, all_threads = fetch(D3, models), str(psutil.cpu_count())
        for n in (0, 1, 2, 3, 0):
            replay(f"{new} mtp {n}", out, cur, mtp, ui + ["-cram", "512"] + (["--spec-type", "draft-mtp", "--spec-draft-n-max", str(n)] if n else []), "chat")
        for name, flags in [("plain", []), ("batch on all threads", ["-tb", all_threads]), ("all threads", ["-t", all_threads]), ("plain again", [])]:
            replay(f"{new} {name}", out, cur, qwen, ui + ["-cram", "512"] + flags, "chat")
        decide = []
        for line in list(open(os.path.join("tests", "corpus", "unseen.jsonl"), encoding="utf-8"))[::4]:
            r = json.loads(line)["request"]
            options = {e["id"]: f"{e['role']} {e['name']}" for e in r["elements"]}
            state = f"Application: {r['app']}\nGoal: {r.get('goal') or r['text']}\nControls in the window:\n" + "\n".join(options.values())
            if len(options) > 1: decide.append(("/v1/systemone", json.dumps({"state": state, "questions": {"step": {"type": "choice", "instructions": "Which control carries out the goal?", "criteria": options}}}).encode()))
        for name, flags in [("warm-up", []), ("plain", []), ("batch on all threads", ["-tb", all_threads]), ("all threads", ["-t", all_threads]), ("ub 512", ["-ub", "512"]), ("plain again", [])]:
            replay(f"{new} {name}", decide, cur, d3, ui + ["-b", "2048", "-ub", "2048"] + flags, "decide")
    else:
        repo = "https://huggingface.co/unsloth/gemma-4-E2B-it-qat-GGUF/resolve/main/"
        gemma = fetch(repo + "gemma-4-E2B-it-qat-UD-Q4_K_XL.gguf", models)
        try: draft = fetch(repo + "mtp-gemma-4-E2B-it.gguf", models)
        except Exception: draft = fetch(repo + "MTP/mtp-gemma-4-E2B-it.gguf", models)
        spec = lambda n: ["-md", draft, "--spec-type", "draft-mtp", "--spec-draft-n-max", str(n)]
        for name, exe, flags in [("b12939", old, []), (new, cur, []), (new + " mtp 1", cur, spec(1)), (new + " mtp 2", cur, spec(2)), (new + " mtp 3", cur, spec(3)),
                                 (new + " cram 512", cur, ["-cram", "512"]), ("b12939 again", old, [])]:
            replay("gemma " + name, out, exe, gemma, ui + flags, "chat")

def main():
    print("cpu", os.environ.get("PROCESSOR_IDENTIFIER"), psutil.cpu_count(False), psutil.cpu_count(), flush=True)
    token = {"Authorization": "Bearer " + os.environ["GITHUB_TOKEN"]}
    new = json.loads(get("https://api.github.com/repos/ggml-org/llama.cpp/releases?per_page=10", headers=token))
    new = next(r for r in new if any(a["name"].endswith("bin-win-cpu-x64.zip") for a in r["assets"]))
    for a in new["assets"]:
        if "-win-" in a["name"]: print("asset", a["name"], a["size"], a.get("digest"))
    new = new["tag_name"]
    models = os.path.join(ROOT, "models", "llm")
    d3, qwen = fetch(D3, models), fetch(QWEN, models)
    files = [f["rfilename"] for f in json.loads(get(f"https://huggingface.co/api/models/{MTP}"))["siblings"]]
    print("mtp files", files)
    mtp = fetch(f"https://huggingface.co/{MTP}/resolve/main/" + next(f for f in files if "Q4_K_M" in f), models)
    old = build(OLD, "cpu-x64"); cur = build(new, "cpu-x64")
    ui, big = ["--no-webui"], ["-b", "2048", "-ub", "2048"]
    threading.Thread(target=socketserver.ThreadingTCPServer(("127.0.0.1", PROXY), Proxy).serve_forever, daemon=True).start()
    os.makedirs(os.path.join(ROOT, "models"), exist_ok=True)
    json.dump({"url": f"http://127.0.0.1:{PROXY}/v1", "model": "d3-lite", "server": os.path.relpath(old, ROOT), "gguf": os.path.relpath(d3, ROOT), "ctx": 4096, "kind": "decision"},
              open(os.path.join(ROOT, "models", "steps.json"), "w"))
    tests = os.path.join("bin", "Tests.exe")
    decide = record([tests, "--decide", ROOT, "5", "0", "unseen.jsonl"], old, d3, ui + big)
    plans = record([tests, "--plans", f"http://127.0.0.1:{PROXY}/v1", "5", "0", "unseen.jsonl"], old, qwen, ui)
    print("recorded", len(decide), len(plans), flush=True)
    print("raw", get_raw(old, d3, ui + big, decide[1]))
    for name, exe, flags in [("b12939 today", old, ui + big), (new, cur, ui + big), ("b12939 ub512", old, ui), ("b12939 all threads", old, ui + big + ["-t", str(psutil.cpu_count())])]:
        replay(name, decide, exe, d3, flags, "decide")
    grouped("b12939", decide, old, d3, ui + big); grouped(new, decide, cur, d3, ui + big)
    grouped("b12939 np4", decide, old, d3, ["--no-webui", "-np", "4", "-kvu"] + big)
    spec = lambda n: ui + ["--spec-type", "draft-mtp", "--spec-draft-n-max", str(n)]
    chat = [("b12939 today", old, qwen, ui), (new, cur, qwen, ui), (new + " mtp file, off", cur, mtp, ui), (new + " mtp 1", cur, mtp, spec(1)), (new + " mtp 2", cur, mtp, spec(2)),
            (new + " mtp 3", cur, mtp, spec(3)), ("b12939 mtp 2", old, mtp, spec(2)), (new + " ngram", cur, qwen, ui + ["--spec-type", "ngram-simple"]),
            (new + " step0", cur, qwen, ui + ["-cms", "0"]), ("b12939 again", old, qwen, ui)]
    if ARCH == "arm64":
        arm = build(new, "cpu-arm64")
        replay(new + " native arm64", decide, arm, d3, ui + big, "decide")
        chat = chat[:2] + [(new + " native arm64", arm, qwen, ui), (new + " native arm64 mtp 2", arm, mtp, spec(2))]
    else:
        gpu = build(new, "vulkan-x64")
        replay(new + " vulkan build, no gpu", decide, gpu, d3, ui + big, "decide")
        chat.insert(2, (new + " vulkan build, no gpu", gpu, qwen, ui))
        print(subprocess.run([gpu, "--list-devices"], capture_output=True, text=True).stdout)
    for name, exe, model, flags in chat: replay(name, plans, exe, model, flags, "chat")

def get_raw(exe, model, flags, request):
    with Server(exe, model, flags): return get(f"http://127.0.0.1:{PORT}{request[0]}", request[1]).decode()[:1500]

if len(sys.argv) > 3: second(sys.argv[3])
else: main()
