#!/usr/bin/env python3
"""吱咿 Zhiji —— 3.3.112 饥约 B 批 V3（GPU 1080p / zhs）：HUD「饥约 N」0/3 级 + 0 级 HUD 像素回归。

流程（复用 v3-contract.py 的 fresh-profile/真鼠标约定）：
  hud0  无 prefs（旧键缺省 0/1）→ 单人 → 吱咿（关进阶 FTUE）→ ✓ → 真新局 0 级 → 地图首节点（真首战）
        → `t:hudtext contract=0 contractHint=[]` → 截图 hud-lv0.png；并与 3.3.109 的 lv0 首战截图
        （--baseline）裁剪 HUD 区（x 0..1100, y 130..260）逐像素比对（0 级布局不变）。
  hud3  prefs unlocked=5/level=0 → 选人页第三开关鼠标点 (180,794) 3 次（1/2/3 级）→ ✓ → 新局 3 级
        → 首战 → `t:hudtext contract=3 contractHint=[饥约 3]` → 截图 hud-lv3.png（HUD 第二行末「饥约 3」）。
用法：
  ZHIJI_TESTENV=/home/firefly/zhiji-testenv-gpu ZHIJI_ROOT=/tmp/zhiji-112 python3 tools/v3-contract-b.py \
      --session c56b --evidence /home/firefly/zhiji-testenv-gpu/evidence/c56b-3.3.112-gpu
  # --only hud0,hud3  --baseline <3.3.109 lv0-first-combat.png>
"""
import argparse
import json
import os
import re
import shutil
import subprocess
import sys
import time
from pathlib import Path
from PIL import Image, ImageChops

ROOT = Path(os.environ.get("ZHIJI_ROOT", "/tmp/zhiji-112"))
TESTENV = Path(os.environ.get("ZHIJI_TESTENV", "/home/firefly/zhiji-testenv-gpu"))
V2 = ROOT / "tools" / "v2.sh"
INPUT = TESTENV / "bin" / "input.sh"
X_ZHIJI, Y_ZHIJI = 1320, 955
X_EMBARK, Y_EMBARK = 1840, 780
X_SWITCH, Y_SWITCH = 180, 794
X_NODE, Y_NODE = 910, 770
BASELINE = "/home/firefly/zhiji-testenv-gpu/evidence/c56v-3.3.109-gpu-final2/lv0-first-combat.png"


class Ctx:
    def __init__(self, a):
        self.a = a
        self.ev = Path(a.evidence)
        self.ev.mkdir(parents=True, exist_ok=True)
        self.checks = []
        self.runlog = open(self.ev / "run.log", "a", encoding="utf-8")

    def log(self, m):
        line = f"[{time.strftime('%H:%M:%S')}] {m}"
        print(line, flush=True)
        self.runlog.write(line + "\n")
        self.runlog.flush()

    def check(self, name, cond, detail=""):
        ok = bool(cond)
        self.checks.append((name, ok, detail))
        self.log(f"CHECK {name} {'PASS' if ok else 'FAIL'} {detail}".rstrip())
        return ok

    def env(self, session, profile):
        e = os.environ.copy()
        e.update(ZHIJI_ROOT=str(ROOT), ZHIJI_TESTENV=str(TESTENV), V2_SESSION=session,
                 V2_PROFILE=profile, V2_START_WAIT="240")
        return e

    def v2(self, args, session, profile, timeout=240):
        try:
            return subprocess.run(["bash", str(V2), *args], env=self.env(session, profile),
                                  cwd=str(ROOT), capture_output=True, text=True, errors="replace", timeout=timeout)
        except subprocess.TimeoutExpired as e:
            class R:
                returncode = 124
                stdout = e.stdout if isinstance(e.stdout, str) else ""
                stderr = f"timeout {timeout}s"
            return R()

    def glog(self, session):
        try:
            return (TESTENV / "runs" / session / "work" / "game.log").read_text(encoding="utf-8", errors="replace")
        except OSError:
            return ""

    def wait_log(self, session, pat, timeout=30):
        end = time.time() + timeout
        while time.time() < end:
            if re.search(pat, self.glog(session)):
                return True
            time.sleep(0.4)
        return False

    def cmd(self, session, profile, text, pat, timeout=60):
        r = self.v2(["cmd", text, pat, str(timeout)], session, profile, timeout=timeout + 30)
        ok = r.returncode == 0
        self.log(f"cmd {text!r} -> {'PASS' if ok else 'FAIL'} /{pat}/")
        return ok

    def press(self, session, profile, text, pat, timeout=30):
        return self.cmd(session, profile, f"press:{text}", pat, timeout)

    def click(self, session, x, y):
        subprocess.run(["bash", str(INPUT), "--session", session, "mousemove", str(x), str(y),
                        "click", "1"], capture_output=True, text=True, timeout=30)
        time.sleep(0.8)

    def wheel(self, session, x, y, n=1, button=5):
        for _ in range(n):
            subprocess.run(["bash", str(INPUT), "--session", session, "mousemove", str(x), str(y)],
                           capture_output=True, text=True, timeout=30)
            subprocess.run(["bash", str(INPUT), "--session", session, "click", str(button)],
                           capture_output=True, text=True, timeout=30)
            time.sleep(0.5)

    def shot_retry(self, session, profile, name, tries=5, min_size=150_000, pause=1.0):
        for _ in range(tries):
            path = self.ev / name
            r = self.v2(["shot", str(path)], session, profile, timeout=90)
            if r.returncode == 0 and path.exists() and path.stat().st_size > min_size:
                self.log(f"shot {name} ok=True size={path.stat().st_size}")
                return True
            time.sleep(pause)
        self.log(f"shot {name} ok=False after {tries}")
        return False

    def stop(self, session, profile):
        self.v2(["evidence", str(self.ev / f"session-{session}")], session, profile, timeout=60)
        self.v2(["stop"], session, profile, timeout=60)
        self.log(f"stopped {session}")

    def start(self, session, profile):
        self.log(f"== session={session} profile={profile}")
        r = self.v2(["start"], session, profile, timeout=420)
        if r.returncode != 0:
            self.check(f"{session} start", False, (r.stdout or r.stderr or "").strip()[-200:])
            return False
        return self.check(f"{session} start+hooks", self.wait_log(session, r"patched all hooks ok=", 30))

    def prep(self, session, level=None, unlocked=5, no_prefs=False):
        profile = session + "-profile"
        dst = TESTENV / "saves" / profile
        if dst.exists():
            shutil.rmtree(dst)
        shutil.copytree(TESTENV / "saves" / "mod-ready", dst, symlinks=True)
        base = dst / ".local" / "share" / "SlayTheSpire2"
        for f in ["zhiji_log.txt", "zhiji_report.txt", "zhiji_cmd", "zhiji_debug", "zhiji_hpmult"]:
            p = base / f
            if p.is_file():
                p.unlink()
        sf = base / "default" / "1" / "settings.save"
        d = json.loads(sf.read_text(encoding="utf-8"))
        d["language"] = "zhs"
        sf.write_text(json.dumps(d, ensure_ascii=False, indent=2), encoding="utf-8")
        for pp in base.glob("default/1/**/progress.save"):
            try:
                g = json.loads(pp.read_text(encoding="utf-8"))
            except Exception:
                continue
            if "enable_ftues" in g:
                g["enable_ftues"] = False
                pp.write_text(json.dumps(g, ensure_ascii=False, indent=2), encoding="utf-8")
        pref = base / "zhiji_prefs.json"
        if no_prefs:
            if pref.exists():
                pref.unlink()
        else:
            pref.write_text(json.dumps({"animMode": 1, "animOn": True, "animSpeed": 1, "motionMode": 0,
                                        "contractLevel": 0, "contractUnlocked": unlocked}), encoding="utf-8")
        return profile

    def enter_run(self, session, profile, switch_clicks, tag):
        self.press(session, profile, "单人", "SCREEN select", 30)
        time.sleep(2.0)
        self.click(session, X_ZHIJI, Y_ZHIJI)
        if not self.wait_log(session, r"SCREEN select ZHIJI", 20):
            self.check(f"{tag} select zhiji", False, "no SCREEN select ZHIJI")
            return False
        self.check(f"{tag} select zhiji", True)
        time.sleep(2.0)
        if "ascension_singleplayer_ftue" in self.glog(session):
            self.press(session, profile, "了解", "debug: press '了解' -> 1", 20)
            time.sleep(1.5)
            self.click(session, X_ZHIJI, Y_ZHIJI)
            time.sleep(1.8)
        for k in range(1, switch_clicks + 1):
            before = len(re.findall(r"contract toggle clicked", self.glog(session)))
            self.click(session, X_SWITCH, Y_SWITCH)
            ok = self.wait_log(session, rf"contract toggle clicked level={k} unlocked=", 8)
            after = len(re.findall(r"contract toggle clicked", self.glog(session)))
            self.check(f"{tag} switch click -> lv{k}", ok and after > before)
            time.sleep(0.4)
        if switch_clicks:
            self.shot_retry(session, profile, f"{tag}-select-lv{switch_clicks}.png")
        self.click(session, X_EMBARK, Y_EMBARK)
        ok = self.wait_log(session, r"contract snapshot level=", 90)
        self.check(f"{tag} embark -> snapshot", ok)
        time.sleep(5.0)
        return ok

    def first_combat(self, session, profile):
        self.shot_retry(session, profile, f"{Path(self.a.evidence).name}-map.png")
        self.click(session, X_NODE, Y_NODE)
        ok = self.wait_log(session, r"room entered: CombatRoom", 25)
        if not ok:
            self.click(session, X_NODE, Y_NODE)
            ok = self.wait_log(session, r"room entered: CombatRoom", 25)
        self.check("map node -> CombatRoom", ok)
        if ok:
            self.wait_log(session, r"turn start sync", 30)
        time.sleep(4.0)
        return ok

    @staticmethod
    def _hud_text_mask(path):
        """HUD 白字掩码（x 0..1100, y 130..260）：只取近白文字像素，避开会动的场景背景。"""
        import numpy as np
        a = np.asarray(Image.open(path).convert("RGB")).astype(int)[130:260, 0:1100]
        r, g, b = a[:, :, 0], a[:, :, 1], a[:, :, 2]
        return (r > 190) & (g > 190) & (b > 180) & (abs(r - g) < 40) & (abs(g - b) < 50)

    def hud_compare(self, new_png):
        try:
            base = self._hud_text_mask(self.a.baseline or BASELINE)
            new = self._hud_text_mask(new_png)
            xor = int((base ^ new).sum())
            total = int(base.sum()) or 1
            self.check("hud0 0级 HUD 白字掩码逐像素一致 vs 3.3.109 baseline（x0..1100,y130..260）",
                       xor <= 30, f"xor={xor} base_px={int(base.sum())} new_px={int(new.sum())} frac={xor/total:.5f}")
        except Exception as e:
            self.check("hud0 0级 HUD 逐像素一致 vs baseline", False, f"compare fail: {e}")

    def scenario_hud0(self):
        session = f"{self.a.session}hud0"
        profile = self.prep(session, no_prefs=True)
        if not self.start(session, profile):
            self.stop(session, profile)
            return
        self.enter_run(session, profile, 0, "hud0")
        self.first_combat(session, profile)
        self.cmd(session, profile, "t:hudtext", "contract=0 contractHint=[]", 20)
        self.cmd(session, profile, "t:hudtest", r"contract0=\[\]", 20)
        g = self.glog(session)
        self.check("hud0 t:hudtest contract fields",
                   "contract0=[] contract1=[饥约 1] contract3=[饥约 3] contract5=[饥约 5] contract9=[饥约 5]" in g)
        self.shot_retry(session, profile, "hud-lv0.png")
        self.hud_compare(self.ev / "hud-lv0.png")
        self.stop(session, profile)

    def scenario_hud3(self):
        session = f"{self.a.session}hud3"
        profile = self.prep(session, unlocked=5)
        if not self.start(session, profile):
            self.stop(session, profile)
            return
        ok = self.enter_run(session, profile, 3, "hud3")
        if not ok:
            self.stop(session, profile)
            return
        self.check("hud3 snapshot level=3", "contract snapshot level=3 select=3 unlocked=5 relic=ok gold=99->75 potionSlots=3->3" in self.glog(session))
        self.first_combat(session, profile)
        self.cmd(session, profile, "t:hudtext", "contract=3 contractHint=\\[饥约 3\\]", 20)
        line = [l for l in self.glog(session).splitlines() if "t:hudtext form=" in l][-1:]
        self.log("  " + (line[0] if line else "no hudtext line"))
        self.check("hud3 contractHint=[饥约 3]", bool(line) and "contractHint=[饥约 3]" in line[0])
        self.shot_retry(session, profile, "hud-lv3.png")
        self.stop(session, profile)

    def scenario_hud5(self):
        session = f"{self.a.session}hud5"
        profile = self.prep(session, unlocked=5)
        if not self.start(session, profile):
            self.stop(session, profile)
            return
        ok = self.enter_run(session, profile, 5, "hud5")
        if not ok:
            self.stop(session, profile)
            return
        self.check("hud5 snapshot level=5 potion 3->2",
                   "contract snapshot level=5 select=5 unlocked=5 relic=ok gold=99->75 potionSlots=3->2" in self.glog(session))
        self.first_combat(session, profile)
        self.cmd(session, profile, "t:hudtext", r"contract=5 contractHint=\[饥约 5\]", 20)
        line = [l for l in self.glog(session).splitlines() if "t:hudtext form=" in l][-1:]
        self.log("  " + (line[0] if line else "no hudtext line"))
        self.check("hud5 contractHint=[饥约 5]", bool(line) and "contractHint=[饥约 5]" in line[0])
        self.shot_retry(session, profile, "hud-lv5.png")
        self.stop(session, profile)

    def scenario_arrow(self):
        """选人页返回箭头不被第三开关覆盖：真实鼠标点 (82,780) 返回主菜单且不触发 contract toggle；三开关仍可点。"""
        session = f"{self.a.session}arrow"
        profile = self.prep(session, unlocked=5)
        if not self.start(session, profile):
            self.stop(session, profile)
            return
        self.press(session, profile, "单人", "SCREEN select", 30)
        time.sleep(2.0)
        self.click(session, X_ZHIJI, Y_ZHIJI)
        if not self.wait_log(session, r"SCREEN select ZHIJI", 20):
            self.check("arrow select zhiji", False)
            self.stop(session, profile)
            return
        time.sleep(2.0)
        if "ascension_singleplayer_ftue" in self.glog(session):
            self.press(session, profile, "了解", "debug: press '了解' -> 1", 20)
            time.sleep(1.2)
            self.click(session, X_ZHIJI, Y_ZHIJI)
            time.sleep(1.8)
        self.shot_retry(session, profile, "arrow-01-select-before.png")
        n0 = self.glog(session).count("contract toggle clicked")
        self.click(session, 82, 780)
        time.sleep(2.0)
        n1 = self.glog(session).count("contract toggle clicked")
        self.check("arrow 1080p 点(82,780)不触发 contract toggle", n1 == n0, f"toggles {n0}->{n1}")
        sel0 = self.glog(session).count("SCREEN select IRONCLAD")
        ok = self.press(session, profile, "单人", "SCREEN select", 30)
        time.sleep(1.5)
        sel1 = self.glog(session).count("SCREEN select IRONCLAD")
        self.check("arrow 1080p 点(82,780)返回主菜单（可再进选人页）", ok and sel1 > sel0, f"select_lines {sel0}->{sel1}")
        self.shot_retry(session, profile, "arrow-02-back-to-select.png")
        self.click(session, X_ZHIJI, Y_ZHIJI)
        time.sleep(2.0)
        n2 = self.glog(session).count("contract toggle clicked")
        self.click(session, X_SWITCH, Y_SWITCH)
        ok = self.wait_log(session, r"contract toggle clicked level=1 unlocked=5", 8)
        n3 = self.glog(session).count("contract toggle clicked")
        self.check("arrow 1080p 三开关仍可点 (180,794 -> level=1)", ok and n3 == n2 + 1, f"toggles {n2}->{n3}")
        self.shot_retry(session, profile, "arrow-03-after-switch-click.png")
        n4 = self.glog(session).count("contract toggle clicked")
        self.click(session, 82, 780)
        time.sleep(2.0)
        n5 = self.glog(session).count("contract toggle clicked")
        self.check("arrow 1080p 再点(82,780)仍返回且不触发（已选开关后）", n5 == n4, f"toggles {n4}->{n5}")
        self.shot_retry(session, profile, "arrow-04-after-second-arrow.png")
        self.stop(session, profile)

    def scenario_jmcclamp(self):
        """Jmc 第三项真实鼠标选未解锁级（unlocked=1 选 2 级）→ 钳到 1 并回写 Jmc；prefs=1、下拉显示 1 级。"""
        session = f"{self.a.session}jclamp"
        profile = self.prep(session, unlocked=1)
        if not self.start(session, profile):
            self.stop(session, profile)
            return
        self.click(session, 775, 857)          # 主菜单 设置
        time.sleep(2.0)
        self.click(session, 1479, 113)         # 模组设置 tab
        time.sleep(2.5)
        self.click(session, 1004, 369)         # 折叠 JmcModLib 区块，露出三行
        time.sleep(1.5)
        self.shot_retry(session, profile, "jclamp-01-mod-settings.png")
        self.click(session, 1305, 855)         # 打开 饥约 下拉
        time.sleep(1.2)
        self.shot_retry(session, profile, "jclamp-02-dropdown-open.png")
        self.wheel(session, 1200, 912, 1, 5)   # 滚一格：0 -> 2 级
        time.sleep(0.8)
        self.shot_retry(session, profile, "jclamp-03-dropdown-wheel.png")
        self.click(session, 1240, 912)         # 点可见项（2 级 饥肠，未解锁）
        ok = self.wait_log(session, r"contract level=1 \(1 级 薄餐\) source=jmc changed-from=0 clamped-to-unlocked=1", 8)
        self.check("jclamp 选未解锁 2 级 -> 钳到 1 级", ok)
        ok2 = self.wait_log(session, r"settings push jmc contract label=1 级 薄餐 ok=True", 8)
        self.check("jclamp 钳制后回写 Jmc（标签=1 级 薄餐）", ok2)
        pref = TESTENV / "saves" / profile / ".local" / "share" / "SlayTheSpire2" / "zhiji_prefs.json"
        try:
            pj = json.loads(pref.read_text(encoding="utf-8"))
            self.check("jclamp prefs contractLevel=1", pj.get("contractLevel") == 1, f"prefs={pj}")
        except Exception as e:
            self.check("jclamp prefs contractLevel=1", False, str(e))
        self.shot_retry(session, profile, "jclamp-04-after-clamp.png")
        self.cmd(session, profile, "t:contract", r"t:contract level=1 unlocked=1 select=1 label=1 级 薄餐", 20)
        self.stop(session, profile)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--session", default="c56b")
    ap.add_argument("--evidence", default="")
    ap.add_argument("--only", default="hud0,hud3,hud5,arrow,jmcclamp")
    ap.add_argument("--baseline", default="")
    a = ap.parse_args()
    if not a.evidence:
        a.evidence = str(TESTENV / "evidence" / f"v3-contract-b-{a.session}")
    c = Ctx(a)
    want = set(x.strip() for x in a.only.split(",") if x.strip())
    c.log(f"v3-contract-b start session={a.session} only={a.only} root={ROOT} testenv={TESTENV} ev={a.evidence}")
    if "hud0" in want:
        c.scenario_hud0()
    if "hud3" in want:
        c.scenario_hud3()
    if "hud5" in want:
        c.scenario_hud5()
    if "arrow" in want:
        c.scenario_arrow()
    if "jmcclamp" in want:
        c.scenario_jmcclamp()
    nfail = sum(1 for _, ok, _ in c.checks if not ok)
    c.log(f"v3-contract-b RESULT: {'PASS' if nfail == 0 else 'FAIL'} checks={len(c.checks)} fail={nfail}")
    (c.ev / "report.txt").write_text(
        "\n".join(f"{'PASS' if ok else 'FAIL'} {n} {d}".rstrip() for n, ok, d in c.checks) + "\n", encoding="utf-8")
    sys.exit(1 if nfail else 0)


if __name__ == "__main__":
    main()
