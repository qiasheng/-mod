#!/usr/bin/env python3
"""吱咿 Zhiji —— 非吱咿角色「真实新局」门控 V3（真实鼠标，隔离软件环境）。

背景（docs/优化/饥约-实现设计.md §2/§6 `contract_nonzhiji`）：
  * 机约（0–5 级契约）只属于吱咿：`RunSetUpPostfix`（新局快照）、`CombatCreateCreaturePostfix`
    （开战敌人 +4%/级）、`ContractRunEndedPostfix`（通关解锁）三处都以 `Character.Id.Entry == "ZHIJI"` 门控。
  * 既有证据只有 V1 源码/字段扫描与「原版铁甲旧档」读档；**没有**「选原版角色开真实新局」的实测。

本脚本补这一缺口（软件 env 1920×1080 / zhs，真实鼠标 + 窗口偏移，隔离 profile）：
  1) 主菜单 `t:contract:unlock:5` + `t:contract:5` 把 prefs 设为 select=5/unlocked=5；
  2) 单人 → 选人页（默认选中原版铁甲 IRONCLAD，**不点吱咿**）→ 截图；断言最后 `SCREEN select
     IRONCLAD`，且未创建吱咿的选人页开关（`anim/contract toggle created` 均不出现）；
  3) 点 ✓ 出战 → `Embarking on a singleplayer IRONCLAD run`；
     `run setup deck n=..` 为铁甲牌（含 STRIKE_IRONCLAD / DEFEND_IRONCLAD、无 ZHIJI_*）；
     **无 `contract snapshot`**（门控生效）；
  4) 地图 → 读 current_run.save JSON：character_id=CHARACTER.IRONCLAD、gold=99（未被 1 级薄餐压到 75）、
     relics 只有 BURNING_BLOOD（无 FleshStilts）、10 张铁甲牌无 ZHIJI_*、无 FleshStilts/ZhijiContract；
     `t:contract` 只输出 level=5 unlocked=5 select=5 label=5 级 无归（无 run= 后缀）；
  5) 真实鼠标点首节点进首战 → **无 `contract enemy hp`**、无 `contract snapshot`；
     **发现 #3 回归**：非吱咿战斗不得出现 `overlay shown red=`（吱咿立绘替身）或 `hid player spine nodes=`
     （原角色 Spine 被隐藏）；截图 `04-combat-ironclad.png` 供人工核对（铁甲立绘可见、Nibbit 42/42、HP 80/80、金 99）；
  6) 全程 Exception / patch fail / zhiji fail / 手牌节点错误为 0；prefs 仍为 5/5（未被改写）。

注：`DebugPlayer()` 只返回 ZHIJI（ModEntry.cs:6588），非吱咿局里 `t:runflags`/`state`/`t:foes`/
`t:contract`（带 run）都会回 `t: no player`，这是门控设计，不能拿来断言；本脚本改用存档 JSON + 日志 + 截图。

用法（仓库根；先构建并同步 pkg/zhiji）：
  python3 tools/v3-nonzhiji.py --session a54nj --evidence /home/firefly/zhiji-testenv/evidence/a54-nonzhiji-3.3.111
  # --mod <dir> 指定冻结快照（默认 pkg/zhiji）；--keep 保留会话；--lang 默认 zhs。
退出码：0=全部 PASS；1=有 FAIL / 启动失败。
"""
import argparse
import hashlib
import importlib.util
import json
import re
import time
from pathlib import Path

HERE = Path(__file__).resolve().parent
_spec = importlib.util.spec_from_file_location("v3cn", HERE / "v3-contract-newrun.py")
v3 = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(v3)

# 与 v3-contract-newrun.py 共用（1920×1080 游戏内坐标 + 软件 env 窗口偏移）
C_MENU_SINGLEPLAYER = v3.C_MENU_SINGLEPLAYER
C_CHAR_CHECK = v3.C_CHAR_CHECK
C_MAP_FIRST_NODE = v3.C_MAP_FIRST_NODE
ERR_KEYS = ("exception", "patch_fail", "zhiji_fail", "cant_add_child",
            "already_has_parent", "ncard_already_freed", "duplicate_card")


def shot_stable(qa, name, wait=3.2):
    """软件 env（llvmpipe 无合成器）：窗口从偏移位置移回 (0,0) 后等 ≥3s 再连拍至大小稳定，
    避免 1.8s 时截到半帧/重复“战斗开始”（3.3.112 16:10 复核同法）。"""
    qa.ensure_size()
    qa.set_window(0, 0)
    time.sleep(wait)
    out = qa.ev / name
    prev = -1
    for _ in range(4):
        rc, o = qa.run([qa.testenv / "bin" / "shot.sh", "--session", qa.session, out], timeout=60)
        size = out.stat().st_size if out.exists() else 0
        if rc == 0 and size > 150_000 and prev > 0 and abs(size - prev) <= max(40, int(prev * 0.01)):
            break
        prev = size
        time.sleep(1.6)
    qa.log(f"SHOT {name} ({out.stat().st_size if out.exists() else 0} bytes)")
    return out


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--testenv", default="")
    ap.add_argument("--session", default="a54nj", help="session=<session>; profile=<profile-prefix>")
    ap.add_argument("--profile-prefix", default="", help="default: <session>")
    ap.add_argument("--evidence", default="")
    ap.add_argument("--lang", default="zhs")
    ap.add_argument("--mod", default=str(v3.ROOT / "pkg" / "zhiji"),
                    help="mod directory (zhiji.dll/zhiji.json/art; default pkg/zhiji)")
    ap.add_argument("--cpus", default="6", help="container CPU limit（软件 env 默认 2 太慢：727 资产预载 ~5min；6 核可显著缩短）")
    ap.add_argument("--memory", default="8g")
    ap.add_argument("--keep", action="store_true")
    a = ap.parse_args()
    if not a.evidence:
        a.evidence = f"{v3.default_testenv()}/evidence/v3-nonzhiji-{time.strftime('%Y%m%d-%H%M%S')}"
    if not a.profile_prefix:
        a.profile_prefix = a.session

    qa = v3.QA(a)
    mod = Path(a.mod)
    try:
        sha = hashlib.sha256((mod / "zhiji.dll").read_bytes()).hexdigest()
    except Exception:
        sha = "?"
    try:
        ver = json.loads((mod / "zhiji.json").read_text(encoding="utf-8")).get("version", "?")
    except Exception:
        ver = "?"
    qa.log(f"v3-nonzhiji env={qa.testenv} session={a.session} profile={a.profile_prefix} "
           f"evidence={qa.ev} mod={mod} version={ver} dll_sha256={sha} "
           f"start={time.strftime('%Y-%m-%d %H:%M:%S')}")

    qa.session = a.session
    qa.profile_name = a.profile_prefix
    qa.prep_profile(5, 5)
    # 自定义 start：软件 env 预载 727 资产（首次新局）在 2 核下 ~5 分钟，改用 --cpus 6
    qa.game_log = qa.testenv / "runs" / qa.session / "work" / "game.log"
    rc, out = qa.run([qa.testenv / "bin" / "start.sh", "--session", qa.session,
                      "--mod", a.mod, "--save-dir", qa.profile,
                      "--cpus", a.cpus, "--memory", a.memory, "--wait", "300"], timeout=420)
    (qa.ev / "start.out").write_text(out, encoding="utf-8")
    if not qa.check(f"session start [{qa.session}]", rc == 0 and qa.game_log.exists(),
                    f"rc={rc} log={qa.game_log.exists()} cpus={a.cpus}"):
        qa.stop()
        qa.log("v3-nonzhiji RESULT: FAIL (start)")
        return
    try:
        # 1) 主菜单：prefs select=5 / unlocked=5（用来证明 5 级契约不会泄漏到非吱咿角色）
        ln, _ = qa.cmd("t:contract:unlock:5", r"\[zhiji\] t:contract unlock unlocked=5 select=0", 40)
        qa.check("prefs unlock5", ln is not None, ln or "")
        ln, _ = qa.cmd("t:contract:5", r"\[zhiji\] t:contract select=5 label=5 级 无归", 40)
        qa.check("prefs select5", ln is not None, ln or "")
        ln, _ = qa.cmd("t:contract", r"\[zhiji\] t:contract level=5 unlocked=5 select=5 label=5 级 无归", 40)
        qa.check("menu contract prefs 5/5", ln is not None, ln or "")
        try:
            pf = json.loads((qa.mod_data / "zhiji_prefs.json").read_text(encoding="utf-8"))
            qa.check("prefs file contractLevel=5 unlocked=5",
                     pf.get("contractLevel") == 5 and pf.get("contractUnlocked") == 5,
                     f"contractLevel={pf.get('contractLevel')} contractUnlocked={pf.get('contractUnlocked')}")
        except Exception as e:
            qa.check("prefs file contractLevel=5 unlocked=5", False, str(e))

        # 2) 单人 → 选人页（默认 IRONCLAD；不点吱咿）
        since = qa.line_count()
        qa.click_game(*C_MENU_SINGLEPLAYER, "Singleplayer")
        ln, _ = qa.wait_log([r"\[zhiji\] SCREEN select "], 60, since)
        qa.check("char_select_entered", ln is not None, (ln or "")[-160:])
        time.sleep(4.0)
        qa.shot("01-charselect-ironclad.png")
        last = qa.last_screen_select()
        qa.check("charselect is IRONCLAD (not ZHIJI)", last == "IRONCLAD", f"last={last}")
        tg = qa.grep_lines(r"(anim|contract) toggle created")
        qa.check("no zhiji select-page toggle created for non-Zhiji", len(tg) == 0,
                 f"count={len(tg)}" + (" | " + tg[-1][-120:] if tg else ""))

        # 3) 点 ✓ 出战（window -620 → 屏幕 (1220,780)）
        since = qa.line_count()
        qa.click_game(*C_CHAR_CHECK, "embark checkmark (IRONCLAD)")
        ln, _ = qa.wait_log([r"Embarking on a singleplayer IRONCLAD run"], 90, since)
        qa.check("ironclad_run_embarked", ln is not None, (ln or "")[-160:])
        ln2, _ = qa.wait_log([r"\[zhiji\] run setup deck n=\d+ \["], 60, since)
        qa.check("run setup deck logged", ln2 is not None, (ln2 or "")[-200:])
        if ln2:
            m = re.search(r"run setup deck n=(\d+) \[([^\]]*)\]", ln2)
            deck = m.group(2) if m else ""
            n = int(m.group(1)) if m else -1
            qa.check("run setup deck is IRONCLAD deck (STRIKE/DEFEND_IRONCLAD, no ZHIJI_*)",
                     n > 0 and "ZHIJI_" not in deck and ("STRIKE_IRONCLAD" in deck or "DEFEND_IRONCLAD" in deck),
                     f"n={n} deck={deck[:120]}")
        snaps = qa.grep_lines(r"contract snapshot level=")
        qa.check("no contract snapshot for non-Zhiji", len(snaps) == 0,
                 f"count={len(snaps)}" + (" | " + snaps[-1][-160:] if snaps else ""))
        ln, _ = qa.wait_log([r"\[zhiji\] room entered: MapRoom"], 600, since)
        qa.check("map_entered", ln is not None, (ln or "")[-160:])
        time.sleep(6.0)
        qa.shot("02-map-ironclad.png")

        # 4) 局内（DebugPlayer 只返回 ZHIJI → 用存档 JSON + 日志；t:runflags/state/t:foes 在非吱咿局
        #    回 `t: no player` 属门控设计，见脚本头注）
        # 游戏在进入 MapRoom 后异步写 current_run.save（agent-47 GPU V3 发现；软件 env 慢时 30s 仍不够，
        # agent-47/本脚本 3.3.113 首跑均遇到）→ 轮询 ≤90s；若仍未落盘不在此判 FAIL，延迟到战斗后
        # §8 的 60s 轮询再断言（那张存档已足够验证 character/gold/relics/deck/无 ZHIJI_*）。
        saves = []
        for _ in range(45):
            saves = list(qa.mod_data.rglob("current_run.save"))
            if saves:
                break
            time.sleep(2.0)
        if not saves:
            qa.log("  WARN map current_run.save not written within 90s; defer save assertions to post-combat poll")
        if saves:
            save_txt = saves[0].read_text(encoding="utf-8", errors="replace")
            qa.log(f"  map current_run.save present ({saves[0].stat().st_size} bytes)")
            try:
                sd = json.loads(save_txt)
                pl0 = (sd.get("players") or [{}])[0]
                qa.check("save character_id=CHARACTER.IRONCLAD", pl0.get("character_id") == "CHARACTER.IRONCLAD",
                         str(pl0.get("character_id")))
                qa.check("save gold=99 (no ThinMeal cap)", pl0.get("gold") == 99, f"gold={pl0.get('gold')}")
                rels = [r.get("id", "") for r in (pl0.get("relics") or [])]
                qa.check("save relics only BURNING_BLOOD (no FleshStilts)",
                         "RELIC.BURNING_BLOOD" in rels and not any("FleshStilts" in r for r in rels),
                         f"relics={rels}")
                deck_ids = [c.get("id", "") for c in (pl0.get("deck") or [])]
                qa.check("save deck = 10 ironclad cards, no ZHIJI_*",
                         len(deck_ids) == 10 and not any("ZHIJI_" in d for d in deck_ids),
                         f"n={len(deck_ids)} hasZhiji={any('ZHIJI_' in d for d in deck_ids)}")
                if "max_potion_count" in pl0:
                    qa.check("save max_potion_count=3 (no NoReturn -1)", pl0.get("max_potion_count") == 3,
                             f"max_potion_count={pl0.get('max_potion_count')}")
                qa.check("save has no FleshStilts/ZhijiContract",
                         ("FleshStilts" not in save_txt) and ("ZhijiContract" not in save_txt),
                         "clean" if ("FleshStilts" not in save_txt and "ZhijiContract" not in save_txt) else "found zhiji field")
            except Exception as e:
                qa.check("save JSON parse", False, str(e))
        con_ln, _ = qa.cmd("t:contract", r"\[zhiji\] t:contract level=5 unlocked=5 select=5 label=5 级 无归", 30)
        qa.check("in-run t:contract still 5/5, no run= (DebugPlayer null for non-Zhiji)",
                 con_ln is not None and "run=" not in (con_ln or ""), (con_ln or "")[-200:])

        # 5) 真实鼠标点首节点 → 首战（固定 (906,767)，失败用截图检测最低行节点兜底）
        since = qa.line_count()
        qa.click_game(*C_MAP_FIRST_NODE, "map first node")
        ln, _ = qa.wait_log([r"\[zhiji\] room entered: CombatRoom"], 12, since)
        if ln is None:
            qa.click_game(*C_MAP_FIRST_NODE, "map first node (retry)")
            ln, _ = qa.wait_log([r"\[zhiji\] room entered: CombatRoom"], 15, since)
        if ln is None:
            qa.shot("03-map-fallback.png")
            nodes = [n for n in v3.detect_map_nodes(qa.ev / "03-map-fallback.png")
                     if 620 <= n["x"] <= 1880 and n["y"] >= 600]
            qa.log(f"  map node fallback candidates: {nodes}")
            for n in sorted(nodes, key=lambda c: -c["y"])[:3]:
                since = qa.line_count()
                qa.click_game(n["x"], n["y"], f"map node fallback ({n['x']},{n['y']})")
                ln, _ = qa.wait_log([r"\[zhiji\] room entered: CombatRoom"], 90, since)
                if ln is not None:
                    break
        qa.check("combat_entered", ln is not None, (ln or "")[-160:])
        # 非吱咿角色不会打 `turn start sync`（ZhijiPowers.Sync 仅 ZHIJI 路径；agent-47 GPU V3 证实无该行）：
        # 改为等引擎 `Creating NCombatRoom` 后固定 5s（等战斗开场/卡面加载落定）再取日志与截图。
        ln2, _ = qa.wait_log([r"Creating NCombatRoom"], 60, since)
        qa.check("combat_room_created (Creating NCombatRoom)", ln2 is not None, (ln2 or "")[-160:])
        time.sleep(5.0)

        # 6) 首战：无敌人加成/快照；发现 #3 回归（非吱咿不得显示吱咿立绘/隐藏原角色 Spine）
        boosts = qa.grep_lines(r"\[zhiji\] contract enemy hp base=\d+ -> \d+ \(lv=\d+ id=")
        qa.check("no contract enemy hp boost lines", len(boosts) == 0,
                 f"count={len(boosts)}" + (" | " + boosts[-1][-140:] if boosts else ""))
        snaps2 = qa.grep_lines(r"contract snapshot level=")
        qa.check("no contract snapshot after combat", len(snaps2) == 0, f"count={len(snaps2)}")
        ov = qa.grep_lines(r"overlay shown red=")
        qa.check("non-Zhiji combat: no zhiji overlay shown (finding #3)", len(ov) == 0,
                 f"count={len(ov)}" + (" | " + ov[-1][-120:] if ov else ""))
        hs = qa.grep_lines(r"hid player spine nodes=")
        qa.check("non-Zhiji combat: player spine not hidden (finding #3)", len(hs) == 0,
                 f"count={len(hs)}" + (" | " + hs[-1][-120:] if hs else ""))
        shot_stable(qa, "04-combat-ironclad.png")

        # 7) 异常扫描（整段日志）
        ec = qa.err_counts()
        qa.log(f"  errors: {ec}")
        clean = all(ec.get(k, 0) == 0 for k in ERR_KEYS)
        qa.check("no exception/patch/zhiji fail/card node errors", clean, json.dumps(ec))

        # 8) 落盘检查：铁甲档无吱咿痕迹；prefs 未被解锁/改写（save 异步落盘，轮询 ≤60s 再断言）
        saves = []
        for _ in range(30):
            saves = list(qa.mod_data.rglob("current_run.save"))
            if saves:
                break
            time.sleep(2.0)
        if saves:
            qa.check("save present (post-combat poll 60s)", True, f"{saves[0].stat().st_size} bytes")
            try:
                txt = saves[0].read_text(encoding="utf-8", errors="replace")
                qa.check("save character is IRONCLAD", "IRONCLAD" in txt, f"size={len(txt)}")
                qa.check("save has no ZHIJI_* cards", "ZHIJI_" not in txt,
                         "found ZHIJI_" if "ZHIJI_" in txt else "clean")
                qa.check("save has no FleshStilts/ZhijiContract", ("FleshStilts" not in txt) and ("ZhijiContract" not in txt),
                         "clean" if ("FleshStilts" not in txt and "ZhijiContract" not in txt) else "found zhiji relic field")
            except Exception as e:
                qa.check("save checks", False, str(e))
        else:
            qa.check("save present (post-combat poll 60s)", False, "no current_run.save in profile")
        try:
            pf2 = json.loads((qa.mod_data / "zhiji_prefs.json").read_text(encoding="utf-8"))
            qa.check("prefs unchanged after run (5/5)", pf2.get("contractLevel") == 5 and pf2.get("contractUnlocked") == 5,
                     f"contractLevel={pf2.get('contractLevel')} contractUnlocked={pf2.get('contractUnlocked')}")
        except Exception as e:
            qa.check("prefs unchanged after run (5/5)", False, str(e))
    finally:
        qa.copy_evidence("nonzhiji")
        qa.stop()
        qa.log(f"v3-nonzhiji RESULT: {'PASS' if qa.fail_n == 0 else 'FAIL'} "
               f"checks={qa.pass_n + qa.fail_n} pass={qa.pass_n} fail={qa.fail_n}")


if __name__ == "__main__":
    main()
