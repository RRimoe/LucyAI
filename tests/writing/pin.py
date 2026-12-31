"""Exact size and SHA-256 of model files at a pinned commit, from Hugging Face's own file list."""
import json, urllib.request
U = "unsloth/gemma-4-%s-GGUF"
FILES = [("E2B-it-qat", "66a399f68ddd113b06dff02fca9523e55465d11d", ("gemma-4-E2B-it-qat-UD-Q4_K_XL.gguf", "mtp-gemma-4-E2B-it.gguf")),
         ("E4B-it-qat", "8c5a9e4fd5482e2be20fe0bf013b4c262a8f4265", ("gemma-4-E4B-it-qat-UD-Q4_K_XL.gguf", "mtp-gemma-4-E4B-it.gguf")),
         ("12B-it-qat", "980b060c40a8539ac159e0501a3e0f66a6365af3", ("gemma-4-12B-it-qat-UD-Q4_K_XL.gguf", "mtp-gemma-4-12B-it.gguf")),
         ("26B-A4B-it-qat", "7b92b5b28818151e8669af2e45e88d6086f490dd", ("gemma-4-26B-A4B-it-qat-UD-Q4_K_XL.gguf", "mtp-gemma-4-26B-A4B-it.gguf")),
         ("26B-A4B-it", "c099eb48e663fd284577b04978a94ffccb261841", ("gemma-4-26B-A4B-it-UD-IQ3_S.gguf",))]
for name, commit, wanted in FILES:
    repo = U % name
    with urllib.request.urlopen("https://huggingface.co/api/models/%s/tree/%s?recursive=true" % (repo, commit), timeout=60) as reply:
        for f in json.load(reply):
            if f["path"] in wanted: print("PIN", "https://huggingface.co/%s/resolve/%s/%s" % (repo, commit, f["path"]), f["size"], f["lfs"]["oid"])
