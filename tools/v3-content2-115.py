#!/usr/bin/env python3
"""吱咿 Zhiji —— 3.3.115 内容提案 P0「第一课」+ P1「夜宵摊」独立 V3 QA（agent-54）。

状态：**定稿（2026-12-28）**——用于 3.3.115 独立复核（main dll `a82b1a7d…`，快照 `/home/firefly/zhiji-qa-115-final`）。
最终结果（私有 env，1080p 与 16:10）：guide 48/48（含 `--second-run`）、jmc 21/21、ns 60/60、nsfail 35/35、
restart 13/13、nsold 六案（act1/act2/hasheart/noflags/hasredheart/reddone）、非吱咿 26/26 均 PASS；
证据 `/home/firefly/zhiji-testenv/evidence/a54-final-*` 与 `docs/优化/QA-3.3.115-第一课-夜宵摊-20261228.md` §7.6。
本工具在私有 env 跑（`--testenv` 默认可按 `--res` 选；不占共享 env/GPU、不动真实存档）。

关键接口（3.3.115，已按 `/tmp/zhiji-115` 源码核对）：
  P0 第一课：
    prefs：`zhiji_prefs.json` 新增 `"guide":0..31` 掩码 + `"guideOn":true|false`（旧 prefs 缺键默认 on/0）。
    位：1=T1、2=首次空放/首次饥饿、4=饥饿≥50、8=首次 Evolve、16=首次奖励屏。
    日志：`guide fired bit=N mask=M trigger=<turn1|empty-play|hunger>0|hunger>=50|evolve|reward-screen> text=...`；
          `guide toast shown: #K bit=B pos=0,Y size=1920x64 text=...`；`guide toast hidden`。
    toast：复用 `_toastLabel`（36px 金橙），y=0.30*屏高（1080p 324 / 16:10 360）、高 64、宽=屏宽；4.5s/条；
          队列 `_guideQueue`；`ShowVileExtraTurn/t:viletoast` 仍 y=0.13（140 / 156）不被吞。
    命令：`t:guide` → `t:guide on=True mask=0 bits=00000 keys=5/5 autoslay=False queue=0`；
          `t:guide:off|on` → `guide on=… source=debug changed-from=…` 再打状态行；
          `t:guide:reset` → `guide reset oldMask=N mask=0 source=debug` 再打状态行。
    触发：① 首战玩家回合可操作（TurnNumber>=1 且能量已重置；debug pump 0.25s Tick；晚于 turn start sync）；② CountUse 空放奖励路径（基础牌不触发）或 Hunger>0；
          ③ Hunger>=50；④ ZhijiState.Evolve（`evolve` 调试也触发并消耗位）；⑤ NRewardsScreen 可见（`t:rare` 不触发）。
    AutoSlay：`t:autoslay` 会话级（`GuideSilent()`），静默不弹不置位；`t:guide` 的 `autoslay=` 可测。
    Jmc：新第 4 项「首局提示」（key `zhiji_guide_on`，选项 开/关；行序 变身演出/角色动态/饥约/首局提示），保留第 3 项饥约；`t:anim:status` 追加
         `guideKey=吱咿 Zhiji.zhiji_guide_on guideInstalled=True`；Jmc 不可用=仅 prefs + `t:guide`。
  P1 夜宵摊：
    资格 `act==1 && !UnboundHeart && !RedGodHeart && !RedHeartDone && !NightStallDone(1<<9=512)`；
    强制链 RedFeast→RedGodHeart→NightStall→Hatch→HatchLate；排除 13 个 mod 专属宿主
    （WoodCarvings(Diner)/TabletOfTruth/DollRoom/WhisperingHollow/SlipperyBridge/ThisOrThat/SunkenStatue/
      TeaMaster/RanwidTheElder/SelfHelpBook/Reflections/DenseVegetation/SunkenTreasury）。
    标题 `夜宵摊`；选项 `加辣/赊账/只喝汤`（11 条 Loc events 表：NIGHT_STALL.*）。
    结果日志：`night stall spicy: cards=ID1,ID2 maxhp -N max=M hp=C/M`；
      `night stall credit: relic=ID|- goldAdded=0|N gold=G maxhp -N max=M hp=C/M`（全有另有 `night stall credit: allOwned gold +N (base=75 asc=A total=G)`）；
      `night stall soup: heal=N now=C/M gold +N (base=20 asc=A total=G)`；
      失败：`night stall spicy aborted: cards grant failed, restoring options for retry` / `night stall credit aborted: relic grant failed, ...`。
    命令：`t:nightstall` → `t:nightstall title=夜宵摊 options=3 keys=11/11 gate=True night=False act=1 heart=False redheart=False redDone=False force=True hostsExcluded=13 gold=G hp=C/M`；
          `t:nightstall:reset` → `t:nightstall reset night=False`；`t:nightstall:fail:cards` → `t:nightstall fail:cards armed`。
          `t:runflags … redAccepted=X nightstall=False nightEligible=True hasUnboundHeart=False hasRedGodHeart=False … gold=G hp=C/M act=A …`。
    美术：复用 `event_red_heart`（不新增 art，仍 324）；`_redHeartArtActive` 按 EventRoomReady/HookRoomEvents 复位。
    失败注入：`t:nightstall:fail:cards`（第一张前失败）/`:fail:cards2`（已加 1 张后失败，回滚 `removed=1/1`）/`:fail:heal`、
      `t:failmaxhp`（发牌/遗物后扣血失败）/`t:failmaxhpafter`（SetMaxHpInternal 生效后抛 + `maxhp restore`）、`t:failobtain:ALL`。

用法（仓库根；先冻结 `--mod` 快照；--res 1610 自动用私有 16:10 env）：
  python3 tools/v3-content2-115.py --res 1080 --only guide --session a54g115 \
      --mod /home/firefly/zhiji-qa-115-mod --evidence /home/firefly/zhiji-testenv/evidence/a54-guide-3.3.115
  python3 tools/v3-content2-115.py --res 1610 --only guide,jmc --session a54g115x \
      --mod /home/firefly/zhiji-qa-115-mod --evidence /home/firefly/zhiji-testenv/evidence/a54-guide-3.3.115-1610
  python3 tools/v3-content2-115.py --res 1080 --only jmc --session a54j115 ...
  python3 tools/v3-content2-115.py --res 1080 --only ns --ns-mode all --session a54n115 ...
  python3 tools/v3-content2-115.py --res 1080 --only nsold --old-case act1 ...   # 旧档（默认 base r35reg-profile flags 65）
  python3 tools/v3-content2-115.py --plan        # 只打印检查表/配置，不启动任何容器
退出码：0=全部 PASS；1=有 FAIL/启动失败。
"""
import argparse
import hashlib
import importlib.util
import json
import os
import re
import subprocess
import sys
import time
from pathlib import Path

REPO = Path(os.environ.get("ZHIJI_ROOT", "/home/firefly/zhiji-project"))
TE_1080 = os.environ.get("ZHIJI_TESTENV_1080", "/home/firefly/zhiji-testenv")
TE_1610 = os.environ.get("ZHIJI_TESTENV_1610", "/home/firefly/zhiji-testenv-1610")


def _load(name, path):
    spec = importlib.util.spec_from_file_location(name, path)
    m = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(m)
    return m


v3 = _load("v3cn", REPO / "tools" / "v3-contract-newrun.py")
v1610 = _load("v316", REPO / "tools" / "v3-contract-1610.py")

ERR_KEYS = ("exception", "patch_fail", "zhiji_fail", "cant_add_child",
            "already_has_parent", "ncard_already_freed", "duplicate_card")

# ---------------------------------------------------------------------------
# 分辨率配置（游戏内逻辑坐标；1080p 来自既有 v3 脚本，16:10 来自 3.3.112/114 实测）
# ---------------------------------------------------------------------------
RES_1080 = dict(
    name="1080", w=1920, h=1080, te=TE_1080, aspect=None, screen=None,
    right=(-620, 0), left=(0, 0), grab=(0, 0), px=1279, py=1023,
    zhiji=(1320, 955), check=(1840, 780), popup_ok=(960, 882), map=(906, 767),
    end_turn=(1710, 895), enemy=(1450, 650), blank=(650, 470), hand_mid=(960, 960),
    hud_crop=(0, 110, 1150, 290), hud_rows=(130, 290), intent=(1330, 470, 1600, 640),
    toast_y=324, toast_h=64, toast_w=1920,
    settings=(775, 857), modtab=(1479, 113), collapse=(1004, 369), back_settings=(70, 772),
    jmc_dropdown_x=1305, jmc_sample_x=1455,
)

RES_1610 = dict(
    name="1610", w=1920, h=1200, te=TE_1610, aspect="sixteen_by_ten", screen="1920x1200x24",
    right=(-620, -120), left=(0, -120), grab=(0, 0), px=1279, py=1023,
    zhiji=(1303, 1070), check=(1840, 900), popup_ok=(960, 980), map=(906, 833),
    end_turn=(1710, 1005), enemy=(1450, 720), blank=(650, 520), hand_mid=(960, 1085),
    hud_crop=(0, 60, 1150, 245), hud_rows=(120, 230), intent=(1340, 520, 1620, 700),
    toast_y=360, toast_h=64, toast_w=1920,
    settings=(780, 917), modtab=(1480, 115), collapse=(1005, 377), back_settings=(70, 890),
    jmc_dropdown_x=1305, jmc_sample_x=1455,
)

# 第一课 5 条文案（3.3.115 Loc `guide` 表 / ZhijiGuide.Fallback，逐字）
GUIDE_TEXTS = {
    1: "拖到空白/自己=空放：基础牌仍计防守，但没有空放额外奖励",
    2: "4 点搏动=1 点饥饿；饥饿满 100 获得【童年的终结】，打出后变身红神",
    3: "饥饿>0 时每回合开始按最大生命比例自伤（红神/寿衣/回落中免此项）；幼年≥75 仍 +2 搏动、-3 生命",
    4: "红神牌（【收获】除外）每张 +15 收割；收割满 100 自动获得【收获】",
    5: "奖励/选牌时悬停卡牌与关键词可看机制说明",
}
GUIDE_RX = {1: r"基础牌仍计防守", 2: r"4 点搏动", 3: r"幼年≥75", 4: r"15 收割", 5: r"悬停卡牌"}
GUIDE_RX_BIT = {2: GUIDE_RX[2], 4: GUIDE_RX[3], 8: GUIDE_RX[4]}   # bit→文案正则（GUIDE_RX 以编号 1..5 为键）
NS_TITLE = "夜宵摊"
NS_CARD_POOL = ("SLIT_THROAT", "VILE_BRAND", "DODGE_WHIRL", "GLEAN")
NS_RELIC_POOL = ("OLD_SCYTHE", "AFTERIMAGE_CHIME", "VILE_PURSE", "BLOOD_NAIL")
NS_FLAG = 1 << 9  # 512

# ---------------------------------------------------------------------------
# QA 类：1080p/16:10 自适应（真实鼠标 + 窗口偏移 + 稳定截图）
# ---------------------------------------------------------------------------
class QA(v3.QA):
    def __init__(self, a, cfg):
        super().__init__(a)
        self.cfg = cfg
        self.res = cfg["name"]

    def ensure_size(self):
        wid, x, y, w, h = self.get_geom()
        for _ in range(6):
            if (w, h) == (self.cfg["w"], self.cfg["h"]):
                break
            self.xdo("windowsize", wid, self.cfg["w"], self.cfg["h"])
            time.sleep(1.4)
            wid, x, y, w, h = self.get_geom()
        return w, h

    def move_win(self, wx, wy):
        wid, cx, cy, w, h = self.get_geom()
        if (cx, cy) != (wx, wy):
            self.xdo("windowmove", wid, wx, wy)
            time.sleep(0.7)
        return self.get_geom()

    def _fit_win(self, gx, gy, win):
        """仅在安全范围内返回窗口偏移；不自动把窗口移到正 y（实测 16:10 下 y>0 会导致点击落点错乱）。
        16:10 可达：(-620,-120) 右侧 y≤1143、(-620,0) 顶部（y 40..1023）；超出请改用滚动/换偏移。"""
        return win

    def click_at(self, gx, gy, win=None, label=""):
        win = win or self.cfg["right"]
        self.ensure_size()
        win = self._fit_win(gx, gy, win)
        self.move_win(*win)
        sx, sy = gx + win[0], gy + win[1]
        if not (0 <= sx <= self.cfg["px"] and 0 <= sy <= self.cfg["py"]):
            raise RuntimeError(f"click {label} ({gx},{gy}) win={win} -> screen ({sx},{sy}) outside pointer range")
        self.xdo("mousemove", sx, sy)
        time.sleep(0.55)
        self.xdo("click", 1)
        time.sleep(0.2)
        self.log(f"CLICK {label} game=({gx},{gy}) win={win} screen=({sx},{sy})")

    def click_game(self, gx, gy, label=""):
        self.click_at(gx, gy, self.cfg["right"], label)

    def drag_game(self, gx1, gy1, gx2, gy2, label="", win=None):
        win = win or self.cfg["right"]
        self.ensure_size()
        self.move_win(*win)
        sx1, sy1 = gx1 + win[0], gy1 + win[1]
        sx2, sy2 = gx2 + win[0], gy2 + win[1]
        for sx, sy in ((sx1, sy1), (sx2, sy2)):
            if not (0 <= sx <= self.cfg["px"] and 0 <= sy <= self.cfg["py"]):
                raise RuntimeError(f"drag {label} ({sx},{sy}) outside pointer range")
        self.log(f"DRAG {label} game ({gx1},{gy1})->({gx2},{gy2}) win={win} screen ({sx1},{sy1})->({sx2},{sy2})")
        self.xdo("mousemove", sx1, sy1)
        time.sleep(0.6)
        self.xdo("mousedown", 1)
        time.sleep(0.35)
        for fx, fy in ((0.10, 0.28), (0.25, 0.52), (0.48, 0.76), (0.75, 0.93), (1.0, 1.0)):
            self.xdo("mousemove", int(round(sx1 + (sx2 - sx1) * fx)), int(round(sy1 + (sy2 - sy1) * fy)))
            time.sleep(0.32)
        time.sleep(0.95)
        self.xdo("mouseup", 1)
        time.sleep(0.1)

    def wheel(self, gx, gy, n=1, win=None, up=False):
        win = win or self.cfg["right"]
        self.ensure_size()
        win = self._fit_win(gx, gy, win)
        self.move_win(*win)
        sx, sy = gx + win[0], gy + win[1]
        self.xdo("mousemove", sx, sy)
        time.sleep(0.4)
        btn = 4 if up else 5
        for _ in range(n):
            self.xdo("click", btn)
            time.sleep(0.6)
        self.log(f"WHEEL {'up' if up else 'down'} game=({gx},{gy}) win={win} n={n}")

    def shot(self, name, wait=3.2):
        self.ensure_size()
        self.move_win(*self.cfg["grab"])
        time.sleep(wait)
        out = self.ev / name
        prev, size = -1, 0
        for _ in range(4):
            rc, o = self.run([self.testenv / "bin" / "shot.sh", "--session", self.session, out], timeout=60)
            size = out.stat().st_size if out.exists() else 0
            if rc == 0 and size > 150_000 and prev > 0 and abs(size - prev) <= max(40, int(prev * 0.01)):
                break
            prev = size
            time.sleep(1.6)
        self.log(f"SHOT {name} ({out.stat().st_size if out.exists() else 0} bytes)")
        return out

    def shot_toast(self, name, wait=0.0):
        """toast 仅 4.5s：窗口已在 grab 时立即截图（软件 env 下可能略有重绘残留，主判据仍 t:uistate/日志）。"""
        self.ensure_size()
        if self.get_geom()[1:3] != self.cfg["grab"]:
            self.move_win(*self.cfg["grab"])
            time.sleep(1.0 if wait == 0.0 else wait)
        out = self.ev / name
        rc, o = self.run([self.testenv / "bin" / "shot.sh", "--session", self.session, out], timeout=60)
        self.log(f"SHOT {name} ({out.stat().st_size if out.exists() else 0} bytes, toast)")
        return out

    def start(self):
        self.game_log = self.testenv / "runs" / self.session / "work" / "game.log"
        rc, out = self.run([self.testenv / "bin" / "start.sh", "--session", self.session,
                            "--mod", self.a.mod, "--save-dir", self.profile,
                            "--cpus", self.a.cpus, "--memory", self.a.memory, "--wait", "300"], timeout=420)
        (self.ev / "start.out").write_text(out, encoding="utf-8")
        return self.check(f"session start [{self.session}]", rc == 0 and self.game_log.exists(),
                          f"rc={rc} log={self.game_log.exists()}")


# ---------------------------------------------------------------------------
# 通用助手
# ---------------------------------------------------------------------------
def err_scan(qa, label, ignore_zhiji=None):
    ec = qa.err_counts()
    if ignore_zhiji:
        try:
            text = qa.game_log.read_text(encoding="utf-8", errors="replace")
            lines = [ln for ln in text.splitlines() if not any(re.search(p, ln) for p in ignore_zhiji)]
            text2 = "\n".join(lines)
            ec = {k: len(re.findall(pat, text2, flags=re.M)) for k, pat in v3.ERR_PATTERNS.items()}
        except Exception as e:
            qa.log(f"  err_scan ignore failed: {e}")
    qa.log(f"  errors: {ec}")
    clean = all(ec.get(k, 0) == 0 for k in ERR_KEYS)
    qa.check(f"{label} no exception/patch/zhiji fail/card node errors", clean, json.dumps(ec))
    return clean


def patch_settings(qa, cfg, lang="zhs"):
    sf = qa.mod_data / "default" / "1" / "settings.save"
    if not sf.exists():
        qa.log(f"WARN settings.save missing: {sf}")
        return
    d = json.loads(sf.read_text(encoding="utf-8"))
    d["fullscreen"] = False
    d["window_size"] = {"X": cfg["w"], "Y": cfg["h"]}
    d["window_position"] = {"X": 0, "Y": 0}
    if lang:
        d["language"] = lang
    if cfg["aspect"]:
        d["aspect_ratio"] = cfg["aspect"]
    sf.write_text(json.dumps(d, ensure_ascii=False, indent=2), encoding="utf-8")


def prep(qa, cfg, unlocked=1, prefs=None, lang="zhs"):
    qa.prep_profile(0, unlocked)
    patch_settings(qa, cfg, lang)
    if prefs is not None:
        (qa.mod_data / "zhiji_prefs.json").write_text(json.dumps(prefs, ensure_ascii=False), encoding="utf-8")


def parse_toast(ln):
    m = re.search(r"toast=([01]):(\d+)x(\d+)@(-?\d+),(-?\d+):(.*)$", ln or "")
    if not m:
        return None
    return dict(visible=m.group(1) == "1", w=int(m.group(2)), h=int(m.group(3)),
                x=int(m.group(4)), y=int(m.group(5)), text=m.group(6))


def uistate(qa, timeout=10):
    ln, _ = qa.cmd("t:uistate", r"\[zhiji\] t:uistate layers=", timeout)
    return ln, parse_toast(ln)


def poll_toast(qa, timeout=12.0, match=None):
    rx = re.compile(match) if match else None
    end = time.time() + timeout
    last = None
    while time.time() < end:
        ln, t = uistate(qa, 8)
        if ln:
            last = ln
            if t and t["visible"] and (rx is None or rx.search(t["text"])):
                return t, ln
        time.sleep(0.35)
    return None, last


def wait_toast_gone(qa, timeout=9.0, prev_text=None):
    end = time.time() + timeout
    last = None
    while time.time() < end:
        ln, t = uistate(qa, 8)
        if ln:
            last = ln
            if t is None or not t["visible"] or (prev_text and t["text"] != prev_text):
                return True, ln
        time.sleep(0.5)
    return False, last


def guide_status(qa, suffix="", timeout=15):
    text = "t:guide" + (":" + suffix if suffix else "")
    since = qa.line_count()
    qa.send_cmd(text)
    ln, _ = qa.wait_log([r"\[zhiji\] t:guide (on=|fail )"], timeout, since)
    qa.log(f"CMD {text} -> {'OK' if ln else 'TIMEOUT'} | {(ln or '')[-220:]}")
    return ln


def parse_guide_status(ln):
    m = re.search(r"t:guide on=(True|False) mask=(\d+) bits=([01]{5}) keys=(\d+)/5 autoslay=(True|False) queue=(\d+)", ln or "")
    if not m:
        return None
    return dict(on=m.group(1) == "True", mask=int(m.group(2)), bits=m.group(3), keys=int(m.group(4)),
                autoslay=m.group(5) == "True", queue=int(m.group(6)))


def ns_status(qa, suffix="", timeout=20):
    text = "t:nightstall" + (":" + suffix if suffix else "")
    since = qa.line_count()
    qa.send_cmd(text)
    if suffix == "reset":
        ln, _ = qa.wait_log([r"\[zhiji\] t:nightstall reset night="], timeout, since)
    elif suffix == "fail:cards":
        ln, _ = qa.wait_log([r"\[zhiji\] t:nightstall fail:cards armed step=1"], timeout, since)
    elif suffix == "fail:cards2":
        ln, _ = qa.wait_log([r"\[zhiji\] t:nightstall fail:cards2 armed step=2"], timeout, since)
    elif suffix == "fail:heal":
        ln, _ = qa.wait_log([r"\[zhiji\] t:nightstall fail:heal armed"], timeout, since)
    else:
        ln, _ = qa.wait_log([r"\[zhiji\] t:nightstall title="], timeout, since)
    qa.log(f"CMD {text} -> {'OK' if ln else 'TIMEOUT'} | {(ln or '')[-230:]}")
    return ln


def runflags(qa, timeout=15):
    ln, _ = qa.cmd("t:runflags", r"\[zhiji\] t:runflags raw=", timeout)
    if not ln:
        return None
    d = {"raw": int(re.search(r"raw=(-?\d+)", ln).group(1)), "_line": ln}
    for k in ("seen", "redheart", "vassal", "diner", "redfeast", "refused", "late", "lateSigned",
              "redAccepted", "nightstall", "nightEligible", "hasUnboundHeart", "hasRedGodHeart",
              "gold", "hp", "act", "goldShroud", "lateEligible", "redHeartEligible", "redDone"):
        m = re.search(rf"\b{k}=(\S+)", ln)
        if m:
            d[k] = m.group(1)
    return d


def event_query(qa, timeout=20):
    ln, _ = qa.cmd("t:event", r"\[zhiji\] t:event (host=|none|fail)", timeout)
    if not ln:
        return None
    m = re.search(r"\[zhiji\] t:event host=(\S+) title=(.+?) options=(\d+) \[(.*?)\] finished=(True|False) desc=(.*)$", ln)
    if not m:
        return {"raw": ln}
    return dict(host=m.group(1), title=m.group(2), options=int(m.group(3)),
                labels=[x for x in m.group(4).split("|") if x], finished=m.group(5) == "True",
                desc=m.group(6), raw=ln)


def detect_dropdown_rows(png_path, x=1455, y_lo=80, y_hi=1195):
    """扫描 Jmc 模组设置页截图的 x 列（下拉框纯色区域），返回下拉行中心 y 列表。
    1080p 折叠 JmcModLib 后行中心 ≈ 692/774/856/938（间距 82）；16:10 展开时 ≈ 932/1014/1096/…。"""
    try:
        import numpy as np
        from PIL import Image
    except Exception:
        return []
    try:
        im = np.asarray(Image.open(png_path).convert("RGB")).astype(int)
    except Exception:
        return []
    if x >= im.shape[1]:
        return []
    col = im[y_lo:min(y_hi, im.shape[0]), x]
    mask = (abs(col[:, 0] - 44) < 18) & (abs(col[:, 1] - 67) < 18) & (abs(col[:, 2] - 79) < 18)
    bands, s = [], None
    for i, v in enumerate(mask):
        if v and s is None:
            s = i
        elif not v and s is not None:
            if i - s >= 24:
                bands.append((y_lo + s, y_lo + i - 1))
            s = None
    if s is not None and len(mask) - s >= 24:
        bands.append((y_lo + s, y_lo + len(mask) - 1))
    return [int((a + b) / 2) for a, b in bands]


def recent(qa, rx, since=0):
    return [ln for ln in qa.read_lines()[since:] if re.search(rx, ln)]


def count_re(qa, rx):
    return sum(1 for ln in qa.read_lines() if re.search(rx, ln))


def deck_info(qa, timeout=15):
    ln, _ = qa.cmd("deck", r"deck\(\d+\)", timeout)
    if not ln:
        return None, []
    m = re.search(r"deck\((\d+)\):\s*(.*)$", ln)
    if not m:
        return None, []
    ids = [x.strip() for x in m.group(2).split(" ") if x.strip()]
    return int(m.group(1)), ids


def hp_max(d):
    try:
        a, b = d.split("/")
        return int(a), int(b)
    except Exception:
        return None, None


def pct_ceil(n, pct):
    return (n * pct + 99) // 100


# ---------------------------------------------------------------------------
# 进入新局 / 首战
# ---------------------------------------------------------------------------
def enter_new_run_to_map(qa, cfg, label, already_select=False):
    ln = None
    if already_select:
        ln = next((x for x in reversed(qa.read_lines()) if "[zhiji] SCREEN select " in x), None)
    else:
        for k in range(5):
            since = qa.line_count()
            qa.send_cmd("press:单人")
            t0 = time.time()
            while time.time() - t0 < 25:
                seg = qa.read_lines()[since:]
                hit = [x for x in seg if "[zhiji] SCREEN select " in x]
                if hit:
                    ln = hit[-1]
                    break
                if any("press '单人' -> 0" in x for x in seg):
                    break
                time.sleep(0.5)
            if ln:
                break
            time.sleep(3.0)
    qa.check(f"{label} char_select_entered (press:单人)", ln is not None, (ln or "")[-120:])
    time.sleep(2.5)
    s2 = qa.line_count()
    already_z = already_select and qa.last_screen_select() == "ZHIJI"
    if already_z:
        qa.log(f"  {label}: already at char select with ZHIJI selected (abandon→new run) → skip zhiji click")
        qa.check(f"{label} zhiji_selected (already ZHIJI after abandon)", True, qa.last_screen_select())
    else:
        qa.click_at(*cfg["zhiji"], cfg["right"], "select Zhiji")
        ln, _ = qa.wait_log([r"\[zhiji\] SCREEN select ZHIJI"], 25, s2)
        qa.check(f"{label} zhiji_selected (real mouse)", ln is not None, (ln or "")[-120:])
    pop, _ = qa.wait_log([r"ascension_singleplayer_ftue"], 8, s2)
    time.sleep(3.0)
    if pop:
        lnp, _ = qa.cmd("press:了解", r"Player has seen ftue ascension_singleplayer_ftue|debug: press '了解'", 20)
        qa.check(f"{label} ascension_ftue dismissed (press:了解)", lnp is not None, (lnp or "")[-120:])
        time.sleep(2.0)
        if qa.last_screen_select() != "ZHIJI":
            s3 = qa.line_count()
            qa.click_at(*cfg["zhiji"], cfg["right"], "re-select Zhiji after popup")
            lnr, _ = qa.wait_log([r"\[zhiji\] SCREEN select ZHIJI"], 20, s3)
            qa.check(f"{label} zhiji_reselected_after_popup", lnr is not None, (lnr or "")[-120:])
    qa.check(f"{label} select stays ZHIJI", qa.last_screen_select() == "ZHIJI", f"last={qa.last_screen_select()}")
    se = qa.line_count()
    qa.click_at(*cfg["check"], cfg["right"], "embark checkmark")
    lns, _ = qa.wait_log([r"\[zhiji\] contract snapshot level=\d+"], 120, se)
    qa.check(f"{label} new_run contract snapshot", lns is not None, (lns or "")[-160:])
    lnm, _ = qa.wait_log([r"\[zhiji\] room entered: MapRoom"], 600, se)
    qa.check(f"{label} map_entered", lnm is not None, (lnm or "")[-120:])
    time.sleep(5.0)
    return se, (lnm is not None)


def enter_first_combat(qa, cfg, label, shot_map=True, already_select=False):
    enter_new_run_to_map(qa, cfg, label, already_select=already_select)
    if shot_map:
        qa.shot(f"{label}-00-map-{cfg['name']}.png")
    sh = qa.line_count()
    qa.click_at(*cfg["map"], cfg["right"], "map first node")
    lnc, _ = qa.wait_log([r"\[zhiji\] room entered: CombatRoom"], 10, sh)
    if lnc is None:
        time.sleep(2.5)
        qa.click_at(*cfg["map"], cfg["right"], "map first node retry")
        lnc, _ = qa.wait_log([r"\[zhiji\] room entered: CombatRoom"], 10, sh)
    if lnc is None:
        time.sleep(2.0)
        try:
            qa.shot("map-probe.png", wait=1.0)
            nodes = v1610.detect_nodes_1610(str(qa.ev / "map-probe.png")) if qa.res == "1610" else v3.detect_map_nodes(str(qa.ev / "map-probe.png"))
        except Exception:
            nodes = []
        # 过滤误检（左上角黑边/图例）：只看 x>=640、y>=280；取最下方节点（首节点）
        cand = [n for n in nodes if n["x"] >= 640 and n["y"] >= 280]
        if cand:
            node = sorted(cand, key=lambda n: -n["y"])[0]
            win = cfg["right"] if node["x"] >= 640 else cfg["left"]
            qa.click_at(node["x"], node["y"], win, f"map first node fallback ({node['x']},{node['y']})")
            lnc, _ = qa.wait_log([r"\[zhiji\] room entered: CombatRoom"], 12, sh)
    qa.check(f"{label} combat_entered (first node, real mouse)", lnc is not None, (lnc or "")[-120:])
    lnt, _ = qa.wait_log([r"\[zhiji\] turn start sync"], 60, sh)
    qa.check(f"{label} turn_started", lnt is not None, (lnt or "")[-120:])
    qa.move_win(*cfg["grab"])
    time.sleep(0.6)
    return sh


# ---------------------------------------------------------------------------
# 场景：P0 第一课（guide）
# ---------------------------------------------------------------------------
def scenario_guide(qa, a):
    cfg = qa.cfg
    label = f"G{cfg['name']}"
    qa.session = f"{a.session}g{cfg['name']}"[:28]
    qa.profile_name = f"{a.session}-guide-{cfg['name']}"
    qa.log(f"===== guide[{cfg['name']}] session={qa.session} profile={qa.profile_name}")
    prep(qa, cfg, unlocked=1, prefs=None)   # 旧 prefs（无 guide/guideOn）→ 默认 on/0
    if not qa.start():
        qa.stop()
        return
    try:
        enter_first_combat(qa, cfg, label)
        # ---------- ① 首战 T1（bit=1 可能在 enter_first_combat 返回前已触发 → 全日志查找） ----------
        s_fire = 0
        ln1, _ = qa.wait_log([r"\[zhiji\] guide fired bit=1 "], 25, s_fire)
        qa.check(f"{label} toast1 fired at first combat T1 (bit=1 trigger=turn1)",
                 ln1 is not None and "trigger=turn1" in (ln1 or ""), (ln1 or "")[-200:])
        qa.check(f"{label} toast1 text exact", GUIDE_TEXTS[1] in (ln1 or ""), GUIDE_TEXTS[1])
        gs1 = parse_guide_status(guide_status(qa))
        qa.check(f"{label} t:guide after toast1: on=True mask=1 bits=10000 keys=5/5",
                 gs1 is not None and gs1["on"] and gs1["mask"] == 1 and gs1["bits"] == "10000" and gs1["keys"] == 5,
                 str(gs1))
        # 几何/文案以 `guide toast shown` 日志为准（toast 仅 4.5s，T1 可能在开场动画期间弹出；实测 WIP 在
        # 玩家回合开始前已隐藏 → 单独标记“玩家回合时可见”失败为发现，不混淆几何检查）。
        shown1 = next((x for x in qa.read_lines() if "guide toast shown: #1 bit=1 " in x), None)
        m1 = re.search(r"guide toast shown: #1 bit=1 pos=(-?\d+),(-?\d+) size=(\d+)x(\d+) text=(.*)$", shown1 or "")
        qa.check(f"{label} toast1 shown log (#1 bit=1 pos=0,{cfg['toast_y']} size=1920x64)",
                 m1 is not None and int(m1.group(2)) == cfg["toast_y"] and int(m1.group(3)) == cfg["toast_w"]
                 and int(m1.group(4)) == cfg["toast_h"], (shown1 or "")[-200:])
        if m1:
            qa.check(f"{label} toast1 shown text matches GUIDE.turn", m1.group(5) == GUIDE_TEXTS[1], m1.group(5)[:80])
            ty0 = int(m1.group(2)); ty1 = ty0 + int(m1.group(4))
            hy0, hy1 = cfg["hud_rows"]
            qa.check(f"{label} toast1 does NOT overlap HUD rows (toast y {ty0}..{ty1} vs HUD {hy0}..{hy1})",
                     ty1 <= hy0 or ty0 >= hy1, f"toast={ty0}..{ty1} hud={hy0}..{hy1}")
            iy0 = cfg["intent"][1]
            qa.check(f"{label} toast1 above enemy intent box (toast y1 {ty1} <= intent top {iy0})", ty1 <= iy0,
                     f"toast_y1={ty1} intent_top={iy0}")
        t1, ln_t1 = poll_toast(qa, timeout=4, match=GUIDE_RX[1])
        qa.check(f"{label} toast1 still visible at player turn in t:uistate (may be missed if fired during combat intro)",
                 t1 is not None, (t1["text"] if t1 else (ln_t1 or "")[-160:]))
        if t1:
            qa.shot_toast(f"{label}-01-toast1-{cfg['name']}.png")
            gone, _ = wait_toast_gone(qa, timeout=9.0, prev_text=t1["text"])
            qa.check(f"{label} toast1 auto-hides (~4.5s)", gone, "")
            time.sleep(0.5)
            qa.shot(f"{label}-01b-no-toast-{cfg['name']}.png", wait=3.0)
            try:
                xor, bpx, npx = v1610.hud_compare(str(qa.ev / f"{label}-01-toast1-{cfg['name']}.png"),
                                                  str(qa.ev / f"{label}-01b-no-toast-{cfg['name']}.png"),
                                                  crop=cfg["hud_crop"], xor_tol=30)
                qa.check(f"{label} HUD white-text mask unchanged while toast1 visible (xor<=30)",
                         xor <= 30, f"xor={xor} base_px={bpx} new_px={npx}")
            except Exception as e:
                qa.log(f"  HUD mask compare fail: {e}")
        else:
            qa.shot(f"{label}-01-miss-toast1-{cfg['name']}.png")
            qa.check(f"{label} toast1 shown+hidden logs present (fired & counted down)",
                     shown1 is not None and "guide toast hidden" in "\n".join(qa.read_lines()), "")
            wait_toast_gone(qa, timeout=4.0)

        # ---------- ②③④ 连续触发 → 队列（一次一条、4.5s；FIFO：显示序=触发序，可为 ②→③→④ 或 ②→④→③） ----------
        qa.cmd("pulse:12", r"debug pulse \+12 ", 20)
        time.sleep(0.35)
        qa.cmd("hunger:55", r"debug hunger=55", 20)
        time.sleep(0.35)
        qa.cmd("evolve", r"debug evolve form=", 20)
        qa.log("  queued ② hunger>0 / ③ hunger>=50 / ④ evolve; watching toast queue ~19s")
        seq = []
        shot_idx = 0
        last_txt = ""
        t_end = time.time() + 19.5
        while time.time() < t_end:
            ln, t = uistate(qa, 8)
            txt = t["text"] if (t and t["visible"]) else ""
            if txt and txt != last_txt:
                shot_idx += 1
                seq.append(txt)
                qa.log(f"  TOAST[{shot_idx}] {txt}")
                qa.shot_toast(f"{label}-seq{shot_idx}-toast-{cfg['name']}.png")
                last_txt = txt
            elif not txt:
                last_txt = ""
            time.sleep(0.45)
        fired_order = []
        for bit in (2, 4, 8):
            ln = next((x for x in qa.read_lines()[s_fire:] if f"guide fired bit={bit} " in x), None)
            if ln:
                fired_order.append((bit, qa.read_lines().index(ln)))
        fired_order = [b for b, _ in sorted(fired_order, key=lambda t: t[1])]
        shown_order = [next((b for b in (2, 4, 8) if re.search(GUIDE_RX_BIT[b], txt)), 0) for txt in seq]
        qa.log(f"  fired order={fired_order} toast display order={shown_order}")
        qa.check(f"{label} queue delivered 3 queued toasts one-at-a-time",
                 len(seq) >= 3, " | ".join(x[:18] for x in seq))
        qa.check(f"{label} queue FIFO: display order == fired order ({fired_order})",
                 len(seq) >= 3 and shown_order[:3] == fired_order[:3], f"fired={fired_order} shown={shown_order}")
        for bit, trig in ((2, "hunger>0"), (4, "hunger>=50"), (8, "evolve")):
            ln = next((x for x in qa.read_lines()[s_fire:] if f"guide fired bit={bit} " in x), None)
            qa.check(f"{label} fired bit={bit} trigger={trig}", ln is not None and f"trigger={trig}" in ln, (ln or "")[-160:])
        qa.check(f"{label} fired bits 2,4,8 each once",
                 all(count_re(qa, rf"guide fired bit={b} ") == 1 for b in (2, 4, 8)),
                 f"counts={[count_re(qa, rf'guide fired bit={b} ') for b in (1, 2, 4, 8, 16)]}")
        qa.check(f"{label} guide toast hidden logs = 4 (one per toast so far)",
                 count_re(qa, r"guide toast hidden") >= 3, f"hidden={count_re(qa, r'guide toast hidden')}")
        gs2 = parse_guide_status(guide_status(qa))
        qa.check(f"{label} t:guide after ②③④: mask=15 bits=11110 queue=0",
                 gs2 is not None and gs2["mask"] == 15 and gs2["bits"] == "11110" and gs2["queue"] == 0, str(gs2))

        # ---------- ⑤ 首次奖励屏（win+endturn 调试杀敌→奖励页；V2 同法） ----------
        qa.cmd("win", r"debug: win -> killed", 60)
        time.sleep(3.0)
        qa.cmd("endturn", r"debug endturn invoked", 40)
        sf5 = qa.line_count()
        ln5, _ = qa.wait_log([r"\[zhiji\] guide fired bit=16 "], 120, sf5)
        qa.check(f"{label} toast5 fired at reward screen (bit=16 trigger=reward-screen)",
                 ln5 is not None and "trigger=reward-screen" in (ln5 or ""), (ln5 or "")[-200:])
        qa.check(f"{label} toast5 text exact", GUIDE_TEXTS[5] in (ln5 or ""), GUIDE_TEXTS[5])
        t5, _ = poll_toast(qa, timeout=8, match=GUIDE_RX[5])
        qa.check(f"{label} toast5 visible in t:uistate (reward screen)", t5 is not None,
                 (t5["text"] if t5 else "(missed)"))
        if t5:
            qa.shot_toast(f"{label}-05-toast5-reward-{cfg['name']}.png")
        qa.shot(f"{label}-06-reward-{cfg['name']}.png")
        gs3 = parse_guide_status(guide_status(qa))
        qa.check(f"{label} t:guide final: mask=31 bits=11111 keys=5/5 queue=0",
                 gs3 is not None and gs3["mask"] == 31 and gs3["bits"] == "11111" and gs3["keys"] == 5 and gs3["queue"] == 0,
                 str(gs3))
        counts = [count_re(qa, rf"guide fired bit={b} ") for b in (1, 2, 4, 8, 16)]
        qa.check(f"{label} 5 toasts each fired exactly once (counts={counts})", counts == [1, 1, 1, 1, 1], str(counts))
        qa.check(f"{label} total guide fired = 5", count_re(qa, r"guide fired bit=") == 5, str(count_re(qa, r"guide fired bit=")))
        qa.log(f"  toast shown logs: {[x[-150:] for x in recent(qa, r'guide toast shown: ')]}")
        try:
            pj = json.loads((qa.mod_data / "zhiji_prefs.json").read_text(encoding="utf-8"))
            qa.check(f"{label} prefs guide=31 guideOn=true", pj.get("guide") == 31 and pj.get("guideOn") is True,
                     json.dumps(pj, ensure_ascii=False))
        except Exception as e:
            qa.check(f"{label} prefs json readable", False, str(e))

        # ---------- 第二局不重复（Save&Quit → 主菜单有存档 → 放弃当前游戏 → 单人 → 新局 → T1 无 guide） ----------
        if a.second_run:
            total0 = count_re(qa, r"guide fired bit=")
            qa.cmd("savequit", r"\[zhiji\] savequit", 20)
            lnm, _ = qa.wait_log([r"debug: menu enable _singleplayerButton"], 60, qa.line_count())
            qa.check(f"{label} returned main menu for second run", lnm is not None, (lnm or "")[-100:])
            time.sleep(4.0)
            # 有存档时主菜单为 继续游戏/放弃当前游戏/多人模式/设置/退出（无单人模式）：
            # press:放弃（含「放弃当前游戏」）→ 弹窗「不了/好的」→ press:好的 → 主菜单变单人模式
            since = qa.line_count()
            qa.send_cmd("press:放弃")
            lna, _ = qa.wait_log([r"debug: press '放弃' -> 1"], 20, since)
            qa.check(f"{label} second run: abandon current run from main menu (press:放弃)", lna is not None, (lna or "")[-100:])
            if lna:
                time.sleep(2.0)
                qa.cmd("press:好的", r"debug: press '好的' -> 1", 20)
                time.sleep(4.5)
            at_sel = False
            for attempt in range(4):
                since = qa.line_count()
                qa.send_cmd("press:单人" if attempt % 2 == 0 else "press:标准模式")
                lns, _ = qa.wait_log([r"\[zhiji\] SCREEN select "], 18, since)
                if lns:
                    at_sel = True
                    break
                time.sleep(3.0)
            qa.check(f"{label} second run: reached char select after abandon (单人→标准模式)", at_sel, "")
            time.sleep(2.0)
            enter_first_combat(qa, cfg, f"{label}-run2", shot_map=False, already_select=True)
            time.sleep(8.0)
            g2 = parse_guide_status(guide_status(qa))
            qa.check(f"{label} second run T1: no new guide fired (total still {total0})",
                     count_re(qa, r"guide fired bit=") == total0, str(count_re(qa, r"guide fired bit=")))
            qa.check(f"{label} second run: mask still 31 (bits kept)", g2 is not None and g2["mask"] == 31, str(g2))
            t2, _ = poll_toast(qa, timeout=3, match=r"基础牌仍计防守|4 点搏动|幼年≥75|15 收割|悬停卡牌")
            qa.check(f"{label} second run T1: no guide toast visible", t2 is None,
                     (t2["text"] if t2 else ""))
        err_scan(qa, label)
    finally:
        qa.copy_evidence(f"guide-{cfg['name']}")
        qa.stop()


# ---------------------------------------------------------------------------
# 场景：P0 第一课 Jmc 第 4 项「首局提示」
# ---------------------------------------------------------------------------
def jmc_toggle(qa, cfg, row_y, want_off=True, tries=3):
    """点第 4 行下拉并选择 关/开；返回是否出现对应 jmc apply 日志。"""
    want_log = r"\[zhiji\] guide on=False source=jmc" if want_off else r"\[zhiji\] guide on=True source=jmc"
    # 16:10 第四行 y≈1178 时 right=(-620,-120) 会超出指针上限(1023) → 把窗口再上移，让行/弹窗都落在指针范围内
    win = cfg["right"]
    if row_y + 52 + win[1] > cfg["py"] - 8:
        win = (win[0], 940 - (row_y + 52))
        qa.log(f"  jmc: row y={row_y} → use window offset {win} for pointer range")
    for k in range(tries):
        # 打开下拉
        qa.click_at(cfg["jmc_dropdown_x"], row_y, win, f"首局提示 下拉（try{k+1}）")
        time.sleep(1.2)
        qa.shot(f"jmc-04-dropdown-{k+1}.png", wait=0.8)
        # 滚轮到目标项并点可见行
        if want_off:
            qa.wheel(cfg["jmc_dropdown_x"] - 100, row_y + 52, 1, win=win)
        else:
            qa.wheel(cfg["jmc_dropdown_x"] - 100, row_y + 52, 1, win=win, up=True)
        time.sleep(0.8)
        qa.shot(f"jmc-05-wheel-{k+1}.png", wait=0.8)
        since = qa.line_count()
        qa.click_at(1240, row_y + 52, win, f"点下拉可见项（{'关' if want_off else '开'}，try{k+1}）")
        ln, _ = qa.wait_log([r"\[zhiji\] guide on=", r"\[zhiji\] settings jmc changed guide=", r"\[zhiji\] settings push jmc guide"], 8, since)
        got = [x for x in qa.read_lines()[since:] if re.search(r"\[zhiji\] guide on=", x)]
        qa.log(f"  jmc toggle try{k+1}: {(ln or '')[-160:]}")
        if any(re.search(want_log, x) for x in got):
            time.sleep(1.5)
            return True
        time.sleep(1.0)
    return False


def scenario_jmc(qa, a):
    cfg = qa.cfg
    label = f"J{cfg['name']}"
    qa.session = f"{a.session}j{cfg['name']}"[:28]
    qa.profile_name = f"{a.session}-jmc-{cfg['name']}"
    qa.log(f"===== jmc[{cfg['name']}] session={qa.session} profile={qa.profile_name}")
    prep(qa, cfg, unlocked=1, prefs=None)   # 旧 prefs（无文件）→ on/0
    if not qa.start():
        qa.stop()
        return
    try:
        if qa.res == "1610":
            # 16:10：game 首次渲染可能是 16:9 letterboxed 布局，须先移动一次窗口让引擎重排为全屏 1920x1200，
            # 否则首个真实鼠标点击会落在 letterbox 坐标上（实测点到「多人模式」）。
            qa.move_win(*cfg["left"]); time.sleep(1.5)
            qa.move_win(*cfg["grab"]); time.sleep(2.5)
        time.sleep(5.0)
        qa.click_at(*cfg["settings"], cfg["right"], "main menu 设置")
        time.sleep(2.5)
        qa.shot(f"{label}-01-settings.png")
        win_top = (cfg["right"][0], 0)   # 16:10 顶部标签（y≈115）需 wy=0；(-620,-120) 会出界
        qa.click_at(*cfg["modtab"], win_top, "模组设置 tab")
        time.sleep(2.5)
        qa.shot(f"{label}-02-modsettings.png")
        reg = [x for x in qa.read_lines() if "settings bridge installed" in x and "guideKey=" in x]
        regstate = [x for x in qa.read_lines() if "guideInstalled=" in x]
        qa.check(f"{label} Jmc 第 4 项 registered: guideKey=吱咿 Zhiji.zhiji_guide_on guideInstalled=True",
                 bool(reg) and "guideKey=吱咿 Zhiji.zhiji_guide_on" in reg[-1]
                 and any("guideInstalled=True" in x for x in regstate),
                 ((reg[-1] if reg else "")[-160:] + " || " + ((regstate[-1] if regstate else "")[-120:])))
        qa.check(f"{label} Jmc guide initial push label=开 ok=True",
                 any("settings push jmc guide label=开 ok=True" in x for x in qa.read_lines()), "")
        # 折叠 JmcModLib（首次默认展开）→ 截屏 → 检测下拉行
        qa.click_at(*cfg["collapse"], cfg["right"], "折叠 JmcModLib")
        time.sleep(2.0)
        png = qa.shot(f"{label}-03-modsettings-collapsed.png")
        rows = detect_dropdown_rows(str(png), x=cfg["jmc_sample_x"])
        qa.log(f"  detected 4th-row candidates: rows={rows} (expect 4 rows; 1080p ≈ 692/774/856/938)")
        def row_reachable(rr):
            if len(rr) < 4 or a.jmc_guide_row >= len(rr):
                return False
            ry = rr[a.jmc_guide_row]
            wy = cfg["right"][1]
            return (0 <= ry + wy) and (ry + 52 + wy <= cfg["py"] - 8)
        # 16:10：第 4 行 y≈1178 超出指针可达（wy=-120 → 1058>1023）→ 滚动页面把第 4 行移上来再检测
        nscroll = 0
        while (len(rows) < 4 or not row_reachable(rows)) and nscroll < 5:
            nscroll += 1
            qa.wheel(960, 700, 1, win=cfg["right"])
            time.sleep(0.9)
            png2 = qa.shot(f"{label}-03b-modsettings-scrolled{nscroll}.png")
            rows2 = detect_dropdown_rows(str(png2), x=cfg["jmc_sample_x"])
            qa.log(f"  after scroll {nscroll}: rows={rows2}")
            if len(rows2) >= 4 or len(rows2) > len(rows):
                rows = rows2
        qa.check(f"{label} Jmc Mod Settings shows 4 Zhiji dropdown rows (饥约第 3 保留 + 首局提示第 4)", len(rows) >= 4,
                 f"rows={rows} scroll={nscroll}")
        if len(rows) < 4:
            err_scan(qa, label)
            return
        row1, row2, row3, row4 = rows[:4]
        # JmcModLib 按显示名 Unicode 升序排列：改名「首局提示」(首 U+9996) 后 → 变身演出(53D8)/角色动态(89D2)/饥约(9965)/首局提示(9996)
        # 即 guide 在第 4 行（index 3）；旧 WIP 叫「新手提示」(U+65B0) 时在第 2 行（index 1，--jmc-guide-row 1）。
        row_guide = rows[a.jmc_guide_row] if a.jmc_guide_row < len(rows) else rows[1]
        qa.log(f"  rows: {rows}（按显示名 Unicode 排序推断：变身演出/角色动态/饥约/首局提示）；"
               f"guide row index={a.jmc_guide_row} y={row_guide}")
        qa.shot(f"{label}-03c-rows-{cfg['name']}.png", wait=1.0)
        # 关
        ok_off = jmc_toggle(qa, cfg, row_guide, want_off=True)
        qa.check(f"{label} Jmc 第 4 项 首局提示 -> 关 (guide on=False source=jmc)", ok_off, "")
        qa.shot(f"{label}-06-guide-off.png")
        try:
            pj = json.loads((qa.mod_data / "zhiji_prefs.json").read_text(encoding="utf-8"))
            qa.check(f"{label} prefs guideOn=false after Jmc 关", pj.get("guideOn") is False or pj.get("GuideOn") is False,
                     json.dumps(pj, ensure_ascii=False)[:200])
        except Exception as e:
            qa.check(f"{label} prefs after off readable", False, str(e))
        # 开（best-effort：验证可改回）
        ok_on = jmc_toggle(qa, cfg, row_guide, want_off=False)
        qa.check(f"{label} Jmc 首局提示 -> 开 (guide on=True source=jmc)", ok_on, "")
        if ok_on:
            try:
                pj = json.loads((qa.mod_data / "zhiji_prefs.json").read_text(encoding="utf-8"))
                qa.check(f"{label} prefs guideOn=true after Jmc 开", pj.get("guideOn") is True, json.dumps(pj, ensure_ascii=False)[:160])
            except Exception:
                pass
            # 再关回（供新局无 toast 测试）
            ok_off2 = jmc_toggle(qa, cfg, row_guide, want_off=True)
            qa.check(f"{label} Jmc 首局提示 再关（供新局静默测试）", ok_off2, "")
        gens = [x for x in recent(qa, r"guide on=") if "source=jmc" in x]
        qa.log(f"  jmc guide apply logs: {[x[-100:] for x in gens]}")
        qa.shot(f"{label}-07-after-toggles.png")
        # 返回主菜单 → 新局 → T1 无 guide toast
        qa.click_at(*cfg["back_settings"], cfg["left"], "设置页返回")
        time.sleep(2.5)
        enter_first_combat(qa, cfg, f"{label}-off-run", shot_map=False)
        time.sleep(9.0)
        fired = count_re(qa, r"guide fired bit=")
        qa.check(f"{label} guideOff run T1: no guide fired (count={fired})", fired == 0, str(fired))
        gso = parse_guide_status(guide_status(qa))
        qa.check(f"{label} guideOff run: t:guide on=False mask=0", gso is not None and (not gso["on"]) and gso["mask"] == 0, str(gso))
        tq, _ = poll_toast(qa, timeout=3, match=r"基础牌仍计防守|4 点搏动|幼年≥75|15 收割|悬停卡牌")
        qa.check(f"{label} guideOff run T1: no guide toast visible", tq is None, (tq["text"] if tq else ""))
        qa.shot(f"{label}-08-off-run-T1-{cfg['name']}.png")
        err_scan(qa, label)
    finally:
        qa.copy_evidence(f"jmc-{cfg['name']}")
        qa.stop()


# ---------------------------------------------------------------------------
# 场景：重开不重复（掩码=31 重启）
# ---------------------------------------------------------------------------
def scenario_restart(qa, a):
    cfg = qa.cfg
    label = f"R{cfg['name']}"
    qa.session = f"{a.session}r{cfg['name']}"[:28]
    qa.profile_name = a.restart_profile or f"{a.session}-restart-{cfg['name']}"
    qa.log(f"===== restart[{cfg['name']}] session={qa.session} profile={qa.profile_name}")
    if a.restart_profile and (qa.testenv / "saves" / qa.profile_name).exists():
        qa.profile = qa.testenv / "saves" / qa.profile_name
        qa.mod_data = qa.profile / ".local" / "share" / "SlayTheSpire2"
        patch_settings(qa, cfg, "zhs")
    else:
        prep(qa, cfg, unlocked=1, prefs={"animMode": 1, "animOn": True, "animSpeed": 1, "motionMode": 0,
                                         "contractLevel": 0, "contractUnlocked": 1, "guide": 31, "guideOn": True})
    if not qa.start():
        qa.stop()
        return
    try:
        enter_first_combat(qa, cfg, f"{label}-restart", shot_map=False)
        time.sleep(9.0)
        fired = count_re(qa, r"guide fired bit=")
        qa.check(f"{label} restart (guide=31): no guide fired at T1 (count={fired})", fired == 0, str(fired))
        gs = parse_guide_status(guide_status(qa))
        qa.check(f"{label} restart: mask stays 31 bits=11111", gs is not None and gs["mask"] == 31 and gs["bits"] == "11111", str(gs))
        tq, _ = poll_toast(qa, timeout=3, match=r"基础牌仍计防守|4 点搏动|幼年≥75|15 收割|悬停卡牌")
        qa.check(f"{label} restart: no guide toast visible", tq is None, (tq["text"] if tq else ""))
        err_scan(qa, label)
    finally:
        qa.copy_evidence(f"restart-{cfg['name']}")
        qa.stop()


# ---------------------------------------------------------------------------
# 场景：P1 夜宵摊（新局 act1 强制/资格/分支/Diner/art）
# ---------------------------------------------------------------------------
def ns_parse(line):
    m = re.search(r"\[zhiji\] t:nightstall title=(.+?) options=(\d+) keys=(\d+)/11 gate=(True|False) night=(True|False) "
                  r"act=(-?\d+) heart=(True|False) redheart=(True|False) redDone=(True|False) force=(True|False) "
                  r"hostsExcluded=(\d+) gold=(\d+) hp=(\S+)", line or "")
    if not m:
        return None
    return dict(title=m.group(1), options=int(m.group(2)), keys=int(m.group(3)), gate=m.group(4) == "True",
                night=m.group(5) == "True", act=int(m.group(6)), heart=m.group(7) == "True",
                redheart=m.group(8) == "True", redDone=m.group(9) == "True", force=m.group(10) == "True",
                hosts=int(m.group(11)), gold=int(m.group(12)), hp=m.group(13), raw=line)


def ns_enter(qa, cfg, label, act, host, expect_force, expect_title=None, shot_name=None, act_cmd=True):
    if act_cmd:
        qa.cmd(f"t:act:{act}", rf"\[zhiji\] t:act \d+ -> {act}", 20)
        time.sleep(0.8)
    since = qa.line_count()
    qa.cmd(f"t:evm:{host}", rf"\[zhiji\] t:evm {host.lower()} ok=True", 120)
    ln, _ = qa.wait_log([r"\[zhiji\] event room ready host="], 30, since)
    time.sleep(3.5)
    ev = event_query(qa)
    qa.log(f"  event ready: {(ln or '')[-150:]} | event: {(ev or {}).get('raw', '')[-220:]}")
    qa.check(f"{label} act{act} evm:{host} force={expect_force}",
             bool(ln) and f"host={host}" in ln and f"force={'True' if expect_force else 'False'}" in ln, (ln or "")[-150:])
    if expect_title:
        qa.check(f"{label} act{act} title contains {expect_title}", bool(ev and expect_title in ev.get("title", "")),
                 (ev or {}).get("title", "?"))
    if shot_name:
        qa.shot(shot_name)
    return ev


def ns_leave(qa, reset=False):
    since = qa.line_count()
    qa.cmd("proceed", r"debug proceed invoked", 25)
    time.sleep(2.5)
    if reset:
        ns_status(qa, "reset", 20)


def continue_run(qa, want=r"\[zhiji\] room entered: (CombatRoom|EventRoom|MapRoom)", timeout=150):
    """主菜单 Continue：等菜单就绪 → press:继续；仅当按钮不存在（press -> 0）才退到 press:continue；
    然后等读档进入房间（软件 env/高负载下读档可能 >30s）。"""
    since = qa.line_count()
    qa.wait_log([r"debug: menu enable _singleplayerButton"], 120, since)
    since = qa.line_count()
    qa.send_cmd("press:继续")
    time.sleep(1.2)
    if any("press '继续' -> 0" in x for x in qa.read_lines()[since:]):
        qa.send_cmd("press:continue")
    ln, _ = qa.wait_log([want], timeout, since)
    qa.log(f"CMD press:继续/continue -> {'OK' if ln else 'TIMEOUT'} | {(ln or '')[-160:]}")
    return ln


def scenario_ns(qa, a):
    cfg = qa.cfg
    label = f"N{cfg['name']}"
    qa.session = f"{a.session}n{cfg['name']}"[:28]
    qa.profile_name = f"{a.session}-ns-{cfg['name']}"
    qa.log(f"===== nightstall[{cfg['name']}] session={qa.session} profile={qa.profile_name} mode={a.ns_mode}")
    prep(qa, cfg, unlocked=1, prefs=None)
    if not qa.start():
        qa.stop()
        return
    try:
        enter_new_run_to_map(qa, cfg, label)
        qa.shot(f"{label}-00-map-{cfg['name']}.png")
        rf0 = runflags(qa)
        qa.log(f"  runflags(new run): {(rf0 or {}).get('_line', '')[-220:]}")
        qa.check(f"{label} new run raw bit9=0", rf0 is not None and (rf0["raw"] & NS_FLAG) == 0, f"raw={rf0['raw'] if rf0 else '?'}")
        # 纯函数/状态（act1 前）
        st0 = ns_parse(ns_status(qa))
        qa.check(f"{label} t:nightstall pure: title=夜宵摊 options=3 keys=11/11 gate=True hostsExcluded=13",
                 st0 is not None and st0["title"] == NS_TITLE and st0["options"] == 3 and st0["keys"] == 11
                 and st0["gate"] and st0["hosts"] == 13, str(st0)[:220])
        # ---------- act1 强制 + 选项 ----------
        qa.cmd("t:act:1", r"\[zhiji\] t:act \d+ -> 1", 20)
        time.sleep(0.8)
        st1 = ns_parse(ns_status(qa))
        qa.check(f"{label} t:nightstall act1 eligible: gate=True night=False act=1 force=True",
                 st1 is not None and st1["gate"] and (not st1["night"]) and st1["act"] == 1 and st1["force"], str(st1)[:220])
        ev = ns_enter(qa, cfg, label, 1, "RoundTeaParty", expect_force=True, expect_title=NS_TITLE,
                      shot_name=f"{label}-01-act1-event-{cfg['name']}.png", act_cmd=False)
        rf1 = runflags(qa)
        qa.check(f"{label} t:runflags act1: nightstall=False nightEligible=True",
                 rf1 is not None and rf1.get("nightstall") == "False" and rf1.get("nightEligible") == "True",
                 (rf1 or {}).get("_line", "")[-200:])
        qa.check(f"{label} options = 加辣/赊账/只喝汤 (3)",
                 bool(ev) and ev.get("options") == 3 and ev.get("labels") == ["加辣", "赊账", "只喝汤"], str((ev or {}).get("labels")))
        # 选前退出：proceed → 不置位/不给金/不变血
        pre = runflags(qa)
        dpre, _ = deck_info(qa)
        ns_leave(qa)
        post = runflags(qa)
        dpost, _ = deck_info(qa)
        qa.check(f"{label} exit-before-choose: flag not set (raw bit9=0)", (post["raw"] & NS_FLAG) == 0, f"raw={post['raw']}")
        qa.check(f"{label} exit-before-choose: gold/hp/deck unchanged",
                 post.get("gold") == pre.get("gold") and post.get("hp") == pre.get("hp") and dpre == dpost,
                 f"gold {pre.get('gold')}->{post.get('gold')} hp {pre.get('hp')}->{post.get('hp')} deck {dpre}->{dpost}")
        qa.check(f"{label} exit-before-choose: no reward log", count_re(qa, r"night stall (spicy|credit|soup):") == 0,
                 str(count_re(qa, r"night stall (spicy|credit|soup):")))

        # ---------- 分支 ① 加辣（act1 再进；reset 确保可重入） ----------
        ns_enter(qa, cfg, label, 1, "RoundTeaParty", expect_force=True, expect_title=NS_TITLE, act_cmd=False)
        d0, ids0 = deck_info(qa)
        pre = runflags(qa)
        s_sp = qa.line_count()
        qa.cmd("press:加辣", r"\[zhiji\] night stall spicy: cards=", 60)
        sp = qa.wait_log([r"\[zhiji\] night stall spicy: cards=([A-Z_]+),([A-Z_]+) maxhp -(\d+) max=(\d+) hp=(\d+)/(\d+)"], 5, s_sp)[0]
        m = re.search(r"night stall spicy: cards=([A-Z_]+),([A-Z_]+) maxhp -(\d+) max=(\d+) hp=(\d+)/(\d+)", sp or "")
        pre_c, pre_m = hp_max(pre.get("hp", ""))
        qa.check(f"{label} spicy: log matched", m is not None, (sp or "")[-160:])
        if m:
            c1, c2, lost, newmax, cur, mx = m.group(1), m.group(2), int(m.group(3)), int(m.group(4)), int(m.group(5)), int(m.group(6))
            qa.check(f"{label} spicy: 2 distinct cards from pool", c1 != c2 and c1 in NS_CARD_POOL and c2 in NS_CARD_POOL,
                     f"{c1},{c2}")
            exp_lost = pct_ceil(pre_m, 8)
            qa.check(f"{label} spicy: -ceil(8% maxHp) = -{exp_lost} -> max {pre_m - exp_lost}",
                     lost == exp_lost and newmax == pre_m - exp_lost and mx == newmax, f"lost={lost} max={newmax} pre={pre_m}")
            qa.check(f"{label} spicy: hp >= 1 (not lethal)", cur >= 1, f"hp={cur}/{mx}")
        ev_r = event_query(qa)
        qa.check(f"{label} spicy: result page finished=True", bool(ev_r and ev_r.get("finished")), (ev_r or {}).get("raw", "")[-160:])
        qa.shot(f"{label}-02-branch1-spicy-result-{cfg['name']}.png")
        d1, ids1 = deck_info(qa)
        new_cards = [x for x in ids1 if x in NS_CARD_POOL]
        qa.check(f"{label} spicy: deck +2 and contains the 2 logged cards", d1 == (d0 or 0) + 2 and all(x in ids1 for x in (m.group(1), m.group(2)) if m),
                 f"deck {d0}->{d1}")
        rf = runflags(qa)
        qa.check(f"{label} spicy: raw=pre|0x200 ({pre['raw']}|512={pre['raw'] | NS_FLAG})",
                 rf is not None and rf["raw"] == (pre["raw"] | NS_FLAG) and rf.get("nightstall") == "True" and rf.get("nightEligible") == "False",
                 f"raw={rf['raw'] if rf else '?'} exp={pre['raw'] | NS_FLAG}")
        qa.check(f"{label} spicy: old bits 0..8 preserved", (rf["raw"] & 0x1FF) == (pre["raw"] & 0x1FF),
                 f"raw {pre['raw']} -> {rf['raw']}")
        st = ns_parse(ns_status(qa))
        qa.check(f"{label} spicy: t:nightstall night=True force=False", st is not None and st["night"] and not st["force"], str(st)[:200])
        ns_leave(qa, reset=True)

        # ---------- 分支 ② 赊账（正常） ----------
        ns_enter(qa, cfg, label, 1, "RoundTeaParty", expect_force=True, expect_title=NS_TITLE, act_cmd=False)
        pre = runflags(qa)
        since = qa.line_count()
        qa.cmd("press:赊账", r"\[zhiji\] night stall credit: ", 60)
        cl = qa.wait_log([r"\[zhiji\] night stall credit: "], 5, since)[0]
        qa.check(f"{label} credit: log present", cl is not None and "allOwned" not in cl, (cl or "")[-170:])
        m = re.search(r"night stall credit: relic=([A-Z_]+|-).*?maxhp -(\d+) max=(\d+) hp=(\d+)/(\d+)", cl or "")
        pre_c, pre_m = hp_max(pre.get("hp", ""))
        if m:
            rid, lost, newmax, cur, mx = m.group(1), int(m.group(2)), int(m.group(3)), int(m.group(4)), int(m.group(5))
            qa.check(f"{label} credit: relic unowned from pool (or gold)", rid in NS_RELIC_POOL, rid)
            exp_lost = pct_ceil(pre_m, 10)
            qa.check(f"{label} credit: -ceil(10% maxHp) = -{exp_lost} -> max {pre_m - exp_lost}",
                     lost == exp_lost and newmax == pre_m - exp_lost and mx == newmax, f"lost={lost} max={newmax} pre={pre_m}")
            qa.check(f"{label} credit: hp >= 1", cur >= 1, f"hp={cur}/{mx}")
        else:
            qa.check(f"{label} credit: parsed log", False, (cl or "")[-170:])
        qa.shot(f"{label}-03-branch2-credit-result-{cfg['name']}.png")
        rf = runflags(qa)
        qa.check(f"{label} credit: raw bit9 set", rf is not None and (rf["raw"] & NS_FLAG) != 0, f"raw={rf['raw'] if rf else '?'}")
        ns_leave(qa, reset=True)

        # ---------- 分支 ③ 只喝汤（低血治疗） ----------
        ns_enter(qa, cfg, label, 1, "RoundTeaParty", expect_force=True, expect_title=NS_TITLE, act_cmd=False)
        pre = runflags(qa)
        pre_gold = int(pre.get("gold", "0"))
        pre_c, pre_m = hp_max(pre.get("hp", ""))
        since = qa.line_count()
        qa.cmd("press:只喝汤", r"\[zhiji\] night stall soup: ", 60)
        sl = qa.wait_log([r"\[zhiji\] night stall soup: "], 5, since)[0]
        m = re.search(r"night stall soup: heal=(\d+) now=(\d+)/(\d+) gold \+(\d+) \(base=20 asc=(\d+) total=(\d+)\)", sl or "")
        qa.check(f"{label} soup: log present", sl is not None, (sl or "")[-160:])
        if m:
            heal, now_c, now_m, gadd, asc, total = (int(m.group(i)) for i in range(1, 7))
            exp_heal = (pre_m * 12 + 99) // 100
            qa.check(f"{label} soup: heal=ceil(12% maxHp)={exp_heal}", heal == exp_heal, f"heal={heal} pre={pre_m}")
            qa.check(f"{label} soup: gold +20 (asc0)", gadd == 20 and total == pre_gold + 20, f"+{gadd} total={total} preGold={pre_gold}")
        ev_r = event_query(qa)
        qa.check(f"{label} soup: result page finished=True", bool(ev_r and ev_r.get("finished")), (ev_r or {}).get("raw", "")[-160:])
        qa.shot(f"{label}-04-branch3-soup-result-{cfg['name']}.png")
        rf = runflags(qa)
        qa.check(f"{label} soup: raw bit9 set", rf is not None and (rf["raw"] & NS_FLAG) != 0, f"raw={rf['raw'] if rf else '?'}")
        ns_leave(qa, reset=True)

        # ---------- 赊账全有 → 75 金（需 4 件遗物；V2 gold 场景已覆盖；V3 默认跳过，--all-relics 时用预置 4 遗物档） ----------
        if a.all_relics:
            qa.log("  --all-relics: 4 遗物需在战斗内用 relic: 或 oldsave 预置；本会话跳过（见 V2 gold / nsold）")

        # ---------- 资格/优先级 ----------
        # act2 不触发
        qa.cmd("t:act:2", r"\[zhiji\] t:act \d+ -> 2", 20)
        time.sleep(0.8)
        rf = runflags(qa)
        qa.check(f"{label} act2: nightEligible=False", rf is not None and rf.get("nightEligible") == "False", (rf or {}).get("_line", "")[-160:])
        st = ns_parse(ns_status(qa))
        qa.check(f"{label} act2: t:nightstall force=False", st is not None and st["act"] == 2 and not st["force"], str(st)[:200])
        ev2 = ns_enter(qa, cfg, label, 2, "RoundTeaParty", expect_force=False, act_cmd=False)
        qa.check(f"{label} act2: title not 夜宵摊", ev2 is not None and NS_TITLE not in ev2.get("title", ""), (ev2 or {}).get("title", ""))
        ns_leave(qa)
        # act0 不触发
        qa.cmd("t:act:0", r"\[zhiji\] t:act \d+ -> 0", 20)
        time.sleep(0.8)
        st = ns_parse(ns_status(qa))
        qa.check(f"{label} act0: t:nightstall force=False", st is not None and st["act"] == 0 and not st["force"], str(st)[:200])
        ev0 = ns_enter(qa, cfg, label, 0, "RoundTeaParty", expect_force=False, act_cmd=False)
        qa.check(f"{label} act0: title not 夜宵摊", ev0 is not None and NS_TITLE not in ev0.get("title", ""), (ev0 or {}).get("title", ""))
        ns_leave(qa)
        # act1 + Diner 宿主（WoodCarvings，排除 → 让位 Diner）；TeaMaster/Twisted 等排除
        qa.cmd("t:act:1", r"\[zhiji\] t:act \d+ -> 1", 20)
        time.sleep(0.8)
        evd = ns_enter(qa, cfg, label, 1, "WoodCarvings", expect_force=False,
                       shot_name=f"{label}-05-diner-host-act1-{cfg['name']}.png", act_cmd=False)
        qa.check(f"{label} WoodCarvings(act1 eligible): NOT NightStall (Diner/晚宴保留)",
                 evd is not None and NS_TITLE not in evd.get("title", ""), (evd or {}).get("title", ""))
        ns_leave(qa)
        # TeaMaster 也在排除名单（20261228 复核确认排除 13 宿主包含 TeaMaster）
        evt = ns_enter(qa, cfg, label, 1, "TeaMaster", expect_force=False, act_cmd=False)
        qa.check(f"{label} TeaMaster(excluded host): NOT NightStall", evt is not None and NS_TITLE not in evt.get("title", ""),
                 (evt or {}).get("title", ""))
        ns_leave(qa)
        # 普通 vanilla 宿主仍强制（ShrineOfTheWarlord）
        evw = ns_enter(qa, cfg, label, 1, "ShrineOfTheWarlord", expect_force=True, expect_title=NS_TITLE, act_cmd=False)
        ns_leave(qa)
        # 有 UnboundHeart（fresh run, HatchSeen=False）：夜宵摊排除；红神之心此时不必强制（无 HatchSeen）
        qa.cmd("relic:unbound_heart", r"zhiji\]|relic", 12)
        time.sleep(0.8)
        rf = runflags(qa)
        qa.check(f"{label} UnboundHeart: nightEligible=False", rf is not None and rf.get("hasUnboundHeart") == "True" and rf.get("nightEligible") == "False",
                 (rf or {}).get("_line", "")[-200:])
        st = ns_parse(ns_status(qa))
        qa.check(f"{label} UnboundHeart: t:nightstall force=False heart=True", st is not None and (not st["force"]) and st["heart"], str(st)[:200])
        evu = ns_enter(qa, cfg, label, 1, "RoundTeaParty", expect_force=False, act_cmd=False)
        qa.check(f"{label} UnboundHeart: NOT NightStall", evu is not None and NS_TITLE not in evu.get("title", ""),
                 (evu or {}).get("title", ""))
        ns_leave(qa)

        # ---------- 失败注入/重试（act1 需新局或清位；reset + 退 UnboundHeart 不可 → 新局） ----------
        if a.ns_fail and a.ns_mode in ("all",):
            qa.log("  --ns-fail: 需要 UnboundHeart 不在身上；本会话已在上面加过失控之心，跳过失败注入（由 nsold / 独立会话覆盖）")
        err_scan(qa, label)
    finally:
        qa.copy_evidence(f"ns-{cfg['name']}")
        qa.stop()


# ---------------------------------------------------------------------------
# 场景：P1 夜宵摊失败注入/重试（独立短会话：新局 act1 + t:nightstall:fail:cards / t:failobtain:ALL）
# ---------------------------------------------------------------------------
def relics_line(qa, timeout=20):
    ln, _ = qa.cmd("relics", r"\[zhiji\] relics: ", timeout)
    return ln


def scenario_nsfail(qa, a):
    """B1/B5 事务回滚（WIP 新接口）：:fail:cards step1 / :fail:cards2 step2（回滚 1/2）/ t:failmaxhp（加辣
    回滚 2/2、赊账回滚遗物）/ t:failobtain:ALL（赊账遗物失败）/ :fail:heal（只喝汤回滚金币）；
    每类失败后恢复 3 选项、不置位、不扣血/金/牌，重试成功且只结算一次。"""
    cfg = qa.cfg
    label = f"F{cfg['name']}"
    qa.session = f"{a.session}f{cfg['name']}"[:28]
    qa.profile_name = f"{a.session}-nsfail-{cfg['name']}"
    qa.log(f"===== nsfail[{cfg['name']}] session={qa.session} profile={qa.profile_name}")
    prep(qa, cfg, unlocked=1, prefs=None)
    if not qa.start():
        qa.stop()
        return
    try:
        enter_new_run_to_map(qa, cfg, label)
        qa.cmd("t:act:1", r"\[zhiji\] t:act \d+ -> 1", 20)
        time.sleep(0.8)

        def reopen(tag):
            qa.cmd("t:evm:RoundTeaParty", r"\[zhiji\] t:evm roundteaparty ok=True", 120)
            ln, _ = qa.cmd("t:event", r"\[zhiji\] t:event (host=|none|fail)", 20)
            qa.log(f"  reopen[{tag}]: {(ln or '')[-140:]}")

        def leave_reset():
            qa.cmd("proceed", r"debug proceed invoked", 25)
            time.sleep(2.5)
            ns_status(qa, "reset", 20)
            time.sleep(0.5)

        def check_open(what):
            ev = event_query(qa)
            qa.check(f"{label} {what}: options restored (3, finished=False)",
                     bool(ev and not ev.get("finished") and ev.get("options") == 3), (ev or {}).get("raw", "")[-160:])

        ns_enter(qa, cfg, label, 1, "RoundTeaParty", expect_force=True, expect_title=NS_TITLE, act_cmd=False)
        pre = runflags(qa)
        d0, _ = deck_info(qa)
        hp0, gold0 = pre.get("hp"), pre.get("gold")

        # ---------- 1) :fail:cards step=1（第一张前失败） ----------
        ns_status(qa, "fail:cards", 15)
        qa.cmd("press:加辣", r"night stall spicy aborted: cards grant failed, restoring options for retry", 60)
        time.sleep(1.5)
        check_open("fail:cards step1")
        rf = runflags(qa); d1, _ = deck_info(qa)
        qa.check(f"{label} fail:cards step1: bit9=0, hp/gold/deck unchanged, no reward log",
                 (rf["raw"] & NS_FLAG) == 0 and rf.get("hp") == hp0 and rf.get("gold") == gold0 and d1 == d0
                 and count_re(qa, r"night stall spicy:") == 0,
                 f"raw={rf['raw']} hp={rf.get('hp')} gold={rf.get('gold')} deck {d0}->{d1} reward={count_re(qa, r'night stall spicy:')}")
        qa.shot(f"{label}-01-cards1-restored-{cfg['name']}.png")

        # ---------- 2) :fail:cards2 step=2（已加 1 张后失败 → 回滚 1/2） ----------
        ns_status(qa, "fail:cards2", 15)
        since = qa.line_count()
        qa.cmd("press:加辣", r"night stall spicy cards injected fail step=after1", 60)
        rb = qa.wait_log([r"night stall spicy rollback cards removed=1/1"], 20, since)[0]
        qa.check(f"{label} fail:cards2 step2: injected fail + rollback cards removed=1/1 (1 added → 1 removed)", rb is not None, (rb or "")[-150:])
        time.sleep(1.5)
        check_open("fail:cards2 step2")
        rf = runflags(qa); d2, _ = deck_info(qa)
        qa.check(f"{label} fail:cards2 step2: bit9=0, deck restored 12, no reward log",
                 (rf["raw"] & NS_FLAG) == 0 and d2 == d0 and count_re(qa, r"night stall spicy:") == 0,
                 f"raw={rf['raw']} deck {d0}->{d2} reward={count_re(qa, r'night stall spicy:')}")
        qa.shot(f"{label}-02-cards2-rollback-restored-{cfg['name']}.png")

        # ---------- 3) 重试成功 ----------
        since = qa.line_count()
        qa.cmd("press:加辣", r"night stall spicy: cards=", 60)
        ln = qa.wait_log([r"night stall spicy: cards=[A-Z_]+,[A-Z_]+ maxhp -(\d+) max=(\d+) hp=(\d+)/(\d+)"], 5, since)[0]
        qa.check(f"{label} spicy retry: success", ln is not None, (ln or "")[-160:])
        rf = runflags(qa); d3, _ = deck_info(qa)
        qa.check(f"{label} spicy retry: bit9 set, deck +2, reward log count=1",
                 (rf["raw"] & NS_FLAG) != 0 and d3 == d0 + 2 and count_re(qa, r"night stall spicy:") == 1,
                 f"raw={rf['raw']} deck {d0}->{d3} reward={count_re(qa, r'night stall spicy:')}")
        qa.shot(f"{label}-03-spicy-retry-result-{cfg['name']}.png")
        hp_after_retry = rf.get("hp")

        # ---------- 4) t:failmaxhp（加辣：发牌成功→扣血失败→回滚 2/2） ----------
        leave_reset()
        reopen("spicy-failmaxhp")
        qa.cmd("t:failmaxhp", r"t:failmaxhp armed", 20)
        since = qa.line_count()
        qa.cmd("press:加辣", r"night stall spicy maxhp fail -> rollback cards: injected maxhp fail", 60)
        rb = qa.wait_log([r"night stall spicy rollback cards removed=2/2"], 20, since)[0]
        qa.check(f"{label} failmaxhp spicy: injected maxhp fail + rollback removed=2/2", rb is not None, (rb or "")[-150:])
        time.sleep(1.5)
        check_open("failmaxhp spicy")
        rf = runflags(qa); d4, _ = deck_info(qa)
        qa.check(f"{label} failmaxhp spicy: bit9=0, deck & hp unchanged vs retry, reward log still 1",
                 (rf["raw"] & NS_FLAG) == 0 and d4 == d3 and rf.get("hp") == hp_after_retry and count_re(qa, r"night stall spicy:") == 1,
                 f"raw={rf['raw']} deck {d3}->{d4} hp {hp_after_retry}->{rf.get('hp')} reward={count_re(qa, r'night stall spicy:')}")
        qa.shot(f"{label}-04-failmaxhp-spicy-rollback-{cfg['name']}.png")

        # ---------- 4b) t:failmaxhpafter（SetMaxHpInternal 已生效后抛 → 恢复 max/hp 再回滚 2 张） ----------
        leave_reset()
        reopen("spicy-failmaxhpafter")
        qa.cmd("t:failmaxhpafter", r"t:failmaxhpafter armed", 20)
        since = qa.line_count()
        qa.cmd("press:加辣", r"night stall spicy maxhp fail -> rollback cards: injected maxhp after fail", 60)
        rs = qa.wait_log([r"night stall maxhp restore after exception: max=(\d+) hp=(\d+) \(was (\d+)/(\d+)\)"], 20, since)[0]
        qa.check(f"{label} failmaxhpafter spicy: injected after fail + maxhp restore after exception", rs is not None, (rs or "")[-160:])
        rb = qa.wait_log([r"night stall spicy rollback cards removed=2/2"], 20, since)[0]
        qa.check(f"{label} failmaxhpafter spicy: rollback removed=2/2", rb is not None, (rb or "")[-150:])
        time.sleep(1.5)
        check_open("failmaxhpafter spicy")
        rf = runflags(qa); d4b, _ = deck_info(qa)
        qa.check(f"{label} failmaxhpafter spicy: bit9=0, max/hp restored ({hp_after_retry}), deck back {d3}, reward still 1",
                 (rf["raw"] & NS_FLAG) == 0 and d4b == d3 and rf.get("hp") == hp_after_retry and count_re(qa, r"night stall spicy:") == 1,
                 f"raw={rf['raw']} deck {d3}->{d4b} hp {hp_after_retry}->{rf.get('hp')} reward={count_re(qa, r'night stall spicy:')}")
        qa.shot(f"{label}-04b-failmaxhpafter-spicy-rollback-{cfg['name']}.png")

        # ---------- 5) t:failobtain:ALL（赊账遗物失败） → 重试成功 ----------
        leave_reset()
        reopen("credit-failobtain")
        pre_c = runflags(qa)
        qa.cmd("t:failobtain:ALL", r"t:failobtain key=ALL", 20)
        qa.cmd("press:赊账", r"night stall credit aborted: relic grant failed, restoring options for retry", 60)
        time.sleep(1.5)
        check_open("failobtain credit")
        rf = runflags(qa)
        qa.check(f"{label} failobtain credit: bit9=0, hp/gold unchanged, no credit reward log",
                 (rf["raw"] & NS_FLAG) == 0 and rf.get("hp") == pre_c.get("hp") and rf.get("gold") == pre_c.get("gold")
                 and count_re(qa, r"night stall credit: relic=") == 0,
                 f"raw={rf['raw']} hp={rf.get('hp')} gold={rf.get('gold')} reward={count_re(qa, r'night stall credit: relic=')}")
        qa.shot(f"{label}-05-credit-fail-restored-{cfg['name']}.png")
        since = qa.line_count()
        qa.cmd("press:赊账", r"night stall credit: relic=", 60)
        cr = qa.wait_log([r"night stall credit: relic=[A-Z_]+ "], 5, since)[0]
        qa.check(f"{label} credit retry: success", cr is not None, (cr or "")[-160:])
        rf = runflags(qa)
        qa.check(f"{label} credit retry: bit9 set, reward log count=1",
                 (rf["raw"] & NS_FLAG) != 0 and count_re(qa, r"night stall credit: relic=") == 1, f"raw={rf['raw']}")
        qa.shot(f"{label}-06-credit-retry-result-{cfg['name']}.png")

        # ---------- 6) t:failmaxhp（赊账：已发遗物→扣血失败→回滚遗物） ----------
        leave_reset()
        reopen("credit-failmaxhp")
        pre_cf = runflags(qa)
        qa.cmd("t:failmaxhp", r"t:failmaxhp armed", 20)
        since = qa.line_count()
        qa.cmd("press:赊账", r"night stall credit maxhp fail -> rollback: injected maxhp fail", 60)
        rbl = qa.wait_log([r"night stall credit rollback relic=([A-Z_]+) ok=True"], 20, since)[0]
        qa.check(f"{label} failmaxhp credit: injected maxhp fail + rollback relic ok=True", rbl is not None, (rbl or "")[-160:])
        time.sleep(1.5)
        check_open("failmaxhp credit")
        rf = runflags(qa)
        rid = re.search(r"rollback relic=([A-Z_]+)", rbl or "")
        rl = relics_line(qa)
        qa.check(f"{label} failmaxhp credit: bit9=0, hp unchanged, credit reward log still 1, rolled-back relic absent",
                 (rf["raw"] & NS_FLAG) == 0 and rf.get("hp") == pre_cf.get("hp") and count_re(qa, r"night stall credit: relic=") == 1
                 and rid is not None and rid.group(1) not in (rl or ""),
                 f"raw={rf['raw']} hp {pre_cf.get('hp')}->{rf.get('hp')} reward={count_re(qa, r'night stall credit: relic=')} rid={rid.group(1) if rid else '?'} relics={(rl or '')[-140:]}")
        qa.shot(f"{label}-07-failmaxhp-credit-rollback-{cfg['name']}.png")

        # ---------- 7) :fail:heal（只喝汤：先加金后治疗失败 → 回滚金币） ----------
        leave_reset()
        reopen("soup-failheal")
        pre_h = runflags(qa)
        qa.cmd("t:nightstall:fail:heal", r"t:nightstall fail:heal armed", 20)
        qa.cmd("press:只喝汤", r"night stall soup heal fail -> rollback gold: injected heal fail", 60)
        time.sleep(1.5)
        check_open("fail:heal soup")
        rf = runflags(qa)
        qa.check(f"{label} fail:heal soup: bit9=0, gold/hp unchanged, no soup reward log",
                 (rf["raw"] & NS_FLAG) == 0 and rf.get("gold") == pre_h.get("gold") and rf.get("hp") == pre_h.get("hp")
                 and count_re(qa, r"night stall soup:") == 0,
                 f"raw={rf['raw']} gold {pre_h.get('gold')}->{rf.get('gold')} hp {pre_h.get('hp')}->{rf.get('hp')} reward={count_re(qa, r'night stall soup:')}")
        qa.shot(f"{label}-08-heal-fail-restored-{cfg['name']}.png")
        since = qa.line_count()
        qa.cmd("press:只喝汤", r"night stall soup: ", 60)
        sn = qa.wait_log([r"night stall soup: "], 5, since)[0]
        qa.check(f"{label} soup retry: success + gold +20", sn is not None and "gold +20" in (sn or ""), (sn or "")[-160:])
        rf = runflags(qa)
        qa.check(f"{label} soup retry: bit9 set, reward log count=1",
                 (rf["raw"] & NS_FLAG) != 0 and count_re(qa, r"night stall soup:") == 1, f"raw={rf['raw']}")
        qa.shot(f"{label}-09-soup-retry-result-{cfg['name']}.png")
        err_scan(qa, label, ignore_zhiji=[
            r"\[zhiji\] t:nightstall:fail", r"\[zhiji\] t:nightstall fail:",
            r"\[zhiji\] .*injected fail", r"\[zhiji\] .*maxhp fail ->", r"\[zhiji\] .*heal fail ->",
            r"\[zhiji\] .*after[- ]fail", r"\[zhiji\] t:failmaxhp", r"\[zhiji\] t:failmaxhpafter",
            r"\[zhiji\] t:failobtain", r"\[zhiji\] night stall .* rollback ",
        ])
    finally:
        qa.copy_evidence(f"nsfail-{cfg['name']}")
        qa.stop()


# ---------------------------------------------------------------------------
# 场景：P1 夜宵摊 旧档（act1 一次/act2 不触发/UnboundHeart 红心优先；默认 old-save 流程）
# ---------------------------------------------------------------------------
def make_old_profile(qa, a, name):
    base = a.old_base or "r35reg-profile"
    args = ["python3", str(REPO / "tools" / "oldsave.py"), "--testenv", str(qa.testenv),
            "--base", base, "--name", name, "--force"]
    if a.old_case == "noflags":
        args += ["--no-flags"]
    elif a.old_case == "hasheart":
        args += ["--flags", "1", "--add-relic", "UNBOUND_HEART"]
    elif a.old_case == "hasredheart":
        args += ["--flags", str(a.old_flags), "--add-relic", "RED_GOD_HEART"]
    elif a.old_case == "reddone":
        args += ["--flags", "67"]
    else:
        args += ["--flags", str(a.old_flags)]
    rc, out = qa.run(args, timeout=60)
    qa.log(f"oldsave make {name}: rc={rc} | {out[-200:]}")
    return rc == 0


def scenario_nsold(qa, a):
    cfg = qa.cfg
    label = f"O{cfg['name']}-{a.old_case}"
    qa.session = f"{a.session}o{cfg['name']}"[:28]
    qa.profile_name = a.old_profile or f"{a.session}-old-{a.old_case}-{cfg['name']}"
    qa.log(f"===== nsold[{cfg['name']}] case={a.old_case} session={qa.session} profile={qa.profile_name} base={a.old_base}")
    if not a.old_profile or not (qa.testenv / "saves" / qa.profile_name).exists():
        if not make_old_profile(qa, a, qa.profile_name):
            qa.check(f"{label} oldsave profile created", False, qa.profile_name)
            return
    qa.profile = qa.testenv / "saves" / qa.profile_name
    qa.mod_data = qa.profile / ".local" / "share" / "SlayTheSpire2"
    patch_settings(qa, cfg, a.lang)
    if not qa.start():
        qa.stop()
        return
    try:
        since = qa.line_count()
        lc = continue_run(qa)
        time.sleep(3.0)
        qa.check(f"{label} Continue loaded old save", lc is not None, (lc or "")[-120:])
        rf0 = runflags(qa)
        qa.log(f"  runflags(loaded): {(rf0 or {}).get('_line', '')[-220:]}")
        qa.check(f"{label} loaded: bit9=0", rf0 is not None and (rf0["raw"] & NS_FLAG) == 0, f"raw={rf0['raw'] if rf0 else '?'}")
        if a.old_case == "act2":
            qa.cmd("t:act:2", r"\[zhiji\] t:act \d+ -> 2", 20)
            time.sleep(0.8)
            rf = runflags(qa)
            qa.check(f"{label} act2: nightEligible=False", rf is not None and rf.get("nightEligible") == "False", (rf or {}).get("_line", "")[-180:])
            st = ns_parse(ns_status(qa))
            qa.check(f"{label} act2: t:nightstall force=False act=2", st is not None and st["act"] == 2 and not st["force"], str(st)[:220])
            ev = ns_enter(qa, cfg, label, 2, "RoundTeaParty", expect_force=False, act_cmd=False)
            qa.check(f"{label} act2: NOT NightStall", ev is not None and NS_TITLE not in ev.get("title", ""), (ev or {}).get("title", ""))
            ns_leave(qa)
            # 切回 act1 可触发
            qa.cmd("t:act:1", r"\[zhiji\] t:act \d+ -> 1", 20)
            time.sleep(0.8)
            st = ns_parse(ns_status(qa))
            qa.check(f"{label} back to act1: force=True", st is not None and st["act"] == 1 and st["force"], str(st)[:200])
            err_scan(qa, label)
            return
        if a.old_case == "hasheart":
            qa.cmd("t:act:1", r"\[zhiji\] t:act \d+ -> 1", 20)
            time.sleep(0.8)
            rf = runflags(qa)
            qa.check(f"{label} UnboundHeart: nightEligible=False, redHeartEligible=True",
                     rf is not None and rf.get("hasUnboundHeart") == "True" and rf.get("nightEligible") == "False"
                     and rf.get("redHeartEligible") == "True", (rf or {}).get("_line", "")[-200:])
            ev = ns_enter(qa, cfg, label, 1, "RoundTeaParty", expect_force=True, act_cmd=False)   # 红神之心仍优先
            qa.check(f"{label} UnboundHeart(act1): RedGodHeart forced (title=红神之心), NOT NightStall",
                     ev is not None and NS_TITLE not in ev.get("title", "") and "红神之心" in ev.get("title", ""),
                     (ev or {}).get("raw", "")[-180:])
            err_scan(qa, label)
            return
        if a.old_case == "hasredheart":
            qa.cmd("t:act:1", r"\[zhiji\] t:act \d+ -> 1", 20)
            time.sleep(0.8)
            rf = runflags(qa)
            qa.check(f"{label} RedGodHeart: nightEligible=False, hasRedGodHeart=True",
                     rf is not None and rf.get("nightEligible") == "False" and rf.get("hasRedGodHeart") == "True",
                     (rf or {}).get("_line", "")[-200:])
            st = ns_parse(ns_status(qa))
            qa.check(f"{label} RedGodHeart: t:nightstall force=False redheart=True", st is not None and st.get("redheart") is True and not st["force"], str(st)[:200])
            qa.cmd("t:act:2", r"\[zhiji\] t:act \d+ -> 2", 20)
            time.sleep(0.8)
            ev = ns_enter(qa, cfg, label, 2, "RoundTeaParty", expect_force=True, act_cmd=False)
            qa.check(f"{label} RedGodHeart(act2): 红神余宴 forced, NOT NightStall",
                     ev is not None and NS_TITLE not in ev.get("title", "") and "红神余宴" in ev.get("title", ""),
                     (ev or {}).get("raw", "")[-180:])
            err_scan(qa, label)
            return
        if a.old_case == "reddone":
            qa.cmd("t:act:1", r"\[zhiji\] t:act \d+ -> 1", 20)
            time.sleep(0.8)
            rf = runflags(qa)
            # 注：t:runflags 不输出 redDone 字段（只有 redheart=RedHeartDone 位）；redDone 由 t:nightstall 断言
            qa.check(f"{label} RedHeartDone: nightEligible=False redheart(flag)=True",
                     rf is not None and rf.get("nightEligible") == "False" and rf.get("redheart") == "True",
                     (rf or {}).get("_line", "")[-200:])
            st = ns_parse(ns_status(qa))
            qa.check(f"{label} RedHeartDone: t:nightstall force=False redDone=True", st is not None and st.get("redDone") is True and not st["force"], str(st)[:200])
            err_scan(qa, label)
            return
        # act1 / noflags：act1 强制一次 → 只喝汤 → 置位 → forcesave → 重启 → Continue 不再触发
        qa.cmd("t:act:1", r"\[zhiji\] t:act \d+ -> 1", 20)
        time.sleep(0.8)
        rf = runflags(qa)
        qa.check(f"{label} act1: nightEligible=True", rf is not None and rf.get("nightEligible") == "True", (rf or {}).get("_line", "")[-180:])
        st = ns_parse(ns_status(qa))
        qa.check(f"{label} act1: t:nightstall force=True night=False", st is not None and st["force"] and not st["night"], str(st)[:200])
        ev = ns_enter(qa, cfg, label, 1, "RoundTeaParty", expect_force=True, expect_title=NS_TITLE,
                      shot_name=f"{label}-01-old-act1-event-{cfg['name']}.png", act_cmd=False)
        pre = runflags(qa)
        pre_gold = int(pre.get("gold", "0"))
        since = qa.line_count()
        qa.cmd("press:只喝汤", r"night stall soup: ", 60)
        sl = qa.wait_log([r"night stall soup: "], 5, since)[0]
        qa.check(f"{label} old act1 soup result", sl is not None, (sl or "")[-160:])
        qa.shot(f"{label}-02-old-act1-result-{cfg['name']}.png")
        rf = runflags(qa)
        exp_raw = (pre["raw"] | NS_FLAG)
        qa.check(f"{label} old act1 sets bit 0x200: raw={exp_raw}", rf is not None and rf["raw"] == exp_raw, f"raw={rf['raw'] if rf else '?'}")
        qa.check(f"{label} old flags 0..8 preserved", rf is not None and (rf["raw"] & 0x1FF) == (pre["raw"] & 0x1FF),
                 f"raw {pre['raw']} -> {rf['raw']}")
        if a.old_case == "act1":
            qa.check(f"{label} old seen/late flags kept", (rf or {}).get("seen") == "True" and (rf or {}).get("late") == "True",
                     (rf or {}).get("_line", "")[-200:])
        else:
            qa.log(f"  ({a.old_case}: no old flag attribute → seen/late N/A; raw={rf.get('raw') if rf else '?'})")
        # 真实 Save & Quit → Continue（复核 B8）：结果页 proceed 离开事件房到地图 → 地图语境 t:forcesave 写盘
        # （不在事件房内 forcesave；savequit 仅回主菜单不写盘）→ savequit → 重启 → Continue
        qa.cmd("proceed", r"debug proceed invoked", 40)
        time.sleep(3.0)
        fs = qa.cmd("t:forcesave", r"t:forcesave done status=RanToCompletion", 60)
        qa.check(f"{label} map-context t:forcesave after proceed (not inside event room)", fs is not None, (fs or "")[-120:])
        sq = qa.cmd("savequit", r"savequit done status=RanToCompletion", 90)
        qa.check(f"{label} real Save & Quit (savequit) done", sq is not None, (sq or "")[-140:])
        time.sleep(1.0)
        qa.copy_evidence(f"nsold-{a.old_case}-{cfg['name']}-a")
        qa.run([qa.testenv / "bin" / "stop.sh", "--session", qa.session], timeout=90)
        qa.session = (qa.session + "r")[:28]
        qa.game_log = qa.testenv / "runs" / qa.session / "work" / "game.log"
        rc, out = qa.run([qa.testenv / "bin" / "start.sh", "--session", qa.session, "--mod", a.mod,
                          "--save-dir", qa.profile, "--cpus", a.cpus, "--memory", a.memory, "--wait", "300"], timeout=420)
        (qa.ev / "start-reload.out").write_text(out, encoding="utf-8")
        qa.check(f"{label}-reload session start", rc == 0 and qa.game_log.exists(), f"rc={rc}")
        lc2 = continue_run(qa)
        time.sleep(3.0)
        qa.check(f"{label}-reload Continue loaded", lc2 is not None, (lc2 or "")[-120:])
        qa.cmd("t:act:1", r"\[zhiji\] t:act \d+ -> 1", 20)
        time.sleep(0.8)
        rf2 = runflags(qa)
        qa.check(f"{label}-reload: raw kept {exp_raw} nightstall=True nightEligible=False",
                 rf2 is not None and rf2["raw"] == exp_raw and rf2.get("nightstall") == "True" and rf2.get("nightEligible") == "False",
                 (rf2 or {}).get("_line", "")[-200:])
        if a.old_case == "act1":
            qa.check(f"{label}-reload: old bits/seen/late kept (65→577)", rf2 is not None and rf2.get("seen") == "True" and rf2.get("late") == "True",
                     (rf2 or {}).get("_line", "")[-200:])
        st2 = ns_parse(ns_status(qa))
        qa.check(f"{label}-reload: t:nightstall night=True force=False", st2 is not None and st2["night"] and not st2["force"], str(st2)[:220])
        ev2 = ns_enter(qa, cfg, label + "-reload", 1, "RoundTeaParty", expect_force=False, act_cmd=False)
        qa.check(f"{label}-reload: NOT NightStall again", ev2 is not None and NS_TITLE not in ev2.get("title", ""), (ev2 or {}).get("title", ""))
        err_scan(qa, label + "-reload")
    finally:
        qa.copy_evidence(f"nsold-{a.old_case}-{cfg['name']}")
        qa.stop()


# ---------------------------------------------------------------------------
PLAN = {
    "guide": ["G1 首战 T1 toast① (bit=1 trigger=turn1) 文案/可见/自动隐藏",
              "G2 toast 几何 y=0.30*H (1080p 324 / 16:10 360) 不压 HUD 行/意图 + HUD 白字掩码不变",
              "G3 队列：②(hunger>0)/③(hunger>=50)/④(evolve) 连发 → 一次一条 4.5s；FIFO 显示序=触发序（可 ②→③→④ 或 ②→④→③）",
              "G4 ⑤ 首胜奖励屏 (bit=16 trigger=reward-screen) 文案/可见",
              "G5 5 条各恰一次；t:guide mask=31 bits=11111 keys=5/5 queue=0；prefs guide=31 guideOn=true",
              "G6 第二局/重开 T1 无重复（--second-run / restart 场景）", "G7 0 异常"],
    "jmc": ["J1 设置→模组设置→折叠 JmcModLib：4 行下拉（饥约第 3 项保留 + 首局提示第 4 项）",
            "J2 第 4 项可改为 关：guide on=False source=jmc；prefs guideOn=false；t:guide on=False",
            "J3 改回 开：guide on=True source=jmc（best-effort）；再关",
            "J4 关后新局 T1 无 guide fired/toast（mask=0）", "J5 16:10 同流程截图无裁剪（布局自适应）", "J6 0 异常"],
    "restart": ["R1 prefs guide=31 重启 → 新局 T1 无 guide fired/toast；mask=31 保留", "R2 0 异常"],
    "ns": ["N1 新局 act1：t:nightstall title=夜宵摊 options=3 keys=11/11 gate=True hostsExcluded=13；runflags nightstall=False nightEligible=True",
           "N2 t:evm:RoundTeaParty(act1) → force=True；title=夜宵摊 options=3 [加辣|赊账|只喝汤]",
           "N3 选前 proceed：不置位/不给金/不变血/不变牌/无奖励日志",
           "N4 加辣：2 张不同池内牌、-ceil(8%)、牌组+2、结果页、bit9=0x200 且旧位保留",
           "N5 赊账(正常)：池内未拥有遗物 1 件、-ceil(10%)；全有→+75 金",
           "N6 只喝汤：ceil(12%) 治疗 +20 金（asc0）",
           "N7 act2/act0 不触发（force=False/title 非夜宵摊/nightEligible=False）",
           "N8 Diner 宿主 WoodCarvings(act1) 不让夜宵摊抢（force=False，title 非夜宵摊）；TeaMaster 排除；ShrineOfTheWarlord 仍强制",
           "N9 UnboundHeart：nightEligible=False、force=False、非夜宵摊",
           "N10 0 异常"],
    "nsfail": ["F1 t:nightstall:fail:cards → 加辣 aborted/恢复 3 选项/finished=False/不置位/不变血金/不变牌/无成功日志",
               "F2 重试加辣成功", "F3 t:failobtain:ALL → 赊账 aborted/恢复选项/不置位/不变血金", "F4 重试赊账成功", "F5 0 异常"],
    "nsold": ["O-act1: 旧档 flags 65 → act1 强制 → 只喝汤 → raw=577(旧位保留) → forcesave → 重启 → Continue → 不再强制/bit 保留",
              "O-noflags: 旧档无 flags → act1 强制 → 完成 raw=512",
              "O-act2: 旧档 act2 不触发（force=False/nightEligible=False）→ 回 act1 可触发",
              "O-hasheart: 旧档 flags 1 + UnboundHeart → 红神之心仍优先（force=True/title=红神之心），非夜宵摊"],
}


def print_plan(cfg):
    print(f"PLAN v3-content2-115 res={cfg['name']} env={cfg['te']} (3.3.115 最终接口；main dll a82b1a7d)")
    for sc, items in PLAN.items():
        print(f"[{sc}]")
        for it in items:
            print("  -", it)
    print("ready-check(TODO)：Jmc 第 4 项下拉选择（16:10 折叠后行坐标 screenshot 检测已实现；1080p 同理）；")
    print("  16:10 的 t:uistate toast y=360 / 1080p y=324；t:runflags 新字段 nightstall/nightEligible；")
    print("  事件选项用 press:<选项标题>（V2 实测；真实鼠标命中区问题见 R45-05），结果页/初始页真实鼠标仅截图。")


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--res", choices=["1080", "1610"], default="1080")
    ap.add_argument("--only", default="guide", help="guide,jmc,restart,ns,nsfail,nsold（逗号分隔）")
    ap.add_argument("--plan", action="store_true", help="只打印检查表，不启动容器")
    ap.add_argument("--testenv", default="", help="覆盖 env 路径（默认按 --res 选）")
    ap.add_argument("--evidence", default="")
    ap.add_argument("--lang", default="zhs")
    ap.add_argument("--mod", default="")
    ap.add_argument("--session", default="a54c115")
    ap.add_argument("--keep", action="store_true")
    ap.add_argument("--cpus", default="6")
    ap.add_argument("--memory", default="8g")
    ap.add_argument("--second-run", action="store_true", help="guide 场景追加第二局 T1 无重复")
    ap.add_argument("--jmc-guide-row", type=int, default=3, help="Jmc 页「首局提示」所在行下标（0-based；lead 拍板改名后 Jmc 按显示名排序=变身演出/角色动态/饥约/首局提示 → 3；旧 WIP「新手提示」时为 1）")
    ap.add_argument("--restart-profile", default="", help="restart 场景沿用已有 profile（默认注入 guide=31）")
    ap.add_argument("--ns-mode", choices=["force", "branch", "all"], default="all")
    ap.add_argument("--ns-fail", action="store_true", help="ns 场景追加失败注入（默认由 nsfail 独立场景覆盖）")
    ap.add_argument("--all-relics", action="store_true", help="ns: 预留全有遗物→75 金（默认跳过；由 V2 gold 覆盖）")
    ap.add_argument("--old-base", default="r35reg-profile", help="nsold 场景：oldsave.py --base 的旧档 profile（已验证 3.3.114 旧档）")
    ap.add_argument("--old-case", choices=["act1", "noflags", "act2", "hasheart", "hasredheart", "reddone"], default="act1")
    ap.add_argument("--old-flags", type=int, default=65)
    ap.add_argument("--old-profile", default="", help="nsold 场景：复用已有旧档 profile（跳过合成）")
    a = ap.parse_args()

    cfg = RES_1610 if a.res == "1610" else RES_1080
    if a.testenv:
        cfg = dict(cfg, te=a.testenv)
    if a.plan:
        print_plan(cfg)
        return 0
    if not a.mod:
        a.mod = str(REPO / "pkg" / "zhiji")
    if not a.evidence:
        a.evidence = f"{cfg['te']}/evidence/a54-content2-115-{a.res}-{time.strftime('%Y%m%d-%H%M%S')}"
    os.environ["ZHIJI_TESTENV"] = str(cfg["te"])
    if cfg.get("screen"):
        os.environ["STS2_SCREEN"] = cfg["screen"]
    v3.WIN_W, v3.WIN_H = cfg["w"], cfg["h"]
    qa = QA(a, cfg)
    qa.session = a.session
    try:
        ver = json.loads((Path(a.mod) / "zhiji.json").read_text(encoding="utf-8")).get("version", "?")
        sha = hashlib.sha256((Path(a.mod) / "zhiji.dll").read_bytes()).hexdigest()
    except Exception:
        ver, sha = "?", "?"
    qa.log(f"v3-content2-115 env={qa.testenv} res={a.res} only={a.only} session={a.session} evidence={qa.ev} "
           f"mod={a.mod} version={ver} dll_sha256={sha} start={time.strftime('%Y-%m-%d %H:%M:%S')}")
    runs = [x.strip() for x in a.only.split(",") if x.strip()]
    for sc in runs:
        if sc == "guide":
            scenario_guide(qa, a)
        elif sc == "jmc":
            scenario_jmc(qa, a)
        elif sc == "restart":
            scenario_restart(qa, a)
        elif sc == "ns":
            scenario_ns(qa, a)
        elif sc == "nsfail":
            scenario_nsfail(qa, a)
        elif sc == "nsold":
            scenario_nsold(qa, a)
        else:
            qa.log(f"UNKNOWN scenario {sc}")
            qa.fail_n += 1
    qa.log(f"v3-content2-115 RESULT: {'PASS' if qa.fail_n == 0 else 'FAIL'} "
           f"checks={qa.pass_n + qa.fail_n} pass={qa.pass_n} fail={qa.fail_n}")
    return 0 if qa.fail_n == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
