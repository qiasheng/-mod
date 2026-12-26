#!/usr/bin/env python3
"""吱咿 Zhiji —— 卡图美术 V3 样本（手牌/牌库/奖励页；3.3.108 第 50 轮新增）。

在隔离无头环境（GPU `/home/firefly/zhiji-testenv-gpu` 或软件回退 `/home/firefly/zhiji-testenv`）里：
  1. 复制 --base 存档为独立 profile → 启动（带当前 pkg/zhiji）→ 真实鼠标点「继续游戏」→ 进入战斗
     （zhs 下主菜单按钮是中文，`press:continue` 命中 0 个；1080p 点 (775,702)，16:10 点 (792,690)）。
  2. 用调试 `give:`/`giveup:` 把目标卡逐张放入手牌；每张：给牌前参考帧 → 给牌 → `t:hand` 断言含卡 →
     mousemove(960,360) 触发重绘 → 截图 → **新鲜帧检查**（手牌区 y 800..1080 与参考帧像素 diff > 0.5%，
     否则重试 ≤6 次）。空闲时 `import -window root` 可能拿到陈旧帧（3.3.108 首轮实测 ~10/24 张与上一张同 sha）。
  3. 可选 `--deckview`：`deckadd:` 10 张底图进主牌库 → 点右上牌组图标（默认 1080p (1783,40)，可用
     --deck-x/--deck-y 改）→ 截图；`--reward`：`win` 杀敌 → `endturn` 完成战斗 → 奖励列表 → 点卡牌奖励行
     （1080p (957,610)，16:10 (957,597)）→ 选牌页截图（随机 3 张，命中目标卡才有效）。
  4. 证据（zhiji_log/game.log/current_run.save + run.log + screenshots）写入 --evidence；
     结束时停止容器（除非 --keep，便于手动做牌库滚动/奖励页）。

已验证（3.3.108）：GPU 1080p zhs 24 张（10 底图 + 14 `_up`）122/122 checks、hand_diff 0.25–0.63；
软件 16:10 zhs 8 张 42/42 checks、hand_diff 0.31–0.63；牌库/奖励页在 1080p 手工会话验证
（`evidence/p2v-3.3.108-gpu-final/`）。`--hover` 未验证（手牌位置随张数变化，默认关闭）。

用法：
  ZHIJI_TESTENV=/home/firefly/zhiji-testenv-gpu python3 tools/v3-art-cards.py \
      --session p2v --profile p2v-profile --base w8v-profile \
      --evidence /home/firefly/zhiji-testenv-gpu/evidence/p2v-3.3.108-gpu-final
  ZHIJI_TESTENV=/home/firefly/zhiji-testenv python3 tools/v3-art-cards.py --mode sw16 \
      --session p2v1610b --profile p2v1610b-profile --base p2v1610-base \
      --pick BLOOD_MIST,DETONATE,BLOOD_FEAST,CHEW,TEAR,SLIT_THROAT
"""
import argparse
import os
import re
import subprocess
import sys
import time
from pathlib import Path
from PIL import Image, ImageChops

ROOT = Path(os.environ.get("ZHIJI_ROOT", "/home/firefly/zhiji-project"))
TESTENV = Path(os.environ.get("ZHIJI_TESTENV", "/home/firefly/zhiji-testenv-gpu"))
V2 = ROOT / "tools" / "v2.sh"

BASE_CARDS = ["BLOOD_MIST", "BLOOD_SURGE", "DETONATE", "MULTIPLY_GUEST", "ECHO_OF_BLOOD",
              "THOUSAND_BLADES", "BLOOD_FEAST", "VILE_LOOP", "GLUTTON_INSTINCT", "BLOOD_DEBT"]
UP_CARDS = ["BLOOD_FEAST", "SUMMON_GUEST", "GRAND_BANQUET", "STRENGTH_OFFERING", "CHEW",
            "SECOND_HELPING", "DETONATE", "TEAR", "THOUSAND_BLADES", "SLIT_THROAT",
            "BLOOD_SURGE", "MULTIPLY_GUEST", "VILE_LOOP", "GLUTTON_INSTINCT"]

HAND_RE = re.compile(r"\[zhiji\] t:hand(?:\s+((?:[A-Z0-9_]+\(\d+\)\s*)*))?\s*$")


class Session:
    def __init__(self, args):
        self.session = args.session
        self.profile = args.profile
        self.base = args.base
        self.evdir = Path(args.evidence)
        self.mode = args.mode
        self.keep = args.keep
        self.reward = args.reward
        self.chunk = args.chunk
        self.groups = args.groups
        self.limit = args.limit
        self.pick = [x.strip().upper() for x in args.pick.split(",") if x.strip()] if args.pick else []
        self.hover = args.hover
        self.deckview = args.deckview
        self.deck_pos = (args.deck_x, args.deck_y)
        self.hand_pos = (args.hover_x, args.hover_y)
        self.input = TESTENV / "bin" / "input.sh"
        self.checks = []
        self.evdir.mkdir(parents=True, exist_ok=True)
        self.runlog = open(self.evdir / "run.log", "a", encoding="utf-8")

    # ---- logging / checks -------------------------------------------
    def log(self, msg):
        line = f"[{time.strftime('%H:%M:%S')}] {msg}"
        print(line, flush=True)
        self.runlog.write(line + "\n")
        self.runlog.flush()

    def check(self, name, cond, detail=""):
        ok = bool(cond)
        self.checks.append((name, ok, detail))
        self.log(f"CHECK {name} {'PASS' if ok else 'FAIL'} {detail}".rstrip())
        return ok

    # ---- process helpers --------------------------------------------
    def env(self):
        e = os.environ.copy()
        e["ZHIJI_ROOT"] = str(ROOT)
        e["ZHIJI_TESTENV"] = str(TESTENV)
        e["V2_SESSION"] = self.session
        e["V2_PROFILE"] = self.profile
        if self.mode == "sw16":
            e["STS2_SCREEN"] = "1920x1200x24"
            e["V2_START_WAIT"] = "300"
        return e

    def v2(self, args, timeout=240):
        try:
            r = subprocess.run(["bash", str(V2), *args], env=self.env(), cwd=str(ROOT),
                               capture_output=True, text=True, errors="replace", timeout=timeout)
            return r
        except subprocess.TimeoutExpired as e:
            class R:
                returncode = 124
                stdout = e.stdout if isinstance(e.stdout, str) else ""
                stderr = f"timeout after {timeout}s"
            return R()

    def cmd(self, text, pat, timeout=60):
        r = self.v2(["cmd", text, pat, str(timeout)], timeout=timeout + 30)
        if r.returncode != 0:
            self.log(f"cmd {text!r} FAILED /{pat}/ :: {(r.stderr or r.stdout or '').strip()[-300:]}")
        return r.returncode == 0

    def shot(self, name):
        path = self.evdir / name
        r = self.v2(["shot", str(path)], timeout=90)
        ok = r.returncode == 0 and path.exists() and path.stat().st_size > 150_000
        self.log(f"shot {name} ok={ok} size={(path.stat().st_size if path.exists() else 0)}")
        return ok

    def shot_to(self, path):
        r = self.v2(["shot", str(path)], timeout=90)
        return r.returncode == 0 and Path(path).exists() and Path(path).stat().st_size > 150_000

    @staticmethod
    def hand_diff(a, b):
        """手牌区（y 800..1080）变化像素占比；0 表示画面未更新（陈旧帧）。"""
        try:
            ia = Image.open(a).convert("L").crop((0, 800, 1920, 1080))
            ib = Image.open(b).convert("L").crop((0, 800, 1920, 1080))
            d = ImageChops.difference(ia, ib)
            h = d.histogram()
            total = sum(h) or 1
            return sum(h[13:]) / total
        except Exception as e:
            return -1.0

    def mousemove(self, x, y):
        r = subprocess.run(["bash", str(self.input), "--session", self.session, "mousemove", str(int(x)), str(int(y))],
                           capture_output=True, text=True, timeout=30)
        return r.returncode == 0

    def click(self, x, y):
        r = subprocess.run(["bash", str(self.input), "--session", self.session,
                            "mousemove", str(int(x)), str(int(y)), "click", "1"],
                           capture_output=True, text=True, timeout=30)
        self.log(f"click {x},{y} rc={r.returncode} {(r.stderr or '').strip()[-120:]}")
        return r.returncode == 0

    def hand(self):
        """发 t:hand 命令，从命令输出（即时 stdout）解析最后一条手牌列表；失败时回退 zhiji_log。"""
        log = TESTENV / "saves" / self.profile / ".local/share/SlayTheSpire2" / "zhiji_log.txt"
        r = self.v2(["cmd", "t:hand", r"t:hand [A-Z0-9_]+\(|t:hand $", "20"], timeout=50)
        for ln in reversed((r.stdout or "").splitlines()):
            m = HAND_RE.search(ln)
            if m:
                return re.findall(r"([A-Z0-9_]+)\((\d+)\)", m.group(1) or "")
        try:
            lines = log.read_text(encoding="utf-8", errors="replace").splitlines()
        except OSError:
            return []
        for ln in reversed(lines):
            m = HAND_RE.search(ln)
            if m:
                return re.findall(r"([A-Z0-9_]+)\((\d+)\)", m.group(1) or "")
        return []

    # ---- flow --------------------------------------------------------
    def start_combat(self):
        r = self.v2(["newprofile", self.base, self.profile], timeout=240)
        self.check("newprofile", r.returncode == 0, (r.stdout or r.stderr or "").strip()[-200:])
        if r.returncode != 0:
            return False
        r = self.v2(["start"], timeout=480)
        self.check("start", r.returncode == 0, (r.stdout or r.stderr or "").strip()[-300:])
        if r.returncode != 0:
            return False
        # zhs 下主菜单按钮文本不是英文，press:continue 命中 0 个；用真实鼠标点「继续游戏」：
        # 1080p 实测 (775,702)；16:10 (1920x1200) 实测 (792,690)。
        time.sleep(2.0)
        cx, cy = (792, 690) if self.mode == "sw16" else (775, 702)
        self.click(cx, cy)
        r = self.v2(["wait", "room entered:", "240"], timeout=270)
        self.check("continue", r.returncode == 0, (r.stdout or r.stderr or "").strip()[-200:])
        if r.returncode != 0:
            return False
        # 房间日志可能只是“结算/奖励页仍在 CombatRoom”（DebugOnlyGetState 为空）：用 state 判定是否真在战斗。
        time.sleep(2.0)
        r = self.v2(["cmd", "state", "state form=", "35"], timeout=70)
        if r.returncode != 0:
            # 读档落在奖励/地图/商店页：直接 t:enc 进 SLIMES_WEAK 测试战（若在奖励页仍失败，再等下一轮处理）
            self.log("not in active combat after continue; t:enc:SLIMES_WEAK@1")
            r = self.v2(["cmd", "t:enc:SLIMES_WEAK@1", "t:enc done", "240"], timeout=300)
            self.check("t:enc", r.returncode == 0, (r.stdout or r.stderr or "").strip()[-200:])
            if r.returncode != 0:
                return False
            r = self.v2(["cmd", "", "turn start sync", "180"], timeout=210)
            self.check("turn start", r.returncode == 0, (r.stdout or r.stderr or "").strip()[-200:])
            time.sleep(2.5)
            r = self.v2(["cmd", "state", "state form=", "120"], timeout=160)
        self.check("state", r.returncode == 0, (r.stdout or "").strip()[-200:])
        if r.returncode != 0:
            return False
        # 恢复到满血，避免多回合截图期间被敌人打死
        self.cmd("heal", "debug: healed to", 30)
        time.sleep(2.5)
        return True

    def give_one(self, card, upgraded):
        if upgraded:
            return self.cmd(f"giveup:{card}", f"debug giveup {card} up=True", 40)
        return self.cmd(f"give:{card}", f"debug give {card} ok=True", 40)

    def end_turn(self, tag=""):
        ok = self.cmd("endturn", "turn start sync", 150)
        self.check(f"endturn {tag}".strip(), ok)
        time.sleep(2.0)
        self.cmd("heal", "debug: healed to", 30)
        time.sleep(1.5)
        h = self.hand()
        self.check(f"newturn hand {tag}".strip(), len(h) > 0, f"n={len(h)}")

    def run_group(self, group, cards):
        total = len(cards)
        idx = 0
        while idx < total:
            chunk = cards[idx:idx + self.chunk]
            for card in chunk:
                idx += 1
                upgraded = group == "up"
                tag = f"{group}-{idx:02d}-{card.lower()}{'-up' if upgraded else ''}"
                # 画面可能因空闲不重绘：给牌前先拍一张参考帧（鼠标移到无 tooltip 的战场中央）
                self.mousemove(960, 360)
                time.sleep(0.5)
                pre = Path("/tmp/p2v-pre.png")
                self.shot_to(pre)
                ok = self.give_one(card, upgraded)
                self.check(f"give {tag}", ok)
                time.sleep(1.0)
                hand = self.hand()
                has = any(c == card for c, _ in hand)
                self.check(f"inhand {tag}", has, f"hand={[c for c, _ in hand]}")
                # 给牌后：鼠标轻移 + 截图；若手牌区与参考帧完全相同（陈旧帧），最多重试 6 次
                fresh = False
                diff = 0.0
                for attempt in range(6):
                    self.mousemove(960 + (2 if attempt % 2 else -2), 360 + (attempt % 3))
                    time.sleep(0.6)
                    self.shot(tag + ".png")
                    diff = self.hand_diff(pre, self.evdir / (tag + ".png"))
                    self.log(f"fresh {tag} attempt={attempt} hand_diff={diff:.4f}")
                    if diff > 0.005:
                        fresh = True
                        break
                    time.sleep(0.8)
                self.check(f"fresh {tag}", fresh, f"hand_diff={diff:.4f}")
                if self.hover:
                    self.mousemove(*self.hand_pos)
                    time.sleep(1.1)
                    self.shot(tag + "-hover.png")
                    self.mousemove(40, 500)
                    time.sleep(0.4)
            if idx < total:
                self.end_turn(f"@{idx}")
        return True

    def reward_shot(self):
        # 结束战斗进奖励页（zhs 下按钮文本是中文，press:add 不适用；只截奖励列表 + 尝试真实鼠标点卡牌奖励行）
        r = self.v2(["cmd", "win", "debug: win", "60"], timeout=90)
        self.log(f"win ok={r.returncode == 0}")
        time.sleep(3.0)
        # win 后战斗停在 ending（t:foes n=0 ending=True），需 endturn 才结算到奖励页（3.3.108 实测）
        r = self.v2(["cmd", "endturn", "debug endturn invoked", "30"], timeout=60)
        self.log(f"endturn after win ok={r.returncode == 0}")
        time.sleep(6.0)
        self.shot("reward-list.png")
        # 奖励列表第三行（卡牌奖励）：1080p 实测 (957,610)；16:10 约 (957,597)
        rx, ry = (957, 597) if self.mode == "sw16" else (957, 610)
        self.click(rx, ry)
        time.sleep(2.5)
        self.shot("reward-choose.png")

    def deck_view_shot(self):
        """把 10 张 base 卡加进主牌库后按 D 打开牌组网格（若是战斗中 D 不生效，则尝试点右上牌组图标）。"""
        okn = 0
        for card in BASE_CARDS:
            if self.cmd(f"deckadd:{card}", f"deckadd {card} ok=True", 40):
                okn += 1
            time.sleep(0.25)
        self.check("deckadd base 10", okn == len(BASE_CARDS), f"{okn}/{len(BASE_CARDS)}")
        time.sleep(0.8)
        # 战斗中 key d 不生效（3.3.108 实测）；点右上牌组图标（1080p (1783,40)）
        self.click(*self.deck_pos)
        time.sleep(1.5)
        self.mousemove(960, 360)
        time.sleep(0.6)
        self.shot("deck-view.png")
        subprocess.run(["bash", str(self.input), "--session", self.session, "key", "Escape"],
                       capture_output=True, timeout=30)
        time.sleep(1.0)
        self.shot("deck-closed.png")

    def run(self):
        self.evdir.mkdir(parents=True, exist_ok=True)
        ok = False
        try:
            self.log(f"=== session={self.session} profile={self.profile} base={self.base} mode={self.mode} env={TESTENV} ===")
            ok = self.start_combat()
            if ok:
                for group, cards in (("base", BASE_CARDS), ("up", UP_CARDS)):
                    if group not in self.groups and "both" not in self.groups:
                        continue
                    if self.limit > 0:
                        cards = cards[:self.limit]
                    if self.pick:
                        cards = [c for c in cards if c in self.pick]
                    self.log(f"group {group}: {len(cards)} cards")
                    self.run_group(group, cards)
                    if group == "base" and ("up" in self.groups or "both" in self.groups):
                        self.end_turn("group-boundary")
                if self.deckview:
                    self.deck_view_shot()
                if self.reward:
                    self.reward_shot()
            self.v2(["evidence", str(self.evdir)], timeout=60)
            return ok
        finally:
            if not self.keep:
                self.v2(["stop"], timeout=120)
                self.log("session stopped")
            n_ok = sum(1 for _, o, _ in self.checks if o)
            self.log(f"RESULT {'PASS' if all(o for _, o, _ in self.checks) and self.checks else 'FAIL'} checks={len(self.checks)} pass={n_ok}")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--session", default="p2v")
    ap.add_argument("--profile", default="")
    ap.add_argument("--base", default="w8v-profile")
    ap.add_argument("--evidence", default="")
    ap.add_argument("--mode", choices=["gpu", "sw16"], default="gpu")
    ap.add_argument("--chunk", type=int, default=1)
    ap.add_argument("--groups", nargs="+", default=["both"], choices=["base", "up", "both"])
    ap.add_argument("--limit", type=int, default=0, help="each group limits to first N cards (0=all)")
    ap.add_argument("--pick", default="", help="comma-separated card IDs to restrict to (both groups)")
    ap.add_argument("--hover", action="store_true")
    ap.add_argument("--deckview", action="store_true")
    ap.add_argument("--deck-x", type=int, default=1783)
    ap.add_argument("--deck-y", type=int, default=40)
    ap.add_argument("--hover-x", type=int, default=1140)
    ap.add_argument("--hover-y", type=int, default=960)
    ap.add_argument("--reward", action="store_true")
    ap.add_argument("--keep", action="store_true")
    a = ap.parse_args()
    if not a.profile:
        a.profile = a.session + "-profile"
    if not a.evidence:
        a.evidence = str(TESTENV / "evidence" / f"{a.session}-3.3.108-{a.mode}")
    s = Session(a)
    ok = s.run()
    sys.exit(0 if ok and all(o for _, o, _ in s.checks) else 1)


if __name__ == "__main__":
    main()
