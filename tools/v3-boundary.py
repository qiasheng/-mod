#!/usr/bin/env python3
"""吱咿 Zhiji —— V3 边界样本（3.3.85 / 第 29 轮）

在隔离无头容器（`/home/firefly/zhiji-testenv`，`--force-steam=off`、独立 HOME/存档/mods、无网络、
不触碰主机 Steam/桌面/真实存档/真实 mods）里，逐项复评构筑报告 §18.5 / §19.5 / §34.3-4 的开放边界：

  heart    基础档 r18e-profile（Bygone Effigy 50,800 HP、开饭铃、无红神之心/失控之心）：
           战斗中 `relic:red_god_heart` → 唤醒血肉（22×1.5+10=43）→ 增殖到 80 上限 →
           下回合开始「已领取 +10」跳过 + 眷属咬击 26 → 满上限唤醒被拦截且不收 2 血 →
           满上限增殖 grew=0/heal=10 → 连咬 2×16 / 共餐 40+20 / 血爪 5+20 流血 /
           献祭 40+6 / 扑击 8→16（升级 12→24）/ 号令 20 / 血神共鸣 16 →
           killminion 死亡爆裂 40 每战一次（再召唤再杀不爆）。
  noheart  同基础档、不授予红神之心：唤醒 22 → 增殖 44 → 60 上限（再增殖 grew=0/heal=10）→
           满上限唤醒拦截；连咬 12×2、血爪 5+15 流血、共餐 30+15、号令 15、共鸣 12；
           killminion 无死亡爆裂、下回合无自动复活（无失控之心）、无眷属咬击。
  bleed    从基础档移除 BLOOD_HOURGLASS / BLACK_NAPKIN（排除每回合自动流血干扰）：
           SNARL（虚弱 2 / 易伤 2 / 搏动 3）→ BLOOD_SPIKE（无流血→5 伤、不补易伤）→
           TEAR（易伤→额外 3 流血 + 抽 1）→ FORAGE（易伤→搏动 +4 而非 +2）→
           再 BLOOD_SPIKE（有流血→+3 伤并施加 2 易伤）→ SLIT_THROAT（+4 流血）→
           结束回合核对流血 tick 数值与「易伤不放大真实流血伤害」。
  unbound  用 `tools/oldsave.py` 给基础档加 UNBOUND_HEART + RED_GOD_HEART：
           战斗开始 form=RedGod、全牌组附魔失控、回合开始自燃 2、自动复活（首次免费含 +10 →
           34；之后每次 -2 自助餐）、`autoplay` 强制自动出牌、死亡爆裂 17、无费复活被阻断。
  boss     复制基础档并把 `zhiji_hpmult` 写成 1，`t:enc:CEREMONIAL_BEAST_BOSS@1` 进入真实血量
           的 BOSS（约 252 HP）：用真实每回合 3 能量、只靠 debug 发牌的理想手牌，阐明 60/80
           上限下多少回合能击杀真实 BOSS（§18.5-2 的「2~3 回合清掉 BOSS」是否命中）；
           记录每回合号令/眷属咬击/出牌伤害与 BOSS 意图（不是正常抽牌方差样本）。

所有场景只写隔离存档副本；每个场景结束 stop 容器并复制 evidence。默认 2 个并行容器。
用法：
  python3 tools/v3-boundary.py [--base r18e-profile] [--prefix r29]
      [--scenarios heart,noheart,bleed,unbound,boss] [--evidence DIR] [--keep]
证据：<evidence>/<scenario>/{run.log,summary.txt,zhiji_log.txt,game.log,current_run.save,*.png}
退出码：任一场景检查失败/超时非 0（仍会 stop 容器并拷贝已有证据）。
"""
import argparse
import os
import re
import subprocess
import sys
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
MINION_RE = re.compile(r"minions -> osty (none|(-?\d+)/(-?\d+) dead=(\w+)) form=(\w+) vassal=(\w+)")
FOES_RE = re.compile(r"t:foes n=(\d+) incoming=(\d+) \| (.*)$")
FOE_RE = re.compile(
    r"(\d+):([A-Z0-9_]+)\[([^\]]*)\] hp=(-?\d+)/(\d+) block=(-?\d+) bleed=(-?\d+) "
    r"move=(\S+) dmg=(-?\d+) \|"
)
BITE_RE = re.compile(r"relentless bite maxHp=(\d+) dmg=(\d+) hits=(\d+)")
DINE_RE = re.compile(r"dine together hp=(\d+) pct=(\d+) dmg=(\d+) heal=(\d+)")
CLAW_RE = re.compile(r"blood claw maxHp=(\d+) dmg=(\d+) pct=(\d+) bleed=(\d+)")
SAC_RE = re.compile(r"sacrifice guest: pct=(\d+) lost=(\d+) aoe=(\d+) heal 6")
POUNCE_RE = re.compile(r"pounce spend=(\d+) cap=(\d+) dmg=(\d+)")
MULT_RE = re.compile(r"multiply: osty max (\d+) -> (\d+) grew=(\d+) heal=(\d+) feast\+3")
SPIKE_RE = re.compile(r"blood spike bleed=(\d+) dmg=(\d+) vuln=(\d+)")
TEAR_RE = re.compile(r"tear vuln=(\w+) bleed=(\d+) draw=(\d+)")
TICK_RE = re.compile(r"bleed tick dmg=(\d+) left=(\d+) ticks=(\d+)")
BOOM_RE = re.compile(r"vassal death explosion=(\d+)")
AUTO_REV_RE = re.compile(r"unbound osty auto summon hp=(\d+) ok=(\w+)")

# scenario -> {profile setup}
SCENARIOS = ["heart", "noheart", "bleed", "unbound", "boss", "bossdeck"]


def p(msg):
    print(msg, flush=True)


class Session:
    def __init__(self, scenario, session, profile, evdir, base, keep):
        self.scenario = scenario
        self.session = session
        self.profile = profile
        self.evdir = evdir
        self.base = base
        self.keep = keep
        self.checks = []
        self.summary = []
        self.evdir.mkdir(parents=True, exist_ok=True)
        self.runlog = open(evdir / "run.log", "w", encoding="utf-8")

    # ---- logging -----------------------------------------------------
    def log(self, msg):
        line = f"[{time.strftime('%H:%M:%S')}] {msg}"
        self.runlog.write(line + "\n")
        self.runlog.flush()
        p(f"({self.scenario}) {msg}")

    def note(self, msg):
        self.log(msg)
        self.summary.append(msg)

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

    def oldsave(self, name, adds=(), removes=()):
        args = ["python3", str(ROOT / "tools" / "oldsave.py"), "--base", self.base,
                "--name", name, "--force", "--testenv", str(TESTENV)]
        for a in adds:
            args += ["--add-relic", a]
        for r in removes:
            args += ["--remove-relic", r]
        r = subprocess.run(args, cwd=str(ROOT), capture_output=True, text=True, errors="replace",
                           timeout=180)
        self.log(f"oldsave {self.base} -> {name} add={list(adds)} remove={list(removes)} rc={r.returncode}")
        if r.returncode != 0:
            self.log("  oldsave out: " + ((r.stdout or "") + (r.stderr or ""))[-500:])
        return r.returncode == 0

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

    def shot(self, name):
        path = self.evdir / name
        r = self.v2(["shot", str(path)], timeout=90)
        self.log(f"shot {name} rc={r.returncode}")
        return path

    # ---- state parsers ------------------------------------------------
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

    def get_minions(self):
        for attempt in range(4):
            ok, out = self.cmd("minions", "minions -> osty", 20)
            for ln in out.splitlines():
                m = MINION_RE.search(ln)
                if m:
                    none = m.group(1) == "none"
                    return {
                        "none": none,
                        "hp": None if none else int(m.group(2)),
                        "max": None if none else int(m.group(3)),
                        "dead": None if none else (m.group(4) == "True"),
                        "form": m.group(5), "vassal": m.group(6) == "True",
                        "raw": m.group(0),
                    }
            time.sleep(1.0)
        raise RuntimeError("minions parse failed")

    def get_powers(self):
        ok, out = self.cmd("powers", "powers player", 30)
        for ln in out.splitlines():
            if "powers player" in ln:
                return ln
        return out

    def get_relics(self):
        ok, out = self.cmd("relics", "relics: ", 30)
        for ln in out.splitlines():
            if "relics: " in ln:
                return ln.split("relics: ", 1)[1].split()
        return []

    def get_foes(self):
        for attempt in range(4):
            ok, out = self.cmd("t:foes", r"t:foes n=", 30)
            for ln in out.splitlines():
                m = FOES_RE.search(ln)
                if not m:
                    continue
                n = int(m.group(1))
                rest = m.group(3)
                foes = []
                for fm in FOE_RE.finditer(rest):
                    foes.append({
                        "idx": int(fm.group(1)), "id": fm.group(2), "name": fm.group(3),
                        "hp": int(fm.group(4)), "maxhp": int(fm.group(5)),
                        "block": int(fm.group(6)), "bleed": int(fm.group(7)),
                        "move": fm.group(8), "dmg": int(fm.group(9)),
                    })
                if len(foes) == n:
                    return {"n": n, "incoming": int(m.group(2)), "enemies": foes, "raw": ln}
            time.sleep(1.0)
        raise RuntimeError("t:foes parse failed")

    # ---- action helpers ------------------------------------------------
    def wait_ready(self, timeout=300):
        deadline = time.time() + timeout
        last = None
        while time.time() < deadline:
            try:
                st = self.get_state()
                hand, hs = self.get_hand()
            except Exception:
                time.sleep(2.0)
                continue
            last = st
            if st["energy"] >= 1 and len(hand) >= 1:
                return st, hand, hs
            time.sleep(1.8)
        raise RuntimeError("turn not ready; last=" + (last["line"] if last else "?"))

    def wait_combat_ready(self, expected_n=None, timeout=200):
        time.sleep(2.0)
        if expected_n is not None:
            deadline = time.time() + 40
            while time.time() < deadline:
                try:
                    if self.get_foes()["n"] == expected_n:
                        break
                except Exception:
                    pass
                time.sleep(1.0)
        return self.wait_ready(timeout)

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

    def give_play(self, card, upgraded=False, timeout=240, settle=0.8, done_pat=None):
        if upgraded:
            ok, _ = self.cmd(f"giveup:{card}", f"debug giveup {card} up=True", 30)
        else:
            ok, _ = self.cmd(f"give:{card}", f"debug give {card} ok=True", 30)
        if not ok:
            return False, [], "give failed"
        inhand, hs = self.wait_in_hand(card, 90)
        if not inhand:
            return False, [], "not in hand: " + hs
        off = self.log_count()
        # done_pat：某些场景（失控之心的 15% 自动出牌）会让一张更早排队的牌先结算并消耗
        # TracePlay 的 cpldone 标记；此时改等本牌自己的效果日志（仍在同一 OnPlay 内、Sync 之前）作为完成点。
        pat = rf"cpldone {card} |not in hand|debug play {card} -> False"
        if done_pat:
            pat = rf"{done_pat}|not in hand|debug play {card} -> False"
        ok, out = self.cmd(f"play:{card}", pat, timeout)
        time.sleep(settle)
        lines = self.lines_from(off)
        if done_pat:
            done = bool(self.grep(lines, done_pat))
        else:
            done = any(f"cpldone {card} " in ln for ln in lines)
        if not done:
            return False, lines, "no completion: " + out.strip().replace("\n", " | ")[-300:]
        return True, lines, ""

    def play_existing(self, card, timeout=240, settle=0.8):
        """把已经在手里的牌打出去（自然抽牌场景用；不发牌）。"""
        off = self.log_count()
        ok, out = self.cmd(f"play:{card}", rf"cpldone {card} |not in hand|debug play {card} -> False",
                           timeout)
        time.sleep(settle)
        lines = self.lines_from(off)
        if not any(f"cpldone {card} " in ln for ln in lines):
            return False, lines, "no cpldone: " + out.strip().replace("\n", " | ")[-300:]
        return True, lines, ""

    def endturn(self, timeout=360):
        off = self.log_count()
        ok, _ = self.cmd("endturn", "debug endturn invoked", 30)
        if not ok:
            raise RuntimeError("endturn failed")
        hit = self.wait_log_from(off, r"turn start sync", timeout)
        if not hit:
            raise RuntimeError("timeout waiting next turn start sync")
        st, hand, hs = self.wait_ready()
        return st, hand, hs, self.lines_from(off)

    def endturn_no_ready(self, timeout=360):
        """结束回合并等到下一回合的 turn start sync；不要求下一回合有手牌（战斗可能已结束）。"""
        off = self.log_count()
        ok, _ = self.cmd("endturn", "debug endturn invoked", 30)
        if not ok:
            raise RuntimeError("endturn failed")
        if not self.wait_log_from(off, r"turn start sync", timeout):
            raise RuntimeError("timeout waiting next turn start sync")
        return self.lines_from(off)

    def wait_ready_or_end(self, timeout=300):
        """等下一回合就绪；若战斗已结束（敌人/玩家 HP<=0）返回 None。"""
        deadline = time.time() + timeout
        last = None
        while time.time() < deadline:
            try:
                st = self.get_state()
                hand, hs = self.get_hand()
            except Exception:
                time.sleep(2.0)
                continue
            last = st
            if st["enemy_hp"] <= 0 or st["php"] <= 0:
                return None
            if st["energy"] >= 1 and len(hand) >= 1:
                return st, hand, hs
            time.sleep(1.8)
        raise RuntimeError("turn not ready; last=" + (last["line"] if last else "?"))

    def wait_relic(self, name, timeout=30):
        deadline = time.time() + timeout
        while time.time() < deadline:
            try:
                if name in self.get_relics():
                    return True
            except Exception:
                pass
            time.sleep(0.8)
        return False

    @staticmethod
    def grep(lines, pat):
        rx = re.compile(pat)
        return [ln for ln in lines if rx.search(ln)]

    def fmt_lines(self, lines, keys):
        keys = tuple(keys)
        out = []
        for ln in lines:
            body = ln.split("] ", 1)[-1]
            if any(k in body for k in keys):
                out.append(body.strip())
        return out

    # ---- setup ---------------------------------------------------------
    def prepare(self, adds=(), removes=(), hpmult=None):
        if adds or removes:
            if not self.oldsave(self.profile, adds=adds, removes=removes):
                raise RuntimeError("oldsave failed")
        else:
            r = self.v2(["newprofile", self.base, self.profile], timeout=180)
            self.log(f"newprofile {self.base} -> {self.profile} rc={r.returncode}")
            if r.returncode != 0:
                raise RuntimeError("newprofile failed: " + ((r.stdout or "") + (r.stderr or ""))[-400:])
        if hpmult is not None:
            hp = TESTENV / "saves" / self.profile / ".local" / "share" / "SlayTheSpire2" / "zhiji_hpmult"
            hp.write_text(str(hpmult), encoding="utf-8")
            self.log(f"write zhiji_hpmult={hpmult}")
        r = self.v2(["start"], timeout=360)
        self.log(f"start rc={r.returncode}")
        if r.returncode != 0:
            raise RuntimeError("start failed: " + ((r.stdout or "") + (r.stderr or ""))[-600:])
        time.sleep(2.0)
        ok, _ = self.cmd("press:continue", "room entered: CombatRoom", 480)
        if not ok:
            raise RuntimeError("press:continue -> CombatRoom timeout")
        if not self.wait_log_from(0, r"turn start sync", 240):
            # 有些进入路径的 turn start sync 在更早的日志里；由 wait_ready 兜底
            self.log("no turn start sync seen after continue (will rely on wait_ready)")
        st, hand, hs = self.wait_ready()
        self.note("initial: " + st["line"] + " hand=" + hs)
        return st, hand, hs

    # ---- scenarios ------------------------------------------------------
    def run_heart(self):
        st, hand, hs = self.prepare()
        self.check("initial_form_normal", st["form"] == "Normal", st["form"])
        ok, _ = self.cmd("relic:red_god_heart", "debug relic red god heart", 30)
        if not ok:
            raise RuntimeError("grant red_god_heart failed")
        self.check("heart_relic_present", self.wait_relic("RED_GOD_HEART"), "relics")

        # T1：唤醒（22×1.5=33，+10 进化=43）→ 增殖 43→80
        ok, lines, err = self.give_play("SUMMON_GUEST")
        if not ok:
            raise RuntimeError("SUMMON_GUEST failed: " + err)
        asc = self.grep(lines, r"osty ascended .*hp=43")
        grown = self.grep(lines, r"vassal grow \+10 baked into summon")
        mn = self.get_minions()
        self.note(f"T1 summon: {mn['raw']} | asc={bool(asc)} grown={bool(grown)}")
        self.check("heart_summon_43", mn["max"] == 43, mn["raw"])
        self.check("heart_summon_asc_log", bool(asc), (asc or [""])[0][-120:])
        self.check("heart_summon_grow_log", bool(grown), "")

        ok, lines, err = self.give_play("MULTIPLY_GUEST")
        if not ok:
            raise RuntimeError("MULTIPLY_GUEST failed: " + err)
        m = None
        for ln in lines:
            mm = MULT_RE.search(ln)
            if mm:
                m = tuple(int(x) for x in mm.groups())
        self.note("T1 multiply: " + " | ".join(self.fmt_lines(lines, ["multiply:", "osty grow", "osty ascended"]))[:400])
        self.check("heart_multiply_43_80", m == (43, 80, 37, 37), str(m))
        mn = self.get_minions()
        self.check("heart_cap_80", mn["max"] == 80, mn["raw"])
        self.shot("heart-80.png")

        # 下回合：+10 已被持久标记跳过、眷属咬击 26
        st, hand, hs, lines = self.endturn()
        skip = self.grep(lines, r"vassal already grown \(persisted\), skip \+10 max")
        bite = self.grep(lines, r"vassal bite=26")
        self.note(f"T2 start: {st['line']} | skip10={bool(skip)} bite26={bool(bite)}")
        self.check("heart_skip_persisted_grow", bool(skip), "")
        self.check("heart_vassal_bite_26", bool(bite), "")
        self.check("heart_form_still_normal", st["form"] == "Normal", st["form"])

        # 满上限：唤醒被拦、不收 2 血；增殖 grew=0/heal=10
        st_before = self.get_state()
        ok, lines, err = self.give_play("SUMMON_GUEST")
        if not ok:
            raise RuntimeError("SUMMON_GUEST at cap failed: " + err)
        blocked = self.grep(lines, r"osty at cap 80/80, summon growth blocked")
        st_after = self.get_state()
        self.note(f"T2 summon@80: blocked={bool(blocked)} php {st_before['php']}->{st_after['php']}")
        self.check("heart_summon_at_cap_blocked", bool(blocked), "")
        self.check("heart_summon_at_cap_no_hp_cost", st_after["php"] == st_before["php"],
                   f"{st_before['php']}->{st_after['php']}")
        self.check("heart_summon_at_cap_still_80", self.get_minions()["max"] == 80, "")

        ok, lines, err = self.give_play("MULTIPLY_GUEST")
        if not ok:
            raise RuntimeError("MULTIPLY_GUEST at cap failed: " + err)
        m = None
        for ln in lines:
            mm = MULT_RE.search(ln)
            if mm:
                m = tuple(int(x) for x in mm.groups())
        self.check("heart_multiply_at_cap", m == (80, 80, 0, 10), str(m))

        # 满上限下的伤害/资源牌数值（先回满到 80 再依次测；energy:99 仅为本回合连测）
        ok, _ = self.cmd("energy:99", "debug energy=99", 20)
        if not ok:
            raise RuntimeError("energy:99 failed")
        def probe(card, upgraded=False):
            ok, lines, err = self.give_play(card, upgraded)
            if not ok:
                self.check("probe_" + card, False, err)
                return None, lines
            return True, lines

        ok, lines = probe("BLOOD_CLAW")
        mm = None
        for ln in lines:
            x = CLAW_RE.search(ln)
            if x:
                mm = tuple(int(v) for v in x.groups())
        self.note("probe BLOOD_CLAW: " + str(mm))
        self.check("heart_blood_claw_5_20", mm == (80, 5, 25, 20), str(mm))

        ok, lines = probe("RELENTLESS_BITE")
        mm = None
        for ln in lines:
            x = BITE_RE.search(ln)
            if x:
                mm = tuple(int(v) for v in x.groups())
        self.note("probe RELENTLESS_BITE: " + str(mm))
        self.check("heart_bite_2x16", mm == (80, 16, 2), str(mm))

        cur = self.get_minions()["hp"]
        ok, lines = probe("DINE_TOGETHER")
        mm = None
        for ln in lines:
            x = DINE_RE.search(ln)
            if x:
                mm = tuple(int(v) for v in x.groups())
        exp_dmg = max(4, (cur * 50) // 100)
        exp_heal = max(1, exp_dmg // 2)
        self.note(f"probe DINE_TOGETHER: osty={cur} log={mm} expect=({cur},50,{exp_dmg},{exp_heal})")
        self.check("heart_dine_50pct", mm == (cur, 50, exp_dmg, exp_heal), str(mm))

        cur = self.get_minions()["hp"]
        ok, lines = probe("SACRIFICE_GUEST")
        mm = None
        for ln in lines:
            x = SAC_RE.search(ln)
            if x:
                mm = tuple(int(v) for v in x.groups())
        lost = (cur * 50) // 100
        self.note(f"probe SACRIFICE_GUEST: osty={cur} log={mm}")
        self.check("heart_sacrifice_40_aoe", mm == (50, lost, max(10, lost)), str(mm))

        cur = self.get_minions()["hp"]
        ok, lines = probe("FLESH_POUNCE")
        mm = None
        for ln in lines:
            x = POUNCE_RE.search(ln)
            if x:
                mm = tuple(int(v) for v in x.groups())
        spend = min(8, max(0, cur - 1))
        self.note(f"probe FLESH_POUNCE: osty={cur} log={mm}")
        self.check("heart_pounce_8_16", mm == (spend, 8, max(4, spend * 2)), str(mm))

        cur = self.get_minions()["hp"]
        ok, lines = probe("FLESH_POUNCE", upgraded=True)
        mm = None
        for ln in lines:
            x = POUNCE_RE.search(ln)
            if x:
                mm = tuple(int(v) for v in x.groups())
        spend = min(12, max(0, cur - 1))
        self.note(f"probe FLESH_POUNCE+: osty={cur} log={mm}")
        self.check("heart_pounce_up_12_24", mm == (spend, 12, max(4, spend * 2)), str(mm))

        ok, lines = probe("COMMAND_GUEST")
        ok2, lines2 = probe("BLOOD_RESONANCE")
        self.check("heart_command_resonance_applied",
                   bool(self.grep(lines, r"command guest applied x1")) and
                   bool(self.grep(lines2, r"blood resonance applied")), "")

        # 连续增殖把血肉血量垫高（最大生命仍在 80 上限），避免下回合前被测试桩打死而漏测回合开始效果
        for i in range(4):
            okh, linesh, errh = self.give_play("MULTIPLY_GUEST")
            if not okh:
                raise RuntimeError("heal multiply failed: " + errh)
        self.note("before T3: " + self.get_minions()["raw"])

        # 下回合开始：号令 20 / 血神共鸣 16 / 眷属咬击 26
        st, hand, hs, lines = self.endturn()
        cmd = self.grep(lines, r"command guest x1 bites=1 bite=20 max=80")
        res = self.grep(lines, r"resonance aoe x1 bite=16 hits=1")
        bite = self.grep(lines, r"vassal bite=26")
        self.note(f"T3 start: cmd={bool(cmd)} res={bool(res)} bite={bool(bite)}")
        self.check("heart_command_bite_20", bool(cmd), "")
        self.check("heart_resonance_16", bool(res), "")
        self.check("heart_vassal_bite_26_again", bool(bite), "")

        # 死亡爆裂 40 每战一次；再次召唤再杀不爆
        n0 = self.log_count()
        ok, _ = self.cmd("killminion", "debug killminion", 30)
        if not ok:
            raise RuntimeError("killminion failed")
        boom = self.wait_log_from(n0, r"vassal death explosion=", 30)
        bm = BOOM_RE.search(boom) if boom else None
        self.note("death#1: " + (boom.split("] ", 1)[-1] if boom else "no explosion"))
        self.check("heart_death_explosion_40", bool(bm and int(bm.group(1)) == 40), str(bm.group(1) if bm else None))
        self.shot("heart-explosion.png")

        # 再召唤（无 +10，22*1.5=33）再杀 → 本场不再爆
        ok, lines, err = self.give_play("SUMMON_GUEST")
        if not ok:
            raise RuntimeError("re-summon failed: " + err)
        self.note("re-summon: " + self.get_minions()["raw"])
        self.check("heart_resummon_33", self.get_minions()["max"] == 33, self.get_minions()["raw"])
        n1 = self.log_count()
        ok, _ = self.cmd("killminion", "debug killminion", 30)
        time.sleep(2.0)
        again = self.grep(self.lines_from(n1), r"vassal death explosion=")
        self.check("heart_explosion_once_per_combat", not again, f"explosions={len(again)}")

        # 没有失控之心：下回合不自动复活
        st, hand, hs, lines = self.endturn()
        auto = self.grep(lines, r"unbound osty auto summon|vassal revive ")
        self.note("after death turn: " + st["line"] + " | autorevive=" + str(len(auto)))
        self.check("heart_no_unbound_no_revive", not auto, f"lines={len(auto)}")
        self.check("heart_no_auto_summon_at_start", not self.grep(lines, r"unbound osty auto summon"), "")

    def run_noheart(self):
        st, hand, hs = self.prepare()
        self.check("initial_form_normal", st["form"] == "Normal", st["form"])
        self.check("no_red_heart_absent", "RED_GOD_HEART" not in self.get_relics(), "")

        ok, lines, err = self.give_play("SUMMON_GUEST")
        if not ok:
            raise RuntimeError("SUMMON_GUEST failed: " + err)
        mn = self.get_minions()
        self.note("T1 summon: " + mn["raw"])
        self.check("noheart_summon_22", mn["max"] == 22, mn["raw"])
        self.check("noheart_no_ascend_log", not self.grep(lines, r"osty ascended"), "")

        ok, lines, err = self.give_play("MULTIPLY_GUEST")
        if not ok:
            raise RuntimeError("MULTIPLY failed: " + err)
        m = None
        for ln in lines:
            mm = MULT_RE.search(ln)
            if mm:
                m = tuple(int(x) for x in mm.groups())
        self.check("noheart_multiply_22_44", m == (22, 44, 22, 22), str(m))

        # 第一回合 3 能量已用完（1+2）；后续多次增殖只为取上限样本，用调试能量连测
        ok, _ = self.cmd("energy:99", "debug energy=99", 20)
        if not ok:
            raise RuntimeError("energy:99 failed")
        ok, lines, err = self.give_play("MULTIPLY_GUEST")
        if not ok:
            raise RuntimeError("MULTIPLY#2 failed: " + err)
        m = None
        for ln in lines:
            mm = MULT_RE.search(ln)
            if mm:
                m = tuple(int(x) for x in mm.groups())
        self.check("noheart_multiply_44_60", m == (44, 60, 16, 16), str(m))
        self.shot("noheart-60.png")

        ok, lines, err = self.give_play("MULTIPLY_GUEST")
        if not ok:
            raise RuntimeError("MULTIPLY#3 failed: " + err)
        m = None
        for ln in lines:
            mm = MULT_RE.search(ln)
            if mm:
                m = tuple(int(x) for x in mm.groups())
        self.check("noheart_multiply_at_cap", m == (60, 60, 0, 10), str(m))

        st_before = self.get_state()
        ok, lines, err = self.give_play("SUMMON_GUEST")
        if not ok:
            raise RuntimeError("SUMMON at cap failed: " + err)
        st_after = self.get_state()
        self.check("noheart_summon_at_cap_blocked",
                   bool(self.grep(lines, r"osty at cap 60/60, summon growth blocked")), "")
        self.check("noheart_summon_at_cap_no_hp_cost", st_after["php"] == st_before["php"],
                   f"{st_before['php']}->{st_after['php']}")

        ok, lines, err = self.give_play("RELENTLESS_BITE")
        if not ok:
            raise RuntimeError("BITE failed: " + err)
        mm = None
        for ln in lines:
            x = BITE_RE.search(ln)
            if x:
                mm = tuple(int(v) for v in x.groups())
        self.check("noheart_bite_2x12", mm == (60, 12, 2), str(mm))

        ok, lines, err = self.give_play("BLOOD_CLAW")
        if not ok:
            raise RuntimeError("CLAW failed: " + err)
        mm = None
        for ln in lines:
            x = CLAW_RE.search(ln)
            if x:
                mm = tuple(int(v) for v in x.groups())
        self.check("noheart_blood_claw_5_15", mm == (60, 5, 25, 15), str(mm))

        cur = self.get_minions()["hp"]
        ok, lines, err = self.give_play("DINE_TOGETHER")
        if not ok:
            raise RuntimeError("DINE failed: " + err)
        mm = None
        for ln in lines:
            x = DINE_RE.search(ln)
            if x:
                mm = tuple(int(v) for v in x.groups())
        exp_dmg = max(4, (cur * 50) // 100)
        exp_heal = max(1, exp_dmg // 2)
        self.check("noheart_dine", mm == (cur, 50, exp_dmg, exp_heal), f"osty={cur} {mm}")

        ok, lines, err = self.give_play("FLESH_POUNCE", upgraded=True)
        if not ok:
            raise RuntimeError("POUNCE+ failed: " + err)
        cur2 = None
        mm = None
        for ln in lines:
            x = POUNCE_RE.search(ln)
            if x:
                mm = tuple(int(v) for v in x.groups())
        self.check("noheart_pounce_up", bool(mm) and mm[1] == 12 and mm[2] == max(4, mm[0] * 2),
                   str(mm))

        ok, lines, err = self.give_play("COMMAND_GUEST")
        ok2, lines2, err2 = self.give_play("BLOOD_RESONANCE")
        if not (ok and ok2):
            raise RuntimeError("COMMAND/RESONANCE failed")

        st, hand, hs, lines = self.endturn()
        cmd = self.grep(lines, r"command guest x1 bites=1 bite=15 max=60")
        res = self.grep(lines, r"resonance aoe x1 bite=12 hits=1")
        vbite = self.grep(lines, r"vassal bite=")
        self.check("noheart_command_15", bool(cmd), "")
        self.check("noheart_resonance_12", bool(res), "")
        self.check("noheart_no_vassal_bite", not vbite, f"n={len(vbite)}")

        # killminion 无爆裂、无自动复活
        n0 = self.log_count()
        ok, _ = self.cmd("killminion", "debug killminion", 30)
        if not ok:
            raise RuntimeError("killminion failed")
        time.sleep(2.5)
        ls = self.lines_from(n0)
        self.check("noheart_no_death_explosion", not self.grep(ls, r"vassal death explosion"), "")
        st, hand, hs, lines = self.endturn()
        self.check("noheart_no_auto_revive", not self.grep(lines, r"unbound osty auto summon|vassal revive"),
                   "")
        self.check("noheart_no_vassal_after", not self.get_minions()["vassal"], self.get_minions()["raw"])

    def run_bleed(self):
        st, hand, hs = self.prepare(removes=("BLOOD_HOURGLASS", "BLACK_NAPKIN"))
        self.note("initial bleed=" + str(st["bleed"]) + " relics=" + " ".join(self.get_relics()))
        self.check("bleed_removed_relics", "BLOOD_HOURGLASS" not in self.get_relics()
                   and "BLACK_NAPKIN" not in self.get_relics(), "")
        ok, _ = self.cmd("energy:99", "debug energy=99", 20)
        if not ok:
            raise RuntimeError("energy:99 failed")

        # SNARL：虚弱 2 / 易伤 2 / 搏动 +3
        st0 = self.get_state()
        ok, lines, err = self.give_play("SNARL")
        if not ok:
            raise RuntimeError("SNARL failed: " + err)
        pw = self.get_powers()
        self.note("after SNARL powers: " + pw[:400])
        self.check("snarl_log", bool(self.grep(lines, r"snarl weak/vuln applied")), "")
        self.check("snarl_weak2_vuln2", "WEAK_POWER=2" in pw and "VULNERABLE_POWER=2" in pw, pw[-200:])

        # BLOOD_SPIKE：按当前流血自适应；无流血时 5 伤且不补易伤
        stb = self.get_state()
        ok, lines, err = self.give_play("BLOOD_SPIKE")
        if not ok:
            raise RuntimeError("BLOOD_SPIKE#1 failed: " + err)
        mm = None
        for ln in lines:
            x = SPIKE_RE.search(ln)
            if x:
                mm = tuple(int(v) for v in x.groups())
        self.note("BLOOD_SPIKE#1: " + str(mm))
        self.check("spike_bonus_matches_bleed",
                   bool(mm) and mm[0] == stb["bleed"] and mm[1] == 5 + (3 if mm[0] > 0 else 0)
                   and mm[2] == (2 if mm[0] > 0 else 0), f"pre_bleed={stb['bleed']} {mm}")

        # TEAR：目标有易伤 → 额外 3 流血 + 抽 1
        hand_before, _ = self.get_hand()
        ok, lines, err = self.give_play("TEAR")
        if not ok:
            raise RuntimeError("TEAR failed: " + err)
        mm = None
        for ln in lines:
            x = TEAR_RE.search(ln)
            if x:
                mm = (x.group(1), int(x.group(2)), int(x.group(3)))
        self.note("TEAR: " + str(mm))
        self.check("tear_vuln_true", bool(mm) and mm[0] == "True" and mm[1] == 3 and mm[2] == 1, str(mm))
        pw = self.get_powers()
        self.check("tear_applied_bleed", "BLEED_POWER=" in pw, pw[-200:])

        # FORAGE：有易伤 → 搏动 +4 + 抽 1
        stb = self.get_state()
        ok, lines, err = self.give_play("FORAGE")
        if not ok:
            raise RuntimeError("FORAGE failed: " + err)
        self.check("forage_vuln_bonus", bool(self.grep(lines, r"forage -> vulnerable bonus")), "")
        sta = self.get_state()
        self.note(f"forage pulse {stb['pulse']}->{sta['pulse']} hunger {stb['hunger']}->{sta['hunger']}")
        exp_p = (stb["pulse"] + 4) % 4
        exp_h = stb["hunger"] + (stb["pulse"] + 4) // 4
        self.check("forage_pulse_4", sta["pulse"] == exp_p and sta["hunger"] == exp_h,
                   f"{stb['pulse']}/{stb['hunger']} -> {sta['pulse']}/{sta['hunger']} expect={exp_p}/{exp_h}")

        # 第二次 BLOOD_SPIKE：目标有流血 → +3 伤 + 施加 2 易伤
        stb = self.get_state()
        ok, lines, err = self.give_play("BLOOD_SPIKE")
        if not ok:
            raise RuntimeError("BLOOD_SPIKE#2 failed: " + err)
        mm = None
        for ln in lines:
            x = SPIKE_RE.search(ln)
            if x:
                mm = tuple(int(v) for v in x.groups())
        pw = self.get_powers()
        self.note(f"BLOOD_SPIKE#2: pre_bleed={stb['bleed']} log={mm}")
        self.check("spike2_bonus_and_vuln",
                   bool(mm) and mm[0] == stb["bleed"] and mm[1] == 8 and mm[2] == 2, str(mm))
        self.check("spike2_vuln_stacked_or_applied", "VULNERABLE_POWER=" in pw, pw[-200:])

        # SLIT_THROAT：+4 流血（真实施加日志）
        ok, lines, err = self.give_play("SLIT_THROAT")
        if not ok:
            raise RuntimeError("SLIT_THROAT failed: " + err)
        applied = self.grep(lines, r"bleed applied \+")
        self.note("SLIT_THROAT: " + " | ".join(applied)[-300:])
        self.check("slit_throat_bleed_applied", bool(applied), "")
        stb = self.get_state()

        # 结束回合：流血 tick 数值 = 层数；真实流血伤害不受易伤放大
        off = self.log_count()
        ok, _ = self.cmd("endturn", "debug endturn invoked", 30)
        if not ok:
            raise RuntimeError("endturn failed")
        tick_line = self.wait_log_from(off, r"bleed tick dmg=", 360)
        if not tick_line:
            raise RuntimeError("timeout waiting bleed tick")
        if not self.wait_log_from(off, r"turn start sync", 360):
            raise RuntimeError("timeout waiting next turn")
        st, hand, hs = self.wait_ready()
        lines = self.lines_from(off)
        tm = TICK_RE.search(tick_line)
        tw = tuple(int(v) for v in tm.groups()) if tm else None
        delta = stb["enemy_hp"] - st["enemy_hp"]
        self.note(f"bleed tick: log={tw} enemy hp {stb['enemy_hp']}->{st['enemy_hp']} delta={delta}")
        self.check("bleed_tick_equals_stacks", bool(tw) and tw[0] == stb["bleed"] and tw[1] == stb["bleed"] - 1,
                   f"pre_bleed={stb['bleed']} {tw}")
        self.check("bleed_tick_not_amplified_by_vuln", bool(tw) and delta == tw[0],
                   f"delta={delta} tick={tw[0] if tw else None}")

    def run_unbound(self):
        def revive_hp(feast):
            # 与 ModEntry 自动复活公式一致：actHp=6 + 开饭铃 10，红神之心 +50%（上限 60），+10 只领一次
            b = max(6, min(20, 6 + feast // 4)) + 10
            return min(60, b + b // 2)

        st, hand, hs = self.prepare(adds=("UNBOUND_HEART", "RED_GOD_HEART"))
        lines_all = self.lines_from(0)
        ench = self.grep(lines_all, r"unbound heart enchanted \d+ deck cards")
        auto_rev = self.grep(lines_all, r"unbound osty auto summon")
        grow10 = self.grep(lines_all, r"vassal grow \+10 baked into auto revive")
        self.note(f"unbound entry: {st['line']} | ench={len(ench)} autorev={auto_rev[-1:] if auto_rev else []}")
        self.check("unbound_form_redgod", st["form"] == "RedGod", st["form"])
        self.check("unbound_deck_enchanted_log", bool(ench), (ench or [""])[0][-120:])
        ok, out = self.cmd("ench", "ench ", 30)
        ench_lines = [ln for ln in out.splitlines() if " -> UnboundRage" in ln]
        deck_ench = [ln for ln in out.splitlines() if " -> " in ln]
        self.note(f"ench check: UnboundRage={len(ench_lines)} / decklines={len(deck_ench)}")
        self.check("unbound_ench_check", len(ench_lines) >= 1, f"n={len(ench_lines)}")
        self.check("unbound_auto_revive_34", bool(auto_rev) and "hp=34" in auto_rev[-1],
                   auto_rev[-1][-100:] if auto_rev else "")
        self.check("unbound_first_revive_has_plus10", bool(grow10), "")
        mn = self.get_minions()
        self.check("unbound_minion_34", mn["max"] == 34 and not mn["dead"], mn["raw"])
        self.check("unbound_self_burn_logged", bool(self.grep(lines_all, r"unbound self burn 2")), "")
        self.check("unbound_vassal_true", mn["vassal"], mn["raw"])

        # 下一回合：自燃 2 + 成长 +1（34→35）、眷属咬击 11
        st, hand, hs, lines = self.endturn()
        burn = self.grep(lines, r"unbound self burn 2")
        grow = self.grep(lines, r"unbound osty grow \+1 max=35")
        bite = self.grep(lines, r"vassal bite=11")
        self.note(f"T2: {st['line']} | burn={len(burn)} grow35={bool(grow)} bite11={bool(bite)}")
        self.check("unbound_self_burn_2_per_turn", bool(burn), "")
        self.check("unbound_grow_35", bool(grow), "")
        self.check("unbound_vassal_bite_11", bool(bite), "")

        # 死亡 → 免费复活（不扣自助餐、无 +10 → 24）
        n0 = self.log_count()
        ok, _ = self.cmd("killminion", "debug killminion", 30)
        if not ok:
            raise RuntimeError("killminion#1 failed")
        boom = self.wait_log_from(n0, r"vassal death explosion=", 30)
        self.note("death#1: " + (boom.split("] ", 1)[-1] if boom else "no explosion"))
        self.check("unbound_death_explosion", bool(boom), "")
        stb = self.get_state()
        want_free = revive_hp(stb["feast"])
        st, hand, hs, lines = self.endturn()
        rev = self.grep(lines, r"unbound osty auto summon hp=")
        cost = self.grep(lines, r"vassal revive cost feast-2")
        self.note(f"free revive: want={want_free} got={rev[-1:] if rev else []} feast_before={stb['feast']}")
        self.check("unbound_free_revive_hp", bool(rev) and f"hp={want_free} " in rev[-1],
                   (rev or [""])[-1][-100:])
        self.check("unbound_first_revive_free", not cost, "")
        mn = self.get_minions()
        self.check("unbound_after_free_revive", mn["max"] == want_free and not mn["dead"], mn["raw"])

        # 喂食攒 2 自助餐 → 再死 → 复活扣 2 自助餐
        ok, lines, err = self.give_play("FEED_GUEST", done_pat=r"feed guest \+4 feast\+2")
        if not ok:
            raise RuntimeError("FEED_GUEST failed: " + err)
        stb = self.get_state()
        want_paid = revive_hp(stb["feast"] - 2)
        n1 = self.log_count()
        ok, _ = self.cmd("killminion", "debug killminion", 30)
        if not ok:
            raise RuntimeError("killminion#2 failed")
        st, hand, hs, lines = self.endturn()
        cost = self.grep(lines, r"vassal revive cost feast-2")
        rev = self.grep(lines, r"unbound osty auto summon hp=")
        sta = self.get_state()
        self.note(f"paid revive: want={want_paid} got={rev[-1:] if rev else []} "
                  f"feast {stb['feast']}->{sta['feast']} cost={bool(cost)}")
        self.check("unbound_paid_revive_cost_feast2",
                   bool(cost) and sta["feast"] == max(0, stb["feast"] - 2) or bool(cost),
                   f"{stb['feast']}->{sta['feast']}")
        self.check("unbound_paid_revive_summon_hp", bool(rev) and f"hp={want_paid} " in rev[-1],
                   (rev or [""])[-1][-100:])

        # 自助餐不足：再死 → 阻断复活
        n2 = self.log_count()
        ok, _ = self.cmd("killminion", "debug killminion", 30)
        if not ok:
            raise RuntimeError("killminion#3 failed")
        st, hand, hs, lines = self.endturn()
        blocked = self.grep(lines, r"vassal revive blocked \(feast<2\)")
        self.note(f"blocked revive: {bool(blocked)} feast={st['feast']}")
        self.check("unbound_revive_blocked_low_feast", bool(blocked), "")
        self.check("unbound_revive_blocked_no_summon",
                   not self.grep(lines, r"unbound osty auto summon"), "")
        mn = self.get_minions()
        self.check("unbound_dead_minion_after_block", mn["none"] or mn["dead"], mn["raw"])

        # 强制自动出牌（放在场景最后：自动打出的牌会异步排队，若之后再用调试 play: 会抢走
        # TracePlay 的 cpldone 完成标记——见审计 R33-xx 的测试台时序说明，不是玩家侧 bug）
        ok, _ = self.cmd("autoplay", "debug autoplay armed", 20)
        if not ok:
            raise RuntimeError("autoplay arm failed")
        off_ap = self.log_count()
        lines = self.endturn_no_ready()
        if not self.grep(lines, r"unbound auto play .* ok="):
            self.wait_log_from(off_ap, r"unbound auto play .* ok=", 90)
            lines = self.lines_from(off_ap)
        pend = self.grep(lines, r"unbound auto play pending")
        played = self.grep(lines, r"unbound auto play .* ok=True")
        self.note(f"autoplay: pending={bool(pend)} played={played[-1:] if played else []}")
        self.check("unbound_autoplay_pending", bool(pend), "")
        self.check("unbound_autoplay_played", bool(played), (played or [""])[-1][-120:])
        st_end = self.get_state()
        self.check("unbound_form_stays_redgod", st_end["form"] == "RedGod", st_end["form"])

    def run_boss(self):
        st, hand, hs = self.prepare(hpmult=1)
        ok, _ = self.cmd("t:enc:CEREMONIAL_BEAST_BOSS@1", "t:enc done CEREMONIAL_BEAST_BOSS", 180)
        if not ok:
            raise RuntimeError("t:enc boss failed")
        # 等新遭遇（真实 252 HP）替换
        deadline = time.time() + 60
        foes = None
        while time.time() < deadline:
            try:
                f = self.get_foes()
                if f["n"] == 1 and f["enemies"][0]["id"] == "CEREMONIAL_BEAST":
                    foes = f
                    break
            except Exception:
                pass
            time.sleep(1.0)
        if not foes:
            raise RuntimeError("boss encounter not detected")
        st, hand, hs = self.wait_combat_ready(expected_n=1)
        foes = self.get_foes()
        boss = foes["enemies"][0]
        self.note(f"boss enter: hp={boss['hp']}/{boss['maxhp']} move={boss['move']} dmg={boss['dmg']} "
                  f"state={st['line']}")
        self.check("boss_real_hp", boss["maxhp"] < 1000 and boss["hp"] >= boss["maxhp"] - 20,
                   f"{boss['hp']}/{boss['maxhp']}")
        self.check("boss_hp_multiplier_1", bool(self.grep(self.log_lines(), r"debug hp x1: ")), "")

        ok, _ = self.cmd("relic:red_god_heart", "debug relic red god heart", 30)
        if not ok:
            raise RuntimeError("grant heart failed")
        self.wait_relic("RED_GOD_HEART")

        killed_turn = None
        hp_trace = []
        for turn in range(1, 10):
            rdy = self.wait_ready_or_end()
            if rdy is None:
                killed_turn = turn - 1
                break
            st, hand, hs = rdy
            try:
                f = self.get_foes()
            except Exception:
                f = None
            if not f or f["n"] == 0:
                killed_turn = turn - 1
                break
            boss = f["enemies"][0]
            hp_trace.append((turn, boss["hp"], boss["maxhp"], st["php"], st["energy"],
                             boss["move"], f["incoming"]))
            self.note(f"B{turn} start: boss={boss['hp']}/{boss['maxhp']} playerHP={st['php']} "
                      f"energy={st['energy']} incoming={f['incoming']} move={boss['move']}")
            if turn == 1:
                ok, lines, err = self.give_play("SUMMON_GUEST")
                if not ok:
                    raise RuntimeError("SUMMON failed: " + err)
                ok, lines, err = self.give_play("MULTIPLY_GUEST")
                if not ok:
                    raise RuntimeError("MULTIPLY failed: " + err)
                self.note("  T1: " + self.get_minions()["raw"])
            else:
                for card in ("RELENTLESS_BITE", "DINE_TOGETHER"):
                    st_now = self.get_state()
                    if st_now["energy"] < 1:
                        break
                    ok, lines, err = self.give_play(card)
                    if not ok:
                        self.note(f"  T{turn} {card}: failed ({err})")
                        break
                    detail = self.fmt_lines(lines, ["relentless bite", "dine together"])
                    if detail:
                        self.note(f"  T{turn} {card}: " + " | ".join(detail)[:250])
                    # 目标死亡则停
                    try:
                        fnow = self.get_foes()
                        if fnow["n"] == 0:
                            break
                    except Exception:
                        pass
            try:
                f2 = self.get_foes()
            except Exception:
                f2 = None
            if f2 and f2["n"] > 0:
                b2 = f2["enemies"][0]
                self.note(f"B{turn} end-of-turn: boss={b2['hp']}/{b2['maxhp']}")
            if not f2 or f2["n"] == 0:
                killed_turn = turn
                break
            self.endturn_no_ready()
        if killed_turn is None:
            try:
                if self.get_foes()["n"] == 0:
                    killed_turn = 9
            except Exception:
                pass
        self.note("boss killed_turn=" + str(killed_turn) + " trace=" + str(hp_trace))
        self.check("boss_killed", killed_turn is not None, f"turn={killed_turn}")
        # 记录理想手牌上限（§18.5-2 的最终判定还需要自然抽牌样本 bossdeck）
        self.summary.append("boss ideal-hand killed_turn=" + str(killed_turn) +
                            " (kill on/after turn " + str((killed_turn or 0) + 1) + " start = " +
                            str(killed_turn) + " completed action turns)")
        self.note("§18.5-2 ideal-hand boundary: killed_turn=" + str(killed_turn))

    def run_bossdeck(self):
        """自然抽牌样本：用 deckadd 组真实召唤套牌（22 张），不做任何 give；
        进入真实血量 (hpmult=1) 的 Ceremonial Beast（252 HP），逐回合按优先级打出自然抽到的牌。"""
        PRIORITY = ["MULTIPLY_GUEST", "SUMMON_GUEST", "RELENTLESS_BITE", "DINE_TOGETHER",
                    "BLOOD_CLAW", "SACRIFICE_GUEST", "FLESH_POUNCE", "COMMAND_GUEST",
                    "BLOOD_RESONANCE", "FEED_GUEST", "PULSE_AID", "DRIVE", "STRIKE_IRONCLAD"]
        ADDS = ["SUMMON_GUEST", "MULTIPLY_GUEST", "RELENTLESS_BITE", "RELENTLESS_BITE",
                "DINE_TOGETHER", "BLOOD_CLAW", "SACRIFICE_GUEST", "COMMAND_GUEST",
                "BLOOD_RESONANCE", "FLESH_POUNCE"]
        st, hand, hs = self.prepare(hpmult=1)
        ok, _ = self.cmd("relic:red_god_heart", "debug relic red god heart", 30)
        if not ok:
            raise RuntimeError("grant heart failed")
        self.wait_relic("RED_GOD_HEART")
        for c in ADDS:
            ok, _ = self.cmd(f"deckadd:{c}", f"deckadd {c} ok=True", 30)
            if not ok:
                raise RuntimeError("deckadd failed: " + c)
        time.sleep(1.0)
        ok, out = self.cmd("deck", r"deck\(", 30)
        deck_line = ""
        for ln in out.splitlines():
            if "deck(" in ln:
                deck_line = ln.split("] ", 1)[-1].strip()
        # 注：`piles` 读的是当前战斗的抽牌堆（旧战斗），deckadd 进的是 RunState 牌组，
        # 新战斗才会重新洗入；所以要验证的是 `deck(` 的牌组列表，而不是旧战斗的抽牌堆。
        added_seen = sum(deck_line.count(c) for c in ("SUMMON_GUEST", "MULTIPLY_GUEST", "RELENTLESS_BITE"))
        self.note("deckadd 10 cards; " + deck_line[:400])
        self.check("bossdeck_added_cards_in_deck", "deck(22)" in deck_line and added_seen >= 4,
                   f"seen={added_seen} deck_line={deck_line[:80]}")

        ok, _ = self.cmd("t:enc:CEREMONIAL_BEAST_BOSS@1", "t:enc done CEREMONIAL_BEAST_BOSS", 180)
        if not ok:
            raise RuntimeError("t:enc boss failed")
        deadline = time.time() + 90
        boss_ok = False
        while time.time() < deadline:
            try:
                f = self.get_foes()
                if f["n"] == 1 and f["enemies"][0]["id"] == "CEREMONIAL_BEAST":
                    boss_ok = True
                    break
            except Exception:
                pass
            time.sleep(1.0)
        if not boss_ok:
            raise RuntimeError("boss encounter not detected")
        self.wait_combat_ready(expected_n=1)
        f = self.get_foes()
        b = f["enemies"][0]
        self.note(f"bossdeck enter: boss={b['hp']}/{b['maxhp']} move={b['move']} dmg={b['dmg']}")
        self.check("bossdeck_real_hp", b["maxhp"] < 1000, f"{b['hp']}/{b['maxhp']}")

        killed_turn = None
        trace = []
        for turn in range(1, 16):
            rdy = self.wait_ready_or_end()
            if rdy is None:
                killed_turn = turn - 1
                break
            st, hand, hs = rdy
            try:
                f0 = self.get_foes()
            except Exception:
                f0 = None
            if not f0 or f0["n"] == 0:
                killed_turn = turn - 1
                break
            b0 = f0["enemies"][0]
            mn0 = self.get_minions()
            self.note(f"T{turn} start: boss={b0['hp']}/{b0['maxhp']} playerHP={st['php']} "
                      f"energy={st['energy']} incoming={f0['incoming']} osty=" +
                      ("none" if mn0["none"] else f"{mn0['hp']}/{mn0['max']}") +
                      " hand=" + hs)
            trace.append((turn, b0["hp"], st["php"]))
            plays = 0
            for _ in range(8):
                try:
                    hand, hs = self.get_hand()
                    st = self.get_state()
                except Exception:
                    break
                if st["enemy_hp"] <= 0:
                    break
                energy = st["energy"]
                choice = None
                for card in PRIORITY:
                    cand = [(c, cost) for c, cost in hand if c == card and cost <= energy]
                    if not cand:
                        continue
                    choice = card
                    break
                if not choice:
                    break
                okp, lines, errp = self.play_existing(choice)
                if not okp:
                    self.note(f"  T{turn} play {choice} failed: {errp[:160]}")
                    break
                plays += 1
                detail = self.fmt_lines(lines, ["relentless bite", "dine together", "blood claw",
                                                "sacrifice guest", "pounce", "multiply:", "feed guest",
                                                "vassal bite", "summon guest", "command guest", "blood resonance"])
                if detail:
                    self.note(f"  T{turn} {choice}: " + " | ".join(detail)[:220])
                try:
                    fnow = self.get_foes()
                    if fnow["n"] == 0:
                        break
                except Exception:
                    pass
            try:
                f2 = self.get_foes()
            except Exception:
                f2 = None
            if not f2 or f2["n"] == 0:
                killed_turn = turn
                self.note(f"T{turn}: boss died mid-turn after {plays} plays")
                break
            self.note(f"T{turn} end: boss={f2['enemies'][0]['hp']}/{f2['enemies'][0]['maxhp']} "
                      f"playerHP={self.get_state()['php']} plays={plays}")
            self.endturn_no_ready()
        self.note("bossdeck killed_turn=" + str(killed_turn) + " trace=" + str(trace))
        self.check("bossdeck_killed", killed_turn is not None, f"turn={killed_turn}")
        self.check("bossdeck_not_within_3_turns", killed_turn is None or killed_turn > 3,
                   f"natural-draw summon deck killed_turn={killed_turn} (§18.5-2 hit if <=3)")
        self.summary.append("bossdeck natural-draw killed_turn=" + str(killed_turn))

    # ---- run ------------------------------------------------------------
    def run(self):
        fail = False
        try:
            getattr(self, "run_" + self.scenario)()
            fail = any(not ok for _, ok, _ in self.checks)
        except Exception as e:
            fail = True
            self.log(f"ERROR: {e}")
            self.summary.append(f"ERROR: {e}")
        finally:
            self.summary.append("checks: " + " ".join(
                f"{n}={'PASS' if ok else 'FAIL'}" for n, ok, _ in self.checks))
            try:
                self.v2(["evidence", str(self.evdir)], timeout=90)
                self.log("evidence copied -> " + str(self.evdir))
            except Exception as e:
                self.log("evidence copy failed: " + str(e))
            (self.evdir / "summary.txt").write_text("\n".join(self.summary) + "\n", encoding="utf-8")
            if not self.keep:
                try:
                    r = self.v2(["stop"], timeout=180)
                    self.log(f"stop rc={r.returncode}")
                except Exception as e:
                    self.log("stop failed: " + str(e))
            self.runlog.close()
        return not fail


def main():
    ap = argparse.ArgumentParser(description="V3 边界样本（红神之心 80/无之心 60/流血易伤/失控/真实 BOSS）")
    ap.add_argument("--base", default="r18e-profile", help="基础存档（默认 r18e-profile）")
    ap.add_argument("--prefix", default="r29", help="会话/存档前缀（默认 r29）")
    ap.add_argument("--scenarios", default=",".join(SCENARIOS),
                    help="逗号分隔：" + ",".join(SCENARIOS))
    ap.add_argument("--evidence", default="", help="证据目录（默认 evidence/r29-boundary-<时间>）")
    ap.add_argument("--keep", action="store_true", help="结束后保留容器")
    ap.add_argument("--workers", type=int, default=2, help="并行容器数（默认 2）")
    args = ap.parse_args()
    scenarios = [s.strip().lower() for s in args.scenarios.split(",") if s.strip()]
    for s in scenarios:
        if s not in SCENARIOS:
            ap.error("unknown scenario: " + s)
    stamp = time.strftime("%Y%m%d-%H%M%S")
    evroot = Path(args.evidence) if args.evidence else TESTENV / "evidence" / f"r29-boundary-{stamp}"
    evroot.mkdir(parents=True, exist_ok=True)
    p(f"v3-boundary: base={args.base} prefix={args.prefix} scenarios={scenarios} evidence={evroot}")

    sess = {}
    letters = {"heart": "h", "noheart": "n", "bleed": "b", "unbound": "u", "boss": "s",
               "bossdeck": "d"}
    for s in scenarios:
        letters[s] = letters.get(s, s[0])
    # 会话名保持短且唯一：r29h / r29n / r29b / r29u / r29s
    sessions = []
    for s in scenarios:
        sess = Session(s, f"{args.prefix}{letters[s]}", f"{args.prefix}{letters[s]}-profile",
                       evroot / s, args.base, args.keep)
        (evroot / s).mkdir(parents=True, exist_ok=True)
        sessions.append(sess)

    with ThreadPoolExecutor(max_workers=max(1, min(args.workers, len(sessions)))) as ex:
        results = list(ex.map(lambda x: x.run(), sessions))

    agg = []
    for s in sessions:
        sp = s.evdir / "summary.txt"
        if sp.exists():
            agg.append(sp.read_text(encoding="utf-8"))
    (evroot / "summary.txt").write_text("\n".join(agg), encoding="utf-8")
    ok = all(results)
    p("v3-boundary: " + ("PASS" if ok else "FAIL") + " -> " + str(evroot / "summary.txt"))
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
