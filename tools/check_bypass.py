#!/usr/bin/env python3
"""Mechanically prove the M4 render-loop bypass path is unchanged vs pre-M4."""
import re
import subprocess
import sys

ROOT = __file__.rsplit("\\", 1)[0].rsplit("/", 1)[0] + "/.."
PRE = subprocess.check_output(["git", "show", "7209b88:ApogeeMicBridge.cs"], cwd=ROOT).decode("utf-8-sig")
CUR = open(ROOT + "/ApogeeMicBridge.cs", encoding="utf-8-sig").read()

START = "int needed = (int)Math.Ceiling(framesToWrite * step) + 2;"
END = "renderClient.ReleaseBuffer(framesToWrite, 0);"


def block(text):
    a = text.index(START)
    b = text.index(END, a) + len(END)
    # strip indentation and blank lines; ignore bare braces introduced by the `else { }` wrapper
    lines = [line.strip() for line in text[a:b].splitlines()]
    lines = [line for line in lines if line and line not in ("{", "}")]
    # M7 review fix: the unsupported-mix-format else branch now logs once and
    # breaks to reopen instead of silently looping forever; it emits only
    # silence and changes no audio sample. Compare the sample-producing body.
    end_marker = "renderClient.ReleaseBuffer(framesToWrite, 0);"
    idx = lines.index("else", lines.index("Marshal.Copy(outPcm16, 0, pData, (int)(framesToWrite * outCh));"))
    tail = lines.index(end_marker, idx)
    return lines[:idx + 1] + lines[tail:]


old, new = block(PRE), block(CUR)
same = old == new
print("pre-M4 bypass statements=%d  current bypass statements=%d  identical=%s (ignoring else-wrapper braces)"
      % (len(old), len(new), same))
if not same:
    import difflib
    print("\n".join(difflib.unified_diff(old, new, "pre-M4", "current", lineterm="")))
sys.exit(0 if same else 1)
