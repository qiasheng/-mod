#!/usr/bin/env python3
"""合成/修改隔离测试存档（不碰真实存档、不碰主机 Steam；只操作 zhiji-testenv/saves）。

用途：为旧档兼容（R2-01 / R6-08）与回归快速造样本：
  - 删除 FleshStilts.props.ints 里的 ZhijiRunFlags，模拟 3.3.55 及更早的无 flags 旧档；
  - 设置 ZhijiRunFlags 位（HatchSeen=1, RedHeartDone=2, VassalGrown=4, DinerSeen=8）；
  - 设置顶层 ascension（0–10），用于 V2 验证原生 Ascension（3=贫困 金币×0.75、7=稀缺 关闭奖励注入）；
  - 增删指定遗物（如 UNBOUND_HEART / RED_GOD_HEART）。

示例（仓库根）：
  python3 tools/oldsave.py --base r4-profile --name r6-old-profile --no-flags \
      --add-relic UNBOUND_HEART --add-relic RED_GOD_HEART
  python3 tools/oldsave.py --base r4-profile --name r6-pushed --flags 1
  python3 tools/oldsave.py --base r53reg-profile --name r54asc3-profile --ascension 3
  tools/v2.sh oldsave --base r4-profile --name r6-old-profile --no-flags   # 等价包装

注意：
  - 目标 profile 已存在时默认拒绝（避免覆盖）；--force 才覆盖。
  - 会先整体复制 base profile（含 HOME 内的 saves/settings），再只改 current_run.save。
  - 该脚本不知道游戏版本 schema；只做最小 JSON 编辑，不重写其它字段。
"""
import argparse
import json
import shutil
import sys
from pathlib import Path

DEFAULT_TESTENV = Path("/home/firefly/zhiji-testenv")


def find_save(profile: Path) -> Path:
    hits = sorted(profile.glob("**/current_run.save"))
    if not hits:
        raise SystemExit(f"oldsave: no current_run.save under {profile}")
    # 优先 modded profile（实际游戏存档路径）
    for p in hits:
        if "modded" in p.parts:
            return p
    return hits[0]


def relic_id(name: str) -> str:
    name = name.strip().upper()
    return name if name.startswith("RELIC.") else "RELIC." + name


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--base", required=True, help="testenv/saves 下的基础 profile 名")
    ap.add_argument("--name", required=True, help="新建 profile 名（testenv/saves/<name>）")
    ap.add_argument("--flags", type=int, default=None, help="设置 FleshStilts.ZhijiRunFlags = N")
    ap.add_argument("--no-flags", action="store_true", help="删除 FleshStilts.ZhijiRunFlags（模拟无 flags 旧档）")
    ap.add_argument("--ascension", type=int, default=None, help="设置 RunState.AscensionLevel（0–10；3=贫困、7=稀缺）")
    ap.add_argument("--add-relic", action="append", default=[], help="添加遗物（可重复，如 UNBOUND_HEART）")
    ap.add_argument("--remove-relic", action="append", default=[], help="移除遗物（可重复）")
    ap.add_argument("--force", action="store_true", help="目标 profile 已存在时覆盖")
    ap.add_argument("--testenv", default=str(DEFAULT_TESTENV))
    args = ap.parse_args()

    testenv = Path(args.testenv)
    saves = testenv / "saves"
    base = saves / args.base
    dest = saves / args.name
    if not base.is_dir():
        raise SystemExit(f"oldsave: base profile missing: {base}")
    if args.name == args.base:
        raise SystemExit("oldsave: --name 不能等于 --base")
    if dest.exists():
        if not args.force:
            raise SystemExit(f"oldsave: target exists: {dest}（加 --force 覆盖）")
        shutil.rmtree(dest)
    shutil.copytree(base, dest)

    save_path = find_save(dest)
    doc = json.loads(save_path.read_text(encoding="utf-8"))
    players = doc.get("players") or []
    if not players:
        raise SystemExit("oldsave: save has no players")
    pl = players[0]
    relics = pl.setdefault("relics", [])
    discovered = pl.setdefault("discovered_relics", [])

    # --- 进阶等级（顶层 ascension；与 RunState.FromSave / RunManager 保存字段一致）---
    if args.ascension is not None:
        if not 0 <= args.ascension <= 10:
            raise SystemExit(f"oldsave: --ascension must be 0..10, got {args.ascension}")
        doc["ascension"] = args.ascension
        print(f"oldsave: ascension = {args.ascension}")

    # --- 增删遗物 ---
    for rid in args.add_relic:
        rid = relic_id(rid)
        if not any(r.get("id") == rid for r in relics):
            relics.append({"floor_added_to_deck": 2, "id": rid})
        if rid not in discovered:
            discovered.append(rid)

    for rid in args.remove_relic:
        rid = relic_id(rid)
        relics[:] = [r for r in relics if r.get("id") != rid]
        discovered[:] = [r for r in discovered if r != rid]

    # --- flags ---
    if args.flags is not None or args.no_flags:
        stilts = next((r for r in relics if r.get("id") == "RELIC.FLESH_STILTS"), None)
        if stilts is None:
            raise SystemExit("oldsave: RELIC.FLESH_STILTS not found; cannot set/remove ZhijiRunFlags")
        props = stilts.setdefault("props", {})
        ints = props.setdefault("ints", [])
        entry = next((i for i in ints if i.get("name") == "ZhijiRunFlags"), None)
        if args.no_flags:
            ints[:] = [i for i in ints if i.get("name") != "ZhijiRunFlags"]
            print("oldsave: removed ZhijiRunFlags")
        else:
            if entry is None:
                entry = {"name": "ZhijiRunFlags", "value": 0}
                ints.append(entry)
            entry["value"] = args.flags
            print(f"oldsave: ZhijiRunFlags = {args.flags}")
        # 清理空容器，保持与游戏写出的 JSON 形态接近
        if not ints:
            props.pop("ints", None)
        if not props:
            stilts.pop("props", None)

    save_path.write_text(json.dumps(doc, ensure_ascii=False, separators=(",", ":")), encoding="utf-8")

    # --- 摘要 ---
    relic_names = [r.get("id", "?").replace("RELIC.", "") for r in relics]
    flags = None
    stilts = next((r for r in relics if r.get("id") == "RELIC.FLESH_STILTS"), None)
    if stilts:
        for i in (stilts.get("props", {}).get("ints") or []):
            if i.get("name") == "ZhijiRunFlags":
                flags = i.get("value")
    print(f"oldsave: {base.name} -> {args.name}")
    print(f"oldsave: save = {save_path}")
    print(f"oldsave: flags = {flags}")
    print(f"oldsave: ascension = {doc.get('ascension')}")
    print(f"oldsave: relics = {', '.join(relic_names)}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
