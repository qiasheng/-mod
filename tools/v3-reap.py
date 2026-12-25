#!/usr/bin/env python3
"""吱咿 Zhiji —— V3 收割流脚本化样本（3.3.82 / 第 25 轮）

在隔离无头容器（`/home/firefly/zhiji-testenv`，`--force-steam=off`、独立 HOME/存档/mods、无网络、
不触碰主机 Steam/桌面/真实存档/真实 mods）里，从 `r18e-profile` 的 Bygone Effigy 50,800 HP 测试战
进入，按场景用测试台 `give:`/`giveup:` 把收割流卡牌放进手牌、真实 `play:` 出牌、`endturn` 走自然回合。
**不使用 `reap:` 调试赋值**：收割值只由秋收/穗盾/拾穗/丰收仪典/旧镰刀/回刃石与真实出牌产生。

用于复评构筑报告 §32.4 的 4 条触发条件（尤其第 2/3 条）：
  - 秋收 + 镰刀 + 穗盾在自然回合下几回合凑满 100 收割？
  - 满 100 时收割之镰的单次兑现与“同费攻击 2 倍”对照；
  - 2 回合内凑满 100 需要哪些组件（是否只是秋收+镰刀，还是必须叠满稀有牌/遗物/升级）。

场景（各自独立复制存档、独立会话，互不影响）：
  base     无遗物、未升级单张：T1 秋收+穗盾+拾穗，T2~T5 每回合穗盾+拾穗，T6 开始 100 → 镰刀 75
  upgraded 无遗物、全升级：T1 24 → T2 30→54 → T3 60→84 → T4 90→99→100 → 镰刀+ 101（4 回合）
  stacked  旧镰刀+回刃石（T1 授予、T2 起始触发；与开场持有在 T2 开始的累计等价）+ 全升级 +
           2×拾穗：T1 30 → T2 开始 61（+6+15+10）→ 丰收仪典+ 100 → 镰刀+ 101（2 回合）
  evolve   全升级填满 100 后 `pulse:400`+`evolve`，打红神牌触发「收获」入手并打出（验证幼年收割
           对红神 Harvest 的跨形态供给；`pulse:400` 只是把饥饿拉满，不写收割）

用法：
  python3 tools/v3-reap.py [--base r18e-profile] [--prefix r25] [--scenarios base,upgraded,stacked,evolve]
      [--evidence DIR] [--keep]
证据：<evidence>/<scenario>/{run.log,summary.txt,zhiji_log.txt,game.log,current_run.save,*.png}
退出码：任一场景检查失败/超时非 0（仍会 stop 容器并拷贝已有证据）。
"""
import argparse
import os
import re
import subprocess
import sys
import threading
import time
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

ROOT = Path(os.environ.get("ZHIJI_ROOT", "/home/firefly/zhiji-project"))
TESTENV = Path(os.environ.get("ZHIJI_TESTENV", "/home/firefly/zhiji-testenv"))
V2 = ROOT / "tools" / "v2.sh"

STATE_RE = re.compile(
    r"state form=(\w+) goldShroud=(\w+) relic=(\w+) hunger=(\d+) pulse=(\d+) feast=(\d+) "
    r"stand=(\d+) atk=(\d+) def=(\d+) php=(\d+)/(\d+) block=(\d+) energy=(\d+) debt=(\d+) "
    r"reap=(\d+) \| enemy bleed=(\d+) hp=(-?\d+)"
)
INT_KEYS = ["hunger", "pulse", "feast", "stand", "atk", "def", "php", "maxhp", "block",
            "energy", "debt", "reap", "bleed", "enemy_hp"]
STR_KEYS = ["form", "goldShroud", "relic"]
SCYTHE_RE = re.compile(r"reap scythe reap=(\d+) dmg=(\d+)(?: keep=(\d+))?")

SCENARIOS = {
    "base": {"upgraded": False, "relics": []},
    "upgraded": {"upgraded": True, "relics": []},
    "stacked": {"upgraded": True, "relics": ["old_scythe", "reapstone"]},
    "evolve": {"upgraded": True, "relics": []},
}

LOCK = threading.Lock()


def p(msg):
    with LOCK:
        print(msg, flush=True)


class Session:
    def __init__(self, scenario, session, profile, evdir, base, keep):
        self.scenario = scenario
        self.session = session
        self.profile = profile
        self.evdir = evdir
        self.base = base
        self.keep = keep
        self.upgraded = SCENARIOS[scenario]["upgraded"]
        self.relics = SCENARIOS[scenario]["relics"]
        self.checks = []
        self.turn_start = {}
        self.turn_end = {}
        self.scythe_dmg = None
        self.scythe_reap_in = None
        self.scythe_after = None
        self.evdir.mkdir(parents=True, exist_ok=True)
        self.runlog = open(evdir / "run.log", "w", encoding="utf-8")

    # ---- logging -----------------------------------------------------
    def log(self, msg):
        line = f"[{time.strftime('%H:%M:%S')}] {msg}"
        self.runlog.write(line + "\n")
        self.runlog.flush()
        p(f"({self.scenario}) {msg}")

    def check(self, name, cond, detail=""):
        ok = bool(cond)
        self.checks.append((name, ok, str(detail)))
        self.log(f"CHECK {name} {'PASS' if ok else 'FAIL'} {detail}".rstrip())
        return ok

    # ---- v2.sh io ----------------------------------------------------
    def v2(self, args, timeout):
        env = os.environ.copy()
        env["V2_SESSION"] = self.session
        env["V2_PROFILE"] = self.profile
        env["ZHIJI_ROOT"] = str(ROOT)
        env["ZHIJI_TESTENV"] = str(TESTENV)
        try:
            return subprocess.run(["bash", str(V2), *args], env=env, cwd=str(ROOT),
                                  capture_output=True, text=True, errors="replace", timeout=timeout)
        except subprocess.TimeoutExpired as e:
            class R:
                returncode = 124
                stdout = (e.stdout or "") if isinstance(e.stdout, str) else ""
                stderr = f"subprocess timeout after {timeout}s"
            return R()

    def cmd(self, text, pat, timeout=30):
        t0 = time.time()
        r = self.v2(["cmd", text, pat, str(timeout)], timeout=timeout + 30)
        out = (r.stdout or "") + (r.stderr or "")
        ok = r.returncode == 0
        self.log(f"cmd {text!r} /{pat}/ -> {'OK' if ok else 'FAIL'} ({time.time() - t0:.1f}s)")
        if not ok:
            self.log("  out: " + out.strip().replace("\n", " | ")[-600:])
        return ok, out

    # ---- game log ----------------------------------------------------
    @property
    def game_log(self):
        return TESTENV / "runs" / self.session / "work" / "game.log"

    def log_lines(self):
        try:
            return self.game_log.read_text(encoding="utf-8", errors="replace").splitlines()
        except FileNotFoundError:
            return []

    def log_count(self):
        return len(self.log_lines())

    def lines_from(self, off):
        return self.log_lines()[off:]

    def wait_log_from(self, off, pat, timeout=180):
        rxp = re.compile(pat)
        deadline = time.time() + timeout
        while time.time() < deadline:
            for ln in self.lines_from(off):
                if rxp.search(ln):
                    return ln
            time.sleep(0.25)
        return None

    # ---- state / hand ------------------------------------------------
    def get_state(self):
        for attempt in range(4):
            ok, out = self.cmd("state", "state form=", 30)
            m = STATE_RE.search(out)
            if m:
                d = dict(zip(STR_KEYS + INT_KEYS, m.groups()))
                for k in INT_KEYS:
                    d[k] = int(d[k])
                d["line"] = m.group(0)
                return d
            time.sleep(1.2)
        raise RuntimeError("state parse failed")

    def get_hand(self):
        for attempt in range(4):
            ok, out = self.cmd("t:hand", "t:hand", 20)
            for ln in out.splitlines():
                m = re.match(r"\[zhiji\] t:hand (.*)$", ln)
                if not m:
                    continue
                rest = m.group(1).strip()
                if rest.startswith("start hp="):
                    continue
                if rest == "" or re.fullmatch(r"(?:[A-Z0-9_]+\(\d+\)\s*)+", rest):
                    cards = [(c, int(cost)) for c, cost in re.findall(r"([A-Z0-9_]+)\((\d+)\)", rest)]
                    return cards, rest
            time.sleep(0.8)
        raise RuntimeError("t:hand parse failed")

    def get_powers(self):
        ok, out = self.cmd("powers", "powers player", 30)
        m = re.search(r"\[zhiji\] powers (.*)", out)
        return (m.group(1) if m else out.strip())[:1500]

    def shot(self, name):
        path = self.evdir / name
        r = self.v2(["shot", str(path)], timeout=60)
        self.log(f"shot {name} rc={r.returncode}")

    def wait_ready(self, timeout=300):
        """等待下一个玩家回合就绪：energy>=1 且手牌已抽。"""
        deadline = time.time() + timeout
        last = None
        while time.time() < deadline:
            try:
                st = self.get_state()
            except Exception:
                time.sleep(2.0)
                continue
            last = st
            if st["energy"] >= 1:
                hand, hs = self.get_hand()
                if len(hand) >= 1:
                    return st, hand, hs
            time.sleep(2.0)
        raise RuntimeError("turn not ready; last=" + (last["line"] if last else "?"))

    # ---- actions -----------------------------------------------------
    def wait_in_hand(self, card, timeout=90):
        deadline = time.time() + timeout
        last = ""
        while time.time() < deadline:
            hand, hs = self.get_hand()
            last = hs
            if any(c == card for c, _ in hand):
                return True, hs
            time.sleep(0.8)
        return False, last

    def give_and_play(self, card, upgraded):
        """giveup/give 把牌放进手牌（等它真出现在手牌），再 play: 等 cpldone。"""
        if upgraded:
            ok, _out = self.cmd(f"giveup:{card}", f"debug giveup {card} up=True", 30)
        else:
            ok, _out = self.cmd(f"give:{card}", f"debug give {card} ok=True", 30)
        if not ok:
            return False, [], "give/giveup failed"
        inhand, hs = self.wait_in_hand(card, 90)
        if not inhand:
            return False, [], "not in hand: " + hs
        off = self.log_count()
        ok, out = self.cmd(f"play:{card}", rf"cpldone {card} |not in hand|debug play {card} -> False", 240)
        lines = self.lines_from(off)
        done = any(f"cpldone {card} " in ln for ln in lines)
        if not done:
            return False, lines, "no cpldone (out=" + out.strip().replace("\n", " | ")[-300:] + ")"
        return True, lines, ""

    def end_turn(self):
        off = self.log_count()
        ok, _out = self.cmd("endturn", "debug endturn invoked", 30)
        return ok, off

    def plan(self, turn, st):
        sc = self.scenario
        if sc == "base":
            if turn == 1:
                return ["AUTUMN_HARVEST", "REAP_GUARD", "GLEAN"]
            if st["reap"] >= 100:
                return ["REAP_SCYTHE"]
            if turn <= 5:
                return ["REAP_GUARD", "GLEAN"]
            return []
        if sc == "upgraded":
            if turn == 1:
                return ["AUTUMN_HARVEST", "REAP_GUARD", "GLEAN"]
            if st["reap"] >= 100:
                return ["REAP_SCYTHE"]
            if turn == 4:
                return ["REAP_GUARD", "GLEAN", "REAP_SCYTHE"]
            if turn <= 3:
                return ["REAP_GUARD", "GLEAN"]
            return []
        if sc == "stacked":
            if turn == 1:
                return ["AUTUMN_HARVEST", "GLEAN", "GLEAN"]
            if turn == 2:
                return ["REAP_RITE", "REAP_SCYTHE"]
            return []
        if sc == "evolve":
            if turn == 1:
                return ["AUTUMN_HARVEST", "REAP_GUARD", "GLEAN"]
            if turn in (2, 3):
                return ["REAP_GUARD", "GLEAN"]
            if turn == 4:
                return ["REAP_GUARD", "GLEAN"]
            return []
        return []

    def fmt_lines(self, lines, keys):
        keys = tuple(keys)
        out = []
        for ln in lines:
            body = ln.split("] ", 1)[-1]
            if any(k in body for k in keys):
                out.append(body.strip())
        return out

    # ---- evolve special step ----------------------------------------
    def evolve_block(self, summary):
        st = self.get_state()
        self.check("evolve_pre_reap_100", st["reap"] == 100, str(st["reap"]))
        ok, _o = self.cmd("pulse:400", r"debug pulse \+400", 30)
        if not ok:
            raise RuntimeError("pulse:400 failed")
        time.sleep(0.6)
        st = self.get_state()
        self.check("evolve_hunger_100", st["hunger"] == 100, str(st["hunger"]))
        off_ev = self.log_count()
        ok, out = self.cmd("evolve", "debug evolve form=", 30)
        if not ok:
            raise RuntimeError("evolve failed")
        ev = self.wait_log_from(off_ev, r"debug evolve form=", 30)
        evline = ev.split("] ", 1)[-1] if ev else out.strip().replace("\n", " | ")
        self.log("evolve: " + evline)
        summary.append("evolve: " + evline)
        st = self.get_state()
        self.log("after evolve: " + st["line"])
        summary.append("after evolve: " + st["line"])
        self.check("evolve_form_redgod", st["form"] == "RedGod", st["form"])
        self.check("evolve_reap_kept", st["reap"] == 100, str(st["reap"]))
        pw = self.get_powers()
        self.log("powers after evolve: " + pw)
        summary.append("powers after evolve: " + pw)
        # 打一张红神牌：GainReap(15) 在 reap=100 时触发「收获」入手
        off = self.log_count()
        ok, lines, err = self.give_and_play("GLUTTONY", False)
        if not ok:
            self.check("evolve_play_gluttony", False, err)
            raise RuntimeError("play GLUTTONY failed: " + err)
        self.check("evolve_play_gluttony", True, "")
        hit = self.wait_log_from(off, r"reap full -> harvest added to hand", 120)
        self.check("harvest_granted_log", bool(hit), (hit or "").strip())
        if hit:
            summary.append("grant: " + hit.split("] ", 1)[-1])
        time.sleep(1.5)
        hand, hs = self.get_hand()
        self.log("hand after gluttony: " + hs)
        summary.append("hand after gluttony: " + hs)
        has_h = any(c == "HARVEST" for c, _ in hand)
        self.check("harvest_in_hand", has_h, hs)
        if not has_h:
            self.check("harvest_played", False, "not in hand")
            return
        off2 = self.log_count()
        ok, out = self.cmd("play:HARVEST", r"cpldone HARVEST |not in hand|debug play HARVEST -> False", 240)
        lines2 = self.lines_from(off2)
        played = any("cpldone HARVEST " in ln for ln in lines2)
        self.check("harvest_played", played, "cpldone HARVEST")
        detail = self.fmt_lines(lines2, ["harvest hp cost", "harvest form", "harvest growth",
                                          "harvest guard", "harvest war", "harvest balance",
                                          "revert", "pending"])
        self.log("harvest lines: " + " | ".join(detail)[:1200])
        summary.append("harvest: " + " | ".join(detail)[:1000])
        after = self.get_state()
        self.log("after harvest: " + after["line"])
        summary.append("after harvest: " + after["line"])
        if played:
            self.check("harvest_reap_cleared", after["reap"] == 0, str(after["reap"]))
            self.check("harvest_form_guard", any("harvest form=Guard" in ln for ln in detail), "")

    # ---- scenario checks ---------------------------------------------
    def scenario_checks(self, fill_turn, fill_where):
        ts, te = self.turn_start, self.turn_end
        all_lines = self.log_lines()

        def start(t):
            return ts[t]["reap"] if t in ts else None

        def end(t):
            return te[t]["reap"] if t in te else None

        if self.scenario == "base":
            self.check("T1_end_16", end(1) == 16, str(end(1)))
            self.check("T2_start_20", start(2) == 20, str(start(2)))
            self.check("T2_end_36", end(2) == 36, str(end(2)))
            self.check("T3_start_40", start(3) == 40, str(start(3)))
            self.check("T3_end_56", end(3) == 56, str(end(3)))
            self.check("T4_start_60", start(4) == 60, str(start(4)))
            self.check("T4_end_76", end(4) == 76, str(end(4)))
            self.check("T5_start_80", start(5) == 80, str(start(5)))
            self.check("T5_end_96", end(5) == 96, str(end(5)))
            self.check("T6_start_100", start(6) == 100, str(start(6)))
            self.check("fill_turn_6", fill_turn == 6 and fill_where == "start",
                       f"{fill_turn}/{fill_where}")
            self.check("scythe_dmg_75", self.scythe_dmg == 75, str(self.scythe_dmg))
            self.check("scythe_reap_in_100", self.scythe_reap_in == 100, str(self.scythe_reap_in))
            self.check("scythe_reap_cleared", self.scythe_after is not None and self.scythe_after["reap"] == 0,
                       str(self.scythe_after["reap"] if self.scythe_after else None))
            n_auto = sum(1 for ln in all_lines if "autumn harvest +4 reap" in ln)
            self.check("autumn_4_x5", n_auto == 5, str(n_auto))
            self.check("no_old_scythe", not any("old scythe +" in ln for ln in all_lines), "")
            self.check("no_reapstone", not any("reapstone +" in ln for ln in all_lines), "")
        elif self.scenario == "upgraded":
            self.check("T1_end_24", end(1) == 24, str(end(1)))
            self.check("T2_start_30", start(2) == 30, str(start(2)))
            self.check("T2_end_54", end(2) == 54, str(end(2)))
            self.check("T3_start_60", start(3) == 60, str(start(3)))
            self.check("T3_end_84", end(3) == 84, str(end(3)))
            self.check("T4_start_90", start(4) == 90, str(start(4)))
            self.check("fill_turn_4", fill_turn == 4 and fill_where == "after_GLEAN",
                       f"{fill_turn}/{fill_where}")
            self.check("scythe_dmg_101", self.scythe_dmg == 101, str(self.scythe_dmg))
            self.check("scythe_reap_in_100", self.scythe_reap_in == 100, str(self.scythe_reap_in))
            self.check("scythe_reap_cleared", self.scythe_after is not None and self.scythe_after["reap"] == 0,
                       str(self.scythe_after["reap"] if self.scythe_after else None))
            n_auto = sum(1 for ln in all_lines if "autumn harvest +6 reap" in ln)
            self.check("autumn_6_x3", n_auto == 3, str(n_auto))
        elif self.scenario == "stacked":
            self.check("T1_end_30", end(1) == 30, str(end(1)))
            self.check("T2_start_61", start(2) == 61, str(start(2)))
            self.check("fill_turn_2", fill_turn == 2 and fill_where == "after_REAP_RITE",
                       f"{fill_turn}/{fill_where}")
            self.check("scythe_dmg_101", self.scythe_dmg == 101, str(self.scythe_dmg))
            self.check("scythe_reap_in_100", self.scythe_reap_in == 100, str(self.scythe_reap_in))
            # 回刃石：收割之镰结算后保留 1/3（100/3=33），不归零
            self.check("scythe_keep_33", self.scythe_after is not None and self.scythe_after["reap"] == 33,
                       str(self.scythe_after["reap"] if self.scythe_after else None))
            self.check("scythe_keep_log", any("keep=33" in ln for ln in all_lines), "")
            self.check("old_scythe_triggered", any("old scythe +15" in ln for ln in all_lines), "")
            self.check("reapstone_triggered", any("reapstone +10" in ln for ln in all_lines), "")
            self.check("autumn_6_x1", sum(1 for ln in all_lines if "autumn harvest +6 reap" in ln) == 1, "")
            self.check("reap_rite_40", any("reap=100" in ln for ln in all_lines), "")
        # evolve 的检查在 evolve_block 里

    def run(self):
        fail = False
        summary = [f"### scenario={self.scenario} session={self.session} profile={self.profile} "
                   f"base={self.base} upgraded={self.upgraded} relics={self.relics}"]
        start_reap_100 = None
        try:
            r = self.v2(["newprofile", self.base, self.profile], timeout=180)
            self.log(f"newprofile {self.base} -> {self.profile} rc={r.returncode}")
            if r.returncode != 0:
                raise RuntimeError("newprofile failed: " + ((r.stdout or "") + (r.stderr or ""))[-400:])
            r = self.v2(["start"], timeout=360)
            self.log(f"start rc={r.returncode}")
            if r.returncode != 0:
                raise RuntimeError("start failed: " + ((r.stdout or "") + (r.stderr or ""))[-600:])
            time.sleep(2.0)
            off_cont = self.log_count()
            ok, _out = self.cmd("press:continue", "room entered: CombatRoom", 480)
            if not ok:
                raise RuntimeError("press:continue -> CombatRoom timeout")
            # 测试台时序：回合开始资源（秋收/遗物）在能量重置之后由 OnPlayerTurnStart 结算，
            # 最后落 `turn start sync`；必须等它再读 state，否则会读到秋收触发前的旧收割值（r25 首跑踩到）。
            if not any("turn start sync" in ln for ln in self.lines_from(off_cont)):
                if not self.wait_log_from(off_cont, r"turn start sync", 180):
                    raise RuntimeError("timeout waiting first turn start sync")
            st, hand, hs = self.wait_ready()
            self.log("initial: " + st["line"] + " hand=" + hs)
            summary.append("initial: " + st["line"] + " hand=" + hs)
            self.check("initial_form_normal", st["form"] == "Normal", st["form"])
            self.check("initial_reap_0", st["reap"] == 0, str(st["reap"]))
            if self.relics:
                for rel in self.relics:
                    # 调试命令的实际日志：old_scythe -> "debug relic old scythe"；
                    # reapstone -> "debug relic reapstone"（不是 relic:old_scythe）。
                    want = {"old_scythe": r"debug relic old scythe",
                            "reapstone": r"debug relic reapstone"}[rel]
                    ok, _o = self.cmd(f"relic:{rel}", want, 30)
                    if not ok:
                        raise RuntimeError(f"grant {rel} failed")
                    time.sleep(1.0)
                ok, out = self.cmd("relics", "relics: ", 30)
                line = out.strip().splitlines()[-1] if out.strip() else ""
                self.log("relics: " + line[:600])
                summary.append("relics: " + line[:600])
                for rel in self.relics:
                    self.check(f"relic_{rel}_present", rel.upper() in line.upper(), rel)

            shot100 = False
            fill_turn = None
            fill_where = None
            played_scythe = False
            for turn in range(1, 9):
                if st["energy"] < 1:
                    st, hand, hs = self.wait_ready()
                st = self.get_state()
                pw = self.get_powers()
                self.log(f"T{turn} start: " + st["line"] + " hand=" + hs)
                self.log(f"T{turn} powers: " + pw)
                summary.append(f"T{turn} start: " + st["line"] + " hand=" + hs)
                summary.append(f"T{turn} powers: " + pw)
                self.turn_start[turn] = st
                if st["reap"] >= 100 and fill_turn is None:
                    fill_turn, fill_where = turn, "start"
                if st["reap"] >= 100 and start_reap_100 is None:
                    start_reap_100 = turn
                if st["reap"] >= 100 and not shot100:
                    time.sleep(1.0)
                    self.shot(f"{self.scenario}-reap100-t{turn}.png")
                    shot100 = True
                plan = self.plan(turn, st)
                self.log(f"T{turn} plan: {plan}")
                if not plan:
                    self.log("no plan -> stop")
                    break
                for card in plan:
                    ok, lines, err = self.give_and_play(card, self.upgraded)
                    if not ok:
                        self.check(f"T{turn}_play_{card}", False, err)
                        raise RuntimeError(f"T{turn} play {card} failed: {err}")
                    after = self.get_state()
                    detail = self.fmt_lines(lines, [
                        "reap=", "autumn harvest", "old scythe", "reapstone", "reap scythe",
                        "harvest added", "harvest hp cost", "harvest growth", "harvest form",
                        "harvest guard", "harvest war", "harvest balance", "glean dmg",
                        "reap guard block", "reap full", "self play",
                    ])
                    self.log(f"T{turn} played {card}: {after['line']} | " + " | ".join(detail)[:800])
                    summary.append(f"T{turn} played {card}: {after['line']}")
                    for d in detail:
                        summary.append("  " + d)
                    if after["reap"] >= 100 and fill_turn is None:
                        fill_turn, fill_where = turn, f"after_{card}"
                    if after["reap"] >= 100 and start_reap_100 is None:
                        start_reap_100 = turn
                    if after["reap"] >= 100 and not shot100:
                        time.sleep(1.0)
                        self.shot(f"{self.scenario}-reap100-t{turn}.png")
                        shot100 = True
                    if card == "REAP_SCYTHE":
                        played_scythe = True
                        m = SCYTHE_RE.search("\n".join(lines))
                        self.scythe_dmg = int(m.group(2)) if m else None
                        self.scythe_reap_in = int(m.group(1)) if m else None
                        self.scythe_after = after
                        self.log(f"T{turn} scythe dmg={self.scythe_dmg} reap_in={self.scythe_reap_in}")
                        summary.append(f"T{turn} scythe dmg={self.scythe_dmg} reap_in={self.scythe_reap_in}")
                st_end = self.get_state()
                self.log(f"T{turn} end: " + st_end["line"])
                summary.append(f"T{turn} end: " + st_end["line"])
                self.turn_end[turn] = st_end
                if self.scenario == "evolve" and turn == 4:
                    self.evolve_block(summary)
                    break
                if played_scythe:
                    break
                if turn >= 8:
                    break
                ok, off_et = self.end_turn()
                if not ok:
                    raise RuntimeError("endturn failed")
                if not self.wait_log_from(off_et, r"turn start sync", 360):
                    raise RuntimeError("timeout waiting next turn start sync")
                st, hand, hs = self.wait_ready()

            self.scenario_checks(fill_turn, fill_where)
            if not any(not ok for _, ok, _ in self.checks):
                pass
            else:
                fail = True
            summary.append("checks: " + " ".join(
                f"{n}={'PASS' if ok else 'FAIL'}" for n, ok, _ in self.checks))
            summary.append(f"result: fill_turn={fill_turn} fill_where={fill_where} "
                           f"scythe_dmg={self.scythe_dmg} scythe_reap_in={self.scythe_reap_in}")
            self.log(f"done scenario={self.scenario} fill_turn={fill_turn} where={fill_where} "
                     f"scythe_dmg={self.scythe_dmg}")
        except Exception as e:
            fail = True
            self.log(f"ERROR: {e}")
            summary.append(f"ERROR: {e}")
            summary.append("checks: " + " ".join(
                f"{n}={'PASS' if ok else 'FAIL'}" for n, ok, _ in self.checks))
        finally:
            try:
                self.v2(["evidence", str(self.evdir)], timeout=90)
                self.log("evidence copied -> " + str(self.evdir))
            except Exception as e:
                self.log("evidence copy failed: " + str(e))
            (self.evdir / "summary.txt").write_text("\n".join(summary) + "\n", encoding="utf-8")
            if not self.keep:
                try:
                    r = self.v2(["stop"], timeout=180)
                    self.log(f"stop rc={r.returncode}")
                except Exception as e:
                    self.log("stop failed: " + str(e))
            self.runlog.close()
        return not fail


def main():
    ap = argparse.ArgumentParser(description="V3 收割流样本（第 25 轮；复评 §32.4）")
    ap.add_argument("--base", default="r18e-profile", help="exact testenv/saves profile to copy")
    ap.add_argument("--prefix", default="r25", help="session/profile 前缀（默认 r25）")
    ap.add_argument("--scenarios", default="base,upgraded,stacked,evolve",
                    help="逗号分隔：base,upgraded,stacked,evolve")
    ap.add_argument("--evidence", default="", help="证据目录（默认 evidence/r25-reap-<时间>）")
    ap.add_argument("--keep", action="store_true", help="结束后保留容器（调试用）")
    ap.add_argument("--workers", type=int, default=2, help="并行容器数（默认 2，每容器 6GB）")
    args = ap.parse_args()
    scenarios = [s.strip().lower() for s in args.scenarios.split(",") if s.strip()]
    for s in scenarios:
        if s not in SCENARIOS:
            ap.error("unknown scenario: " + s)
    stamp = time.strftime("%Y%m%d-%H%M%S")
    evroot = Path(args.evidence) if args.evidence else TESTENV / "evidence" / f"r25-reap-{stamp}"
    evroot.mkdir(parents=True, exist_ok=True)
    p(f"v3-reap: base={args.base} prefix={args.prefix} scenarios={scenarios} evidence={evroot}")

    sessions = []
    for s in scenarios:
        sess = Session(s, f"{args.prefix}{s[0]}", f"{args.prefix}{s[0]}-profile",
                       evroot / s, args.base, args.keep)
        (evroot / s).mkdir(parents=True, exist_ok=True)
        sessions.append(sess)

    with ThreadPoolExecutor(max_workers=max(1, min(args.workers, len(sessions)))) as ex:
        results = list(ex.map(lambda s: s.run(), sessions))

    agg = []
    for s in sessions:
        sp = s.evdir / "summary.txt"
        if sp.exists():
            agg.append(sp.read_text(encoding="utf-8"))
    (evroot / "summary.txt").write_text("\n".join(agg), encoding="utf-8")
    ok = all(results)
    p("v3-reap: " + ("PASS" if ok else "FAIL") + " -> " + str(evroot / "summary.txt"))
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
