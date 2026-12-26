#!/usr/bin/env python3
"""吱咿 Zhiji —— 饥约 0–5 级 V3（GPU 1080p / zhs；3.3.109 第 48 轮新增）。

从 `mod-ready`（无存档、无 zhiji_prefs.json）复制独立 profile：
  - settings.save language=zhs；progress.save enable_ftues=False（e2e 同款，避免教学 FTUE）；
  - 预写 zhiji_prefs.json（`contractLevel=0, contractUnlocked=5`）或**不写**（验证旧 prefs 缺键默认 0/1）。
全程真实鼠标/文本按钮（`press:` 是 mod 调试台，命中界面文字后走引擎点击处理）：
  主菜单 `press:单人` → 选人页点吱咿 (1320,955) → 进阶解锁 FTUE `press:了解` → 再点吱咿 →
  第三开关「饥约」鼠标点 (180,794) N 次 → 出战 ✓ 鼠标点 (1840,780) → 新局 RunSetUpPostfix
  → `contract snapshot … gold=99->75 potionSlots=3->(2|3)` → 首战 `t:enc:SLIMES_WEAK@3` 验敌人 +4%/级
  → level 3 额外 `t:forcesave`+`savequit`+`press:继续` 验续档不二次快照。
另含两个独立会话：lose（失败不解锁：真实新局 0 级 + t:contract:apply:1 + hurt:300）与 jmc（设置页第三项
「饥约」截图 + `t:anim:status` contractKey/contractInstalled + 日志 `settings bridge state`）。

用法（仓库根）：
  ZHIJI_TESTENV=/home/firefly/zhiji-testenv-gpu python3 tools/v3-contract.py \
      --session c56v --evidence /home/firefly/zhiji-testenv-gpu/evidence/c56v-3.3.109-gpu
  # 子集： --only lv0,lv3,jmc,lose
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

ROOT = Path(os.environ.get("ZHIJI_ROOT", "/home/firefly/zhiji-project"))
TESTENV = Path(os.environ.get("ZHIJI_TESTENV", "/home/firefly/zhiji-testenv-gpu"))
V2 = ROOT / "tools" / "v2.sh"
INPUT = TESTENV / "bin" / "input.sh"

LABELS = ["关", "1 级 薄餐", "2 级 饥肠", "3 级 慢宴", "4 级 血祭", "5 级 无归"]
X_ZHIJI, Y_ZHIJI = 1320, 955      # 1080p 选人页第 7 个角色图标（e2e 实测）
X_EMBARK, Y_EMBARK = 1840, 780    # 1080p 出战 ✓（e2e 实测）
X_SWITCH, Y_SWITCH = 180, 794     # 饥约第三开关 (60,768)+(240,52)
X_POPUP, Y_POPUP = 960, 882       # 进阶解锁 FTUE「了解了」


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

    # ---- process helpers --------------------------------------------
    def env(self, session, profile):
        e = os.environ.copy()
        e.update(ZHIJI_ROOT=str(ROOT), ZHIJI_TESTENV=str(TESTENV), V2_SESSION=session,
                 V2_PROFILE=profile, V2_START_WAIT="240")
        return e

    def v2(self, args, session, profile, timeout=240):
        try:
            return subprocess.run(["bash", str(V2), *args], env=self.env(session, profile),
                                  cwd=str(ROOT), capture_output=True, text=True,
                                  errors="replace", timeout=timeout)
        except subprocess.TimeoutExpired as e:
            class R:
                returncode = 124
                stdout = e.stdout if isinstance(e.stdout, str) else ""
                stderr = f"timeout {timeout}s"
            return R()

    def glog(self, session):
        p = TESTENV / "runs" / session / "work" / "game.log"
        try:
            return p.read_text(encoding="utf-8", errors="replace")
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
        if not ok:
            self.log("  " + (r.stdout or r.stderr or "").strip()[-300:])
        return ok

    def press(self, session, profile, text, pat, timeout=30):
        return self.cmd(session, profile, f"press:{text}", pat, timeout)

    def click(self, session, x, y):
        r = subprocess.run(["bash", str(INPUT), "--session", session, "mousemove", str(x), str(y),
                            "click", "1"], capture_output=True, text=True, timeout=30)
        self.log(f"click {x},{y} rc={r.returncode}")
        time.sleep(0.9)

    def wheel(self, session, x, y, n=1):
        for _ in range(n):
            subprocess.run(["bash", str(INPUT), "--session", session, "mousemove", str(x), str(y)],
                           capture_output=True, text=True, timeout=30)
            subprocess.run(["bash", str(INPUT), "--session", session, "click", "5"],
                           capture_output=True, text=True, timeout=30)
            time.sleep(0.6)

    def shot(self, session, profile, name):
        path = self.ev / name
        r = self.v2(["shot", str(path)], session, profile, timeout=90)
        ok = r.returncode == 0 and path.exists() and path.stat().st_size > 100_000
        self.log(f"shot {name} ok={ok}")
        return ok

    def shot_retry(self, session, profile, name, tries=6, min_size=150_000, pause=1.0):
        for _ in range(tries):
            path = self.ev / name
            r = self.v2(["shot", str(path)], session, profile, timeout=90)
            if r.returncode == 0 and path.exists() and path.stat().st_size > min_size:
                self.log(f"shot {name} ok=True size={path.stat().st_size}")
                return True
            time.sleep(pause)
        self.log(f"shot {name} ok=False after {tries} tries")
        return False

    def stop(self, session, profile):
        self.v2(["evidence", str(self.ev / f"session-{session}")], session, profile, timeout=60)
        self.v2(["stop"], session, profile, timeout=60)
        self.log(f"stopped {session}")

    def start(self, session, profile):
        self.log(f"== session={session} profile={profile}")
        r = self.v2(["start"], session, profile, timeout=420)
        if r.returncode != 0:
            msg = (r.stdout or r.stderr or "").strip()[-300:]
            self.log("start FAIL: " + msg)
            self.check(f"{session} start", False, msg.replace("\n", " "))
            return False
        ok = self.wait_log(session, r"patched all hooks ok=", 30)
        self.check(f"{session} start+hooks", ok)
        return ok

    # ---- fresh profile ----------------------------------------------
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

    def prefs_of(self, profile):
        p = TESTENV / "saves" / profile / ".local" / "share" / "SlayTheSpire2" / "zhiji_prefs.json"
        try:
            return json.loads(p.read_text(encoding="utf-8"))
        except Exception:
            return {}

    # ---- select screen → new run ------------------------------------
    def enter_new_run(self, session, profile, expect_levels, shot_prefix):
        """press:单人 → 点吱咿 → FTUE → 再选吱咿 → 点饥约开关（每次一个期望等级）→ 点 ✓。"""
        clicks = len(expect_levels)
        self.press(session, profile, "单人", "SCREEN select", 30)
        time.sleep(2.0)
        self.shot(session, profile, f"{shot_prefix}-select-initial.png")
        self.click(session, X_ZHIJI, Y_ZHIJI)
        if not self.wait_log(session, r"SCREEN select ZHIJI", 20):
            self.check(f"{shot_prefix} select zhiji", False, "no SCREEN select ZHIJI")
            return False
        self.check(f"{shot_prefix} select zhiji", True)
        time.sleep(2.0)
        # 进阶解锁 FTUE（新 profile 首次选吱咿必现；enable_ftues=false 不拦它）
        if "ascension_singleplayer_ftue" in self.glog(session):
            self.shot(session, profile, f"{shot_prefix}-ftue.png")
            self.press(session, profile, "了解", "debug: press '了解' -> 1", 20)
            time.sleep(1.5)
            self.click(session, X_ZHIJI, Y_ZHIJI)
            time.sleep(1.8)
            self.shot(session, profile, f"{shot_prefix}-select-zhiji.png")
        # 第三开关：真实鼠标点击（每次一个期望等级；unlocked=1 时 0→1→0 循环）
        for k in expect_levels:
            before = len(re.findall(r"contract toggle clicked", self.glog(session)))
            self.click(session, X_SWITCH, Y_SWITCH)
            ok = self.wait_log(session, rf"contract toggle clicked level={k} unlocked=", 8)
            after = len(re.findall(r"contract toggle clicked", self.glog(session)))
            self.check(f"{shot_prefix} switch click -> lv{k}", ok and after > before, f"toggles={after}")
            time.sleep(0.4)
        if clicks:
            self.shot(session, profile, f"{shot_prefix}-select-lv.png")
        # 出战 ✓
        self.click(session, X_EMBARK, Y_EMBARK)
        ok = self.wait_log(session, r"contract snapshot level=", 90)
        self.check(f"{shot_prefix} embark -> run setup snapshot", ok)
        time.sleep(5.0)
        return ok

    # ---- scenarios ---------------------------------------------------
    def scenario_level(self, lv, unlocked, no_prefs, do_continue=False):
        session = f"{self.a.session}{lv}"
        profile = self.prep(session, lv, unlocked, no_prefs=no_prefs)
        if not self.start(session, profile):
            self.stop(session, profile)
            return
        g = self.glog(session)
        self.check(f"lv{lv} entry build 3.3.109", "entry build 3.3.109" in g)
        expect_menu = f"t:contract level=0 unlocked={unlocked} select=0 label=关"
        self.cmd(session, profile, "t:contract", expect_menu, 20)
        self.check(f"lv{lv} menu old-prefs default", expect_menu in self.glog(session),
                   f"unlocked={unlocked} no_prefs={no_prefs}")
        expect_levels = list(range(1, lv + 1)) if not no_prefs else [1, 0]  # no_prefs: 0→1→0 验证开关循环
        self.enter_new_run(session, profile, expect_levels, f"lv{lv}")
        g = self.glog(session)
        exp_snap = (f"contract snapshot level={lv} select={lv} unlocked={unlocked} relic=ok "
                    f"gold=99->{'75' if lv >= 1 else '99'} "
                    f"potionSlots=3->{'2' if lv == 5 else '3'} enemyHpPerLevel=+4%")
        self.check(f"lv{lv} snapshot line", exp_snap in g, exp_snap)
        self.shot_retry(session, profile, f"lv{lv}-run-map.png")
        self.cmd(session, profile, "t:contract",
                 rf"t:contract level={lv} unlocked={unlocked} select={lv} label={re.escape(LABELS[lv])} "
                 rf"run={lv} runLabel={re.escape(LABELS[lv])}", 20)
        if do_continue:
            self.cmd(session, profile, "t:forcesave", "t:forcesave done status=RanToCompletion", 60)
            self.cmd(session, profile, "savequit", "savequit done status=RanToCompletion", 90)
            time.sleep(2.0)
            self.press(session, profile, "继续", r"room entered: (CombatRoom|EventRoom|MapRoom)", 120)
            time.sleep(3.0)
            g2 = self.glog(session)
            n = g2.count("contract snapshot level=")
            self.check(f"lv{lv} continue: no second snapshot", n == 1, f"n={n}")
            self.cmd(session, profile, "t:contract",
                     rf"t:contract level={lv} unlocked={unlocked} select={lv} label={re.escape(LABELS[lv])} "
                     rf"run={lv} runLabel={re.escape(LABELS[lv])}", 20)
            self.shot_retry(session, profile, f"lv{lv}-after-continue.png")
        # 首战：真实鼠标点地图第一个节点（1080p e2e 实测 (910,770)）；失败回退 t:enc
        self.click(session, 910, 770)
        in_combat = self.wait_log(session, r"room entered: CombatRoom", 25)
        if in_combat:
            self.wait_log(session, r"turn start sync", 30)
            self.log(f"map node click -> CombatRoom (in_combat={in_combat})")
        else:
            self.log("map node click no CombatRoom; fallback t:enc")
            self.cmd(session, profile, "t:enc:SLIMES_WEAK@3",
                     "t:enc done SLIMES_WEAK status=RanToCompletion", 120)
        time.sleep(4.0)
        g = self.glog(session)
        lines = re.findall(r"contract enemy hp base=(\d+) -> (\d+) \(lv=(\d+) id=([^)]+)\)", g)
        if lv == 0:
            self.check("lv0 no enemy boost lines", len(lines) == 0, f"n={len(lines)}")
        else:
            # 首战是单体 NIBBIT（1 行）；t:enc SLIMES_WEAK 才有 3 行。>=1 且每行公式/等级正确即可。
            self.check(f"lv{lv} enemy boost lines", len(lines) >= 1, f"n={len(lines)}")
            bad = []
            for b, n, k, _id in lines:
                exp = int(b) + (int(b) * 4 * int(k) + 99) // 100
                if int(n) != exp or int(k) != lv:
                    bad.append((b, n, k))
            self.check(f"lv{lv} enemy hp formula +4%/lv", not bad and len(lines) >= 1, f"bad={bad[:3]}")
            self.log(f"  enemy lines: {lines[:4]}")
        self.shot_retry(session, profile, f"lv{lv}-first-combat.png")
        self.stop(session, profile)

    def scenario_lose(self):
        session = f"{self.a.session}lose"
        profile = self.prep(session, 0, 1, no_prefs=True)
        if not self.start(session, profile):
            self.stop(session, profile)
            return
        self.check("lose entry build 3.3.109", "entry build 3.3.109" in self.glog(session))
        self.enter_new_run(session, profile, [], "lose")
        self.cmd(session, profile, "t:contract", "t:contract level=0 unlocked=1 select=0 label=关 run=0 runLabel=关", 20)
        self.shot_retry(session, profile, "lose-run-map.png")
        self.click(session, 910, 770)
        in_combat = self.wait_log(session, r"room entered: CombatRoom", 25)
        self.check("lose map node -> real first combat", in_combat)
        if in_combat:
            self.wait_log(session, r"turn start sync", 30)
        else:
            self.cmd(session, profile, "t:enc:SLIMES_WEAK@3", "t:enc done SLIMES_WEAK status=RanToCompletion", 120)
        time.sleep(4.0)
        self.shot_retry(session, profile, "lose-first-combat.png")
        self.cmd(session, profile, "t:contract:apply:1", "t:contract applied level=1 relic=ok ", 20)
        self.cmd(session, profile, "t:forcedodge:never", "t:forcedodge force=False never=True", 20)
        self.cmd(session, profile, "hurt:300", "debug hurt 300", 20)
        ok_defeat = self.wait_log(session, r"contract run ended: win=False run=1 unlocked=1", 25)
        time.sleep(2.0)
        g = self.glog(session)
        self.check("lose OnEnded(false) hooked", ok_defeat)
        self.check("lose no unlock log", "contract unlocked=2" not in g)
        self.check("lose prefs unlocked stays 1", self.prefs_of(profile).get("contractUnlocked", 1) == 1,
                   str(self.prefs_of(profile)))
        self.shot_retry(session, profile, "lose-defeat.png")
        self.stop(session, profile)

    def scenario_jmc(self):
        session = f"{self.a.session}jmc"
        profile = self.prep(session, None, 5, no_prefs=False)
        if not self.start(session, profile):
            self.stop(session, profile)
            return
        g = self.glog(session)
        self.check("jmc contractKey registered",
                   "contractKey=吱咿 Zhiji.zhiji_contract_level" in g and "contractInstalled=True" in g)
        self.cmd(session, profile, "t:anim:status",
                 "contractKey=吱咿 Zhiji.zhiji_contract_level contractInstalled=True", 20)
        # 主菜单「设置」用鼠标：GPU 1080p 无存档主菜单四按钮居中 → 单人 757 / 多人 807 / 设置 857 / 退出 907
        # （实测 (775,807) 会点到「多人模式」；press:设置 同时命中主菜单“设置”与“模组设置”按钮 → -> 2）
        self.click(session, 775, 857)
        time.sleep(2.0)
        self.shot_retry(session, profile, "jmc-01-settings.png")
        self.click(session, 1479, 113)
        time.sleep(2.5)
        self.shot_retry(session, profile, "jmc-02-mod-settings.png")
        self.wheel(session, 960, 720, 3)
        time.sleep(1.0)
        self.shot_retry(session, profile, "jmc-03-mod-settings-scrolled.png")
        self.check("jmc 饥约 row in mod settings log", "settings bridge state" in g)
        self.stop(session, profile)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--session", default="c56v")
    ap.add_argument("--evidence", default="")
    ap.add_argument("--only", default="lv0,lv1,lv3,lv5,lose,jmc")
    a = ap.parse_args()
    if not a.evidence:
        a.evidence = str(TESTENV / "evidence" / f"v3-contract-{a.session}")
    c = Ctx(a)
    want = set(x.strip() for x in a.only.split(",") if x.strip())
    c.log(f"v3-contract start session={a.session} only={a.only} testenv={TESTENV} ev={a.evidence}")
    if "lv0" in want:
        c.scenario_level(0, 1, True)
    if "lv1" in want:
        c.scenario_level(1, 5, False)
    if "lv3" in want:
        c.scenario_level(3, 5, False, do_continue=True)
    if "lv5" in want:
        c.scenario_level(5, 5, False)
    if "lose" in want:
        c.scenario_lose()
    if "jmc" in want:
        c.scenario_jmc()
    nfail = sum(1 for _, ok, _ in c.checks if not ok)
    c.log(f"v3-contract RESULT: {'PASS' if nfail == 0 else 'FAIL'} checks={len(c.checks)} fail={nfail}")
    (c.ev / "report.txt").write_text(
        "\n".join(f"{'PASS' if ok else 'FAIL'} {n} {d}".rstrip() for n, ok, d in c.checks) + "\n",
        encoding="utf-8")
    sys.exit(1 if nfail else 0)


if __name__ == "__main__":
    main()
