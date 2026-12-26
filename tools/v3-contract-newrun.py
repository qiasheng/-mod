#!/usr/bin/env python3
"""吱咿 Zhiji —— 饥约（0–5 级契约，3.3.109）**真实新局** V3 复核（真实鼠标，隔离软件环境）。

用途：独立验证 3.3.109 的「真实新局」路径（RunSetUpPostfix），补 tools/v2-wave9.sh（apply 模拟）
与 1080p GPU V3 未覆盖的部分：
  * 选人页第三个开关「饥约」真实鼠标点按：0→1→…→已解锁→0（默认 unlocked=1 时 1→0→1，不越权到 2）；
  * 点 Embark 后真实新局：`contract snapshot level=L … gold=99->75 potionSlots=3->2`（0 级 99->99 / 3->3）；
  * 首战开战在场敌人：`contract enemy hp base=B -> N (lv=L)`，N = B + ceil(B*4*L/100)；
    `t:foes` 的实际 HP 与日志一致；`t:contract` 的 run=L；
  * （--reload-level 指定级别）战中 Pause → Save and Quit → Continue：`contract snapshot` 不出现第二次、
    `contract enemy hp` 不新增、`t:foes` HP 不变、run 仍=L（读档不二次加成）；
  * 全程扫描 Exception / patch fail / 手牌节点错误；截图（1920×1080，zhs）。

环境：默认 `/home/firefly/zhiji-testenv`（软件渲染，1920×1080，隔离 profile）；软件环境同一时间只跑
一个会话（先查 `podman ps`）；结束时 `bin/stop.sh --session <S>`。不碰主机 Steam/桌面/真实存档/真实 mods。

窗口 workaround：软件 Xvfb 的 X 指针被限制在 x≤1279,y≤1023（见 /home/firefly/zhiji-e2e/README.md），
本脚本用 `xdotool windowmove` 把游戏窗口在 (0,0)（左侧开关/截图）与 (-620,0)（右侧角色/确认/结束回合）
之间切换；与 e2e 同一方案。每个场景独立 profile（复制 mod-ready + enable_ftues=false 预置，避免
「要看教程吗？」FTUE 模态；e2e 已验证）。

用法（仓库根；先构建并同步 pkg/zhiji/zhiji.dll）：
  python3 tools/v3-contract-newrun.py --levels 0,1,3,5 --session a53c --reload-level 3 \
      --evidence /home/firefly/zhiji-testenv/evidence/a53c-3.3.109-newrun
  # 仅某个级别：--levels 1
  # 保留会话：--keep；不覆盖已有 profile：默认覆盖（仅 saves/<session>-<level>-profile）
退出码：0=全部 PASS；1=有 FAIL/启动失败。
"""
import argparse
import hashlib
import json
import os
import re
import shutil
import subprocess
import sys
import time
from pathlib import Path

try:
    from PIL import Image
    import numpy as np
except Exception:  # 无 PIL 时退回固定坐标
    Image = None
    np = None

ROOT = Path(os.environ.get("ZHIJI_ROOT", "/home/firefly/zhiji-project"))


def default_testenv() -> Path:
    env = os.environ.get("ZHIJI_TESTENV")
    if env:
        return Path(env)
    return Path("/home/firefly/zhiji-testenv")


WIN_W, WIN_H = 1920, 1080
WIN_X, WIN_Y = -620, 0
POINTER_X_MAX, POINTER_Y_MAX = 1279, 1023
# e2e 已验证的逻辑坐标（1920×1080 游戏内坐标）
C_MENU_SINGLEPLAYER = (775, 745)
C_MENU_CONTINUE = (775, 735)
C_CHAR_ZHIJI = (1320, 955)
C_CHAR_CHECK = (1840, 780)
C_POPUP_GOT_IT = (960, 882)
C_MAP_FIRST_NODE = (906, 767)   # 1080p 首节点实际中心（e2e 用 910,770 偶发点空；兜底用截图检测）
C_PAUSE_GEAR = (1840, 42)
C_PAUSE_SAVE_QUIT = (960, 678)
C_CONTRACT_TOGGLE = (180, 794)   # 第三开关 (60,768) 240×52 的中心

ERR_PATTERNS = {
    "cant_add_child": r"Can't add child",
    "already_has_parent": r"already has a parent",
    "invalid_task_id": r"Invalid Task ID",
    "ncard_already_freed": r"already been freed",
    "duplicate_card": r"Tried to add duplicate card",
    "exception": r"Exception",
    "error_line": r"^ERROR:",
    "patch_fail": r"patch fail|no method|MissingMethodException",
    "zhiji_fail": r"\[zhiji\] (?![^\n]*patched all hooks)[^\n]*\bfail\b",
}


def ceil_pct(n: int, pct: int) -> int:
    return (n * pct + 99) // 100


def detect_map_nodes(png_path):
    """在 1920×1080 地图截图里找深色圆形节点（e2e 同算法；只用于首节点兜底）。"""
    if Image is None or np is None:
        return []
    try:
        im = Image.open(png_path).convert("RGB")
    except Exception:
        return []
    if im.size != (1920, 1080):
        return []
    a = np.asarray(im).astype(int)
    bright = a.sum(axis=2) / 3.0
    mask = bright < 105
    mask[:110, :] = False
    mask[1000:, :] = False
    mask[:, :300] = False
    mask[:, 1550:] = False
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
                    if 0 <= ny < 1080 and 0 <= nx < 1920 and mask[ny, nx] and not seen[ny, nx]:
                        seen[ny, nx] = True
                        stack.append((ny, nx))
        py = [q[0] for q in pts]
        px = [q[1] for q in pts]
        h = max(py) - min(py) + 1
        w = max(px) - min(px) + 1
        area = len(pts)
        if 18 <= h <= 220 and 18 <= w <= 220 and 80 <= area <= 20000:
            comps.append({"x": (min(px) + max(px)) // 2, "y": (min(py) + max(py)) // 2})
    return sorted(comps, key=lambda c: c["y"])


class QA:
    def __init__(self, a):
        self.a = a
        self.testenv = Path(a.testenv) if a.testenv else default_testenv()
        self.ev = Path(a.evidence)
        self.ev.mkdir(parents=True, exist_ok=True)
        self.report = self.ev / "report.txt"
        self.report.write_text("", encoding="utf-8")
        self.pass_n = 0
        self.fail_n = 0
        self.session = ""
        self.profile_name = ""
        self.profile = Path()
        self.mod_data = Path()
        self.game_log = Path()

    # ---------------- logging / checks ----------------
    def log(self, msg: str):
        print(msg, flush=True)
        with self.report.open("a", encoding="utf-8") as f:
            f.write(msg + "\n")

    def check(self, name: str, ok: bool, detail: str = "") -> bool:
        if ok:
            self.pass_n += 1
            self.log(f"PASS {name}" + (f" | {detail}" if detail else ""))
        else:
            self.fail_n += 1
            self.log(f"FAIL {name}" + (f" | {detail}" if detail else ""))
        return ok

    def run(self, argv, timeout=120, env_extra=None, cwd=None):
        env = os.environ.copy()
        if env_extra:
            env.update(env_extra)
        try:
            r = subprocess.run([str(x) for x in argv], capture_output=True, text=True,
                               timeout=timeout, env=env, cwd=str(cwd) if cwd else None)
            return r.returncode, (r.stdout or "") + (r.stderr or "")
        except subprocess.TimeoutExpired as e:
            return 124, f"TIMEOUT after {timeout}s: {e}"

    # ---------------- xdotool / screenshots (inside container) ----------------
    def xdo(self, *args, timeout=20):
        return self.run([self.testenv / "bin" / "input.sh", "--session", self.session, *args], timeout=timeout)

    def get_geom(self):
        rc, out = self.xdo("search", "--name", "Slay the Spire 2")
        if rc != 0:
            raise RuntimeError(f"xdotool search failed: {out[-200:]}")
        ids = [x.strip() for x in out.splitlines() if x.strip().isdigit()]
        if not ids:
            raise RuntimeError("game window not found")
        wid = ids[-1]
        rc, out = self.xdo("getwindowgeometry", "--shell", wid)
        d = {}
        for ln in out.splitlines():
            if "=" in ln:
                k, v = ln.split("=", 1)
                d[k.strip()] = v.strip()
        return wid, int(d.get("X", "0")), int(d.get("Y", "0")), int(d.get("WIDTH", "0")), int(d.get("HEIGHT", "0"))

    def ensure_size(self):
        wid, x, y, w, h = self.get_geom()
        for _ in range(6):
            if (w, h) == (WIN_W, WIN_H):
                break
            self.xdo("windowsize", wid, WIN_W, WIN_H)
            time.sleep(1.4)
            wid, x, y, w, h = self.get_geom()
        return w, h

    def set_window(self, x, y):
        wid, cx, cy, w, h = self.get_geom()
        if (cx, cy) != (x, y):
            self.xdo("windowmove", wid, x, y)
            time.sleep(0.7)
        return self.get_geom()

    def act_window(self):
        self.ensure_size()
        self.set_window(WIN_X, WIN_Y)

    def click_game(self, gx, gy, label=""):
        self.act_window()
        sx, sy = gx + WIN_X, gy + WIN_Y
        if not (0 <= sx <= POINTER_X_MAX and 0 <= sy <= POINTER_Y_MAX):
            raise RuntimeError(f"click {label} ({gx},{gy})->({sx},{sy}) outside pointer range")
        self.xdo("mousemove", sx, sy)
        time.sleep(0.55)
        self.xdo("click", 1)
        time.sleep(0.2)
        self.log(f"CLICK {label} game=({gx},{gy}) screen=({sx},{sy})")

    def click_neutral(self, gx, gy, label=""):
        """窗口在 (0,0) 时用真实鼠标点击游戏坐标（左侧开关；x≤1279 可达）。"""
        self.ensure_size()
        self.set_window(0, 0)
        if not (0 <= gx <= POINTER_X_MAX and 0 <= gy <= POINTER_Y_MAX):
            raise RuntimeError(f"neutral click {label} ({gx},{gy}) outside pointer range")
        self.xdo("mousemove", gx, gy)
        time.sleep(0.55)
        self.xdo("click", 1)
        time.sleep(0.2)
        self.log(f"CLICK {label} neutral=({gx},{gy})")

    def shot(self, name: str):
        self.ensure_size()
        self.set_window(0, 0)
        time.sleep(1.8)
        out = self.ev / name
        rc, o = self.run([self.testenv / "bin" / "shot.sh", "--session", self.session, out], timeout=60)
        if rc == 0 and out.exists():
            self.log(f"SHOT {name} ({out.stat().st_size} bytes)")
        else:
            self.log(f"SHOT-FAIL {name}: {o[-200:]}")
        self.set_window(WIN_X, WIN_Y)
        time.sleep(0.5)
        return out

    # ---------------- logs / commands ----------------
    def read_lines(self):
        try:
            return self.game_log.read_text(encoding="utf-8", errors="replace").splitlines()
        except Exception:
            return []

    def line_count(self):
        return len(self.read_lines())

    def wait_log(self, patterns, timeout, since=0):
        """返回 (matched_line, index) 或 (None, -1)。patterns 为正则字符串列表（任一命中）。"""
        rx = [re.compile(p) for p in patterns]
        deadline = time.time() + timeout
        while time.time() < deadline:
            lines = self.read_lines()
            for idx in range(min(since, len(lines)), len(lines)):
                ln = lines[idx]
                for r in rx:
                    if r.search(ln):
                        return ln, idx
            time.sleep(0.4)
        return None, -1

    def grep_lines(self, pattern, text=None):
        text = text if text is not None else "\n".join(self.read_lines())
        try:
            return [ln for ln in text.splitlines() if re.search(pattern, ln)]
        except Exception:
            return []

    def send_cmd(self, text):
        self.mod_data = self.profile / ".local" / "share" / "SlayTheSpire2"
        (self.mod_data / "zhiji_cmd").write_text(text, encoding="utf-8")

    def cmd(self, text, pattern, timeout=40):
        since = self.line_count()
        self.send_cmd(text)
        ln, idx = self.wait_log([pattern], timeout, since)
        self.log(f"CMD {text} -> {'OK' if ln else 'TIMEOUT'} | {(ln or '')[-220:]}")
        return ln, idx

    def last_screen_select(self):
        last = ""
        for ln in self.read_lines():
            m = re.search(r"\[zhiji\] SCREEN select ([A-Za-z0-9_]+)", ln)
            if m:
                last = m.group(1)
        return last

    def err_counts(self):
        try:
            text = self.game_log.read_text(encoding="utf-8", errors="replace")
        except Exception:
            text = ""
        return {k: len(re.findall(p, text, flags=re.M)) for k, p in ERR_PATTERNS.items()}

    # ---------------- profile / session ----------------
    def prep_profile(self, level: int, unlocked: int):
        base = self.testenv / "saves" / "mod-ready"
        self.profile = self.testenv / "saves" / self.profile_name
        if not base.exists():
            raise RuntimeError(f"base profile missing: {base}")
        if self.profile.exists():
            shutil.rmtree(self.profile)
        shutil.copytree(base, self.profile, symlinks=True)
        self.mod_data = self.profile / ".local" / "share" / "SlayTheSpire2"
        removed = []
        for pat in ("current_run.save*", "zhiji_cmd", "zhiji_log.txt", "zhiji_report.txt",
                    "autoslay.log", "zhiji_debug", "zhiji_hpmult", "zhiji_prefs.json"):
            for f in self.mod_data.glob(pat):
                try:
                    if f.is_dir():
                        shutil.rmtree(f)
                    else:
                        f.unlink()
                    removed.append(f.name)
                except Exception:
                    pass
        # 预置 enable_ftues=false（避免「要看教程吗？」模态；e2e 同方案，只动隔离 profile）
        patched = 0
        for f in self.profile.rglob("progress.save"):
            try:
                d = json.loads(f.read_text(encoding="utf-8"))
                if "enable_ftues" in d:
                    d["enable_ftues"] = False
                    f.write_text(json.dumps(d, ensure_ascii=False), encoding="utf-8")
                    patched += 1
            except Exception as e:
                self.log(f"WARN patch {f}: {e}")
        sf = self.mod_data / "default" / "1" / "settings.save"
        if sf.exists():
            d = json.loads(sf.read_text(encoding="utf-8"))
            d["fullscreen"] = False
            d["window_size"] = {"X": WIN_W, "Y": WIN_H}
            d["window_position"] = {"X": 0, "Y": 0}
            if self.a.lang:
                d["language"] = self.a.lang
            sf.write_text(json.dumps(d, ensure_ascii=False, indent=2), encoding="utf-8")
        if unlocked > 1:
            (self.mod_data / "zhiji_prefs.json").write_text(
                json.dumps({"animMode": 1, "animOn": True, "animSpeed": 1, "motionMode": 0,
                            "contractLevel": 0, "contractUnlocked": unlocked}), encoding="utf-8")
        self.log(f"profile {self.profile_name} <- mod-ready; removed={removed}; enable_ftues=false x{patched}; "
                 f"unlocked={unlocked}; lang={self.a.lang}")

    def start(self):
        self.game_log = self.testenv / "runs" / self.session / "work" / "game.log"
        rc, out = self.run([self.testenv / "bin" / "start.sh", "--session", self.session,
                            "--mod", self.a.mod, "--save-dir", self.profile,
                            "--cpus", "2", "--memory", "6g", "--wait", "300"], timeout=420)
        (self.ev / "start.out").write_text(out, encoding="utf-8")
        return self.check(f"session start [{self.session}]", rc == 0 and self.game_log.exists(),
                          f"rc={rc} log={self.game_log.exists()}")

    def stop(self):
        if self.a.keep:
            self.log(f"KEEP session={self.session}")
            return
        self.run([self.testenv / "bin" / "stop.sh", "--session", self.session], timeout=90)

    def copy_evidence(self, sub: str):
        d = self.ev / sub
        d.mkdir(parents=True, exist_ok=True)
        for src, name in ((self.mod_data / "zhiji_log.txt", "zhiji_log.txt"),
                          (self.game_log, "game.log"),
                          (self.mod_data / "zhiji_prefs.json", "zhiji_prefs.json")):
            try:
                if src.exists():
                    shutil.copy2(src, d / name)
            except Exception:
                pass
        for f in self.mod_data.rglob("current_run.save"):
            try:
                shutil.copy2(f, d / "current_run.save")
            except Exception:
                pass

    # ---------------- one level ----------------
    def run_level(self, level: int, clicks: int, unlocked: int, do_reload: bool):
        self.session = f"{self.a.session}{level}"
        self.profile_name = f"{self.a.profile_prefix}{level}-profile"
        self.log(f"===== level={level} clicks={clicks} unlocked={unlocked} session={self.session} "
                 f"profile={self.profile_name} reload={do_reload}")
        self.prep_profile(level, unlocked)
        if not self.start():
            self.stop()
            return
        try:
            # 1) main menu -> character select
            since = self.line_count()
            self.click_game(*C_MENU_SINGLEPLAYER, "Singleplayer")
            ln, _ = self.wait_log([r"\[zhiji\] SCREEN select "], 60, since)
            if not self.check(f"L{level} char_select_entered", ln is not None, ln or ""):
                self.shot(f"L{level}-99-no-charselect.png")
                return
            time.sleep(4.0)

            # 2) select Zhiji (window -620) + ascension FTUE popup。
            #    顺序关键：EnsureAnimToggle 只在 SCREEN select ZHIJI 时创建第三开关；先选吱咿，后点开关。
            since = self.line_count()
            self.click_game(*C_CHAR_ZHIJI, "select Zhiji")
            ln, _ = self.wait_log([r"\[zhiji\] SCREEN select ZHIJI"], 30, since)
            self.check(f"L{level} zhiji_selected", ln is not None, ln or "")
            pop, _ = self.wait_log([r"ascension_singleplayer_ftue"], 10, since)
            time.sleep(4.5)
            if pop:
                self.click_game(*C_POPUP_GOT_IT, "ascension popup Got it!")
                seen, _ = self.wait_log([r"Player has seen ftue ascension_singleplayer_ftue"], 12, since)
                if seen is None:
                    # 鼠标点击未命中（模态坐标/时序）→ 用 mod 的 press: 文本按钮兜底（NClickableControl 走 OnPress/OnRelease）
                    since_p = self.line_count()
                    self.send_cmd("press:了解")
                    seen, _ = self.wait_log([r"Player has seen ftue ascension_singleplayer_ftue"], 15, since_p)
                    self.check(f"L{level} ascension_popup_dismissed (mouse|press fallback)", seen is not None, seen or "")
                else:
                    self.check(f"L{level} ascension_popup_dismissed (mouse)", True, seen[:120])
                time.sleep(2.5)
                if self.last_screen_select() != "ZHIJI":
                    since2 = self.line_count()
                    self.click_game(*C_CHAR_ZHIJI, "re-select Zhiji")
                    ln2, _ = self.wait_log([r"\[zhiji\] SCREEN select ZHIJI"], 25, since2)
                    self.check(f"L{level} zhiji_reselected_after_popup", ln2 is not None, ln2 or "")
                else:
                    self.check(f"L{level} zhiji_reselected_after_popup", True, "stayed ZHIJI")
            time.sleep(1.5)
            self.shot(f"L{level}-02-charselect-zhiji.png")

            # 3) real-mouse clicks on the third toggle「饥约」(window 0,0; center (180,794))
            toggle_lines = []
            ok_toggle = True
            for i in range(clicks):
                before = self.line_count()
                self.click_neutral(*C_CONTRACT_TOGGLE, f"contract toggle #{i + 1}")
                tl, _ = self.wait_log([r"\[zhiji\] contract toggle clicked level="], 15, before)
                if tl is None:
                    ok_toggle = False
                    break
                toggle_lines.append(tl)
                time.sleep(0.7)
            self.shot(f"L{level}-01-charselect-toggle.png")
            if clicks > 0:
                self.check(f"L{level} toggle clicks logged ({clicks})", ok_toggle and len(toggle_lines) == clicks,
                           " | ".join(toggle_lines))
                got = []
                for t in toggle_lines:
                    m = re.search(r"toggle clicked level=(\d+) unlocked=(\d+)", t)
                    if m:
                        got.append(int(m.group(1)))
                if level == 1 and unlocked == 1:
                    self.check(f"L{level} toggle gating unlocked=1 (1,0,1)", got == [1, 0, 1], f"sequence={got}")
                else:
                    self.check(f"L{level} toggle sequence ends at {level}", bool(got) and got[-1] == level,
                               f"sequence={got}")
            if clicks == 0:
                self.check(f"L{level} no toggle click (default 0)", True, "default prefs")

            # 4) confirm -> new run -> RunSetUpPostfix snapshot
            since = self.line_count()
            self.click_game(*C_CHAR_CHECK, "embark checkmark")
            snap, _ = self.wait_log([rf"\[zhiji\] contract snapshot level={level} "], 120, since)
            if snap is None:
                time.sleep(3.0)
                self.click_game(*C_CHAR_CHECK, "embark checkmark (retry)")
                snap, _ = self.wait_log([rf"\[zhiji\] contract snapshot level={level} "], 120, since)
            if not self.check(f"L{level} new_run_contract_snapshot", snap is not None, (snap or "")[-220:]):
                self.shot(f"L{level}-99-no-snapshot.png")
                return
            m = re.search(r"contract snapshot level=(\d+) select=(\d+) unlocked=(\d+) relic=(\w+) "
                          r"gold=(\d+)->(\d+) potionSlots=(\d+)->(\d+) enemyHpPerLevel=\+(\d+)%", snap)
            self.check(f"L{level} snapshot fields parsed", m is not None, snap[-220:])
            if m:
                lv, sel, unl, relic, g0, g1, p0, p1, pct = (int(m.group(1)), int(m.group(2)), int(m.group(3)),
                                                           m.group(4), int(m.group(5)), int(m.group(6)),
                                                           int(m.group(7)), int(m.group(8)), int(m.group(9)))
                exp_g1 = 75 if lv >= 1 else 99
                exp_p1 = 2 if lv >= 5 else 3
                self.check(f"L{level} snapshot level={level}", lv == level, f"lv={lv}")
                self.check(f"L{level} snapshot relic=ok", relic == "ok", f"relic={relic}")
                self.check(f"L{level} snapshot gold={exp_g1}", g1 == exp_g1, f"gold {g0}->{g1}")
                self.check(f"L{level} snapshot potionSlots={exp_p1}", p1 == exp_p1, f"potionSlots {p0}->{p1}")
                self.check(f"L{level} enemyHpPerLevel=+4%", pct == 4, f"+{pct}%")
            ln, _ = self.wait_log([r"\[zhiji\] room entered: MapRoom"], 360, since)
            self.check(f"L{level} map_entered", ln is not None, (ln or "")[-160:])
            time.sleep(6.0)

            # 5) first combat via real mouse（固定首节点 → 失败则截图检测最低行节点兜底）
            since = self.line_count()
            self.click_game(*C_MAP_FIRST_NODE, "map first node")
            ln, _ = self.wait_log([r"\[zhiji\] room entered: CombatRoom"], 12, since)
            if ln is None:
                self.shot(f"L{level}-00-map.png")
                nodes = [n for n in detect_map_nodes(self.ev / f"L{level}-00-map.png")
                         if 620 <= n["x"] <= 1880 and n["y"] >= 600]
                self.log(f"  map node fallback candidates: {nodes}")
                for n in sorted(nodes, key=lambda c: -c["y"])[:3]:
                    since = self.line_count()
                    self.click_game(n["x"], n["y"], f"map node fallback ({n['x']},{n['y']})")
                    ln, _ = self.wait_log([r"\[zhiji\] room entered: CombatRoom"], 90, since)
                    if ln is not None:
                        break
            self.check(f"L{level} combat_entered", ln is not None, (ln or "")[-160:])
            ln, _ = self.wait_log([r"\[zhiji\] turn start sync"], 240, since)
            self.check(f"L{level} turn_started", ln is not None, (ln or "")[-160:])
            time.sleep(4.0)

            # 6) enemy boost logs + t:foes + t:contract
            boosts = self.grep_lines(r"\[zhiji\] contract enemy hp base=\d+ -> \d+ \(lv=\d+ id=")
            self.log(f"  enemy boost lines ({len(boosts)}): " + " | ".join(x[-120:] for x in boosts))
            exp_boost = []
            ok_boost = True
            if level == 0:
                ok_boost = len(boosts) == 0
                self.check(f"L{level} no enemy boost lines", ok_boost, f"count={len(boosts)}")
            else:
                ok_boost = len(boosts) > 0
                for b in boosts:
                    mm = re.search(r"base=(\d+) -> (\d+) \(lv=(\d+) id=", b)
                    if not mm:
                        ok_boost = False
                        continue
                    base, new, lv = int(mm.group(1)), int(mm.group(2)), int(mm.group(3))
                    want = base + ceil_pct(base, 4 * level)
                    exp_boost.append(new)
                    if lv != level or new != want:
                        ok_boost = False
                        self.log(f"  BAD boost line: {b} (want N={want} lv={level})")
                self.check(f"L{level} enemy boost N=base+ceil(base*4*{level}%)", ok_boost,
                           f"count={len(boosts)} new={exp_boost}")
            foes_ln, _ = self.cmd("t:foes", r"\[zhiji\] t:foes n=", 30)
            hp_pairs = re.findall(r"hp=(\d+)/(\d+)", foes_ln or "")
            foes = [int(a) for a, _ in hp_pairs]
            self.log(f"  t:foes hp={foes}")
            if level == 0:
                self.check(f"L{level} foes present", len(foes) > 0, f"n={len(foes)}")
            else:
                self.check(f"L{level} t:foes HP match boost logs", sorted(foes) == sorted(exp_boost),
                           f"foes={foes} expected={exp_boost}")
            con_ln, _ = self.cmd("t:contract", rf"\[zhiji\] t:contract level=\d+ unlocked=\d+ select=\d+ label=.* run={level} runLabel=", 30)
            self.check(f"L{level} run contract={level}", con_ln is not None, (con_ln or "")[-180:])
            self.shot(f"L{level}-03-combat.png")

            # 7) optional mid-combat Save&Quit -> Continue (no re-boost / no second snapshot)
            if do_reload:
                boost_before = len(self.grep_lines(r"contract enemy hp base="))
                snap_before = len(self.grep_lines(r"contract snapshot level="))
                self.click_game(*C_PAUSE_GEAR, "pause gear")
                time.sleep(4.5)
                self.shot(f"L{level}-04-pause.png")
                since_r = self.line_count()
                self.click_game(*C_PAUSE_SAVE_QUIT, "Save and Quit")
                ln1, _ = self.wait_log([r"\[zhiji\] debug: menu enable _singleplayerButton",
                                        r"\[zhiji\] debug: menu enable _multiplayerButton"], 120, since_r)
                ln2, _ = self.wait_log([r"Preloading 'Common' Complete"], 120, since_r)
                self.check(f"L{level} save_quit_to_menu", ln1 is not None and ln2 is not None,
                           f"{(ln1 or '')[-60:]} | {(ln2 or '')[-60:]}")
                time.sleep(5.0)
                self.shot(f"L{level}-05-mainmenu-with-save.png")
                since_c = self.line_count()
                self.click_game(*C_MENU_CONTINUE, "Continue")
                ln, _ = self.wait_log([r"\[zhiji\] room entered: ", r"Creating NCombatRoom"], 420, since_c)
                self.check(f"L{level} continue_resumed", ln is not None, (ln or "")[-160:])
                # wait for turn sync (or map)
                self.wait_log([r"\[zhiji\] turn start sync", r"\[zhiji\] room entered: MapRoom"], 240, since_c)
                time.sleep(5.0)
                # 读档语义（引擎反编译：CombatRoom.FromSerializable→ShouldCreateCombat 默认 true）：
                # 读档进战斗会**重新创建**敌人（从 base 重算），因此 boost 日志会再出现 n 条；
                # 关键是：每条仍按同一 lv 公式、敌人 HP 与读档前**相同**（不是 2×），快照不重写、金币不重扣。
                boost_lines_all = self.grep_lines(r"contract enemy hp base=")
                boost_after = len(boost_lines_all)
                snap_after = len(self.grep_lines(r"contract snapshot level="))
                new_boosts = boost_lines_all[boost_before:]
                self.log(f"  after continue boost lines: before={boost_before} after={boost_after} new={len(new_boosts)}")
                ok_new = True
                for b in new_boosts:
                    mm = re.search(r"base=(\d+) -> (\d+) \(lv=(\d+) id=", b)
                    if not mm:
                        ok_new = False
                        continue
                    base, new, blv = int(mm.group(1)), int(mm.group(2)), int(mm.group(3))
                    want = base + ceil_pct(base, 4 * level)
                    if blv != level or new != want:
                        ok_new = False
                        self.log(f"  BAD post-continue boost: {b} (want N={want} lv={level})")
                if level == 0:
                    self.check(f"L{level} continue no boost lines (lv0)", boost_after == 0, f"count={boost_after}")
                else:
                    self.check(f"L{level} continue re-created enemies boosted once (not 2x)",
                               len(new_boosts) == len(boosts) and ok_new,
                               f"before={boost_before} after={boost_after} new={len(new_boosts)} expected_new={len(boosts)}")
                self.check(f"L{level} continue_no_second_snapshot", snap_after == snap_before,
                           f"before={snap_before} after={snap_after}")
                foes_ln2, _ = self.cmd("t:foes", r"\[zhiji\] t:foes n=", 30)
                foes2 = [int(a) for a, _ in re.findall(r"hp=(\d+)/(\d+)", foes_ln2 or "")]
                self.log(f"  after continue t:foes hp={foes2}")
                self.check(f"L{level} continue enemy HP equals before (not doubled)", sorted(foes2) == sorted(foes),
                           f"before={foes} after={foes2}")
                con2, _ = self.cmd("t:contract", rf"\[zhiji\] t:contract level=\d+ unlocked=\d+ select=\d+ label=.* run={level} runLabel=", 30)
                self.check(f"L{level} continue run contract={level}", con2 is not None, (con2 or "")[-160:])
                rf_ln, _ = self.cmd("t:runflags", r"\[zhiji\] t:runflags raw=", 30)
                exp_gold = 75 if level >= 1 else 99
                self.check(f"L{level} continue gold not re-deducted", (f" gold={exp_gold} " in (rf_ln or "")),
                           (rf_ln or "")[-160:])
                self.shot(f"L{level}-06-after-continue.png")

            # 8) error scan
            ec = self.err_counts()
            self.log(f"  errors: {ec}")
            clean = all(ec.get(k, 0) == 0 for k in ("exception", "patch_fail", "zhiji_fail",
                                                    "cant_add_child", "already_has_parent",
                                                    "ncard_already_freed", "duplicate_card"))
            self.check(f"L{level} no exception/patch/zhiji fail/card node errors", clean, json.dumps(ec))
        finally:
            self.copy_evidence(f"L{level}")
            self.stop()

    def run_levels(self):
        levels = [int(x) for x in self.a.levels.split(",") if x.strip() != ""]
        mod = Path(self.a.mod)
        dll = mod / "zhiji.dll"
        try:
            sha = hashlib.sha256(dll.read_bytes()).hexdigest()
        except Exception:
            sha = "?"
        try:
            ver = json.loads((mod / "zhiji.json").read_text(encoding="utf-8")).get("version", "?")
        except Exception:
            ver = "?"
        self.log(f"v3-contract-newrun env={self.testenv} levels={levels} session_prefix={self.a.session} "
                 f"evidence={self.ev} mod={mod} version={ver} dll_sha256={sha} "
                 f"start={time.strftime('%Y-%m-%d %H:%M:%S')}")
        for lv in levels:
            if lv not in (0, 1, 2, 3, 4, 5):
                self.check(f"level {lv} valid", False)
                continue
            clicks = 3 if lv == 1 else lv   # 1 级：点 3 次验证 unlocked=1 时 1→0→1 不越权
            unlocked = 5 if lv >= 2 else 1
            self.run_level(lv, clicks, unlocked, do_reload=(lv == self.a.reload_level))
        self.log(f"v3-contract-newrun RESULT: {'PASS' if self.fail_n == 0 else 'FAIL'} "
                 f"checks={self.pass_n + self.fail_n} pass={self.pass_n} fail={self.fail_n}")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--testenv", default="")
    ap.add_argument("--levels", default="0,1,3,5")
    ap.add_argument("--session", default="a53c", help="prefix; session=<prefix><level>")
    ap.add_argument("--profile-prefix", default="", help="default: <session prefix><level>")
    ap.add_argument("--reload-level", type=int, default=-1, help="which level does Save&Quit→Continue")
    ap.add_argument("--evidence", default="")
    ap.add_argument("--lang", default="zhs")
    ap.add_argument("--mod", default=str(ROOT / "pkg" / "zhiji"),
                    help="mod directory (frozen snapshot with zhiji.dll/zhiji.json/art)")
    ap.add_argument("--keep", action="store_true")
    a = ap.parse_args()
    if not a.evidence:
        a.evidence = f"{default_testenv()}/evidence/v3-contract-newrun-{time.strftime('%Y%m%d-%H%M%S')}"
    if not a.profile_prefix:
        a.profile_prefix = a.session
    qa = QA(a)
    qa.run_levels()


if __name__ == "__main__":
    main()
