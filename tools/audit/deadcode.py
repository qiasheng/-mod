#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Dead-patch / dead-helper check for src/ModEntry.cs (V1, offline).

Why this exists: 3.3.80 fixed a P1 where `RedHeartOptionsPrefix` was written but
never registered, so the red-heart event could never replace its host's options.
The same class of bug (a Harmony hook method that is never referenced) is invisible
to the compiler because the method is simply never used. This script scans the
public static methods of `ZhijiPatcher` and reports any whose name appears exactly
once in `src/*.cs` (the declaration itself) after stripping C# comments.

Usage:
    python3 tools/audit/deadcode.py            # exit 1 if any dead public static hook
    python3 tools/audit/deadcode.py --all      # also list the total hook count
"""

import glob
import os
import re
import sys
from collections import Counter

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
SRC = os.path.join(ROOT, "src")


def strip_comments(text: str) -> str:
    """Remove // and /* */ comments while keeping string/char literals intact."""
    out = []
    i, n = 0, len(text)
    while i < n:
        c = text[i]
        if c == "/" and i + 1 < n and text[i + 1] == "/":
            i += 2
            while i < n and text[i] != "\n":
                i += 1
            continue
        if c == "/" and i + 1 < n and text[i + 1] == "*":
            i += 2
            while i + 1 < n and not (text[i] == "*" and text[i + 1] == "/"):
                i += 1
            i = min(i + 2, n)
            out.append(" ")
            continue
        # verbatim string @"..." (does not exist in this project's hooks, kept for safety)
        if c == "@" and i + 1 < n and text[i + 1] == '"':
            out.append('@"')
            i += 2
            while i < n:
                out.append(text[i])
                if text[i] == '"':
                    if i + 1 < n and text[i + 1] == '"':
                        out.append('"')
                        i += 2
                        continue
                    i += 1
                    break
                i += 1
            continue
        if c in ('"', "'"):
            quote = c
            out.append(c)
            i += 1
            while i < n:
                out.append(text[i])
                if text[i] == "\\":
                    if i + 1 < n:
                        out.append(text[i + 1])
                    i += 2
                    continue
                if text[i] == quote:
                    i += 1
                    break
                i += 1
            continue
        out.append(c)
        i += 1
    return "".join(out)


def main() -> int:
    files = sorted(glob.glob(os.path.join(SRC, "*.cs")))
    texts = {f: strip_comments(open(f, encoding="utf-8").read()) for f in files}
    counts = Counter()
    for s in texts.values():
        for m in re.finditer(r"\b([A-Za-z_]\w*)\b", s):
            counts[m.group(1)] += 1

    mod = texts.get(os.path.join(SRC, "ModEntry.cs"), "")
    start = mod.find("public static class ZhijiPatcher")
    if start < 0:
        print("DEADCODE ERROR: ZhijiPatcher class not found", file=sys.stderr)
        return 2
    end = mod.find("public static class Loc", start)
    body = mod[start:end if end > 0 else len(mod)]
    decls = re.findall(
        r"^\s*public\s+static\s+(?:async\s+)?[\w<>\[\],\.\?]+\s+(\w+)\s*\(",
        body,
        re.M,
    )
    uniq = sorted(set(decls))
    dead = [name for name in uniq if counts.get(name, 0) <= 1]
    print(
        "DEADCODE publicHooks=%d dead=%d%s"
        % (len(uniq), len(dead), (" [" + ",".join(dead) + "]") if dead else "")
    )
    if "--all" in sys.argv:
        print("DEADCODE all=" + ",".join(uniq))
    return 1 if dead else 0


if __name__ == "__main__":
    sys.exit(main())
