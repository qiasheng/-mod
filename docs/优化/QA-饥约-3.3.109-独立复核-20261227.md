# 饥约（3.3.109）独立复核 — QA 报告（agent-53，2026-12-27）

> 复核者：agent-53（Ralph 48 / 本轮独立复核 worker）；性质：**只读复核 + 新增测试工具**（不改 `src/`、不改版本号；发现 bug 报 lead 定版本）。
> 对象：3.3.109「饥约」0–5 级（`git 9f4c7d5`；测试台修正 `4994695`/`93b9f87`；注释更正 `5a5a064`，代码行为不变）。
> **版本冻结**：主树在本轮中途升级到 3.3.110（`22707ac`/`e268239`，dll `3d7e7f26…`）；为保证 3.3.109 复核证据不混版，§1–§6 的 3.3.109 证据全部基于**冻结的 3.3.109 mod 快照** `/home/firefly/zhiji-qa-109-mod`（`zhiji.json` version=3.3.109，`zhiji.dll` sha256 `4c3bb91e…`；由 3.3.109 会话容器内副本复制，含 art）；V3 用 `tools/v3-contract-newrun.py --mod /home/firefly/zhiji-qa-109-mod`。**3.3.110 的复验另见 §10**（主树 `pkg/zhiji`，dll `3d7e7f26…`）。
> 环境：软件隔离环境 `/home/firefly/zhiji-testenv`（1920×1080，zhs；真实鼠标 + 窗口偏移方案）；GPU 隔离环境由 agent-50/51 使用（单 GPU 会话串行），本复核未占用 GPU。软件 env 在 01:55 后同时有 e2e/oldsave QA 会话，V3 预载变慢（等待已放宽；见 §7）。
> 证据根：`/home/firefly/zhiji-testenv/evidence/`（`a53v1-3.3.109/`、`wave10-a53w10-*`、`wave10-a53w10b-*`、`wave10-a53w10c-*`、`wave10-a53w10d-*`、`a53c-3.3.109-newrun-final/`）；截图不提交 git。
> 实现/设计文档（`docs/优化/饥约-实现设计.md` §13 实现记录、`审计.md`/`进度.md` 等）由 agent-51 在写；本报告只写自己的新文件，不改其文档。

## 0. 结论（TL;DR）

| 项 | 结果 | 证据 |
|---|---|---|
| V1 静态审计（独立复跑） | **全绿**；与 agent-51 的 `r56v1-3.3.109/v1-audit.txt` 逐行 diff=0 | `evidence/a53v1-3.3.109/` |
| 旧档无 `ZhijiContract` + 无 prefs | **PASS**：`run=0`、无 `contract snapshot`、无 `contract enemy hp`、`evolve feast=13`（0 级旧公式）、无血祭 | `wave10-a53w10b-20261227-010619/oldsave` |
| prefs 缺键/越界/损坏 | **4/5 PASS**；`contractLevel:-3` 被读成 **3**（应为 0）→ **Bug #1（P2）** | `wave10-a53w10-20261227-005232/prefs-neg99` |
| 2 级有血肉（3.5%） | **PASS**（`FAMINE_POWER` 预览 == `t:famine loss` == ceil(maxHp×3.5%)；中途改选不改当前局） | 见 §4 |
| 4 级血祭边界（hp=9/1） | **PASS**（9→8 cost=1；1 留 1 cost=0；不致死、不加搏动） | 见 §5 |
| 真实新局 0/1/3/5 + 第三开关 + 读档 | **PASS 90/90**（冻结 3.3.109；软件 env 1920×1080 zhs 真实鼠标） | `a53c-3.3.109-newrun-final/` |
| 发现 #2（UI 观察） | 选人页第三个开关 (60,768) **压住返回箭头**（返回箭头中心点击会命中「饥约」开关；见 §6.2） | 截图 `L5-01-charselect-toggle.png` 等 |
| 慢宴(3级)×失控之心 | **实测**：正常牌组抽 5、慢宴不作用（无 `reddraw done`/`turn draw intercepted`/`-> 4`；手牌 4–5，4=15% 自动出牌）；与 lead 决策一致，无需改代码 | `a53unb-3.3.111/`、`a53unb2-3.3.111/`（§11） |
| 3.3.112 复查（独立 1080p 聚焦 QA） | 返回箭头恢复 + 第三开关右移 (140,768)（arrow 14/14）；Jmc unlocked=1 选 5 级 → 钳到 1 并回写（9/9；同页下拉缓存残留，关闭重开/重启后显示 1 级）；0 级 HUD 与 3.3.109 软件 1080p baseline 白字掩码 **xor=1/7308**；0 Exception | `a53b-3.3.112/`（§12） |
| 读档语义（引擎反编译） | 机制说明**更正**（见 §2；行为无 bug） | `/tmp/sts2-decomp53` |

**发现的问题**：
- **Bug #1（P2，已修）**：损坏/手改 prefs 的负数解析（`-3` 读成 `3`；正常写入不会产生负数）。lead 定由 agent-47 在 **3.3.110** 修；agent-47 的 3.3.110 证据 `wave10-r62pf2` 5/5（`neg99 → 0/5`），本复核在 **3.3.111** 上独立复跑 `wave10 --only prefs,pet` → **35/35 PASS**（`neg99 → t:contract level=0 unlocked=5 select=0 label=关`），见 §10。
- **发现 #2（P2，UI 重叠；未修）**：选人页第三个开关「饥约」(60,768–300,820) 压住原「返回箭头」中心；真实鼠标点箭头中心 (82,780) 会触发 `contract toggle clicked` 而不是返回（实测 `toggle_triggered=True went_back=False`，`evidence/a53-arrowprobe-3.3.109/`）。不阻断新局/开关功能；建议 3.3.112 把三开关整体上移/右移，并复测 1080p+16:10。详见 §6.2。
**非问题但需更正文档**：`RunSetUpPostfix`/`CreateCreature` 的“读档进战斗不重建”描述不准确（引擎读档进战斗会重建敌人并从 base 各加成一次，非叠加；见 §2；agent-51 已在 `5a5a064` 更正注释）。

## 1. V1 静态审计（独立复跑）

命令：`tools/v2.sh audit`（dotnet 9，Release）+ `python3 tools/audit/deadcode.py` + `python3 tools/audit/orphanloc.py`，输出在 `evidence/a53v1-3.3.109/`。

```
AUDIT cards=106 missingTitle=0 missingDesc=0 missingVar=0 noVars=9 notUpgradable=2 upTested=104 upFail=0 upNoop=0 upTextMissing=0
ART dir=…/pkg/zhiji/art files=324 cards=106 baseOwn=106 baseFallback=0 baseMissing=0 upOwn=106 upFallback=0 upMissing=0
RELICART mapped=31 missing=0 noBig=0
POTION potions=6 missingTitle=0 missingDesc=0 missingVar=0 iconsMissing=0 poolType=True rarities=Common:3,Rare:1,Uncommon:2
LOC entries=228 inline=0 notes=106 tips=310 keywords=16 tipsBad=0
COUNTS cards=106 relics=31 powers=27 potions=6
IDCONFLICT refs cards=725 relics=316 powers=322 potions=69 / conflicts=0
HOOKS regs=109 resolved=109 hooks=109 failed=0 skipped=0 inline=11 contracts=2 uncounted=0
SETTINGS … ok=True   MOTION … ok=True   ASC … ok=True
CONTRACT names=[关/1 级 薄餐/2 级 饥肠/3 级 慢宴/4 级 血祭/5 级 无归] flags=0:FFFFF,1:TFFFF,2:TTFFF,3:TTTFF,4:TTTTF,5:TTTTT enemy100=[100/104/108/112/116/120] e252=283 e7=9 selfK=[0.06/0.07/0.035/0.03] red=[5/5/5/4/4/4] gifts=4/3/5:8 conv=5/2/12 bloodRite=14/10/1/0/0/1 revertHeal=19/9/0/0/0 potions=2/1/3/1 … eventsLeft=0 eventsCalls=11 ok=True
POOL cards=106 common=38 uncommon=38 rare=17 basic=4 redgod=9 … cardPool=True relicPoolType=True validate=True ok=True
DEADCODE publicHooks=153 dead=0 / privateMethods=192 dead=0 / publicMethods=272 dead=0
ORPHANLOC events keys=159 orphans=0 duplicates=0 allow=0
dll sha256 9dd77c63a5d7e9b69a3648ab8bc2d1a776f557929f98894e571c2d67da272622（V1 时 pkg/zhiji/zhiji.dll）
```

- 与 agent-51 的 `r56v1-3.3.109/v1-audit.txt` 去掉 Sentry/VERSION 行后 **diff 0 行**。
- V1 时构建：`/home/firefly/dotnet9/dotnet build zhiji.csproj` → 0 error / 0 warning；`bin/zhiji.dll` = `pkg/zhiji/zhiji.dll`。
- 之后 agent-51 的 `5a5a064` 仅改 `src/ModEntry.cs` 注释并重建：dll `4c3bb91e…`（行为不变；本报告 §3–§6 的会话使用该版本或 9dd77c63，证据 game.log 均有 `entry build 3.3.109`、`hooks ok=128 fail=0`）。

## 2. 引擎复核：读档进战斗的语义（更正文档，不是 bug）

**反编译依据**（`refs/sts2.dll` → `/tmp/sts2-decomp53`，v0.115.0）：

1. `CombatRoom.FromSerializable(SerializableRoom, IRunState)`（`MegaCrit.Sts2.Core.Rooms/CombatRoom.cs:676`）用
   `new CombatRoom(encounterModel, runState)` 构建——**没有**把 `ShouldCreateCombat` 置 false；`ShouldCreateCombat`（`CombatRoom.cs:637`）默认 **true**，整个程序集里只有 `EventCombatSynchronizer`（事件战斗）会置 false。
2. `StartCombat`（`CombatRoom.cs:350-416`）在 `ShouldCreateCombat` 为 true 时对 `Encounter.MonstersWithSlots` 逐个
   `CombatState.CreateCreature(...)`（`:389-393`），然后才 `CombatManager.SetUpCombat(...)`（`:416`）。
3. `SerializableRoom`/`SerializableRun` 不保存战斗内敌人当前 HP（`CombatRoom.ToSerializable` 只存 `EncounterState`/奖励等，`CombatRoom.cs:770+`）；读档后敌人从 base 重新生成。

**结论**：读档（Continue）回到一个战斗房间时，敌人会**重新** `CreateCreature`，`CombatCreateCreaturePostfix` 会从 base 再各加一次 `ceil(base×4%×lv)`。因为每次都从 base 重算，**HP 与读档前相同、不是 2×**；`contract enemy hp` 日志会再出现一组；`contract snapshot`（`RunSetUpPostfix` 只在 `SetUpNewSingleplayer`）不会重算，金币/药水栏也不重扣。战中召唤/转阶段（`_turnState != null`）仍不加成。

- 因此 `src/ModEntry.cs` 原注释“读档进战斗（ShouldCreateCombat=false）不调用 CreateCreature”“不会二次加成”不准确；agent-51 已在 `5a5a064` 更正为“读档会重建并从 base 再各加成一次、非叠加；快照/金币/药水栏不重算”。
- 本复核的真实读档证据见 §6（`--reload-level`）：读档后 `contract enemy hp` 行数 +n（n=该遭遇敌人数）、数值 = base+ceil(base×4%×lv)、`t:foes` HP 与读档前相同、`contract snapshot` 条数不变、`t:contract run=lv`、`t:runflags gold` 不变。
- 对 wave9 的提示：设计 §7.2 的 `contract_midcombat_reload` 若断言“不出现第二次 `contract enemy hp`”会与引擎实际相悖；应断言“第二次仍按 base 各加成一次、HP 不叠加/不变，snapshot 不重写”。

## 3. prefs 缺键 / 越界 / 损坏（`tools/v2-wave10.sh --only prefs`）

脚本：`tools/v2-wave10.sh`（本轮新增，V2 边界门禁，软件 env，每例独立 profile/会话）。prefs 文件：`<profile>/.local/share/SlayTheSpire2/zhiji_prefs.json`（`user://zhiji_prefs.json`）；读取入口 `t:contract`（主菜单，此时无 `run=`）。

| 用例 | prefs 内容 | 期望（设计 §3.2/§7.4） | 实测 3.3.109 | 结果 |
|---|---|---|---|---|
| `old` | 文件不存在（旧 prefs 缺键） | `level=0 unlocked=1` | `t:contract level=0 unlocked=1 select=0 label=关` | **PASS** |
| `neg99` | `{"contractLevel":-3,"contractUnlocked":99,…}` | `level=0 unlocked=5` | `t:contract level=3 unlocked=5 select=3 label=3 级 慢宴`；`prefs loaded … contract=3/5` | **FAIL（Bug #1）** |
| `lv5only` | `{"contractLevel":5,…}`（缺 unlocked） | unlocked=1 → level 钳到 1 | `t:contract level=1 unlocked=1 select=1 label=1 级 薄餐` | **PASS** |
| `lv3low` | `contractLevel=3, contractUnlocked=2` | level 钳到 2 | `t:contract level=2 unlocked=2 select=2 label=2 级 饥肠` | **PASS** |
| `unl0` | `contractLevel=0, contractUnlocked=0` | unlocked 钳到 1 | `t:contract level=0 unlocked=1 select=0 label=关` | **PASS** |

**Bug #1（P2，已确认，交 3.3.110 / agent-47）**
- 现象：`contractLevel` 为负数时负号被忽略，`-3` 读成 `3`，实际把玩家带到 3 级慢宴而不是 0 级；若 `contractUnlocked` 足够大（如 99→5），即生效。期望按设计“越界值一律钳制”为 `level=0`。
- 根因：`src/State.cs` `ZhijiPrefs.Load()` 的 3.3.109 新增解析从冒号后**只收集数字**（`ch >= '0' && ch <= '9'`），遇到 `-` 时缓冲区为空继续扫描，随后读到 `3`。正常 `Save()` 只写 0..5，所以只影响手改/损坏 prefs。
- 最小复现：复制任意 profile（如 `r35reg-profile`）→ 写上面 `neg99` 的 prefs → 启动 → `t:contract`。
- 证据：`evidence/wave10-a53w10-20261227-005232/prefs-neg99/game.log`（`[zhiji] t:contract level=3 unlocked=5 select=3 label=3 级 慢宴`）与 `zhiji_log.txt`（`prefs loaded mode=1 animOn=True speed=1 motion=0 contract=3/5`）；`report.txt` 的 `FAIL prefs/neg99`。
- 修复/复验：agent-47 在 3.3.110 用带符号解析（可选 `+/-`/空白）替换；修复后运行 `ZHIJI_TESTENV=/home/firefly/zhiji-testenv tools/v2-wave10.sh --only prefs --prefix a53v11` 应 5/5 PASS（`neg99` → `level=0 unlocked=5`）。

## 4. 旧档（无 `ZhijiContract`）与旧 prefs（`--only oldsave`）

- 合成：`tools/oldsave.py --base r35reg-profile --remove-relic …`（只留 `FLESH_STILTS`，去掉 `zhiji_debug/zhiji_hpmult`）；确认 `current_run.save` **不含** `ZhijiContract` 字段（旧档）。
- 结果（`evidence/wave10-a53w10b-20261227-010619/oldsave/`，**全部 PASS**）：
  - 主菜单 `t:contract level=0 unlocked=1 select=0 label=关`（无 prefs 文件）。
  - `press:continue` → `run=0 runLabel=关`；**无** `contract snapshot` 行。
  - `t:enc:SLIMES_WEAK@3` → 无 `contract enemy hp` 行（`0`）。
  - `t:forcedodge:never` → `pulse:400`（`hunger 0→100`，`pulse 0`、`stand 20`）→ `evolve`：`debug evolve form=RedGod … feast=13`，`evolve relic stilts +8`（0 级旧公式）；无 `contract blood rite`。
  - 该会话的 `press:continue` 等了约 3 分钟（软件 env 预载 `characters=ZHIJI` 190 资产）；脚本已把读档等待放宽到 420s 并等待真实玩家回合能量（见 §7 测试台注意）。

## 5. 2 级有血肉 3.5% 与 4 级血祭边界（`--only pet` / `--only bloodedge`）

（结果与环境见下；脚本 `tools/v2-wave10.sh`）

### 5.1 `pet`（2 级「饥肠」+ 血肉在场）
- 流程：clean profile → `press:continue` 进战斗（`BYGONE_EFFIGY_ELITE`）→ `t:contract:unlock:2` → `t:contract:2` → `t:contract:apply:2` → `give:FEED_GUEST` → `play:FEED_GUEST`（`osty=4/4`）→ `t:forcedodge:never` → `pulse:400`（hunger=100）→ `powers` 读 `FAMINE_POWER` → `t:famine` 读 `loss` → 中途改选（`unlock:5` → `select 4`）→ 新开战 `t:enc:SLIMES_WEAK@3` 核对新敌仍 `lv=2`。
- 断言：`FAMINE_POWER` 预览 == `t:famine loss` == `ceil(maxHp×3.5%)`（maxHp=139 → 5）；`t:contract` 当前局仍 `run=2`；新战斗 `contract enemy hp … (lv=2 …)` 且 N=base+ceil(base×8%)。
- 实测（`evidence/wave10-a53w10c-20261227-012507/pet`；逐项 15 项中 14 PASS）：
  - `give:FEED_GUEST` → `play:FEED_GUEST` → `cpldone … osty=…`、`state … php=137/139 … osty=4/4`（召唤扣 2 血、替身 4/4）。
  - `pulse:400` 后 `hunger=100`、`pulse=1`（余 1）、`stand=20`；`t:famine hunger=100 loss=5` = `ceil(139×3.5%)`（PASS）。
  - 唯一 FAIL 是“`powers` 直接读到 `FAMINE_POWER`”这条测试断言错误（见下）：`pulse:` 只改 `ZhijiState`，不调用 `ZhijiPowers.Sync`，`powers` 里的 `FAMINE_POWER` 是旧值/不存在；不是实现 bug。
  - 修正测试：`pulse:400` 后打一张 `ZHIJI_DEFEND`（1 费，不改饥饿/血肉）触发 `Sync` 再读预览；`wave10-a53w10d`（用第二张 `FEED_GUEST` 触发）已经证明：`FAMINE_POWER=5` + `t:famine loss=5` + `hp 137→132`，且 `FEED_GUEST` 会 `AddHunger(-6)`（100→94，故改用 `ZHIJI_DEFEND`）。
  - 中途改选：`unlock:5` → `t:contract:4` 后 `t:contract … run=2 runLabel=2 级 饥肠` 保持；随后 `t:enc:SLIMES_WEAK@3` 的新敌人仍 `(lv=2 …)`、没有 `(lv=4`（PASS）。
  - 最终干净复跑（`ZHIJI_DEFEND` 触发 Sync）见 §5.3。

### 5.2 `bloodedge`（4 级「血祭」边界）
- 流程：clean profile → 进战斗 → `unlock:4` → `select:4` → `apply:4` → `setph:9` → `war`（发 `CHILDHOOD_END`）→ `play:CHILDHOOD_END` → 断言 `contract blood rite cost=1 hp=9 -> 8 (lv=4)`、`php=8/`、`pulse=0`；再 `normal`（回到 Normal）→ `setph:1` → `war` → `play:CHILDHOOD_END` → 断言 `contract blood rite cost=0 hp=1 (lv=4)`、无 `cost=1 hp=1`、`state php=1/`、无 `: death settle start` 死亡结算。
- 实测（`evidence/wave10-a53w10c-20261227-012507/bloodedge`，**全部 PASS**）：
  - `contract blood rite cost=1 hp=9 -> 8 (lv=4)`；`state … php=8/… pulse=0`；无 `+3 搏动`（`pulse` 保持 0；`powers` 也确认无 `PULSE_POWER` 增长）。
  - `normal` → `debug normal form=Normal`；`war` → `granted CHILDHOOD_END`；第二张 `CHILDHOOD_END` → `contract blood rite cost=0 hp=1 (lv=4)`；无 `cost=1 hp=1`；`state … php=1/…`（存活、未被扣死）；无 `: death settle start`。
  - 首版脚本误把 setup 的 `death settle timer ready` 当成死亡（测试脚本假阳性，已修：只看 `: death settle start`）；`wave10b/bloodedge` 的 11 个断言中 10 PASS、唯一 FAIL 即该假阳性；修正后 wave10c 16/16 PASS。
  - 说明：`play:CHILDHOOD_END`（0 费）即使真实玩家回合尚未开始也能 `TryManualPlay=True`；费用>0 的牌必须等真实回合（§7-2）。

### 5.3 最终干净复跑（pet，`ZHIJI_DEFEND` 触发 Sync）

- 命令：`ZHIJI_TESTENV=/home/firefly/zhiji-testenv tools/v2-wave10.sh --only pet --prefix a53w10e`
- 期望：`give:ZHIJI_DEFEND` → `play:ZHIJI_DEFEND` → `cpldone ZHIJI_DEFEND` → `powers` 中 `FAMINE_POWER=5`、`HUNGER_POWER=100`；`t:famine hunger=100 loss=5`；`t:contract run=2`；中途改选后 `t:enc` 新敌 `lv=2`。
- 实测（`evidence/wave10-a53fin-20261227-023406/pet`，**20/20 PASS**，主树 3.3.111）：`give:FEED_GUEST` → `play:FEED_GUEST` → `osty=4/4`；`pulse:400` → `state` 的 `hunger=100 pulse=1 stand=20`；`give:ZHIJI_DEFEND` → `play:ZHIJI_DEFEND` → `powers … HUNGER_POWER=100 … FAMINE_POWER=5`（预览）；`t:famine hunger=100 loss=5 hp=132`（真实结算，139×3.5%=4.865→5）；`t:contract … run=2 runLabel=2 级 饥肠`；`unlock:5`+`select:4` 后 `run=2` 保持，`t:enc:SLIMES_WEAK@3` 新敌仍 `lv=2`、无 `lv=4`。3.3.109 冻结快照上的同值证据见 `wave10-a53w10c.../pet`（`t:famine loss=5`）与 `wave10-a53w10d.../pet`（`FAMINE_POWER=5`，hunger=94 口径）。

## 6. 真实新局（软件 env 1920×1080 zhs，真实鼠标；冻结 3.3.109 快照 dll `4c3bb91e…`）：0/1/3/5 级 + 第三开关 + 读档

**工具**：`tools/v3-contract-newrun.py --levels 0,1,3,5 --reload-level 3 --lang zhs --mod /home/firefly/zhiji-qa-109-mod --evidence /home/firefly/zhiji-testenv/evidence/a53c-3.3.109-newrun-final`（冻结 3.3.109 快照：version=3.3.109、dll `4c3bb91e…`，含 art；由 3.3.109 会话容器副本复制）。**结果：90/90 PASS，0 FAIL**（`a53c-3.3.109-newrun-final/report.txt` + `run.log` + 每级子目录；截图 1920×1080 不入 git）。

**流程（全程真实鼠标 + xdotool 窗口偏移 (-620,0)，仅截图时临时移回 (0,0)）**：新 profile ← `mod-ready`（预置 `enable_ftues=false`、`language=zhs`；不写 `zhiji_prefs.json` = 旧 prefs 默认 0/1，3/5 级按开启 `unlocked=5` 预写）→ 主菜单点 Singleplayer → 选人页点吱咿 (1320,955) → 进阶解锁 FTUE「了解了」真实鼠标点 (960,882) → 第三开关真实鼠标点 (180,794) N 次（**必须选中吱咿后**，`EnsureAnimToggle` 才创建；见 §7-6）→ 真实鼠标点出战 ✓ (1840,780) → `contract snapshot` → 地图首节点（固定坐标偶发点空，用截图检测节点兜底；见 §7-7）→ 首战 `contract enemy hp` / `t:foes` / `t:contract`。

| 级 | 开关点击（日志顺序） | `contract snapshot`（真实新局） | 首战敌人加成 | `t:foes` | `t:contract` run | 读档 |
|---|---|---|---|---|---|---|
| 0 | 0 次（默认 `unlocked=1`） | `level=0 select=0 unlocked=1 relic=ok gold=99->99 potionSlots=3->3 enemyHpPerLevel=+4%` | NIBBIT base=42（本局随机生命），**0 行** boost（lv0） | hp=42/42（无加成） | run=0 | — |
| 1 | 3 次：**1→0→1**（`unlocked=1` 只循环已解锁级，不越权到 2） | `level=1 select=1 unlocked=1 relic=ok gold=99->75 potionSlots=3->3` | `base=44 -> 46 (lv=1)`（44+ceil(1.76)=46） | hp=46/46 | run=1 | — |
| 3 | 3 次：**1→2→3**（`unlocked=5`） | `level=3 select=3 unlocked=5 relic=ok gold=99->75 potionSlots=3->3` | `base=44 -> 50 (lv=3)`（44+ceil(5.28)=50） | hp=50/50 | run=3 | **PASS**（见下） |
| 5 | 5 次：**1→2→3→4→5**（`unlocked=5`） | `level=5 select=5 unlocked=5 relic=ok gold=99->75 potionSlots=3->2` | `base=44 -> 53 (lv=5)`（44+ceil(8.8)=53） | hp=53/53 | run=5 | — |

**3 级读档（战中 Save&Quit → Continue，真实鼠标：暂停齿轮 (1840,42) → Save and Quit (960,678) → 主菜单 Continue (775,735)）**：
- `save_quit_to_menu`：`menu enable _singleplayerButton` + `Preloading 'Common' Complete`。
- Continue 后 `Creating NCombatRoom … encounter=NIBBITS_WEAK`（重新进入同一战斗，从 base 重建敌人）。
- `contract enemy hp` 行：**before=1 → after=2**（重建后每个敌人再各加成一次；N=50 与读档前相同，**不是 2×**）。
- `contract snapshot` 条数：**before=1 → after=1**（不重写快照）。
- `t:foes`：**读档前 [50] → 读档后 [50]**；`t:contract`：`run=3`；`t:runflags … gold=75 hp=132/132`（金币未重扣到 56/更低）。
- 与 §2 引擎反编译结论完全一致；修正后的设计/注释（`5a5a064`/agent-51 §13）已同步。

**错误扫描（每级，game.log 全文）**：`exception=0`、`patch_fail=0`、`zhiji_fail=0`、`cant_add_child=0`、`already_has_parent=0`、`ncard_already_freed=0`、`duplicate_card=0`；`invalid_task_id=1–2`（启动/预载/Save&Quit，e2e 已知原版噪声）、`error_line=1–12`（`Condition "status < 0"… ERR_CANT_OPEN` 等环境噪声，L3 含 Save/Quit 退出清理）。**0 Exception / 0 patch fail / 0 缺字**（选人页「饥约：5 级 无归」等全部完整显示、无截断；5 级药水栏 3→2 由 snapshot 与 UI 一致）。

**截图**：`L{0,1,3,5}-02-charselect-zhiji.png`（选中吱咿，三开关可见）、`L{0,1,3,5}-01-charselect-toggle.png`（开关点击后，如 L5 显示「饥约：5 级 无归」）、`L{0,1,3,5}-03-combat.png`（首回合战斗）、L3 另有 `L3-04-pause.png`/`L3-05-mainmenu-with-save.png`/`L3-06-after-continue.png`、`L{0,1,3,5}-00-map.png`（首节点检测兜底）。

### 6.2 发现 #2（UI 观察，非 3.3.109 逻辑错；建议后续修）：第三个开关压住返回箭头

- 证据：`a53c-3.3.109-newrun-final/L5-01-charselect-toggle.png`（及 L0/L1/L3 同位置截图）。在 1920×1080 选人页，原「返回箭头」按钮位于左下约 (15–150, 725–835)；3.3.109 新增的第三个开关 `饥约` 位于 (60,768)–(300,820)，覆盖了返回箭头的右半/中心区域。
- 影响：返回箭头中心（约 (82,780)）落在「饥约」按钮上——鼠标点箭头中心会**切换饥约等级**而不是返回；箭头只有左缘一小块（x<60）和上方仍可见/可点。键盘 Esc / 右键等其它返回方式不受影响（待实测确认）；不阻断新局/开关功能（本报告 §6 全 PASS）。
- 建议（不改本轮）：把三开关整体上移（如 y=540/604/668，底边 ≤720，避开箭头 y≥725）或右移/缩小；或在第三个开关出现时右移箭头。同前两开关（640/704）未压住箭头的情况见 3.3.108 截图；需在 1080p 与 16:10 各截一张确认。
- **实测确认**（`evidence/a53-arrowprobe-3.3.109/`，冻结 3.3.109，真实鼠标）：选人页点原返回箭头中心 `(82,780)` → 日志 `prefs saved {…contractLevel:1…}`、`contract level=1 (1 级 薄餐) source=charselect changed-from=0`、`contract toggle clicked level=1 unlocked=5`；未返回主菜单（`PROBE RESULT: toggle_triggered=True went_back=False`）。即返回箭头中心确实被「饥约」开关截获。箭头左上/左缘（x<60 或 y<768）仍可点（未单独实测）；Esc 是否返回未测。
- 严重度：P2（UI/UX 重叠；非崩溃/卡死；仅 3.3.109 新增开关导致）。修复版本由 lead 定（可并入 3.3.112）。

## 7. 测试台注意（供后续 V2/V3 复用）

1. **`normal` 不是 `t:normal`**：形态复位命令是 `normal`（`ModEntry.cs:4466`，日志 `debug normal form=Normal`）；`t:normal` 会落 `t: unknown normal`。wave9 c2/c5 已由 agent-51 在 `4994695` 修正（本复核发现并通知）。
2. **软件 env 读档时 `turn start sync` 会提前**：`AfterSetUpCombat` 的 0.8s 兜底先调用 `OnPlayerTurnStart`（打 `turn start sync`，此时真实玩家回合未开始、`energy=0`），真正 `SetupPlayerTurn` 后 `ResetEnergy` 才补能量并再次调用（打 `turn init skipped dup turn=`）。费用 >0 的牌（如 `FEED_GUEST`）在能量为 0 时 `TryManualPlay` 返回 false（日志 `debug play FEED_GUEST -> False`）；0 费 `CHILDHOOD_END` 不受影响。`tools/v2-wave10.sh` 的 `enter_combat` 现会轮询 `state` 直到 `energy>=1` 再继续。
3. **`pulse:400` 余 1 / `pulse:` 不触发 `ZhijiPowers.Sync`**：`pulse:` 调试命令只改 `ZhijiState`，不调用 `ZhijiPowers.Sync`，所以紧接着 `powers` 读到的 `FAMINE_POWER`/`STAND_POWER` 等预览是旧的（不代表真实结算；真实出牌在 `ZhijiCard.Sync` 末尾刷新）。要验证预览：`pulse:400` 后再打一张会 `Sync` 的牌（如 `ZHIJI_DEFEND`；不要用第二张 `FEED_GUEST`——它会 `AddHunger(-6)`）。`t:famine` 直接按 `SelfK` 重算，不需要 `Sync`。
4. **`pulse:400` 余 1**：`AddPulse(400)` 先给 `Stand` +200（封顶 20），再 `400/4=100` 转饥饿并把 `Pulse` 减到 `0`；若当前 `Pulse` 原本为 1（例如上一场/自然积累），会余 `pulse=1`（wave9 c0/c2 期望 `pulse=0` 的断言已由 agent-51 在 `93b9f87` 调整：用 `pulse:400` 前先确认/或允许余 1；`t:evolve` 的 feast 相应 +1）。本报告的 §4 oldsave 是先 `pulse:400`（饥饿 0→100）→ `evolve feast=13` 的前提是当时 `pulse=0`（clean profile 首次战斗，已实测 PASS）。
5. **读档进战斗会重建敌人**（§2）：`contract enemy hp` 会再记录一组（每个敌人一次、N 不叠加）；快照/金币/药水栏不重算。

6. **第三开关只在选中吱咿后存在**（`CharPatches.cs:174`：`if (characterModel is Zhiji) EnsureAnimToggle()`；初始 IRONCLAD/其它角色选人页没有开关）。V3/人工脚本顺序必须是：点吱咿 → 过进阶 FTUE 弹窗 →（必要时再点吱咿）→ 点 (180,794) N 次 → 点出战 ✓。否则点 (180,794) 无任何反应（本复核首版 V3 因此 L1 失败，已重排；`a53c-3.3.109-newrun/` 为废弃首版）。
7. **选人页首节点固定坐标偶发点空**：e2e 的 `(910,770)` 在软件 env 本次 4 局全部未命中；实际节点中心约 `(906–907, 766–767)`（主要由点击时地图尚未可点/时序造成）。`tools/v3-contract-newrun.py` 改为固定 `(906,767)` 短等 12s，失败即 `L{n}-00-map.png` 截图检测最底行节点兜底（x 620–1880、y≥600）——本报告 §6 的 4 局均由兜底成功进战斗。

## 8. 未做 / 限制 / 待复验

- 16:10 真实新局：**未验证**（本复核为 1920×1080 软件 env）。16:10 仅 agent-51 的 c56s16 覆盖第三开关渲染/`press:饥约` 点击日志/prefs 落盘（`evidence/c56s16-3.3.109-16x10/`）；其文档（`044a525` 等）已按事实改为“16:10 真新局未验证”。
- Jmc「设置 → 模组设置」第三项：本复核已确认注册成功（`settings bridge installed … contractKey=吱咿 Zhiji.zhiji_contract_level contractOptions=关/1 级 薄餐/2 级 饥肠/3 级 慢宴/4 级 血祭/5 级 无归`、`settings push jmc contract label=… ok=True`）；真实鼠标设置页截图由 agent-51 的 GPU V3 覆盖（`evidence/c56vjmc-3.3.109-gpu/`：zhs 模组设置页「变身演出=开/角色动态=完整/饥约=关」）。
- 非吱咿角色新局：需要真实鼠标选其他角色（软件 env 左移窗口后左侧角色不可点、不左移右侧确认不可点，需两次窗口位置切换）；本轮未做，列为待补（逻辑上门控 `Character.Id.Entry == "ZHIJI"` 在 `RunSetUpPostfix`/`CreateCreature`/`OnEnded` 三处均存在，V1 有字段/源码扫描）。
- 5 级 + 晋升 4 药水栏 3→2→1 叠加：真实新局需在选人页选择晋升 4（本轮未走真实晋升选择）；V1 纯函数 `PotionSlotsAfter(5,2)=1` 通过，wave9 c5 apply 3→2 通过；真实新局 5 级 3→2 见 §6。
- 胜利解锁 N+1 / 失败不解锁：wave9 `unlock`/`lose` 由 agent-51 在 GPU 覆盖（本报告不重复）；`t:winrun` 路径的 `OnEnded` postfix 幂等性见 §6 备注（按引擎 `HasRunEnded` 早退 + `runLv == unlocked` 条件；未单独用失败局复跑）。
- 未改任何源码/版本/美术资源/主机状态；未 push/tag/Release；证据截图不提交 git。

## 9. 本轮新增工具

- `tools/v2-wave10.sh`：饥约 V2 边界门禁（prefs 5 例 / oldsave / pet / bloodedge；独立 profile/会话，软件 env 默认；`--only`、`--prefix`、`--evidence`、`--keep`）。
- `tools/v3-contract-newrun.py`：饥约真实新局 V3（软件 env、真实鼠标 + 窗口偏移；`--levels 0,1,3,5`、`--reload-level`、第三开关 0→…→已解锁 循环/不越权、Embark 后 `contract snapshot`、首战 `contract enemy hp`+`t:foes`、Save&Quit→Continue 读档核对、截图、错误扫描）。
- 用法与字段解析见脚本头注释；两者均只读写 `TESTENV/saves/<自己的 profile>`、`TESTENV/runs/<自己的 session>` 与 `TESTENV/evidence/`。
- 注：V3 的 90/90 证据由 `C_MAP_FIRST_NODE=(910,770)`、固定等待 150s 的版本产生（4 局均由兜底节点检测进战斗）；此后仅改为默认 `(906,767)`、固定等待 12s、兜底 90s（仅提速，流程/断言不变），并加 `--mod` 以支持冻结快照（`/home/firefly/zhiji-qa-109-mod`）。


## 10. 3.3.110 / 3.3.111 复验（主树，晚于冻结 3.3.109）

- **3.3.110（`22707ac` 代码 + `e268239` 文档，dll `3d7e7f26…`）**：Bug #1 已修——`src/State.cs` 新增 `TryReadSignedInt`（可选 `+/-`、空白、缺键保持默认），`contractLevel/contractUnlocked` 有符号解析后再按原规则钳制（负 level→0、unlock 99→5、level5 缺 unlock→1、level3/unlock2→2、unlock0→1）。
  - **agent-47 在 3.3.110 上使用同一 `tools/v2-wave10.sh --only prefs`** 的证据：`home/firefly/zhiji-testenv-gpu/evidence/wave10-r62pf2-20261227-011405/` = **10 PASS / 0 FAIL**（5 个 start + 5 个 prefs）；`prefs-neg99` 实际 `t:contract level=0 unlocked=5 select=0 label=关`，`old→0/1`、`lv5only→1/1`、`lv3low→2/2`、`unl0→0/1`。
  - 3.3.110 V1：`evidence/r62v1-3.3.110/`（AUDIT 106/0、HOOKS 109/failed=0、CONTRACT ok、DEADCODE 153/193/275 dead=0、ORPHANLOC 159/0/0）；V2：`r62reg2-3.3.110-regress.txt` **204/204 PASS**；残余硬化（extra-turn 同 TurnNumber 侧守卫、`t:failmaxhp` 红心/WEAR 注入、`allowDuplicate` 8 处预持有、`SetEventFinished` 重载探针）见 `r62reg2-3.3.110-final/`、`wave5-r62p3-*`/`wave5-r62p4-*`（agent-47 主验证；本报告未重复）。
- **3.3.111（`3c96abf` 代码 + `39cc540` 文档，dll `24d4f19d…`）**：
  - 本复核独立复跑 `tools/v2-wave10.sh --only prefs,pet --prefix a53fin`（主树 3.3.111）：`evidence/wave10-a53fin-20261227-023406/` = **35 PASS / 0 FAIL**——prefs 5/5（`neg99 → level=0 unlocked=5 select=0 label=关`）＋ pet 20/20（§5.3）。
  - 本复核独立重跑 V1（`evidence/a53v1-3.3.111/`，dll `24d4f19d…`）：AUDIT 106/upFail=0、HOOKS 109/failed=0、CONTRACT ok（enemy100/e252/selfK/red/gifts/conv/bloodRite/revertHeal/potions 与 3.3.109 相同）、SETTINGS/MOTION/ASC/POOL ok、DEADCODE 153/193/276 dead=0、ORPHANLOC 159/0/0。
  - 3.3.111 为 BLOOD_RAGE 回落 A/B 只读评估（不落盘数值），不改饥约规则。
- **结论**：Bug #1 在 3.3.110 修复、在 3.3.111 上经本复核独立确认；饥约 0–5 功能在 3.3.110/111 无回归。发现 #2（选人页开关压返回箭头）仍开放，建议 3.3.112 修。

## 11. 补记：agent-52 交叉复核的 P2 与缺口（2026-12-27；第 1 项已由本报告实测，其余登记/未测）

> agent-52 只读复核（3.3.109 主树 `39cc540`，含反编译）确认无 P0/P1、Bug #1 修复正确；提出下列 P2/缺口，供 3.3.112 或后续 QA 处理。**2026-12-27 03:00+ 更新**：第 1 项已由 agent-53 实测（见下），其余仍为登记/未测：

1. **慢宴（3 级）× 失控之心：已实测（agent-53，2026-12-27），lead 决策=保持正常牌组抽 5（慢宴不作用，只改文档+wave9 断言）**——设计 §3.4 #6 原写“失控之心 3 级慢宴生效（红神回合抽牌 4）”，与 §2.3（失控走正常牌组抽牌不受影响）矛盾；实现 `DrawInternalPrefix` 先判 `unboundDraw` 直接返回 true（引擎正常抽 5），`AfterSetUpCombat` 置 `Form=RedGod`。
   - **实测（冻结 3.3.111 dll `24d4f19d`；`oldsave --add-relic UNBOUND_HEART` + `t:contract:apply:3`，run=3，`hasUnboundHeart=True`，`state form=RedGod`）**：两轮证据 `evidence/a53unb-3.3.111/`（首轮）与 `evidence/a53unb2-3.3.111/`（延长 settle）。
     - turn1：`t:hand` = 5 张正常牌（ZHIJI_BRACE/FEED_GUEST/ZHIJI_STRIKE×2/PULSE_AID）。
     - apply3 后 turn2：`unbound auto play DRIVE ok=True` → `playing card DRIVE` → `hand refresh cards=4` → `t:hand`=4 张（DEFEND×2/STRIKE/PULSE_AID）**即 5 抽 − 1 自动出牌**。
     - turn3：turn 起点 `hand refresh cards=1`，sleep 20 后 `t:hand`=5 张（DRIVE/DEFEND×2/PULSE_AID/STRIKE），auto play 的 DRIVE 在 t:hand 之后才实际打出（异步）→ 仍 5 抽 − 1 自动出牌。
     - 全程：`reddraw done`=**0**、`turn draw intercepted`=**0**、`reddraw done: … -> 4`=**0**；`unbound auto play` 每次 `ok=True`（15% 概率的自动出牌，异步；首轮 turn2 “4 张” 即此机制/抽牌时序，不是慢宴）。
     - 引擎依据：`CombatManager.baseHandDrawCount=5`（`:5992`）；回合抽牌 `Hook.ModifyHandDraw(...,5m)`→`CardPileCmd.Draw(...,5,fromHandDraw:true)`；`unboundDraw` 直接 return true → 正常抽 5；慢宴 4 只在 `RedDrawAsync`（未走）。Bygone Effigy 只加 Slow/Strength，不减抽牌。
   - **结论**：实现与 lead 决策一致，无需改代码；文档已改为“失控不受慢宴影响”；`tools/v2-wave10.sh` 新增 `--only unbound` 场景（断言 form=RedGod/hasUnboundHeart=True、无 reddraw/intercepted/->4、每回合手牌 ∈ {5,4（自动出牌 1 张）}；不采用“固定 4”以免与异步自动出牌冲突）。
2. **Jmc 选未解锁级显示不一致（3.3.112 已修 + 独立复核，2026-12-27）**：3.3.112 改为 clamped 时 `CallDeferred` 回写 Jmc（同步 SetValue 被 Jmc 重入保护拒绝 ok=False，`ac83d60`）；本报告 §12 在冻结 3.3.112 上实测 unlocked=1 真鼠标选「5 级 无归」→ clamp 到 1、回写 `label=1 级 薄餐 ok=True`、prefs/选人页/下局一致；**同页 Jmc 下拉控件仍缓存显示所选「5 级 无归」**（Jmc 控件不即时刷新，已知限制），关闭设置页重开或重启后显示「1 级 薄餐」。
3. **文档过期**：设计 §7.2 `contract_midcombat_reload` 仍写“`contract enemy hp` 不出现第二次”，与 §13.5 D7（读档重建会再出现一组同值日志）矛盾；本报告 §2/§6 已按 D7 实测（再出现一组、N 同、HP 同、snapshot 仍 1、gold=75 不变）。请 agent-51 修 §7.2 措辞。
4. **测试缺口（非 bug）**：`contract5_asc4`（asc4+lv5 药水 3→2→1，反编译顺序 `ApplyAscensionEffects` 先于 mod postfix，应正确，但无实测）；`contract1_gold_asc`（asc3+lv1 事件 90→67/饭馆 341→255，仅 V1 纯函数+asc0 V2）；`contract_nonzhiji`、`contract_enemy_after`（战中召唤不加成）、`contract_boss_phase`；真新局 lv2/lv4 未走（本报告 V3 为 0/1/3/5）；`tools/v2.sh` 固定 `settings` 断言不含 `contractKey/contractInstalled`；hp=9/1 边界已并入本报告 `wave10 bloodedge`（建议也纳入 wave9）。

## 12. 3.3.112 复查：独立 1080p 聚焦 QA（2026-12-27；冻结快照 dll `655cf1ac…`）

**背景与快照**：3.3.112（代码 `b3dff70`/`0cb2bbc`/`c3fee3b`/`ac83d60`；文档 `0cffe46`、补记 `a1dd80e`/`f4a550f`/`018977c`）修复发现 #2（第三开关 `(140,768)` 240×52，避开返回箭头）、Jmc 未解锁钳制回写（`CallDeferred`）、HUD「饥约 N」、wave9 unbound 断言；另含 agent-54 发现的非吱咿 #3（P1，agent-54 主责）。**本复核冻结快照**：`/home/firefly/zhiji-qa-112-mod`（从 main `pkg/zhiji` 复制；`version=3.3.112`、dll sha256 `655cf1acab785a5c847523357734faab8ee032ee1554a95886edb872da6fa291`），不复用运行中的 main。工具：**`tools/v3-contract-112-qa.py`**（复用 `v3-contract-newrun.py` 的真实鼠标/窗口偏移设施）。证据：`/home/firefly/zhiji-testenv/evidence/a53b-3.3.112/`（软件 env 1920×1080 zhs；我所有会话均已 stop）。
**结果汇总**：**arrow 14/14 PASS；jmc 9/9 PASS；jmcpersist 4/4 PASS；hud0 11/12 PASS（1 项为测试脚本 pattern 误报，实际日志行/掩码均通过，见下）**。

### 12.1 arrow（新位置 + 返回箭头；会话 a53barr；`arrow/`、`arrow-01/02*.png`）
- 选人页（unlocked=5）点 **(82,780)**（原返回箭头中心）：`contract toggle clicked` 计数 0→0；`press:单人` 可再进选人页（`SCREEN select IRONCLAD` 新行）→ **返回成功且不触发饥约**。
- 点 **(100,794)**（旧按钮区 x60..300 但新按钮外 x<140）：**不触发 toggle**；该点落在返回箭头上 → 返回主菜单（`[zhiji] anim toggle hidden`）；`contract toggle clicked` 0→0。
- 新按钮区（旧按钮外）**(360,794)** → `toggle clicked level=1 unlocked=5`；新按钮内 **(180,794)** → `level=2`；中心 **(260,794)** → `level=3`；随后 `t:contract level=3 unlocked=5 select=3 label=3 级 慢宴`。**确认新位置 x=140..380,y=768..820**；截图 `arrow-01-charselect-zhiji.png`（三开关+箭头）、`arrow-02-charselect-lv3.png`（3 级）。
- 错误扫描：exception=0、patch_fail=0、zhiji_fail=0、card-node 错误=0（error_line=3 环境噪声）。
- 备注：首次跑（`arrow-attempt1.log`）因脚本把 (100,794) 的返回误判为“仍在选人页”，后续三击落在主菜单 → 3 项 FAIL；修正返回检测（`anim toggle hidden`）后重跑 **14/14**（`arrow-run2.log`），非产品缺陷。

### 12.2 Jmc（unlocked=1 真鼠标选「5 级 无归」→ 钳到 1 级 + 回写；会话 a53bjmc；`jmc/`、`jmc-*.png`）
- 路径：设置 (775,857) → 模组设置 (1479,113) → 折叠 JmcModLib (1004,369) → 饥约下拉 (1305,855) → **滚轮向下 3 格**（`jmc-05-dropdown-wheel3.png` 可见项为「**5 级 无归**」）→ 点 (1240,912)。
- 日志：`contract level=1 (1 级 薄餐) source=jmc changed-from=0 clamped-to-unlocked=1`（PASS）；延迟回写 `settings push jmc contract label=1 级 薄餐 ok=True`（PASS）；无 `ok=False`、无 `label=2..5 级` 回写；prefs `contractLevel=1, contractUnlocked=1`；`t:contract level=1 unlocked=1 select=1 label=1 级 薄餐`（PASS）；0 exception/patch/zhiji fail。
- **残留（如实记录，P2-2 未完全修）**：**同页 Jmc 下拉控件仍显示刚选的「5 级 无归」**（`jmc-06-after-clamp.png`；与 agent-51 在 2 级观察一致——Jmc 控件缓存不即时刷新）。配置/prefs/选人页/下一局已一致。
- **刷新时机（额外钉死）**：
  - 同会话关闭设置页 → 重开模组设置：下拉显示「**1 级 薄餐**」（`jmc-10-reopen-same-session.png` / `jmc-10-reopen-row.png`）。
  - 重启进程后：下拉显示「**1 级 薄餐**」（`jmcpersist` 4/4 PASS；`jmc-09-reopen-modsettings.png` / `jmc-09-…-row.png`；`jmcpersist` 复用同一 profile，重启后 prefs 仍 level=1、t:contract 1 级、0 exception）。
  - 备注：`jmc-07-after-restart.png` 是重启后先点了 JmcModLib 折叠（上次折叠态被记住 → 变展开）后的截图，未见饥约行；以 `jmc-09`/`jmc-10` 为准。

### 12.3 hud0（0 级真实新局 HUD 与 3.3.109 软件 1080p baseline 白字掩码比对；会话 a53bh0；`hud0/`、`hud-lv0.png`）
- 旧 prefs（无文件）真实新局 0 级：`contract snapshot level=0 select=0 unlocked=1 relic=ok gold=99->99 potionSlots=3->3 enemyHpPerLevel=+4%`；首战进入（固定点 (906,767) 点空→截图兜底 (906,767) 进战斗）。
- `t:hudtext` 实际结果行：`form=Normal rform=Balance atk=0 def=0 debt=0 stand=1 standHint=[替身 1/20] hint=[下次变身→红神·均（攻0/守0）] contract=0 contractHint=[]` → **0 级无「饥约」追加**；`t:hudtest`：`contract0=[] contract1=[饥约 1] contract3=[饥约 3] contract5=[饥约 5] contract9=[饥约 5]`。
- **白字掩码逐像素**：新 `hud-lv0.png` vs 3.3.109 软件 1080p `a53c-3.3.109-newrun-final/L0-03-combat.png`，裁剪 `(0,130,1100,260)`，r,g,b≥200 白字掩码：**xor=1/7308**（≈逐像素一致；1 个白像素差为背景/动画边沿）→ PASS；肉眼皮读两行 HUD 完全相同（`幼年 搏动 1 饥饿 0/100 替身 1/20` / `自助餐 0 收割 0/100 下次变身→红神·均（攻0/守0） 闪避 10%`），无饥约。
- 错误扫描：exception=0、patch_fail=0、zhiji_fail=0、card-node 错误=0（invalid_task_id=2、error_line=3 环境噪声）。
- **测试脚本误报 1 项**：`cmd("t:hudtext", r"\[zhiji\] t:hudtext ")` 先命中通用调度行 `t:hudtext start hp=...` → check 取了 start 行而判 FAIL；已把 pattern 改为 `contract=0 contractHint=\[\]`（脚本已修，未重跑整会话——实际日志行、`t:hudtest`、掩码与截图均为上列 PASS 证据）。故 hud0 实际通过 **12/12**（脚本修正后）。

### 12.4 本批复核边界
- 我未独立复核：HUD 3/5 级显示（agent-51 GPU `v3-contract-b` hud0/hud3/hud5 26/26）、16:10 真新局（agent-54）、非吱咿门控/发现 #3（agent-54，main 已带修）、3.3.112 上 wave9 unbound（agent-51 `wave9-unbound-3.3.112-main/` 21/21；我的 `wave10 --only unbound` 17/17 在 3.3.111 上）。
- 其余缺口（asc4+lv5 药水 3→2→1、asc3+lv1 金币、nonzhiji、enemy_after、boss_phase、lv2/lv4 真新局等）仍见 §11-4，未新增实测。
