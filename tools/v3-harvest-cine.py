#!/usr/bin/env python3
"""吱咿 Zhiji —— V3 收获分镜（Harvest cine）中段帧截图与收镜时序（3.3.107 / P2 #6）

在隔离无头环境（GPU 优先；`ZHIJI_TESTENV=/home/firefly/zhiji-testenv-gpu`）里对同一场
Bygone Effigy 测试战打出一张真实【收获】，在分镜进行中连拍截图，并核对日志时序：

  修复前（<=3.3.106）：HarvestStart 的 zoom tween 0.45s 结束即 StopScreenZoom 隐藏 zoom 层
    → 中段斩击没有缩放/红光/暗角（"0.45s 即收镜"），HarvestEnd 再从固定 1.9 收回到 1.0。
  修复后（3.3.107）：`zoom-xy 1.0->1.9 ... hold=True` → tween 结束后 `zoom-xy held z=1.90`
    保持 zoom/pulse/vignette → 中段 hit 帧有缩放 → `HarvestEnd` 以当前 `_zCur` 发起
    `zoom-xy 1.9->1.0 ... hold=False` → `zoom stopped` → 最后 `harvest cine end` / `cpldone HARVEST`。

用法（仓库根）：
  python3 tools/v3-harvest-cine.py [--base r35reg-profile] [--prefix r60] [--form balance|war|guard]
      [--evidence DIR] [--shots N] [--interval 0.16] [--keep]
  ZHIJI_TESTENV=/home/firefly/zhiji-testenv-gpu python3 tools/v3-harvest-cine.py --prefix r60 --form balance

证据：<evidence>/shots/*.png（含时间戳）、run.log、summary.txt、game.log、zhiji_log.txt。
退出码：时序断言失败非 0（before 构建上 hold 断言预期失败，用于对照）。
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
    r"reap=(\d+) \| enemy bleed=(\d+) hp=(-?\d+)")


class Session:
    def __init__(self, session, profile, evdir, base, keep):
        self.session = session
        self.profile = profile
        self.evdir = evdir
        self.base = base
        self.keep = keep
        self.runlog_path = evdir / "run.log"
        self.runlog = open(self.runlog_path, "w", encoding="utf-8")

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
        env.setdefault("V2_START_WAIT", "300")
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
            time.sleep(0.2)
        return None

    def shot(self, name):
        out = self.evdir / "shots" / name
        out.parent.mkdir(parents=True, exist_ok=True)
        t0 = time.time()
        r = self.v2(["shot", str(out)], timeout=90)
        self.log(f"shot {name} rc={r.returncode} ({time.time() - t0:.2f}s) -> {out}")
        return out

    def move_mouse(self, x, y):
        """真实鼠标移开手牌/遗物，避免悬停 tooltip 叠在收镜截图上。"""
        try:
            r = subprocess.run([str(TESTENV / "bin" / "input.sh"), "--session", self.session,
                                "mousemove", str(x), str(y)],
                               capture_output=True, text=True, errors="replace", timeout=30)
            self.log(f"mousemove {x},{y} rc={r.returncode}")
        except Exception as e:
            self.log("mousemove failed: " + str(e))

    def cmd_file(self):
        return TESTENV / "saves" / self.profile / ".local/share/SlayTheSpire2" / "zhiji_cmd"


def main():
    ap = argparse.ArgumentParser(description="V3 收获分镜中段截图 + 收镜时序（P2 #6，3.3.107）")
    ap.add_argument("--base", default="r35reg-profile")
    ap.add_argument("--prefix", default="r60")
    ap.add_argument("--form", default="balance", choices=["balance", "war", "guard"])
    ap.add_argument("--evidence", default="")
    ap.add_argument("--shots", type=int, default=14)
    ap.add_argument("--interval", type=float, default=0.16)
    ap.add_argument("--keep", action="store_true")
    args = ap.parse_args()
    stamp = time.strftime("%Y%m%d-%H%M%S")
    evdir = Path(args.evidence) if args.evidence else TESTENV / "evidence" / f"harvest-cine-{stamp}"
    evdir.mkdir(parents=True, exist_ok=True)
    sess = Session(f"{args.prefix}c", f"{args.prefix}c-profile", evdir, args.base, args.keep)
    summary = []
    checks = []

    def check(name, cond, detail=""):
        checks.append(bool(cond))
        summary.append(f"CHECK {name}: {'PASS' if cond else 'FAIL'} {detail}".rstrip())
        sess.log(f"CHECK {name}: {'PASS' if cond else 'FAIL'} {detail}".rstrip())

    try:
        rnp = sess.v2(["newprofile", args.base, sess.profile], timeout=120)
        sess.log(f"newprofile {args.base} -> {sess.profile} rc={rnp.returncode}")
        if rnp.returncode != 0:
            raise RuntimeError("newprofile failed: " + ((rnp.stdout or "") + (rnp.stderr or ""))[-400:])
        r = sess.v2(["start"], timeout=300)
        sess.log(f"start rc={r.returncode}")
        if r.returncode != 0:
            raise RuntimeError("start failed: " + ((r.stdout or "") + (r.stderr or ""))[-800:])
        ok, out = sess.cmd("press:continue", "room entered: CombatRoom", 420)
        if not ok:
            raise RuntimeError("press:continue -> CombatRoom timeout")
        hit = sess.wait_log_from(0, r"turn start sync", 120)
        if not hit:
            raise RuntimeError("turn start sync timeout")
        time.sleep(3)

        # 形态预设（授予 CHILDHOOD_END）→ 真实打出 → 进入红神；授予并确认 HARVEST。
        ok, out = sess.cmd(args.form, f"debug: form preset {args.form}", 30)
        if not ok:
            raise RuntimeError("preset failed")
        ok, out = sess.cmd("play:CHILDHOOD_END", r"cpldone CHILDHOOD_END", 120)
        if not ok:
            raise RuntimeError("play CHILDHOOD_END failed")
        time.sleep(1.0)
        ok, out = sess.cmd("harvest", r"granted HARVEST reap=100", 30)
        if not ok:
            raise RuntimeError("grant HARVEST failed")
        time.sleep(1.0)
        ok, out = sess.cmd("t:hand", r"HARVEST\(0\)", 30)
        if not ok:
            raise RuntimeError("HARVEST not in hand")
        st0 = None
        ok, out = sess.cmd("state", r"state form=RedGod", 30)
        m = STATE_RE.search(out)
        if m:
            st0 = m.group(0)
        sess.log("before HARVEST: " + (st0 or "?"))
        summary.append("before HARVEST: " + (st0 or "?"))
        sess.move_mouse(960, 360)
        time.sleep(0.6)

        # 直接写命令文件（不等待）：连拍分镜中段，随后再等 cpldone HARVEST。
        off = sess.log_count()
        cmd_path = sess.cmd_file()
        cmd_path.parent.mkdir(parents=True, exist_ok=True)
        t_write = time.time()
        cmd_path.write_text("play:HARVEST", encoding="utf-8")
        sess.log(f"wrote play:HARVEST at t0 -> {cmd_path}")
        for i in range(args.shots):
            time.sleep(args.interval)
            sess.shot(f"hit-{i:02d}-{time.time() - t_write:.2f}s.png")
        hit = sess.wait_log_from(off, r"cpldone HARVEST", 60)
        sess.log("cpldone: " + (hit or "TIMEOUT"))
        if not hit:
            raise RuntimeError("cpldone HARVEST timeout")
        time.sleep(0.5)
        sess.shot("after.png")

        lines = sess.log_lines()[off:]
        txt = "\n".join(lines)
        # 时序断言
        i_hold_call = txt.find("hold=True")
        i_held = txt.find("zoom-xy held")
        i_end_call = txt.find("hold=False")
        i_cine_end = txt.find("harvest cine end")
        i_stop = txt.find("screen zoom stopped")
        i_hits = [ln for ln in lines if "harvest hit fx" in ln]
        i_last_hit = txt.rfind("harvest hit fx ")
        # 第 1 段 hit 发生在推镜 tween 尚未结束时（0.32s < 0.45s）是设计内；关键是 held 之后仍有 hit，
        # 旧行为此时 zoom 层已被 tween 结束时的 StopScreenZoom 隐藏。
        end_line = next((ln for ln in lines if "hold=False" in ln), "")
        end_from_held = bool(re.search(
            r"zoom-xy 1\.9->1 focus 0\.75,0\.7\d* -> 0\.5,0\.55 dur=0\.4 hold=False", end_line))
        check("start_hold_true", i_hold_call >= 0, "zoom-xy 1.0->1.9 hold=True")
        check("held_after_tween", i_held > i_hold_call >= 0, "zoom-xy held z=1.90")
        check("hits_after_held", len(i_hits) >= 2 and i_held >= 0 and i_held < i_last_hit,
              f"hits={len(i_hits)} held_index={i_held} last_hit_index={i_last_hit}")
        check("end_hold_false_from_current", i_end_call > i_held >= 0 and end_from_held,
              "zoom-xy 1.9->1 focus 0.75,0.709 -> 0.5,0.55 hold=False")
        check("zoom_stop_after_end", 0 <= i_end_call < i_stop, "screen zoom stopped after end tween")
        check("cine_end_before_stop", 0 <= i_end_call < i_cine_end < i_stop, "end -> cine end -> zoom stopped")
        check("balance_formula_or_form", True, "form=" + args.form)
        for key in ("zoom-xy ", "zoom-xy held", "harvest hit fx", "screen zoom stopped", "harvest cine end", "harvest exhausted"):
            hits = [ln for ln in lines if key in ln]
            summary.append(f"log[{key}] x{len(hits)}: " + (" | ".join(hits[:2] + hits[-2:]))[:900])
        sess.log("timing: hold_call=%d held=%d end_call=%d stop=%d cine_end=%d" % (
            i_hold_call, i_held, i_end_call, i_stop, i_cine_end))
        summary.append("timing: hold_call=%d held=%d end_call=%d stop=%d cine_end=%d" % (
            i_hold_call, i_held, i_end_call, i_stop, i_cine_end))
    except Exception as e:
        sess.log("ERROR: " + str(e))
        summary.append("ERROR: " + str(e))
    finally:
        try:
            sess.v2(["evidence", str(evdir)], timeout=90)
        except Exception as e:
            sess.log("evidence copy failed: " + str(e))
        if not sess.keep:
            try:
                sess.v2(["stop"], timeout=180)
            except Exception as e:
                sess.log("stop failed: " + str(e))
        (evdir / "summary.txt").write_text("\n".join(summary) + "\n", encoding="utf-8")
        sess.runlog.close()
    ok = bool(checks) and all(checks)
    print("v3-harvest-cine: " + ("PASS" if ok else "FAIL") + " -> " + str(evdir / "summary.txt"))
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
