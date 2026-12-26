#!/usr/bin/env python3
"""吱咿 Zhiji —— 3.3.112 饥约 B 批 1080p 独立 QA（agent-53；软件 env 1920×1080 zhs 真实鼠标）。

聚焦（与 agent-51 的 GPU v3-contract-b 互不重复的部分，1–3 个短会话；只用冻结 3.3.112 快照）：
  arrow  选人页返回箭头/第三开关新位置：
           - 第三开关 3.3.112 新位置 (140,768) 240×52 → 中心 (260,794)；(82,780) 恢复为返回箭头中心。
           - 点 (82,780) → 返回主菜单（再按「单人」能再进选人页）、`contract toggle clicked` 不增加。
           - 旧按钮区但新按钮外 (100,794) 不再触发 toggle（该点落在箭头上 → 可能返回，也允许什么都不发生）。
           - 新按钮区（旧按钮外）(360,794) 触发 level=1；新按钮内 (180,794) 触发 level=2；中心 (260,794) 触发 level=3。
           - 截图 arrow-01/02（三开关与返回箭头不重叠）。
  jmc    Jmc 第三项未解锁钳制回写（unlocked=1 时真实鼠标选「5 级 无归」）：
           - 主菜单 设置 (775,857) → 模组设置 (1479,113) → 折叠 JmcModLib (1004,369) → 饥约下拉 (1305,855)；
           - 滚轮向下 3 格（每格约跨 2 行，可视约 1 行）→ 点可见行 (1240,912)。
           - 期望：`contract level=1 (1 级 薄餐) source=jmc … clamped-to-unlocked=1`；延迟回写
             `settings push jmc contract label=1 级 薄餐 ok=True`；prefs level=1；t:contract 显示 1 级；
             截图 jmc-04/05/06（下拉可见 5 级 无归、点选后下拉回到 1 级 薄餐）。
  hud0   0 级 HUD 与 3.3.109 软件 1080p baseline 逐像素（白字掩码）比对：
           - 旧 prefs（无文件）真实新局 0 级 → 首战 → `t:hudtext` 期望 `contract=0 contractHint=[]`；
           - 截图 hud-lv0.png，与 baseline L0-03-combat.png 裁剪 (0,130,1100,260) 白字掩码 xor/total；
           - 0 Exception / 0 patch fail / 0 zhiji fail。

用法：
  ZHIJI_TESTENV=/home/firefly/zhiji-testenv python3 tools/v3-contract-112-qa.py \
      --mod /home/firefly/zhiji-qa-112-mod \
      --evidence /home/firefly/zhiji-testenv/evidence/a53b-3.3.112 \
      [--only arrow,jmc,hud0] [--baseline <3.3.109 L0-03-combat.png>]
"""
import argparse
import importlib.util
import json
import re
import time
import types
from pathlib import Path

from PIL import Image, ImageChops

HERE = Path(__file__).resolve().parent
spec = importlib.util.spec_from_file_location("v3c", HERE / "v3-contract-newrun.py")
v3 = importlib.util.module_from_spec(spec)
spec.loader.exec_module(v3)

DEFAULT_BASELINE = "/home/firefly/zhiji-testenv/evidence/a53c-3.3.109-newrun-final/L0-03-combat.png"
HUD_BOX = (0, 130, 1100, 260)   # 与 agent-51 v3-contract-b 的 HUD 白字掩码区域一致（1080p）
HUD_WHITE = 200                 # 白字阈值 r,g,b >= 200


# ---------------- helpers ----------------
def wheel_game(qa, gx, gy, n=1):
    """在窗口 (-620,0) 下对游戏坐标 (gx,gy) 滚轮向下 n 格（xdotool click 5）。"""
    qa.act_window()
    sx, sy = gx + v3.WIN_X, gy + v3.WIN_Y
    if not (0 <= sx <= v3.POINTER_X_MAX and 0 <= sy <= v3.POINTER_Y_MAX):
        raise RuntimeError(f"wheel ({gx},{gy})->({sx},{sy}) outside pointer range")
    qa.xdo("mousemove", sx, sy)
    time.sleep(0.4)
    for _ in range(n):
        qa.xdo("click", 5)
        time.sleep(0.6)
    qa.log(f"WHEEL game=({gx},{gy}) n={n}")


def count_lines(qa, pattern):
    return sum(1 for ln in qa.read_lines() if re.search(pattern, ln))


def new_lines_since(qa, since):
    return qa.read_lines()[since:]


def err_scan(qa, label, since=0):
    ec = qa.err_counts()
    qa.log(f"  errors: {ec}")
    clean = all(ec.get(k, 0) == 0 for k in ("exception", "patch_fail", "zhiji_fail",
                                            "cant_add_child", "already_has_parent",
                                            "ncard_already_freed", "duplicate_card"))
    qa.check(f"{label} no exception/patch/zhiji fail/card node errors", clean, json.dumps(ec))
    return clean


def white_mask(png, box=HUD_BOX, white=HUD_WHITE):
    im = Image.open(png).convert("RGB").crop(box)
    src = im.load()
    w, h = im.size
    m = Image.new("L", (w, h), 0)
    dst = m.load()
    for y in range(h):
        for x in range(w):
            r, g, b = src[x, y]
            if r >= white and g >= white and b >= white:
                dst[x, y] = 255
    return m


def hud_compare(qa, base_png, new_png, tag):
    b = white_mask(base_png)
    n = white_mask(new_png)
    total = sum(1 for v in b.getdata() if v)
    diff = ImageChops.difference(b, n)
    xor = sum(1 for v in diff.getdata() if v)
    qa.log(f"  HUD white-mask {tag}: xor={xor}/{total} (base={base_png})")
    b.save(qa.ev / f"{tag}-mask-base.png")
    n.save(qa.ev / f"{tag}-mask-new.png")
    diff.save(qa.ev / f"{tag}-mask-diff.png")
    ok = total > 2000 and xor <= max(60, int(total * 0.02))
    qa.check(f"{tag} HUD white-text mask unchanged vs 3.3.109 baseline (xor<=2%/60)", ok,
             f"xor={xor} total={total}")
    return xor, total


# ---------------- scenarios ----------------
def scenario_arrow(qa):
    label = "arrow"
    qa.session = f"{qa.a.session}arr"
    qa.profile_name = f"{qa.a.session}-arr-profile"
    qa.log(f"===== arrow（3.3.112 第三开关新位置/返回箭头） session={qa.session} profile={qa.profile_name}")
    qa.prep_profile(0, 5)   # unlocked=5 → 点开关 0→1→2→3
    if not qa.start():
        qa.stop()
        return
    try:
        since = qa.line_count()
        qa.click_game(*v3.C_MENU_SINGLEPLAYER, "Singleplayer")
        ln, _ = qa.wait_log([r"\[zhiji\] SCREEN select "], 60, since)
        qa.check("arrow char_select_entered", ln is not None, ln or "")
        time.sleep(3.5)

        # 选吱咿 + 关进阶 FTUE 弹窗
        since = qa.line_count()
        qa.click_game(*v3.C_CHAR_ZHIJI, "select Zhiji")
        ln, _ = qa.wait_log([r"\[zhiji\] SCREEN select ZHIJI"], 30, since)
        qa.check("arrow zhiji_selected", ln is not None, ln or "")
        pop, _ = qa.wait_log([r"ascension_singleplayer_ftue"], 10, since)
        time.sleep(4.5)
        if pop:
            since_p = qa.line_count()
            qa.click_game(*v3.C_POPUP_GOT_IT, "ascension popup Got it!")
            seen, _ = qa.wait_log([r"Player has seen ftue ascension_singleplayer_ftue"], 10, since_p)
            if seen is None:
                qa.send_cmd("press:了解")
                seen, _ = qa.wait_log([r"Player has seen ftue ascension_singleplayer_ftue"], 15, since_p)
            qa.check("arrow ascension_popup_dismissed", seen is not None, seen or "")
            time.sleep(2.5)
            if qa.last_screen_select() != "ZHIJI":
                since2 = qa.line_count()
                qa.click_game(*v3.C_CHAR_ZHIJI, "re-select Zhiji")
                ln2, _ = qa.wait_log([r"\[zhiji\] SCREEN select ZHIJI"], 25, since2)
                qa.check("arrow zhiji_reselected_after_popup", ln2 is not None, ln2 or "")
        time.sleep(1.5)
        qa.shot("arrow-01-charselect-zhiji.png")

        # 1) 返回箭头中心 (82,780)：不触发 toggle；且真的返回主菜单（press:单人 可再进选人页）
        n0 = count_lines(qa, r"contract toggle clicked")
        since = qa.line_count()
        qa.click_neutral(82, 780, "arrow center (82,780)")
        time.sleep(3.0)
        new = new_lines_since(qa, since)
        toggled = any("contract toggle clicked" in x for x in new)
        qa.check("arrow (82,780) does NOT trigger contract toggle", (not toggled) and count_lines(qa, r"contract toggle clicked") == n0,
                 f"toggles {n0}->{count_lines(qa, r'contract toggle clicked')}")
        since2 = qa.line_count()
        qa.send_cmd("press:单人")
        back, _ = qa.wait_log([r"\[zhiji\] SCREEN select IRONCLAD"], 25, since2)
        qa.check("arrow (82,780) returned to main menu (press 单人 re-enters char select)", back is not None, back or "")
        time.sleep(2.5)

        # 回到选人页 → 再选吱咿
        since3 = qa.line_count()
        qa.click_game(*v3.C_CHAR_ZHIJI, "select Zhiji (after back)")
        ln3, _ = qa.wait_log([r"\[zhiji\] SCREEN select ZHIJI"], 25, since3)
        qa.check("arrow zhiji_selected_again_after_back", ln3 is not None, ln3 or "")
        time.sleep(2.5)

        # 2) 旧按钮区但新按钮外 (100,794)：不触发 toggle（该点在箭头上 → 若返回主菜单也合法）
        n1 = count_lines(qa, r"contract toggle clicked")
        s4 = count_lines(qa, r"\[zhiji\] SCREEN select IRONCLAD")
        since = qa.line_count()
        qa.click_neutral(100, 794, "old-button area (100,794)")
        time.sleep(3.0)
        new = new_lines_since(qa, since)
        toggled2 = any("contract toggle clicked" in x for x in new)
        qa.check("arrow old area (100,794) outside new button does NOT trigger toggle", (not toggled2) and count_lines(qa, r"contract toggle clicked") == n1,
                 f"toggles {n1}->{count_lines(qa, r'contract toggle clicked')}")
        # 该点落在返回箭头上：回主菜单会打印 `anim toggle hidden`（旧实现只数 SCREEN select 会漏判）
        went_back = any(("anim toggle hidden" in x) or ("menu enable _singleplayerButton" in x) for x in new)
        qa.log(f"  (100,794) went_back={went_back} (arrow area)")
        if went_back:
            since5 = qa.line_count()
            qa.send_cmd("press:单人")
            qa.wait_log([r"\[zhiji\] SCREEN select IRONCLAD"], 25, since5)
            time.sleep(2.5)
            since6 = qa.line_count()
            qa.click_game(*v3.C_CHAR_ZHIJI, "select Zhiji (after 100,794 back)")
            ln6, _ = qa.wait_log([r"\[zhiji\] SCREEN select ZHIJI"], 25, since6)
            qa.check("arrow zhiji_selected_after_100_794", ln6 is not None, ln6 or "")
            time.sleep(2.5)

        # 3) 新按钮区（旧按钮外）(360,794) → level=1
        since = qa.line_count()
        qa.click_neutral(360, 794, "new-button outer (360,794)")
        ln, _ = qa.wait_log([r"contract toggle clicked level=1 unlocked=5"], 10, since)
        qa.check("arrow new button area (360,794) triggers level=1", ln is not None, ln or "")
        time.sleep(1.0)

        # 4) 新按钮内旧中心 (180,794) → level=2
        since = qa.line_count()
        qa.click_neutral(180, 794, "new-button inner (180,794)")
        ln, _ = qa.wait_log([r"contract toggle clicked level=2 unlocked=5"], 10, since)
        qa.check("arrow new button (180,794) triggers level=2", ln is not None, ln or "")
        time.sleep(1.0)

        # 5) 新按钮中心 (260,794) → level=3
        since = qa.line_count()
        qa.click_neutral(260, 794, "new-button center (260,794)")
        ln, _ = qa.wait_log([r"contract toggle clicked level=3 unlocked=5"], 10, since)
        qa.check("arrow new button center (260,794) triggers level=3", ln is not None, ln or "")
        time.sleep(1.5)
        qa.shot("arrow-02-charselect-lv3.png")
        ln, _ = qa.cmd("t:contract", r"\[zhiji\] t:contract level=3 unlocked=5 select=3 label=3 级 慢宴", 20)
        qa.check("arrow t:contract level=3 unlocked=5 select=3", ln is not None, ln or "")
        err_scan(qa, "arrow")
    finally:
        qa.copy_evidence("arrow")
        qa.stop()


def scenario_jmc(qa):
    label = "jmc"
    qa.session = f"{qa.a.session}jmc"
    qa.profile_name = f"{qa.a.session}-jmc-profile"
    qa.log(f"===== jmc（unlocked=1 真鼠标选「5 级 无归」→ 钳到 1 级 + 回写） session={qa.session} profile={qa.profile_name}")
    qa.prep_profile(0, 1)   # 旧 prefs（无文件）→ unlocked=1
    if not qa.start():
        qa.stop()
        return
    try:
        time.sleep(5.0)
        qa.click_game(775, 857, "main menu 设置")
        time.sleep(2.5)
        qa.shot("jmc-01-settings.png")
        qa.click_game(1479, 113, "模组设置 tab")
        time.sleep(2.5)
        qa.shot("jmc-02-mod-settings.png")
        qa.click_game(1004, 369, "折叠 JmcModLib")
        time.sleep(2.0)
        qa.shot("jmc-03-mod-settings-collapsed.png")
        qa.click_game(1305, 855, "打开 饥约 下拉")
        time.sleep(1.5)
        qa.shot("jmc-04-dropdown-open.png")
        wheel_game(qa, 1200, 912, 3)
        time.sleep(1.2)
        qa.shot("jmc-05-dropdown-wheel3.png")

        since = qa.line_count()
        qa.click_game(1240, 912, "点可见项（5 级 无归）")
        ln1, _ = qa.wait_log([r"contract level=1 \(1 级 薄餐\) source=jmc changed-from=0 clamped-to-unlocked=1"], 12, since)
        qa.check("jmc unlocked=1 选未解锁 5 级 → clamped-to-unlocked=1", ln1 is not None, ln1 or "")
        ln2, _ = qa.wait_log([r"settings push jmc contract label=1 级 薄餐 ok=True"], 12, since)
        qa.check("jmc 钳制后延迟回写下拉 label=1 级 薄餐 ok=True", ln2 is not None, ln2 or "")
        time.sleep(2.5)
        qa.shot("jmc-06-after-clamp.png")

        new = new_lines_since(qa, since)
        bad_push = [x for x in new if "settings push jmc contract" in x and "ok=False" in x]
        qa.check("jmc no ok=False 回写", not bad_push, " | ".join(bad_push)[:200])
        high = [x for x in new if re.search(r"settings push jmc contract label=[2-5] 级", x)]
        qa.check("jmc no 高等级 label 回写（应回写 1 级）", not high, " | ".join(high)[:200])

        try:
            pj = json.loads((qa.mod_data / "zhiji_prefs.json").read_text(encoding="utf-8"))
            qa.check("jmc prefs contractLevel=1", pj.get("contractLevel") == 1, json.dumps(pj, ensure_ascii=False))
            qa.check("jmc prefs contractUnlocked=1（未被提升）", pj.get("contractUnlocked", 1) == 1, json.dumps(pj, ensure_ascii=False))
        except Exception as e:
            qa.check("jmc prefs contractLevel=1", False, str(e))
        ln, _ = qa.cmd("t:contract", r"\[zhiji\] t:contract level=1 unlocked=1 select=1 label=1 级 薄餐", 20)
        qa.check("jmc t:contract level=1 unlocked=1 select=1", ln is not None, ln or "")
        # 同会话关闭设置页再重开：Jmc 折叠状态会被记住（默认展开→我们已折叠，重开即为折叠布局、三行可见）
        qa.click_neutral(70, 772, "设置页返回箭头")
        time.sleep(3.0)
        qa.shot("jmc-08-after-back.png")
        qa.click_game(775, 857, "main menu 设置（重开）")
        time.sleep(2.5)
        qa.click_game(1479, 113, "模组设置 tab（重开）")
        time.sleep(2.5)
        qa.shot("jmc-10-reopen-same-session.png")
        try:
            Image.open(qa.ev / "jmc-10-reopen-same-session.png").crop((1100, 820, 1500, 890)).save(qa.ev / "jmc-10-reopen-row.png")
        except Exception as e:
            qa.log(f"  crop fail {e}")
        qa.log("  待人工判读：jmc-10-reopen-row.png 是否显示「1 级 薄餐」（同会话重开设置页）")
        err_scan(qa, "jmc")
    finally:
        qa.copy_evidence("jmc")
        qa.stop()


def scenario_hud0(qa):
    label = "hud0"
    qa.session = f"{qa.a.session}h0"
    qa.profile_name = f"{qa.a.session}-h0-profile"
    qa.log(f"===== hud0（0 级真实新局首战 HUD 与 3.3.109 baseline 白字掩码比对） session={qa.session} profile={qa.profile_name}")
    qa.prep_profile(0, 1)   # 旧 prefs → level=0 unlocked=1
    if not qa.start():
        qa.stop()
        return
    try:
        since = qa.line_count()
        qa.click_game(*v3.C_MENU_SINGLEPLAYER, "Singleplayer")
        ln, _ = qa.wait_log([r"\[zhiji\] SCREEN select "], 60, since)
        qa.check("hud0 char_select_entered", ln is not None, ln or "")
        time.sleep(3.5)
        since = qa.line_count()
        qa.click_game(*v3.C_CHAR_ZHIJI, "select Zhiji")
        ln, _ = qa.wait_log([r"\[zhiji\] SCREEN select ZHIJI"], 30, since)
        qa.check("hud0 zhiji_selected", ln is not None, ln or "")
        pop, _ = qa.wait_log([r"ascension_singleplayer_ftue"], 10, since)
        time.sleep(4.5)
        if pop:
            since_p = qa.line_count()
            qa.click_game(*v3.C_POPUP_GOT_IT, "ascension popup Got it!")
            seen, _ = qa.wait_log([r"Player has seen ftue ascension_singleplayer_ftue"], 10, since_p)
            if seen is None:
                qa.send_cmd("press:了解")
                seen, _ = qa.wait_log([r"Player has seen ftue ascension_singleplayer_ftue"], 15, since_p)
            qa.check("hud0 ascension_popup_dismissed", seen is not None, seen or "")
            time.sleep(2.5)
            if qa.last_screen_select() != "ZHIJI":
                since2 = qa.line_count()
                qa.click_game(*v3.C_CHAR_ZHIJI, "re-select Zhiji")
                ln2, _ = qa.wait_log([r"\[zhiji\] SCREEN select ZHIJI"], 25, since2)
                qa.check("hud0 zhiji_reselected_after_popup", ln2 is not None, ln2 or "")
        time.sleep(1.5)
        qa.shot("hud0-01-charselect-zhiji.png")

        since = qa.line_count()
        qa.click_game(*v3.C_CHAR_CHECK, "embark checkmark")
        snap, _ = qa.wait_log([r"\[zhiji\] contract snapshot level=0 select=0 unlocked=1 relic=ok gold=99->99 potionSlots=3->3"], 120, since)
        if snap is None:
            time.sleep(3.0)
            qa.click_game(*v3.C_CHAR_CHECK, "embark checkmark (retry)")
            snap, _ = qa.wait_log([r"\[zhiji\] contract snapshot level=0 "], 120, since)
        qa.check("hud0 snapshot level=0 gold 99->99 potionSlots=3->3", snap is not None, (snap or "")[-200:])
        if snap is None:
            qa.shot("hud0-99-no-snapshot.png")
            return
        ln, _ = qa.wait_log([r"\[zhiji\] room entered: MapRoom"], 360, since)
        qa.check("hud0 map_entered", ln is not None, ln or "")
        time.sleep(6.0)

        since = qa.line_count()
        qa.click_game(*v3.C_MAP_FIRST_NODE, "map first node")
        ln, _ = qa.wait_log([r"\[zhiji\] room entered: CombatRoom"], 12, since)
        if ln is None:
            qa.shot("hud0-00-map.png")
            nodes = [n for n in v3.detect_map_nodes(qa.ev / "hud0-00-map.png") if 620 <= n["x"] <= 1880 and n["y"] >= 600]
            qa.log(f"  map node fallback candidates: {nodes}")
            for n in sorted(nodes, key=lambda c: -c["y"])[:3]:
                since = qa.line_count()
                qa.click_game(n["x"], n["y"], f"map node fallback ({n['x']},{n['y']})")
                ln, _ = qa.wait_log([r"\[zhiji\] room entered: CombatRoom"], 90, since)
                if ln is not None:
                    break
        qa.check("hud0 combat_entered", ln is not None, (ln or "")[-160:])
        ln, _ = qa.wait_log([r"\[zhiji\] turn start sync"], 240, since)
        qa.check("hud0 turn_started", ln is not None, (ln or "")[-160:])
        time.sleep(14.0)

        # 注意：`t:hudtext ` 也会命中通用调度行 `t:hudtext start hp=...`，必须匹配结果行字段
        ln, _ = qa.cmd("t:hudtext", r"contract=0 contractHint=\[\]", 30)
        qa.check("hud0 t:hudtext contract=0 contractHint=[]", ln is not None and "contract=0" in ln and "contractHint=[]" in ln,
                 (ln or "")[-220:])
        ht, _ = qa.cmd("t:hudtest", r"contract0=\[\]", 30)
        qa.check("hud0 t:hudtest contract0=[]", ht is not None, (ht or "")[-220:])
        time.sleep(1.5)
        shot = qa.shot("hud-lv0.png")
        base = Path(qa.a.baseline)
        if base.exists() and shot and shot.exists():
            hud_compare(qa, base, shot, "hud0")
        else:
            qa.check("hud0 HUD white-text mask unchanged vs 3.3.109 baseline", False,
                     f"baseline={base.exists()} shot={bool(shot)}")
        err_scan(qa, "hud0")
    finally:
        qa.copy_evidence("hud0")
        qa.stop()


def scenario_jmcpersist(qa):
    """Jmc 钳制后下拉显示刷新：重开设置页（同会话）与重启进程后，饥约行是否显示 1 级 薄餐。
    复用已跑过 jmc 场景的 profile（prefs 已是 level=1/unlocked=1、Jmc 配置已回写 1 级 薄餐）。"""
    label = "jmcpersist"
    qa.session = f"{qa.a.session}jmc2"
    qa.profile_name = f"{qa.a.session}-jmc-profile"
    qa.profile = qa.testenv / "saves" / qa.profile_name
    qa.mod_data = qa.profile / ".local" / "share" / "SlayTheSpire2"
    if not qa.profile.exists():
        qa.check("jmcpersist profile exists (run jmc first)", False, str(qa.profile))
        return
    qa.log(f"===== jmcpersist（重启后 / 同会话重开设置页的下拉显示） session={qa.session} profile={qa.profile_name}")
    if not qa.start():
        qa.stop()
        return
    try:
        time.sleep(5.0)
        qa.click_game(775, 857, "main menu 设置")
        time.sleep(2.5)
        qa.click_game(1479, 113, "模组设置 tab")
        time.sleep(2.5)
        qa.click_game(1004, 369, "折叠 JmcModLib")
        time.sleep(2.0)
        qa.shot("jmc-07-after-restart.png")
        # 关闭设置页（左下返回箭头）→ 主菜单 → 再进模组设置页（同会话重开）
        qa.click_neutral(70, 772, "设置页返回箭头")
        time.sleep(3.0)
        qa.shot("jmc-08-after-back.png")
        qa.click_game(775, 857, "main menu 设置（重开）")
        time.sleep(2.5)
        qa.click_game(1479, 113, "模组设置 tab（重开）")
        time.sleep(2.5)
        qa.click_game(1004, 369, "折叠 JmcModLib（重开）")
        time.sleep(2.0)
        qa.shot("jmc-09-reopen-modsettings.png")
        prefs = json.loads((qa.mod_data / "zhiji_prefs.json").read_text(encoding="utf-8"))
        qa.check("jmcpersist prefs still level=1", prefs.get("contractLevel") == 1, json.dumps(prefs, ensure_ascii=False))
        ln, _ = qa.cmd("t:contract", r"\[zhiji\] t:contract level=1 unlocked=1 select=1 label=1 级 薄餐", 20)
        qa.check("jmcpersist t:contract level=1", ln is not None, ln or "")
        # 裁剪下拉行（饥约行中心约 y=855；x 1100..1500）供人工判读
        try:
            for name in ("jmc-07-after-restart.png", "jmc-09-reopen-modsettings.png"):
                Image.open(qa.ev / name).crop((1100, 820, 1500, 890)).save(qa.ev / name.replace(".png", "-row.png"))
        except Exception as e:
            qa.log(f"  crop fail {e}")
        qa.log("  待人工判读：jmc-07-after-restart-row.png / jmc-09-reopen-modsettings-row.png 是否显示「1 级 薄餐」")
        err_scan(qa, "jmcpersist")
    finally:
        qa.copy_evidence("jmcpersist")
        qa.stop()


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--testenv", default="")
    ap.add_argument("--mod", default="/home/firefly/zhiji-qa-112-mod")
    ap.add_argument("--evidence", default="")
    ap.add_argument("--session", default="a53b")
    ap.add_argument("--only", default="arrow,jmc,jmcpersist,hud0")
    ap.add_argument("--baseline", default=DEFAULT_BASELINE)
    a = ap.parse_args()
    testenv = Path(a.testenv) if a.testenv else v3.default_testenv()
    if not a.evidence:
        a.evidence = str(testenv / "evidence" / "a53b-3.3.112")
    a.testenv = str(testenv)
    a.levels = "0"
    a.reload_level = -1
    a.lang = "zhs"
    a.keep = False
    a.profile_prefix = a.session
    a.session = a.session
    qa = v3.QA(a)
    qa.session = a.session
    mod = Path(a.mod)
    try:
        ver = json.loads((mod / "zhiji.json").read_text(encoding="utf-8")).get("version", "?")
    except Exception:
        ver = "?"
    import hashlib
    try:
        sha = hashlib.sha256((mod / "zhiji.dll").read_bytes()).hexdigest()
    except Exception:
        sha = "?"
    qa.log(f"v3-contract-112-qa env={testenv} only={a.only} session={a.session} mod={mod} version={ver} dll_sha256={sha} "
           f"baseline={a.baseline} start={time.strftime('%Y-%m-%d %H:%M:%S')}")
    want = set(x.strip() for x in a.only.split(",") if x.strip())
    if "arrow" in want:
        scenario_arrow(qa)
    if "jmc" in want:
        scenario_jmc(qa)
    if "jmcpersist" in want:
        scenario_jmcpersist(qa)
    if "hud0" in want:
        scenario_hud0(qa)
    qa.log(f"v3-contract-112-qa RESULT: {'PASS' if qa.fail_n == 0 else 'FAIL'} checks={qa.pass_n + qa.fail_n} "
           f"pass={qa.pass_n} fail={qa.fail_n}")
    raise SystemExit(0 if qa.fail_n == 0 else 1)


if __name__ == "__main__":
    main()
