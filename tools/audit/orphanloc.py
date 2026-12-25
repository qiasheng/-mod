#!/usr/bin/env python3
"""events 文案孤立键检查（3.3.85 第 28 轮 W5；不加载游戏程序集）。

背景：`Zhiji.Loc.Build("events")` 是一张手写字典。事件被重做/迁移（例如饭馆从选项内商店改成
引擎商人）后，旧选项文案可能留在字典里但不再被任何代码引用——玩家看不到，却占用维护面，
也容易在后续搜索文案时误导审计。`deadcode.py` 只看方法，看不到 Loc 键。

规则：
  - 取 `src/ModEntry.cs` 中 `case "events":` 到下一个 `case "cards":` 之间的字典块；
  - 键的“使用”= 去掉 C# 注释后，在 `src/*.cs` 中除定义行之外出现该键的字符串字面量；
  - events 表没有“按模型 Id 自动查找”的引擎约定（与 cards/relics/powers 不同），因此未使用的键
    就是孤立键；若将来出现字符串拼接生成的 key，在 ALLOW 中显式登记并写明原因。
  - 同时检查 events 表内重复键（后者覆盖前者，静默丢文案）。

用法：
  python3 tools/audit/orphanloc.py
  python3 tools/audit/orphanloc.py --root /path/to/repo     # 对照历史版本/临时树
  python3 tools/audit/orphanloc.py --list                    # 额外列出全部 events 键与引用次数
退出码：0=无孤立/重复键；1=存在孤立键、重复键或找不到 events 表。
当前（3.3.85）：events 共 151 键，孤立 0、重复 0（清理前 170 键，检查器在 3.3.84 树上报出 DARK_DINER 19 个旧键）。
"""
import argparse
import pathlib
import re
import sys

# 允许保留但代码里不直接写出的键：{key: 原因}。当前为空。
ALLOW = {}


def strip_comments(text: str) -> str:
    """去掉 // 与 /* */ 注释（保留换行与字符串内文本；字符串内的 // 会被保留）。"""
    out = []
    i, n = 0, len(text)
    state = None  # None / 'line' / 'block' / 'str' / 'char' / 'verbatim'
    while i < n:
        c = text[i]
        nxt = text[i + 1] if i + 1 < n else ""
        if state is None:
            if c == "/" and nxt == "/":
                state = "line"; out.append("  "); i += 2; continue
            if c == "/" and nxt == "*":
                state = "block"; out.append("  "); i += 2; continue
            if c == '"':
                state = "str"; out.append(c); i += 1; continue
            if c == "'":
                state = "char"; out.append(c); i += 1; continue
            out.append(c); i += 1; continue
        if state == "line":
            if c == "\n":
                state = None; out.append(c)
            else:
                out.append(" ")
            i += 1; continue
        if state == "block":
            if c == "*" and nxt == "/":
                state = None; out.append("  "); i += 2; continue
            out.append("\n" if c == "\n" else " "); i += 1; continue
        if state in ("str", "char"):
            out.append(c)
            if c == "\\" and i + 1 < n:
                out.append(text[i + 1]); i += 2; continue
            if (state == "str" and c == '"') or (state == "char" and c == "'"):
                state = None
            i += 1; continue
    return "".join(out)


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--root", default="", help="仓库根目录（默认脚本上两级）")
    ap.add_argument("--list", action="store_true", help="列出全部 events 键与引用次数")
    args = ap.parse_args()
    root = pathlib.Path(args.root).resolve() if args.root else pathlib.Path(__file__).resolve().parents[2]
    mod = root / "src" / "ModEntry.cs"
    if not mod.exists():
        print(f"ORPHANLOC fail: missing {mod}", file=sys.stderr)
        return 1

    hits = sorted((root / "src").glob("*.cs"))
    texts = {}
    for f in hits:
        raw = f.read_text(encoding="utf-8")
        texts[f] = strip_comments(raw).splitlines()

    mod_lines = texts.get(mod, [])
    start = None
    for i, ln in enumerate(mod_lines):
        if 'case "events": return new Dictionary' in ln:
            start = i
            break
    if start is None:
        print("ORPHANLOC fail: events table not found", file=sys.stderr)
        return 1
    end = None
    for i in range(start + 1, len(mod_lines)):
        if 'case "cards": return new Dictionary' in mod_lines[i]:
            end = i
            break
    if end is None:
        end = len(mod_lines)
    block = "\n".join(mod_lines[start + 1:end])
    keys = re.findall(r'\{"([^"]+)"\s*,', block)

    def_lines = {}
    for i in range(start + 1, end):
        for k in re.findall(r'\{"([^"]+)"\s*,', mod_lines[i]):
            def_lines.setdefault(k, set()).add(i)

    dups = sorted({k for k in keys if keys.count(k) > 1})
    orphans = []
    counts = {}
    for k in sorted(set(keys)):
        needle = '"' + k + '"'
        cnt = 0
        for f, lines in texts.items():
            for i, ln in enumerate(lines):
                if f == mod and i in def_lines.get(k, set()):
                    continue
                if needle in ln:
                    cnt += ln.count(needle)
        counts[k] = cnt
        if cnt == 0 and k not in ALLOW:
            orphans.append(k)

    if args.list:
        for k in sorted(counts):
            print(f"{counts[k]:3d} {k}")
    for k in orphans:
        print(f"ORPHAN {k}")
    for k in dups:
        print(f"DUPLICATE {k}")
    print(f"ORPHANLOC events keys={len(set(keys))} orphans={len(orphans)} duplicates={len(dups)} allow={len(ALLOW)}")
    return 0 if not orphans and not dups else 1


if __name__ == "__main__":
    sys.exit(main())
