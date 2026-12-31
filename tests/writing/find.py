"""Lists GGUF files, sizes and licences of candidate repositories on Hugging Face."""
import json, re, urllib.request, urllib.parse
REPOS = """unsloth/Qwen3.5-2B-GGUF unsloth/Qwen3.5-0.8B-GGUF unsloth/Qwen3.5-4B-GGUF unsloth/Qwen3.5-9B-GGUF
prism-ml/Ternary-Bonsai-2-2B-gguf prism-ml/Ternary-Bonsai-2-4B-gguf prism-ml/Ternary-Bonsai-2-9B-gguf prism-ml/Ternary-Bonsai-2-27B-gguf
google/gemma-4-E2B-it-qat-q4_0-gguf google/gemma-4-E4B-it-qat-q4_0-gguf google/gemma-4-12B-it-qat-q4_0-gguf google/gemma-4-26B-A4B-it-qat-q4_0-gguf
unsloth/gemma-4-E2B-it-qat-GGUF unsloth/gemma-4-E4B-it-qat-GGUF unsloth/gemma-4-12B-it-qat-GGUF unsloth/gemma-4-26B-A4B-it-GGUF unsloth/gemma-4-26B-A4B-it-qat-GGUF
ibm-granite/granite-4.2-3b-GGUF ibm-granite/granite-4.2-8b-GGUF unsloth/granite-4.2-3b-GGUF unsloth/granite-4.2-8b-GGUF
unsloth/Ministral-3-3B-Instruct-2512-GGUF unsloth/Ministral-3-8B-Instruct-2512-GGUF
LiquidAI/LFM3-1.7B-GGUF LiquidAI/LFM2.5-8B-A1B-GGUF prithivMLmods/Domyn-Edge-SFT-GGUF domyn/Domyn-Edge-SFT AlmawaveLabs/Velvet2-3B
unsloth/Qwen3.6-35B-A3B-GGUF unsloth/Qwen4-35B-A3B-GGUF unsloth/Qwen3.8-27B-GGUF unsloth/gpt-oss-20b-GGUF""".split()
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
for words in ("bonsai 2 gguf", "minerva gguf", "minervae", "villanova 2b", "eurollm gguf", "domyn edge", "qwen4 gguf", "gemma 4 12b qat gguf", "granite 4.2 gguf"):
    print("??", words, [m["id"] for m in get("?search=" + urllib.parse.quote(words) + "&sort=downloads&direction=-1&limit=12")])
