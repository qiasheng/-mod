#!/usr/bin/env python3
"""吱咿 Zhiji —— 饥约 16:10（1920×1200）真实新局 V3（软件 env，真实鼠标 + 窗口偏移）。

用途（3.3.112 final 的独立 16:10 门禁，lead/agent-54）：
  * 补此前未验证的「16:10 真新局」：`STS2_SCREEN=1920x1200x24`，profile settings 窗口 1920×1200；
    软件 env X 指针硬限 x≤1279,y≤1023（见 /home/firefly/zhiji-e2e/README.md），用 windowmove 偏移绕开：
      左半 (0,-120)      → 三开关 (180,666)/(180,730)/(260,794)、返回箭头 (75,890)、选人页左侧
      右半 (-620,-120)   → 吱咿图标 (1303,1070)、确认 ✓ (1840,900)、地图首节点 (906,833)
      (-620,0)           → 暂停齿轮 (1845,40)
  * 0/3/5 级真实新局：
      0 级：不点第三开关；`contract snapshot level=0 gold=99->99 potionSlots=3->3`；首战无 `contract enemy hp`；
           `t:hudtext contract=0 contractHint=[]`；16:10 截图；
      3 级：第三开关真实鼠标点 3 次（16:10 新位置 (260,794)，即 3.3.112 右移 80px 后 x140..380,y768..820）→
           `contract toggle clicked level=1/2/3 unlocked=5`；snapshot level=3 gold=99->75 potionSlots=3->3；
           首战 NIBBIT base→base+ceil(base*12%)；`t:foes` 一致；`t:hudtext contractHint=[饥约 3]`；
  * 返回箭头不重叠（3.3.112 修复回归）：
      16:10 返回箭头中心 (75,890)（1080p 为 (82,780)）；真实鼠标点它必须回到主菜单（`menu enable
      _singleplayerButton` 再出现；`press:单人` 能重新进选人页）且**不新增** `contract toggle clicked`；
      重新进选人页 → 点吱咿 → 三开关仍可点（证明未把开关压坏）。
  * 3 级 Save&Quit→Continue：`savequit`（等价暂停菜单 Save and Quit：只 ReturnToMainMenu、不写盘）→
      主菜单 `press:继续`（读进战斗前地图入口的自动存档 → 同一 RNG 重放同一遭遇）：
      `contract enemy hp` 再出现同值一组（lv=3、N 同、非 2×）；`contract snapshot` 不重写（仍 1 次）；
      `t:foes` HP 与读档前相同；`t:contract run=3`；`t:runflags gold=75` 不重扣；截图。
      注：若读档前 `t:forcesave` 在战斗中强行写盘（`--reload-forcesave` 观测项），RNG 已推进，
      Continue 会重掷出另一遭遇（引擎语义，非契约/快照缺陷）——默认不做 forcesave。
  * 5 级：点第三开关 5 次 → snapshot level=5 gold=99->75 potionSlots=3->2；首战 NIBBIT base→base+ceil(base*20%)；
      `t:hudtext contractHint=[饥约 5]`；16:10 截图。
  * 全程异常扫描：Exception / patch fail / zhiji fail / 手牌节点错误 / can't add child 等 = 0。
  * 0 级 HUD 与 3.3.111 基线逐像素/布局对比由 `--hud-baseline <png>`（同状态 16:10 战斗截图）单独运行
    （`--only hud0`）；见 tools/v3-nonzhiji.py / docs/优化/QA-饥约-16x10-3.3.112-独立复核-20261227.md。

用法（仓库根；先构建并同步 pkg/zhiji；先确认软件 env 无其它会话）：
  STS2_SCREEN=1920x1200x24 python3 tools/v3-contract-1610.py --levels 0,3,5 --reload-level 3 \
      --session a5416 --evidence /home/firefly/zhiji-testenv/evidence/a54-1610-3.3.112
  # --mod <dir> 冻结快照（默认 pkg/zhiji）；--keep 保留会话；--lang 默认 zhs。
退出码：0=全部 PASS；1=有 FAIL / 启动失败。
"""
import argparse
import hashlib
import importlib.util
import json
import os
import re
import time
from pathlib import Path

HERE = Path(__file__).resolve().parent
_spec = importlib.util.spec_from_file_location("v3cn", HERE / "v3-contract-newrun.py")
v3 = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(v3)

# 软件 env 1920×1200 的指针硬限（xdotool 在 Xvfb 内被限制；见 e2e README §3）
PX_MAX, PY_MAX = 1279, 1023
WIN_W, WIN_H = 1920, 1200

# 16:10 实测坐标（游戏内 1920×1200 坐标；由 c5616c 截图 + 像素测量 + 本脚本日志核对）
C_ZHIJI = (1303, 1070)          # 选人页吱咿图标（x1265..1340, y1005..1135）
C_CHECK = (1840, 900)           # 确认 ✓（蓝按钮 x1762..1919, y853..947）
C_TOGGLE3 = (260, 794)          # 第三开关「饥约」3.3.112 新位置 (140,768) 240×52 的中心；x140..380,y768..820
C_BACK_ARROW = (75, 890)        # 返回箭头（16:10：按钮 x0..158,y842..940，箭头中心 ≈(66,894)）
C_MAP_NODE = (906, 833)         # 16:10 地图首节点（c5616c：x880..930,y808..858）
C_PAUSE_GEAR = (1845, 40)       # 16:10 右上齿轮
WIN_LEFT = (0, -120)            # 左侧（x≤1279,y≤1143 可达）
WIN_RIGHT = (-120 + 0, -120)    # 占位：右半用 WIN_RIGHT_ACTUAL
WIN_RIGHT_ACTUAL = (-620, -120) # 右侧（x 620..1899, y 0..1143 可达）
WIN_TOP_RIGHT = (-620, 0)       # 右上（暂停齿轮 y=40）

ERR_KEYS = ("exception", "patch_fail", "zhiji_fail", "cant_add_child",
            "already_has_parent", "ncard_already_freed", "duplicate_card")

# HUD 区域（1920×1200 左上：图标行 y≈70..120 + 两行资源/状态文字 y≈145..225）；逐像素对比用白字掩码。
HUD_CROP = (0, 60, 1150, 245)


class QA16(v3.QA):
    """在 1920×1200 下复用 v3.QA 的日志/命令/检查/profile/start/stop，仅重写窗口与点击/截图。"""

    def ensure_size(self):
        wid, x, y, w, h = self.get_geom()
        for _ in range(6):
            if (w, h) == (WIN_W, WIN_H):
                break
            self.xdo("windowsize", wid, WIN_W, WIN_H)
            time.sleep(1.4)
            wid, x, y, w, h = self.get_geom()
        return w, h

    def move_win(self, wx, wy):
        wid, cx, cy, w, h = self.get_geom()
        if (cx, cy) != (wx, wy):
            self.xdo("windowmove", wid, wx, wy)
            time.sleep(0.7)
        return self.get_geom()

    def click_at(self, gx, gy, win, label=""):
        w, h = self.ensure_size()
        if (w, h) != (WIN_W, WIN_H):
            self.log(f"WARN window size {w}x{h} != {WIN_W}x{WIN_H} before click {label}")
        self.move_win(*win)
        sx, sy = gx + win[0], gy + win[1]
        if not (0 <= sx <= PX_MAX and 0 <= sy <= PY_MAX):
            raise RuntimeError(f"click {label} ({gx},{gy}) win={win} -> screen ({sx},{sy}) outside pointer range")
        self.xdo("mousemove", sx, sy)
        time.sleep(0.55)
        self.xdo("click", 1)
        time.sleep(0.2)
        self.log(f"CLICK {label} game=({gx},{gy}) win={win} screen=({sx},{sy})")

    def shot(self, name):
        self.ensure_size()
        self.move_win(0, 0)
        # 软件渲染 + 无合成器 Xvfb：窗口刚从偏移位置移回 (0,0) 后，新暴露区域要几秒才重绘完；
        # 1.8s 时曾截到半帧（战斗开始横幅重复/黑块）。这里等 3.2s 并连拍两次，大小稳定才采用。
        time.sleep(3.2)
        out = self.ev / name
        rc, o, size, prev = 1, "", 0, -1
        for _ in range(4):
            rc, o = self.run([self.testenv / "bin" / "shot.sh", "--session", self.session, out], timeout=60)
            size = out.stat().st_size if out.exists() else 0
            if rc == 0 and size > 150_000 and prev > 0 and abs(size - prev) <= max(40, int(prev * 0.01)):
                break
            prev = size
            time.sleep(1.6)
        if rc == 0 and out.exists():
            self.log(f"SHOT {name} ({out.stat().st_size} bytes)")
        else:
            self.log(f"SHOT-FAIL {name}: {o[-200:]}")
        return out


def detect_nodes_1610(png_path):
    """1920×1200 地图节点兜底检测（深色圆形，参考 v3.detect_map_nodes 算法，按 1200 高适配）。"""
    try:
        from PIL import Image
        import numpy as np
    except Exception:
        return []
    try:
        im = Image.open(png_path).convert("RGB")
    except Exception:
        return []
    if im.size != (WIN_W, WIN_H):
        return []
    a = np.asarray(im).astype(int)
    bright = a.sum(axis=2) / 3.0
    mask = bright < 105
    mask[:110, :] = False
    mask[1120:, :] = False
    mask[:, :300] = False
    mask[:, 1650:] = False
    seen = np.zeros_like(mask, dtype=bool)
    ys, xs = np.nonzero(mask)
    comps = []
    for y, x in zip(ys.tolist(), xs.tolist()):
        if seen[y, x]:
            continue
        stack = [(y, x)]
        seen[y, x] = True
        pts = []
        while stack:
            cy, cx = stack.pop()
            pts.append((cy, cx))
            for dy in (-1, 0, 1):
                for dx in (-1, 0, 1):
                    ny, nx = cy + dy, cx + dx
                    if 0 <= ny < WIN_H and 0 <= nx < WIN_W and mask[ny, nx] and not seen[ny, nx]:
                        seen[ny, nx] = True
                        stack.append((ny, nx))
        py = [q[0] for q in pts]
        px = [q[1] for q in pts]
        hgt = max(py) - min(py) + 1
        wid = max(px) - min(px) + 1
        area = len(pts)
        if 18 <= hgt <= 220 and 18 <= wid <= 220 and 80 <= area <= 20000:
            comps.append({"x": (min(px) + max(px)) // 2, "y": (min(py) + max(py)) // 2})
    return sorted(comps, key=lambda c: c["y"])


def count_re(log_fn, pat):
    return len(re.findall(pat, "\n".join(log_fn()), flags=re.M))


def hud_compare(base_png, new_png, crop=HUD_CROP, xor_tol=30):
    """HUD 白字掩码逐像素对比（只取近白文字像素，避开会动的场景背景/立绘）。返回 (xor, base_px, new_px)。"""
    from PIL import Image
    import numpy as np

    def mask(path):
        a = np.asarray(Image.open(path).convert("RGB")).astype(int)
        x0, y0, x1, y1 = crop
        a = a[y0:y1, x0:x1]
        r, g, b = a[:, :, 0], a[:, :, 1], a[:, :, 2]
        return (r > 190) & (g > 190) & (b > 180) & (abs(r - g) < 40) & (abs(g - b) < 50)

    mb, mn = mask(base_png), mask(new_png)
    xor = int((mb ^ mn).sum())
    return xor, int(mb.sum()), int(mn.sum())


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--testenv", default="")
    ap.add_argument("--levels", default="0,3,5")
    ap.add_argument("--session", default="a5416", help="prefix; session=<prefix><level>")
    ap.add_argument("--profile-prefix", default="", help="default: <session prefix><level>")
    ap.add_argument("--reload-level", type=int, default=3, help="which level does forcesave+savequit->Continue")
    ap.add_argument("--reload-forcesave", action="store_true",
                    help="读档前先 t:forcesave 在战斗中强行写盘（观测项：RNG 已推进，Continue 会重掷成另一遭遇；"
                         "默认 False = 与暂停菜单 Save and Quit 一致：不写盘，Continue 读地图入口自动存档 → 同遭遇）")
    ap.add_argument("--evidence", default="")
    ap.add_argument("--lang", default="zhs")
    ap.add_argument("--mod", default=str(v3.ROOT / "pkg" / "zhiji"))
    ap.add_argument("--keep", action="store_true")
    ap.add_argument("--cpus", default="6", help="container CPU limit（软件 env 2 核预载 727 资产 ~5min；6 核更快）")
    ap.add_argument("--memory", default="8g")
    ap.add_argument("--hud-baseline", default="", help="3.3.111 16:10 lv0 同状态战斗截图（用于 HUD 白字掩码逐像素对比）")
    ap.add_argument("--skip-hudtext", action="store_true",
                    help="跳过 t:hudtext 的 contract 断言（仅用于 3.3.111 基线截图：3.3.111 的 t:hudtext 无 contract 字段）")
    a = ap.parse_args()
    if not a.evidence:
        a.evidence = f"{v3.default_testenv()}/evidence/v3-contract-1610-{time.strftime('%Y%m%d-%H%M%S')}"
    if not a.profile_prefix:
        a.profile_prefix = a.session

    os.environ["STS2_SCREEN"] = "1920x1200x24"
    v3.WIN_W, v3.WIN_H = WIN_W, WIN_H          # base prep_profile 写 settings.save window_size=1920x1200
    qa = QA16(a)
    mod = Path(a.mod)
    try:
        sha = hashlib.sha256((mod / "zhiji.dll").read_bytes()).hexdigest()
    except Exception:
        sha = "?"
    try:
        ver = json.loads((mod / "zhiji.json").read_text(encoding="utf-8")).get("version", "?")
    except Exception:
        ver = "?"
    qa.log(f"v3-contract-1610 env={qa.testenv} levels={a.levels} session={a.session} evidence={qa.ev} "
           f"mod={mod} version={ver} dll_sha256={sha} reload_level={a.reload_level} "
           f"screen=1920x1200 start={time.strftime('%Y-%m-%d %H:%M:%S')}")

    levels = [int(x) for x in a.levels.split(",") if x.strip() != ""]
    for lv in levels:
        run_level(qa, a, lv)
    qa.log(f"v3-contract-1610 RESULT: {'PASS' if qa.fail_n == 0 else 'FAIL'} "
           f"checks={qa.pass_n + qa.fail_n} pass={qa.pass_n} fail={qa.fail_n}")
    return 0 if qa.fail_n == 0 else 1


def run_level(qa, a, level):
    qa.session = f"{a.session}{level}"
    qa.profile_name = f"{a.profile_prefix}{level}"
    qa.log(f"===== level={level} session={qa.session} profile={qa.profile_name}")
    unlocked = 5 if level >= 2 else 1
    qa.prep_profile(level, unlocked)
    # 关键：16:10 真布局需要 settings.save 的 aspect_ratio=sixteen_by_ten（默认 sixteen_by_nine 时
    # 即使窗口/屏幕 1920×1200，游戏也会把 16:9 内容上下 letterbox 60px；c5616c 日志的
    # `ASPECT_RATIO: (SixteenByTen)` 与 GPU 16:10 截图证实）。同时固定窗口 1920×1200 在 (0,0)。
    try:
        sf = qa.mod_data / "default" / "1" / "settings.save"
        dsf = json.loads(sf.read_text(encoding="utf-8"))
        dsf["aspect_ratio"] = "sixteen_by_ten"
        dsf["window_size"] = {"X": WIN_W, "Y": WIN_H}
        dsf["window_position"] = {"X": 0, "Y": 0}
        dsf["fullscreen"] = False
        sf.write_text(json.dumps(dsf, ensure_ascii=False, indent=2), encoding="utf-8")
    except Exception as e:
        qa.log(f"WARN aspect ratio patch: {e}")
    if level >= 2:
        try:
            # prep_profile 写 contractLevel=0/unlocked=5；本场景需要真实点开关从 0 起（3/5 次）
            pf = qa.mod_data / "zhiji_prefs.json"
            d = json.loads(pf.read_text(encoding="utf-8"))
            d["contractLevel"] = 0
            pf.write_text(json.dumps(d, ensure_ascii=False), encoding="utf-8")
        except Exception as e:
            qa.log(f"WARN prefs adjust: {e}")
    # 自定义 start：软件 env 1920×1200 首次新局预载很慢，用 --cpus 6 / --memory 8g
    qa.game_log = qa.testenv / "runs" / qa.session / "work" / "game.log"
    rc, out = qa.run([qa.testenv / "bin" / "start.sh", "--session", qa.session,
                      "--mod", a.mod, "--save-dir", qa.profile,
                      "--cpus", a.cpus, "--memory", a.memory, "--wait", "300"], timeout=420)
    (qa.ev / "start.out").write_text(out, encoding="utf-8")
    if not qa.check(f"session start [{qa.session}]", rc == 0 and qa.game_log.exists(),
                    f"rc={rc} log={qa.game_log.exists()} cpus={a.cpus}"):
        qa.stop()
        return
    try:
        g = qa.read_lines
        # 0) 版本/启动
        ver = read_mod_version(a.mod)
        qa.check(f"L{level} entry build {ver} in log",
                 bool(ver) and any(f"entry build {ver}" in x for x in g()), ver or "?")
        try:
            _, _, _, w0, h0 = qa.get_geom()
            qa.check(f"L{level} window 1920x1200 at start", (w0, h0) == (WIN_W, WIN_H), f"geom={w0}x{h0}")
        except Exception as e:
            qa.log(f"WARN geom: {e}")
        _, dd = qa.xdo("getdisplaygeometry")
        qa.log(f"  xdotool getdisplaygeometry={dd.strip()}")

        # 1) 主菜单 → press:单人 → 选人页（初始 IRONCLAD）
        ln, _ = qa.cmd("press:单人", r"\[zhiji\] SCREEN select ", 40)
        qa.check(f"L{level} char_select_entered (press:单人)", ln is not None, (ln or "")[-140:])
        time.sleep(4.0)
        qa.shot(f"L{level}-01-charselect-ironclad-16x10.png")
        qa.check(f"L{level} initial select is IRONCLAD", qa.last_screen_select() == "IRONCLAD",
                 f"last={qa.last_screen_select()}")

        # 2) 点吱咿（16:10 图标 (1303,1070)，window (-620,-120) → screen (683,950)）
        since = qa.line_count()
        qa.click_at(*C_ZHIJI, win=WIN_RIGHT_ACTUAL, label="select Zhiji 16:10")
        ln, _ = qa.wait_log([r"\[zhiji\] SCREEN select ZHIJI"], 20, since)
        if ln is None:
            qa.shot(f"L{level}-99-no-zhiji-select-16x10.png")
            # 备选点（图标中心容差）
            for pt in [(1300, 1060), (1310, 1075)]:
                qa.click_at(*pt, win=WIN_RIGHT_ACTUAL, label=f"select Zhiji retry {pt}")
                ln, _ = qa.wait_log([r"\[zhiji\] SCREEN select ZHIJI"], 15, since)
                if ln is not None:
                    break
        qa.check(f"L{level} zhiji_selected (16:10 icon click)", ln is not None, (ln or "")[-120:])

        # 3) 进阶解锁 FTUE 弹窗：press:了解（与分辨率无关）
        pop, _ = qa.wait_log([r"ascension_singleplayer_ftue"], 10, since)
        time.sleep(4.0)
        if pop:
            lnp, _ = qa.cmd("press:了解", r"Player has seen ftue ascension_singleplayer_ftue|debug: press '了解' -> [1-9]", 20)
            qa.check(f"L{level} ascension_ftue dismissed (press:了解)", lnp is not None, (lnp or "")[-120:])
            time.sleep(2.5)
        if qa.last_screen_select() != "ZHIJI":
            qa.click_at(*C_ZHIJI, win=WIN_RIGHT_ACTUAL, label="re-select Zhiji after popup")
            time.sleep(2.5)
        qa.check(f"L{level} select stays ZHIJI after popup", qa.last_screen_select() == "ZHIJI",
                 f"last={qa.last_screen_select()}")
        qa.shot(f"L{level}-02-charselect-zhiji-16x10.png")

        # 4) 返回箭头（16:10 (75,890)，window (0,-120)）：必须回主菜单且不触发第三开关
        tog0 = count_re(g, r"contract toggle clicked")
        qa.click_at(*C_BACK_ARROW, win=WIN_LEFT, label="back arrow 16:10 (75,890)")
        time.sleep(3.5)
        qa.shot(f"L{level}-03a-after-back-16x10.png")
        tog1 = count_re(g, r"contract toggle clicked")
        qa.check(f"L{level} back arrow click does NOT trigger contract toggle", tog1 == tog0,
                 f"toggle_lines {tog0} -> {tog1}")
        # 回主菜单的行为证据：主菜单才有的「单人」按钮此时可再次进入选人页（仍在选人页时 press:单人 不会命中，
        # cmd 等不到新的 SCREEN select 行 → 超时失败）；`03a-after-back` 截图同时留证主菜单画面。
        ln, _ = qa.cmd("press:单人", r"\[zhiji\] SCREEN select ", 40)
        qa.check(f"L{level} re-enter char select after back arrow", ln is not None, (ln or "")[-120:])
        time.sleep(3.0)
        qa.check(f"L{level} after back: select reset to IRONCLAD", qa.last_screen_select() == "IRONCLAD",
                 f"last={qa.last_screen_select()}")
        qa.shot(f"L{level}-03-after-back-reenter-16x10.png")

        # 5) 再选吱咿（FTUE 已看过，不应再弹）+ 点第三开关 level 次（16:10 新位置 (260,794)，window (0,-120)）
        since = qa.line_count()
        qa.click_at(*C_ZHIJI, win=WIN_RIGHT_ACTUAL, label="select Zhiji (2nd)")
        ln, _ = qa.wait_log([r"\[zhiji\] SCREEN select ZHIJI"], 20, since)
        qa.check(f"L{level} zhiji_reselected (2nd)", ln is not None, (ln or "")[-120:])
        time.sleep(3.0)
        got = []
        ok_toggle = True
        for k in range(1, level + 1):
            before = qa.line_count()
            qa.click_at(*C_TOGGLE3, win=WIN_LEFT, label=f"contract toggle #{k} 16:10 (260,794)")
            tl, _ = qa.wait_log([r"\[zhiji\] contract toggle clicked level="], 12, before)
            if tl is None:
                ok_toggle = False
                break
            m = re.search(r"toggle clicked level=(\d+) unlocked=(\d+)", tl)
            if m:
                got.append((int(m.group(1)), int(m.group(2))))
            time.sleep(0.7)
        if level > 0:
            qa.check(f"L{level} contract toggle clicked x{level} at 16:10 new position", ok_toggle and len(got) == level,
                     f"seq={got}")
            qa.check(f"L{level} contract toggle sequence 1..{level} unlocked=5",
                     [x[0] for x in got] == list(range(1, level + 1)) and all(x[1] == 5 for x in got),
                     f"seq={got}")
        else:
            qa.check(f"L{level} no contract toggle click (default 0)", count_re(g, r"contract toggle clicked") == 0, "")
        qa.shot(f"L{level}-04-charselect-toggled-16x10.png")

        # 6) 确认 ✓ (1840,900) → 新局快照
        since = qa.line_count()
        qa.click_at(*C_CHECK, win=WIN_RIGHT_ACTUAL, label="embark checkmark 16:10 (1840,900)")
        snap, _ = qa.wait_log([rf"\[zhiji\] contract snapshot level={level} "], 90, since)
        if snap is None:
            time.sleep(3.0)
            qa.click_at(*C_CHECK, win=WIN_RIGHT_ACTUAL, label="embark checkmark retry")
            snap, _ = qa.wait_log([rf"\[zhiji\] contract snapshot level={level} "], 90, since)
        qa.check(f"L{level} new_run contract snapshot (16:10)", snap is not None, (snap or "")[-200:])
        if snap:
            m = re.search(r"contract snapshot level=(\d+) select=(\d+) unlocked=(\d+) relic=(\w+) "
                          r"gold=(\d+)->(\d+) potionSlots=(\d+)->(\d+) enemyHpPerLevel=\+(\d+)%", snap)
            qa.check(f"L{level} snapshot parsed", m is not None, snap[-200:])
            if m:
                lv, sel, unl, relic, g0, g1, p0, p1, pct = (int(m.group(1)), int(m.group(2)), int(m.group(3)),
                                                           m.group(4), int(m.group(5)), int(m.group(6)),
                                                           int(m.group(7)), int(m.group(8)), int(m.group(9)))
                exp_g1 = 75 if lv >= 1 else 99
                exp_p1 = 2 if lv >= 5 else 3
                qa.check(f"L{level} snapshot level={level} select={level}", lv == level and sel == level,
                         f"lv={lv} sel={sel} unl={unl}")
                qa.check(f"L{level} snapshot relic=ok", relic == "ok", f"relic={relic}")
                qa.check(f"L{level} snapshot gold={exp_g1}", g1 == exp_g1, f"gold {g0}->{g1}")
                qa.check(f"L{level} snapshot potionSlots={exp_p1}", p1 == exp_p1, f"potionSlots {p0}->{p1}")
                qa.check(f"L{level} snapshot enemyHpPerLevel=+4%", pct == 4, f"+{pct}%")
        ln, _ = qa.wait_log([r"\[zhiji\] room entered: MapRoom"], 600, since)
        qa.check(f"L{level} map_entered", ln is not None, (ln or "")[-140:])
        time.sleep(6.0)
        qa.shot(f"L{level}-05-map-16x10.png")

        # 7) 真实鼠标点首节点 (906,833)（window (-620,-120) → screen (286,713)）；失败截图检测最低节点兜底
        since = qa.line_count()
        qa.click_at(*C_MAP_NODE, win=WIN_RIGHT_ACTUAL, label="map first node 16:10 (906,833)")
        ln, _ = qa.wait_log([r"\[zhiji\] room entered: CombatRoom"], 12, since)
        if ln is None:
            qa.click_at(*C_MAP_NODE, win=WIN_RIGHT_ACTUAL, label="map first node 16:10 retry")
            ln, _ = qa.wait_log([r"\[zhiji\] room entered: CombatRoom"], 15, since)
        if ln is None:
            fall = qa.shot(f"L{level}-00-map-fallback-16x10.png")
            nodes = [n for n in detect_nodes_1610(fall) if 620 <= n["x"] <= 1880 and n["y"] >= 640]
            qa.log(f"  map node fallback candidates: {nodes}")
            for n in sorted(nodes, key=lambda c: -c["y"])[:3]:
                since = qa.line_count()
                qa.click_at(n["x"], n["y"], win=WIN_RIGHT_ACTUAL, label=f"map node fallback ({n['x']},{n['y']})")
                ln, _ = qa.wait_log([r"\[zhiji\] room entered: CombatRoom"], 60, since)
                if ln is not None:
                    break
        qa.check(f"L{level} combat_entered (first node)", ln is not None, (ln or "")[-140:])
        ln, _ = qa.wait_log([r"\[zhiji\] turn start sync"], 360, since)
        qa.check(f"L{level} turn_started", ln is not None, (ln or "")[-140:])
        time.sleep(4.0)

        # 8) 首战：加成日志 + t:foes + t:contract + t:hudtext
        boosts = [x for x in g() if re.search(r"\[zhiji\] contract enemy hp base=\d+ -> \d+ \(lv=\d+ id=", x)]
        exp_boost = []
        ok_boost = True
        if level == 0:
            qa.check("L0 no enemy boost lines", len(boosts) == 0, f"count={len(boosts)}")
        else:
            for b in boosts:
                mm = re.search(r"base=(\d+) -> (\d+) \(lv=(\d+) id=", b)
                if not mm:
                    ok_boost = False
                    continue
                base, new, blv = int(mm.group(1)), int(mm.group(2)), int(mm.group(3))
                want = base + v3.ceil_pct(base, 4 * level)
                exp_boost.append(new)
                if blv != level or new != want:
                    ok_boost = False
                    qa.log(f"  BAD boost line: {b} (want N={want} lv={level})")
            qa.check(f"L{level} enemy boost N=base+ceil(base*4*{level}%)",
                     ok_boost and len(boosts) > 0, f"count={len(boosts)} new={exp_boost}")
        foes_ln, _ = qa.cmd("t:foes", r"\[zhiji\] t:foes n=", 30)
        foes = [int(a_) for a_, _ in re.findall(r"hp=(\d+)/(\d+)", foes_ln or "")]
        qa.log(f"  t:foes hp={foes}")
        if level == 0:
            qa.check("L0 foes present", len(foes) > 0, f"n={len(foes)}")
        else:
            qa.check(f"L{level} t:foes HP match boost logs", sorted(foes) == sorted(exp_boost),
                     f"foes={foes} expected={exp_boost}")
        con_ln, _ = qa.cmd("t:contract", rf"\[zhiji\] t:contract .* run={level} runLabel=", 30)
        qa.check(f"L{level} run contract={level}", con_ln is not None, (con_ln or "")[-180:])
        if a.skip_hudtext:
            qa.log(f"  t:hudtext contract check skipped (--skip-hudtext; baseline capture only)")
        elif level == 0:
            hud_ln, _ = qa.cmd("t:hudtext", r"contract=0 contractHint=\[\]", 30)
            qa.check("L0 t:hudtext contract=0 contractHint=[]", hud_ln is not None, (hud_ln or "")[-180:])
        else:
            hud_ln, _ = qa.cmd("t:hudtext", rf"contract={level} contractHint=\[饥约 {level}\]", 30)
            qa.check(f"L{level} t:hudtext contractHint=[饥约 {level}]", hud_ln is not None, (hud_ln or "")[-180:])
        qa.shot(f"L{level}-06-combat-16x10.png")

        # 8b) 可选：0 级 16:10 HUD 与 3.3.111 基线逐像素对比
        if level == 0 and a.hud_baseline:
            try:
                xor, bpx, npx = hud_compare(a.hud_baseline, qa.ev / f"L0-06-combat-16x10.png")
                qa.check("L0 16:10 HUD white-text mask identical vs 3.3.111 baseline",
                         xor <= 30, f"xor={xor} base_px={bpx} new_px={npx} crop={HUD_CROP}")
            except Exception as e:
                qa.check("L0 16:10 HUD white-text mask identical vs 3.3.111 baseline", False, str(e))

        # 9) 读档（reload-level）：savequit → 主菜单 → press:继续（默认不 forcesave，见脚本头注）
        if level == a.reload_level:
            boost_before = len([x for x in g() if "contract enemy hp base=" in x])
            snap_before = len([x for x in g() if "contract snapshot level=" in x])
            # 暂停菜单 Save and Quit 只调 NGame.ReturnToMainMenu()（不写盘）；主菜单 Continue 读取的是
            # 进战斗前（地图入口）的自动存档 → 从该 RNG 状态重放同一遭遇。若在战斗中先 t:forcesave
            # 强行写盘，RNG 已消耗，Continue 会重掷出另一遭遇（引擎行为，观测项 --reload-forcesave）。
            if a.reload_forcesave:
                ln1, _ = qa.cmd("t:forcesave", r"t:forcesave fired|t:forcesave done", 30)
                qa.check(f"L{level} forcesave fired", ln1 is not None, (ln1 or "")[-120:])
                time.sleep(2.5)
            ln2, _ = qa.cmd("savequit", r"savequit done|savequit: ReturnToMainMenu", 30)
            qa.check(f"L{level} savequit fired", ln2 is not None, (ln2 or "")[-120:])
            since = qa.line_count()
            lnm, _ = qa.wait_log([r"debug: menu enable _singleplayerButton",
                                  r"Preloading 'Common' Complete"], 90, since)
            qa.check(f"L{level} returned to main menu after savequit", lnm is not None, (lnm or "")[-120:])
            time.sleep(5.0)
            qa.shot(f"L{level}-07-mainmenu-with-save-16x10.png")
            since_c = qa.line_count()
            lnc, _ = qa.cmd("press:继续", r"Creating NCombatRoom|\[zhiji\] room entered: ", 120)
            qa.check(f"L{level} continue resumed run (press:继续)", lnc is not None, (lnc or "")[-140:])
            lnt, _ = qa.wait_log([r"\[zhiji\] turn start sync"], 240, since_c)
            qa.check(f"L{level} continue turn sync", lnt is not None, (lnt or "")[-140:])
            time.sleep(5.0)
            boost_lines = [x for x in g() if "contract enemy hp base=" in x]
            new_boosts = boost_lines[boost_before:]
            snap_after = len([x for x in g() if "contract snapshot level=" in x])
            ok_new = True
            for b in new_boosts:
                mm = re.search(r"base=(\d+) -> (\d+) \(lv=(\d+) id=", b)
                if not mm:
                    ok_new = False
                    continue
                base, new, blv = int(mm.group(1)), int(mm.group(2)), int(mm.group(3))
                want = base + v3.ceil_pct(base, 4 * level)
                if blv != level or new != want:
                    ok_new = False
                    qa.log(f"  BAD post-continue boost: {b} (want N={want} lv={level})")
            qa.check(f"L{level} continue re-created enemies boosted once (same lv/N, not 2x)",
                     len(new_boosts) == len(boosts) and ok_new,
                     f"before={boost_before} new={len(new_boosts)} expected={len(boosts)}")
            qa.check(f"L{level} continue no second snapshot", snap_after == snap_before,
                     f"before={snap_before} after={snap_after}")
            foes2_ln, _ = qa.cmd("t:foes", r"\[zhiji\] t:foes n=", 30)
            foes2 = [int(x) for x, _ in re.findall(r"hp=(\d+)/(\d+)", foes2_ln or "")]
            qa.check(f"L{level} continue enemy HP equals before (not doubled)", sorted(foes2) == sorted(foes),
                     f"before={foes} after={foes2}")
            con2, _ = qa.cmd("t:contract", rf"\[zhiji\] t:contract .* run={level} runLabel=", 30)
            qa.check(f"L{level} continue run contract={level}", con2 is not None, (con2 or "")[-160:])
            rf_ln, _ = qa.cmd("t:runflags", r"\[zhiji\] t:runflags raw=", 30)
            qa.check(f"L{level} continue gold not re-deducted (gold=75)", " gold=75 " in (rf_ln or ""),
                     (rf_ln or "")[-160:])
            qa.shot(f"L{level}-08-after-continue-16x10.png")

        # 10) 异常扫描
        ec = qa.err_counts()
        qa.log(f"  errors: {ec}")
        clean = all(ec.get(k, 0) == 0 for k in ERR_KEYS)
        qa.check(f"L{level} no exception/patch/zhiji fail/card node errors", clean, json.dumps(ec))
    finally:
        qa.copy_evidence(f"L{level}")
        qa.stop()


def read_mod_version(mod):
    try:
        return json.loads((Path(mod) / "zhiji.json").read_text(encoding="utf-8")).get("version", "")
    except Exception:
        return ""


if __name__ == "__main__":
    raise SystemExit(main())
