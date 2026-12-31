"""Lists GGUF files, sizes and licences of candidate repositories on Hugging Face."""
import json, re, urllib.request, urllib.parse
REPOS = """datarum/MinervaE-20B-A3B-Instruct-GGUF sapienzanlp/MinervaE-20B-A3B-Instruct prism-ml/Ternary-Bonsai-2.5-27B-GGUF domyn/Domyn-Edge-Teacher-IF-GGUF VillanovaAI/Villanova2-2B-GGUF
bartowski/utter-project_EuroLLM-22B-Instruct-2512-GGUF mradermacher/EuroLLM-9B-Instruct-2512-GGUF""".split()
def get(path):
    with urllib.request.urlopen(urllib.request.Request("https://huggingface.co/api/models" + path, headers={"User-Agent": "model-survey"}), timeout=60) as r:
        return json.load(r)
for repo in REPOS:
    try:
        info = get("/" + repo)
        print("##", repo, info["sha"], "licence:", (info.get("cardData") or {}).get("license"), (info.get("cardData") or {}).get("license_name"), "base:", (info.get("cardData") or {}).get("base_model"), "downloads:", info.get("downloads"))
        for f in get("/" + repo + "/tree/main?recursive=true"):
            if f["path"].endswith(".gguf"): print("  ", f["path"], round(f["size"] / 1e9, 2))
    except Exception as e: print("##", repo, "ERROR", e)
