#!/usr/bin/env python3
"""吱咿 Zhiji —— V3 红神三形态脚本化样本（3.3.77 / 第 19 轮，O-31；3.3.79 / 第 21 轮加 --sigil）

在隔离无头容器（`/home/firefly/zhiji-testenv`，`--force-steam=off`、独立 HOME/存档/mods、无网络、
不触碰主机 Steam/桌面/真实存档/真实 mods）里，对同一场高血量测试战分别跑战 / 守 / 均三形态的
真实出牌样本，记录：形态选择（攻防计数→RForm）、红神回合抽牌池、每回合/每张牌的实际伤害、
格挡/治疗/力量/流血、Feast 消耗与透支债务、收割（Reap）与「收获」到手/打出回合、成功回落后状态。

流程（每个形态独立复制 --base 存档 → 独立会话，互不影响；可并行）：
  1. `v2.sh newprofile` + `start` + `press:continue` 进入同一场 `CombatRoom`（Bygone Effigy 测试战）。
  2. 真实打出起始牌积累攻/防计数：战=2×驱逐(DRIVE)；守=2×蓄势(ZHIJI_BRACE)；均=1×驱逐+1×蓄势。
  3. `pulse:400` 模拟长局资源积累（hunger=100、craving=10、stand=20、pulse 归零并校验），
     随后 `evolve`（3.3.77 起 debug evolve 与「童年的终结」一致：按攻防计数写入 RForm）。
  4. `endturn` 进入第一个红神回合（`redraw` 5 张），最多记录 3 个红神回合：
     每回合按形态策略真实 `play:` 出牌（4 能量；每张牌等 `cpldone <CARD>`（OnPlay 末尾 Sync(ctx)）后再读 `state`），
     出现 HARVEST 立即打出；达到 Reap=100 会得到「收获」。
  5. 打出 HARVEST 后按真实流程 `endturn` 等待回落 `reverted to kid`；未出 HARVEST 则记录 3 回合后停止。
  6. `v2.sh evidence` 收集 zhiji_log/game.log/current_run.save，停止并删除容器（除非 --keep）。

用法：
  python3 tools/v3-redforms.py [--base r18e-profile] [--prefix r19]
      [--forms war,guard,balance] [--evidence DIR] [--workers 1] [--keep]
      （GPU 隔离环境同一时间只允许一个 GPU 会话，默认 --workers 1 串行；软件环境可传 2~3 串并行）
  python3 tools/v3-redforms.py --sigil --forms guard,balance --prefix r21
      （--sigil：在真实出起始牌后授予对应形态纹章——战/守/均分别 war_sigil/guard_sigil/
       balance_sigil——并断言每回合攻防计数与回合开始格挡的增量；用于 §16.5 的
       “均衡纹章是否让均形态防御超过守形态 / 计数成长是否需要上限”复评）

证据：<evidence>/<form>/run.log（步骤/命令输出）、summary.txt（汇总表）、zhiji_log.txt、game.log 等。
退出码：任一形态失败/超时非 0（仍会 stop 容器并拷贝已有证据）。
"""
import argparse
import os
import re
import shutil
import subprocess
import sys
import threading
import time
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

ROOT = Path(os.environ.get("ZHIJI_ROOT", "/home/firefly/zhiji-project"))
TESTENV = Path(os.environ.get("ZHIJI_TESTENV", "/home/firefly/zhiji-testenv"))
V2 = ROOT / "tools" / "v2.sh"

# state 日志（3.3.77 起含 block/debt/reap）
STATE_RE = re.compile(
    r"state form=(\w+) goldShroud=(\w+) relic=(\w+) hunger=(\d+) pulse=(\d+) feast=(\d+) "
    r"stand=(\d+) atk=(\d+) def=(\d+) php=(\d+)/(\d+) block=(\d+) energy=(\d+) debt=(\d+) "
    r"reap=(\d+) \| enemy bleed=(\d+) hp=(-?\d+)"
)
INT_KEYS = ["hunger", "pulse", "feast", "stand", "atk", "def", "php", "maxhp", "block",
            "energy", "debt", "reap", "bleed", "enemy_hp"]
STR_KEYS = ["form", "goldShroud", "relic"]

LOCK = threading.Lock()


def p(msg):
    with LOCK:
        print(msg, flush=True)


class Session:
    def __init__(self, form, session, profile, evdir, base, keep, sigil=False, hold_harvest=0, max_turns=0, br_cap=0, enc="", seed=0):
        self.form = form
        self.session = session
        self.profile = profile
        self.evdir = evdir
        self.base = base
        self.keep = keep
        self.sigil = sigil
        # 3.3.107 观察样本：故意延迟 HARVEST（停留红神）与最大红神回合数
        self.hold_harvest = max(0, int(hold_harvest or 0))
        self.max_turns = max(3, int(max_turns or 0), self.hold_harvest + 1)
        self.allow_harvest = True
        # 3.3.111 候选 B（力量上限 A/B）：每场战斗最多打 N 次 BLOOD_RAGE（0=不限制，旧策略）
        self.br_cap = max(0, int(br_cap or 0))
        self.br_plays = 0
        # 3.3.111 A/B：t:enc:<ENCOUNTER>[@seed] 进入固定种子战斗（红神抽牌可复现，减少手牌方差）
        self.enc = (enc or "").strip()
        # 3.3.111 A/B：t:seed:<n> 固定红神抽牌 RNG + 骰点 RNG（测试台；0=不设）
        self.seed = int(seed or 0)
        self.checks = []
        self.turn_end = {}
        self.has_cradle = False
        self.enemy_hp0 = None
        self.harvest_dmg = None
        self.total_loss = None
        self.harvest_turn = None
        self.turn_start_block = {}
        self.harvest_inputs = {}
        self.evdir.mkdir(parents=True, exist_ok=True)
        self.runlog_path = evdir / "run.log"
        self.runlog = open(self.runlog_path, "w", encoding="utf-8")

    # ---- logging -----------------------------------------------------
    def log(self, msg):
        line = f"[{time.strftime('%H:%M:%S')}] {msg}"
        self.runlog.write(line + "\n")
        self.runlog.flush()
        p(f"({self.form}) {msg}")

    def check(self, name, cond, detail=""):
        ok = bool(cond)
        self.checks.append((name, ok, detail))
        self.log(f"CHECK {name} {'PASS' if ok else 'FAIL'} {detail}".rstrip())
        return ok

    def sigil_turn_check(self, turn, st):
        """3.3.79（第 21 轮）：纹章样本的确定性断言。
        - 战纹章只 +2 自助餐，不改攻防计数；守纹章只 +3 格挡；均衡纹章 +1/+1 与 +2 格挡。
        - Bygone Effigy 前两回合是 SLEEP_MOVE/WAKE_MOVE（不攻击），所以 T1/T2 回合开始
          格挡 = 猩红摇篮(+2，若在) + 纹章格挡；T3 敌方可能已攻击，只断言攻防计数。
        """
        sig_block = {"war": 0, "guard": 3, "balance": 2}[self.form]
        cradle = 2 if self.has_cradle else 0
        if turn == 1:
            exp = {"war": (2, 0), "guard": (0, 2), "balance": (2, 2)}[self.form]
            self.check("T1 atk/def", (st["atk"], st["def"]) == exp,
                       f"got {st['atk']}/{st['def']} expect {exp[0]}/{exp[1]}")
            self.check("T1 block", st["block"] == cradle + sig_block,
                       f"got {st['block']} expect cradle({cradle})+sigil({sig_block})")
        else:
            prev = self.turn_end.get(turn - 1)
            if prev is not None:
                inc = 1 if self.form == "balance" else 0
                exp = (prev["atk"] + inc, prev["def"] + inc)
                self.check(f"T{turn} atk/def", (st["atk"], st["def"]) == exp,
                           f"got {st['atk']}/{st['def']} expect prev+{inc} = {exp[0]}/{exp[1]}")
            if turn == 2:
                self.check("T2 block", st["block"] == cradle + sig_block,
                           f"got {st['block']} expect cradle({cradle})+sigil({sig_block})")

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
            self.log("  out: " + out.strip().replace("\n", " | ")[-500:])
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

    def wait_log_from(self, off, pat, timeout=180):
        rxp = re.compile(pat)
        deadline = time.time() + timeout
        while time.time() < deadline:
            lines = self.log_lines()
            for ln in lines[off:]:
                if rxp.search(ln):
                    return ln
            time.sleep(0.25)
        return None

    def lines_from(self, off):
        return self.log_lines()[off:]

    # ---- high-level steps -------------------------------------------
    def get_state(self):
        for attempt in range(3):
            ok, out = self.cmd("state", "state form=", 30)
            m = STATE_RE.search(out)
            if m:
                d = dict(zip(STR_KEYS + INT_KEYS, m.groups()))
                for k in INT_KEYS:
                    d[k] = int(d[k])
                d["line"] = m.group(0)
                return d
            time.sleep(1.0)
        raise RuntimeError("state parse failed")

    def get_hand(self):
        for attempt in range(3):
            ok, out = self.cmd("t:hand", "t:hand", 20)
            # 注意：通用 t: 分发器会先落一行 `t:hand start hp=...`（随后 `t: unknown hand`），
            # 真正的手牌行是 `t:hand CARD(cost) ...`；必须跳过 start 行，否则会误判空手。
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

    def setup_counts(self):
        plan = {
            "war": [("DRIVE", 2)],
            "guard": [("ZHIJI_BRACE", 2)],
            "balance": [("DRIVE", 1), ("ZHIJI_BRACE", 1)],
        }[self.form]
        for card, n in plan:
            for _ in range(n):
                ok, _o = self.cmd(f"give:{card}", f"debug give {card} ok=True", 20)
                if not ok:
                    raise RuntimeError(f"give {card} failed")
                # 3.3.77：吱咿牌 OnPlay 末尾 Sync(ctx) 落 `cpldone <CARD> ...`（由 play: 调试命令
                # 武装 TracePlay 触发），代表整张牌（多段/动画/奖励/抽牌）已结算；等待它再读 state。
                ok, out = self.cmd(f"play:{card}", rf"cpldone {card} |not in hand|debug play {card} -> False", 120)
                if f"cpldone {card} " not in out:
                    raise RuntimeError(f"play setup {card} failed")
                time.sleep(0.6)

    def run(self):
        fail = False
        summary = [f"### form={self.form} session={self.session} profile={self.profile}"]
        try:
            rnp = self.v2(["newprofile", self.base, self.profile], timeout=120)
            self.log(f"newprofile {self.base} -> {self.profile} rc={rnp.returncode}")
            if rnp.returncode != 0:
                raise RuntimeError("newprofile failed: " + ((rnp.stdout or "") + (rnp.stderr or ""))[-500:])
            self.log("start container ...")
            r = self.v2(["start"], timeout=300)
            self.log(f"start rc={r.returncode}")
            if r.returncode != 0:
                raise RuntimeError("start failed: " + ((r.stdout or "") + (r.stderr or ""))[-800:])
            time.sleep(2.0)
            ok, out = self.cmd("press:continue", "room entered: CombatRoom", 420)
            if not ok:
                raise RuntimeError("press:continue -> CombatRoom timeout")
            # 3.3.77：读档进房后先等第一个玩家回合真正开始（energy>=1 且初始手牌已抽），
            # 否则会撞上 energy=0 的 Battle Start 前摇（r19 首跑即因此 play 失败）。
            init = None
            hand0 = []
            deadline = time.time() + 180
            while time.time() < deadline:
                st_try = self.get_state()
                hand_try, _hs = self.get_hand()
                if st_try["energy"] >= 1 and len(hand_try) >= 1:
                    init = st_try
                    hand0 = hand_try
                    break
                time.sleep(1.5)
            if init is None:
                raise RuntimeError("first player turn not ready (energy/hand)")
            self.log("initial: " + init["line"] + " hand=" + ",".join(c for c, _ in hand0))
            self.enemy_hp0 = init["enemy_hp"]
            summary.append("initial: " + init["line"] + " hand=" + ",".join(c for c, _ in hand0))
            summary.append("initial: " + init["line"])
            if init["form"] != "Normal":
                self.log("WARN initial form != Normal: " + init["form"])
            if init["atk"] != 0 or init["def"] != 0:
                self.log("WARN initial atk/def != 0/0: %d/%d" % (init["atk"], init["def"]))

            # 0a) 3.3.115+ Guide：关闭首局提示（t:guide:off），避免 V3 测试期间弹窗干扰。
            #     3.3.114 及更早无该命令，失败/超时忽略（不记录阴性）。
            try:
                ok_g, out_g = self.cmd("t:guide:off", "t:guide on=False", 8)
                if ok_g:
                    summary.append("t:guide:off")
                    self.log("guide off")
                else:
                    self.log("guide off skipped (no t:guide command?)")
            except Exception:
                pass

            # 0) 3.3.111 A/B：可选固定种子战斗（t:enc:<ENCOUNTER>[@seed]），让红神抽牌可复现
            if self.enc:
                enc_id = self.enc.split("@")[0]
                ok, out = self.cmd(f"t:enc:{self.enc}", f"t:enc done {enc_id}", 150)
                if not ok:
                    raise RuntimeError("t:enc failed: " + self.enc)
                time.sleep(2.0)
                deadline = time.time() + 120
                st_e = None
                while time.time() < deadline:
                    st_e = self.get_state()
                    hand_e, _ = self.get_hand()
                    if st_e["energy"] >= 1 and len(hand_e) >= 1:
                        break
                    time.sleep(1.5)
                else:
                    raise RuntimeError("t:enc combat not ready")
                self.enemy_hp0 = st_e["enemy_hp"]
                summary.append("t:enc: " + self.enc + " enemy_hp0=" + str(self.enemy_hp0))

            # 0b) 3.3.111 A/B：固定 RNG 种子（红神抽牌 + 骰点），使基线/候选样本可复现
            if self.seed:
                ok, out = self.cmd(f"t:seed:{self.seed}", f"t:seed red={self.seed}", 20)
                if not ok:
                    raise RuntimeError("t:seed failed")
                summary.append(f"t:seed: {self.seed}")

            # 1) 真实出起始牌积累攻/防计数
            self.setup_counts()
            st = self.get_state()
            self.log(f"counts setup: atk={st['atk']} def={st['def']}")
            summary.append(f"counts: atk={st['atk']} def={st['def']}")
            expect = {"war": (2, 0), "guard": (0, 2), "balance": (1, 1)}[self.form]
            if (st["atk"], st["def"]) != expect:
                self.log(f"WARN counts mismatch expect={expect} got=({st['atk']},{st['def']})")

            # 1b) 3.3.79（第 21 轮）：纹章样本——授予对应形态纹章并记录基础遗物
            #     （猩红摇篮在红神回合开始 +2 格挡，决定 T1/T2 起始格挡的期望值）。
            if self.sigil:
                sig = {"war": "war_sigil", "guard": "guard_sigil", "balance": "balance_sigil"}[self.form]
                ok, out = self.cmd(f"relic:{sig}", f"debug relic relic:{sig}", 20)
                if not ok:
                    raise RuntimeError(f"grant {sig} failed")
                time.sleep(1.0)
                ok, out = self.cmd("relics", "relics: ", 20)
                self.has_cradle = "CRIMSON_CRADLE" in out
                self.log(f"sigil granted: {sig}; base cradle={self.has_cradle}")
                summary.append(f"sigil: {sig} cradle={self.has_cradle}")

            # 2) pulse:400 → hunger=100 / craving=10 / stand=20（余数补齐）
            ok, out = self.cmd("pulse:400", r"debug pulse \+400", 20)
            if not ok:
                raise RuntimeError("pulse:400 failed")
            st = self.get_state()
            rem = (4 - st["pulse"] % 4) % 4
            if rem:
                self.log(f"pulse remainder {st['pulse']} -> add {rem}")
                ok, out = self.cmd(f"pulse:{rem}", r"debug pulse \+", 20)
                if not ok:
                    raise RuntimeError(f"pulse:{rem} failed")
                st = self.get_state()
            self.log(f"after pulse: hunger={st['hunger']} pulse={st['pulse']} stand={st['stand']} "
                     f"craving(powers) ...")
            if st["hunger"] != 100 or st["pulse"] != 0:
                self.log(f"WARN pulse/hunger setup unexpected: hunger={st['hunger']} pulse={st['pulse']}")
            pw0 = self.get_powers()
            self.log("powers after pulse: " + pw0)
            summary.append("after pulse: " + st["line"])

            # 3) evolve（debug 与真实同口径：RForm 由 atk/def 决定）
            ok, out = self.cmd("evolve", "debug evolve form=", 30)
            if not ok:
                raise RuntimeError("evolve failed")
            m = re.search(r"debug evolve (.*)", out)
            evo_line = m.group(1) if m else out.strip()
            self.log("evolve: " + evo_line)
            summary.append("evolve: " + evo_line)
            pw1 = self.get_powers()
            self.log("powers after evolve: " + pw1)
            summary.append("powers after evolve: " + pw1)
            if f"rform={self.form.capitalize()}" not in pw1:
                self.log(f"WARN rform mismatch, expected {self.form.capitalize()}: " + pw1[:300])

            # 4) 进入第一个红神回合（endturn → 敌方 → 回合开始 redraw 5）
            off = self.log_count()
            ok, out = self.cmd("endturn", "debug endturn invoked", 20)
            if not ok:
                raise RuntimeError("endturn (to first red turn) failed")
            hit = self.wait_log_from(off, r"reddraw done:", 220)
            if not hit:
                raise RuntimeError("timeout waiting reddraw done for first red turn")
            self.log("first red turn ready: " + hit)
            t0 = time.time()

            harvest_played = False
            harvest_turn = None
            any_revert = False
            for turn in range(1, self.max_turns + 1):
                self.allow_harvest = turn > self.hold_harvest
                st = self.get_state()
                self.turn_start_block[turn] = st["block"]
                if self.sigil:
                    self.sigil_turn_check(turn, st)
                hand, hand_s = self.get_hand()
                pw = self.get_powers()
                self.log(f"T{turn} start: {st['line']}")
                self.log(f"T{turn} hand: {hand_s}")
                self.log(f"T{turn} powers: {pw}")
                summary.append(f"T{turn} start: {st['line']}")
                summary.append(f"T{turn} hand: {hand_s}")
                summary.append(f"T{turn} powers: {pw}")
                played = {}
                plays = []
                for step in range(10):
                    hand, hand_s = self.get_hand()
                    st = self.get_state()
                    pick = self.choose(hand, st, played)
                    if pick is None:
                        break
                    cost = dict(hand).get(pick, 0)
                    if pick != "HARVEST" and st["energy"] < cost:
                        break
                    off = self.log_count()
                    ok, out = self.cmd(f"play:{pick}", rf"cpldone {pick} |not in hand|debug play {pick} -> False", 150)
                    ok = (f"cpldone {pick} " in out)
                    lines = self.lines_from(off)
                    after = self.get_state()
                    dmg = st["enemy_hp"] - after["enemy_hp"]
                    played[pick] = played.get(pick, 0) + 1
                    if pick == "BLOOD_RAGE":
                        self.br_plays += 1
                    rec = (f"T{turn} play {pick} cost={cost} dmg={dmg} enemy={after['enemy_hp']} "
                           f"energy={after['energy']} block={after['block']} php={after['php']}/{after['maxhp']} "
                           f"reap={after['reap']} debt={after['debt']} feast={after['feast']} ok={ok}")
                    plays.append(rec)
                    self.log(rec)
                    if not ok:
                        self.log("  play failed; effect lines: " + " | ".join(lines[-8:]))
                        break
                    if pick == "HARVEST":
                        harvest_played = True
                        harvest_turn = turn
                        self.harvest_dmg = dmg
                        self.log("  harvest lines: " + " | ".join(ln for ln in lines if "harvest" in ln or "revert" in ln or "harvest" in ln)[:1200])
                        break
                # 回合末补一次 HARVEST（若刚由最后一手攒满、添加是异步的）
                if not harvest_played and self.allow_harvest:
                    time.sleep(1.2)
                    hand, hand_s = self.get_hand()
                    st2 = self.get_state()
                    if any(c == "HARVEST" for c, _ in hand):
                        off = self.log_count()
                        ok, out = self.cmd("play:HARVEST", r"cpldone HARVEST |not in hand|debug play HARVEST -> False", 150)
                        ok = ("cpldone HARVEST " in out)
                        lines = self.lines_from(off)
                        after = self.get_state()
                        dmg = st2["enemy_hp"] - after["enemy_hp"]
                        rec = (f"T{turn} play HARVEST(late) cost=0 dmg={dmg} enemy={after['enemy_hp']} "
                               f"energy={after['energy']} block={after['block']} php={after['php']}/{after['maxhp']} "
                               f"reap={after['reap']} debt={after['debt']} feast={after['feast']} ok={ok}")
                        plays.append(rec)
                        self.log(rec)
                        if ok:
                            harvest_played = True
                            harvest_turn = turn
                            self.harvest_dmg = dmg
                            self.log("  harvest lines: " + " | ".join(ln for ln in lines if "harvest" in ln or "revert" in ln)[:1200])
                st_end = self.get_state()
                self.turn_end[turn] = st_end
                hand_end, hand_end_s = self.get_hand()
                self.log(f"T{turn} end: {st_end['line']}")
                self.log(f"T{turn} leftover: {hand_end_s}")
                summary.append(f"T{turn} end: {st_end['line']}")
                summary.append(f"T{turn} leftover: {hand_end_s}")
                summary.extend("  " + r for r in plays)
                if harvest_played:
                    break
                if turn < self.max_turns:
                    off = self.log_count()
                    ok, out = self.cmd("endturn", "debug endturn invoked", 20)
                    if not ok:
                        raise RuntimeError(f"endturn after T{turn} failed")
                    hit = self.wait_log_from(off, r"reddraw done:", 220)
                    if not hit:
                        raise RuntimeError(f"timeout waiting redraw after T{turn}")
                    self.log(f"T{turn+1} redraw: " + hit)
                else:
                    self.log(f"{self.max_turns} turns done without HARVEST")

            if harvest_played:
                off = self.log_count()
                ok, out = self.cmd("endturn", "debug endturn invoked", 20)
                if not ok:
                    raise RuntimeError("endturn after HARVEST failed")
                hit = self.wait_log_from(off, r"reverted to kid", 220)
                lines = self.lines_from(off)
                rev = [ln for ln in lines if ("revert" in ln or "harvest" in ln or "redraw" in ln or "feast debt" in ln)]
                self.log("revert lines: " + " | ".join(rev)[-1500:])
                summary.append(f"harvest_played turn={harvest_turn}")
                summary.extend("  " + ln for ln in rev[-12:])
                if not hit:
                    self.log("WARN timeout waiting reverted to kid")
                else:
                    any_revert = True
                    st_after = self.get_state()
                    if self.enemy_hp0 is not None:
                        self.total_loss = self.enemy_hp0 - st_after["enemy_hp"]
                    self.log("after revert: " + st_after["line"])
                    summary.append("after revert: " + st_after["line"])
                    summary.append(f"totals: harvest_dmg={self.harvest_dmg} total_loss={self.total_loss}")
            else:
                summary.append(f"harvest_played=False ({self.max_turns} turns elapsed, reap={self.get_state()['reap']})")
            # 3.3.99（A-P1 #8）：均形态收获公式自证（每段含攻防计数之和、4 轮）
            if self.form == "balance":
                self.harvest_formula_check()
            self.harvest_turn = harvest_turn
            self.harvest_inputs_check()
            if self.sigil:
                key = {"war": "war sigil +2 feast", "guard": "guard sigil +3 block",
                       "balance": "balance sigil: atk="}[self.form]
                n = sum(1 for ln in self.log_lines() if key in ln)
                self.check("sigil log", n >= 1, f"count={n} key={key!r}")
            if self.checks:
                if any(not ok for _, ok, _ in self.checks):
                    fail = True
                summary.append("checks: " + " ".join(
                    f"{name}={'PASS' if ok else 'FAIL'}" for name, ok, _ in self.checks))
            self.log(f"done form={self.form} harvest_played={harvest_played} harvest_turn={harvest_turn} revert={any_revert}")
            summary.append(f"result: harvest_played={harvest_played} harvest_turn={harvest_turn} revert={any_revert}")
        except Exception as e:
            fail = True
            self.log(f"ERROR: {e}")
            summary.append(f"ERROR: {e}")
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

    def choose(self, hand, st, played):
        names = [c for c, _ in hand]
        cost = dict(hand)
        energy = st["energy"]

        def has(c):
            return c in names and cost[c] <= energy

        if "HARVEST" in names and self.allow_harvest:
            return "HARVEST"
        if self.form == "war":
            can_br = has("BLOOD_RAGE") and (self.br_cap <= 0 or self.br_plays < self.br_cap)
            if can_br and played.get("BLOOD_RAGE", 0) < 1:
                return "BLOOD_RAGE"
            for c in ("FLESH_REND", "GLUTTONY"):
                if has(c):
                    return c
            if can_br:
                return "BLOOD_RAGE"
            return None
        if self.form == "guard":
            if has("THE_MISSING") and played.get("THE_MISSING", 0) < 1 and energy >= 2:
                return "THE_MISSING"
            if has("FLESH_WALL") and played.get("FLESH_WALL", 0) < 1:
                return "FLESH_WALL"
            if has("BLOOD_LANCE"):
                return "BLOOD_LANCE"
            if has("THE_MISSING"):
                return "THE_MISSING"
            if has("FLESH_WALL"):
                return "FLESH_WALL"
            return None
        # balance
        if has("POISE") and played.get("POISE", 0) < 1:
            return "POISE"
        for c in ("BALANCE_BLADE", "GLUTTONY", "THE_MISSING", "POISE"):
            if has(c):
                return c
        return None

    def harvest_formula_check(self):
        """均形态收获：per = max(1, perBase + perBonus + perHp + grow)，grow=atk+def，rounds=4。"""
        rxp = re.compile(
            r"harvest balance per=(\d+) base=(\d+) perBase=(\d+) perBonus=(\d+) perHp=(\d+) "
            r"grow=(\d+) atk=(\d+) def=(\d+) rounds=(\d+)")
        for ln in reversed(self.log_lines()):
            m = rxp.search(ln)
            if not m:
                continue
            per, base, pbase, pbonus, php, grow, atk, dfn, rounds = (int(x) for x in m.groups())
            exp = max(1, pbase + pbonus + php + grow)
            self.check("balance_harvest_formula", per == exp and grow == atk + dfn,
                       f"per={per} expect={exp} grow={grow} atk+def={atk + dfn} (base={base})")
            self.check("balance_harvest_grow", grow > 0, f"grow={grow}")
            self.check("balance_harvest_rounds", rounds == 4, f"rounds={rounds}")
            return
        self.check("balance_harvest_formula", False, "no 'harvest balance per=' log found")

    def harvest_inputs_check(self):
        """3.3.107：抽出本次 Harvest 的原始输入（骰点倍率/feast bonus/已付生命/均形态 per），
        供同一口径（同一 m/bonus/hpCost/grow）下比较战与均的公式总伤；不改任何游戏行为。"""
        lines = self.log_lines()
        ins = {}
        for ln in reversed(lines):
            m = re.search(r"骰点 (\d+)\((\d+)\+(\d+)\) .* x([0-9.]+)", ln)
            if m:
                ins["m"] = float(m.group(4))
                ins["roll"] = int(m.group(1))
                break
        for ln in reversed(lines):
            m = re.search(r"feast bonus=(\d+) \(spend=(\d+) per=(\d+) craving=(\d+)\)", ln)
            if m:
                ins["bonus"] = int(m.group(1))
                ins["spend"] = int(m.group(2))
                break
        for ln in reversed(lines):
            m = re.search(r"harvest hp cost=(\d+)", ln)
            if m:
                ins["hpCost"] = int(m.group(1))
                break
        if self.form == "balance":
            rxp = re.compile(
                r"harvest balance per=(\d+) base=(\d+) perBase=(\d+) perBonus=(\d+) perHp=(\d+) "
                r"grow=(\d+) atk=(\d+) def=(\d+) rounds=(\d+)")
            for ln in reversed(lines):
                m = rxp.search(ln)
                if m:
                    keys = ["per", "base", "perBase", "perBonus", "perHp", "grow", "atk", "def", "rounds"]
                    for k, v in zip(keys, m.groups()):
                        ins[k] = int(v)
                    break
        elif self.form == "war":
            for ln in reversed(lines):
                m = re.search(r"harvest form=War dmg=(\d+)", ln)
                if m:
                    ins["war_dmg"] = int(m.group(1))
                    break
        self.harvest_inputs = ins
        if ins:
            self.log("harvest inputs: " + " ".join(f"{k}={v}" for k, v in ins.items()))


def main():
    ap = argparse.ArgumentParser(description="V3 红神三形态脚本化样本（O-31；--sigil 为纹章样本）")
    ap.add_argument("--base", default="r18e-profile", help="exact testenv/saves profile to copy")
    ap.add_argument("--prefix", default="r19", help="session/profile 前缀（默认 r19）")
    ap.add_argument("--forms", default="war,guard,balance", help="逗号分隔：war,guard,balance")
    ap.add_argument("--sigil", action="store_true",
                    help="授予对应形态纹章（战/守/均）并断言每回合攻防计数/格挡增量（第 21 轮）")
    ap.add_argument("--hold-harvest", type=int, default=0,
                    help="前 N 个红神回合故意不排出 HARVEST（O-31 停留红神/长局观察样本；默认 0 即旧行为）")
    ap.add_argument("--max-turns", type=int, default=0,
                    help="最多红神回合数（默认 3；hold-harvest=N 时至少 N+1）")
    ap.add_argument("--br-cap", type=int, default=0,
                    help="3.3.111 候选 B：每场战斗最多打 N 次 BLOOD_RAGE（0=不限制；仅战形态策略用）")
    ap.add_argument("--enc", default="",
                    help="3.3.111 A/B：t:enc:<ENCOUNTER>[@seed] 进入固定种子战斗（如 BYGONE_EFFIGY_ELITE@12345）")
    ap.add_argument("--seed", type=int, default=0,
                    help="3.3.111 A/B：t:seed:<n> 固定红神抽牌 RNG + 骰点 RNG（0=不设；需构建含 t:seed）")
    ap.add_argument("--evidence", default="", help="证据目录（默认 testenv/evidence/redforms-<时间>）")
    ap.add_argument("--keep", action="store_true", help="结束后保留容器（调试用）")
    ap.add_argument("--workers", type=int, default=1,
                    help="并行会话数（默认 1；GPU 隔离环境同一时间只允许 1 个 GPU 会话，禁止 >1）")
    args = ap.parse_args()
    forms = [f.strip().lower() for f in args.forms.split(",") if f.strip()]
    for f in forms:
        if f not in ("war", "guard", "balance"):
            ap.error("form must be war|guard|balance: " + f)
    stamp = time.strftime("%Y%m%d-%H%M%S")
    evroot = Path(args.evidence) if args.evidence else TESTENV / "evidence" / f"redforms-{stamp}"
    evroot.mkdir(parents=True, exist_ok=True)
    workers = max(1, min(args.workers, len(forms)))
    p(f"v3-redforms: base={args.base} prefix={args.prefix} forms={forms} workers={workers} "
      f"hold_harvest={args.hold_harvest} max_turns={args.max_turns} br_cap={args.br_cap} enc={args.enc} seed={args.seed} evidence={evroot}")

    sessions = []
    for f in forms:
        sess = Session(f, f"{args.prefix}{f[0]}", f"{args.prefix}{f[0]}-profile",
                       evroot / f, args.base, args.keep, args.sigil,
                       args.hold_harvest, args.max_turns, args.br_cap, args.enc, args.seed)
        (evroot / f).mkdir(parents=True, exist_ok=True)
        sessions.append(sess)

    with ThreadPoolExecutor(max_workers=workers) as ex:
        results = list(ex.map(lambda s: s.run(), sessions))

    # 汇总写到 evidence 根目录
    agg = []
    for s in sessions:
        sp = s.evdir / "summary.txt"
        if sp.exists():
            agg.append(sp.read_text(encoding="utf-8"))
    # 3.3.99（A-P1 #8）：总伤汇总（战/均差距）；单目标 Bygone 测试战，仅作相对量级参考。
    totals = {s.form: (s.harvest_dmg, s.total_loss) for s in sessions if s.total_loss is not None}
    if totals:
        line = "totals: " + " | ".join(
            f"{k}: harvest_dmg={v[0]} total_loss={v[1]}" for k, v in totals.items())
        if "war" in totals and "balance" in totals and totals["war"][1]:
            gap = (totals["war"][1] - totals["balance"][1]) * 100.0 / totals["war"][1]
            line += f" | war_vs_balance_gap={gap:.1f}%"
        agg.append(line)
        p(line)
    # 3.3.107（均 Harvest 复评）：用本次均形态样本的真实输入（m/bonus/hpCost/grow）同口径复算
    # 战 vs 均的纯公式总伤（不含 ScaleDamage/力量/慢速），并记录 Harvest 回合/起手格挡等 O-31 指标。
    bals = [s for s in sessions if s.form == "balance" and s.harvest_inputs]
    if bals:
        bi = bals[0].harvest_inputs
        if all(k in bi for k in ("m", "bonus", "hpCost", "grow")):
            m = bi["m"]; bonus = bi["bonus"]; hp_cost = bi["hpCost"]; grow = bi["grow"]
            war_same = 5 * (int(12 * m) + bonus + hp_cost // 3)
            bal_same = 4 * max(1, int(8 * m) + bonus // 2 + hp_cost // 4 + grow)
            gap_same = (war_same - bal_same) * 100.0 / war_same if war_same else 0.0
            line = (f"same_caliber(balance inputs): m={m:.2f} bonus={bonus} hpCost={hp_cost} grow={grow} "
                    f"war5={war_same} balance4={bal_same} gap={gap_same:.1f}%")
            agg.append(line)
            p(line)
    metrics = []
    for s in sessions:
        if s.harvest_turn is None:
            continue
        metrics.append(f"{s.form}: harvest_turn={s.harvest_turn} start_block={s.turn_start_block.get(s.harvest_turn)} "
                       f"total_loss={s.total_loss} harvest_dmg={s.harvest_dmg}")
    if metrics:
        line = "metrics: " + " | ".join(metrics)
        agg.append(line)
        p(line)
    (evroot / "summary.txt").write_text("\n".join(agg), encoding="utf-8")
    ok = all(results)
    p("v3-redforms: " + ("PASS" if ok else "FAIL") + " -> " + str(evroot / "summary.txt"))
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
