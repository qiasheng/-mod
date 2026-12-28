# 非吱咿角色「真实新局」门控独立复核 — 3.3.111（agent-54，2026-12-27）

> 复核者：agent-54（Ralph 49 / 独立复核 worker）；性质：只读复核 + 新增 QA 工具（不改 `src/`、不改版本号；P1 发现已报 lead/agent-51，lead 定由 agent-47 在 3.3.113 修）。
> 对象：主树 `bcec978`（3.3.111，`pkg/zhiji/zhiji.dll` sha256 `24d4f19d9d3258b1bb1dcbd4a263207c605d3ddff868c65a5b459be04bcce819`，`zhiji.json` 3.3.111）。
> 环境：软件隔离环境 `/home/firefly/zhiji-testenv`（Xvfb 1920×1080，zhs，真实鼠标 + 窗口偏移 workaround；容器 `--cpus 6 --memory 8g`），profile `a54nj`（由 `saves/mod-ready` 复制，预置 `enable_ftues=false`、`zhiji_prefs.json {contractLevel:0, contractUnlocked:5}`）。
> 证据根：`/home/firefly/zhiji-testenv/evidence/a54-nonzhiji-3.3.111/`（`01-charselect-ironclad.png`、`02-map-ironclad.png`、`03-combat-ironclad-window0.png`、`report.txt`、`session/game.log`、`session/zhiji_log.txt`、`session/zhiji_prefs.json`、`session/current_run.save`）。截图与存档副本不提交 git。
> 工具：`tools/v3-nonzhiji.py`（本轮新增；真实鼠标：主菜单单人（775,745）→ 默认 IRONCLAD 不点吱咿 → ✓（1840,780，窗口 -620）→ 真实新局 → 首节点 (906,767) → 首战；断言见 §2）。

## 0. 结论（TL;DR）

| 项 | 结果 | 证据 |
|---|---|---|
| 契约门控（非吱咿不生效） | **PASS**：主菜单 `t:contract:unlock:5`+`t:contract:5`（prefs 5/5）→ 铁甲真实新局 → **无 `contract snapshot`**、**无 `contract enemy hp`**、金币 **99**（不是 1 级薄餐的 75）、药水栏 **3**、`run setup deck n=10` 为铁甲牌（5×STRIKE_IRONCLAD + 4×DEFEND_IRONCLAD + BASH，无 ZHIJI_*） | `session/game.log:332-334,340-341`；`session/current_run.save` |
| 存档/读档面 | **PASS**：`character_id=CHARACTER.IRONCLAD`、`gold=99`、`relics=[RELIC.BURNING_BLOOD]`（无 FleshStilts）、10 张牌无 ZHIJI_*、全文无 `FleshStilts`/`ZhijiContract`；prefs 仍 5/5 未被改写 | `session/current_run.save`、`session/zhiji_prefs.json` |
| 选人页 | **PASS**：初始 `SCREEN select IRONCLAD`，未创建吱咿三开关（`anim/contract toggle created` 0 条） | `01-charselect-ironclad.png`、`session/game.log` |
| 异常 | **PASS**：Exception / patch fail / zhiji fail / Can't add child / already freed / duplicate card 均 0；`patched all hooks ok=128 fail=0 inline=15 contracts=2` | `session/game.log:165` |
| **发现 #3（P1）** | **3.3.111 FAIL（产品缺陷）→ 3.3.113 已修（agent-47 `0f5e3d0`）→ agent-54 独立复测 PASS（§6，26/26）**：3.3.111 非吱咿进战斗后原角色立绘被隐藏、改显示吱咿幼年立绘（`overlay shown red=False … pos=374,562` + `hid player spine nodes=74`）；3.3.113 同流程 `overlay shown red=` 0 条、`hid player spine nodes=` 0 条、截图为铁甲战士立绘 | 3.3.111：`03-combat-ironclad-window0.png`、`session/game.log:367,372`；3.3.113：`evidence/a54-nonzhiji-3.3.113-final/04-combat-ironclad.png`、`report.txt` |
| oldsave / 旧 prefs 默认 | 未在本轮重跑（见 §5；agent-53 3.3.111 `wave10 --only prefs,pet` 35/35 已覆盖 prefs；oldsave 由 wave10 3.3.109 证据 + 3.3.113 复跑） | — |

## 1. 发现 #3（P1，3.3.111 实测；已交 agent-47 在 3.3.113 修）

**现象**：真实铁甲战士新局（prefs select=5/unlocked=5，不选吱咿）→ 地图正常（`02-map-ironclad.png`：铁甲 80/80、金 99、3 药水、无吱咿 HUD）→ 真实鼠标点首节点 → `Creating NCombatRoom with mode=ActiveCombat encounter=NIBBITS_WEAK` → 战斗画面里：

- 玩家位置显示的是**吱咿幼年立绘**（`overlay shown red=False vp=1920x1080 scale=0.74 pos=374,562`，`session/game.log:367`）；
- 原铁甲 Spine 被隐藏（`hid player spine nodes=74`，`session/game.log:372`）；
- 其余正常：血条 80/80、手牌为铁甲牌（痛击/打击/防御）、能量 3/3、金币 99、3 药水、HUD 无吱咿资源行、敌人 Nibbit **42/42**（无 5 级 +20% 的 51/51；`contract enemy hp` 0 条）。
- 截图 `03-combat-ironclad-window0.png`（窗口 (0,0) 全屏截图）。

**代码定位（只读）**：

1. `src/Visuals.cs:1796-1827 SyncOverlayForRoom()`（由 0.25s debug pump 调，`UpdateMapThought`→`SyncOverlayForRoom`）：`showRoom = rt.Contains("Combat")||rt.Contains("Monster")||rt.Contains("Elite")||rt.Contains("Boss")||rt.Contains("Shop")||rt.Contains("Merchant")` → `ShowOverlay(ZhijiStore.CurrentForm() == ZhijiForm.RedGod)`；**没有 `Character.Id.Entry == "ZHIJI"` 门控**（非吱咿战斗/商店都会显示吱咿立绘；商店为逻辑推断，未实测）。
2. `src/Visuals.cs:870-960 UpdateOstySkin()`（被 `DebugTick` 调）：`if (pl != null && pl.Creature != null && HiddenCreature.Count == 0) { var pn = pl.Creature.GetCreatureNode(); ... HidePlayerCreature(pl); }` —— 仅判 `CombatManager.DebugOnlyGetState() != null`，**无角色门控** → 非吱咿战斗中隐藏原角色 Spine；`HidePlayerCreature`（`Visuals.cs:2249`）自身也不校验角色。
3. 对照：`ModEntry.cs:9711-9722 AfterSetUpCombat()` 开头已正确门控（`plG.Character.Id.Entry != "ZHIJI"` 直接 return，注释“只对吱咿生效：否则会改掉原版角色的立绘/数值”），但上述两处独立路径绕开了它。

**修复建议（lead 已交 agent-47，3.3.113）**：① `SyncOverlayForRoom` 开头取 `rs.Players[0]`，非 `ZHIJI` → `if (_overlayWanted) HideOverlay(); return;`；② `UpdateOstySkin` 的 hide-player 块前加同一角色门控（或 `HidePlayerCreature` 自检 `player.Character.Id.Entry == "ZHIJI"`）；③ 可选 `ShowOverlay` 也门控（run 有 player 且非 ZHIJI → return）。不动 O-71/结算/遗物详情隐藏/动画。

**复测口径（3.3.113）**：`tools/v3-nonzhiji.py` 已加断言：非吱咿首战 `overlay shown red=` 0 条、`hid player spine nodes=` 0 条、无 `contract enemy hp`/`contract snapshot`、存档 JSON 断言；另需截图核对铁甲立绘可见（战斗/商店/地图）；地图已覆盖、商店未覆盖（首层不保证商人节点；门控后代码可覆盖 Shop/Merchant）。agent-47 已确认会用同一脚本在修复后补完整 V3。

## 2. 门控验证明细（PASS 部分）

**流程**（`tools/v3-nonzhiji.py --session a54nj --cpus 6 --memory 8g`；软件 env 真实鼠标）：

1. 主菜单 `t:contract:unlock:5` → `t:contract:5` → `t:contract`：
   `t:contract unlock unlocked=5 select=0`、`t:contract select=5 label=5 级 无归`、`t:contract level=5 unlocked=5 select=5 label=5 级 无归`；`zhiji_prefs.json {contractLevel:5, contractUnlocked:5}`。
2. 点击「单人」→ `SCREEN select IRONCLAD name=铁甲战士 embarkDisabled=?`；默认选中铁甲，**不点吱咿**；`anim/contract toggle created` 0 条（开关只在 `characterModel is Zhiji` 时创建）。
3. 点 ✓（game (1840,780)，窗口 (-620,0) → 屏幕 (1220,780)）：`Embarking on a singleplayer IRONCLAD run. Ascension: 0 Seed: A7QGYA7MNQLF`；
   `run setup deck n=10 [STRIKE_IRONCLAD×5 DEFEND_IRONCLAD×4 BASH] asc=0`；**`contract snapshot` 0 条**（`RunSetUpPostfix` 门控生效）。
4. `legacy migrate skip non-zhiji character=IRONCLAD`、`legacy migrate done cards=0 bags=0 dupRelics=0 backfill=0 lateRepair=0 heartRepair=0`。
5. 地图：`room entered: MapRoom`；存档 JSON（`session/current_run.save`）：
   - `players[0].character_id = "CHARACTER.IRONCLAD"`、`gold = 99`、`deck` 10 张（5×CARD.STRIKE_IRONCLAD、4×CARD.DEFEND_IRONCLAD、CARD.BASH，无 ZHIJI_*）、`relics=[RELIC.BURNING_BLOOD]`；
   - `max_potion_count` 键缺省（默认 3）；全文无 `FleshStilts`/`ZhijiContract`。
6. 局内 `t:contract`（`DebugPlayer()` 对非吱咿返回 null → 无 player）：`t:contract level=5 unlocked=5 select=5 label=5 级 无归`（**无 `run=` 后缀**，符合 `StateLine(null)`）；prefs 文件仍 5/5。
7. 首节点 (906,767) 真实鼠标 → `room entered: CombatRoom` → `turn start sync` → 见 §1（Nibbit 42/42、无 `contract enemy hp`）。

**截图证据**：`01-charselect-ironclad.png`（铁甲选人页，无三开关）、`02-map-ironclad.png`（铁甲 80/80、金 99、3 药水、标准地图）、`03-combat-ironclad-window0.png`（铁甲 HUD/手牌与 Nibbit 42/42 正常，但玩家立绘=吱咿幼年 → 发现 #3）。

## 3. 测试台注意（供 3.3.113 复测/后续复用）

1. **`DebugPlayer()` 只返回 ZHIJI**（`ModEntry.cs:6588-6613`：combat state / run state 的 `Players[0]` 必须 `Character.Id.Entry == "ZHIJI"` 才返回）：非吱咿局里 `t:runflags`/`state`/`t:foes`/`t:contract:apply` 以及带 `run=` 的 `t:contract` 都会得到 `t: no player`/`t:runflags no player`（**设计门控，不是 bug**）。非吱咿断言请用：存档 JSON + 日志 + 截图；`t:contract` 在菜单仍可用（prefs 读写），局内只输出 `level=… unlocked=… select=… label=…`（无 run 后缀）。
2. **软件 env 首次新局预载很慢（CPU 瓶颈，非卡死）**：2 核下 `Preloading 'Common' assets... count=727 vfx=96` 实测 **263,688–321,179 ms**（4.4–5.4 分钟）；`characters=ZHIJI` **232,891 ms**；`characters=IRONCLAD`（`--cpus 6`）**126,249 ms**。首跑（`--cpus 2`）在 240s 时截图仍全黑（390 字节 PNG）、`MapRoom` 未出现而假超时；换 `--cpus 6 --memory 8g` 后 Common+characters 约 2 分钟，MapRoom 正常出现。→ 新局 V3 请用 `--cpus 6` 且 MapRoom 等待 ≥600s；读档（Continue）只预载 111 资产（约 3.7s）不受影响。
3. **窗口偏移（软件 env 指针硬限 x≤1279,y≤1023）**：选人页吱咿/✓/地图节点/结束回合在右侧 → 先把窗口 `windowmove -620 0`（16:10 时再配合 y 偏移，见 16:10 报告）。
4. **非吱咿局没有 `turn start sync`**（`ZhijiPowers.Sync` 只在 ZHIJI 路径；agent-47 GPU 3.3.113 V3 证实 `game.log` 无该行）：脚本不再等它，改为 `room entered: CombatRoom` + 引擎 `Creating NCombatRoom` + 固定 5s（`combat_room_created` 断言）。
5. **MapRoom 的 `current_run.save` 是异步落盘的**（agent-47 发现：进入 MapRoom 后立刻读会读不到，随后日志才 `Wrote 39k`）：脚本已改为轮询 ≤30s（15×2s）再读存档 JSON。
6. **软件 env 截图**：窗口从偏移位置移回 (0,0) 后等 ≥3s 并连拍稳定（1.8s 可截到半帧；3.3.112 16:10 复核同坑）；`04-combat-ironclad.png` 已用 `shot_stable`。
7. **首跑 `report.txt` 受上述两点污染**：`a54-nonzhiji-3.3.111/report.txt` 是首跑（2 核、240s 超时 + DebugPlayer 命令超时）的记录，其中 `FAIL map_entered` 等 4 条是脚本时序/断言问题；真实结论以 §1/§2 的日志/存档/截图为准。更新版 `tools/v3-nonzhiji.py` 已改为 `--cpus 6`、600s/360s 等待、去掉 DebugPlayer 依赖、加发现 #3 回归断言（在 3.3.111 上应红、3.3.113 修复后应绿）。

## 4. 本轮新增工具

- `tools/v3-nonzhiji.py`：非吱咿角色真实新局 V3（软件 env/真实鼠标；主菜单 `t:contract` 设 prefs 5/5 → 默认 IRONCLAD 真实新局 → 存档 JSON 断言 → 真实首战 → 发现 #3 回归断言 + 错误扫描；`--mod`/`--cpus`/`--memory`/`--keep`）。在 3.3.111 上，发现 #3 相关 2 条应 FAIL（红）；修复后应全 PASS（绿）。
- 本轮未改 `src/`、版本号、美术、动画；未 push/tag/Release；软件 env 我的会话 `a54nj` 已 stop。

## 6. 3.3.113 修复后独立复测（发现 #3 回归，2026-12-27 04:15）

> 由 agent-47 在 3.3.113 修发现 #3（main `0f5e3d0` + 文档 `cc8886d`；`src/Visuals.cs`：新增 `IsZhijiPlayer`，`SyncOverlayForRoom`/`ShowOverlay`/`UpdateOstySkin` hide-player/`HidePlayerCreature` 四处按 ZHIJI 门控，未改 O-71/结算/遗物详情/动画/美术）。冻结快照 `/home/firefly/zhiji-qa-113-mod`（**dll sha256 `71717eeb50f62b0735c69efcace8bee089ad0d50f8ceca6cf2545c564fd1cc7d`**，`zhiji.json` 3.3.113；main `bin`=`pkg` 同哈希）。环境：私有软件 env `/home/firefly/zhiji-testenv-1610`（1080p、zhs、`--cpus 6`、真实鼠标 + 窗口偏移）、profile 同前（mod-ready 副本 + 菜单 `t:contract:unlock:5`/`t:contract:5`）。

**结果：`evidence/a54-nonzhiji-3.3.113-final/` — 26 PASS / 0 FAIL**（`report.txt`）：

| 断言 | 3.3.111（红测） | 3.3.113（复测） |
|---|---|---|
| `overlay shown red=` 行数 | 1（`pos=374,562`） | **0** ✓ |
| `hid player spine nodes=` 行数 | 1（`nodes=74`） | **0** ✓ |
| 战斗画面立绘 | 吱咿幼年（铁甲被隐藏） | **铁甲战士**（`04-combat-ironclad.png`：80/80、金 99、3 药水、10 张铁甲牌；Nibbit 42/42 无加成） ✓ |
| `contract snapshot` / `contract enemy hp` | 0 / 0 | 0 / 0 ✓（门控仍正确） |
| 存档（post-combat 20,028 B） | IRONCLAD / 无 ZHIJI_*/无 FleshStilts | **character_id=CHARACTER.IRONCLAD、gold=99、relics 仅 BURNING_BLOOD、10 张铁甲牌无 ZHIJI_*、无 FleshStilts/ZhijiContract** ✓ |
| prefs / 异常 | 5/5；0 | 5/5；exception/patch fail/zhiji fail/cant add child/freed/duplicate = **0** ✓ |

- **首跑 `a54-nonzhiji-3.3.113/`**：25 PASS / 1 FAIL，唯一 FAIL 为 `save present`（MapRoom 后立即读，30s 轮询内 `current_run.save` 尚未落盘——脚本时序问题，非产品；随后存档检查全 PASS、P1 四条关键断言均 PASS）。已修脚本：MapRoom 轮询 ≤90s；若仍未落盘不判 FAIL、延迟到战斗后 §8 轮询 ≤60s 再断言（本次即在 post-combat 找到 20,028 字节存档）。高负载（load≈26）下软件 env 首次新局预载约 5 分钟，`current_run.save` 在 MapRoom 后 90s 仍未写、进战斗后才落盘——所以“战斗后读存档”更稳。
- 截图时点：`04-combat-ironclad.png` 仍带「战斗开始」横幅（非吱咿无 `turn start sync`，脚本等 `Creating NCombatRoom`+5s；高负载下开场动画未播完），但铁甲立绘/血条/手牌/金币/药水清晰可辨；首轮 3.3.111 的 `03-combat-ironclad-window0.png` 同状态可对照（当时是吱咿幼年）。
- 商店：未实测（非吱咿 `DebugPlayer()` 返回 null，调试跳房命令不生效；首层无商人节点，真实走到商人层成本高）。`SyncOverlayForRoom` 的 Shop/Merchant 分支与战斗同属非 ZHIJI 早退门控（`0f5e3d0`），为代码级覆盖；地图已实测（`02-map-ironclad.png`：铁甲 80/80、金 99、3 药水、无吱咿 HUD/立绘）。
- 交叉印证：agent-47 GPU 证据 `r62nj-3.3.113/`（24/26，2 脚本失败）、`r62nj2-3.3.113-fixed/`、`r62nv1-final-3.3.113/`、`r62reg7`（204/204）；与本节独立软件 env 复跑结论一致。
- 3.3.111 红测证据保留（`a54-nonzhiji-3.3.111/`）；本报告未改 `src/`/版本/美术，未 push/tag/Release；复测会话 `a54nj3`、首跑 `a54nj2` 均已 stop。

## 5. 未做 / 待复验

- 3.3.113 修复后复测：**已完成**（见 §6；26/26 PASS，发现 #3 关闭）。
- 3.3.113 之后的轮次：如对 `SyncOverlayForRoom` 的商店分支有疑，可在有真实商人节点时补一张非吱咿商店截图（可选，不阻塞）。
- oldsave / 旧 prefs 默认独立复跑（`tools/v2-wave10.sh --only prefs,oldsave`）：本轮未重跑；3.3.111 的 prefs 5/5 已由 agent-53 3.3.111 `wave10 --only prefs,pet`（35/35）覆盖；oldsave 由 3.3.109 证据与 agent-51 的 3.3.112/3.3.113 全量门禁覆盖。
- 16:10 真实新局（0/3/5）与 0 级 HUD 对比：**已完成**，见 `docs/优化/QA-饥约-16x10-3.3.112-独立复核-20261227.md`（3.3.112 冻结 dll `655cf1ac` 干净重跑 95/95 PASS；3.3.111 lv0 16:10 HUD 白字掩码 xor=1 ≤30 逐像素一致；3.3.112 16:10 返回箭头 (75,890) 不触发开关）。
- 3.3.113（agent-47）修复发现 #3 后的非吱咿复测：待提交后进行（用同一 `tools/v3-nonzhiji.py`，断言无 `overlay shown red=` / `hid player spine nodes=`、战斗/商店/地图保留铁甲立绘；本报告在 3.3.111 的证据保留作红测）。


## 7. 3.3.114 最终版非吱咿独立抽查补记（2026-12-28）

> 对象：3.3.114 最终（main `dd1a9d2`；冻结快照 `/home/firefly/zhiji-qa-114-mod`，**dll sha256 `133d42306aeaf87540b31e986ce56b2a47fe1963190b52d0bd7cb49f838cde71`**，`zhiji.json` 3.3.114；main `bin`=`pkg`）。3.3.113→3.3.114 源码改动仅 O-80（新增 `src/LegacyDeck.cs` + `src/ModEntry.cs` MigrateLegacyRun BRACE 指纹门控 + 版本行），**`src/Visuals.cs`/overlay/隐藏 Spine 门控未动**。环境同 §6：私有软件 env `/home/firefly/zhiji-testenv-1610`（1080p、zhs、`--cpus 6`、真实鼠标+窗口偏移），profile 同前（mod-ready + prefs 5/5）。

- **结果：`evidence/a54-nonzhiji-3.3.114/` — 26 PASS / 0 FAIL**（`report.txt`）。关键断言与 3.3.113-final 完全一致：
  - `overlay shown red=` **0**、`hid player spine nodes=` **0**（发现 #3 保持修复）；
  - 无 `contract snapshot`、无 `contract enemy hp`、`t:contract` 5/5 且无 `run=`；`run setup deck n=10` 全铁甲牌（5×STRIKE_IRONCLAD、4×DEFEND_IRONCLAD、BASH）无 ZHIJI_*；
  - 战斗截图 `04-combat-ironclad.png`（1920×1080）为**铁甲战士立绘**（80/80、金 99、3 药水、10 牌、Nibbit 42/42、无吱咿幼年/无吱咿 HUD）；
  - 存档（post-combat 轮询到 **19,716 B**）`save character is IRONCLAD`、`save has no ZHIJI_* cards`、`save has no FleshStilts/ZhijiContract`；prefs 5/5 不变；exception/patch fail/zhiji fail/cant add child/freed/duplicate=0（`invalid_task_id` 0、`error_line` 1 为启动噪声）。
- **O-80 直接影响**：日志 `[zhiji] legacy migrate skip non-zhiji character=IRONCLAD` 后 `legacy migrate done cards=0 bags=0 dupRelics=0 backfill=0 lateRepair=0 heartRepair=0`；无 `kept CARD.BRACE as vanilla`、无卡牌迁移 → 非吱咿新局仍是 0 操作，O-80 的 BRACE 指纹门控不触及 §6 结论。
- 版本/差异：仅 dll 哈希（`71717eeb…`→`133d4230…`）与 `entry build 3.3.114` 不同；地图截图 `02-map-ironclad.png`（铁甲 80/80、金 99、3 药水、无吱咿 HUD/立绘）正常。3.3.111 红测证据（`a54-nonzhiji-3.3.111/`）与 3.3.113 证据保留。
- 过程注记：首次 08:57 启动的两个容器于 08:59:45 被会话中断清理（entry.log `signal received`/`cleanup done`，无有效结论）；09:17:37 以 `setsid` 重启，09:25 完成，本证据为重启后产物；会话 `a54nj4` 已 stop。
- 限制同 §6：商店非吱咿未实测（首层无商人、DebugPlayer null 不能跳房；`SyncOverlayForRoom` Shop/Merchant 由同一非 ZHIJI 早退门控覆盖）；未改 src/版本/美术；未 push/tag/Release。
