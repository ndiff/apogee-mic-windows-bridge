"""Run Glimmer (Ollama muse-glimmer-1.5:1m, think=false) on a read-only review prompt file.

Usage: python tools/run_glimmer_review.py <prompt-file> <output-file> [cwd]
"""
import json
import os
import sys
import urllib.request

URL = "http://127.0.0.1:11434/api/chat"
MODEL = "muse-glimmer-1.5:1m"


def main():
    if len(sys.argv) < 3:
        print("usage: run_glimmer_review.py <prompt-file> <output-file> [cwd]")
        return 2
    prompt_file, out_file = sys.argv[1], sys.argv[2]
    workdir = sys.argv[3] if len(sys.argv) > 3 else os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    prompt = open(prompt_file, encoding="utf-8").read()
    body = json.dumps({
        "model": MODEL,
        "messages": [{"role": "user", "content": prompt}],
        "stream": False,
        "think": False,
        "options": {"num_predict": int(os.environ.get("GLIMMER_MAX_TOKENS", "8192")), "temperature": 0.2},
    }).encode("utf-8")
    req = urllib.request.Request(URL, data=body, headers={"Content-Type": "application/json"})
    with urllib.request.urlopen(req, timeout=900) as r:
        resp = json.loads(r.read().decode("utf-8"))
    answer = resp.get("message", {}).get("content", "")
    with open(out_file, "w", encoding="utf-8") as f:
        f.write(answer)
    print(f"glimmer ok output={out_file} bytes={len(answer.encode('utf-8'))} cwd={workdir} "
          f"eval_count={resp.get('eval_count')} load_s={resp.get('load_duration', 0)/1e9:.1f}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
