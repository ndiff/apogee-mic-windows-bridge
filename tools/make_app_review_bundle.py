"""Bundle the complete main application source for an independent tool-less review.

Usage: python tools/make_app_review_bundle.py <base-prompt-file> <output-prompt-file>
"""
import os
import sys

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SECTIONS = [
    ("ApogeeMicBridge.cs", None, None),
    ("README.md", 1, 160),
    ("loop/evidence/selftest.json", None, None),
    ("loop/evidence/m5-live-report.txt", None, None),
    ("loop/evidence/m6-selftest-10-on.json", None, None),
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
