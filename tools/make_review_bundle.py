"""Bundle actual source/evidence files into a self-contained review prompt for a tool-less model.

Usage: python tools/make_review_bundle.py <base-prompt-file> <output-prompt-file>
"""
import os
import sys

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

SECTIONS = [
    ("ApogeeMicBridge.cs", 365, 460),
    ("ApogeeMicBridge.cs", 860, 960),
    ("ApogeeMicBridge.cs", 1135, 1345),
    ("ApogeeMicBridge.cs", 1415, 1500),
    ("Rnnoise/DenoiseStage.cs", None, None),
    ("Rnnoise/Denoise.cs", 1, 90),
    ("tools/BridgePolicyTest.cs", None, None),
    ("tools/check_bypass.py", None, None),
    ("tools/analyze_live.py", None, None),
    ("tools/run_live_compare.ps1", None, None),
    ("loop/DECISIONS.md", None, None),
    ("loop/evidence/m3-unit-tests.txt", None, None),
    ("loop/evidence/m4-bypass-proof.txt", None, None),
    ("loop/evidence/m4-policy-tests.txt", None, None),
    ("loop/evidence/m4-selftest-30-on.txt", None, None),
    ("loop/evidence/m4-selftest-10-off.txt", None, None),
    ("loop/evidence/m5-live-report.txt", None, None),
    ("loop/evidence/m5-live-metrics.json", None, None),
]


def main():
    base = open(sys.argv[1], encoding="utf-8").read()
    out = [base, "\n\n===== ACTUAL FILE CONTENTS (verbatim; line numbers are real) =====\n"]
    for rel, a, b in SECTIONS:
        path = os.path.join(REPO, rel.replace("/", os.sep))
        lines = open(path, encoding="utf-8", errors="replace").read().splitlines()
        lo = a or 1
        hi = b or len(lines)
        out.append(f"\n----- {rel}:{lo}-{hi} -----\n")
        for i in range(lo - 1, min(hi, len(lines))):
            out.append(f"{i + 1}: {lines[i]}\n")
    text = "".join(out)
    with open(sys.argv[2], "w", encoding="utf-8") as f:
        f.write(text)
    print(f"bundle bytes={len(text.encode('utf-8'))} chars={len(text)}")


if __name__ == "__main__":
    main()
