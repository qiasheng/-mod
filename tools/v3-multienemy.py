#!/usr/bin/env python3
"""吱咿 Zhiji —— V3 多敌脚本化样本（3.3.78 / 第 20 轮）

在隔离无头容器（`/home/firefly/zhiji-testenv`，`--force-steam=off`、独立 HOME/存档/mods、无网络、
不触碰主机 Steam/桌面/真实存档/真实 mods）里，从一个已处于测试战的存档进入两组多敌遭遇：

  A. `t:enc:SLIMES_WEAK@1`（3 敌，名字可区分：Twig Slime (S)/(M)、Leaf Slime (S)）
     - `UNBOUND_ROAR`：验证 AoE 伤害对 3 个敌人各 -6（并触发自身 3 点代价）；
     - `BLOOD_MIST`：验证 AoE 流血对 3 个敌人各 +3；
     - 强制闪避 + 2×`DODGE_RETORT`（6 层）+ 4×`hurt:10`：验证影返每次 6 点、目标均来自存活敌人、
       残影风铃同一回合只抽 1 张（4 次闪避只出现 1 次 `afterimage chime draw`）。

   B. `t:enc:EXOSKELETONS_NORMAL@7`（4 敌，初始 incoming=19 左右）
     - `t:forcedodge:never` 排除概率闪避；8 层卑贱 + `VILE_BULWARK`（1 费）：卡面 9 格挡 + 空放自身
       2 格挡（3.3.98 起空放 = 1+费用）= 11，记录 4 敌群体总伤/格挡消耗/替身/饱食之胃/饥饿/高跷回复与期末 HP 账本；
     - 新回合强制闪避 + 2×`DODGE_RETORT` + 结束回合：验证真实群攻下风铃仅第 1 次闪避抽牌、
       每次受击各触发一次影返（4 敌 3 次攻击 → 3 次闪避/3 次影返/1 次抽牌）。

  C. `t:enc:SLIMES_WEAK@1`（3 敌，高血量不会死；3.3.99 / 第 41 轮，A-P1 #8）
     - `balance` 预设（1/1 计数 + CHILDHOOD_END）→ 真实打出童年终结进入红神·均形态 →
       `harvest` 发放【收获】→ 真实打出：验证 4 轮 × 3 敌的 AoE（12 次 `harvest hit fx`、
       3 个史莱姆 HP 全部下降、`harvest balance per=... rounds=4` 公式日志、每段含 grow=atk+def）。

为什么加调试入口：
  - `t:enc:<ENCOUNTER>[@seed]` 镜像游戏控制台 `fight`（ENCOUNTER ModelId → ModelDb.GetById →
    ToMutable → DebugSetRng/DebugRandomizeRng → RunManager.EnterRoomDebug(RoomType.Monster, ...)），
    可重复进入指定多敌遭遇；`t:foes` 逐敌输出 ID/名字/HP/格挡/流血/下个行动与预计攻击伤害，
    弥补 `powers`/`state` 只有 HP/Power、没有格挡与意图数据的不足。

流程（单会话，从 --base 复制独立存档；可回滚）：
  1. newprofile + start + press:continue 进入初始测试战；
  2. t:enc:SLIMES_WEAK@1 → 等玩家回合就绪 → AoE 两卡 → 影返/风铃强制闪避样本；
  3. t:enc:EXOSKELETONS_NORMAL@7 → 等玩家回合就绪 → 卑贱壁垒 8 层群体承伤 → 强制闪避群攻样本；
  4. 收集 zhiji_log/game.log/current_run.save、截图与 summary，停止容器（--keep 可保留）。

用法：
  python3 tools/v3-multienemy.py [--base r18e-profile] [--prefix r20]
      [--evidence DIR] [--keep]
证据：<evidence>/run.log、summary.txt、zhiji_log.txt、game.log、current_run.save、shots/。
退出码：任一步失败/断言不通过非 0（仍会 stop 并拷贝已有证据）。
"""
import argparse
import os
import re
import subprocess
import sys
import time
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
FOES_RE = re.compile(r"^\[zhiji\] t:foes n=(\d+) incoming=(\d+) \| (.*)$")
FOE_RE = re.compile(
    r"(\d+):([A-Z0-9_]+)\[([^\]]*)\] hp=(-?\d+)/(\d+) block=(-?\d+) bleed=(-?\d+) "
    r"move=(\S+) dmg=(-?\d+) \|"
)
RETORT_RE = re.compile(r"dodge retort (\d+) -> (.+)$")
HUNGER_RE = re.compile(r"hunger bleed: hunger=(\d+) loss=(\d+) hp=(-?\d+)")
SATED_RE = re.compile(r"sated stomach heal (\d+)")
RELIC_HEAL_RE = re.compile(r"relic heal \+(\d+)")
STAND_RE = re.compile(r"stand absorbed=(\d+)")
DODGE_RE = re.compile(r"dodge! chance=(\d+)")


class Session:
    def __init__(self, session, profile, evdir, base, keep):
        self.session = session
        self.profile = profile
        self.evdir = evdir
        self.base = base
        self.keep = keep
        self.evdir.mkdir(parents=True, exist_ok=True)
        self.runlog = open(evdir / "run.log", "w", encoding="utf-8")

    # ---- basic IO --------------------------------------------------------
    def log(self, msg):
        line = f"[{time.strftime('%H:%M:%S')}] {msg}"
        self.runlog.write(line + "\n")
        self.runlog.flush()
        print(line, flush=True)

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
            for ln in self.log_lines()[off:]:
                if rxp.search(ln):
                    return ln
            time.sleep(0.25)
        return None

    def lines_from(self, off):
        return self.log_lines()[off:]

    def shot(self, name):
        out = self.evdir / "shots" / name
        out.parent.mkdir(parents=True, exist_ok=True)
        r = self.v2(["shot", str(out)], timeout=90)
        self.log(f"shot {name} rc={r.returncode} -> {out}")
        return out

    # ---- game state parsers ---------------------------------------------
    def get_state(self):
        for _ in range(3):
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
        for _ in range(3):
            ok, out = self.cmd("t:hand", "t:hand ", 20)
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

    def get_powers_line(self):
        ok, out = self.cmd("powers", "powers player", 30)
        for ln in out.splitlines():
            if "powers player" in ln:
                return ln
        return out

    def get_foes(self):
        for _ in range(3):
            ok, out = self.cmd("t:foes", r"t:foes n=", 30)
            for ln in out.splitlines():
                m = FOES_RE.match(ln.strip())
                if not m:
                    continue
                n = int(m.group(1))
                inc = int(m.group(2))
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
                    return {"n": n, "incoming": inc, "enemies": foes, "raw": ln}
            time.sleep(1.0)
        raise RuntimeError("t:foes parse failed")

    def get_relics(self):
        ok, out = self.cmd("relics", "relics: ", 30)
        for ln in out.splitlines():
            if "relics: " in ln:
                return ln.split("relics: ", 1)[1].split()
        return []

    def wait_combat_ready(self, expected_n=None, timeout=150):
        """等新战斗的首个玩家回合：先确认新敌人已替换（避免读到上一场残留的 energy），再等手牌/能量。"""
        time.sleep(2.0)
        if expected_n is not None:
            deadline = time.time() + 30
            while time.time() < deadline:
                try:
                    if self.get_foes()["n"] == expected_n:
                        break
                except Exception:
                    pass
                time.sleep(1.0)
        deadline = time.time() + timeout
        while time.time() < deadline:
            st = self.get_state()
            hand, _ = self.get_hand()
            if st["energy"] >= 1 and len(hand) >= 1:
                return st, hand
            time.sleep(1.5)
        raise RuntimeError("turn not ready (energy>=1 and hand>=1)")

    def wait_next_turn(self, off, timeout=240):
        """结束回合后，用「敌人流血结算」日志确认进入下一个玩家回合（本样本敌人必定带流血）。"""
        hit = self.wait_log_from(off, r"bleed tick dmg=", timeout)
        if not hit:
            raise RuntimeError("timeout waiting bleed tick for next turn")
        # 等手牌/能量刷新（新回合）
        deadline = time.time() + 60
        while time.time() < deadline:
            st = self.get_state()
            hand, _ = self.get_hand()
            if st["energy"] >= 1 and len(hand) >= 1:
                return st, hand
            time.sleep(1.5)
        raise RuntimeError("next turn energy/hand not ready")


def fmt_state(st):
    return f"hp={st['php']}/{st['maxhp']} block={st['block']} energy={st['energy']} form={st['form']}"


def fmt_foes(foes):
    return " ; ".join(
        f"{e['idx']}:{e['id']}[{e['name']}] {e['hp']}/{e['maxhp']} blk={e['block']} bleed={e['bleed']} "
        f"{e['move']} dmg={e['dmg']}" for e in foes["enemies"])


def main():
    ap = argparse.ArgumentParser(description="V3 多敌脚本化样本（t:enc/t:foes、AoE、影返/风铃、卑贱壁垒群体承伤）")
    ap.add_argument("--base", default="r18e-profile", help="要复制的 testenv/saves 存档（默认 r18e-profile）")
    ap.add_argument("--prefix", default="r20", help="会话/存档前缀（默认 r20）")
    ap.add_argument("--evidence", default="", help="证据目录（默认 testenv/evidence/multienemy-<时间>）")
    ap.add_argument("--keep", action="store_true", help="结束后保留容器（调试用）")
    args = ap.parse_args()
    stamp = time.strftime("%Y%m%d-%H%M%S")
    evdir = Path(args.evidence) if args.evidence else TESTENV / "evidence" / f"multienemy-{stamp}"
    sess = Session(f"{args.prefix}m", f"{args.prefix}m-profile", evdir, args.base, args.keep)
    summary = []
    checks = {}

    def check(name, cond, detail):
        checks[name] = bool(cond)
        summary.append(f"CHECK {name}: {'PASS' if cond else 'FAIL'} | {detail}")
        sess.log(f"CHECK {name}: {'PASS' if cond else 'FAIL'} | {detail}")

    try:
        rnp = sess.v2(["newprofile", args.base, sess.profile], timeout=120)
        sess.log(f"newprofile {args.base} -> {sess.profile} rc={rnp.returncode}")
        if rnp.returncode != 0:
            raise RuntimeError("newprofile failed: " + ((rnp.stdout or "") + (rnp.stderr or ""))[-500:])
        sess.log("start container ...")
        r = sess.v2(["start"], timeout=300)
        sess.log(f"start rc={r.returncode}")
        if r.returncode != 0:
            raise RuntimeError("start failed: " + ((r.stdout or "") + (r.stderr or ""))[-800:])
        ok, out = sess.cmd("press:continue", "room entered: CombatRoom", 420)
        if not ok:
            raise RuntimeError("press:continue -> CombatRoom timeout")
        st0, hand0 = sess.wait_combat_ready()
        sess.log("initial combat: " + fmt_state(st0) + " hand=" + ",".join(c for c, _ in hand0))
        summary.append("initial combat: " + st0["line"] + " hand=" + ",".join(c for c, _ in hand0))

        # ================= A. SLIMES_WEAK（3 敌） =================
        sess.log("=== A. t:enc:SLIMES_WEAK@1")
        ok, out = sess.cmd("t:enc:SLIMES_WEAK@1", "t:enc done SLIMES_WEAK", 150)
        if not ok:
            raise RuntimeError("t:enc:SLIMES_WEAK failed")
        stA0, handA0 = sess.wait_combat_ready(expected_n=3)
        foesA0 = sess.get_foes()
        sess.log("SLIMES_WEAK ready: " + fmt_state(stA0) + " hand=" + ",".join(c for c, _ in handA0))
        sess.log("SLIMES_WEAK foes: " + foesA0["raw"])
        summary.append("SLIMES_WEAK ready: " + stA0["line"])
        summary.append("SLIMES_WEAK foes: " + fmt_foes(foesA0))
        check("slimes_enter_3", foesA0["n"] == 3, f"n={foesA0['n']} incoming={foesA0['incoming']} names="
              + ",".join(e["name"] for e in foesA0["enemies"]))
        sess.shot("A-slimes-weak.png")

        # A1. UNBOUND_ROAR：AoE 6 伤害 + 自己失去 3 生命
        ok, _ = sess.cmd("give:UNBOUND_ROAR", "debug give UNBOUND_ROAR ok=True", 20)
        if not ok:
            raise RuntimeError("give UNBOUND_ROAR failed")
        off_roar = sess.log_count()
        ok, out = sess.cmd("play:UNBOUND_ROAR", r"cpldone UNBOUND_ROAR ", 120)
        if not ok:
            raise RuntimeError("play UNBOUND_ROAR failed")
        stA1 = sess.get_state()
        foesA1 = sess.get_foes()
        dmg_deltas = [a["hp"] - b["hp"] for a, b in zip(foesA0["enemies"], foesA1["enemies"])]
        roar_lines = sess.lines_from(off_roar)
        aoe_lines = [ln for ln in roar_lines if "unbound roar" in ln]
        roar_sated = sum(int(m.group(1)) for ln in roar_lines for m in [SATED_RE.search(ln)] if m)
        sess.log("after UNBOUND_ROAR: dmg_deltas=" + str(dmg_deltas) + " " + fmt_foes(foesA1))
        summary.append("after UNBOUND_ROAR: dmg_deltas=" + str(dmg_deltas) + " player=" + fmt_state(stA1)
                       + " | " + (aoe_lines[-1] if aoe_lines else ""))
        check("aoe_damage_all", all(d == 6 for d in dmg_deltas) and len(dmg_deltas) == 3,
              f"deltas={dmg_deltas} expect=[6,6,6]")
        check("unbound_roar_selfloss", (stA0["php"] - stA1["php"]) + roar_sated == 3,
              f"php {stA0['php']}->{stA1['php']} sated_heal={roar_sated} (selfloss 3)")

        # A2. BLOOD_MIST：AoE 3 流血
        ok, _ = sess.cmd("give:BLOOD_MIST", "debug give BLOOD_MIST ok=True", 20)
        if not ok:
            raise RuntimeError("give BLOOD_MIST failed")
        ok, out = sess.cmd("play:BLOOD_MIST", r"cpldone BLOOD_MIST ", 120)
        if not ok:
            raise RuntimeError("play BLOOD_MIST failed")
        foesA2 = sess.get_foes()
        bleed_deltas = [b["bleed"] - a["bleed"] for a, b in zip(foesA1["enemies"], foesA2["enemies"])]
        sess.log("after BLOOD_MIST: bleed_deltas=" + str(bleed_deltas) + " " + fmt_foes(foesA2))
        summary.append("after BLOOD_MIST: bleed_deltas=" + str(bleed_deltas) + " | " + fmt_foes(foesA2))
        check("aoe_bleed_all", all(d == 3 for d in bleed_deltas) and len(bleed_deltas) == 3,
              f"deltas={bleed_deltas} expect=[3,3,3]")

        # A3. 影返目标 + 风铃同回合 1 次
        sess.cmd("energy:9", "debug energy=9", 20)
        ok, _ = sess.cmd("t:forcedodge:on", "t:forcedodge force=True never=False", 20)
        if not ok:
            raise RuntimeError("t:forcedodge:on failed")
        ok, _ = sess.cmd("relic:afterimage_chime", "afterimage chime granted", 30)
        if not ok:
            raise RuntimeError("grant afterimage chime failed")
        for i in (1, 2):
            ok, _ = sess.cmd("give:DODGE_RETORT", "debug give DODGE_RETORT ok=True", 20)
            if not ok:
                raise RuntimeError("give DODGE_RETORT failed")
            ok, out = sess.cmd("play:DODGE_RETORT", r"cpldone DODGE_RETORT ", 120)
            if not ok:
                raise RuntimeError("play DODGE_RETORT failed")
        pwA = sess.get_powers_line()
        mret = re.search(r"DODGE_RETORT_POWER=(\d+)", pwA)
        retort_amt = int(mret.group(1)) if mret else 0
        sess.log("retort layers: " + pwA[:500])
        summary.append("retort layers: " + (pwA[:500] if pwA else "?"))
        check("retort_layers_6", retort_amt == 6, f"layers={retort_amt}")

        foesA3 = sess.get_foes()
        off = sess.log_count()
        ok, _ = sess.cmd("hurt:10", "dodge retort [0-9]+ -> ", 60)
        if not ok:
            raise RuntimeError("hurt#1 failed")
        hit = sess.wait_log_from(off, r"afterimage chime draw done=True", 60)
        if not hit:
            sess.log("WARN chime draw not seen after hurt#1")
        chime_seen = hit is not None
        for i in range(2, 5):
            ok, out = sess.cmd("hurt:10", "dodge retort [0-9]+ -> ", 60)
            if not ok:
                sess.log(f"WARN hurt#{i} retort not seen")
        # 统计 off 之后的全部 retort/风铃行（4 次 hurt；同一目标可被多次命中，不做去重）
        all_retort_lines = [ln for ln in sess.lines_from(off) if "dodge retort " in ln]
        parsed_retorts = []
        for ln in all_retort_lines:
            m = RETORT_RE.search(ln)
            if m:
                parsed_retorts.append((int(m.group(1)), m.group(2).strip()))
        all_chime_lines = [ln for ln in sess.lines_from(off) if "afterimage chime draw done=True" in ln]
        sess.log("retort lines: " + str(parsed_retorts))
        sess.log(f"chime draw done count in window={len(all_chime_lines)}")
        names = {e["name"] for e in foesA3["enemies"]}
        valid_targets = all(t in names for _, t in parsed_retorts) and len(parsed_retorts) > 0
        distinct = sorted(set(t for _, t in parsed_retorts))
        summary.append("hurt x4 retorts: " + "; ".join(f"{a}->{t}" for a, t in parsed_retorts)
                       + f" | chime_draws={len(all_chime_lines)} valid_targets={valid_targets} distinct={distinct}")
        check("retort_4x6_valid_targets", len(parsed_retorts) == 4 and all(a == 6 for a, _ in parsed_retorts)
              and valid_targets, f"retorts={parsed_retorts} names={sorted(names)}")
        check("retort_no_dead_target", all(t in names for _, t in parsed_retorts),
              "targets must be alive slime names")
        check("chime_once_same_turn", len(all_chime_lines) == 1 and chime_seen,
              f"chime_done_count={len(all_chime_lines)} after 4 dodges")
        sess.shot("A-slimes-retort-chime.png")

        # ================= B. EXOSKELETONS_NORMAL（4 敌） =================
        sess.log("=== B. t:enc:EXOSKELETONS_NORMAL@7")
        ok, out = sess.cmd("t:enc:EXOSKELETONS_NORMAL@7", "t:enc done EXOSKELETONS_NORMAL", 150)
        if not ok:
            raise RuntimeError("t:enc:EXOSKELETONS_NORMAL failed")
        stB0, handB0 = sess.wait_combat_ready(expected_n=4)
        foesB0 = sess.get_foes()
        sess.log("EXOS ready: " + fmt_state(stB0) + " hand=" + ",".join(c for c, _ in handB0))
        sess.log("EXOS foes: " + foesB0["raw"])
        summary.append("EXOS ready: " + stB0["line"])
        summary.append("EXOS foes: " + fmt_foes(foesB0))
        check("exos_enter_4", foesB0["n"] == 4, f"n={foesB0['n']} incoming={foesB0['incoming']}")
        relicsB = sess.get_relics()
        sess.log("relics in B: " + " ".join(relicsB))
        check("chime_persists_new_combat", "AFTERIMAGE_CHIME" in relicsB, "relics=" + " ".join(relicsB))

        # 关掉闪避（排除 10~60% 概率闪避对格挡账本的干扰）
        ok, _ = sess.cmd("t:forcedodge:never", "t:forcedodge force=False never=True", 20)
        if not ok:
            raise RuntimeError("t:forcedodge:never failed")
        # 卑贱层数设为 8（<10，不触发回合末额外回合）；先读当前层数
        pwB0 = sess.get_powers_line()
        mv = re.search(r"VILE_THING_POWER=(\d+)", pwB0)
        cur_vile = int(mv.group(1)) if mv else 0
        if cur_vile != 8:
            ok, _ = sess.cmd(f"vile:{8 - cur_vile}", "debug vile .* now=8", 30)
            if not ok:
                raise RuntimeError(f"set vile 8 failed (cur={cur_vile})")
        sess.cmd("energy:3", "debug energy=3", 20)
        ok, _ = sess.cmd("give:VILE_BULWARK", "debug give VILE_BULWARK ok=True", 20)
        if not ok:
            raise RuntimeError("give VILE_BULWARK failed")
        ok, out = sess.cmd("play:VILE_BULWARK", r"cpldone VILE_BULWARK ", 120)
        if not ok:
            raise RuntimeError("play VILE_BULWARK failed")
        stB1 = sess.get_state()
        foesB1 = sess.get_foes()
        pwB1 = sess.get_powers_line()
        mv2 = re.search(r"VILE_THING_POWER=(\d+)", pwB1)
        vile_after = int(mv2.group(1)) if mv2 else -1
        sess.log(f"after VILE_BULWARK: {fmt_state(stB1)} incoming={foesB1['incoming']}")
        summary.append(f"EXOS after VILE_BULWARK(8 vile): {stB1['line']} incoming={foesB1['incoming']}")
        summary.append("EXOS after VILE_BULWARK foes: " + fmt_foes(foesB1))
        # 3.3.98（复核 A-P1 #4）：空放奖励由 3+2×费用 改为 1+费用；1 费 VILE_BULWARK 空放只 +2 挡（不再是 +5）
        check("vile8_block11", stB1["block"] == 11, f"block={stB1['block']} expect 11 (卡9+空放2)")
        check("vile_layers_unchanged", vile_after == 8, f"vile={vile_after}")
        sess.shot("B-exos-bulwark.png")

        # 结束回合：4 敌群体伤害（块 11）→ 记录替身/饱食/饥饿/高跷/HP
        offB = sess.log_count()
        ok, _ = sess.cmd("endturn", "debug endturn invoked", 20)
        if not ok:
            raise RuntimeError("endturn B1 failed")
        stB2, handB2 = sess.wait_next_turn(offB)
        linesB = sess.lines_from(offB)
        stand_sum = sum(int(m.group(1)) for ln in linesB for m in [STAND_RE.search(ln)] if m)
        sated_sum = sum(int(m.group(1)) for ln in linesB for m in [SATED_RE.search(ln)] if m)
        relic_sum = sum(int(m.group(1)) for ln in linesB for m in [RELIC_HEAL_RE.search(ln)] if m)
        hunger_loss = sum(int(m.group(2)) for ln in linesB for m in [HUNGER_RE.search(ln)] if m)
        dodge_lines = [ln for ln in linesB if DODGE_RE.search(ln)]
        inc = foesB1["incoming"]
        blk = stB1["block"]
        residual = max(0, inc - blk)
        expected_hp = stB1["php"] - residual + stand_sum + sated_sum - hunger_loss + relic_sum
        sess.log(f"group attack: incoming={inc} block={blk} residual={residual} stand={stand_sum} "
                 f"sated_heal={sated_sum} hunger_loss={hunger_loss} relic_heal={relic_sum} "
                 f"hp {stB1['php']}->{stB2['php']} expected={expected_hp} dodges={len(dodge_lines)}")
        summary.append(f"EXOS group attack: incoming={inc} block={blk} residual={residual} stand={stand_sum} "
                       f"sated_heal={sated_sum} hunger_loss={hunger_loss} relic_heal={relic_sum} "
                       f"php {stB1['php']}->{stB2['php']} expected={expected_hp} dodges={len(dodge_lines)}")
        check("group_soak_block_used", inc > 0 and blk > 0 and len(dodge_lines) == 0,
              f"incoming={inc} block={blk} dodges={len(dodge_lines)}")
        check("group_soak_hp_accounting", stB2["php"] == expected_hp,
              f"hp {stB1['php']}->{stB2['php']} expected={expected_hp} residual={residual}")
        summary.append("EXOS next turn: " + stB2["line"])

        # 新回合：强制闪避 + 2 张影返，真实 4 敌群攻 → 每次受击 1 次影返、风铃本回合仅 1 次抽牌
        ok, _ = sess.cmd("t:forcedodge:on", "t:forcedodge force=True never=False", 20)
        if not ok:
            raise RuntimeError("t:forcedodge:on B failed")
        sess.cmd("energy:3", "debug energy=3", 20)
        for i in (1, 2):
            ok, _ = sess.cmd("give:DODGE_RETORT", "debug give DODGE_RETORT ok=True", 20)
            if not ok:
                raise RuntimeError("give DODGE_RETORT B failed")
            ok, out = sess.cmd("play:DODGE_RETORT", r"cpldone DODGE_RETORT ", 120)
            if not ok:
                raise RuntimeError("play DODGE_RETORT B failed")
        pwB2 = sess.get_powers_line()
        sess.log("retort layers before group attack: " + pwB2[:500])
        if "DODGE_RETORT_POWER=6" not in pwB2:
            sess.log("WARN retort layers not 6 in B: " + pwB2[:300])
        offC = sess.log_count()
        ok, _ = sess.cmd("endturn", "debug endturn invoked", 20)
        if not ok:
            raise RuntimeError("endturn B2 failed")
        stC, handC = sess.wait_next_turn(offC, timeout=260)
        linesC = sess.lines_from(offC)
        dodgesC = [ln for ln in linesC if DODGE_RE.search(ln)]
        retortsC = []
        for ln in linesC:
            m = RETORT_RE.search(ln)
            if m:
                retortsC.append((int(m.group(1)), m.group(2).strip()))
        chimeC = [ln for ln in linesC if "afterimage chime draw done=True" in ln]
        sess.log(f"group dodge turn: dodges={len(dodgesC)} retorts={retortsC} chime_draws={len(chimeC)}")
        summary.append(f"EXOS group dodge turn: dodges={len(dodgesC)} retorts={retortsC} "
                       f"chime_draws={len(chimeC)} | next: {stC['line']}")
        check("group_dodge_triggers", len(dodgesC) >= 1, f"dodges={len(dodgesC)}")
        check("retort_per_dodge", len(retortsC) == len(dodgesC) and all(a == 6 for a, _ in retortsC),
              f"dodges={len(dodgesC)} retorts={retortsC}")
        check("chime_once_group_attack", len(chimeC) == 1, f"chime_draws={len(chimeC)}")
        sess.shot("B-exos-group-dodge.png")
        summary.append("EXOS after group dodge: enemies=" + fmt_foes(sess.get_foes()))

        # ================= C. SLIMES_WEAK（3 敌）：均形态收获 AoE（4 轮 × 全员） =================
        sess.log("=== C. t:enc:SLIMES_WEAK@1 + 均形态 HARVEST")
        ok, out = sess.cmd("t:enc:SLIMES_WEAK@1", "t:enc done SLIMES_WEAK", 150)
        if not ok:
            raise RuntimeError("t:enc:SLIMES_WEAK (C) failed")
        stC0, handC0 = sess.wait_combat_ready(expected_n=3)
        foesC0 = sess.get_foes()
        sess.log("C SLIMES ready: " + fmt_state(stC0) + " hand=" + ",".join(c for c, _ in handC0))
        sess.log("C SLIMES foes: " + foesC0["raw"])
        summary.append("C SLIMES ready: " + stC0["line"])
        summary.append("C SLIMES foes before: " + fmt_foes(foesC0))
        check("c_slimes_enter_3", foesC0["n"] == 3, f"n={foesC0['n']}")
        # 预设均形态计数 1/1（hunger=100 + 自动发 CHILDHOOD_END）；先确保形态为 Normal 才会发牌
        ok, _ = sess.cmd("normal", "debug normal form=Normal", 30)
        if not ok:
            raise RuntimeError("preset normal failed")
        ok, out = sess.cmd("balance", "form preset balance", 30)
        if not ok:
            raise RuntimeError("preset balance failed")
        off_ev = sess.log_count()
        ok, out = sess.cmd("play:CHILDHOOD_END", r"cpldone CHILDHOOD_END ", 120)
        if not ok:
            raise RuntimeError("play CHILDHOOD_END failed")
        hit = sess.wait_log_from(off_ev, r"reddraw done:", 60)
        sess.log("C reddraw: " + (hit or "TIMEOUT"))
        stC1 = sess.get_state()
        sess.log("C after evolve: " + stC1["line"])
        check("c_form_balance", stC1["form"] == "RedGod" and stC1["atk"] == 1 and stC1["def"] == 1,
              f"form={stC1['form']} atk={stC1['atk']} def={stC1['def']}")
        ok, out = sess.cmd("harvest", "granted HARVEST reap=100", 30)
        if not ok:
            raise RuntimeError("grant HARVEST failed")
        time.sleep(0.6)
        offH = sess.log_count()
        ok, out = sess.cmd("play:HARVEST", r"cpldone HARVEST ", 150)
        if not ok:
            raise RuntimeError("play HARVEST (C) failed")
        foesC1 = sess.get_foes()
        stC2 = sess.get_state()
        linesC = sess.lines_from(offH)
        hitfx = [ln for ln in linesC if "harvest hit fx" in ln]
        bal_line = next((ln for ln in linesC if "harvest balance per=" in ln), "")
        sess.log(f"C after HARVEST: {fmt_state(stC2)} hitfx={len(hitfx)}")
        sess.log("C HARVEST formula: " + bal_line)
        summary.append("C after HARVEST: " + stC2["line"])
        summary.append("C HARVEST formula: " + bal_line)
        summary.append("C SLIMES foes after: " + fmt_foes(foesC1))
        deltas = [a["hp"] - b["hp"] for a, b in zip(foesC0["enemies"], foesC1["enemies"])]
        sess.log("C AoE hp deltas=" + str(deltas))
        summary.append("C AoE hp deltas=" + str(deltas) + " hitfx=" + str(len(hitfx)))
        check("c_balance_harvest_aoe_all3", len(deltas) == 3 and all(d > 0 for d in deltas),
              f"deltas={deltas} (expect all > 0)")
        check("c_balance_harvest_4rounds_x3", len(hitfx) == 12,
              f"hitfx={len(hitfx)} expect 12 (4 rounds x 3 enemies)")
        mb = re.search(r"harvest balance per=(\d+) base=(\d+) perBase=(\d+) perBonus=(\d+) perHp=(\d+) "
                       r"grow=(\d+) atk=(\d+) def=(\d+) rounds=(\d+)", bal_line)
        if mb:
            per, base, pbase, pbonus, php, grow, atk, dfn, rounds = (int(x) for x in mb.groups())
            exp = max(1, pbase + pbonus + php + grow)
            check("c_balance_harvest_formula", per == exp and grow == atk + dfn and rounds == 4 and grow > 0,
                  f"per={per} expect={exp} grow={grow} atk+def={atk + dfn} rounds={rounds}")
        else:
            check("c_balance_harvest_formula", False, "no harvest balance per= log")
        sess.shot("C-balance-harvest-aoe.png")

        sess.log("done")
    except Exception as e:
        checks["exception"] = False
        sess.log(f"ERROR: {e}")
        summary.append(f"ERROR: {e}")
    finally:
        try:
            sess.v2(["evidence", str(sess.evdir)], timeout=90)
            sess.log("evidence copied -> " + str(sess.evdir))
        except Exception as e:
            sess.log("evidence copy failed: " + str(e))
        okall = bool(checks) and all(checks.values())
        summary.append("RESULT: " + ("PASS" if okall else "FAIL") + " checks=" +
                       ",".join(f"{k}={'PASS' if v else 'FAIL'}" for k, v in checks.items()))
        (sess.evdir / "summary.txt").write_text("\n".join(summary) + "\n", encoding="utf-8")
        if not sess.keep:
            try:
                r = sess.v2(["stop"], timeout=180)
                sess.log(f"stop rc={r.returncode}")
            except Exception as e:
                sess.log("stop failed: " + str(e))
        sess.runlog.close()
    okall = bool(checks) and all(checks.values())
    print("v3-multienemy: " + ("PASS" if okall else "FAIL") + " -> " + str(evdir / "summary.txt"), flush=True)
    return 0 if okall else 1


if __name__ == "__main__":
    sys.exit(main())
