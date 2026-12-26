#!/usr/bin/env python3
"""合成/修改隔离测试存档（不碰真实存档、不碰主机 Steam；只操作 zhiji-testenv/saves）。

用途：为旧档兼容（R2-01 / R6-08）与回归快速造样本：
  - 删除 FleshStilts.props.ints 里的 ZhijiRunFlags，模拟 3.3.55 及更早的无 flags 旧档；
  - 设置 ZhijiRunFlags 位（HatchSeen=1, RedHeartDone=2, VassalGrown=4, DinerSeen=8）；
  - 设置顶层 ascension（0–10），用于 V2 验证原生 Ascension（3=贫困 金币×0.75、7=稀缺 关闭奖励注入）；
  - 设置 `players[0].max_potion_slot_count`（1–3），用于模拟晋升 4 级后的药水栏（2）与饥约 5 级叠扣（→1）；
  - 增删指定遗物（如 UNBOUND_HEART / RED_GOD_HEART）。
  - 增删指定卡牌（--add-card/--remove-card，O-80 旧档 CARD.BRACE 指纹门控合成用：去掉旧铁甲
    基础牌并补自有基础牌，得到“无旧基础牌 + CARD.BRACE”的吱咿档）；结束时打印牌组计数。

示例（仓库根）：
  python3 tools/oldsave.py --base r4-profile --name r6-old-profile --no-flags \
      --add-relic UNBOUND_HEART --add-relic RED_GOD_HEART
  python3 tools/oldsave.py --base r4-profile --name r6-pushed --flags 1
  python3 tools/oldsave.py --base r53reg-profile --name r54asc3-profile --ascension 3
  python3 tools/oldsave.py --base r35reg-profile --name r70asc4-pot2 --ascension 4 --potion-slots 2
  python3 tools/oldsave.py --base r2-old-profile --name o80-new-brace \
      --remove-card STRIKE_IRONCLAD --remove-card DEFEND_IRONCLAD \
      --add-card ZHIJI_STRIKE --add-card ZHIJI_STRIKE --add-card ZHIJI_STRIKE \
      --add-card ZHIJI_DEFEND --add-card ZHIJI_DEFEND --add-card ZHIJI_DEFEND
  tools/v2.sh oldsave --base r4-profile --name r6-old-profile --no-flags   # 等价包装
  tools/oldsave-brace-regress.sh --prepare-only   # O-80 两样本（old/new）离线预检

注意：
  - 目标 profile 已存在时默认拒绝（避免覆盖）；--force 才覆盖。
  - 会先整体复制 base profile（含 HOME 内的 saves/settings），再只改 current_run.save。
  - 该脚本不知道游戏版本 schema；只做最小 JSON 编辑，不重写其它字段。
  - --remove-card 匹配 0 张会报错退出（防手误/防基线漂移静默通过）；--add-card 追加到牌组末尾，
    floor_added_to_deck 取现有牌组最大值（仅记录用，不影响迁移）；不写 discovered_cards。
"""
import argparse
import json
import shutil
import sys
from collections import Counter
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


def card_id(name: str) -> str:
    name = name.strip().upper()
    return name if name.startswith("CARD.") else "CARD." + name


def card_summary(deck) -> str:
    counts = Counter(str(c.get("id", "?")).replace("CARD.", "") for c in deck if isinstance(c, dict))
    return " ".join(f"{k}x{v}" for k, v in counts.items())


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--base", required=True, help="testenv/saves 下的基础 profile 名")
    ap.add_argument("--name", required=True, help="新建 profile 名（testenv/saves/<name>）")
    ap.add_argument("--flags", type=int, default=None, help="设置 FleshStilts.ZhijiRunFlags = N")
    ap.add_argument("--no-flags", action="store_true", help="删除 FleshStilts.ZhijiRunFlags（模拟无 flags 旧档）")
    ap.add_argument("--ascension", type=int, default=None, help="设置 RunState.AscensionLevel（0–10；3=贫困、7=稀缺）")
    ap.add_argument("--potion-slots", type=int, default=None, help="设置 players[0].max_potion_slot_count（1–3；晋升 4 级后为 2，模拟饥约 5 级叠扣）")
    ap.add_argument("--add-relic", action="append", default=[], help="添加遗物（可重复，如 UNBOUND_HEART）")
    ap.add_argument("--remove-relic", action="append", default=[], help="移除遗物（可重复）")
    ap.add_argument("--add-card", action="append", default=[], metavar="ID", help="向牌组末尾添加一张卡（可重复，如 ZHIJI_STRIKE / CARD.ZHIJI_STRIKE）")
    ap.add_argument("--remove-card", action="append", default=[], metavar="ID", help="删除牌组中所有该卡（可重复；匹配 0 张报错）")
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
    if args.ascension is not None and not 0 <= args.ascension <= 10:
        raise SystemExit(f"oldsave: --ascension must be 0..10, got {args.ascension}")
    if args.potion_slots is not None and not 1 <= args.potion_slots <= 3:
        raise SystemExit(f"oldsave: --potion-slots must be 1..3 (game range), got {args.potion_slots}")
    if dest.exists():
        if not args.force:
            raise SystemExit(f"oldsave: target exists: {dest}（加 --force 覆盖）")
        shutil.rmtree(dest)
    # 卡牌增删先对 base 牌组预检，避免“删 0 张”在复制出半个样本后才报错
    if args.remove_card or args.add_card:
        try:
            base_doc = json.loads(find_save(base).read_text(encoding="utf-8"))
        except SystemExit as e:
            raise SystemExit(f"oldsave: base save unreadable: {e}")
        base_pl = (base_doc.get("players") or [{}])[0]
        base_deck = base_pl.get("deck")
        if not isinstance(base_deck, list):
            raise SystemExit("oldsave: base players[0].deck is not a list; cannot edit cards")
        base_ids = [c.get("id") for c in base_deck if isinstance(c, dict)]
        for raw in args.remove_card:
            cid = card_id(raw)
            if base_ids.count(cid) == 0:
                raise SystemExit(f"oldsave: --remove-card {raw} -> {cid} matched 0 cards in base deck")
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
        doc["ascension"] = args.ascension
        print(f"oldsave: ascension = {args.ascension}")

    # --- 药水栏（players[0].max_potion_slot_count；读档走 Player.SetMaxPotionCountInternal）---
    if args.potion_slots is not None:
        pl["max_potion_slot_count"] = args.potion_slots
        print(f"oldsave: max_potion_slot_count = {args.potion_slots}")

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

    # --- 卡牌增删（只改 players[0].deck；O-80 旧档 BRACE 指纹门控合成用）---
    deck = pl.setdefault("deck", [])
    if args.remove_card or args.add_card:
        if not isinstance(deck, list):
            raise SystemExit("oldsave: players[0].deck is not a list; cannot edit cards")
        for raw in args.remove_card:
            cid = card_id(raw)
            before = len(deck)
            deck[:] = [c for c in deck if not (isinstance(c, dict) and c.get("id") == cid)]
            removed = before - len(deck)
            if removed == 0:
                raise SystemExit(f"oldsave: --remove-card {raw} -> {cid} matched 0 cards in deck")
            print(f"oldsave: removed {cid} x{removed}")
        floor = max([int(c.get("floor_added_to_deck") or 1) for c in deck if isinstance(c, dict)] + [1])
        for raw in args.add_card:
            cid = card_id(raw)
            deck.append({"floor_added_to_deck": floor, "id": cid})
            print(f"oldsave: added {cid} (floor_added_to_deck={floor})")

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
    print(f"oldsave: potionSlots = {pl.get('max_potion_slot_count')}")
    print(f"oldsave: relics = {', '.join(relic_names)}")
    print(f"oldsave: deck n={len(deck) if isinstance(deck, list) else '?'} = {card_summary(deck) if isinstance(deck, list) else '?'}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
