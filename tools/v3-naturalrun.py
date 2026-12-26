#!/usr/bin/env python3
"""吱咿 Zhiji —— V3 自然整局样本（引擎 AutoSlayer，主菜单自然开局）

在隔离测试环境（优先 GPU 无头环境 `/home/firefly/zhiji-testenv-gpu`，可用 ZHIJI_TESTENV 指定）
里用游戏自带的 AutoSlayer 从主菜单自然选人（ZHIJI）→ 自然地图/战斗/奖励/事件/商店/休息 →
三幕跑完（或失败/超时），全程不用 `t:enc`/`give`/`play`/`state` 等调试注入。用途：

  * §18.5-4 / 自然奖励池 / 事件链 / 商店 / 药水掉落等「真实跑团流程」的 V3 证据；
  * 采集 AutoSlay 的 autoslay.log、zhiji_log、game.log、current_run.save 快照、通关 history；
  * 自动生成 summary（房间、事件选项、奖励选牌、自制药水获取/使用、错误扫描）。

重要前提（3.3.91，R39-01/R39-02）：
  * v0.115.0 的 AutoSlayer.Start 为 4 参数（seed, mode, logFile, showPopups）；mod 的
    `t:autoslay:<seed>` 已按参数名反射适配，支持自定义种子。
  * AutoSlayer 在开局后只等 10s 就要 CurrentRoom 已分配；冷启动时 `LoadRunAssets("characters=ZHIJI")`
    在慢环境/软件渲染下可能超过 10s，导致 `Room type not assigned`。本工具先等
    `Preloading 'Common' Complete`，再发 `t:preloadzhiji` 预载角色运行资源，然后才 `t:autoslay`。
  * 复制/使用的基础存档不要带 `zhiji_debug`（否则敌人血量 ×`zhiji_hpmult`，不是自然跑团）；
    本工具会删除这两份调试文件。
  * AutoSlayer 会在战斗中给自己 +999 Plating、第 3 回合起每回合 +200 力量（引擎自带测试用增益），
    因此**战斗胜负/伤害数据不代表真实平衡**；本工具的价值在自然流程、奖励/事件/商店/药水/选牌样本。
    同一次只允许一个 GPU 会话（由 GPU 环境 start.sh 强制），本工具串行执行并在结束时 stop。

用法（先构建并同步 pkg/zhiji/zhiji.dll）：
  python3 tools/v3-naturalrun.py --session r35nat2 --base mod-ready --seed zhiji_nat36 \
      --evidence /home/firefly/zhiji-testenv-gpu/evidence/r35nat2-natural
  # 软件环境：ZHIJI_TESTENV=/home/firefly/zhiji-testenv python3 tools/v3-naturalrun.py ...
  可选：--profile <名字> --cpus 2 --memory 6g --fps 30 --budget 1800 --keep --no-stop

退出码：0 表示成功启动并采集到证据（即使 AutoSlayer 失败/超时也算证据）；1 表示环境/启动失败。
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


def default_testenv() -> Path:
    env = os.environ.get("ZHIJI_TESTENV")
    if env:
        return Path(env)
    gpu = Path("/home/firefly/zhiji-testenv-gpu")
    if (gpu / "bin" / "start.sh").exists():
        return gpu
    return Path("/home/firefly/zhiji-testenv")


OWN_POTIONS = {"PULSE_DEW", "BLEED_FLASK", "VILE_BREW", "CRIMSON_FEAST"}


def p(msg: str):
    print(msg, flush=True)


def own_card_ids() -> set:
    """从 src/Cards.cs 的 `class X : ...` 提取自有卡牌 ID（ID 即类名大写）。"""
    ids = set()
    try:
        text = (ROOT / "src" / "Cards.cs").read_text(encoding="utf-8")
        for m in re.finditer(r"\bclass\s+([A-Za-z_][A-Za-z0-9_]*)\s*:", text):
            ids.add(re.sub(r"(?<!^)([A-Z])", r"_\1", m.group(1)).upper())
    except Exception:
        pass
    return ids


class Runner:
    def __init__(self, a):
        self.a = a
        self.testenv = default_testenv()
        self.session = a.session
        self.profile_name = a.profile or f"{a.session}-profile"
        self.profile = self.testenv / "saves" / self.profile_name
        self.run_dir = self.testenv / "runs" / self.session
        self.gamelog = self.run_dir / "work" / "game.log"
        self.autoslay_log = self.profile / ".local" / "share" / "SlayTheSpire2" / "autoslay.log"
        self.zhiji_log = self.profile / ".local" / "share" / "SlayTheSpire2" / "zhiji_log.txt"
        self.cmd_file = self.profile / ".local" / "share" / "SlayTheSpire2" / "zhiji_cmd"
        self.ev = Path(a.evidence) if a.evidence else (self.testenv / "evidence" / f"{a.session}-natural")
        self.env_kind = "gpu" if "gpu" in self.testenv.name else "software"
        self.cname_prefix = "sts2-gpu-" if self.env_kind == "gpu" else "sts2-headless-"
        self.cname = self.cname_prefix + self.session
        self.checks = []
        self.runlog = None

    # ---------- logging / checks ----------
    def log(self, msg):
        line = f"[{time.strftime('%H:%M:%S')}] {msg}"
        p(line)
        if self.runlog:
            self.runlog.write(line + "\n")
            self.runlog.flush()

    def check(self, name, cond, detail=""):
        ok = bool(cond)
        self.checks.append((name, ok, str(detail)))
        self.log(f"CHECK {name} {'PASS' if ok else 'FAIL'} {detail}".rstrip())
        return ok

    # ---------- shell ----------
    def sh(self, argv, timeout=120, env_extra=None):
        env = os.environ.copy()
        env["ZHIJI_TESTENV"] = str(self.testenv)
        env["ZHIJI_ROOT"] = str(ROOT)
        if env_extra:
            env.update(env_extra)
        try:
            r = subprocess.run(argv, cwd=str(self.testenv), env=env, capture_output=True,
                               text=True, errors="replace", timeout=timeout)
            return r.returncode, (r.stdout or "") + (r.stderr or "")
        except subprocess.TimeoutExpired as e:
            out = (e.stdout or "") if isinstance(e.stdout, str) else ""
            return 124, out + f"\n[timeout {timeout}s]"

    def wait_file(self, path: Path, pattern: str, timeout: int, from_pos: int = 0):
        """等待文件中出现匹配（从第 from_pos 行起），返回 (ok, 匹配行, 文件当前行数)。"""
        rx = re.compile(pattern)
        end = time.time() + timeout
        last_lines = 0
        while time.time() < end:
            try:
                lines = path.read_text(encoding="utf-8", errors="replace").splitlines()
            except Exception:
                lines = []
            last_lines = len(lines)
            for ln in lines[from_pos:]:
                if rx.search(ln):
                    return True, ln, last_lines
            time.sleep(0.25)
        return False, "", last_lines

    def line_count(self, path: Path) -> int:
        try:
            return len(path.read_text(encoding="utf-8", errors="replace").splitlines())
        except Exception:
            return 0

    def send_cmd(self, text: str, wait_pattern: str, timeout: int = 30):
        pos = self.line_count(self.gamelog)
        try:
            self.cmd_file.write_text(text)
        except Exception as e:
            self.log(f"cmd write fail {e}")
            return False, ""
        ok, ln, _ = self.wait_file(self.gamelog, wait_pattern, timeout, pos)
        self.log(f"cmd {text!r} /{wait_pattern}/ -> {'OK' if ok else 'FAIL'} {ln[:200] if ok else ''}")
        return ok, ln

    def container_running(self) -> bool:
        rc, out = self.sh(["podman", "ps", "--filter", f"name={self.cname}", "--format", "{{.Names}}"], 30)
        return self.cname in (out or "")

    # ---------- main ----------
    def run(self):
        self.ev.mkdir(parents=True, exist_ok=True)
        self.runlog = open(self.ev / "run.log", "w", encoding="utf-8")
        start = time.time()
        self.log(f"testenv={self.testenv} kind={self.env_kind} session={self.session} profile={self.profile_name}")
        self.log(f"evidence={self.ev}")

        # 0. 版本/构建信息
        dll = ROOT / "pkg" / "zhiji" / "zhiji.dll"
        rc, out = self.sh(["sha256sum", str(dll)], 30)
        self.log("dll: " + out.strip())
        (self.ev / "dll.sha256").write_text(out, encoding="utf-8")

        # 1. 串行/重复保护
        rc, out = self.sh(["podman", "ps", "--filter", f"name={self.cname_prefix}", "--format", "{{.Names}}\t{{.Status}}"], 30)
        running = [ln for ln in (out or "").splitlines() if ln.strip()]
        if any("\tUp" in ln for ln in running):
            self.log("another session of this env is already running: " + str(running))
            return False
        rc, out = self.sh(["podman", "ps", "-a", "--filter", f"name={self.cname}", "--format", "{{.Names}}"], 30)
        if self.cname in (out or ""):
            self.sh(["bin/stop.sh", "--session", self.session], 120)

        # 2. 复制干净存档（去掉存档内 current_run 与调试血量文件）
        base = self.testenv / "saves" / self.a.base
        if not base.exists():
            self.log(f"base profile missing: {base}")
            return False
        if self.profile.exists():
            shutil.rmtree(self.profile)
        shutil.copytree(base, self.profile, symlinks=True)
        removed = []
        for f in self.profile.rglob("current_run.save*"):
            try:
                f.unlink()
                removed.append(str(f.relative_to(self.profile)))
            except Exception:
                pass
        for name in ("zhiji_debug", "zhiji_hpmult", "autoslay.log"):
            f = self.profile / ".local" / "share" / "SlayTheSpire2" / name
            if f.exists():
                try:
                    f.unlink()
                    removed.append(name)
                except Exception:
                    pass
        for h in self.profile.rglob("history"):
            if h.is_dir():
                shutil.rmtree(h, ignore_errors=True)
                removed.append(str(h.relative_to(self.profile)))
        self.log(f"profile copied from {self.a.base}, removed {removed}")
        if not self.check("profile_clean", not any(self.profile.rglob("current_run.save*")), ""):
            return False

        # 3. 启动
        args = ["bin/start.sh", "--session", self.session, "--mod", str(ROOT / "pkg" / "zhiji"),
                "--save-dir", str(self.profile), "--cpus", str(self.a.cpus), "--memory", self.a.memory,
                "--wait", "240"]
        if self.env_kind == "gpu" and self.a.fps:
            args += ["--fps", str(self.a.fps)]
        env_extra = {}
        if self.env_kind == "software" and self.a.screen:
            env_extra["STS2_SCREEN"] = self.a.screen
        t0 = time.time()
        rc, out = self.sh(args, timeout=320, env_extra=env_extra)
        (self.ev / "start.out").write_text(out, encoding="utf-8")
        self.log(f"start rc={rc} wall={time.time()-t0:.1f}s")
        if rc != 0 or not self.gamelog.exists():
            self.log("start failed: " + out[-800:])
            return False
        self.check("started", True)

        # 4. 等 Common 预载完成（主菜单返回时 Common 预载可能仍在跑）
        ok, ln, _ = self.wait_file(self.gamelog, r"Preloading 'Common' Complete", 180)
        self.check("common_preload_done", ok, ln[-160:])
        if not ok:
            self.log("Common preload not done in 180s")
            return False

        # 5. 预载 ZHIJI 运行资源（规避 AutoSlayer 10s 房型等待）
        pos = self.line_count(self.gamelog)
        ok_cmd, _ = self.send_cmd("t:preloadzhiji", "t:preloadzhiji started", 30)
        ok_pre, ln, _ = self.wait_file(self.gamelog, r"Preloading 'characters=ZHIJI' Complete", 180, pos)
        self.check("zhiji_preload_done", ok_cmd and ok_pre, ln[-160:])
        if not (ok_cmd and ok_pre):
            return False

        # 5b. 启动钩子契约（3.3.92，红队 P1）：TryPatch* 的 ok/fail 计数；任一失败说明游戏 API 漂移，
        # 后面的自然跑团结果都不可信，直接失败退出（不再把 patch fail 排除出失败统计）。
        ok_cmd_h, ln_h = self.send_cmd("t:hooks", "t:hooks ok=", 30)
        ok_hooks = ok_cmd_h and (" fail=0" in ln_h)
        self.check("hooks_clean", ok_hooks, ln_h[-200:])
        if not ok_hooks:
            self.log("hooks check failed; aborting natural run")
            return False

        # 6. 启动 AutoSlayer（自定义种子）
        seed = self.a.seed
        pos = self.line_count(self.gamelog)
        ok_cmd, _ = self.send_cmd(f"t:autoslay:{seed}", "t:autoslay started", 30)
        self.check("autoslay_command", ok_cmd, "")
        if not ok_cmd:
            self.log("autoslay command failed")
            return False
        ok_run, ln, _ = self.wait_file(self.autoslay_log, r"Run started: .*character=CHARACTER\.ZHIJI", 120)
        self.check("autoslay_run_started", ok_run, ln[-200:])
        if not ok_run:
            # 可能还没写出 autoslay.log？读 game.log
            ok2, ln2, _ = self.wait_file(self.gamelog, r"\[AutoSlay\] Run started: .*character=CHARACTER\.ZHIJI", 60, pos)
            self.check("autoslay_run_started_gamelog", ok2, ln2[-200:])
            if not ok2:
                return False

        # 7. 监控直到 AutoSlayer 结束（RunCompleted/RunFailed/RunSummary）或预算耗尽
        deadline = time.time() + self.a.budget
        snap_dir = self.ev / "snapshots"
        snap_dir.mkdir(exist_ok=True)
        last_snap = 0.0
        last_save_mtime = 0.0
        result = ""
        while time.time() < deadline:
            text = ""
            try:
                text = self.autoslay_log.read_text(encoding="utf-8", errors="replace")
            except Exception:
                pass
            if "Run completed successfully" in text:
                result = "victory/completed"
                break
            if "Run failed with seed=" in text:
                result = "failed"
                break
            if "Run summary: outcome=" in text:
                result = "summary"
                break
            if not self.container_running():
                result = "container_exited"
                break
            # 每 20s 快照 current_run.save（用于失败/超时样本的牌组/遗物）
            now = time.time()
            if now - last_snap >= 20:
                saves = list(self.profile.rglob("current_run.save"))
                if saves:
                    try:
                        mt = saves[0].stat().st_mtime
                        if mt != last_save_mtime:
                            last_save_mtime = mt
                            shutil.copy2(saves[0], snap_dir / f"current_run-{time.strftime('%H%M%S')}.save")
                            (snap_dir / "latest.save").write_bytes(saves[0].read_bytes())
                    except Exception:
                        pass
                last_snap = now
            time.sleep(2)
        if not result:
            result = "budget_timeout"
        self.log(f"monitor result={result} elapsed={time.time()-start:.0f}s")
        self.check("autoslay_finished", result in ("victory/completed", "failed", "container_exited", "summary"), result)

        # 等游戏自行退出（AutoSlayer 结束会 QuitGame；给 20s）
        for _ in range(40):
            if not self.container_running():
                break
            time.sleep(0.5)

        # 8. 采集证据
        for src, name in [
            (self.autoslay_log, "autoslay.log"),
            (self.zhiji_log, "zhiji_log.txt"),
            (self.gamelog, "game.log"),
            (self.run_dir / "work" / "entry.log", "entry.log"),
            (self.run_dir / "work" / "glxinfo.txt", "glxinfo.txt"),
        ]:
            try:
                if src.exists():
                    shutil.copy2(src, self.ev / name)
            except Exception as e:
                self.log(f"copy {name} fail {e}")
        saves = list(self.profile.rglob("current_run.save"))
        if saves:
            shutil.copy2(saves[0], self.ev / "current_run.save.final")
        hist_dir = None
        for h in self.profile.rglob("history"):
            if h.is_dir() and "modded" in str(h):
                hist_dir = h
                break
        if hist_dir is not None:
            for f in sorted(hist_dir.glob("*.run"))[-3:]:
                shutil.copy2(f, self.ev / ("run-history-" + f.name))
        try:
            prog = list(self.profile.rglob("progress.save"))
            if prog:
                shutil.copy2(prog[0], self.ev / "progress.save")
        except Exception:
            pass

        # 9. 结束容器（默认总是 stop；--keep 保留用于调试）
        if not self.a.keep:
            self.sh(["bin/stop.sh", "--session", self.session], 120)
        else:
            self.log("--keep: container left as-is")

        self.summary(result, seed, start)
        return True

    # ---------- summary ----------
    def summary(self, result, seed, start):
        lines = []
        lines.append("=== zhiji V3 natural run (AutoSlayer) ===")
        lines.append(f"time: {time.strftime('%Y-%m-%d %H:%M:%S')}  elapsed: {time.time()-start:.0f}s")
        lines.append(f"testenv: {self.testenv} ({self.env_kind})  session: {self.session}  seed: {seed}")
        lines.append(f"base profile: {self.a.base}  profile: {self.profile_name}")
        dll_sha = ""
        try:
            for ln in (self.ev / "dll.sha256").read_text().splitlines():
                if "pkg/zhiji/zhiji.dll" in ln:
                    dll_sha = ln.split()[0]
        except Exception:
            pass
        lines.append(f"dll sha256: {dll_sha}")
        lines.append(f"result: {result}")
        lines.append("")
        autos = ""
        try:
            autos = (self.ev / "autoslay.log").read_text(encoding="utf-8", errors="replace") if (self.ev / "autoslay.log").exists() else ""
        except Exception:
            pass
        faces = re.findall(r"Run summary: ([^\n]+)", autos)
        if faces:
            lines.append("run summary: " + faces[-1])
        rooms = re.findall(r"Entering (\w+) room \(Act (\d+), Floor (\d+)\)", autos)
        from collections import Counter
        rc = Counter(r[0] for r in rooms)
        lines.append(f"rooms: total={len(rooms)} " + " ".join(f"{k}={v}" for k, v in sorted(rc.items())))
        acts = re.findall(r"Act (\d+) entered: act=(\w+), boss=(\w+)", autos)
        lines.append("acts: " + "; ".join(f"Act{a}:{act} boss={boss}" for a, act, boss in acts))
        evs = re.findall(r"Selecting event option: (\w+) \(option: (.*?)\)", autos)
        lines.append(f"event options ({len(evs)}):")
        for e, opt in evs:
            lines.append(f"  {e}: {opt}")
        # 药水奖励行在 game.log（AutoSlay 日志只记 Using potion）
        glog_for_potion = ""
        try:
            glog_for_potion = (self.ev / "game.log").read_text(encoding="utf-8", errors="replace") if (self.ev / "game.log").exists() else ""
        except Exception:
            pass
        potion_get = re.findall(r"obtained POTION\.(\w+) from potion reward", glog_for_potion)
        potion_buy = re.findall(r"Buying NMerchantPotion", autos)
        potion_use = re.findall(r"Using potion: (\w+)", autos)
        own_get = [x for x in potion_get if x in OWN_POTIONS]
        own_use = [x for x in potion_use if x in OWN_POTIONS]
        lines.append(f"potion rewards: {potion_get}")
        lines.append(f"own potion rewards: {own_get}  shop potion buys: {len(potion_buy)}  own potion uses: {own_use}")
        rest = re.findall(r"Selecting rest site option: (\w+)", autos)
        buys = re.findall(r"Buying (\w+) \(cost: (\d+)\)", autos)
        lines.append(f"rest options: {rest}")
        lines.append(f"shop buys ({len(buys)}): " + ", ".join(f"{n}:{c}" for n, c in buys))
        # card plays
        plays = re.findall(r"Playing ([A-Z0-9_]+)", autos)
        lines.append(f"card plays: total={len(plays)} distinct={len(set(plays))} top=" +
                     ", ".join(f"{k}:{v}" for k, v in Counter(plays).most_common(12)))
        # history / card choices
        hist_files = sorted(self.ev.glob("run-history-*.run"))
        if hist_files:
            try:
                d = json.loads(hist_files[-1].read_text(encoding="utf-8", errors="replace"))
                p0 = d["players"][0]
                lines.append("")
                lines.append(f"history: win={d.get('win')} was_abandoned={d.get('was_abandoned')} acts={d.get('acts')} run_time={d.get('run_time')}")
                lines.append(f"final deck n={len(p0.get('deck', []))}: " + " ".join(
                    c["id"].replace("CARD.", "") + (f"+{c.get('upgrade_level')}" if c.get("upgrade_level") else "")
                    for c in p0.get("deck", [])))
                lines.append("final relics: " + " ".join(r["id"].replace("RELIC.", "") for r in p0.get("relics", [])))
                lines.append("final potions: " + str(p0.get("potions")))
                own = own_card_ids()
                offered, picked = Counter(), Counter()
                floors = 0
                for act in d.get("map_point_history") or []:
                    for room in act:
                        floors += 1
                        for ps in room.get("player_stats", []) or []:
                            for c in ps.get("card_choices") or []:
                                cid = c["card"]["id"].replace("CARD.", "")
                                offered[cid] += 1
                                if c.get("was_picked"):
                                    picked[cid] += 1
                lines.append(f"reward card choices: floors={floors} offered={sum(offered.values())} picked={sum(picked.values())}")
                lines.append("picked cards: " + ", ".join(f"{k}x{v}" for k, v in sorted(picked.items())))
                own_off = sum(v for k, v in offered.items() if k in own)
                own_pick = sum(v for k, v in picked.items() if k in own)
                lines.append(f"own cards offered/picked: {own_off}/{sum(offered.values())} offered, {own_pick}/{sum(picked.values())} picked")
                lines.append("own offers (offered/picked): " + ", ".join(
                    f"{k}:{offered[k]}/{picked[k]}" for k in sorted(offered) if k in own))
            except Exception as e:
                lines.append(f"history parse fail: {e}")
        # error scan
        glog = ""
        try:
            glog = (self.ev / "game.log").read_text(encoding="utf-8", errors="replace") if (self.ev / "game.log").exists() else ""
        except Exception:
            pass
        zlog = ""
        try:
            zlog = (self.ev / "zhiji_log.txt").read_text(encoding="utf-8", errors="replace") if (self.ev / "zhiji_log.txt").exists() else ""
        except Exception:
            pass
        lines.append("")
        lines.append(f"scan game.log: freed_NCard={glog.count('already been freed')} duplicate_card={glog.count('Tried to add duplicate card')} "
                     f"card_art_missing={glog.count('card art missing')} exception={len(re.findall(r'Exception', glog))}")
        bad_z = [ln for ln in zlog.splitlines() if re.search(r"fail|Exception|ERROR", ln) and "patch fail" not in ln]
        lines.append(f"scan zhiji_log: failish={len(bad_z)} patch_fail={zlog.count('patch fail')} "
                     f"game_patch_fail={glog.count('patch fail')}")
        for ln in bad_z[:8]:
            lines.append("  " + ln[:200])
        # checks
        lines.append("")
        for n, ok, d in self.checks:
            lines.append(f"CHECK {n} {'PASS' if ok else 'FAIL'} {d}".rstrip())
        out = "\n".join(lines) + "\n"
        (self.ev / "summary.txt").write_text(out, encoding="utf-8")
        p("\n" + out)


def main():
    ap = argparse.ArgumentParser(description="Zhiji V3 natural full run via engine AutoSlayer")
    ap.add_argument("--session", default="r35nat")
    ap.add_argument("--profile", default="")
    ap.add_argument("--base", default="")
    ap.add_argument("--seed", default="zhiji_nat35")
    ap.add_argument("--evidence", default="")
    ap.add_argument("--cpus", default="2")
    ap.add_argument("--memory", default="6g")
    ap.add_argument("--fps", default="")
    ap.add_argument("--screen", default="")
    ap.add_argument("--budget", type=int, default=1800)
    ap.add_argument("--keep", action="store_true")
    ap.add_argument("--summary-only", action="store_true", help="只根据已有 evidence 重新生成 summary.txt")
    a = ap.parse_args()
    if not a.base:
        a.base = "mod-ready" if (default_testenv() / "saves" / "mod-ready").exists() else "default"
    r = Runner(a)
    ok = False
    if a.summary_only:
        r.runlog = open(r.ev / "run.log", "a", encoding="utf-8")
        r.summary("existing-evidence", a.seed, time.time())
        r.runlog.close()
        sys.exit(0)
    try:
        ok = r.run()
    except Exception as e:
        import traceback
        traceback.print_exc()
        p(f"ERROR: {e}")
        try:
            r.sh(["bin/stop.sh", "--session", r.session], 120)
        except Exception:
            pass
    sys.exit(0 if ok else 1)


if __name__ == "__main__":
    main()
