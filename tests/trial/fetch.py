"""Development-only: downloads one GGUF of a Hugging Face repo, the first of the wanted quantizations. fetch.py REPO FOLDER QUANT..."""
import json, sys, urllib.request

repo, folder, quants = sys.argv[1], sys.argv[2], sys.argv[3:]
info = json.load(urllib.request.urlopen("https://huggingface.co/api/models/%s?blobs=true" % repo))
files = [f for f in info["siblings"] if f["rfilename"].endswith(".gguf") and "mmproj" not in f["rfilename"].lower()]
print(repo, info["sha"], (info.get("cardData") or {}).get("license"), [(f["rfilename"], f.get("size", 0) >> 20) for f in files])
name = next(f["rfilename"] for q in quants for f in files if q.lower() in f["rfilename"].lower())
print("USING", name)
urllib.request.urlretrieve("https://huggingface.co/%s/resolve/%s/%s" % (repo, info["sha"], name), folder + "/model.gguf")
