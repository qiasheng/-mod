#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Dead-patch / dead-helper check for src/*.cs (V1, offline).

Why this exists: 3.3.80 fixed a P1 where `RedHeartOptionsPrefix` was written but
never registered, so the red-heart event could never replace its host's options.
The same class of bug (a Harmony hook method that is never referenced) is invisible
to the compiler because the method is simply never used. This script scans the
public static methods of `ZhijiPatcher` and reports any whose name appears exactly
once in `src/*.cs` (the declaration itself) after stripping C# comments.

3.3.84: the same class of rot also hid **private** helpers that lost their caller
after a refactor (dead `DinerEvent.Buy`/`GiveCard`, `BloodGiftEvent.Offer`,
`ZhijiPatcher.TryPatchAllOverloads`/`AutoProceedEvent`/`ShowHint`/
`ApplyEventPortrait`/`HasRelic`). Those were never Harmony hooks, so the first
check could not see them. The second check scans each class block (4-space
top-level `class` declarations, 8-space member indent) for non-public methods
whose bare name appears only at its own declaration inside that class. Harmony's
magic names (`TargetMethod`/`Postfix`/...) are allowlisted because the call is
reflection, not a source reference.

3.3.95 (red-team P1 #8): a third check covers **public/protected non-override**
methods (outside `ZhijiPatcher`, whose public hooks are covered above). It
caught unbounded UI waits (`Visuals.Choose`/`ChooseMany` -> `PickEnemy`) and
older dead APIs (`Visuals.Spawn`/`Despawn`/`ShowRelicButton`/`PlayScreenZoom`/
`IsRed`/`HasSprite`/`InCombat`/`IsCombatVisuals`/`SetOverlayBehindUi`/
`IsOverlayVisible`/`HideSpine`/`OneShot`/`SetForm`, `LogCopy.Run`,
`ZhijiStore.Reset`). `override` members are skipped (called by the engine/base
class); a name still referenced from another member/file (or a same-named
property, e.g. `*.OneShot`) counts as used and is not reported. Tokens are
counted across all `src/*.cs` after comment stripping.

Usage:
    python3 tools/audit/deadcode.py            # exit 1 if any dead public hook or private helper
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

# Called by Harmony/reflection by name only; never appears as a source call.
REFLECTION_ALLOW = {
    "TargetMethod", "Prefix", "Postfix", "Transpiler", "Finalizer", "Prepare", "Cleanup",
}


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

    # --- private helpers: per-class block, non-public methods only -----------------
    private_total = 0
    private_dead = []
    class_re = re.compile(
        r"^    (?:public |private |internal )?(?:static |sealed |abstract |partial )*class (\w+)",
        re.M,
    )
    method_re = re.compile(
        r"^        ((?:private\s+)?(?:static\s+)?(?:async\s+)?"
        r"[\w<>\[\],\.\?]+\s+(\w+)\s*\([^)]*\)\s*\{)",
        re.M,
    )
    for f in files:
        text = texts[f]
        starts = [(m.start(), m.group(1)) for m in class_re.finditer(text)]
        for i, (pos, cls) in enumerate(starts):
            end = starts[i + 1][0] if i + 1 < len(starts) else len(text)
            block = text[pos:end]
            for m in method_re.finditer(block):
                head, name = m.group(1), m.group(2)
                if head.lstrip().startswith("public") or name == cls:
                    continue
                private_total += 1
                refs = len(re.findall(r"\b" + re.escape(name) + r"\b", block))
                if refs <= 1 and name not in REFLECTION_ALLOW:
                    private_dead.append(
                        "%s.%s(%s)" % (cls, name, os.path.basename(f))
                    )
    private_dead = sorted(set(private_dead))
    print(
        "DEADCODE privateMethods=%d dead=%d%s"
        % (
            private_total,
            len(private_dead),
            (" [" + ",".join(private_dead) + "]") if private_dead else "",
        )
    )

    # --- public/protected non-override helpers: per-class block -------------------
    public_total = 0
    public_dead = []
    pub_method_re = re.compile(
        r"^        ((?:public|protected)\s+"
        r"((?:static\s+)?(?:async\s+)?(?:virtual\s+)?(?:sealed\s+)?(?:new\s+)?"
        r"[\w<>\[\],\.\?]+\s+(\w+)\s*\([^)]*\)))",
        re.M,
    )
    for f in files:
        text = texts[f]
        starts = [(m.start(), m.group(1)) for m in class_re.finditer(text)]
        for i, (pos, cls) in enumerate(starts):
            if cls == "ZhijiPatcher":
                continue
            end = starts[i + 1][0] if i + 1 < len(starts) else len(text)
            block = text[pos:end]
            for m in pub_method_re.finditer(block):
                head, name = m.group(1), m.group(3)
                if "override" in head.split("(")[0].split():
                    continue
                public_total += 1
                if counts.get(name, 0) <= 1 and name not in REFLECTION_ALLOW:
                    public_dead.append("%s.%s(%s)" % (cls, name, os.path.basename(f)))
    public_dead = sorted(set(public_dead))
    print(
        "DEADCODE publicMethods=%d dead=%d%s"
        % (
            public_total,
            len(public_dead),
            (" [" + ",".join(public_dead) + "]") if public_dead else "",
        )
    )
    if "--all" in sys.argv:
        print("DEADCODE all=" + ",".join(uniq))
    return 1 if (dead or private_dead or public_dead) else 0


if __name__ == "__main__":
    sys.exit(main())
