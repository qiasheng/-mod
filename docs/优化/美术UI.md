# 吱咿 Zhiji — 美术 / UI 台账

> 本文件记录 `pkg/zhiji/art` 与 UI 相关代码（`Visuals.cs`、`CharPatches.cs`、`Art.cs`、卡面/立绘/事件/排版）的改动、截图证据、备份与许可。
> 规则：美术资源永不提交到 git；新增/修改前先备份；只使用自有或有许可的素材；不删除本地美术目录。
> 当前版本：**3.3.101**（2026-12-26，5 天优化第 43 轮；3.3.100 由 art-applier 接入 16 个非动画文件——初始牌防御/蓄势、`zhiji_bg` 压暗去水印、4 药水小图+4 大图+4 Outline，见 §46；`transform*` 未触碰、美术不入 git）。§35 为 3.3.88 的美术记录（3 个本地文件：`bleed_seep.png`/`bleed_seep_up.png` 派生卡图与 `icon_buff_bleed_seep.png` 能力图标）；§34 为 3.3.87「卡牌特性改悬停浮窗」，§33 为 3.3.86 自有基础牌卡图。

## 0. 备份与回滚

- 基线备份：`/home/firefly/zhiji-art-backup/20261224/art/`（816 个文件，来源为 3.3.58 时点的 `pkg/zhiji/art/`）。
- 最近全量基线：`/home/firefly/zhiji-art-backup/20261225/art/`（3.3.61 新增 47 张 `_up` 后的 863 个文件）。
- 第 4 轮派生源备份：`/home/firefly/zhiji-art-backup/20261226/sources/`（`harvest.png`、`reap_rite.png` 与 `sha256.txt`；本轮只新增 2 个文件，未改源图）。
- 恢复方式（仅本地）：`rsync -a /home/firefly/zhiji-art-backup/20261224/art/ /home/firefly/zhiji-project/pkg/zhiji/art/`（或 `cp -a`），不经过 git。
- 本轮（3.3.59）**未修改/新增/删除任何美术文件**，因此无需从备份恢复；上表备份仍为最新基线。
- 后续修改美术前，先在 `/home/firefly/zhiji-art-backup/` 下新建日期目录（如 `20261226/art/`）备份，再改本地 `pkg/zhiji/art/`，并在本文件记录变更范围。

## 1. 美术资产基线（2026-12-25）

| 类别 | 位置/规模 | 说明 |
|---|---|---|
| 卡图/图标等根级 PNG | `pkg/zhiji/art/*.png` = **212** 个，其中 `*_up.png` = **45** 个 | 卡图、遗物图标、事件图等混合在根级；`_up` 为升级卡图 |
| 动画帧 | `pkg/zhiji/art/anim/` = **169** 个文件 | 幼年/红神/失控 idle/attack/defend/hit/dodge 帧 |
| 变身过场 | `pkg/zhiji/art/transform/` + `transform_back/` = **434** 个文件 | 全屏变身演出帧 |
| 其他 | `summon_skill.webp` 等 | 召唤/技能资源 |
| 总计 | **816** 个文件，约 **92 MB** | 与 `20261224/art` 备份数量一致 |

> 注：92 张卡牌中，根级 PNG 只有 137 张（含 45 张升级图）可用，其余依赖 `CharPatches.cs` / `Art.cs` 的卡图 alias、原版卡图或占位规则；**卡图覆盖率/alias 一致性尚未逐张审计**，列入下轮 W4 待办（见 §4）。

## 2. 本轮 UI 改动（3.3.59）

### 2.1 R5-03 读档回到奖励/地图页时覆盖层立绘泄漏

- **问题**：存档在「战斗获胜、奖励未领取」时退出，Continue 读档会回到奖励页（`NRewardsScreen`）或地图（`NMapScreen`）。此时 `CurrentRoom.RoomType` 仍是 `Monster`，`Visuals.SyncOverlayForRoom()` 只按房间类型判断，会每 0.25s 重新 `ShowOverlay`，把幼年/红神立绘画在奖励页/地图上（旧截图 `r1-map4.png` 可见左侧立绘；奖励页截图见修复前 `r1-reward-reload.png`）。
- **改动（仅 UI 代码，无美术资源）**：
  - `src/Visuals.cs` `SyncOverlayForRoom()`：增加 `uiTop` 判定——`NMapScreen.Instance.Visible`、`PileScreenVisible`、`OverlayScreenVisible` 任一为真时，不自动显示立绘；`showRoom && !uiTop` 才显示。
  - `src/Visuals.cs` `_fullScreenNames` 增加 `NRewardsScreen`（v0.115.0 奖励页类型名）。
- **验证（V2）**：
  - 修复前：读档到奖励页时，日志出现 `overlay shown red=False ...` 后持续显示；地图截图 `shots/r1-map4.png` 左侧有幼年立绘。
  - 修复后：Save&Quit→Continue 到奖励页，日志 01:11:14 `overlay shown red=False` → 01:11:16 `overlay hidden`；截图 `shots/r1-reward-reload2.png` 左侧无 mod 立绘（仅保留原版铁甲战士模型）。
  - 战斗内立绘逻辑未改：`r1-reload2.png` 战斗中红神立绘正常显示；`r1-turn2b.png` 幼年立绘正常。
- **影响范围**：仅覆盖层（战斗内立绘/红神立绘）的自动显示判定；不涉及 `SceneEnabled` 休息点/商人替身、也不改卡图/动画资源。

### 2.2 其他与 UI 相关的确认

- `ShadowCloak` 入池后 HUD 闪避显示 15%（基础 10% + 5%）：`shots/r1-turn2b.png` 左上角状态面板，`powers` 日志见 `SHADOW_CLOAK`。这是数值内容的 UI 呈现，不是美术改动。
- 本轮未改动 `CharPatches.cs`、`Art.cs`、`pkg/zhiji/art/`；`ZHIJI_BRACE` 的卡图 alias（`brace.png/brace_up.png`）沿用 3.3.58。

## 3. 截图证据清单（均在 `/home/firefly/zhiji-testenv/shots/`）

| 文件 | 内容 | 用途 |
|---|---|---|
| `r1-menu.png` | mod 化主菜单（Running Modded. Loaded 2 mods） | 启动基线 |
| `r1-charselect.png` / `r1-charselect3.png` | 选人页（ZHIJI 已解锁/选中；CJK 字体正常） | 角色/字体基线 |
| `r1-combat.png` | 第一场战斗：幼年立绘、HUD 状态面板、手牌、卡面 | 战斗 UI 基线 |
| `r1-cardreward2.png` | 奖励三选一（饥饿共鸣 / 暴食本能 / Inflame） | 卡面/中文字体/奖励 UI |
| `r1-hatch.png` / `r1-hatch3.png` | 孵化事件初始页 / 签下名字后的 ACCEPT 页 | 事件 UI（标题/正文/选项） |
| `r1-turn2b.png` | 第 2 回合：HUD「下回合自伤 -2」、闪避 15%、5 张手牌 | HUD 与闪避/隐藏数值 |
| `r1-reload2.png` | 读档后战斗中红神立绘 + 失控附魔徽标 | 读档后战斗 UI |
| `r1-map4.png` | **修复前**：读档后地图左上角出现幼年立绘 | R5-03 修复前证据 |
| `r1-reward-reload2.png` | **修复后**：读档回到奖励页，无 mod 立绘 | R5-03 修复后证据 |
| `r1-pause4.png` | 暂停菜单（Resume/Settings/Give Up/Save and Quit） | 读档流程 |

> 截图均为 1920×1080 PNG（容器内 `import -window root`），只保存在测试环境；不提交进仓库。

## 4. UI/美术观察与待办（不阻塞本轮）

1. **卡图覆盖率未审**：92 张卡 vs 137 张卡图（含 45 张升级图）；需逐张对照 `CardPortrait` alias、原版卡图与 `_up` 缺失，至少确认没有“升级后仍显示未升级卡图”的明显问题。
2. **手牌底部文本裁切**：1080p 下 5 张手牌的卡面描述靠近底部（`r1-turn2b.png`），部分描述被屏幕边缘裁掉；需对照原版同屏手牌是否一致，再决定是否调手牌布局/描述字号。未改动，避免引入布局回归。
3. **事件初始页标题**：孵化事件初始页标题为「孵化完成」，而正文仍是“合同推过来/尚未签字”的初始描述；标题与页面语义略打架。属于 UX 文案，不是美术资源；下轮可考虑初始页用事件名（如「红神的摇篮」）、签下后切「孵化完成」。
4. **悬停说明/词条窗**：机制词条悬停、卡牌升级前后卡面（R2-06/R3-01）尚未做 V3 截图验证；需鼠标悬停或用 `t:...` 辅助。
5. **图标一致性**：遗物图标映射（`ModEntry.cs` 的 `RelicKey`/`RelicOrigin` 表）中部分遗物复用原版图标；本轮新增入池的 `SatedStomach`（`icon_feast`）与 `ShadowCloak`（`icon_dodge`）沿用既有图标，需在 V3 中确认显示正确。
6. **色盲/对比度**：状态面板与卡面颜色仅在 1080p 截图上肉眼确认；未做系统对比度审计。

## 5. 许可与来源

- 现有 `pkg/zhiji/art/` 全部为项目既有本地资产（见 2026-10-27 版权处理记录与 2026-12-24 备份）；本轮未新增、未替换任何外部素材。
- 后续新增美术必须自有或取得许可，并在本文件登记：文件名、来源、许可、修改范围、备份位置、验证截图。
- 美术文件不进入 git；仓库中只保留源码、代码生成的图形/文字与文档。

## 6. 第 2 轮（2026-12-25，3.3.60）

- **未修改/新增/删除任何 `pkg/zhiji/art/` 文件**；未改 `Visuals.cs`/`CharPatches.cs` 的 UI 绘制逻辑（仅删除 `CharPatches.RelicIcon` 的 2 个死分支，不影响正常显示）。
- **O-02 三张新入池卡的卡图**：`CardPortrait` 先按 `Id.Entry` 查独立贴图，再走 alias 兜底；`pkg/zhiji/art/` 已有 `drive_guard.png`、`drive_guard_up.png`、`pulse_strike.png`、`pulse_strike_up.png`、`escape_cover.png`、`escape_cover_up.png`（2026-10-27 基线文件），因此 `DriveGuard/PulseStrike/EscapeCover` 显示自己的卡图，不使用主卡 alias。V1 证据：文件存在 + `CharPatches.CardPortrait` 优先查 `{ID}_up`/`{ID}`；未做本轮新卡卡面截图（商店/卡池 V2 未随机到三新卡）。下一轮 V3：`give:DRIVE_GUARD/ESCAPE_COVER/PULSE_STRIKE` 后截图确认画面与升级 `_up` 图。
- **卡面/文本重排**：
  - 新卡描述（驱力·援护/搏动打击/逃离·掩护）在 V2 中检查：`desc` 输出无重复“消耗”，引擎 `Exhaust` 行只出现一次（首版手写“消耗”导致重复，已删）。
  - `zhiji_brace.description` 由“最多+18”改为“最多+6”；`pulse_aid.description` 由“最多6点”改“最多3点”；`pulse_power/PULSE_POWER.description` 与机制词条“骰点”由“最多+4”改“最多+3”——与 `AddPulse` 4:1 转换后的实际 cap 3 一致（UI 文案）。
  - 机制词条悬停窗：`tips DRIVE` 输出 title=`机制说明`、正文（空放—… / 搏动—每 4 点转化…自然余数 0~3；使骰点最多 +3），V2 确认数据源正常；HUD 悬停窗截图 `shots/r2-rewards.png`（搏动/戏服替身/无休止饥饿/饥馑反噬/迫切饥饿）；卡牌本体的词条窗截图留待 V3。
- **截图清单（第 2 轮，均在 `/home/firefly/zhiji-testenv/shots/`，副本在 `evidence/r2-3.3.60/`）**：
  - `r2-menu.png`、`r2-hand.png`、`r2-hover-card.png`、`r2-hover2.png`（Drive 卡悬停放大，卡图/描述渲染正常）
  - `r2-drag-self.png`、`r2-dragself2.png`、`r2-post-drag.png`（拖拽目标箭头指向玩家、目标高亮；无 WM 自动释放路径的现场）
  - `r2-shop-open.png`（持失控之心：商店出现召唤牌 唤醒血肉/增殖；商店 UI 正常）、`r2old-shop.png`（未持失控之心：无召唤牌）
  - `r2-after-endturn.png`、`r2-rewards.png`（HUD 机制悬停窗、敌人 Dead 状态）、`r2-reward2.png`（Loot 页）、`r2-map.png`
- **下一轮美术/UI 待办（沿用 §4）**：卡图 alias/升级图审计（92 类 vs 137 张根级图）、新卡卡面与 `_up` 截图、手牌底部文本裁切、事件初始页标题、色盲/对比度、遗物图标一致性。

## 7. 第 3 轮（2026-12-25，3.3.61）：47 张升级卡图补齐 + 悬停/卡面基线

### 7.1 备份与范围

- **改前备份**：`/home/firefly/zhiji-art-backup/20261225/art/`（改前 `pkg/zhiji/art` 全量 816 个文件，约 92MB）；上一份基线备份 `/home/firefly/zhiji-art-backup/20261224/art/` 仍在。
- **本轮改动**：只在 `pkg/zhiji/art/` 根级**新增 47 张** `*_up.png`；**未修改/删除**任何已有美术文件，未动 `anim/`、`transform/`、`transform_back/`。
- **数量**：根级 PNG 212→**259**（其中 `_up` 45→**92**）；根级文件 260（含 `summon_skill.webp`）；整个 `art/` 816→**863** 个文件，约 **104MB**（新增 47 张大图）。
- **许可/来源**：全部由项目既有基础卡图经 ImageMagick 调色生成（金色调升级版），无外部素材、无版权变更；原始基础图仍保留。
- **回滚**：`rsync -a /home/firefly/zhiji-art-backup/20261225/art/ /home/firefly/zhiji-project/pkg/zhiji/art/`（或删除 47 个新增 `_up.png`）；美术不入 git，仓库只提交生成脚本。

### 7.2 生成方式（可复现）

- 运行时与审计共用 `CharPatches.ArtCandidates(id, upgraded)`（候选链：`{ID}_up` → `{ID}` → alias → `drive` → `zhiji_idle`）。
- 新增 `tools/art/make-up-art.sh`：调用 `tools/audit --ignore-up` 取得缺 `_up` 的 47 张卡清单，逐张执行
  `magick <base>.png -modulate 108,108,100 -fill '#d4a017' -colorize 40% <base>_up.png`。
  只补缺失；`--force` 重新生成。`ZHIJI_BRACE` 继续用已有 `brace_up.png`（映射别名）。
- 当前清单（47）：`BLEED_INSTINCT, BLOOD_CLAW, BLOOD_ECHO, BLOOD_PACT, BLOOD_RAIN, BLOOD_REPAY, BLOOD_RESONANCE, BLOOD_SPIKE, BLOOD_SURGE, BLOOD_TIDE, BLOOD_VESSEL, COAGULATE, COMMAND_GUEST, DEVOUR_GUEST, DINE_TOGETHER, DISMEMBER, DODGE_INSTINCT, DODGE_STEP, FEAST_CALL, FEAST_EVE, FEAST_FINALE, FEED_GUEST, FLESH_POUNCE, GIANT_GROWTH, GLUTTON_INSTINCT, HUNGER_ECHO, HUNGER_PACT, HUNGER_RHYTHM, LEFTOVER_USE, LULLABY_GUEST, MULTIPLY_GUEST, PROTECT_GUEST, REAP_SCYTHE, RELENTLESS_BITE, SACRIFICE_GUEST, TEST_OSTY_SUMMON, UNBOUND_BITE, UNBOUND_FEAST, UNBOUND_GLUTTONY, UNBOUND_ROAR, VILE_BRAND, VILE_END, VILE_LOOP, VILE_OFFERING, VILE_RECKONING, VILE_RESONANCE, VILE_WHISPER`（`TEST_OSTY_SUMMON` 为调试卡，仅补齐审计覆盖，不进奖励池）。

### 7.3 验证

- **V1（tools/audit）**：`ART dir=/home/firefly/zhiji-project/pkg/zhiji/art files=260 cards=92 baseOwn=92 baseFallback=0 baseMissing=0 upOwn=92 upFallback=0 upMissing=0`。
- **V2/截图**：
  - `shots/r3b-bloodecho-hover.png`：升级卡「余响+」显示新生成的金色 `blood_echo_up.png`，完整卡面/描述与【流血】机制词条窗；同屏可见 HUD 的饱满度（91/132、开饭铃图标、血肉 26/26）。
  - `shots/r3b-hover-echo.png`：原版展示的「蓄势」卡与【搏动】机制词条（Existing `brace_up.png`，确认未受新增文件影响）。
  - `shots/r3b-bloodecho-single.png`、`r3b-hand.png`：升级卡在单卡/多卡手牌中的显示。
- **未做**：47 张新图未逐张进游戏截图（同参数批量生成，抽查 2 张 + 审计覆盖）；与原有 45 张独立升级图（部分为完全不同的新画）的风格差异需 V3/美术复核。

### 7.4 UI 复核（不改）

- **手牌底部裁切**：未悬停手牌下缘出屏，悬停后完整显示；原版 `MegaCrit.Sts2.Core.Helpers.HandPosHelper` 自身即把未悬停手牌放在屏幕下缘（`_offsetY=-50` 等数据），不是 mod 引入；本轮不改。
- **事件初始页标题**：孵化事件初始页仍为「孵化完成」，与“摇篮打开、合同推过来”的正文自洽；暂不改。若后续改成事件名需同步 `HATCH.title` 与 `DinnerTitlePrefix`。
- **HUD 字体/对比度**：`_statLabel` 26px、`Color(1,0.92,0.92,0.95)`、8px 黑色描边 0.85；`_thoughtLabel` 24px 粉色；截图可读，未改。
- **开饭铃图标**：`RelicKey` 复用原版 `calling_bell`（`DinnerBell` 映射），与饥饿相关遗物图标一致，未新增本地图；V2 截图 HUD 中可见。
- **证据**：`/home/firefly/zhiji-testenv/evidence/r3-3.3.61/`（`r3c/` 最终冒烟）、`shots/r3b-*.png`；审计 §1.8、参数 §303。

## 8. 第 4 轮（2026-12-25，3.3.62）：新卡「拾穗」卡图

### 8.1 范围与备份

- **只新增 2 个文件**：`pkg/zhiji/art/glean.png`、`pkg/zhiji/art/glean_up.png`；未修改、未删除任何既有美术；`anim/`、`transform/`、`transform_back/` 未动。
- **源图未改**：派生源为本地 `harvest.png`（sha256 `99654508b6f68aa68818...`），`harvest_up.png` 等既有图未动；另把 `harvest.png`/`reap_rite.png` 复制到 `/home/firefly/zhiji-art-backup/20261226/sources/` 并写 `sha256.txt`，保留完整基线 `/home/firefly/zhiji-art-backup/20261225/art/`。
- **数量**：根级 PNG 259→**261**（其中 `_up` 92→**93**）；根级文件 260→**262**；整个 `art/` 863→**865**。
- **许可/来源**：全部由项目本地既有资产派生（自己的素材），未使用外部素材；来源与修改范围记录于此；美术资源仍**不提交 git**。
- **回滚**：`rm pkg/zhiji/art/glean.png pkg/zhiji/art/glean_up.png`；或从 `20261225/art` 全量恢复（不含这两张）。

### 8.2 生成方式（可复现）

```bash
A=/home/firefly/zhiji-project/pkg/zhiji/art
# 基础图：harvest.png 水平翻转 + 提亮/降饱和 + 暖金着色（与红色的「收获」区分，贴近收割流的金色）
magick "$A/harvest.png" -flop -modulate 118,90,105 -fill '#e8b020' -colorize 22% "$A/glean.png"
# 升级图：沿用 3.3.61 的统一升级公式
magick "$A/glean.png" -modulate 108,108,100 -fill '#d4a017' -colorize 40% "$A/glean_up.png"
```

`CharPatches.ArtCandidates("GLEAN", up)` 的首选即 `glean(_up)`，因此新卡不需要额外 alias；缺图时仍会退回既有 `zhiji_idle`/`drive` 链。

### 8.3 验证

- **V1（tools/audit）**：`ART dir=... files=262 cards=93 baseOwn=93 baseFallback=0 baseMissing=0 upOwn=93 upFallback=0 upMissing=0`；`AUDIT cards=93 ... upTested=72 upFail=0`。
- **V2（session r4）**：`shots/r4-glean-hand.png`——右侧手牌可见「拾穗」橙金锁链镰刀卡图（与红色「收获」、金色「丰收仪典」可区分），费用 1、标题与描述正常；`shots/r4-glean-hover2.png`——悬停「搏动」显示机制词条窗（【空放】【搏动】）。
- **未做**：Glean 升级卡面（`glean_up.png`）的游戏内截图；47+2 张图与既有 45 张独立升级图的风格逐张复核；开饭铃等复用原版图标的自绘。

### 8.4 下一轮美术/UI 待办（沿用）

1. 47+2 张批量/派生图风格抽查；`glean_up.png` 实际卡面 V2/V3 截图。
2. 开饭铃（DinnerBell）图标复用原版 `calling_bell`，评估自绘。
3. HUD/卡面字号与对比度系统审计；更多卡牌本体词条窗截图。
4. 事件初始页标题、手牌下缘裁切（前轮已判定为原版 `HandPosHelper` 行为，不改）保持观察。

## 9. 第 5 轮（2026-12-25，3.3.63）：保留黑底的升级图重生成 + icon_bell + 遗物图标统一

### 9.1 范围、备份与数量

- **改前备份**：`/home/firefly/zhiji-art-backup/20261227/art-before-regen/`（48 张 `_up.png` + `list.txt`）；`/home/firefly/zhiji-art-backup/20261227/sources/`（`icon_hunger.png`、`icon_feast.png`、`icon_buff_reap.png`、`sha256.txt`）。更早基线 `20261225/art/`（816 文件）仍在。
- **新增**：`pkg/zhiji/art/icon_bell.png`（128×128，8-bit RGBA，约 1.8KB）——开饭铃（DinnerBell）专属本地图标。
- **内容更新（不增删文件）**：48 张派生 `_up`（第 3 轮 47 张批量 + `glean_up.png`）用新公式重生成；45 张既有独立升级图未动。
- **数量**：根级 PNG 261→**262**（其中 `_up` 仍 **93**）；根级文件 263；整个 `art/` 865→**866** 个文件。
- **许可/来源**：`icon_bell.png` 为本轮用 ImageMagick 基本图元程序化绘制（自有，不使用外部素材）；48 张 `_up` 全部由项目自有基础图派生。美术**不入 git**；仓库只提交源码与生成脚本。
- **回滚**：`rsync -a /home/firefly/zhiji-art-backup/20261227/art-before-regen/ /home/firefly/zhiji-project/pkg/zhiji/art/`（恢复 48 张 `_up`）；`rm pkg/zhiji/art/icon_bell.png`；或从 `20261225/art/` 全量恢复（不含 icon_bell）。

### 9.2 派生升级图新公式（R9-06）

- **旧问题**：旧公式 `magick base.png -modulate 108,108,100 -fill '#d4a017' -colorize 40% up.png` 会把整幅图的纯黑背景也染成橄榄棕；对比样张 `shots/r5-upstyle-pairs.png`（基础 vs 旧升级）与 `r5-upstyle-montage.png`，与 45 张独立升级图的黑底/彩色风格不一致。
- **新公式**（`tools/art/make-up-art.sh` 已同步）：
  `magick base.png -modulate 122,112,100 -fill '#e2b53a' -tint 35% -colorize 8% -depth 8 -strip up.png`
  `-tint` 按亮度着色，黑色保持黑色；`-modulate 122,112,100` 提亮；`-colorize 8%` 统一暖色黑位；输出 8-bit RGB PNG。
- **可复现**：对 `docs/优化/美术UI.md` §8 的 47 张清单 + `glean_up` 共 48 张逐一执行；或未来 `tools/art/make-up-art.sh` 对缺失 `_up` 自动按新公式生成。
- **V1 复核**：93/93 `_up` 仍为 512×512、与对应基础图均存在差异（无相同/空白/全黑）；`tools/audit`：`ART ... files=263 cards=93 baseOwn=93 upOwn=93 baseMissing=0 upMissing=0`。
- **风格复核结论**：新公式保留黑底、红色/金色高光更接近既有独立升级图；仍为“基础图 + 金色调”派生，不替代逐张重绘。抽样 `shots/r5-upstyle-variants.png`；完整 93 张 V3 逐张复核仍在待办。

### 9.3 icon_bell 与遗物图标统一（R9-06）

- **新图**：`icon_bell.png`，128×128 RGBA：暗红圆底 + 金色铃身/铃舌/高光（ImageMagick draw/path 程序化生成，`-depth 8 -strip`）。来源/许可见 §9.1。
- **映射修复**：
  - 新增 `CharPatches.RelicIconKey`（`src/CharPatches.cs:349`），把遗物类型映射到本地 key；`RelicModel.get_Icon` 前缀（`CharPatches.cs:331` 起）与 `NRelic.Create` 后置（`ModEntry.cs:4802`）共用。
  - `DinnerBell → icon_bell`；`ShadowCloak → icon_buff_dodge_chance`（旧映射 `icon_dodge` 文件不存在，实际一直回落原版）；`Reapstone → icon_buff_reap`（复用本地图，不新增文件）。
  - 修复前顶栏为原版 `calling_bell`（银色）；修复后 `shots/r5old-topbar.png` / `r5old-relicbar-crop.png` 显示红底金铃。`get_Icon` 统一映射也覆盖其它遗物的本地图。
- **验证**：r5old（最终构建，v0.115.0 隔离容器）截图；`icon_bell.png` 由 `read_image`/文件检查 128×128 RGBA 8-bit。注意：顶栏验证不依赖新存档（r5-old 为合成旧档），说明加载路径也生效。

### 9.4 HUD/UI 审计与本轮截图

- **HUD 自伤预告修复（R9-04，见构建报告 §14.3）**：旧 HUD 用 10% 公式，实际为 6%（有存活 Osty ×0.5）、封顶 8% MaxHp，且寿衣/回落/归还时不触发。修复后：
  - `shots/r5-hud-selfloss2.png`：饥饿 51/100，无 pet，HUD“下回合自伤 -5”；同时刻日志 `hunger bleed: hunger=51 loss=5`；旧公式应显示 8。
  - `shots/r5c-hud-selfloss.png`：有眷属 24/24、饥饿 50/100，HUD“下回合自伤 -3”（`ceil(139 × 0.50 × 0.06 × 0.5) = ceil(2.085) = 3`）；旧 10% 公式 `ceil(139 × 0.50 × 0.10)=7`。
- **HUD 字号/对比度**：26px 白字 + 8px 黑描边、24px 粉字在 1080p 截图中可读，本轮不改；`SyncStatPanel` 改为签名缓存（见构建报告 §14.3），不改变显示内容。
- **悬停/词条**：`shots/r5c-glean-up-hover.png` 显示「拾穗+」升级卡图（新黑底金色调）、描述“造成8点伤害。获得15点收割。”以及「机制说明—收割」悬停窗；`shots/r5c-glean-up-hand.png` 手牌中标题为「拾穗+」。旧 `r4-glean-hover2.png` 的【搏动】词条窗未变化。
- **新公式卡面**：`r5c-glean-up-hover.png` 同时验证 `glean_up.png` 新公式在游戏内加载正常。
- **事件初始页标题/手牌下缘裁切**：沿用前轮结论（原版 `HandPosHelper` 行为/暂不改），本轮未改。

### 9.5 本轮截图清单（均在 `/home/firefly/zhiji-testenv/shots/`，副本在 `evidence/r5c-3.3.63-core/` 与 `r5-old-3.3.63/`）

| 文件 | 内容 |
|---|---|
| `r5c-hud-selfloss.png` | 有 pet、hunger 50 的 HUD（-3）+ 眷属 24/24 + 新卡图 |
| `r5-hud-selfloss2.png` | 无 pet、hunger 51 的 HUD（-5），日志对照 |
| `r5c-glean-up-hand.png` | 手牌「拾穗+」 |
| `r5c-glean-up-hover.png` | 悬停升级卡图/8-15/机制词条窗 |
| `r5old-topbar.png` / `r5old-relicbar-crop.png` | 旧档顶栏：DinnerBell 本地 `icon_bell` 生效 |
| `r5c-glean-up-hand.png`、`r5c-hud-selfloss.png` | 新公式 `glean_up.png` 实机 |
| `r5-upstyle-pairs.png` / `r5-upstyle-variants.png` / `r5-upstyle-montage.png` | 旧公式 vs 新公式 vs 基础图风格对照 |

### 9.6 下一轮美术/UI 待办

1. 新公式 48 张 `_up` 的 V3 逐张风格复核（现只抽查 4 张样张 + 1 张实机）。
2. 其它遗物本地图在奖励页/商店/详情页（`NRelic.Create` 与 `BigIcon` 路径）的截图确认；`icon_bell` 在 1080p 顶栏和奖励节点中的可读性。
3. HUD/卡面字号、对比度、色盲可读性系统审计（可做一次原版/模组同屏对照）。
4. 事件初始页标题、手牌下缘裁切（原版行为）保持观察。

## 10. 第 6 轮（2026-12-25，3.3.64）：红神之心/失控之心专属图标 + 遗物大图统一

### 10.1 范围、备份与数量

- **新增**：`pkg/zhiji/art/icon_redheart.png`（红神之心）、`pkg/zhiji/art/icon_unboundheart.png`（失控之心），均 128×128、8-bit RGBA、带透明圆角外缘。
- **删除（隐藏测试卡孤儿图，非玩家可见）**：`test_osty_summon.png`、`test_osty_summon_up.png`（代码中的 `TestOstySummon` 已在本轮删除，见审计 R10-02）。删除前已备份到 `/home/firefly/zhiji-art-backup/20261228/removed-test-osty/`（两文件均保留原字节）。
- **数量（净结果）**：根级 PNG **262**（+2 新图标 −2 测试图）；`_up` **92**；根级文件 **263**；整个 `art/` **866** 个文件；与 3.3.63 相比总数不变、内容换了两张。
- **许可/来源**：两枚新图标均由本轮用 ImageMagick 7 基本图元程序化绘制（`draw circle/path`），**自有、不使用外部素材**；生成脚本 `tools/art/make-relic-icons.sh`（可重复执行，结果确定）。
- **不改既有美术**：未覆盖任何已存在的玩家可见贴图；48 张 `_up`/`icon_bell` 等保持 3.3.63 状态。
- **回滚**：`rm pkg/zhiji/art/icon_redheart.png pkg/zhiji/art/icon_unboundheart.png`；`cp -a /home/firefly/zhiji-art-backup/20261228/removed-test-osty/*.png pkg/zhiji/art/`；或将 `CharPatches.RelicIconKey` 的 RedGodHeart/UnboundHeart 分支恢复为 `vassal_idle`/`icon_bleed`。美术不入 git。

### 10.2 图标设计与生成

| 文件 | 视觉 | 尺寸/大小 | sha256 |
|---|---|---|---|
| `icon_redheart.png` | 暗红圆底（`#3a0c0c`/`#7a1010` 描边）+ 金边红心（`#b3121a` 填充、`#e2b53a` 4px 描边）+ 浅粉高光弧 + 金点 | 128×128 RGBA / 7001 B | `defb13f72066130625e632864532eabfdb63446ecbc50964e4680450c608f590` |
| `icon_unboundheart.png` | 暗紫圆底（`#160a12`/`#3b0f28`）+ 暗紫心（`#3a0f1e`、`#ff4f86` 描边）+ 金色裂缝折线 + 浅粉高光 | 128×128 RGBA / 7935 B | `3ce480808cd51d767c81594e31f17c72dbde0cf28b83a6894d387bea42c559aa` |

- 与 3.3.63 的 `icon_bell.png` 同一视觉语言（暗色圆底 + 金/亮色主体），在 1080p 顶栏 32px 槽位仍能区分：红神之心=金边红心；失控之心=粉色裂心。
- 生成命令固化在 `tools/art/make-relic-icons.sh`（`ZHIJI_ART` 可指向其它美术目录）；重复执行两次 sha256 一致。

### 10.3 遗物大图与映射（`src/CharPatches.cs`）

- `RelicBigIcon`（详情页大图）改为与 `get_Icon`/`NRelic.Create` 共用 `RelicIconKey`：
  1. `Art.Get(key + "_big")`；
  2. 没有 `_big` 则 `Art.Get(key)`（128 小图回退）；
  3. 仍无且类型在 `Zhiji.*` → `icon_hunger_big`/`icon_hunger` 兜底。
  之前只有 FleshStilts/CrimsonStage/CrimsonCradle 三件配了 `*_big`，其余 25 件（含 Reapstone/DinnerBell/UnboundHeart/RedGodHeart 等）在详情页统一显示饥饿图。
- 映射修正：
  - `BlackNapkin`: `icon_bleed_big` → `icon_bleed`（大图误用为普通图标，顶栏/节点会加载 512 大图）；
  - `RedGodHeart`: `vassal_idle`（171×300 立绘）→ `icon_redheart`；
  - `UnboundHeart`: `icon_bleed` → `icon_unboundheart`。
- 大图覆盖现状（`tools/audit` 新增 `RELICART`）：`mapped=28 missing=0 noBig=8`——没有 `_big` 的 8 件是 DinnerBell/Reapstone/RedGodHeart/ShadowCloak/UnboundHeart/VileCrown/VilePurse/VileWatch，详情页会回退 128 小图。现有本地只有 11 张 `*_big`（512px，部分 256px），本轮不伪造放大。

### 10.4 V2/V1 验证

- **V2（r6b，3.3.64 剪枝版）**：在战斗中用 `relic:red_god_heart`、`relic:unbound_heart` 获得两件遗物后：
  - `relics: ... RED_GOD_HEART UNBOUND_HEART`；
  - `shots/r6b-heart-relics.png` / `shots/r6b-relicbar-crop.png`：顶栏末尾依次显示金边红心（红神之心）和粉色裂心（失控之心）；此前同位置分别是 vassal 立绘与血滴；
  - `shots/r6b-relic-hover.png` 同时保留两枚图标。
  - **未取到**：遗物详情弹窗的 BigIcon 截图（顶栏鼠标悬停/点击未弹出详情；本轮只验证了映射与文件，BigIcon 视觉留待下一轮）。
- **V1（tools/audit）**：`RELICART mapped=28 missing=0 noBig=8 NOBIG[DinnerBell->icon_bell,Reapstone->icon_buff_reap,RedGodHeart->icon_redheart,ShadowCloak->icon_buff_dodge_chance,UnboundHeart->icon_unboundheart,VileCrown->icon_vile,VilePurse->icon_vile,VileWatch->icon_vile]`；`ART dir=... files=263 cards=92 baseOwn=92 upOwn=92`。
- 证据：`evidence/r6b-3.3.64-core/`（含上述截图副本）、`evidence/r6c-3.3.64-core/`（最终构建回归）；`icon_redheart.png`/`icon_unboundheart.png` 由 `read_image` 目视检查，尺寸/通道由 `identify` 确认。

### 10.5 下一轮美术/UI 待办

1. 补 `RelicBigIcon` 的实机截图：优先从奖励页/商店节点或遗物详情弹窗进入；若 128 回退在详情页观感差，再评估是否为 8 件 noBig 遗物做 512 大图（需高分辨率源图或确认接受放大）。
2. 奖励/商店里的新图标节点（`NRelic.Create` 路径）与 `icon_bell` 一同截图确认。
3. 新公式 48 张 `_up` 的 V3 逐张风格复核仍待做。
4. HUD/卡面字号、对比度、色盲可读性系统审计（沿用前轮待办）。

## 11. 第 7 轮（2026-12-25，3.3.65）：红神三形态新卡图 + 均衡纹章图标

### 11.1 范围、来源与备份

- **新增 6 张卡图**（不入 git）：`blood_rage.png`/`blood_rage_up.png`、`blood_lance.png`/`blood_lance_up.png`、`poise.png`/`poise_up.png`，均 512×512、8-bit RGB、约 100–470KB。
- **新增 1 件遗物图标**（不入 git）：`icon_balance.png`（128×128 RGBA）与 `icon_balance_big.png`（512×512 RGBA），暗红圆底 + 金色天平。
- **来源/许可**：三张基础卡图由项目**既有本地卡图**派生（水平翻转 + 灰度 + 双色调着色），不使用外部素材：
  - `blood_rage.png` ← `gluttony.png`（红 `#c1272d`，战形态·血怒）；
  - `blood_lance.png` ← `the_missing.png`（蓝 `#3a8fd6`，守形态·血矛）；
  - `poise.png` ← `balance_blade.png`（蓝 `#2f8fb3`，均形态·均势）。
  三张升级图沿用 `tools/art/make-up-art.sh` 的保留黑底公式：`-modulate 122,112,100 -fill '#e2b53a' -tint 35% -colorize 8% -depth 8 -strip`。
  遗物图标为本轮用 ImageMagick 7 基本图元程序化绘制（暗红圆底 + 金色天平，自有）；128/512 用同一套几何按 4px 基准放大。
- **未覆盖既有美术**：没有改写任何既有 `.png`；`gluttony.png`/`the_missing.png`/`balance_blade.png` 仅作为只读源图。更早基线备份 `/home/firefly/zhiji-art-backup/20261224/art/` 仍保留。
- **可复现脚本**：新增 `tools/art/make-redform-art.sh`（3 张基础图 + 3 张升级图）；`tools/art/make-relic-icons.sh` 追加 `icon_balance.png`/`icon_balance_big.png` 生成段。
- **数量**：根级 PNG 262→**270**，`_up` 92→**95**，根级文件 263→**271**，整个 `art/` 866→**874** 个文件；美术**不入 git**。
- **回滚**：删除 6 张新卡图 + 2 张均衡纹章图标；代码侧把 `RedFor`/`Character.cs` 的新卡与 `BalanceSigil` 项移除（或只回滚版本提交 `3.3.65`）；不影响既有 92 张卡牌与既有遗物的贴图。

### 11.2 新文件尺寸与 sha256

| 文件 | 尺寸 | 字节 | sha256 |
|---|---|---|---|
| `blood_rage.png` | 512×512 | 470561 | `336d5a6982fae1fdcfba43af13cc3c16ecb68b1da2257a2894536fff4255fcdf` |
| `blood_rage_up.png` | 512×512 | 419009 | `34c77484024c5c3ae86233af5012beea5582fa0c424252f4aa68ef89d83ead87` |
| `blood_lance.png` | 512×512 | 428246 | `6a251add02e43cc890ae0351b1cc463cc1404e649098d267eefc025f76a44d21` |
| `blood_lance_up.png` | 512×512 | 349568 | `61463c1e3104d44b2f29f6a18be64dc2cc36fd57e23293c95bc416a3e4cbd8e5` |
| `poise.png` | 512×512 | 385554 | `20f9edd35064543044616714b95054af6a1d56422ab924bf108062180bde3a0f` |
| `poise_up.png` | 512×512 | 325975 | `dca077887c5a2fd7e3cee6b6474ac5fc45d5e322bdd85b1e9af185cf927c76c4` |
| `icon_balance.png` | 128×128 | 2398 | `318e450562b27bdb303041c22131965f5229c5c16f33c8c6f8ca031ad732e5ea` |
| `icon_balance_big.png` | 512×512 | 3497 | `2479346f3bed3b9e4c45f1a1b8e2880e19d3d50e30e7b44360b53656bca2f709` |

### 11.3 映射与 UI

- 卡图走现有 `CharPatches.ArtCandidates`：`BLOOD_RAGE`/`BLOOD_LANCE`/`POISE` 直接命中同名基础/升级图；另外为它们补了本地图缺失时的同形态回退（`BLOOD_RAGE→gluttony`、`BLOOD_LANCE→the_missing`、`POISE→balance_blade`），最后仍有 `drive`/`zhiji_idle` 兜底。
- 遗物：`RelicIconKey` 新增 `BalanceSigil → icon_balance`；`RelicBigIcon` 会自动命中 `icon_balance_big`（因此新遗物空闲大图，`RELICART noBig` 仍为 8 件）。
- 卡面视觉：`blood_rage` 为 Gluttony 的红调双色版（战）；`blood_lance` 为 TheMissing 的蓝调双色版（守）；`poise` 为 BalanceBlade 的蓝调双色版（均）；升级图统一金色调。手牌里三张新牌和均衡之刃可以同屏区分。

### 11.4 验证

- **V1（tools/audit）**：`ART dir=... files=271 cards=95 baseOwn=95 baseFallback=0 baseMissing=0 upOwn=95 upFallback=0 upMissing=0`；`RELICART mapped=29 missing=0 noBig=8`；新卡 95/95 都有自有基础图与升级图。
- **V2（r7b 最终构建）**：`shots/r7b-redform-hand.png` 可见手牌“血矛 / 均势 / 血怒 / 均衡之刃”的新卡图；`shots/r7b-hand-crop.png` 为手牌区裁剪；`shots/r7b-relicbar-crop.png` 顶栏末尾显示金底天平（均衡纹章），`relics` 列表含 `BALANCE_SIGIL`。截图副本在 `evidence/r7b-3.3.65-core/`。
- **未做/V3**：稀有度/奖励页/商店节点里的新卡图与均衡纹章节点观感（红神牌不进普通奖励，均衡纹章可随机出）；三张派生图与既有原创插画风格的逐张 V3 评审；`RelicBigIcon` 详情页大图截图仍待做。

### 11.5 下一轮美术/UI 待办

1. 均衡纹章（`icon_balance`）在奖励/商店节点与详情页的 V2/ V3 观感；如有需要再考虑与既有 11 张 `*_big` 风格统一。
2. 8 件 noBig 遗物（DinnerBell/Reapstone/RedGodHeart/ShadowCloak/UnboundHeart/VileCrown/VilePurse/VileWatch）的 512 大图评估（本轮新遗物已有 512 大图）。
3. 3 张新红神牌派生插画的 V3 风格复核；若后续有原创插画可替换。
4. HUD/卡面字号、对比度、色盲可读性系统审计（沿用）。

## 12. 第 8 轮（2026-12-25，3.3.66）：本轮无美术资源改动，仅验证卡面文案/手牌渲染

### 12.1 资源范围

- **没有新增、修改、删除** `pkg/zhiji/art/` 下的任何文件，也没有改 `Visuals.cs`/`CharPatches.cs`/`Art.cs`；5 张重做牌（巨化/唤醒血肉/群宴/血刺/撕扯）沿用各自的既有基础图与 `_up` 图。
- 数量不变：根级 PNG **270**、`_up` **95**、根级文件 **271**、整个 `art/` **874**（V1 `ART files=271 cards=95 baseOwn=95 baseFallback=0 baseMissing=0 upOwn=95 upFallback=0 upMissing=0`、`RELICART mapped=29 missing=0 noBig=8`）。
- 无备份需求（无覆盖），故本轮未产生新的 `/home/firefly/zhiji-art-backup/` 文件。

### 12.2 UI 文案/卡面验证（V2 r8）

- `desc:GIANT_GROWTH`：`[gold]血肉[/gold]最大生命 +12，并回复 6 点生命；若不在场则召唤它。 / 手牌中的【万灵盛宴】费用 -1。`（升级 `+16/9` 同步）。
- `desc:SUMMON_GUEST` / `desc:GRAND_BANQUET`：分别显示 `生命 12` / `生命 24`（升级 `18` / `34`），不再显示“费用 -1”。
- `desc:BLOOD_SPIKE`：`造成5点伤害；若目标有流血，额外+3伤害并施加2层易伤。`（升级 `7 点伤害` / `额外+5`）。
- `desc:TEAR`：`造成{Damage}点伤害；若目标有易伤，施加{Bleed}层流血并抽1张牌。`（升级 9 点/5 层）。
- 手牌渲染：`shots/r8-newcards-hand.png`（全屏，玩家处于幼年形态，血肉 HUD 143/156，手牌末端可见 巨化/血刺/撕扯，卡名与 1 费数字可读）；`shots/r8-newcards-hand-crop.png` 为手牌区裁剪（巨化/血刺/撕扯）。截图与 `current_run.save` 副本在 `evidence/r8-3.3.66-core/`。

### 12.3 尚未做/下一轮

- 8 件 noBig 遗物（DinnerBell/Reapstone/RedGodHeart/ShadowCloak/UnboundHeart/VileCrown/VilePurse/VileWatch）的 512 大图与 `RelicBigIcon` 详情页实机截图（O-34 仍未关闭）；新卡文本在奖励/商店节点的实际排版仍未截到。
- 血刺的 `{Vuln}` 易伤词条与撕扯的抽牌文本在卡面小字号下的可读性仍需 V3 实机确认；若排版溢出，再调整 Loc 折行。

## 13. 第 9 轮（2026-12-25，3.3.67）：本轮无美术资源改动，验证召唤/能力文案与词条

### 13.1 资源范围

- **没有新增、修改、删除** `pkg/zhiji/art/` 下的任何文件，也没有改 `Visuals.cs`/`CharPatches.cs`/`Art.cs`；本轮只有 `Cards.cs`/`ModEntry.cs`/`Events.cs`/`State.cs`/`Powers.cs` 的代码与 Loc 文案改动。
- 数量不变（本轮结束实测）：根级文件 **271**、根级 PNG **270**、`_up` PNG **95**、整个 `art/` **874**；V1 `ART files=271 cards=95 baseOwn=95 baseFallback=0 baseMissing=0 upOwn=95 upFallback=0 upMissing=0`、`RELICART mapped=29 missing=0 noBig=8`。
- 无备份需求（无覆盖）；未产生新的 `/home/firefly/zhiji-art-backup/` 文件。`Cards.cs` 中“最多 30”等注释仅为源码注释，不影响卡图。

### 13.2 文案/词条验证（V2，最终构建 r9c）

- `desc:COMMAND_GUEST` 基础：`获得 1 层【号令】：每回合开始，[gold]血肉[/gold]自动攻击（每层一次，每次造成其最大生命 1/4 的伤害）。`；升级 `desc COMMAND_GUEST up=True`：`获得 2 层【号令】…`（r9b 验证）。
- `desc:LEFTOVER_USE` 基础：`获得 1 层【残渣利用】：血肉每次死亡时，每层回复 6 点生命并获得 3 点自助餐。`；升级显示 `2 层`（r9b）。
- `desc:BLOOD_RESONANCE`：`获得 1 层【血神共鸣】：每回合开始，血肉对所有敌人造成其最大生命 1/5 的伤害（每层一次）。`
- `desc:MULTIPLY_GUEST`：`若【血肉】在场：其最大生命翻倍（不超过上限），并回复增加的生命（至少 10 点）；你获得 3 点自助餐。 / 否则撕下一块血肉（失去 2 点生命）召唤它：生命 = 12 + 自助餐/2（上限 50）。 / 手牌中的【万灵盛宴】费用 -1。`
- `desc:SUMMON_GUEST`：`召唤【血肉】：生命 12，已有则叠加；它替你挨打并每回合咬敌人 3 点（开饭铃 +4）。 / 拿到红神之心后，血肉升级为【眷属】：生命 +50%（上限 60），成长上限提高到 80。`
- `desc:GRAND_BANQUET`：`召唤【血肉】：生命 24；已有则叠加。`；`desc:FEAST_CALL`：补“已有则叠加”（见 `tools/v2.sh` 的 `desc_stack` 与 `desc_summon` 用例）。
- 机制词条（V1 `LOC entries=197 inline=0 notes=86`；V2 `tips:GLEAN` 等正常）：`血肉` 词条含“最大生命上限 60（红神之心的眷属 80）；血肉已在场时，召唤牌改为叠加最大生命并回复等量”；`眷属` 词条含“成长上限 80”；`残渣` 词条含“每次死亡时，每层回复 6 生命并获得 3 自助餐”。词条由 `Loc.Build("cards")` 的 `MechanicTips` 按关键词生成，未改变词条数量（86）。
- 功能描述同步：`red_god_heart`（事件遗物描述与卡表 hover 条目）补“成长上限提高到 80”；`leftover_power`/`command_power`/`resonance_power` 能力描述与新效果一致。

### 13.3 尚未做/下一轮

- 无新美术，故无新增卡面截图；本轮 V2 证据为日志与 `desc`/`powers` 输出（`evidence/r9c-3.3.67-core/`、`r9b-3.3.67-core/`、`r9-3.3.67-bugphase/`）。
- `RelicBigIcon` 详情页/奖励节点、8 件 noBig 遗物的 512 大图（O-34）仍未做；新词条在卡面悬停窗的小字号排版未截图（可用 `tips:` 日志核对文本，非视觉）。
- 下一轮若做 O-34，将按 §12.3/§11 的流程先备份再新增 512 大图并记录来源/许可/尺寸。

## 14. 第 10 轮（2026-12-25，3.3.68）：O-34 实机补验（奖励页 + 遗物详情页）+ 详情页 flavor/解锁修复

### 14.1 资源范围

- **没有新增、修改、删除** `pkg/zhiji/art/` 下的任何文件，也没有改 `Visuals.cs`/`Art.cs` 的贴图逻辑；本轮只改了
  `CharPatches.cs`（新增 `RelicPool` 事件遗物归属前缀）与 `ModEntry.cs`（27 条 `relics.flavor` 文案、`AfterUnlockRelics`、调试命令）。
- 数量不变：根级 PNG **270**、`_up` **95**、根级文件 **271**、整个 `art/` **874**；V1 `ART files=271 cards=95 baseOwn=95 baseFallback=0 baseMissing=0 upOwn=95 upFallback=0 upMissing=0`、`RELICART mapped=29 missing=0 noBig=8`。
- 无备份需求（无覆盖）；未产生新的 `/home/firefly/zhiji-art-backup/` 文件。

### 14.2 O-34 实机证据（V2，隔离容器）

- **奖励页**（r10，`shots/r10-reward.png`）：精英战后 Loot 界面，顶栏 `Game Saved`，列表为 38 金 + 遗物「血肉高跷」+ 加牌；
  `血肉高跷` 图标由 `get_Icon` 走本地 `icon_stilts`（红色高跷/金线），不是原版占位图；顶栏 10 枚遗物图标可见（含金边红心）。
  这是首次拿到“奖励节点”上遗物图标的实机截图（此前只有战斗顶栏）。
- **遗物详情页 - 有 512 大图**（r10b，`shots/r10b-inspect-stilts.png`）：`inspectrelic:FLESH_STILTS` 打开原版
  `NInspectRelicScreen`；标题「血肉高跷 / Rare Relic」、512 大图（`icon_stilts_big.png`，粗金线框，画面清晰无锯齿）、
  描述与 flavor 正常显示。验证 `RelicBigIcon → RelicIconKey → {key}_big` 路径。
- **遗物详情页 - noBig 128 回退**（r10c，`shots/r10c-inspect-bell.png`）：`inspectrelic:DINNER_BELL` 显示
  「开饭铃 / Uncommon Relic」+ `icon_bell.png`（128px）在 4:3 详情框中放大（约 270px 显示区）。观感：图标主体清晰，
  但相比 512 大图**略柔化**；作为 128px 源图的回退可接受，本轮不伪造放大，保留 8 件 noBig（DinnerBell/Reapstone/
  RedGodHeart/ShadowCloak/UnboundHeart/VileCrown/VilePurse/VileWatch）。
- **遗物详情页 - 事件遗物**（r10d，`shots/r10d-inspect-redheart3.png`、`r10d-inspect-unboundheart.png`）：
  `inspectrelic:RED_GOD_HEART` → 「红神之心 / Event Relic」+ 128 红心图标 + 新 flavor「它跳一下，就有人多饿一分。」
  `inspectrelic:UNBOUND_HEART` → 「失控之心 / Rare Relic」+ 128 粉色裂心 + 新 flavor「合同撕了，渴望还在。」
  修前前者显示 Locked（`r10b-inspect-redheart.png`）、后者同样会 Locked；修后两者详情页标题/描述/flavor/图标均正常。
- **读档恢复**（r10d，`shots/r10d-savequit-reload.png`）：`savequit` 回主菜单再 `press:continue`，`force hatch cache=False`，
  回到 FinishedCombat 奖励页；证明奖励页与存档持久化正常。截图副本见 `evidence/r10b-3.3.68-inspect/`、
  `r10c-3.3.68-inspect/`、`r10d-3.3.68-final/`。

### 14.3 本轮发现与修复（O-45）

1. **缺 flavor**：原版详情页 `NInspectRelicScreen.UpdateRelicDisplay` 会读取 `{id}.flavor`；此前 29 件遗物只有
   血肉高跷/血色舞台有 flavor，打开其余 27 件详情页抛 `Key=...flavor not found` 并中断渲染（V2 r10b 复现）。
   本轮在 `ModEntry.cs` 的 `relics` Loc 补齐 27 条自有 flavor（全部 29 条自写，未使用外部素材），`tools/audit`
   增 `relicsFlavorMissing` 并纳入失败条件。**这是文案/UI 修复，不涉及贴图文件**。
2. **事件遗物不在任何池/解锁集合**：红神之心/失控之心不在 `ZhijiRelicPool.AllRelics`，因此不在
   `UnlockState.Relics`（详情页显示 Locked），且 `RelicModel.Pool` 的 `First(...)` 抛“Sequence contains no matching element”
   （`DynamicDescription → EnergyIconHelper.GetPrefix` 也会触发）。修复：`AfterUnlockRelics` 把两件并入解锁集合；
   `CharPatches.RelicPool` + `get_Pool` 前缀令其 `Pool` 指向 `ZhijiRelicPool`（不加入池的 `AllRelics`，奖励/商店不会生成）。
   两件遗物仍是事件专属，不改变任何美术/掉落来源。
3. **V2 测试命令**：新增 `inspectrelic[:ID]`（调原版 `NInspectRelicScreen.Open`，与顶栏遗物点击同路径）与
   `savequit`（`NGame.ReturnToMainMenu`），用于在无头会话完成详情页截图与读档复验。无头会话中 xdotool 鼠标/键盘
   事件不稳定（焦点反复切换、点击不达游戏），故实际鼠标点击顶栏遗物这条路径仍待 V3。

### 14.4 尚未做/下一轮

- 真实鼠标点击顶栏遗物 → 详情页的 V3 手动确认（`inspectrelic` 只验证同一 Open 路径的渲染）。
- 8 件 noBig 遗物的 512 大图：当前 128 回退观感可接受（略柔化）；如后续有高分辨率自有源图再做，不伪造放大。
- 其余 27 条新 flavor 的逐条文案风格复核（本轮只验证了开饭铃、红神之心、失控之心三条的详情页排版）。
- 详情页正文在 1920×1080 下的换行/字号：红神之心描述较长（6 行），未溢出；失控之心 8 行，未溢出。长局中更多遗物
  （如 VileCrown/VileWatch 等）可用 `inspectrelic` 批量截图做 V3 观感检查。

## 15. 第 11 轮（2026-12-25，3.3.69）：无美术资源改动；卡面升级说明 + 事件遗物稀有度标签

### 15.1 范围与备份

- **未修改/新增/删除任何 `pkg/zhiji/art/` 文件**：根级 PNG 270、`_up` 95、根级文件 271（含 `summon_skill.webp`）、`art/` 总文件 874 均不变；`src/Visuals.cs`、`src/CharPatches.cs`、`src/Art.cs` 均未改。无需从备份恢复。
- 基线备份仍为 `/home/firefly/zhiji-art-backup/20261224/art/`（3.3.58）、`20261225/art/`（3.3.61 派生 47 张 `_up` 后）、`20261226/sources/`（第 4 轮 2 张派生源）。
- **本轮 UI/文本改动**（均为 `src/ModEntry.cs` / `src/Cards.cs` / `src/Relics.cs` 的代码内文本/数据，非贴图）：

### 15.2 卡面/详情页文本

1. **加餐 `SECOND_HELPING`**：`{Add}` 动态变量后，基础卡面“获得 6 点最大生命与等量治疗”、升级卡面“获得 10 点…”，去掉原来写死的“（升级 10）”；V2 `desc:SECOND_HELPING` base/up 均 PASS。
2. **6 张降费牌卡面**：`BLOOD_ECHO`/`BLOOD_RESONANCE`/`DEVOUR_GUEST`/`LULLABY_GUEST`/`MULTIPLY_GUEST`/`UNBOUND_FEAST` 的描述末尾增加一行“升级：费用 -1。”（`REAP_SCYTHE` 原已有“升级：费用 -1 且伤害 +35%”）；V2 `desc:BLOOD_ECHO` 实际渲染为“升级：费用 -1。”+ 机制词条。
3. **失控之心稀有度标签**：`UnboundHeart.Rarity` Rare→Event；`inspectrelic:UNBOUND_HEART` 详情页顶部由“Rare Relic”改为“Event Relic”（与红神之心一致），标题/描述/flavor/图标不变。V2 截图 `shots/r11b-inspect-unboundheart.png`（证据副本 `evidence/r11b-3.3.69-core/r11b-inspect-unboundheart.png`）。

### 15.3 验证与截图

- **V2 r11b（最终构建，隔离容器）**：`inspectrelic:UNBOUND_HEART` → 日志 `inspectrelic opened UNBOUND_HEART rarity=Event n=10`；截图 1920×1080：标题“失控之心”、副标题“Event Relic”（绿色 Event 标签）、128px 心形图标居中、描述 6 行、flavor“合同撕了，渴望还在。”，无溢出/裁切；HUD 立绘与血肉 20/20 正常。
- **V2 r11b 回归**：34/34 PASS（`evidence/r11b-3.3.69-regress.txt`），其中 `desc_help`（加餐 6 点）、`desc_echo`（升级说明）PASS。
- **未验证**：真实鼠标点击顶栏遗物→详情页（`inspectrelic` 只验证同一 `Open` 渲染路径；无头 xdotool 不稳定）；其余 6 张降费牌未逐张截图（文本仅追加同一行，V2 `desc` 可覆盖；下一轮如做 W4 可批量 `desc`/截图）；8 件 noBig 遗物仍为 128 回退（观感可接受，未伪造放大）。

### 15.4 观察与下一轮 W4 建议

- 事件遗物标签颜色由 Rare 蓝紫改为 Event 绿，与红神之心一致，详情页语义统一；不改变图标/掉落/商店。
- 8 件 noBig 遗物（DinnerBell/Reapstone/RedGodHeart/ShadowCloak/UnboundHeart/VileCrown/VilePurse/VileWatch）是否补 512 大图：需自有/许可高分辨率源图；本轮不做伪放大。若后续找到源图，按 §0 先备份再改本地 `art/` 并更新本节与 `RELICART noBig`。
- `inspectrelic` 批量截图（VileCrown/VileWatch/VilePurse/ShadowCloak 等）可作为长局 V3 的详情页观感检查；本轮仅验证 `UNBOUND_HEART` 标签变更。

## 16. 第 12 轮（2026-12-25，3.3.70）：无美术资源改动；HUD 形态预告/透支提示 + 机制说明（核心规则可见化）

### 16.1 范围与备份

- **未修改/新增/删除任何 `pkg/zhiji/art/` 文件**：根级 PNG 270、`_up` 95、根级文件 271（含 `summon_skill.webp`）、`art/` 总文件 874 均不变；`CharPatches.cs`/`Art.cs` 未改。无需从备份恢复；备份仍为 `/home/firefly/zhiji-art-backup/20261224/art/`、`20261225/art/`、`20261226/sources/`。
- **改动的 UI 代码**（`src/Visuals.cs`）：
  - 新增 `public static string StatFormHint(ZhijiState z)`：幼年形态返回 `下次变身→红神·战/守/均（攻X/守Y）`（`Atk>Def`→战，`Def>Atk`→守，相等→均），`Hunger>=100` 追加 `    变身就绪`；`GoldShroud` 返回 `黄金寿衣：永久幼年`；红神形态 `Atk+Def>0` 返回 `攻X/守Y`。
  - `SyncStatPanel` 以 `StatFormHint(z)` 生成 `formHint`（原 `攻X/守Y` 仅在计数>0 时显示，现幼年形态始终有预告）；`z.Debt>0` 追加 `自助餐透支 N（回合结束失去等量生命）`；签名缓存加入 `z.Debt` 与 `z.GoldShroud`（仍只在变化时重建文本）。
- **文案/词条**（`src/ModEntry.cs`，非资源）：`childhood_end.description` 增加形态判定规则一行；`MechanicTips` 新增「攻防计数」、`自助餐` 补透支规则。

### 16.2 截图与排版观察（1920×1080，无头会话 r12；均保存在 `/home/firefly/zhiji-testenv/shots/`）

| 截图 | HUD 文本（截取） | 观感 |
|---|---|---|
| `r12-hud-normal-mean.png` | 幼年 搏动 0 饥饿 3/100 / 自助餐 0 收割 0/100 下回合自伤 -1 **下次变身→红神·均（攻0/守0）** 闪避 15% | 第一行较短；第二行最长约到 x≈950/1920，未换行/裁切；与左上角遗物图标行间距正常 |
| `r12-hud-war-preview2.png` | 幼年 … 饥饿 100/100 / … 下回合自伤 -9 饥饿反噬：+2搏动/-3生命 **下次变身→红神·战（攻3/守0） 变身就绪** 闪避 15% | 最长一行约到 x≈1500/1920，仍在屏内；描边/字号未变，无重叠 |
| `r12-hud-guard-preview.png` | 幼年 … 饥饿 100/100 / … **下次变身→红神·守（攻0/守3）** 变身就绪 闪避 15% | 与战预告同宽量级；手牌 5+ 张时 HUD 不遮挡 |
| `r12-hud-balance-preview.png` | 幼年 … **下次变身→红神·均（攻1/守1）** 变身就绪 闪避 15% | 1/1 平局预告为均，正确 |
| `r12-hud-redguard.png` | **红神·守** 搏动 0 饥饿 100/100 / 自助餐 19 收割 0/100 **攻3/守6** 闪避 15% | 变身演出后 HUD 正确切为红神·守；无“下次变身”残留；红神立绘/血肉 60/60 正常 |
| `r12-hud-debt.png` | 红神·守 … 自助餐 0 收割 60/100 攻3/守6 **自助餐透支 3（回合结束失去等量生命）** 闪避 15% | 透支行在卡牌动作演出中仍完整可读，行尾 x≈1200，未与右侧结束回合按钮重叠 |

> 说明：`r12-hud-war-preview.png`（首张）因低帧率下 HUD 0.25s 刷新未到，显示的是旧帧；约 6 秒后重拍 `r12-hud-war-preview2.png` 才看到新文本，旧图未作为证据使用。无头环境 1 fps 时 HUD 文本更新会滞后数秒（既有行为，非本轮引入）。

### 16.3 验证

- **V1**：`tools/audit` 仍 `ART files=271 cards=95 baseOwn=95 upOwn=95`、`RELICART mapped=29 noBig=8`；`LOC entries=197 inline=0 notes=87`（+1 条机制词条）。
- **V2（r12，隔离容器）**：HUD 截图 6 张（§16.2，证据副本 `evidence/r12-3.3.70-core/`）；`desc:CHILDHOOD_END` 含新规则行；`tips:CHILDHOOD_END` `entries=1` 含「攻防计数」与「自助餐」新说明；透支链日志 `feast overdraft 3 -> debt=3`；实际变身 `form=Guard`、`reddraw card` 5 张均守池、HUD `红神·守 … 攻3/守6`。
- **V2 构建（r12c，`390deabb…`；之后仅缩进修正 `c6920a9`，等价源码重建最终 `7c543c21…`）**：`t:hudtest` 固定 5 例与 37 条 regress（含 `desc_child`/`tips_count`/`hudtest`）全部 PASS（`evidence/r12c-3.3.70-regress.txt`；`t:perf overlay=0.01/0.26 uiTop=0.39/3.62`、`t:mem managedMB=123 rssMB=1459`）——详见 `docs/优化/审计.md` §1.17.1。
- **未验证**：黄金寿衣实机 HUD 截图（仅纯函数 `t:hudtest` 覆盖 `shroud=[黄金寿衣：永久幼年]`）；红神形态 0/0 时计数隐藏的实际外观；真实鼠标悬停在卡面/机制词条上的排版（无头 xdotool 不稳定，沿用 V3 待办）；8 件 noBig 遗物仍为 128 回退。

### 16.4 下一轮 W4 建议

- 8 件 noBig 遗物补 512 大图：需自有/许可高分辨率源图；当前 128 回退观感可接受，不伪放大。
- 用 `inspectrelic` 批量截图其余长文案遗物（VileCrown/VileWatch/VilePurse/ShadowCloak）与 `tips:` 文本核对真实悬停；必要时继续压缩 HUD 第二行（当前最长 x≈1500/1920，仍可读）。
- 卡图派生风格统一与手牌底部裁切（§4 遗留）仍待 V3 对照原版同屏手牌。

## 17. 第 13 轮（2026-12-25，3.3.71）：闪避流三张新卡的本地卡图 + 手牌观感

### 17.1 范围与备份

- **新增** 6 个本地 PNG（基础图 3 + 升级图 3），**不修改/不覆盖**任何既有 `pkg/zhiji/art/` 文件（原有 271 个根级文件不动）：
  | 文件 | 尺寸 | 来源（均为仓库内既有自有/已用素材的本地派生） |
  |---|---|---|
  | `dodge_whirl.png` | 512×512 | `dodge_step.png` 水平翻转 + ImageMagick `-swirl 50` |
  | `shadow_strike.png` | 512×512 | `shadow_cloak.png` 水平翻转 + `-modulate 95,115,100 -fill '#b01818' -tint 12%` |
  | `dodge_retort.png` | 512×512 | `shadow_cloak.png`（水平翻转）+ `dodge_step.png`，`-compose screen -composite` |
  | `dodge_whirl_up.png` / `shadow_strike_up.png` / `dodge_retort_up.png` | 512×512 | 由 `tools/art/make-up-art.sh` 用统一升级公式从对应基础图生成（`-modulate 122,112,100 -fill '#e2b53a' -tint 35% -colorize 8%`） |
- 来源/许可：全部来自仓库内已存在的吱咿本地美术（自有/已获授权），不引入任何外部新素材、不联网下载；
  `_up` 图沿用 3.3.63 起的统一着色流程，黑色背景保持黑色（不出现旧版整图染棕）。
- 备份：本轮只新增文件、未触碰既有文件，无需回滚备份；基线备份仍为 `/home/firefly/zhiji-art-backup/20261224/art/` 等（§0）。
- 新文件不提交 git（长期政策）；仓库只包含源码/工具/文档与本记录。

### 17.2 代码侧（非资源）

- `src/Character.cs`：`ZhijiCardPool.GenerateAllCards` 注册 `DodgeWhirl`/`ShadowStrike`/`DodgeRetort`（3.3.71 起 98 张）。
- `src/CharPatches.cs`：`ArtCandidates` 自动按 `snake_case(id)` 查找 `dodge_whirl(.png/_up.png)` 等；未新增 alias 或映射（`baseOwn=98 upOwn=98 baseFallback=0 upFallback=0`）。
- `src/ModEntry.cs`：`PowerArtMap` 补 `DodgeRetortPower -> dodge_instinct`（影返能力图标复用疾影卡图，不新增能力图标文件）。
- `src/ModEntry.cs` `MechanicNote`：新增机制词条「闪避」，会自动挂到所有含“闪避”的卡面机制说明（`tips_dodge` 回归锁定）。

### 17.3 V2 手牌截图（1920×1080，无头会话 r13；保存在 `/home/firefly/zhiji-testenv/shots/`，副本在 `evidence/r13-3.3.71-core/`）

| 截图 | 内容 | 观感 |
|---|---|---|
| `r13-newcards-hand.png` | 手牌 8 张：蓄势、喂食、打击×2、搏动（原手牌）+ 回旋、影袭、影返（三张新卡）；HUD 显示 `闪避 60%`（上一步叠满） | 三张新卡与既有红/黑卡图同排，无空白/回退图；回旋（红黑人物旋转）、影袭（暗红斗篷剪影）、影返（双影叠加）彼此可区分；卡面标题/费用/描述正常，底部在手牌区轻微裁切（既有手牌观感，同排其他卡一致） |
| `r13-newcards-upgraded-hand.png` | 同上（回旋+/影袭+/影返+）：金色标题与 `_up` 暖金着色卡图 | 升级卡与基础卡对比明显；黑底没有发灰；与同行 `搏动`（原卡）风格协调 |

> 截图说明：三张新卡在无头环境通过 `give:` 加入手牌；`upgrade:` 支持多张同名卡（日志 `debug upgrade DODGE_WHIRL -> 2`：弃牌堆 + 手牌各 1 张同时升级），因此本轮升级了两张回旋，不影响卡面观察。手牌 8 张时未溢出/重叠，右侧结束回合按钮与牌堆计数未被遮挡。

### 17.4 验证与遗留

- **V1**：`ART dir=…/pkg/zhiji/art files=277 cards=98 baseOwn=98 baseFallback=0 baseMissing=0 upOwn=98 upFallback=0 upMissing=0`（新增 6 文件、根级 271→277）；`RELICART mapped=29 missing=0 noBig=8` 不变；`tools/audit` 退出码 0。
- **V2**：`r13` 固定回归 41/41 PASS（含 `desc_whirl`/`desc_strike`/`desc_retort`/`tips_dodge`）；三张新卡手牌/升级截图见 §17.3；`t:perf overlay=0.02/0.2943 uiTop=0.40/3.7576 statPanel=0.00/0.058`（未改 UI 渲染代码，`uiTop` 仍为软件渲染抖动）。
- **未验证**：真实鼠标悬停/拖拽这些新卡；奖励/商店节点中三张新卡的实机缩略图（仅手牌与 `filter` 验证）；三张新卡的大图/详情（卡牌无详情页）。
- **下一轮 W4 建议**：沿用 §16.4（8 件 noBig 遗物 512 大图需自有/许可源图；`inspectrelic` 批量详情页；卡图派生风格统一与手牌底部裁切）；可优先在真实悬停中确认「闪避」词条在 `DODGE_STEP`/`DODGE_WHIRL`/`SHADOW_STRIKE` 上的排版。

## 18. 第 14 轮（2026-12-25，3.3.72）：残影风铃图标 + 均衡纹章大图修复 + 详情页 HUD 隐藏

### 18.1 范围、备份与许可

- **新增**（本地，不入 git）：`pkg/zhiji/art/icon_chime.png`（128×128）、`icon_chime_big.png`（512×512）——残影风铃的遗物图标/详情大图。
  来源：`tools/art/make-relic-icons.sh` 中新增的 `make_chime` **自有程序化绘制**（暗紫红圆底 + 青绿残影风弧 + 金色风铃 + 红色短册），
  不使用外部图片、不联网下载；与 `icon_bell.png`/`icon_balance.png` 同一扁平金色视觉语言。
- **修复**（本地，不入 git）：`icon_balance_big.png`（均衡纹章 512 大图）。旧版 512×512 画布上只有左上角 131×131 有内容
  （`magick icon_balance_big.png -trim` → `131x131+0+0`）：`tools/art/make-relic-icons.sh` 的 `make_balance` 只按比例放大线宽，
  没放大坐标，详情页看起来像“小图标浮在空白大图左上角”。已改为所有坐标乘 `p`，重新生成后内容 `481x481+16+16` 居中。
  - 旧文件备份：`/home/firefly/zhiji-art-backup/20261225/art/icon_balance_big.png`（sha256 `2479346f3bed3b9e4c45f1a1b8e2880e19d3d50e30e7b44360b53656bca2f709`）；
    新文件 sha256 `2c3b307ae0acb910bce47499a15f5e804db10c0625ccd19758d6fed81af8e174`。
  - 128 小图 `icon_balance.png` 未重生成/未改（本轮只从脚本抽取函数调用 `make_balance 512` 与 `make_chime`，没有跑整段脚本，未触碰 `icon_redheart`/`icon_unboundheart`）。
- **代码侧（非资源）**：`RelicIconKey` 新增 `AfterimageChime → icon_chime`；`Visuals.UiLayerFlags` 新增 `RelicInspect`，在 `NInspectRelicScreen` 打开时隐藏 HUD（见 §18.4）。
- 备份基线仍为 `/home/firefly/zhiji-art-backup/20261224/art/`（§0）；新文件不提交 git，仓库只提交脚本/文档。

### 18.2 新遗物图标观感（本地 128 / 512）

| 文件 | 尺寸 | 说明 |
|---|---|---|
| `icon_chime.png` | 128×128 RGBA | 暗紫红圆底、金色风铃、红色短册、两条青绿残影风弧；顶栏/详情缩略图可辨；与 `开饭铃`（纯金铃、红底）区分在青绿风弧与短册 |
| `icon_chime_big.png` | 512×512 RGBA | 同一几何按 4× 直接绘制（不是把 128 插值放大），内容 `481x481+16+16`；详情页边框内居中 |

### 18.3 均衡纹章大图修复（前后对照）

| 项 | 修复前 | 修复后 |
|---|---|---|
| `icon_balance_big.png` 内容边界（`-trim`） | `131x131+0+0`（512 画布左上角） | `481x481+16+16`（居中） |
| 详情页观感 | 小天平漂浮在空白大图左上角（历史证据：旧 `icon_balance_big.png` 文件，hash 见 §18.1） | `shots/r14-inspect-balance.png`：天平铺满边框、金/暗红配色与均衡纹章一致 |
| 脚本根因 | `make_balance` 线宽 ×p、坐标仍 128 基准 | 坐标与线宽全部 ×p（128 输出逐像素不变，512 正确铺满） |

> 说明：没有旧版详情页的实机截图（修复前未用 `inspectrelic:BALANCE_SIGIL` 拍过），以前后文件 `-trim` 边界 + 修复后 `inspectrelic` 截图作为证据；
> 旧文件已按规范备份，可回滚。

### 18.4 遗物详情页 HUD 遮挡（r14 截图发现并修复）

- **现象**：r14 打开 `inspectrelic:AFTERIMAGE_CHIME` / `inspectrelic:BALANCE_SIGIL` 时，左上角 HUD 第二行
  `下次变身→红神·均（攻0/守0）    闪避 15%` 仍绘制在详情页之上，`闪避 15%` 正好压在金色标题「残影风铃」/「均衡纹章」上。
  r11b 的旧截图（`r11b-inspect-unboundheart.png`）因当时第二行更短（无“下次变身→…”）未暴露；3.3.70 加长第二行后问题才出现。
- **修复**：`src/Visuals.cs` 的 `UiLayerFlags` 新增 `RelicInspect = 8`，`UiLayerOfType` 识别 `NInspectRelicScreen`；
  `SyncStatPanel` 检测到该层时隐藏 `_statLabel` 并提前 return，关闭详情页后 0.25s 内恢复。复用同帧 UI 扫描缓存，不增加每拍遍历；
  `Pile/Shop/Overlay` 的既有行为不变（未把详情页塞进 `_fullScreenNames`，避免顺带改变场景替身/立绘显隐）。
- **对照截图**（1920×1080，无头会话 r14/r14b；原图在 testenv `shots/`，副本见 `evidence/`）：

| 截图 | 内容 | 观感 |
|---|---|---|
| `r14-inspect-chime.png` | 残影风铃详情页（旧构建） | 512 大图正常；HUD `闪避 15%` 压住标题「残影风铃」；背景场景/立绘可见（既有） |
| `r14-inspect-balance.png` | 均衡纹章详情页（旧构建） | 修复后的大图居中铺满；HUD 同样压住标题（本轮随后修复） |
| `r14b-inspect-chime-hudfix.png` | 残影风铃详情页（最终构建） | HUD 已隐藏，标题/副标题/描述/flavor/512 大图完整可读 |

### 18.5 验证

- **V1**：`ART dir=…/pkg/zhiji/art files=279 cards=98 baseOwn=98 baseFallback=0 baseMissing=0 upOwn=98 upFallback=0 upMissing=0`（277→279：+icon_chime、+icon_chime_big；
  icon_balance_big 覆盖不改计数）；`RELICART mapped=30 missing=0 noBig=8`（新遗物有 `_big`，noBig 仍 8）；`tools/audit` 退出码 0。
- **V2**：r14 `regress` 43/43、`inspectrelic` 两件遗物截图、`icon_balance_big` 修复后实机；r14b（最终构建）`inspectrelic:AFTERIMAGE_CHIME` 截图确认 HUD 隐藏。
- **未验证**：真实鼠标点击顶栏遗物→详情页（`inspectrelic` 复用同一 `Open` 路径）；其它全屏界面（奖励/选牌/商店）打开时 HUD 是否也应隐藏——本轮只修遗物详情页，留观察项。
- **下一轮 W4 建议**：批量 `inspectrelic` 截图剩余长文案遗物；8 件 noBig 遗物中可用 `make_*` 程序化绘制的（DinnerBell/Reapstone 等）补 512 大图；真实悬停「闪避」词条；卡图派生风格统一/手牌底部裁切。

## 19. 第 15 轮（2026-12-25，3.3.73）：卑贱壁垒卡图 + HUD 卑贱第三行

### 19.1 范围、来源与回滚

- **新增卡图（本地，不入 git）**：
  - `pkg/zhiji/art/vile_bulwark.png`（512×512，8-bit sRGB，171,187 B）——卑贱壁垒基础卡图。
  - `pkg/zhiji/art/vile_bulwark_up.png`（512×512，8-bit sRGB，133,420 B）——升级卡图。
  - **来源/许可**：基础图由项目**自有既有卡图** `vile_reckoning.png` 派生（ImageMagick：`-flop -swirl 30 -modulate 105,120,95`，保留黑底与白色盾形纹章，转成“壁垒”意象）；升级图用 `tools/art/make-up-art.sh` 同一公式（`-modulate 122,112,100 -fill '#e2b53a' -tint 35% -colorize 8%`）。**不使用外部素材、不联网下载**。
  - **备份**：两个文件都是本轮新建，**没有覆盖任何既有文件**；因此不需要旧文件备份。若需回滚：`rm pkg/zhiji/art/vile_bulwark.png pkg/zhiji/art/vile_bulwark_up.png`（`ArtCandidates` 会自动回落到原版占位/明确缺失，不影响构建）。
- **代码侧（非资源）**：`Character.cs` 新卡入池；`ModEntry.cs` cards Loc 两条；`Events.cs` 交易所样本包；`Visuals.StatVileHint` + HUD 第三行；`thoughtLabel` y 236→272。
- **未改**：既有卡图/升级图/遗物图标/大图/立绘/场景替换；既有 HUD 第二行；美术文件 279→281（+2）。

### 19.2 卡图观感（无头会话 r15/r15b，512 源图在 1080p 手牌缩放）

| 截图 | 内容 | 观感 |
|---|---|---|
| `shots/r15-hand-bulwark.png` | 手牌：蓄势、喂食、打击×2、搏动 + 卑贱壁垒×2（另有卡牌 7 张） | 壁垒为黑底白色盾形纹章，与同排 Vile/血系黑红卡区分明显；标题「卑贱壁垒」/费用/类型可读；与右侧「搏动」不互相压字 |
| `shots/r15-bulwark-played.png` | 打法后中央展示的卡面 | 描述“获得5点格挡；每2层【卑贱之物】额外获得1点格挡（至多+10）。”三行内换行完整；“卑贱之物”绿色关键词可辨；卡图未变形 |
| `shots/r15-bulwark-upgraded-hand.png` | 升级后的卑贱壁垒在手牌最右 | 标题/边框升级态与 `_up` 暖金图可见；卡面部分被手牌栏底部裁切（既有手牌底部裁切问题，非本轮新增） |

### 19.3 HUD 第三行（W4）

- **改动**：`Visuals.StatVileHint(stacks, extraUsed)` 统一生成文本（HUD 与 `t:vilehud` 同一入口）；`SyncStatPanel` 把 `VileThingPower` 层数与 `ZhijiState.VileExtraTurns` 加入签名缓存，只在有卑贱资源时追加第三行；心声标签下移（236→272）避免和第三行重叠。
- **三种状态**（实机截图）：

| 截图 | HUD 第三行 | 场景 |
|---|---|---|
| `shots/r15-hud-vile-ready2.png` | `卑贱 12（回合结束触发额外回合，已用 0/2）` | 12 层，尚未用额外回合；下方玩家力量栏出现卑贱图标 12 |
| `shots/r15-hud-vile-extra1.png` | `卑贱 15（回合结束触发额外回合，已用 1/2）` | 第一次 `Extra Turn / Turn 2` 横幅；层数 25→15 |
| `shots/r15-hud-vile-extra2b.png` | `卑贱 5（额外回合已用尽 2/2）` | 第二次额外回合用尽，转场完成（`End Turn 3`）|
| `shots/r15-hand-bulwark.png`（初始） | 不显示第三行 | 无层数/未用过额外回合，第二行不增高 |

- **布局**：1920×1080 下三行左对齐、未遮挡敌人/手牌/结束回合按钮；第三行只在卑贱状态下出现。BUG 风险：UnboundHeart 心声（`_thoughtLabel`）在战斗中与第三行可能同屏——本轮用 r14b-profile（无失控之心）未同屏实拍，已按代码下移标签并列为 V3 验证项。

### 19.4 验证与未验证

- **V1**：`ART dir=… files=281 cards=99 baseOwn=99 baseFallback=0 baseMissing=0 upOwn=99 upFallback=0 upMissing=0`（279→281）；`COUNTS cards=99 relics=30 powers=24`；`tools/audit` 退出码 0。
- **V2**：r15/r15b 各 46/46 PASS；新卡手牌/出牌/升级截图；HUD 三态截图（见 §19.2/§19.3）；`filtered(110)` 含新卡；`desc VILE_BULWARK` 正常。
- **未验证**：真实鼠标悬停新卡「卑贱之物」关键词窗；奖励/商店节点中的壁垒缩略图；`UnboundHeart` 心声与第三行同屏；手柄/非 16:9 分辨率下的 HUD 宽度；手牌底部裁切为既有问题仍未处理。
- **下一轮 W4 建议**：8 件 noBig 遗物 512 大图（继续走自有/程序化绘制）；`inspectrelic` 批量长文案；真实悬停词条；考虑给无 `_big` 的 Reapstone/ShadowCloak 做自有 128+512 版本（需同时改 `RelicIconKey` 与 `RelicBigIcon`，并保留原版回退）；手牌底部裁切与卡图风格统一；其它全屏界面（奖励/选牌/商店）打开时是否隐藏 HUD。

## 20. 第 16 轮（2026-12-25，3.3.74）：8 件 noBig 遗物 512 大图 + icon_bell/icon_vile 透明底修复

> 主题：W4 收尾——`RELICART noBig 8→0`；所有 30 件遗物均有 128 本地图标 + 512 大图。**未改卡面/立绘/HUD 代码/布局/字体**；仅本地 `pkg/zhiji/art` 资源 + `tools/art/make-relic-icons.sh` 生成脚本（美术资源不入 git）。

### 20.1 改动与来源/许可

- 生成脚本：`tools/art/make-relic-icons.sh`（ImageMagick 7 程序化绘制；所有形状为本项目自写几何，不引用外部/原版素材；`tools/art/` 脚本入 git）。
- 新增 6 张 512×512 RGBA（覆盖 8 件遗物）：

| 文件 | 字节 | 覆盖遗物（key） | 绘制 |
|---|---|---|---|
| `icon_bell_big.png` | 18,946 | DinnerBell→icon_bell | 暗红圆底 #4a0b0b/#6a1010 + 金色铃身 #d4a017 + 高光 #ffe08a/底沿/铃舌 |
| `icon_buff_reap_big.png` | 21,729 | Reapstone→icon_buff_reap | 暗底 #181214 + 金环 #7b671f + 金弧/立柱 #f1ca3d |
| `icon_buff_dodge_chance_big.png` | 20,595 | ShadowCloak→icon_buff_dodge_chance | 暗底 + 暗红环 #71141a + 红刃 #dc282d |
| `icon_redheart_big.png` | 31,351 | RedGodHeart→icon_redheart | 暗红圆底 + 金边红心（与 128 同一几何 ×4） |
| `icon_unboundheart_big.png` | 34,674 | UnboundHeart→icon_unboundheart | 暗紫心 + 粉轮廓 + 金色裂缝（×4） |
| `icon_vile_big.png` | 29,951 | VileCrown/VilePurse/VileWatch→icon_vile | 暗红圆底 + 深红长刃 + 红珠/高光 |

- 修改 2 张 128（透明底修复，旧图在备份中）：
  - `icon_bell.png`：旧 `580607a4…`（alpha 1.0，圆外不透明黑底）→ `d46c7f71…`（alpha 0.61，透明圆底）；r10c `r10c-inspect-bell.png` 可见黑方块，现消失。
  - `icon_vile.png`：旧 `5577b70d…`（alpha 1.0，黑底方图）→ `0eeac143…`（alpha 0.69，透明圆底）。
- **未改**：`icon_redheart.png`/`icon_unboundheart.png`/`icon_balance(.png/_big.png)`/`icon_chime(.png/_big.png)` 重生成逐字节一致（哈希不变）；`RelicIconKey` 映射、`RelicBigIcon` 代码、卡图/立绘/HUD 未动。
- 备份：`/home/firefly/zhiji-art-backup/20261225/pre-big-icons/`（10 文件：icon_bell/icon_vile/icon_redheart/icon_unboundheart/icon_balance/icon_chime 的 128 + icon_balance_big/icon_chime_big）。
- 回滚：`cp /home/firefly/zhiji-art-backup/20261225/pre-big-icons/icon_bell.png /home/firefly/zhiji-art-backup/20261225/pre-big-icons/icon_vile.png pkg/zhiji/art/ && rm pkg/zhiji/art/{icon_bell,icon_buff_reap,icon_buff_dodge_chance,icon_redheart,icon_unboundheart,icon_vile}_big.png`（128 其余未变）。

### 20.2 V2 实机截图（r16b，最终构建 863938d7 + 最终美术；`inspectrelic:<ID>` 等价顶栏点击的 Open 路径）

| 截图 | 遗物 | 日志 | 观感 |
|---|---|---|---|
| `shots/r16b-inspect-bell.png` | 开饭铃 DinnerBell | `inspectrelic opened DINNER_BELL rarity=Uncommon n=13` | 金铃 512 大图居中、透明圆底（原黑方块消失）；HUD 已隐藏 |
| `shots/r16b-inspect-reapstone.png` | 回刃石 Reapstone | `REAPSTONE rarity=Rare n=13` | 金环+金弧+立柱清晰、无锯齿 |
| `shots/r16b-inspect-cloak.png` | 残影斗篷 ShadowCloak | `SHADOW_CLOAK rarity=Common n=11` | 暗红环+红刃 |
| `shots/r16b-inspect-redheart.png` | 红神之心 | `RED_GOD_HEART rarity=Event n=13` | 金边红心 512 清晰版 |
| `shots/r16b-inspect-unboundheart.png` | 失控之心 | `UNBOUND_HEART rarity=Event n=11` | 粉裂心 512 清晰版 |
| `shots/r16b-inspect-vilepurse.png` | 卑贱钱袋 | `VILE_PURSE rarity=Common n=11` | 暗红圆底+红刃+红珠，不再是黑底方图 |

- HUD 隐藏时序：1fps 软件渲染下，`inspectrelic:DINNER_BELL` 后 3s 截图仍见 HUD（UI 层按引擎帧缓存，下一帧才识别 `NInspectRelicScreen`）；6s 截图已隐藏。`Escape` 关闭后 HUD/手牌恢复。正常硬件 ≤1 帧。
- V1：`ART files=287`（281→287）、`RELICART mapped=30 missing=0 noBig=0`；`AUDIT cards=99 ...` 不变。
- 未验证：真实鼠标悬停/点击打开详情页；商店/奖励节点里 128 小图（icon_bell/icon_vile 透明底）实机观感；`VileCrown/VileWatch` 未单独截图（同一 `icon_vile_big` key，与 VilePurse 同图）；其它分辨率。
- 下一轮 W4 建议：实机悬停「闪避」/「卑贱之物」；奖励/商店缩略图；VileMarket 事件 UI；手牌底部裁切（既有）。

## 21. 第 17 轮（3.3.75）：卑贱额外回合触发提示（纯 UI 反馈，未改美术资源）

### 21.1 动机与范围

- 第 15 轮 HUD 第三行（`卑贱 X（回合结束触发额外回合，已用 Y/2）`）只在触发**前**预告；真正触发时玩家只看到引擎的 `Extra Turn` 横幅与日志，没有“这是卑贱之物给的 / 本场第 1 次（共 2 次）”的即时归因。本轮新增屏幕上方居中的一次性提示作为触发反馈。
- **仅改 UI 代码**（`src/Visuals.cs`、`src/Powers.cs`、`src/ModEntry.cs`）；**未新增/修改/删除任何 `pkg/zhiji/art/` 文件**（art 顶层文件保持 287，无需备份/回滚美术）；未改任何卡牌评分/数值/文本、Relic 图标、卡图、立绘或 HUD 既有三行内容。

### 21.2 设计参数

| 项 | 值 |
|---|---|
| 文本 | `卑贱之物：额外回合（X/2）`（`X = 本场已用次数`，真实触发后 `VileExtraTurns` = 1 或 2） |
| 纯函数 | `Visuals.VileExtraTurnToast(int used, int cap)`：`used<=0 || cap<=0 || used>cap` 返回空串 |
| 节点 | 独立 `CanvasLayer` Name=`ZhijiToastLayer` Layer=60（HUD 的 `ZhijiStatLayer` 为 Layer=5）；`Label` Name=`ZhijiToastLabel` |
| 排版 | FontSize=36；FontColor=(1, 0.86, 0.42) 金橙；OutlineSize=12、OutlineColor=(0, 0, 0, 0.9)；水平/垂直居中；宽=视口宽、高=64；`Position=(0, vp.Y*0.13)`（1920×1080 时 y=140.4） |
| 交互 | `MouseFilter=Ignore`（不挡鼠标/悬停）；不抓输入、不改焦点 |
| 时长 | 4.5s 自动隐藏；400ms 同提示去抖（避免同帧多次询问刷屏）；`seq` 令牌防止旧定时器提前隐藏新提示 |
| 隐藏驱动 | `Visuals.TickToast()` 按 `Environment.TickCount64` 判到期；由 `ModEntry.StartDebugPump` 的 0.25s `SceneTreeTimer` 自排链调用（与命令轮询同一可靠链），`OverlayWatcher._Process` 与 `CreateTimer(4.5)` 保留为兜底 |
| 触发点 | `VileThingPower.ShouldTakeExtraTurn`：仅在真实触发（`Amount>=10`、`VileExtraTurns < 2`、已扣 10 层）后调用；capped 与未满 10 层不调用 |
| 日志 | 显示 `vile toast shown: <text>`；隐藏 `vile toast hidden` |
| 测试 | `t:viletoast`：输出 4 组纯函数断言并显示一次（regress 46→47）；`t:vilehud` 不变 |

### 21.3 发现与修复：自动隐藏失效（r17/r17b 自查）

| 构建 | 机制 | 实测 | 结论 |
|---|---|---|---|
| `8f86e7b4…`（r17） | 子节点 `Godot.Timer`（OneShot 4.5s） | `t:viletoast` 后 6s 截图 `r17-viletoast.png`、26s 截图 `r17-viletoast-after.png` 仍有提示（gold px 3922） | **失效**：Timer 未触发 |
| `51b72374…`（r17b） | `TickToast()` 由 `OverlayWatcher._Process` + `CreateTimer(4.5)` 调 | t2/t9/t6/t10 截图均仍显示（gold px 3922）；直到后续有命令活动后才消失 | **仍不可靠**：该无头低速环境下 `OverlayWatcher._Process`/`SceneTreeTimer` 未按预期驱动隐藏 |
| `ba87605e…`（r17c 最终） | `TickToast()` 加入 `StartDebugPump`（0.25s 链） | `vile toast shown` 14:42:11.370 → `vile toast hidden` 14:42:16.522；`r17c-toast-t2.png` gold px 3922、`t8`/`t14` = 0；真实触发 `vile:12`+`endturn`：shown 14:43:48.751 → hidden 14:43:55.111，`r17c-extra-t2.png` 3922、`r17c-extra-t8.png` 0 | **通过** |

- 说明：1fps llvmpipe 下 0.25s pump 每帧只走一次，因此 4.5s 提示实际在 4.5~6.4s 后隐藏（r17b→r17c 日志分别 5.15s / 6.36s）；正常 60fps 下 pump 每 0.25s 走一次，隐藏发生在 4.5~4.75s 内。这是一致性可接受的软件渲染误差，代码按墙钟 `TickCount64` 判定。
- 历史截图保留（问题证据）：`evidence/r17-3.3.75-core/r17-viletoast.png`、`r17-viletoast-after.png`、`r17b-3.3.75-core/r17b-viletoast-t2.png`、`.../toast2-t10.png`。

### 21.4 V2 最终构建实机截图与布局核对（r17c，1920×1080，ba87605e）

| 截图（`evidence/r17c-3.3.75-core/`） | 内容 | 核对 |
|---|---|---|
| `r17c-toast-t2.png` | `t:viletoast` 后约 2s | 顶部居中金橙 `卑贱之物：额外回合（1/2）` 清晰可读、描边不糊；与 HUD 两行、手牌、敌人无重叠 |
| `r17c-toast-t8.png` | 同一提示 +6s | 提示已消失（gold px 0），HUD/手牌/敌人无残留 |
| `r17c-toast-t14.png` | 同一提示 +12s | 仍隐藏（无重现） |
| `r17c-extra-t2.png` | 真实触发：`vile:12` → `endturn` → `(1/2), left=2` | 引擎 `Extra Turn / Turn 2` 横幅居中；金橙提示在其上方；HUD 第三行 `卑贱 2（额外回合 1/2）`；三者同屏不互相遮挡 |
| `r17c-extra-t8.png` | 真实触发 +6s | 提示已隐藏（gold px 0），Extra Turn 画面正常 |

- **像素布局测量**（`r17c-toast-t2.png`）：toast 金色文字 bbox ≈ x 736–1160、y 157–189；HUD 第一行白字 bbox ≈ x 20–325、y 159–182（同一纵带但横向不交叠）；HUD 第二行 bbox ≈ x 22–985、y 201–224（在 toast 下方）；HUD 第三行更低；手牌/敌人区域不受影响。在 1920×1080 下无重叠。
- **背景兼容**：`CanvasLayer(Layer=60)` 独立于 `ZhijiStatLayer`，不随 HUD 的遮挡/详情页隐藏逻辑；`MouseFilter=Ignore` 不影响悬停/点击。未在非 16:9 分辨率截图（文字位置按视口宽度自适应：x 居中、y=13% 视口高），列为后续验证项。

### 21.5 未改 / 未验证 / 风险

- 未改：`pkg/zhiji/art/` 任何资源、美术生成脚本、卡片/遗物/能力文本与数值、HUD 三行既有文本、`StatFormHint`/`StatVileHint`。
- 未验证：非 16:9 分辨率（超宽屏/窄屏）toast 与 HUD 位置；toast 与 `RelicInspect`、商店/事件全屏 UI 同开时的层级观感（Layer=60 应在最上）；手柄/键鼠输入下是否完全无感（仅设 `MouseFilter=Ignore`）；真实玩家节奏下 4.5s 时长是否合适（后续可调）。
- 风险/维护：`TickToast` 依赖 `StartDebugPump` 持续运行；若重构 pump 需保留该调用（`OverlayWatcher`/`CreateTimer` 仅作兜底）。`_toastLayer` 常驻 root（至多 1 CanvasLayer+1 Label+1 Timer 创建一次），不影响场景切换。

## 22. 第 18 轮（3.3.76）：闪避事件「残影岔路」事件 UI + VileMarket UI 实机（未改美术资源）

### 22.1 范围与美术资源

- 本轮**没有新增/修改/删除任何 `pkg/zhiji/art/` 文件**（art 顶层文件保持 287；无新增备份/回滚需求；未改 `Visuals.cs`/`CharPatches.cs`/`Art.cs` 的绘制或图标映射）。
- 新增的是**事件 UI 内容**：`AfterimageForkEvent`（宿主原版 `ThisOrThat`）的标题、初始描述、3 个选项及 5 个结果页全部走现有 events Loc 与 `EvGuard`/`SetEventFinished` 流程；`ModEntry` 只增加前缀分支、`crossroad` 调试入口与 `t:forktest`。沿用宿主原版场景/立绘，**不伪造新美术**。
- 保留观感边界：原版 `ThisOrThat` 场景是岩洞与小人（见截图），与文案“展厅尽头/岔路/影子”的意象不完全对应；本轮优先完成内容与交互验证，后续若做美术专题可另配自有/许可场景图。未新增素材即无版权风险。

### 22.2 事件 UI 核对（1920×1080，r18/r18b，提交前测试构建 2e95228e；代码提交后最终构建 0952941a 由 r18e 回归 48/48）

| 页面/截图（`evidence/r18-3.3.76-fork/` 或 `r18b-3.3.76-poor/`） | 核对项 | 结果 |
|---|---|---|
| `r18-fork-initial.png` | 标题「残影岔路」、4 行初始描述、3 个选项（标题 + 含 8%/45/10% 数字的说明）、字号/行距与选项框 | 通过；中文无缺字/溢出，选项与描述在右侧 800px 栏内自动换行；顶部 HUD/遗物栏/金币与卡牌数不被遮挡 |
| `r18-fork-buy-page.png` | 购买成功结果页 | 通过；「你把金币放进右边影子的手心…」2 行居中、`Proceed` 按钮可见；顶栏出现新遗物图标，金币显示随后稳定到 178 |
| `r18-fork-owned-page.png` | 已拥有风铃的替代页 | 通过；2 行“你晃了晃已经挂在身上的铃…”完整显示；顶栏金币 178、残影风铃图标在遗物栏 |
| `r18-fork-leave-page.png` | 离开结果页 + 治疗 | 通过；2 行“你在岔路口站了一会儿…”；对照 `r18-fork-hurt.png`：HP 107/127 → 120/127，HUD 实时更新 |
| `r18b-fork-poor-page.png` | 金币不足结果页 | 通过；2 行“你把钱袋翻了个底朝天…”；顶栏金币 10 保留，无新遗物；无错误弹窗 |
| `r18-fork-chase-page.png` | 追影后的选择页（2s 时截图） | 页面结构通过（标题 + `Proceed`）；结果页文字的淡入在本环境较慢（见 §22.3），完整文本由同机制的其它结果页证明；后续如需留档可重截完整版 |

### 22.3 观察：结果页文字的淡入延迟

- 在选择选项后，`SetEventFinished` 立即切换标题与按钮，但原版事件结果文本使用逐字/淡入动画；在 llvmpipe 1fps 环境里约 5s 才完整显示（`r18-market-leave-page.png` 2s 时只见“你退”、`r18-market-leave-page2.png` 约 +8s 时完整；`r18-fork-buy-page.png`、`r18-fork-owned-page.png`、`r18-fork-leave-page.png` 均等待约 6~7s 后取得完整文本）。
- 这是引擎事件页既有表现，不是本轮新增代码的阻塞/缺字；自动化测试等待日志即可，截图应在选后 6s 以上再取。此观察同时解释了此前“VileMarket 页面文字看不到”的疑点：并非 Loc 缺失，而是截图时点过早。

### 22.4 VileMarket 事件 UI（O-54 收尾，r18/r18d）

- 初始页 `r18-market-initial.png`：标题「卑贱交易所」、3 行描述、3 选项（买一包卑贱样本/用血换王冠/离开）与数字 60 金/10% 全部正常；场景为原版 `SlipperyBridge` 吊桥。
- BUY 结果页 `r18d-market-buy-page.png`（「信封里是几张写着字的皮肤…」）、PLEDGE 结果页 `r18d-market-pledge-page.png`（「纸袋商人量了量你的血…」+ 顶栏 HP 125/125、金币 163、新遗物图标）、LEAVE 结果页 `r18-market-leave-page2.png`（完整“你退出铺子…”）均通过；日志与资源变化见审计 §1.23（R22-02）。
- 布局：与残影岔路同一套事件页框架，标题/描述/选项/Proceed 均落在右侧 800px 栏内，无溢出或与顶部 HUD 重叠。

### 22.5 证据与未验证

- 证据目录：`/home/firefly/zhiji-testenv/evidence/r18-3.3.76-fork/`（初页、追影页、购买/已拥有/离开页、bg 与 VileMarket 初页/离开页，`game.log`、`zhiji_log.txt`、`current_run.save`）、`r18b-3.3.76-poor/`（金币不足页与日志/存档）、`r18d-3.3.76-market/`（BUY/PLEDGE 页、日志/存档/截图）、`r18e-3.3.76-final/`（代码提交后最终构建 0952941a 的回归报告/日志，48/48）；仓库只记录路径，截图不入 git。
- 未验证：非 16:9 分辨率下事件页（文案自动换行 + 标题与选项框宽度）、真实鼠标悬停/点击选项（本轮仍用 `press:` 按文字触发按钮信号，与 3.3.75 提示一样未做真实鼠标）、高缩放/大字号、非中文语言（mod 仅中文 Loc）。
- 风险：事件沿用原版场景，与文案意象不完全一致（视觉专题后续）；结果页淡入约 5s（引擎既有，非本轮引入）；`crossroad` 仅调试入口，正常游戏中 `ThisOrThat` 由共享事件池自然抽到（`IsZhijiRun()` 门控）。

## 23. 第 19 轮（3.3.77）：无美术/UI 资源或布局变更

- 本轮未修改/新增/删除任何 `pkg/zhiji/art/` 文件（art 文件 287 不变，无备份需求），未改 `Visuals.cs`/`CharPatches.cs`/`Art.cs` 的可见界面；只改测试/诊断日志（`state` 的 `block/debt/reap`、`evolve` 的 `rform/atk/def`、`play:` 的 `cpldone`），玩家正常游玩不可见。
- 因此无新截图/前后对比；上一轮 UI 验证（事件页/交易所/额外回合 toast）见 §21/§22，本轮未回归这些界面。W4 仍开放：真实鼠标点击/悬停（`bin/input.sh`）、非 16:9 布局、奖励/商店缩略图、`UnboundHeart` 心声与 HUD 第三行同屏、原版事件场景与「残影岔路」文案意象匹配。

## 24. 第 20 轮（3.3.78）：无美术/UI 资源或布局变更；4 张多敌实机截图留档

- 本轮未修改/新增/删除任何 `pkg/zhiji/art/` 文件（art 文件 287 不变，无备份需求）；未改 `Visuals.cs`/`CharPatches.cs`/`Art.cs` 的可见界面；只新增调试命令（`t:enc`/`t:foes`/`t:forcedodge:never`），玩家正常游玩不可见。
- 截图证据（`/home/firefly/zhiji-testenv/evidence/r20-3.3.78-multienemy/shots/`，1920×1080，llvmpipe，未入 git）：

| 截图 | 画面内容 | 核对项 | 结果 |
|---|---|---|---|
| `A-slimes-weak.png` | 3 敌 `SLIMES_WEAK` 开场（Twig S/M、Leaf S） | 敌人槽位/意图/血条、手牌、HUD 三行、顶栏 | 通过；无重叠/溢出 |
| `A-slimes-retort-chime.png` | 3 敌 + 6 层影返/风铃触发后（`energy` 测试台 9） | 3 敌仍存活、HUD 第三行 `卑贱 2（额外回合 0/2）`、手牌 6 张 | 通过；截图取于出牌后，血条/流血数字已刷新 |
| `B-exos-bulwark.png` | 4 敌 `EXOSKELETONS_NORMAL` + 8 层卑贱 `VILE_BULWARK` 后 | 4 个敌人血条/意图并排、角色盾牌显示 **14**、HUD 三行 `卑贱 8（额外回合 0/2）`、手牌 5 张 | 通过；盾牌 14 与 `state block=14` 一致；HUD 不压敌人/手牌 |
| `B-exos-group-dodge.png` | 下一回合（3 次群攻后，`Player Turn 3`） | HUD、意图（10/10/3×3）、手牌、能量 3/3、敌人流血图标 | 通过；无遮挡/错位 |

- 布局观察：4 敌场景（1920×1080）下敌人分列中部，手牌/能量/结束回合与 HUD 三行均在原版安全区；`卑贱` 第三行止于左侧，不进入敌人意图区。无新美术需求，本轮不做布局改动。
- 未验证/仍开放：W4 真实鼠标点击/悬停（`bin/input.sh`）、非 16:9 分辨率下事件页/toast/HUD、奖励/商店节点缩略图、`UnboundHeart` 心声与 HUD 第三行同屏、原版事件场景与「残影岔路」文案意象的美术匹配；截图为本轮调试遭遇，非自然跑团/商店/奖励页。

## 25. 第 21 轮（3.3.79）：无美术/UI 资源或布局变更；战备会议 4 选项/签均纹章结果页实机截图

- 本轮未修改/新增/删除任何 `pkg/zhiji/art/` 文件（art 文件 287 不变，无备份需求）；未改 `Visuals.cs`/`CharPatches.cs`/`Art.cs` 的可见界面；只新增事件选项与 3 条 Loc、`t:counciltest` 调试命令，玩家正常游玩可见的变化是战备会议多了一个「签均纹章」选项。
- 截图证据（`/home/firefly/zhiji-testenv/evidence/r21-3.3.79-council/`，1920×1080，llvmpipe，未入 git）：

| 截图 | 画面内容 | 核对项 | 结果 |
|---|---|---|---|
| `r21c-council-initial.png` | 战备会议初始页（宿主 `RanwidTheElder` 原版场景） | 标题「战备会议」、初始文案“战、守、均，还是回去？签个字，我们好做绩效。”、4 个选项（签战纹章/签守纹章/签均纹章/不签）与各自描述、顶栏 HP 139/139/金币 223、遗物栏 | 通过；4 个选项完整渲染、无截断/重叠；第 3 个选项「签均纹章」显示“失去 5% 最大生命；获得遗物【均衡纹章】。” |
| `r21c-council-balance-page.png` | 选「签均纹章」后的结果页 | 结果文案“均字那一栏盖了章。天平两头各落下一粒砝码，谁也没比谁重。”、顶栏 HP 132/132（-7）、遗物栏末尾新增天平图标、Proceed 按钮 | 通过；HP 与 `war council -maxhp 7` 一致；天平图标与 `icon_balance` 一致；无 HUD 遮挡 |

- 布局观察：4 个选项纵向排列在右侧，仍在原版事件页安全区内；结果页标题/正文/Proceed 与顶栏无重叠。无新美术需求，本轮不做布局改动。
- 未验证/仍开放：W4 真实鼠标点击/悬停（`bin/input.sh`）、非 16:9 分辨率下事件页/toast/HUD、奖励/商店节点缩略图、`UnboundHeart` 心声与 HUD 第三行同屏、原版事件场景与文案意象的美术匹配；本轮只验证了「签均纹章」分支，战/守/不签分支未重跑。

## 26. 第 22 轮（3.3.80）：红神余宴事件页（复用红心底图）+ 真实鼠标悬停/点击 + 底图泄漏修复

- 本轮**未修改/新增/删除任何 `pkg/zhiji/art/` 文件**（art 文件 287 不变，无备份）；未改 `Visuals.cs`/`CharPatches.cs`/`Art.cs` 的绘制代码。第三层「红神余宴」沿用已有 `event_red_heart.png`（红神教堂，1920×1080，左侧心脏构图）作为被劫持事件房的底图；新增的玩家可见 UI 是事件标题/描述/3 选项/3 结果页的 11 条中文字串（`RED_AFTERFEAST.*`）。
- 修复的可见问题（R26-03）：`_redHeartArtActive` 在红神之心事件后从不复位，后续任意事件房都会被换成 `event_red_heart.png` 底图（即使标题/选项已是原版事件）。现在 `EventRoomReadyPostfix` 每次按当前事件重算该标志并回写，`HookRoomEvents` 进入非事件房时清位；V2 用 `HungryForMushrooms` 验证原始篝火场景恢复。
- 截图证据（`/home/firefly/zhiji-testenv/evidence/r22-3.3.80-chain/`、`r22r-3.3.80-final/`，1920×1080，llvmpipe，未入 git）：

| 截图 | 画面内容 | 核对项 | 结果 |
|---|---|---|---|
| `r22a-heart-initial.png` | 第二层红神之心（共享宿主 `RoundTeaParty` 被劫持） | 标题「红神之心」、初始文案、3 选项（接过心脏/剖开胸腔/关上门）、顶栏 HP 139/139 金 223、红心底图 | 通过；选项已由包装层替换（修复前此处会显示宿主原选项）；无重叠/截断 |
| `r22a-feast-initial.png` | 第三层红神余宴初始页（`RoundTeaParty` 宿主） | 标题「红神余宴」、初始文案、3 选项（留旧牌/留血肉/什么也不留）、HUD 125/125、13 层 | 通过；红心底图与文字/选项分区，无残留宿主场景元素 |
| `r22a-feast-luggage-page.png` | 选「留下旧牌」后的结果页（r22a 构建；含 `t:report` 调试 toast） | 标题/结果文案/Proceed、HUD 金 239→283 动画中 | 通过（有调试 toast，仅测试路径）；llvmpipe 下结果文字淡入约 5~7s |
| `r22a-feast-flesh-page.png` | 选「留下血肉」后的结果页 | 结果文案 + 两张升级卡预览（PulseAid+、Brace+）；HUD 115/115、牌组 11 | 通过；升级预览来自引擎 `CardCmd.Upgrade`（与原版升级事件一致），会暂时盖住正文；`t:report` toast 为调试路径 |
| `r22a-feast-leave-page.png` | 选「什么也不留」后的结果页 | 结果文案；HUD 88/115、金 313 | 通过 |
| `r22r-feast-initial-clean.png` | 最终构建；第三层余宴初始页（宿主 `ThisOrThat`，未等待淡入） | 标题/描述/3 选项/红心底图；HUD 125/125 | 通过；无宿主残影场景（`ThisOrThat` 的分岔/影子未出现） |
| `r22r-feast-luggage-page-clean.png` | 最终构建；选「留下旧牌」后等待 9s 的干净结果页 | 标题「红神余宴」、完整结果文案、Proceed；顶栏 125/125、金 283、牌组 11 | 通过；无调试 toast，文字淡入完成 |
| `r22a-after-done-normal-event.png` | 余宴完成后进入 `HungryForMushrooms`（原版第三层事件） | 原版标题/英文文案/篝火场景/原版选项 | 通过；无红心底图泄漏（修复前此处会被替换为红心背景） |
| `r22a-feast-mouse-before.png` | 真实鼠标测试前（余宴初始页） | 3 选项默认态 | 通过 |
| `r22a-feast-mouse-hover.png` | `input.sh mousemove 1300 640` 后 | 首选项「留下旧牌」出现青色描边高亮 | 通过；真实鼠标悬停生效 |

- 真实鼠标：`bin/input.sh --session r22a mousemove 1300 640`（截图见上）后 `click 1`，真实点击「留下旧牌」→ 日志 `red afterfeast: luggage removed=STRIKE_IRONCLAD basics=5 deck=10 gold=373`（点击前 deck 11 / gold 313），验证事件选项的真实鼠标点击路径（此前只用 `press:` 调试命令）；W4 真实鼠标点击/悬停事件选项就此关闭。
- 布局/可读性观察：事件页 1920×1080 下标题、正文（约 5 行）、3 个选项（各 2 行标题+描述）都在原版安全区，选项与 HUD/顶栏无重叠；文字沿用游戏中文字体；结果页在 llvmpipe 下淡入慢（已与 3.3.76 的 5~7s 观察一致，非新问题）；「留下血肉」的升级卡预览会短暂盖住结果页正文（引擎自带升级预览，可接受；正常 GPU 下时间更短）。
- 仍开放：W4 卡牌/关键词真实鼠标悬停；非 16:9 分辨率下事件页/toast/HUD；奖励/商店节点缩略图；`UnboundHeart` 心声与 HUD 第三行同屏；原版事件场景与其它自建事件文案意象匹配。本轮复用的红心底图与被强制劫持的第三层宿主场景（如 `ThisOrThat`、`RoundTeaParty`）在截图中未出现明显残留，但“任意宿主”的极端场景（如带粒子/自定义布局的事件）仍未逐一验证。

## 27. 第 23 轮（3.3.81）：收割流新卡图/能力图标 + 力量栏资源归零/回合开始同步修正

### 27.1 范围与本地美术资源（不入 git）

- 新增 5 个本地派生文件（`pkg/zhiji/art/` 顶层文件 **287→292**）：`reap_guard.png`、`reap_guard_up.png`、`autumn_harvest.png`、`autumn_harvest_up.png`、`icon_buff_autumn_harvest.png`。**未覆盖/未修改/未删除任何既有美术文件**，因此无需对既有资源做备份；源文件（`reap_scythe.png`、`reap_rite.png`、`icon_buff_reap.png`）保持原样、未改动。
- 来源/许可：全部派生自项目既有本地卡图/图标（自有/已在 mod 内使用的素材），不使用外部素材；生成脚本 `tools/art/make-reapwave-art.sh`（仓库内，可复现）：
  - `reap_guard.png` ← `reap_scythe.png`（`-flop -colorspace Gray -fill '#3f8f6a' -tint 100%`，冷绿双色调；取原六边形卡框的“盾”意象）
  - `autumn_harvest.png` ← `reap_rite.png`（同上，`#c98a2e` 琥珀色）
  - `*_up.png`：`magick <key>.png -modulate 122,112,100 -fill '#e2b53a' -tint 35% -colorize 8%`（与 `make-up-art.sh` 相同的保留黑底金化公式）
  - `icon_buff_autumn_harvest.png` ← `icon_buff_reap.png`（128×128，`-modulate 100,110,90` 色相偏移到琥珀橙，与金色的收割图标区分）
- 尺寸/格式：卡图/升级图 512×512 PNG（8-bit），能力图标 128×128 PNG。`tools/audit` 现报 `ART files=292 cards=101 baseOwn=101 upOwn=101 baseMissing=0 upMissing=0`、`RELICART unchanged`（遗物图标未动）。

### 27.2 游戏内核对（V2，1920×1080，llvmpipe，隔离容器）

| 截图（`/home/firefly/zhiji-testenv/evidence/`） | 画面内容 | 核对项 | 结果 |
|---|---|---|---|
| `r23a-3.3.81-reap/r23a-hand-newcards.png`（中间构建 `2fb430b4…`，卡图/文案与最终构建相同） | 手牌中并排的「穗盾」「秋收」 | 卡名/费用/类型框/卡面：穗盾=绿色冷调六边形盾牌图 + 灰色 Skill 框 + “Skill”；秋收=琥珀金权杖图 + 蓝绿色 Power 框 + “Power”；中文无缺字、无裁切、卡面与卡名对应 | 通过 |
| `r23e-3.3.81-reap/r23e-hand-newcards.png`（最终构建） | 战斗开始手牌（穗盾 + 蓄势 + 初始牌）与 HUD | 穗盾在手牌中的卡面/HUD 两行（饥饿/搏动/收割/闪避）正常；`收割 0/100` 显示；能量 0/3 时仍按原版节奏显示 | 通过（该帧秋收被同手牌遮挡，未作为两张卡并排证据） |
| `r23e-3.3.81-reap/r23e-reapguard-up-hand.png`（最终构建） | 回合 2 手牌含「穗盾+」 | 升级卡名绿色「穗盾+」、升级卡面金色调；HUD `收割 10/100`、`搏动 2`、`饥饿 6/100` 与 `state`（reap=10/pulse=2/hunger=6）一致 | 通过（手牌扇形靠右，卡面部分被视口边缘裁切，属原版手牌布局） |

### 27.3 资源显示修复（W4/W5，非美术资源改动）

- **镜像力量归零移除**（`Powers.cs` `Set<T>`）：旧代码资源归零时力量栏仍保留旧层数（V2 修复前：`state pulse=0` 同刻 `powers PULSE_POWER=3`）。现在 `value<=0 && cur!=null` 时 `PowerCmd.Remove<T>`；V2 最终构建 r23e：秋收升级打出后 `state pulse=0` 且 `powers` 不再列出 `PULSE_POWER`，其余 `STAND_POWER=11 HUNGER_POWER=9 REAP_POWER=19` 与 state 一致。
- **回合开始镜像同步**（`OnPlayerTurnStart` 末尾 `ZhijiPowers.Sync(player)` + `turn start sync`）：旧实现回合开始的资源变化（包括本轮秋收、以及既有的旧镰刀/回刃石/高跷/饥饿律动/号令咬击等）在下一次出牌前不会刷新力量栏（V2 修复前：`state reap=10` 同刻 `REAP_POWER=6`）。V2 最终构建 r23e：`endturn` → `autumn harvest +4 reap 6 -> 10` + `turn start sync`，`powers` 立即与 `state` 一致；RedGod 回合同样刷新（`REAP_POWER=29`）。仅改力量显示与同步，不改任何资源数值/结算。
- 未做逐像素前后对比截图（力量栏小图标区域小；以 `powers` 调试输出 + 修复前/后日志对照为证据，见审计 R27-03/R27-04）。

### 27.4 未验证 / 仍开放

- 真实鼠标悬停卡牌关键词、非 16:9 分辨率（事件页/toast/HUD）、奖励/商店节点缩略图、`UnboundHeart` 心声与 HUD 第三行同屏——仍未做，保留在下一轮队列。
- 新卡面为派生图，未做专门的美术风格评审（与既有收割家族 `glean/reap_scythe/reap_rite` 同源，风格一致）；非中文/高对比/色盲模式未验证。
- 截图路径与日志在 `/home/firefly/zhiji-testenv/evidence/r23a-3.3.81-reap/`、`r23e-3.3.81-reap/`（不入 git）。

## 28. 第 24 轮（3.3.82）：无美术/UI 资源与布局改动；三连事件页回归截图

- 本轮无任何 `pkg/zhiji/art/` 文件改动（顶层仍 292 个文件，无新增/覆盖/删除，无需备份），也未修改 `Visuals.cs`/`CharPatches.cs`/`Art.cs` 或 UI 布局代码。工程清理（`ModEntry.cs` 删除未注册旧补丁）不触及任何美术/UI 路径；`EventPortraitPrefix`/`EventRoomReadyPostfix`/`ApplyEventArt`/`Visuals` 周期路径保持不变。
- 仍然拍了事件链截图作为“清理后 UI 未回退”的实机证据（均不入 git）：

| 截图（`/home/firefly/zhiji-testenv/evidence/`） | 画面内容 | 核对项 | 结果 |
|---|---|---|---|
| `r24e-3.3.82-events/r24e-heart-options.png`（r24e 会话，最终构建 3.3.82） | 第二层 `ThisOrThat` 宿主 → 红神之心 | 标题/描述/3 个选项（接过心脏/剖开胸腔/关上门）正常，红神底图生效，无宿主原文残留 | 通过 |
| `r24e-3.3.82-events/r24e-feast-options.png` | 第三层 `RoundTeaParty` 宿主 → 红神余宴 | 标题/描述/3 个选项（留下旧牌/留下血肉/什么也不留）正常，红神底图生效 | 通过 |
| `r24h-3.3.82-hatchhost/r24h-hatch.png` | 第一层 `Reflections` 宿主 → 孵化完成 | 2 个选项（签下名字/推开合同）正常，原版 Reflections 场景仍在（孵化不使用红心底图） | 通过 |
| `r24h-3.3.82-hatchhost/r24h-heart-on-reflections.png` | 第二层同一 `Reflections` 宿主 → 红神之心 | 3 个红神之心选项正常，红神底图生效；证明删除宿主层红心/余宴分支后包装层仍生效 | 通过 |

- 未验证/仍开放（与上一轮相同）：真实鼠标悬停卡牌关键词、非 16:9 分辨率事件页/toast/HUD、奖励/商店节点缩略图、`UnboundHeart` 心声与 HUD 第三行同屏、原版事件场景与文案意象不匹配（孵化仍使用 Reflections 原版场景）。

## 29. 第 25 轮（3.3.82）：无美术/UI 资源与布局改动；收割 HUD 截图回归

- 本轮无任何 `pkg/zhiji/art/` 文件改动（顶层仍 292 个文件，无新增/覆盖/删除，无需备份），也未修改 `Visuals.cs`/`CharPatches.cs`/`Art.cs` 或 UI 布局代码。`tools/v3-reap.py` 只调用游戏内真实 `play:`/`endturn` 与已有 `state`/`powers` 调试输出，不触及美术/UI 路径。
- 再次拍了 4 张 V3 过程截图作为“收割 HUD/力量栏/卡面在长回合中正常刷新”的实机证据（均不入 git，位于 `/home/firefly/zhiji-testenv/evidence/r25-3.3.82-reap/`）：

| 截图 | 画面内容 | 核对项 | 结果 |
|---|---|---|---|
| `base/base-reap100-t6.png` | 未升级单张收割流 T6 回合开始（秋收+穗盾+拾穗，无遗物） | HUD 第二行 `收割 100/100`、`下次变身→红神·守（攻5/守6）`、`下回合自伤 -5`；场景/攻击特效/手牌正常 | 通过 |
| `upgraded/upgraded-reap100-t4.png` | 全升级 T4 第 3 张【拾穗+】结算帧（90→99→100） | 卡面「拾穗+」金框、8 伤害/15 收割；HUD 仍显示 99/100（截图抓在结算动画中，`state` 已 100）；无缺字/裁切 | 通过（说明 HUD 刷新晚于 state 一帧，非 bug） |
| `stacked/stacked-reap100-t2.png` | 旧镰刀+回刃石 + 全升级 T2 第 1 张【丰收仪典+】后 | HUD `收割 100/100`、顶栏新遗物图标（OLD_SCYTHE/REAPSTONE）正常；卡面「丰收仪典+」40 收割/抽 2 | 通过 |
| `evolve/evolve-reap100-t4.png` | 全升级 T4 第 2 张【拾穗+】结算帧（90→100，即将 evolve） | 卡面「拾穗+」；HUD 99/100（同 upgraded，state 已 100）；变身预告 `攻4/守5` | 通过（同一帧时序） |

- 布局/可读性观察：1920×1080 下 HUD 两行、力量栏图标、顶栏遗物、手牌/费用、回合横幅均正常；长回合（T6）中 HUD 的“收割/饥饿/搏动/下回合自伤/下次变身”全部随 `state` 更新（`powers` 与 `state` 一致由 r23e/r25 日志验证）。本轮未改任何字号/对齐/颜色。
- 未验证/仍开放：W4 卡牌/关键词真实鼠标悬停、非 16:9 分辨率事件页/toast/HUD、奖励/商店节点缩略图、`UnboundHeart` 心声与 HUD 第三行同屏、原版事件场景与文案意象匹配（与第 24 轮相同）。

## 30. 第 26 轮（3.3.83）：HUD 替身可见化 + UnboundHeart 心声修复 + 真实悬停/奖励缩略图/16:10 实机

### 30.1 美术资源与备份

- **未改任何 `pkg/zhiji/art/` 文件**：`tools/audit` 口径 `ART files=292 cards=101 baseOwn=101 baseMissing=0 upOwn=101 upMissing=0`，无新增/覆盖/删除；因此无需备份原图，也没有新增来源/许可条目。
- 代码回滚点：本轮 UI 代码改动在提交 `3daf807`（`src/Visuals.cs`、`src/ModEntry.cs`、`src/State.cs`、`tools/v2.sh`、`pkg/zhiji/zhiji.json`）；如需回退按该提交 revert 即可，不涉及资源文件。
- 截图/日志均在仓库外：`/home/firefly/zhiji-testenv/evidence/r26-3.3.83-hud-ui/`（修复后）、`/home/firefly/zhiji-testenv/evidence/r26pre-3.3.82-before/`（修复前对照）；不入 git。

### 30.2 UI 代码改动

| 文件 | 改动 | 玩家可见效果 | 验证 |
|---|---|---|---|
| `src/State.cs` | `ZhijiState.StandCap = 20`；`AddPulse` 用常量（数值不变） | 替身上限的单一来源 | V1/V2 `standhud full=[替身 20/20]` |
| `src/Visuals.cs` | 新增 `StatStandHint(int)`；`SyncStatPanel` 第一行追加 `替身 X/20`（>0 时），签名缓存加 `z.Stand` | 幼年 HUD 第一行：`幼年 搏动 X 饥饿 Y/100 替身 Z/20`；0 层不显示；超上限按 20/20 显示；不新增行 | V2 r26a `t:hudtext ... stand=9 standHint=[替身 9/20]` + `r26a-hud-4lines-stand.png`；r26g/r26j 16:10 截图 |
| `src/Visuals.cs` | 战斗心声：按 `pl.Relics` 含 `UnboundHeart` 追加 HUD 第 4 行 `她的想法：「…」`（每 12s/首次）；删除不可达 `!inCombatNow` 旧块 | 战斗中 HUD 变 4 行（资源 / 次行 / 卑贱 / 心声） | `r26a-hud-4lines-stand.png`、`r26g-hud-1600x1000.png`、`r26j-hud-toast-1920x1200.png` |
| `src/Visuals.cs` | 地图心声 `UpdateMapThought` 改用 `MapScreenVisible()`（+`MapRoom` 兜底）与 `mapCovered`（Pile/Shop/Overlay/RelicInspect/Pause）；`SyncStatPanel` 在地图可见时 `EnsureStatPanel()` | 常规地图（含读档奖励页→Skip 回来）显示粉色 `她的想法：「…」` 于左上 `(18,272)`，遗物详情/牌堆/暂停/奖励页不覆盖 | `r26e-map-thought.png`、`r26f-map-thought.png`、`r26e-inspect-thought-hidden.png`、`r26f-pause-over-thought.png`、`r26f-map-after-pause-closed.png` |
| `src/Visuals.cs` | `ScanUiLayers`/`FindVisibleUi` 在地图可见时忽略 `NRewardsScreen`；`BlockingUiTypes` + `NPauseMenu`；`UiLayerFlags.Pause=16`；RelicInspect 分支隐藏心声 | 地图上的 HUD/心声不再被压在下面的奖励页误判；暂停菜单保持遮罩在上 | r26e `t:uistate layers=0 blocking=- thought=True`；r26f 暂停截图 |
| `src/Visuals.cs` + `src/ModEntry.cs` | 新增 `DebugUiState()` 与 `t:uistate`（`layers/map/blocking(含祖先链)/statLayer/thought/thoughtText/toast`） | 仅调试输出，不影响正常界面 | r26e/r26f/r26j 日志 |
| `tools/v2.sh` | 新增 `standhud` 回归用例（54→55）；`/home/firefly/zhiji-testenv/bin/common.sh` 支持 `STS2_SCREEN`（仅测试台） | 无玩家可见变化 | r26r3 55/55 PASS |

### 30.3 实机截图清单（均在 `/home/firefly/zhiji-testenv/evidence/`，仓库外）

| 截图 | 环境/状态 | 画面内容 | 结论 |
|---|---|---|---|
| `r26pre-3.3.82-before/r26pre-combat-hud-before.png` | 3.3.82，1920x1080，战斗中持有 `UNBOUND_HEART` + 卑贱 12 | HUD 仅 3 行：无「替身」、无「她的想法」 | 修复前对照（确认缺陷） |
| `r26-3.3.83-hud-ui/r26a-hud-4lines-stand.png` | 3.3.83，1920x1080，`relic:unbound_heart`+`pulse:8`+`vile:16` | HUD 4 行：`幼年 搏动 0 饥饿 5/100 替身 9/20` / 资源+`下次变身→红神·均（攻0/守0）` / `卑贱 16（回合结束触发额外回合，已用 0/2）` / `她的想法：「还有一个胃是空的。」` | 通过；无重叠，4 行高约 140px（y≈150→290） |
| `r26-3.3.83-hud-ui/r26a-hover-glean.png` | 3.3.83，`bin/input.sh --session r26a mousemove 800 900` 真实鼠标悬停手牌「拾穗」 | 卡牌放大（费用 1/拾穗/攻击/造成6点伤害。获得10点收割。），右侧「机制说明 收割—幼年与红神都能累积到 100；红神满 100 自动获得【收获】，也可用收割之镰等兑现」；HUD 4 行仍在左上 | 通过；W4「真实鼠标悬停卡牌/关键词」关闭（卡牌+机制词条） |
| `r26-3.3.83-hud-ui/r26e-map-thought.png` | 3.3.83，读档奖励页→`press:skip`→地图 | 地图左上 `她的想法：「还有一个胃是空的。」`（24px 粉字 7px 黑描边），无 HUD 资源行，无立绘残影 | 通过；`t:uistate layers=0 map=True blocking=- statLayer=True thought=True` |
| `r26-3.3.83-hud-ui/r26e-inspect-thought-hidden.png` | 同一会话 `inspectrelic:FLESH_STILTS` | 全屏遗物详情（血肉高跷 Rare Relic/描述/flavor），地图被压暗；心声不显示 | 通过；`layers=8 map=True thought=False`；关闭后恢复 `thought=True` |
| `r26-3.3.83-hud-ui/r26f-pause-over-thought.png` | 3.3.83，地图上 `press:@PauseButton` | Paused/Resume/Settings/Compendium/Give Up/Save and Quit，暂停遮罩盖住 HUD 层（CanvasLayer 5），心声不露出 | 通过；暂停绘制在 HUD 层之上，退出暂停后心声恢复 |
| `r26-3.3.83-hud-ui/r26f-map-after-pause-closed.png` | 同上，Esc 关闭暂停 | 地图 + 心声重新显示 | 通过 |
| `r26-3.3.83-hud-ui/r26k-cardreward.png` | 3.3.83，奖励页 `press:add` → `Choose a Card` | 3 张卡牌缩略图（血刺/哄睡/第三张被提示框遮挡）+ 描述；右侧「机制说明 血肉—召唤物：替本体承受攻击伤害…」；HUD 隐藏 | 通过；奖励选牌页卡牌缩略图与机制词条悬停可见；未恰好抽到第 23 轮新卡（随机） |
| `r26-3.3.83-hud-ui/r26j-hud-toast-1920x1200.png` | 3.3.83，Xvfb 1920x1200，`aspect_ratio=sixteen_by_ten`，`t:viletoast` | 16:10 逻辑视口 1920x1200：HUD 4 行（含 `替身 7/20`、卑贱、心声）+ 金色 36px toast「卑贱之物：额外回合（1/2）」居中于上方（`t:uistate toast=1:1920x64@0,156`） | 通过；toast 与 HUD 首行在水平方向不重叠（toast 居中、HUD 左对齐） |
| `r26-3.3.83-hud-ui/r26j-event-1920x1200.png` | 同上，`crossroad` 打开残影岔路 | 标题「残影岔路」、正文 4 行、3 个选项框（追进/买铃/留在原地）完整显示，右侧无裁切 | 通过（16:10 逻辑布局）；底部 115px 黑带是 Xvfb 窗口高度限制，事件内容在 y≈800 内结束 |
| `r26-3.3.83-hud-ui/r26g-toast-1600x1000.png` / `r26h-toast-1600x1000.png` | 1600x1000 Xvfb + 默认 16:9/fullscreen | 原版顶栏右侧（地图/牌组/齿轮）与事件页右侧被裁切：Godot 建 1920x1080 窗口、X root 只截 1600x1000 | 环境/游戏层现象，非 mod 布局（证据见审计 O-64） |
| `r26-3.3.83-hud-ui/r26i-event-1600x1000.png` | 1600x1000 + 窗口化 1600x1000 + sixteen_by_ten | `[Display]` 把窗口钳到 1280x1000，游戏按 1920 逻辑宽不缩放 → 原版事件页同样右侧裁切；但 mod HUD/toast/心声在可见区完整 | 同属环境限制；有效 16:10 验证改用 r26j |

### 30.4 布局/可读性核对

- **1920×1080**：HUD 第一行新增 `替身 X/20` 后最长仍只到 x≈600；第二行最长约 x≈1300（`下次变身→红神·均（攻0/守0） 闪避 15%` 等）；第三行卑贱 x≈500；第四行心声 x≈420；行高约 32–36px，整体 y≈150→290，不遮挡敌人（Bygone Effigy 在右侧 x≈700+ 的意图/血条在 y≈900+）与手牌（y≈820+）。
- **1920×1200（16:10 逻辑）**：HUD/toast/心声/事件页均在可见区；toast 居中于 y=156 逻辑，`Size=(1920,64)`，`Position=(0, vp.Y*0.13)` 自适应视口高度；事件页使用原版布局，在 1920 宽下完整。
- **窄窗口**：1600x1000 物理 Xvfb 下 Godot 的 fullscreen 窗口与内容缩放不受控（见 O-64），无法据以判断 mod 在 1366×768/1600×900 的布局；mod 自身 HUD 是左上锚定 + 视口宽自适应的 toast/心声，风险点是第二行在高 DPI/大字号下的换行（未验证）。
- 字号/颜色未改：HUD 26px 白字 8px 描边；心声 24px 粉字 7px 描边；toast 36px 金橙字 12px 描边；与既有 §9.4/§21 一致。

### 30.5 未验证/仍开放

- 商店节点内新卡缩略图实拍（本轮只验证奖励页遗物缩略图 + 奖励选牌页卡牌缩略图）。
- 更窄物理分辨率 / 高 DPI / 大字号下的换行；21:9 逻辑布局（`twenty_one_by_nine` 对应 2580x1080）。
- `UnboundHeart` 心声 12 秒随机节奏、4 句通用文本在真实跑团中的观感（是否改情境化文本留待后续，仅文本表、不涉数值）。
- 原版事件场景与自建事件文案意象的美术匹配（已在 §22/§25 记录为独立待办，本轮未动事件底图）。

## 31. 第 27 轮（3.3.84）：新卡「预判」本地派生卡图/升级图/能力图标（新增 3 个文件，无覆盖）

### 31.1 美术资源与备份

- **新增 3 个本地文件**（`pkg/zhiji/art/` 顶层文件 **292→295**，不提交 git）：

| 文件 | 来源 | 处理 | 许可/说明 |
|---|---|---|---|
| `foretell.png` | `dodge_whirl.png`（项目既有本地卡图） | `magick dodge_whirl.png -flop -modulate 100,115,195 -depth 8 -strip`（水平翻转 + 冷青色调） | 派生自有素材；源文件未改动 |
| `foretell_up.png` | `foretell.png` | `-modulate 122,112,100 -fill '#e2b53a' -tint 35% -colorize 8%`（沿用 `tools/art/make-up-art.sh` 的保留黑底金色公式） | 同上 |
| `icon_buff_foretell.png` | `icon_buff_dodge_chance.png`（项目既有能力图标，128×128） | `-modulate 100,120,195 -depth 8 -strip`（色相偏移到冷青） | 同上；与红色系能力图标区分 |

- **未覆盖/未修改/未删除任何既有美术文件**（无旧文件需备份）；源文件 `dodge_whirl.png`、`icon_buff_dodge_chance.png` 保持原样；`tools/art/make-foretell-art.sh` 记录生成命令，可重复生成。
- 回滚点：删除上述 3 个文件并 revert 提交 `ddc5913` 涉及的代码即可；美术文件不在 git 中。

### 31.2 UI 代码改动

| 文件 | 改动 | 玩家可见效果 | 验证 |
|---|---|---|---|
| `src/Cards.cs` | 新增 `Foretell`（1 费 Uncommon Skill，`Amt` 1/2） | 手牌出现「预判」卡图（青色人物、1 费、描述“获得 1 层【预判】：下一次你受到伤害时，视为闪避成功，并消耗 1 层。”） | `r27f-3.3.84-foretell-hand.png` |
| `src/Powers.cs` + `PowerArtMap` | 新增 `ForetellPower`；`PowerArtMap` 加 `ForetellPower→dodge_instinct` | 能力栏出现冷青图标（`icon_buff_foretell.png`）与层数 1/2；悬停标题/描述由 `foretell_power.title/description` 提供 | `r27f-3.3.84-foretell-power.png`（能力栏图标 +1）；`t:foretell keys=4/4` |
| `src/Character.cs`、`src/Events.cs` | 入卡池 / 残影岔路牌池 5→6 | 奖励/商店可获得；残影岔路“追影/买铃”的随机闪避牌可抽到预判 | `filtered(113)` 含 `FORETELL`；`t:forktest pool=6` |

### 31.3 实机截图（`/home/firefly/zhiji-testenv/evidence/`，仓库外）

| 截图 | 环境/状态 | 画面内容 | 结论 |
|---|---|---|---|
| `r27f-3.3.84-foretell/r27f-3.3.84-foretell-hand.png` | 3.3.84，1920x1080，Bygone Effigy 测试战，`give:FORETELL` 后 | 手牌最右「预判」1 费 Skill，冷青卡图；HUD 三行（无 UnboundHeart 的 profile）；能量 1/3；无缺字/裁切 | 通过 |
| `r27f-3.3.84-foretell/r27f-3.3.84-foretell-power.png` | 同上，`play:FORETELL` 后 | 玩家血条下方能力栏最右多一个冷青图标 ×1（`FORETELL_POWER=1`）；能量 0/3、防御计数 3 | 通过（能力图标与层数可见） |
| `r27f-3.3.84-foretell/r27f-final.png` | 同上，多轮 `hurt:`/`relic:`/`giveup:` 之后 | 战斗界面与 HUD 正常，无异常堆叠/残影 | 通过（长会话稳定性） |

### 31.4 布局/可读性核对

- 1920×1080：手牌区 6 张时「预判」仍完整可见（最右一张，1 费左上角）；卡图与描述无溢出；能力栏图标位于血条下方、与既有 5 个能力图标同尺寸。
- 文字：卡面 3 行描述（“获得 1 层【预判】：下一次你受到伤害时，视为闪避成功，并消耗 1 层。”）在手牌 512 卡图上未超框；能力描述由引擎按 `{Amt}` 渲染为层数。
- 未改任何既有字号/颜色/布局代码；`sim` 之外未测更高 DPI。

### 31.5 未验证/仍开放

- 预判在奖励页/商店节点缩略图与悬停机制词条（`预判` 是能力名，非新关键词；悬停能力图标应显示 `foretell_power.description`，本轮未截图悬停能力图标，只验证了图标+层数）；商店节点缩略图 O-63 仍开放。
- 21:9 / 更窄物理分辨率（O-64 环境限制）。
- 原版事件场景与自建事件文案意象匹配（未动）。

## 32. 第 28 轮（3.3.85）：新卡「预兆」派生卡图/升级图 + 遗物「先见之匣」自有图标 + 商店库存覆盖层实拍

### 32.1 新增本地美术文件（4 个，art 295→299，不入 git）

| 文件 | 尺寸 | 来源/生成 | 用途 | 修改范围 |
|---|---|---|---|---|
| `omen.png` | 512×512 PNG | `foretell.png -modulate 108,118,20`（冷青 → 琥珀橙；`-depth 8 -strip`） | 卡牌 `OMEN`「预兆」基础卡图 | 派生自项目既有本地卡图 `foretell.png`；源文件不改 |
| `omen_up.png` | 512×512 PNG | `omen.png -modulate 122,112,100 -fill '#e2b53a' -tint 35% -colorize 8%`（沿用 `make-up-art.sh` 的保留黑底金色公式） | 升级卡「预兆+」卡图 | 同上 |
| `icon_foresee.png` | 128×128 PNG | 自有程序化绘制（ImageMagick）：暗紫圆底 + 金色匣框 + 米色眼白 + 青色瞳孔 + 金色瞳点 + 左下金线 | 遗物 `FORESEE_CHARM`「先见之匣」小图标（顶栏/奖励/详情） | 新文件，自有绘制 |
| `icon_foresee_big.png` | 512×512 PNG | 同一套几何按 p=4 缩放重绘 | 遗物详情页 512 大图 | 新文件，自有绘制 |

- 生成脚本：`tools/art/make-omen-art.sh`（可重复生成；`ZHIJI_ART` 可指向其它目录）。视觉核对接触表：`foretell.png`（冷青）/ `omen.png`（琥珀橙）/ `omen_up.png`（金橙红）三张并排区分明确；图标放大后线条清晰。
- **未覆盖/未修改/未删除任何既有美术文件**（无需备份）；源文件 `foretell.png` 保持原样。新增文件均在 `.gitignore` 的 `pkg/zhiji/art/` 下，不入 git。
- 回滚点：删除上述 4 个文件并 revert 提交（代码侧 `Omen`/`ForeseeCharm`/`RelicIconKey`/Loc/测试台）即可。

### 32.2 UI 代码改动

| 文件 | 改动 | 玩家可见效果 | 验证 |
|---|---|---|---|
| `src/Cards.cs` | 新增 `Omen`（1 费 Uncommon Attack，`Damage` 6/8） | 手牌出现「预兆」卡图（琥珀橙人物、1 费、Attack 标签、描述：造成 6 点伤害。若目标仍存活且你有【预判】，消耗 1 层，再造成 6 点伤害并抽 1 张牌。） | `r28f-omen-hand.png`（基础与升级版同在手中） |
| `src/Relics.cs`、`src/Character.cs`、`src/CharPatches.cs` | 新增 `ForeseeCharm`（Uncommon）并映射 `icon_foresee`；入普通遗物池 | 顶栏遗物栏最右出现眼睛/金匣图标；奖励可获；详情页显示 512 大图 + 描述 + flavor | `r28f-omen-hand.png`（顶栏图标）、`r28f-foresee-relic.png`（详情页） |
| `src/ModEntry.cs`、`src/Events.cs` | `OnCombatSetUp` 应用 `ForetellPower`；Diner 死数据/19 条不可达 Loc 清理（无 UI 表现变化） | 战斗开始能力栏出现预判图标 ×1；饭馆当前 3 相位文案不变 | `powers` 日志、`t:foresee keys=3/3`、`ORPHANLOC orphans=0` |
| `tools/audit/orphanloc.py`（工具，非游戏内 UI） | events 文案孤立键检查 | 玩家侧无直接可见变化（减少残留文案） | `events keys=151 orphans=0 duplicates=0`；HEAD 对照 `orphans=19` |

### 32.3 实机截图（`/home/firefly/zhiji-testenv/evidence/`，仓库外）

| 截图 | 环境/状态 | 画面内容 | 结论 |
|---|---|---|---|
| `r28f-3.3.85-omen/r28f-omen-hand.png` | 3.3.85，1920×1080，`t:enc:SLIMES_WEAK@1` 战斗，`give:OMEN` + `giveup:OMEN` 后（手牌 8 张，能量 0/3） | 手牌最右两张为「预兆」（琥珀橙卡图）与「预兆+」（金橙红升级卡图），名称/费用/Attack 标签/描述完整；顶栏遗物栏最右新增先见之匣眼睛图标；敌人为 Twig Slime (M)/Leaf Slime (S) | 通过（新卡基础/升级图、遗物顶栏图标） |
| `r28f-3.3.85-omen/r28f-foresee-relic.png` | 同上，`inspectrelic:FORESEE_CHARM` 后 | 详情页：先见之匣 / Uncommon Relic / 512 大图（暗紫圆底金匣青瞳）/ 描述「战斗开始时，获得 1 层【预判】：下一次你受到伤害时，视为闪避成功，并消耗 1 层。」/ flavor；HUD 被详情页遮住 | 通过（512 大图、Loc、HUD 隐藏） |
| `r28s-3.3.85-shop/r28s-shop-open.png` | 3.3.85，`shoptest` 进商店 → `press:@merchantbutton` 打开库存覆盖层（1920×1080） | 4 张吱咿卡（「血叉」「收拾残局」「血雨」「卑贱循环」）卡图 + 费用 + 价格 + 3 张原版卡（Body Slam/Salvo/Master of Strategy）、3 件遗物（图标+价格）、3 瓶药水、删牌 75 金；HUD 在覆盖层之上 | 通过（W4 商店库存缩略图实拍；本轮 10 次重 roll 未出现 `FORETELL`/`OMEN`，属库存随机） |
| `r28f-3.3.85-omen/r28f-omen-hand.png` 同屏 | — | 4 行 HUD 等沿用既有；SLIMES 战斗 HUD 为 2 行（无卑贱/失控心声） | 通过 |

### 32.4 布局/可读性核对

- 1920×1080 手牌 8 张时「预兆/预兆+」名与底边被手牌扇形压住一部分（所有第 7/8 张手牌同布局，非本卡特异）；卡名、费用、类型图标仍可辨；描述在放大/悬停时显示。商店库存覆盖层 4 张吱咿卡 + 3 张原版卡与遗物/药水排列正常，无缺图/占位/错位。
- 图标：128 小图与 512 大图几何一致（同一函数 p=1/p=4），透明圆底；与「残影风铃」「均衡纹章」同一扁平金色 + 暗红/暗紫底视觉语言。
- 商店库存覆盖层需按 `@merchantbutton` 打开；未打开时只显示商人场景与地毯上的占位纸片（原版行为，r2 旧截图同）。本轮已把正确打开方式写入测试/文档，供后续 W4 验证复用。

### 32.5 未验证/仍开放

- 21:9（2560×1080）与更窄物理分辨率（O-64，无头 Xvfb 限制；需真实显示器/窗口管理器）。
- 商店库存中恰好出现「预兆/先见之匣」或 `FORETELL` 的实拍（库存随机；卡图本身已在上图手牌/详情页验证，奖励池 `filtered(114)` 已含 `OMEN`）。
- 预兆/先见之匣在真实跑团（多战、长局）中的观感与选取率；预判→预兆多件套的抽牌节奏。

## 33. 第 29 轮（3.3.85 → 3.3.86）：V3 边界样本无美术改动；自有基础牌「打击/防御」4 个本地派生卡图

### 33.1 V3 边界样本（3.3.85 阶段）

- `tools/v3-boundary.py` 只调用游戏内真实 `play:`/`endturn` 与调试 `state`/`powers`/`minions`/`t:foes`，不触及美术/UI 渲染路径；3.3.85 阶段（V3 证据 r29a/r29b/r29d/r29e/r29h）没有 `pkg/zhiji/art/` 改动，也没有 `Visuals.cs`/`CharPatches.cs`/`Art.cs` 改动。
- 说明：3.3.86 批次修改了 `Creature.Name`/`LogName` 的补丁（召唤物名牌「血肉/眷属」）——属于玩家可见文本/UI 正确性，不是美术资源改动；名牌文本来自 `NCreatureStateDisplay` 的 `creature.Name`，不涉及贴图/布局。

### 33.2 自有基础牌卡图（3.3.86，新增 4 个文件，未覆盖/未删除任何既有文件）

| 文件 | 来源（均为项目既有自有素材） | 生成方式 | 用途 |
|---|---|---|---|
| `pkg/zhiji/art/zhiji_strike.png` | `drive.png`（自有） | `magick drive.png -modulate 95,110,100` | `ZhijiStrike`（Basic 打击，ID `ZHIJI_STRIKE`）基础卡图 |
| `pkg/zhiji/art/zhiji_strike_up.png` | `drive_up.png`（自有） | 同上 | `ZhijiStrike` 升级卡图 |
| `pkg/zhiji/art/zhiji_defend.png` | `brace.png`（自有） | `magick brace.png -modulate 105,95,100` | `ZhijiDefend`（Basic 防御，ID `ZHIJI_DEFEND`）基础卡图 |
| `pkg/zhiji/art/zhiji_defend_up.png` | `brace_up.png`（自有） | 同上 | `ZhijiDefend` 升级卡图 |

- 生成脚本：`tools/art/make-basic-art.sh`（仓库内，可复现；美术文件本身不入 git）。仅做轻微色相/饱和度调整以区分于 `Drive`/`蓄势`，不做大改美术。
- 这些文件是 `LargeCapsule.GetStrikeForCharacter/GetDefendForCharacter` 在吱咿卡池中找到基础牌后、新档初始牌组与巨大扭蛋发牌所用的卡图；`CharPatches.ArtCandidates` 先找 `zhiji_strike(_up)`/`zhiji_defend(_up)`，缺失时才回退 `zhiji_idle`/`drive`。
- 验证：V1 `ART files=303 cards=105 baseOwn=105 baseFallback=0 baseMissing=0 upOwn=105 upFallback=0 upMissing=0`（3.3.85 为 files=299、cards=103）；V2 新档 `ZHIJI_STRIKE`/`ZHIJI_DEFEND` 在初始牌组、被胶囊加入牌组后卡图可正常读取（回归 `desc_zstrike`/`desc_zdefend`/`deck_capsule`）。
- 备份：本轮未修改/覆盖既有美术文件，无需新增备份；基线备份仍在 `/home/firefly/zhiji-art-backup/20261224/art/`。

### 33.3 未验证/仍开放

- 新基础牌卡图在商店/奖励/牌库列表中的实际渲染截图（卡图文件已存在，V1/V2 均通过；本轮 V2 以 `deck`/`desc` 日志验证，尚未单独截图）。
- 用户提出的“卡牌特性改悬停浮窗”（每个关键词独立 tip、不再把定义写在卡面）尚未实施——属下一轮内容/UI 批次（计划 §2.1 顶部 ①）。
- PotionPool/能量色/卡框仍沿用 ironclad（身份泄露审计见 `审计.md` R34-07，未改美术）。

## 34. 第 30 轮（3.3.87）：卡牌特性改悬停浮窗（O-70）——无美术资源改动，原生 HoverTip 逐词浮窗实机

### 34.1 美术资源改动

- **无**：本轮没有新增、修改、覆盖或删除 `pkg/zhiji/art/` 下任何文件（`ART files=303` 与 3.3.86 相同）；因此没有新的美术备份。基线备份仍在 `/home/firefly/zhiji-art-backup/20261224/art/`。

### 34.2 UI/文本改动（代码/数据，不是贴图）

- `src/Cards.cs` `ZhijiCard.ExtraHoverTips`：从“整张卡一条 `机制说明`”改为按关键词逐条 `HoverTip`（标题=关键词；图标复用既有 128 图标：`icon_pulse`/`icon_hunger`/`icon_feast`/`icon_balance`/`icon_bleed`/`icon_stand`/`icon_unboundheart`/`icon_buff_diner_guest`/`icon_redheart`/`icon_buff_reap`/`icon_buff_leftover`/`icon_buff_vile_thing`/`icon_buff_dodge_chance`/`icon_buff_foretell`；空放/骰点无图）。
- 原生状态（易伤/虚弱/力量）改用游戏 `HoverTipFactory.FromPower<...>()`：带游戏原生能力图标/标题/描述，当前英文环境标题为 `Vulnerable`/`Weak`/`Strength`。这是游戏原生 HoverTip 数据，不是 mod 新增贴图。
- `src/ModEntry.cs` cards 表新增 16 个 `mechanic_*.title`（空放/搏动/饥饿/自助餐/攻防计数/流血/替身/失控/血肉/眷属/收割/残渣/卑贱之物/闪避/预判/骰点）；删除 `mechanic_note.title`；删除 cards 表 6 条无卡牌类的旧 Loc（red_god_heart / shadow_cloak / blood_thirst_power 的 title+description，均已在 relics/powers 表有正确版本）。
- 卡面 Loc 精简：`foretell`（预判定义移入词条）、`summon_guest`（血肉/眷属规则移入词条，但保留“持有红神之心时改为【眷属】”这条**关键词引用**，否则【眷属】词条在卡面不可达）、`childhood_end`（攻>守/攻<守/相等三分支移入「攻防计数」）、`pulse_aid`（“（拖到空白/自己）”移除）、`leftover_use`（残渣利用完整效果移入「残渣」）；`CardDescPostfix` 不再给 `DotStyle` 卡追加“流血：每回合开始失去 1 层…”的定义行。
- `Loc.MechanicTipsForCard` 同时扫描卡名+描述（如「失控·撕咬」→失控、「血肉撕裂」→血肉+自助餐、「饥饿共鸣」→饥饿+搏动）。
- 未改 `Visuals.cs`/`CharPatches.cs`/`Art.cs`，未改 HUD、卡框、手牌布局或字号。

### 34.3 实机悬停截图与验证（V3，隔离容器 v0.115.0，1920×1080，真实鼠标 xdotool）

- 环境：r31b（`newprofile r18e-profile`，Bygone Effigy 测试战）。`give:ESCAPE` 后手牌 6 张；游玩 3 张牌（`ZHIJI_BRACE`/`PULSE_AID`/`FEED_GUEST`，含召唤血肉）后剩 3 张，再 `mousemove 1140 960` 悬停最右【逃离】。
- 证据目录 `/home/firefly/zhiji-testenv/evidence/r31b-3.3.87-hover/`：
  - `r31b-hover-escape-5tips.png`：卡面放大显示 `逃离`；卡面正文精简为“造成4点伤害，获得4点搏动；骰点≥9时施加3层流血与1层易伤。空放：获得3点格挡与3点搏动。”；右侧**5 个独立浮窗**依次为 空放、搏动、流血、骰点、Vulnerable（前四个自有图标，Vulnerable 为游戏原生蓝字定义）。这是 O-70“每个关键词独立 tip、卡面只留规则数字”的直接 V3 证据。
  - `r31b-hover-pulseaid-2tips.png`：悬停【搏动】显示 空放 + 搏动 两条；卡面“空放：获得7点格挡与6点搏动。”已无“（拖到空白/自己）”。
  - `r31b-hand-escape-given.png` / `r31b-hand-nohover.png`：悬停前手牌与卡面基线（卡面下缘被原版手牌扇面自然裁切，悬停后完整显示）。
  - `zero70-command-excerpts.txt`、`zhiji_log.txt`、`game.log`、`current_run.save`。
- 最终构建 r31f（`4af39ada…`）补拍【唤醒血肉】：`evidence/r31f-3.3.87-summon/r31f-hover-summon-2tips.png`——悬停【唤醒血肉】时右侧显示 血肉、眷属 2 条独立浮窗，卡面为“召唤【血肉】：生命 12，已有则叠加；持有红神之心时改为【眷属】。”；`r31f-hand3.png` 为悬停前对照。该图验证“眷属关键词在卡面上可达”的最终修复（首版 3.3.87 曾把“眷属”一并删掉，导致该词条永远不触发）。
- 悬停截图观察：逐词浮窗替代旧单块「机制说明」后，卡面不再被大段定义占满；5 条浮窗在右侧纵向堆叠，文本可读、未互相覆盖；第 5 条（Vulnerable）位于最下仍完整可见。原生状态条目标题是英文（游戏语言），与中文自有词条混排；这是“优先原生 HoverTip”的预期结果，是否本土化见 §34.4。
- 说明：无头 llvmpipe 下鼠标进入/离开手牌后约 8~15 秒才完成悬停/排版（初次 2 秒截图未生效），属软件渲染慢；重复 `mousemove` 到同一卡片时旧浮窗可能停留。最终截图均在等待充足后取得。

### 34.4 未验证/仍开放

- V3 实拍了【逃离】(5 条：空放/搏动/流血/骰点/Vulnerable)、【搏动】(2 条：空放/搏动)、【唤醒血肉】(2 条：血肉/眷属，最终构建 r31f)；其余 10 个自定义关键词（饥饿/自助餐/攻防计数/替身/失控/收割/残渣/卑贱之物/闪避/预判）与全部 105 张卡的词条数量由 V1（`tips=128`）与 V2 `t:tips` 数据断言覆盖，未逐卡截图。
- 奖励选牌页、牌库查看、商店库存、事件奖励卡牌的悬停浮窗实拍未做（同一 `ExtraHoverTips` 路径，卡名+描述扫描相同）。
- 真实跑团长局里 5 条浮窗同时弹出的右侧/底部遮挡（尤其 4 敌意图栏）、字号/滚动观感待多场 V3。
- 英文原生标题（Vulnerable/Weak/Strength）与中文自有词条混排是否可接受，待用户/后续 V3 反馈；若要求全中文，可在 `Loc.MechanicTips` 增加对应的中文自有词条（代价：不再使用原生定义，需自行维护与游戏版本一致性）。
- 未改任何美术资源、HUD 或布局代码；O-64（21:9/窄屏）、O-69（Diner 商店原版 Power 兜底）、PotionPool/能量色/卡框/SFX 身份泄露仍开放。

## 35. 第 31 轮（3.3.88）：新卡「渗血」派生卡图/升级图/能力图标（新增 3 个本地文件，无覆盖）+ 奖励/牌库/商店悬停实拍

### 35.1 美术资源与来源/许可（本地，不入 git）

- **新增 3 个本地派生文件**（`pkg/zhiji/art/` 顶层文件 303 → 306；无覆盖、无修改、无删除既有文件）：

| 文件 | 尺寸 | 来源 | 处理 | 许可/归属 |
|---|---|---|---|---|
| `bleed_seep.png` | 512×512 | 既有本地 `bleed_instinct.png`（自有/已授权在 mod 内使用） | 水平翻转 `-flop` + 色相偏移到紫红（`-modulate 100,105,80`），与「血之本能」的红色爪痕区分，表现“渗出的血/淤血” | 派生自项目既有自有素材；无外部新增素材 |
| `bleed_seep_up.png` | 512×512 | 本轮 `bleed_seep.png` | 沿用 `make-up-art.sh` 升级公式：`-modulate 122,112,100 -fill e2b53a -tint 35% -colorize 8%`（保留黑底、金色提亮） | 同上 |
| `icon_buff_bleed_seep.png` | 128×128 | 既有本地 `icon_buff_bleed_instinct.png` | 同色相偏移（`-modulate 100,108,80`），保持能力栏图标与卡图一致；透明圆底沿用源图 | 同上 |

- 生成脚本：`tools/art/make-bleedseep-art.sh`（**提交到 git**，仅脚本；PNG 按长期政策不入库）；运行 `tools/art/make-bleedseep-art.sh` 可重建三个文件。
- 备份：本轮只**新增**文件，不涉及覆盖原文件，因此无需为修改前文件做新备份；既有基线备份 `/home/firefly/zhiji-art-backup/20261224/art/` 保持不变。
- V1 护栏：`ART files=306 cards=106 baseOwn=106 baseFallback=0 baseMissing=0 upOwn=106 upFallback=0 upMissing=0`；新卡基图/升级图均为自有文件（无回退）。`PowerArtMap` 加 `BleedSeepPower→bleed_seep`，能力栏优先取 `icon_buff_bleed_seep.png`。
- 未改 `Visuals.cs`/`CharPatches.cs`/`Art.cs` 或任何 HUD/卡框/布局代码。

### 35.2 实机界面/悬停截图（V3，隔离容器 v0.115.0，1920×1080，真实鼠标 xdotool）

证据目录：`/home/firefly/zhiji-testenv/evidence/r32b-3.3.88-seep/`（r32b，3.3.88 最终构建）与 `evidence/r32c-3.3.88-final/`：

| 截图 | 状态/操作 | 画面内容 | 结论 |
|---|---|---|---|
| `r32b-hand-bleedseep.png` | Bygone Effigy 战，手牌 5 张（含新卡） | 手牌右侧可见【渗血】1 费 Power：紫红爪痕卡图、Power 类型、卡面“每回合开始时，对随…”；同屏 HUD 四行/遗物栏正常 | 通过：新卡卡图、费用、类型、卡面可读；无缺图/占位 |
| `r32b-loot.png` | `win` + `endturn` 后 Loot 奖励页 | 38 Gold / 血肉高跷 / Add a card to your deck，背景战斗结束态 | 通过：奖励页正常 |
| `r32b-cardreward.png` | `press:add` → Choose a Card（血债/预兆/预判） | 三张候选卡牌缩略图与描述；右侧可见【预判】独立词条 | 通过：奖励选牌页卡牌渲染/悬停链路生效 |
| `r32b-cardreward-hover-left.png` | `mousemove 600 500` 悬停【血债】 | 【血债】卡面放大高亮，右侧显示单条【流血】词条（含图标、定义“回合开始受到等同层数的伤害，然后层数 -1；无层数上限”） | 通过：奖励选牌页逐词 HoverTip 实拍（补 O-70 遗漏场景） |
| `r32b-deck-view.png` / `r32b-deck-hover-pulseaid.png` | `key d` 打开牌库；`mousemove 950 780` 悬停【搏动】 | 牌库网格（旧档基础牌 Strike/Defend + 吱咿牌）；悬停后【搏动】卡面放大，右侧 `空放` + `搏动` 2 条独立 tip | 通过：牌库查看页悬停生效；同时暴露旧档铁甲基础牌仍在（已知旧档边界，未在本轮改） |
| `r32b-shop-overlay.png` | `shoptest` + `press:@merchantbutton` 普通商店 | 5 张吱咿 DOT 卡（血偿/撕扯/血雨/滋养/血潮）+ 2 张无色牌 + 3 遗物/3 药水/删牌 75；卡图/价格完整 | 通过：商店覆盖层渲染正常 |
| `r32b-shop-hover-nourish.png` | `mousemove 1450 360` 悬停【滋养】 | 【滋养】放大，右侧 `搏动` 1 条独立 tip | 通过：商店卡牌悬停生效 |
| `r32c-multienemy-seep.png` | r32c `t:enc:SLIMES_WEAK@1` 3 敌战，升级【渗血】已打出 | 3 个史莱姆、手牌、HUD、渗血能力图标（紫红）；日志 `bleed seep: +3 bleed -> Leaf Slime (S) now=4`、`bleed tick dmg=1/5/4` | 通过：多敌随机单体施加与逐敌 tick |

说明：无头 llvmpipe 下悬停进入/离开约需 8~15s，以上均在移动鼠标后等待 12s 再截图；`r32b-cardreward.png` 的【预判】词条与 `r32b-shop-hover-nourish.png` 的【搏动】词条在截图中位于放大卡面上方/右侧，未见文字互相覆盖。

### 35.3 未验证/仍开放

- 事件内卡牌选择器悬停（当前自建事件不展示卡牌选择器，无独立样本）；DOT 商店库存的视觉截图（仅 `shopinfo` 日志 + 普通商店覆盖层实拍）；长局多关键词卡 5+ 条 tips 同屏的遮挡/字号/滚动。
- 原生英文标题（Vulnerable/Weak/Strength）与中文自有词条混排的用户偏好；旧档铁甲基础牌在牌库/商店/奖励页的观感（`r32b-deck-view.png` 可见），需要旧档迁移方案。
- PotionPool/能量色/卡框/SFX 身份泄露：本轮已在审计 R36-05 评估并暂缓（成本高/不影响 O-69 商店正确性）；O-64（21:9/窄屏）仍未做。

## 36. 第 32 轮（3.3.89）：无美术/UI 资源改动；旧档迁移后的牌库卡面实拍

**范围**：旧档迁移批次。**未新增、覆盖或删除任何 `pkg/zhiji/art` 文件**（仍 306 个，不入 git）；未改 `Visuals.cs`/`CharPatches.cs`/`Art.cs` 或任何 UI 布局/字号/图标；未创建新备份（无需回滚美术）。UI 可见变化仅来自旧档牌组卡牌 ID 迁移后使用既有自有卡图。

### 36.1 旧档牌库观感（V3）

- 迁移前：`evidence/r32b-3.3.88-seep/r32b-deck-view.png`（3 张旧 `Strike` + 3 张旧 `Defend`，铁甲卡面/红色卡框，吱咿牌组中的身份泄露）。
- 迁移后：`evidence/r33a-3.3.89-migrate/r33a-deck-after-migration.png`（r33a，1920×1080，`key d` 打开牌库）：3 张「打击」（自有 `zhiji_strike.png` 卡图）＋3 张「防御」（自有 `zhiji_defend.png` 卡图）＋驱力/搏动/蓄势/喂食；旧基础牌在牌库/战斗/商店中的卡面统一为吱咿自有资源。
- 说明：截图在回归后拍摄，牌组已由 `capsule` 测试添加 2 张（14 张中当前屏 10 张），前 3 张打击与前 3 张防御已显示为自有卡面。无新增美术文件，306 个 art 文件/备份基线不变。

### 36.2 仍开放

- 旧档奖励页/商店/事件里 3.3.86 前获取的 22 张铁甲共享牌保持铁甲卡面（O-74 边界，未迁移）。
- 事件内卡牌选择器悬停、长局 5+ 条 tips 遮挡、DOT 商店视觉库存、21:9/窄屏（O-64）仍未做，见审计 O-71/O-64。

## 37. 第 33 轮（3.3.90）：自有药水图标 4 张 + 药水栏/悬停窗实拍 + 药水文案格式化修复

**范围**：药水池批次（O-72）。**新增 4 个本地美术文件**（`pkg/zhiji/art` 306→310），未覆盖/修改/删除任何既有美术；新增 `tools/art/make-potion-art.sh`（不 commit 美术产物）；UI 代码改动：`PotionImagePrefix`（药水图标重定向）、`Loc` 的 `potions` 表与 `MechanicTipsForPotion`、`LocTextPrefix`（仅 potions 表放行原生格式化）。**未改 `Visuals.cs`/`CharPatches.cs`/`Art.cs` 或 HUD 布局**；未创建新备份基线（新增文件不影响旧文件回滚；产物已复制一份到 `/home/firefly/zhiji-art-backup/20261224/art/` 作为归档）。

### 37.1 美术资源与来源/许可（本地，不入 git）

| 文件 | 尺寸 | 来源/生成 | 说明 |
|---|---|---|---|
| `potion_pulse_dew.png` | 128×128 PNG 透明 | `tools/art/make-potion-art.sh`（ImageMagick 圆角矩形/圆/椭圆基础图元程序化绘制） | 悸动滴露：细长粉红药瓶；粉色高光与左侧反光条 |
| `potion_bleed_flask.png` | 128×128 PNG 透明 | 同上 | 蚀血瓶：圆肚深红药瓶；红色高光球 + 椭圆反光 |
| `potion_vile_brew.png` | 128×128 PNG 透明 | 同上 | 卑贱血酿：三角绿药瓶；绿色高光与暗绿轮廓 |
| `potion_crimson_feast.png` | 128×128 PNG 透明 | 同上 | 猩红圣餐：金环红神圆瓶；金色瓶塞（红/金三竖条）、金环、两点白色高光 |
- 许可/版权：4 张均由本脚本用基础图元**从零绘制**，不取样/不复制原版或第三方素材，属项目自有美术（随 mod 分发）；脚本头注已写明。重复执行只覆盖这 4 个自身产物；旧文件无覆盖。
- 大小与显示：游戏 `NPotion` 节点 60×60、`expand_mode=1`/`stretch_mode=5`（等比缩放居中），128×128 源图在药水栏/提示框中显示为 60×60 或按容器缩放；`PotionImagePrefix` 在 `PotionModel.get_Image` 命中 `ZhijiPotion` 时返回 `Art.Get(IconName)`；缺图时记 `potion icon missing` 并回退原路径（本轮 4/4 命中）。`Outline`/`ImagePath`/`LargeImage` 未改（`Outline` 原路径无 `.tres` 时返回 null，无描边需求）。
- `evidence/r34f-3.3.90-potion/r34f-belt-3potions.png`：药水栏 3 个自有图标（悸动滴露红瓶 / 猩红圣餐金环红瓶 / 卑贱血酿绿瓶），60×60 显示清晰、无缺图/错位/溢出。

### 37.2 实机界面/悬停截图（V3，隔离容器 v0.115.0，1920×1080，真实鼠标 xdotool）

| 截图（`evidence/r34f-3.3.90-potion/`） | 操作 | 观察 | 结论 |
|---|---|---|---|
| `r34f-belt-3potions.png` | `t:potiongive` ×3 → 截图 | 药水栏 3 瓶（红/金红/绿）加入头顶药水槽；HUD 4 行与手牌正常 | 通过：图标与药水栏显示正常 |
| `r34f-tooltip-pulsedew.png` | 鼠标移到第 1 格点击 → 截图 | Drink/Discard 菜单 + 标题「悸动滴露」+ `获得 7 点【搏动】。` + 自定义「搏动」tip（含 4:1 饥饿/替身规则） | 通过：占位符已代入，与卡牌悬停风格一致 |
| `r34f-tooltip-crimsonfeast.png` | Esc → 点击第 2 格 | 「猩红圣餐」+ `获得 3 层【力量】；若你处于红神形态，再获得 8 点【自助餐】。` + 自助餐自定义 tip + 原生 Strength tip（英文） | 通过：双变量代入正确；中英混排沿用原版原生词条（与卡牌同口径） |
| `r34f-tooltip-vilebrew.png` | Esc → 点击第 3 格 | 「卑贱血酿」+ `获得 4 层【卑贱之物】。` + 卑贱之物自定义 tip；HUD 同时显示 `卑贱 8（额外回合 0/2）` | 通过：与 HUD 资源联动 |
| `r34f-tooltip-bleedflask.png` | 用掉卑贱血酿后发蚀血瓶 → 点击第 3 格 | 「蚀血瓶」+ `对一名敌人施加 6 层【流血】。` + 流血自定义 tip；按钮为 Throw/Discard（AnyEnemy） | 通过：目标型药水 UI 正确 |
| 对照：`evidence/r34b-3.3.90-potion/r34b-potion-popup.png` | 修复前同操作 | 显示 `获得 {Pulse} 点【搏动】。` 字面占位符 | 已由 R38-03 修复并复拍 |
- 说明：截图均为 1920×1080、默认 16:9 逻辑布局；未改 HUD 字号（药水 tooltip 宽度/换行由游戏原生窗口决定，`搏动` 定义 5 行内完整显示、无溢出/遮挡；`猩红圣餐` 2 个自定义/原生 tip 同屏正常）。
- 备注：药物 tooltip 中的「Strength」为英文原生标题（游戏当前英文语言），与 O-70 的 Weak/Vulnerable 处理一致；是否改为中文自定义词条仍待用户偏好评估（O-71）。

### 37.3 仍开放

- 真实奖励页/商店/事件抽到 4 瓶的实拍与选取率、PotionLab/图鉴界面（O-76）；真实长局 5+ 条 tips 遮挡、中文/原生英文混排偏好（O-71）；21:9/窄屏（O-64）；能量色/卡框/SFX 身份泄露（O-75）。

## 38. 第 34 轮（3.3.91）：无美术/UI 代码改动；GPU 环境自然整局界面样本

### 38.1 美术资源（本地，未改动）

- **未新增/覆盖/删除 `pkg/zhiji/art` 任何文件**（本轮前后均 310 个；无备份/无生成脚本改动）；`tools/art/` 无变化；无美术资源入 git。
- 本轮代码改动仅在 `src/ModEntry.cs` 的测试台命令（`t:autoslay` 参数适配、`t:preloadzhiji` 预载），不触碰 `Visuals.cs`、`CharPatches.cs`、`Art.cs`、卡面/立绘/图标/字体/布局代码。

### 38.2 实机截图（V3；GPU 无头环境 `/home/firefly/zhiji-testenv-gpu`，1920×1080）

- `evidence/r35gpu-natural/r35gpu-act2boss.png`：Act 2 BOSS 战（AutoSlay 自然局 run1，1920×1080；HUD 3 行、手牌、意图与敌方血条可见；此图只作流程/界面样本，不作美术对比）。
- `evidence/r35-final/r35reg-mainmenu.png`：V2 回归会话的主菜单（带存档布局：Continue / Abandon Run / Multiplayer / Settings / Compendium / Quit；用于确认点击 Continue 进入 Bygone 战）。
- 自然局运行时（AutoSlay）会实际经过并截图/日志经过：地图（NMapScreen）、战斗（NCombatRoom）、奖励（NRewardsScreen）、卡牌奖励选择（NCardRewardSelectionScreen）、商店（NShopRoom）、事件（NEventRoom）、休息（NRestSiteRoom）与三幕 BOSS；`card art missing` 三局均为 0（`evidence/r35gpu-natural/game.log` 等）。AutoSlay 的日志也显示自定义事件选项标题（Hatch「推开合同」、VileMarket「用血换王冠」、AfterimageFork「追进左边的岔路」、HarvestFestival「上交收成」）——事件页标题/选项文本由 mod Loc 生效。
- 本轮没有新的真实鼠标悬停截图，也没有改动悬停窗 UI（沿用 3.3.87-3.3.90 的 O-70/药水 tooltip 状态）；AutoSlay 不做真实鼠标悬停。

### 38.3 仍开放

- 真实鼠标纯手动出牌/拖拽、事件内卡牌选择器、真实长局 5+ 条 tips 同屏遮挡/字号、中文/原生英文混排偏好（O-71/O-60/O-77）；
- 21:9/窄屏（O-64，GPU 环境固定 1920×1080，不提供 4K/21:9）；能量色/卡框/SFX（O-75，本轮仍未做）。
- GPU 环境 README 的串行/低干扰/回退约定继续适用；本轮所有 GPU 会话已 stop，无残留容器。


## 39. 第 35 轮（3.3.92）：选人页背景/「变身演出」开关恢复 + Hatch 拒绝文案（无美术文件改动）

### 39.1 美术资源（本地，未改动）

- **未新增/覆盖/删除 `pkg/zhiji/art` 任何文件**（本轮前后均 310 个；无备份、无生成脚本改动）；无美术入 git。
- 选人页背景复用既有 `pkg/zhiji/art/zhiji_bg.png`（1920×1080）；本轮 UI 变化仅来自钩子/生命周期修复与文案，不涉及 `Visuals.cs`、`Art.cs`、卡面/图标/字体/布局代码（只改 `CharPatches.cs` 选人页逻辑）。
- Hatch 选项新文案是 `events` Loc 文本（`HATCH.options.REFUSE.description`），无贴图改动。

### 39.2 修复前（3.3.91 构建，`evidence/r36pre-3.3.91-charselect/`，1920×1080，GPU）

| 文件 | 内容 |
|---|---|
| `pre-charselect.png` | 进入选人页（默认铁甲） |
| `pre-zhiji-selected.png` / `pre-zhiji-selected2.png` | 点击吱咿后出现「Ascensions Unlocked!」弹窗（新档）；关闭弹窗后「吱咿 132/132」已选中，但背景仍是铁甲 `char_select_bg`（红底持剑图），画面无「变身演出」开关 |
| `before-log-excerpt.txt` | `zhiji_log.txt` 第 10 行 `patch fail ... NCharacterSelectScreen.SelectCharacter Parameter "characterModel" not found`；没有 `SCREEN select`/`select bg`/`anim toggle` 日志 |

### 39.3 修复后（3.3.92，`evidence/r36a-3.3.92-charselect/`，1920×1080，GPU，真实鼠标 `input.sh`）

| 文件 | 操作 | 结果 |
|---|---|---|
| `after-zhiji-selected.png` | 选人页点击吱咿按钮（1317,951） | 背景换为 `zhiji_bg`（吱咿与红神立绘），左侧出现**唯一**「变身演出：开」按钮（60,640，240×52）；日志 `SCREEN select ZHIJI`、`anim toggle created (root layer)`、`select bg created/applied` |
| `after-toggle-click.png` + `zhiji_prefs.json` | 真实鼠标点击开关（180,666） | 日志 `anim toggle clicked animOn=False`；`zhiji_prefs.json` = `{"animOn":false,"animSpeed":1}` |
| `after-ironclad-selected.png` | 点击铁甲按钮（600,951） | 恢复铁甲背景；日志 `SCREEN select IRONCLAD`、`anim toggle hidden`；画面无开关 |
| `after-zhiji-again-prefoff.png` | 再次点击吱咿 | 背景再次 `select bg applied`；开关文案为「变身演出：关」（prefs 记住上次选择） |
| `after-escape2.png` | 按 ESC 离开选人页 | 日志 `anim toggle hidden`；到达存档选择页（「Choose a save profile to play!」），无残留开关 |
| `after-charselect-default.png` / `after-mainmenu.png` / `after-escape-mainmenu.png` | 进入选人页前/主菜单对照 | 默认 Ironclad 选中，无吱咿背景/开关 |

- 修复前/后对照结论：背景覆盖、单开关、真实鼠标切换 prefs、切到原版角色隐藏、ESC 离开选人页隐藏均通过；旧 3.3.29 在背景容器内创建的重复开关已删除（3.3.30 起 Root 层统一开关）。
- **最终构建复验（r36b，`evidence/r36b-3.3.92-charselect-final/`）**：`final-zhiji-selected.png`（`zhiji_bg` + 唯一「变身演出：关」开关，prefs 沿用 r36a 的 false，随后真实点击切到 true）、`final-after-escape.png`（ESC 后主菜单，无开关残留）；日志 `SCREEN select ZHIJI`/`anim toggle created`/`select bg created`/`select bg applied`/`anim toggle clicked animOn=True`/`SCREEN select IRONCLAD`/`anim toggle hidden`，启动 `patched all hooks ok=108 fail=0`。
- 说明：`after-escape-mainmenu.png` 截于 ESC 动画期间（画面仍是选人页），真正离开后的画面见 `after-escape2.png`；日志 `anim toggle hidden` 发生在 ESC 后约 3s（由 `OnSubmenuClosed` 钩子触发）。

### 39.4 仍开放

- 选人页开关为 Root 层绝对坐标 `(60,640)`；16:10/窄屏（O-64）与 `zh_CN` 界面未复测（红队 P1 #6）。
- 角色选择/转场 SFX 仍为 ironclad、卡框材质仍 `card_frame_red`、能量色仍 `ironclad`（O-75）；Hatch 新文案未另拍事件页截图（沿用既有事件页 UI 路径）。


## 40. 第 36 轮（3.3.93）：用户「角色动态优化」——变身演出三态设置（Mod Settings 原生 UI）+ 2x 真两倍速 + 回落仅首次全屏 + 选人页开关三态同步（无美术文件改动）

**范围**：用户 2026-12-26 反馈「变身动画看多了疲劳」，要求 mod 设置里提供「变身演出：开 / 2x / 关」、关闭完全跳过、立即生效、持久化，同时保留/同步选人页开关，无 JmcModLib 时回退。本轮新增 `src/SettingsBridge.cs`（纯反射接入 JmcModLib 设置 UI），改 `src/State.cs`（三态偏好）、`src/Visuals.cs`（2x 帧推进、播放中关闭立即停、回落每局仅首次全屏）、`src/CharPatches.cs`（选人页三态开关）、`src/ModEntry.cs`（启动注册、`t:anim` 三态/状态）。**未改任何美术文件**：`pkg/zhiji/art` 仍 310 个，无新增/覆盖/删除/重命名/备份；无新纹理、无新音效。默认仍为「开」，界面默认状态与 3.3.92 一致。

### 40.1 美术/动态资源与改动清单

| 项目 | 改动 | 验证/证据 |
|---|---|---|
| 美术文件（art 310） | **无改动** | `AUDIT ART files=310 cards=106 baseOwn=106 upOwn=106`；`git status` 无 art 变更（art 本来就不入库） |
| 变身全屏序列（`transform` 217 帧 / 30fps ≈ 7.2s；`transform_back` 同） | 复用既有序列；**2x 时帧号按 2 倍推进**、tick 间隔 1/60；`关` 时完全不创建 CanvasLayer/计时器/预取线程 | 1x `ms=7229`（frames=216, prefetchHits=215/216, stalls=0, maxFrameMs=4）；2x `ms=3627`（frames=109, prefetchHits=107/109, stalls=0, maxFrameMs=5）；mode 0 → `transform anim disabled, skip ...`，无 `transform anim start` |
| 回落演出 | 每局第一次全屏；第二次起 `transform_back in place (#N)`（不创建全屏层），与变身同规则 | r37b：第一次 `folder=transform_back` `ms=7210`；第二次 `transform_back in place (#2)` |
| 播放中关闭 | `OnAnimTick` 检测到 `AnimOn=false` → 立即 `StopTransform()`（下一拍，≤1/60~1/30s） | r37b：`transform anim disabled mid-play, stop folder=transform` |
| HUD 状态行 | 复用既有「变身演出 关 / 2x」提示（关/2x 时显示，开时不显示）；本轮截图确认关闭时显示 | `r37b-12-redgod-off.png`：HUD 第二行末尾「变身演出 关」 |
| 选人页开关（Root 层，60,640，240×52） | 文案扩为三态「变身演出：开 / 2x / 关」；点击循环 开→2x→关→开；tooltip「左键切换：开 → 2x → 关；也可在 设置 → 模组设置 中修改（立即生效）」；设置桥变更时 `RefreshAnimToggle` 同步文案 | `r37a`：`18-zhiji-selected-off.png`（「关」）、`19-toggle-on.png`（「开」）、`20-toggle-2x.png`（「2x」）、`21-toggle-off.png`（「关」）；`r37c-04-toggle-2x.png`（无加载器，2x） |
| JmcModLib Mod Settings 入口（新增，非美术资源） | 纯反射注册 `变身演出` 下拉（开/2x/关）；`Mod Settings` 页出现 `吱咿 Zhiji v3.3.93` 分区（作者 dsh、描述沿用 manifest），显示「变身演出 [开 ▾]」 | `06-mod-settings.png`、`07-dropdown-open.png`、`15-picked.png`（显示「关」）；Jmc 配置 `mods/config/zhiji.json` = `{"Groups":{"吱咿 Zhiji":{"zhiji_anim_mode":"关"}}}` |
| 无 JmcModLib 回退 | 无新增 UI；沿用选人页开关 + `t:anim`；启动只输出 `settings bridge: JmcModLib not loaded (fallback: ...)` | `r37c`：`--no-loader` 下选吱咿仍有开关，三态点击 + prefs 落盘；`t:anim:status` → `bridge=none registered=False attempts=3` |

### 40.2 动态（动画/特效）盘点（供下一轮「减少动态效果」专题，O-81）

| 动态 | 位置 | 当前时长/节奏 | 可跳过/设置 | 备注 |
|---|---|---|---|---|
| 变身全屏 | `Visuals.PlayTransform` | 217 帧 @30fps ≈ 7.2s；每局第一次；2x ≈ 3.6s；`关` 完全跳过 | 开/2x/关 + 空格/Esc/左键跳过 | **本轮已治理**；预取线程、低帧率跳帧 |
| 回落全屏 | `PlayTransform("transform_back")` | 同上；**本轮起每局仅第一次**，其后就地 | 同上 | 减少红神循环重复 |
| 攻击 | `Visuals.Attack` + `Lunge` | overlay one-shot 0.55s；Lunge 0.12s 前冲 + 0.18s 回位（0.30s tween） | 无设置 | 下次可入「精简/关闭」 |
| 防御 | `Visuals.Defend` | overlay one-shot 0.5s | 无设置 | 同上 |
| 闪避/受击 | `Dodge` 0.45s / `Hit` 0.45s（kid 无 hit 时 fallback 0.4s） | 无设置 | 同上 |
| 待机 | `Spawn`/`SetForm` 的 `kid_idle`/`red_idle`/`gold_idle`（10fps；gold 20fps） | 常驻循环 | 无设置 | 关闭动态时可停或降帧 |
| 白色瞬闪 | `Visuals.Flash` / `Flash(parent)` | 0.45s 淡出 | 无设置 | 变身/受击反馈 |
| 收割分镜 | `HarvestStart/HarvestHit/HarvestEnd` | 多段定时 + 闪白/斩击带（`SlashBand` 6 步） | 无设置 | 长局多次触发，疲劳候选 |
| 骰子 | `ShowDice` | 0.075s×20 帧 + 0.35s 上浮淡出（约 1.5s+） | 无设置 | 每次打出骰点牌触发；可缩短 |
| 飘字 | `Popup` | 1.6s | 无设置 | 低风险 |
| 屏幕缩放 | `PlayScreenZoom*` | 60Hz tween，时长由调用方给 | 调试/特效 | 关注与眩晕/晕动 |

- **本轮结论**：变身演出是重复疲劳的主要来源（每次红神循环：变身 + 回落；旧实现两次都全屏 7.2s），已用三态设置 + 2x 修复 + 回落就地解决；其余动态时长短（≤0.55s）且未接到统一开关，列为 O-81 的下一批。

### 40.3 截图与证据（GPU 无头 1920×1080，真实鼠标）

| 文件（`evidence/r37a-3.3.93-settings/`） | 操作/结果 |
|---|---|
| `05-settings.png`、`06-mod-settings.png` | 主菜单 Settings → Mod Settings 标签；出现 `JmcModLib v1.10.0` 与 `吱咿 Zhiji v3.3.93`，后者可见「变身演出 开」下拉 |
| `07-dropdown-open.png` | 打开下拉，可见「开」行（弹窗可视高度约 1.5 行；O-82） |
| `15-picked.png` | 聚焦并点击「关」→ 下拉开合后字段显示「关」；日志 `anim mode=0 (关) source=jmc`、Jmc 配置与 prefs 同步落盘 |
| `17-charselect.png`、`18-zhiji-selected-off.png`、`19-toggle-on.png`、`20-toggle-2x.png`、`21-toggle-off.png` | 选人页背景 `zhiji_bg` + 三态开关；真实鼠标点击循环 关→开→2x→关，每次 `settings push jmc ... ok=True` |
| `r37b-12-redgod-off.png` | 关闭模式下真实变身：红神·战立绘、红神手牌（贪食×4/血肉撕裂）、HUD「变身演出 关」、End Turn 1 可用 |
| `r37c-04-toggle-2x.png` | 无 JmcModLib（`--no-loader`）选人页「变身演出：2x」 |
| `r37b-05-dropdown-full.png`、`r37b-06..09-*.png` | O-82 现象记录：折叠 JmcModLib 分区后弹窗仍约 1.5 行；`↓` 焦点在 r37b 未稳定滚动（r37a 可行） |

### 40.4 仍开放

- O-81：攻击/受击/闪避/待机/收割/骰子的「减少动态效果」统一开关与时长精简（默认保持现状）。
- O-82：JmcModLib 1.10.0 下拉弹窗可视行数/焦点导航；若升级 JmcModLib 再复测；必要时评估自有入口。
- 中/英文界面：本次设置界面在 `eng` UI 下中文显示正常；`zh_CN` 下 Mod Settings 页与选人页开关未复测（红队 P1 #6）。
- 16:10/窄屏：选人页开关坐标 `(60,640)` 与 Jmc 设置页布局未复测（O-64）。
- 音效：本轮无音效变化；`CharacterSelectSfx`/`CharacterTransitionSfx` 仍 ironclad（O-75）。


## 41. 第 37 轮（3.3.94）：用户「角色动态优化」专题续——战斗动态三态「完整 / 精简 / 关闭」（Mod Settings 第二行 + 选人页第二开关 + HUD 提示；无美术文件改动）

**范围**：承 3.3.93 变身演出三态，把攻击/防御/闪避/受击/待机/收割分镜/骰子/浮字统一接入「角色动态：完整 / 精简 / 关闭」三态（默认完整保持现状）。改 `src/State.cs`、`src/SettingsBridge.cs`、`src/CharPatches.cs`、`src/Visuals.cs`、`src/ModEntry.cs`。**未改任何美术文件**：`pkg/zhiji/art` 仍 310 个，无新增/覆盖/删除/重命名/备份；无新纹理、无新音效。精简/关闭只改播放方式（缩短/跳过/暂停/静止），复用既有帧，不替换图片。

### 41.1 改动清单

| 项目 | 改动 | 验证/证据 |
|---|---|---|
| 美术文件（art 310） | **无改动** | `AUDIT ART files=310 ... baseOwn=106 upOwn=106 baseMissing=0 upMissing=0`；`git status` 无 art 变更（art 本来就不入库） |
| 选人页「角色动态」开关（新增，Root 层 `60,704`，240×52） | 文案「角色动态：完整 / 精简 / 关闭」，左键循环 完整→精简→关闭→完整；tooltip「左键切换：完整 → 精简 → 关闭；也可在 设置 → 模组设置 中修改（立即生效）」；与 Jmc 设置、`t:motion` 双向同步（`RefreshAnimToggle` 同时刷新两个按钮）；位于原「变身演出」按钮（60,640）正下方，1920×1080 下不遮挡立绘/按钮 | `r38a`：`19-zhiji-selected.png`（两按钮：变身演出：开 / 角色动态：关闭）、`20-motion-full.png`、`21-motion-reduced.png`、`22-motion-off.png`；`r38c`：`01-charselect-two-toggles.png`、`02-motion-reduced.png`、`03-motion-off.png`（无加载器） |
| HUD 第二行提示（非完整时） | 完整不显示（HUD 与 3.3.93 完全相同）；精简追加「角色动态 精简」、关闭追加「角色动态 关闭」；在第二行末尾（闪避之后），签名缓存含 `motionCode` | `r38b`：`01-hud-reduced.png`（「… 闪避 15%    角色动态 精简」）、`03-hud-off.png`（「… 角色动态 关闭」）、`10-restart-hud-reduced.png`（重启后） |
| JmcModLib Mod Settings 第二行（非美术资源） | 同组「吱咿 Zhiji」注册 `角色动态` 下拉（完整/精简/关闭，键 `吱咿 Zhiji.zhiji_motion_mode`）；Mod Settings 页显示 `吱咿 Zhiji v3.3.94` 与两行下拉 | `r38a`：`03-mod-settings.png`（变身演出 [开] + 角色动态 [完整]）、`07-motion-dropdown-open-scrolled.png`、`14-picked-off.png`（选中关闭后字段显示「关闭」）；Jmc 配置两键落盘 |
| 动态表现（复用既有帧） | 精简：动作 0.20s、跳过 Lunge/闪白/震屏/缩放、待机暂停、收割只留短斩击、骰子短滚动、浮字静止；关闭：不播动作/待机暂停/跳过收割分镜/骰子直接显示最终点数/浮字静止 | `r38b` 日志：`anim attack motion=reduced secs=0.20 lunge=False` / `anim attack skipped motion=off`、`harvest cine reduced ...` / `harvest cine skipped motion=off`、`dice ui mode=reduced value=4` / `dice ui mode=off static value=11`；待机差分见下 |
| 待机静态帧 | 精简/关闭：`ApplyIdleMotion` 对 `_overlay`、`_sprite`、场景立绘 `Pause()` 在当前帧；完整 `Play("default")` 恢复；不新增/替换任何图片 | `r38b` 150×220 tight crop、1.6s 间隔：完整 1451.43 px 变化、精简 19.61 px、关闭 43.50 px（`04..09-idle-*.png`/`.tight.png`） |
| 无 JmcModLib 回退 | 选人页第二开关 + `t:motion`；无美术变化；启动日志 `fallback: char-select toggle + t:anim/t:motion` | `r38c`（`--no-loader`）：`bridge=none registered=False motionKey=-`；选人页两按钮、点两次 → 精简/关闭、prefs 落盘 |
| 音效 | 无改动（本轮不涉及音效资源） | — |

### 41.2 JmcModLib 下拉弹窗观察（O-82 更新，非本 mod 逻辑）

- 3.3.94 新增的第二行「角色动态」位于页面靠下时，弹窗同样只露约 1 行（`r38a-04-motion-dropdown-open.png`）；先把设置页用滚轮上滚（`r38a-06-scrolled.png`）可把该行移到中上部。
- 在 r38a 中：弹窗内滚轮、`↓`、`Enter` 均未改变显示（`07/08/09/10` 截图哈希相同）；**拖动弹窗右侧滚动条**可滚到末项（`r38a-12-scrollbar-drag.png` → 重开后 `13-dropdown-open2.png` 显示「关闭」→ `14-picked-off.png` 选中成功，prefs 与 Jmc 配置写入「关闭」）。
- 结论：这是 JmcModLib 1.10.0 的弹窗布局/焦点问题，不改第三方代码；选人页「角色动态」按钮始终是可靠入口，设置页也可通过折叠其它分区/滚动页面/拖弹窗滚动条完成选择。后续若升级 JmcModLib 再复测。

### 41.3 截图与证据（GPU 无头 1920×1080，真实鼠标；`evidence/` 在 `/home/firefly/zhiji-testenv-gpu/evidence/`）

| 目录/文件 | 内容 |
|---|---|
| `r38a-3.3.94-motion-ui/` | `03-mod-settings.png`（两行下拉）、`04-motion-dropdown-open.png`、`06-scrolled.png`、`07..13-*.png`（弹窗滚动/拖滚动条）、`14-picked-off.png`（选中关闭）、`19-zhiji-selected.png`（双开关）、`20/21/22-motion-*.png`（完整/精简/关闭）、`game.log`/`zhiji_log.txt`/`zhiji_prefs.json`/`jmc-zhiji-config.json` |
| `r38b-3.3.94-combat/` | `01-hud-reduced.png`、`03-hud-off.png`、`10-restart-hud-reduced.png`（HUD 提示）；`04..09-idle-*.png`（待机差分）；`perf-full.txt`/`perf-off.txt`/`mem-full.txt`/`mem-off.txt`、`fps-full.raw.txt`/`fps-off2.raw.txt`；`game.log`/`game-restart.log`/`zhiji_prefs*.json`/`jmc-zhiji-config*.json` |
| `r38c-3.3.94-noloader/` | `01-charselect-two-toggles.png`（无加载器双开关）、`02-motion-reduced.png`、`03-motion-off.png`、日志与 prefs |

### 41.4 仍开放

- `zh_CN` 与 16:10/窄屏：Mod Settings 两行下拉、选人页第二个开关（`60,704`）坐标未复测（O-64 / 红队 P1 #6）。
- O-82：JmcModLib 1.10.0 弹窗约 1 行可视；`↓`/滚轮在本轮 r38a 未生效，拖弹窗滚动条可行；升级 JmcModLib 再复测。
- 真实长局玩家对「精简/关闭」的偏好与疲劳感（无外部反馈样本）；`Popup` 静止仅代码 + V1，无 `t:fx:popup` 截图对照。
- 音效：仍为原版/ironclad 资源（O-75）；本轮无音效改动。

## 42. 第 38 轮（3.3.95）：红队 P1 #5/#7/#8/#9——无美术资源改动；机制词条/红神卡面文案实拍与悬停 UI 死代码清理

**范围**：红队 P1 #5（基础牌只计攻防）、#7（流血/自助餐/卑贱/红神公式文案）、#8（无超时 UI 等待 + 死代码清扫）、#9（卡池硬校验）。改 `src/Cards.cs`、`src/Character.cs`、`src/ModEntry.cs`、`src/Visuals.cs`、`src/State.cs`、`tools/audit/*`、`tools/v2.sh`。**未新增/修改/删除任何美术文件、音效或 UI 布局**：`pkg/zhiji/art` 仍 310 个（无备份）；`AUDIT ART files=310 baseOwn=106 upOwn=106 baseMissing=0 upMissing=0`；`RELICART mapped=31 missing=0`；`POTION iconsMissing=0`。

### 42.1 玩家可见 UI/文案改动

| 项目 | 改动 | 验证/证据 |
|---|---|---|
| 「空放」词条文本 | 补“吱咿专属牌空放时获得 3+费用×2 格挡与 1 搏动；基础牌【打击】【防御】只计攻防，不获得此奖励” | V2 `tips_escape`/`tips_bleed*`/`tips_pulseaid_base`；V3 `03-hover-escape-bleed.png`（悬停【逃离】） |
| 「攻防计数」词条文本 | 补“（含基础牌【打击】【防御】）” | V2 `tips_count_base`（CHILDHOOD_END 5 条 tip 输出）；V1 `LOC notes=100 tips=134` |
| 「自助餐」词条文本 | 改为总倍率公式：`自助餐加成 = 消耗点数 ×（1 + 血色舞台 1 + 迫切饥饿/4）`；无舞台单次至多 8 点、不足透支 3 点的说明保留 | V2 `tips_fleshrend`；V3 `02-hover-feed-buffet.png`（悬停【喂食】） |
| 「流血」词条文本 | 补施加时加成链（红神×1.5、黄金寿衣再×1.5、越割越深每层再+50%、血肉砧板+2、血之本能+层、血契之钉每场首次+2、血之容器+层、血之漏斗每回合首次+1）与“红神伤害牌对流血目标每 15 层再 +25%（【收获】守/均形态除外）”；tick 规则/无上限保留 | V2 `tips_bleed`/`tips_bleed_esc`；V3 `03-hover-escape-bleed.png`（悬停【逃离】5 条 tip 中流血完整可见） |
| 「卑贱之物」词条文本 | 补【卑贱清算】公式：“消耗全部层数，每层造成 3 点伤害（升级 4；至少 1）” | V2 `tips_vile`；V3 `05-hover-vile-reckoning.png`（悬停【卑贱清算】） |
| 红神 6 张卡面文本 | 贪食/存在的缺失/血肉撕裂/均衡之刃/血矛/收获补总公式（自助餐加成见【自助餐】；目标每 15 层流血再 +25%；收获守/均除外）；血矛补骰点倍率；收获均形态“自助餐/2”→“自助餐加成/2” | V2 `desc_gluttony`/`desc_missing`/`desc_rend`/`desc_balance`/`desc_lancepop`/`desc_harvest`；V1 `descallall bad=0`、占位符 0 缺失 |
| 基础牌（卡面不变） | 打击/防御卡面仍为“造成 {Damage} 点伤害。”“获得 {Block} 点格挡。”；行为改动只在计数（`CountUse(play,false)`） | V2 `base_play_strike`/`base_play_defend`/`base_count_state`；V1 `desc_zstrike`/`desc_zdefend` 仍 PASS |
| 布局/位置/按钮 | **无改动**（无新按钮、无坐标变化；HUD 4 行逻辑/Mod Settings 两行/选人页双开关沿用 3.3.94） | V2 回归中 `motion*`/`settings`/`hudtest` 等旧用例全部 PASS；V3 截图 HUD 仍为 2 行（均为非红神形态下原有布局） |

### 42.2 真实鼠标悬停实拍（r39v，GPU 无头 1920×1080，`--fps 30`，`evidence/r39v-3.3.95-hover/`）

- 环境与流程：`r35reg-profile` 副本 → `start.sh --session r39v --mod pkg/zhiji --save-dir saves/r39v-profile --fps 30` → `press:continue` 进 Bygone 战斗 → `give:ESCAPE`（`debug give ESCAPE ok=True`）→ `input.sh mousemove 340 960` 悬停【逃离】→ `shot`。随后 `give:VILE_RECKONING`、`input.sh mousemove 1540 945` 悬停【卑贱清算】；另一次鼠标移到 770,930 悬停【喂食】。
- **`03-hover-escape-bleed.png`**：悬停【逃离】显示 5 条独立 tip（空放、搏动、流血、骰点、Vulnerable），全部可读、无裁切/重叠；空放新例外（“基础牌【打击】【防御】只计攻防，不获得此奖励”）与流血完整施加链/红神 +25% 同屏可见；卡面仍为 4 行精简文案。
- **`02-hover-feed-buffet.png`**：悬停【喂食】显示【饥饿】【自助餐】【血肉】3 条 tip；自助餐新公式（“自助餐加成 = 消耗点数 ×（1 + 血色舞台 1 + 迫切饥饿/4）”）完整显示。
- **`05-hover-vile-reckoning.png`**：悬停【卑贱清算】显示【卑贱之物】新公式（“【卑贱清算】消耗全部层数，每层造成 3 点伤害（升级 4；至少 1）”）与卡面“消耗全部【卑贱之物】，每层造成3点伤害。”一致。
- 说明：悬停前的手牌布局（`01-hand-escape.png` 4 张、`04-hand-vile.png` 8 张）由 `give:` 调试命令增加手牌造成，仅用于取文案证据，不作卡牌/节点稳定性依据（O-60/O-77 仍待纯鼠标短局）。

### 42.3 UI 死代码清理（无可见行为变化）

- 删除 `Visuals.Choose`/`ChooseMany`/`HideChoice`/`ChoiceResult`/`_choiceLayer`/`_choiceResult` 与 `ZhijiCard.PickEnemy`：自绘二选一/多选按钮层的 `while(_choiceResult<0)` 无取消/无超时，且唯一调用方 `PickEnemy` 也无调用方（红队 P1 #8）；`SyncStatPanel` 的死亡隐藏与 `HideAllSelfDrawn` 同步去掉 `_choiceLayer` 引用。
- 扩展 `tools/audit/deadcode.py` 第三段（public/protected 非 override 方法）后删除的旧 UI/角色系统死代码：`Visuals.PlayScreenZoom`/`ShowRelicButton`/`SetOverlayBehindUi`/`IsOverlayVisible`/`IsRed`/`HasSprite`/`IsCombatVisuals`/`InCombat`/`HideSpine`/`Spawn`/`Despawn`/`OneShot`/`SetForm`/`ApplyZoom`、`_sprite`/`Hidden`/`_relicBtnLayer` 字段、`CombatUiExitPostfix` 中的 `Despawn()` 调用、`LogCopy` 类、`ZhijiStore.Reset`。这些方法/字段在 3.3.93 的 `_overlay`/`_sceneSprites`/`_statLayer` 体系之后已无调用方；`_sprite` 从未被赋新值，删除不影响当前战斗立绘（`_overlay`）、场景立绘（`_sceneSprites`）或选人页/设置逻辑。
- 结果：`DEADCODE publicHooks=148 dead=0 / privateMethods=168 dead=0 / publicMethods=225 dead=0`；`HOOKS regs=106 resolved=106 hooks=106 failed=0 skipped=0`；V2 135/135 PASS（含 `motion*`/`fx_*`/`hudtest`/`settings`），V3 悬停正常。

### 42.4 仍开放

- 红队 #3 纯鼠标短局（真实鼠标拖 2 张牌→结束回合→拿奖励→保存退出→继续；O-60/O-77）与 #6 `zhs` + 多分辨率视觉回归（HUD 4 行、5+ tips 同屏、事件/奖励/商店/牌库/PotionLab、Mod Settings 两行、选人页双开关 `60,640/60,704`）。
- O-82 JmcModLib 下拉弹窗约 1 行（非本 mod）；O-64 16:10/窄屏；O-71 5+ tips 遮挡/中英混排（本轮【逃离】5 tips 在 1920×1080 无遮挡，但 `zhs` 中文/更高缩放未测；语言代码是 `zhs`，`zh_CN` 会回退英文）。
- 角色动态长局偏好/疲劳、`Popup` 静止截图、精简/关闭下真实鼠标出牌/受击。

## 43. 并行美术资源审查与候选接入计划（2026-12-26，只读审查，基线 3.3.97；**尚未应用**）

> 来源：`docs/优化/并行提案-20261226-art.md`（`4ba6950`，art-quality-review 并行任务）与外部候选目录
> `/home/firefly/zhiji-art-review/candidates/README.md`、`report/hashes.tsv`、`preview/`。候选均从本地自有素材派生，
> 未引入外部素材；**本轮未改动任何 `pkg/zhiji/art/` 文件**（art 仍 310 个，无新增/覆盖/备份），候选仅登记待接入。

> **⚠ 2026-12-26 14:45 用户指令：变身动画参考《三国杀》曹髦开大动画，请勿改动本体。**
> **P1-1 变身帧候选与 P1-4 跳过提示叠加均作废/暂停；不得修改 `transform/`、`transform_back/` 帧内容、裁切、黑边、时长、
> 速度或换源；仅保留现有开/关/2 倍速与跳过功能。** 已核验 art/transform* 未被修改（mtime 2026-10-27）。
> **用户 14:50 补充：其他美术可以改**；P1-2/P2-1/P2-2 等非变身动画候选恢复接入，仍需备份与截图验证。

### 43.1 文档更正：noBig 旧说明已过时

- 本文 §… 中“8 件 noBig 遗物（O-34）/`RELICART noBig=8`”是 3.3.72 前后的历史状态；3.3.74 已补齐 8 张 `_big`，**当前
  V1 `RELICART mapped=31 missing=0 noBig=0`**（17 个遗物 key 全部有 `_big`，含能力共 20 张 `_big`；
  `RelicBigIcon` 见 `CharPatches.cs:449`）。历史上“noBig=8”的条目仅作过程记录，不再代表现状；O-34 已关闭。
- 药水 `LargeImage` 经全量反编译确认**无调用方**（只有定义），`get_LargeImage` 前缀是死 hook，**不要添加**（避免 O-79 同类死钩子）。

### 43.2 候选清单（未应用；按建议优先级）

| 项 | 候选位置 | 计划动作（应用时） | 风险/注意 | 验证（需 GPU 或软件环境） |
|---|---|---|---|---|
| ~~**P1-1 变身帧 16:9 黑带**~~ **禁止接入（用户指令）** | ~~`candidates/transform/`、`candidates/transform_back/`~~ 作废 | **不要备份/覆盖 `pkg/zhiji/art/transform*`；不改动画本体** | 用户：动画参考《三国杀》曹髦开大动画，禁止瞎改；已核验当前 art/transform* 未变（mtime 2026-10-27） | 仅验证既有开/关/2x 与跳过功能未被破坏；不验证裁切候选 |
| **P1-2 初始「防御/蓄势」同图占位** | `candidates/brace.png`、`zhiji_defend.png`、`zhiji_defend_up.png` | 备份后复制 3 文件入 `pkg/zhiji/art/`（按名取图，无需改代码）；升级图保持同主体金色版 | ⚠ **不要重跑** `tools/art/make-basic-art.sh`（会覆盖 `zhiji_defend`）；`make-up-art.sh --force` 会重造 `_up`（默认安全） | `give:ZHIJI_DEFEND`/`give:ZHIJI_BRACE` 看手牌/牌库/奖励与升级图；`t:anim` 不适用（非变身） |
| **P2-1 药水图标 + Outline** | `candidates/potion_<id>.png`（4）、`potion_<id>_big.png`（4 备用）、`potion_<id>_outline.png`（4） | 12 文件入 art；小图无需改代码；如需 Outline，在 `ModEntry.cs` 药水图标前缀旁加 `PotionOutlinePrefix`（`PotionModel.get_Outline` → `Art.Get(IconName+"_outline")`），**不加 LargeImage** | `LargeImage` 无调用方；**不要重跑** `tools/art/make-potion-art.sh` | `t:potiongive` 四瓶顶栏 60px、tooltip、PotionLab 池色描边、无 `potion icon missing`；启动 hooks fail=0 |
| **P2-2 `zhiji_bg` 水印/左侧压暗** | `candidates/zhiji_bg.png`（去水印）、`zhiji_bg_scrim.png`（另加左侧渐变压暗） | 二选一备份后覆盖 `pkg/zhiji/art/zhiji_bg.png`；`ApplySelectBg` KeepAspectCovered，无代码改动 | 水印当前在 1920×1080 裁切外，但 16:10/21:9/改锚点可能暴露；选“scrim”需确认左侧标题可读且不压立绘 | 选人页 1920×1080、1920×1200、2560×1080 截图无水印、标题可读（配合 UX P2-4） |
| P2-3/4/5 | 无候选 | 升级图跨卡复用（13 组 35 张相同）、近全黑卡图（blood_mist 等 4–8 张）、遗物/能力图标圆底统一 | 需新素材，成本高；下一轮以后评估 | 逐张 V1 ART/RELICART + 真实悬停/详情页 |

### 43.3 接入纪律（应用时必做）

- 先备份被覆盖文件到仓库外 `/home/firefly/zhiji-art-backup/<YYYYMMDD>/art/`（保留原相对路径），并在本节记录备份路径与被覆盖文件 sha256。
- 美术资源**不入 git**；只记录来源、许可（自制/本地素材派生）、修改范围与候选 sha256（`/home/firefly/zhiji-art-review/report/hashes.tsv`）。
- **P1-1 变身帧永久禁止接入**；**P1-4 动画上叠加跳过提示暂停**。**P1-2/P2-1/P2-2 已获用户批准可按纪律接入**（先备份、不入 git、截图验证）；接入后跑 V1（`ART files` 数量/`RELICART noBig=0`）、V2 启动 + 初始牌/药水验证；**不要用 `t:anim` 做改动验收**（只用于确认既有开关/跳过未坏）；GPU 单会话、结束 stop，若 GPU 被占用用软件环境回退并注明。
- 本轮（第 39 轮第二批）因 A-P0/B-P1 的并行 WIP（3.3.98，未提交）占用同一 `src/` 与 GPU 会话（`r44reg`），**未应用任何候选**，仅登记；下一轮在 GPU 空闲且工作树该批提交后按上表接入。

## 44. 第 40 轮（3.3.98）：纯代码/文案批次（未改美术与 UI 贴图）

- **未改任何美术资源**：`pkg/zhiji/art` 仍 310 个文件；未复制/覆盖/删除任何卡图、遗物图、药水图、背景；未接入 §43 任何候选；`pkg/zhiji/art/transform*` **未触碰**（mtime 保持 2026-10-27；遵守用户“开大动画禁止瞎改/禁止接入 transform 候选”的最高优先级指令）。无新增备份、无美术入 git。
- **无 UI 结构/动画改动**：`Visuals.cs`、`CharPatches.cs`、`SettingsBridge.cs` 本轮未改；未改变身演出三态、点击/Space/Esc 跳过、动画时长/帧/裁切/黑边；未实施 UX P1-4（动画上叠加跳过提示）。
- **玩家可见文本改动（非美术）**：
  - 猩红祭坛「饮下红汤」：`永久 +8 自助餐；失去 5 点最大生命` → `下一场战斗开始时获得 8 点自助餐。`；「偷走火种」补“下一场战斗开始时”；红神的摇篮「躺进摇篮」、饥饿剧场「上台表演」同步“下一场战斗开始时”。
  - 替身词条：`每消耗 5 层获得 10 搏动与 1 饥饿（返搏动不增加替身）；每回合首次吸收伤害额外 +10 饥饿；上限 20`。
  - 空放词条：`获得 1+费用 点格挡；费用>0 时额外 +1 搏动，0 费只给 1 格挡`。
  - `harvest.description`（C10）：`本次失去生命/3、/1、/4`；每次额外 2 点自助餐（永久累积）；击杀 +7；失控之心不回落；`greedy_search`/`unbound_roar` C4/C5 文案。
- **V3 实拍（真实渲染 GPU，1920×1080，`--fps 30`）**：`evidence/r43a-3.3.98-carry-stand/01-crimson-altar-feed-text.png`（猩红祭坛两项新文案完整显示）、`02-red-cradle-lie-text.png`（红神摇篮“下一场战斗开始时饥饿+30”）、`03-hunger-theater-act-text.png`（饥饿剧场“下一场战斗开始时饥饿+15”）；文字均在选项框内，无裁切/无 HUD 遮挡。`harvest.description` 由 V1 LOC 与 V2 `desc_harvest` 覆盖（未另拍悬停）。
- **仍开放/下一轮**：非动画候选按 §43 顺序接入（P1-2 初始防御/蓄势 → P2-1 药水图标+Outline → P2-2 zhiji_bg 去水印/scrim；先备份、不入 git、GPU 单会话截图，接入后 V1 `ART files`/`RELICART noBig=0` + V2 启动/初始牌/药水验证）；**P1-1 变身帧永久禁止**；P1-4 跳过提示暂停（用户后续仍只允许改非动画）；UX ①②③⑤（HUD 遮挡、长公式移入 HoverTip、防御/技能前冲、设置可发现性）待做。

## 45. 第 41 轮（3.3.99）：纯代码/文案批次（未改美术资源；仅 `HarvestHit` 缩放脉冲钳制 + 收获卡面公式）

- **未改任何美术资源**：`pkg/zhiji/art` 仍 310 个文件；未新增/覆盖/删除/备份任何卡图、遗物图、药水图、背景；未接入 §43 候选；`pkg/zhiji/art/transform*` **未触碰**（遵守开大动画本体/时长/裁切/来源永久禁止）；美术目录未入 git。
- **UI 代码改动（1 处）**：`src/Visuals.cs` `HarvestHit(int idx, …)` 的 `SetZoomPulse(0.75f - idx*0.1f)` → `Math.Max(0f, 0.75f - idx*0.1f)`。原因：均形态【收获】改为 4 轮后多敌时 `idx` 可到 15（旧 3 轮也到 11），`pulse` 在 shader `mix(col, red, pulse*…)` 中为负会反向推色/发暗；钳到 0 后 1~5 段既有观感不变，不改任何资源/时长/裁切/帧。`HarvestStart/HarvestEnd`、`SlashBand`、zoom 曲线等未改。
- **玩家可见文本改动（非美术）**：`cards.harvest.description` 均形态行改为「均：全体4轮，每段 2/3×{Damage}×骰点 + 自助餐加成/2 + 本次失去生命/4 + 攻防计数之和，回复4生命。」；V1 `LOC tips` 135→136（描述出现「攻防计数」→ 收获现在显示【攻防计数】悬停词条）。奖励池/统计的玩家侧文本无改动。
- **V3 实拍（真实渲染 GPU 1920×1080，`--fps 30`）**：`evidence/r52me2-3.3.99-multienemy/shots/C-balance-harvest-aoe.png`（SILMES_WEAK 3 敌，均形态 4 轮收获后场景，3 敌各掉 104 血、12 次 hit fx 正常）；同目录 `A-slimes-weak.png`/`A-slimes-retort-chime.png`/`B-exos-bulwark.png`/`B-exos-group-dodge.png` 为多敌 A/B 既有截图。本轮没有新增悬停/卡面截图；`desc_harvest` 由 V1 LOC 与 V2 断言覆盖。
- **仍开放/下一轮**：非动画美术候选按 §43 顺序接入（P1-2 初始防御/蓄势 → P2-1 药水图标+Outline → P2-2 zhiji_bg 去水印/scrim；先备份、不入 git、GPU 单会话截图；**P1-1 变身帧/开大动画永久禁止**；P1-4 跳过提示暂停）；UX ①②③⑤（HUD 遮挡、长公式、防御/技能前冲、设置可发现性）待做。

## 46. 第 42 轮（3.3.100）：O-71/UX① 层级 + 药水池 Outline 代码 + art-applier 非动画 16 文件

- **本 worker 未改任何美术文件**：`pkg/zhiji/art` 的 16 个非动画文件由 art-applier 接入（见 `docs/优化/美术接入-非动画-20261226.md`）；本 worker 只改 `src/Visuals.cs`（UI 层级/HUD 让位）与 `src/ModEntry.cs`（`PotionOutlinePrefix`）。美术资源未入 git。
- **art-applier 接入（16 文件，备份 `/home/firefly/zhiji-art-integration/backup-20261226-162919/`；art 顶层 310→318、递归 913→921）**：
  - P1-2 初始牌图：`brace.png`（sha `27d642e4…`）、`zhiji_defend.png`（`5811b02f…`）、`zhiji_defend_up.png`（`88c7129b…`）；`brace_up.png` 保持原样。
  - P2-2 背景：`zhiji_bg.png` ← `zhiji_bg_scrim.png`（sha `28f107d7…ccaa`；去水印 + 左侧压暗；仅原水印邻域 6096 像素变化）。
  - P2-1 药水：4 个 128×128 新小图（覆盖）、4 个 512×512 `_big`（备用）、4 个 128×128 透明底纯白 `_outline`（非白像素=0）；**未运行任何 make-*art.sh**。
  - `transform` + `transform_back` 434 文件前后哈希/大小/mtime 全等（mtime 2026-10-27）；**开大动画本体/帧/裁切/时长/来源未改**。
- **O-71 / UX①（`src/Visuals.cs`，代码，非贴图）**：
  - 新增 `ZhijiOstyLayer`（NGame 默认画布，插在 `HoverTipsContainer` 之前）：`_ostySkin/_ostyBg/_ostyFill/_ostyHp` 与玩家 `_overlay` 全部挂这里；`_overlay.ZIndex` 5→0；`SyncUiOcclusion`/死亡分支同步隐藏；`AddOstyChild` 兜底 `_statLayer`/`_layer`。
  - `HoverTipCoversHud()`：只检查提示框条目（跳过 `NHoverTipSet`/`VFlowContainer`/`NHoverTipCardContainer` 容器；实测 flow container 428,211,722x869 会误报）与 HUD 矩形 (0,140,780,190)；`SyncStatPanel` 中 `_statLabel.Visible = !hudYield`，0.25s 恢复；`t:uistate` 增 `ostyLayer/ostyParent/hudYield/tips=`。
  - **V3 实拍（`evidence/r53ui5-3.3.100-o71/`，GPU 1920×1080，最终 dll）**：`01-hover-escape.png`（悬停【逃离】，5 条 tips 完整可读，红神立绘与血肉 16/16 在提示框之下）；`02b-hover-relic.png`（悬停血肉高跷，提示框 (12,152,359x134) 完整、HUD 让位）；`03-no-hover.png`（HUD 与血肉 16/16 正常）。`t:uistate` 三态：`hudYield=False`（卡牌）→ `True`（遗物）→ `False tips=-`（移开）。**未拍 16:10/`zhs` 的 O-71 复测**（下一轮）。
- **药水池 Outline（代码 + 已有资源）**：`Install()` 增 `TryPatchPrefix(PotionModel, "get_Outline", "PotionOutlinePrefix")`；前缀返回 `Art.Get(IconName + "_outline")`，缺失回退 null + 一次警告；**不给 LargeImage 加死 hook**。`t:potion` 增 `outlines=N/4`；V2 r53reg `potion count=4 … icons=4/4 outlines=4/4 …`；V1 `POTION potions=4 …`、`HOOKS regs=107 hooks=107`。PotionLab 池色描边/顶栏 60px 实拍待补（art-applier 的 4 张 outline 已就位）。
- **QA 实拍（3.3.100 WIP，dll `6bab3c56…`；`docs/优化/QA-中文UI与FTUE-20261226.md` 更新 §8 与 `/home/firefly/zhiji-qa-runner/QA报告-20261226.md` §8；证据 `/home/firefly/zhiji-qa-runner/evidence-art-3.3.100/`）**：① 选人背景新图 1080p/16:10 无水印、标题/简介/双开关可读；② 初始牌新图在牌库/手牌/悬停/升级预览可见（`art-11/12b/15/16/17/18/13/20b`）；`brace_up.png` 未接入、仍是旧金图（非缺失）；③ **PotionLab 池色描边已生效**（`art-02-potionlab-top.png`、`art-02-crop-common-row3.png`；`outlines=4/4`、无 `potion outline missing`、hooks 126）；④ 无贴图/缺资源/异常（仅既有启动噪声）。QA 快照为 WIP；最终 dll `61a2d5b4…` 相对 WIP 只差 O-71/UX① 的 `Visuals` 改动，未另拍美术截图。
- **未做/下一轮**：PotionLab + 药水顶栏在最终 dll 上复拍（WIP 已 PASS）；O-71/UX① 16:10/`zhs` 复测；UX ②③⑤（长公式、防御/技能前冲、设置可发现）；P2-3/4/5 美术（升级图复用/近全黑卡图/遗物圆底）无候选未做；**`transform*`/开大动画本体永久禁止**。

## 47. 第 44 轮（3.3.102）：O-71/UX① 层级收敛与 HUD 让位几何（无新美术资源）

- **本 worker 未改任何美术资源**：`pkg/zhiji/art` 仍 318 顶层文件（递归 921）；art-applier 的 16 个非动画文件见 `美术接入-非动画-20261226.md`；`transform*` 434 文件未触碰；未入 git。
- **UI 代码（`src/Visuals.cs`，非贴图）**：
  - `_ostyLayer`（血肉/血条 + 玩家立绘的默认画布节点）纳入 `HideAllSelfDrawn`：新增 `_selfDrawnHidden`，`HideAllSelfDrawn` 隐藏 `_ostyLayer` 与四子节点（`_overlay` 经 HideOverlay），`SyncUiOcclusion`/`UpdateOstySkin` 在抑制期间不再拉回，`ShowOverlay` 通过 `GameOverUp()` 后清除；解决 GameOver 界面 ≤0.7s 残影（审计第五波 P2 #4）。
  - `HoverTipCoversHud`：HUD 判定矩形从 1080p 硬编码改为 `_statLabel.GetGlobalRect().Grow(8f)`（无效回退旧值）；只对顶栏来源提示（`NHoverTipSet._owner` 祖先含 TopBar/Relic/Potion/Ascension/Floor/Gold/Health/Portrait/Timer）让位，手牌/敌人提示不触发（审计第五波 P2 #6）。
  - `t:uistate` 增 `ostySkinParent=`、`overlayParent=`、`selfDrawnHidden=`；`v2-wave5` ui 门禁断言父子层级=ZhijiOstyLayer。
- **V3 实拍（`evidence/r54v-3.3.102-selfdrawn/`，GPU 1920×1080，最终 dll）**：`01-victory-selfdrawn-hidden.png`（`t:winrun` 推 `NGameOverScreen`，`self-drawn hidden (game over) n=2`，`selfDrawnHidden=True statLayer=False ostyLayer=False`）；`excerpt-victory.txt`、`defeat/excerpt-defeat.txt`（`hurt:300` 败北 `n=0`，`selfDrawnHidden=True`）。O-71 的 1080p 旧证据见 `r53ui5-3.3.100-o71/`（3.3.100）；**16:10 HUD 实拍由 qa-runner 用 3.3.102 冻结快照补**（代码已不依赖 1080p 常量；本 worker 未拍 16:10）。
- **未做/下一轮**：3.3.102 16:10/`zhs` 的 O-71/UX① 实拍；美术 P2-3/4/5（升级图复用/近全黑卡图/遗物圆底，无候选）；UX ②③⑤（长公式、防御/技能前冲、设置可发现）；**`transform*`/开大动画本体/帧/裁切/时长/来源永久禁止**。

## 48. 第 45 轮（3.3.103）：无美术/动画资源改动（HUD 文案 2x→2 倍速）

- **美术资源**：未新增/修改/删除任何 `pkg/zhiji/art/` 文件（art 318；`transform*` 未触碰；未运行任何美术生成脚本；不涉及备份/许可变更）。
- **代码内 UI 文案（非美术）**：`SettingsBridge` Options/LabelOf/Description 的“2x”→“2 倍速”（`ModeFromLabel` 仍兼容 `2x`/`2倍速`/`两倍速`，旧 prefs/旧 Jmc 配置仍可读）；`CharPatches` 选人页开关 tooltip “开 → 2x → 关”→“开 → 2 倍速 → 关”；`Visuals` HUD 第二行“变身演出 2x”→“变身演出 2 倍速”。均不改版式/坐标/字号/层级；`Visuals.cs` 仅此一行（3.3.102 的 `_ostyLayer`/`TipNodeFromTopBar`/`_selfDrawnHidden` 保留）。
- **验证**：V1 `SETTINGS options=开/2 倍速/关 labels=关/开/2 倍速 parse=0/1/2 roundtrip=True noJmcDep=True ok=True`；V2 r55reg2 `settings`/`anim_*`/`motion*` 全 PASS（202/202）；`Visuals` 的 `ostySkinParent/overlayParent/selfDrawnHidden` 未被回退（`v2-wave5` 逻辑保留，3.3.102 证据仍有效；3.3.103 未重跑 wave5）。
- **未做**：3.3.103 真实鼠标 HUD/设置页/选人页截图（文案仅 2 字变化）；16:10/`zhs` 复测由 qa-runner 在冻结快照上补。

## 49. 第 46 轮（3.3.104）：无美术/动画资源改动（事件 Obtain 与旧档迁移健壮性）

- **本 worker 未改任何美术资源或动画**：`pkg/zhiji/art` 仍 318 顶层/递归 921；`transform*` 434 文件未触碰；开大动画本体/时长/裁切/来源未改；未入 git。
- **UI/代码边界**：`src/Visuals.cs` 本轮未改（3.3.102 的 `_ostyLayer`/`HoverTipCoversHud`/`t:uistate` 保留，3.3.103 的 HUD 2 倍速文案保留）；`src/Events.cs` 只改事件逻辑/日志（失败恢复选项时 `SetEventState` 仍走原 UI 重建路径，不新增/改贴图、不改选项布局）；`tools/v2-wave5.sh` 新增 events/oldsave 为文本/日志门禁，不涉及截图。
- **事件页/旧档 V3 未拍**：3.3.104 未运行 GPU 截图；3.3.103/3.3.104 的卡面/事件页真实鼠标截图留给下一轮/QA。3.3.102 的 V3 仍有效（`r54v-3.3.102-selfdrawn/`），16:10 HUD 由 qa-runner 补（`eba3284` PASS）。
- **未做/下一轮**：事件失败后恢复初始页的 V3 截图（`t:failobtain` + 选项重建）；旧档 flags=65/97/3 的 V3（`t:runflags`/`t:hatchlate` 已 V2 覆盖）；美术 P2-3/4/5。

## 50. 第 47 轮（3.3.105）：药水池补全 2 瓶本地图标（回镰油/预判露）+ 旧 4 瓶保护

- **新增美术资源（本地，不入 git；6 个文件）**：
  - `pkg/zhiji/art/potion_reap_oil.png`（128×128 透明底）：琥珀色油瓶 + 金环月牙镰纹（收割/自助餐）；`potion_reap_oil_big.png`（512×512 Lanczos）、`potion_reap_oil_outline.png`（128×128 白色剪影，`-fill white -colorize 100 -morphology Dilate Disk:2`，PotionLab 池色描边用）。
  - `pkg/zhiji/art/potion_foretell_dew.png`（128×128）：青蓝露瓶 + 眼纹（预判）；`potion_foretell_dew_big.png`（512×512）、`potion_foretell_dew_outline.png`（128×128 白色剪影）。
  - **来源/许可**：全部由 `tools/art/make-potion-art.sh` 以 ImageMagick 基础图元（圆/圆角矩形/多边形）程序化绘制，不取样/不复制任何原版或第三方素材；本项目自有（CC BY 4.0，随 mod 分发）。art 顶层 321→**327**（递归 927；6 个新文件）。
- **旧 4 瓶保护**：`make-potion-art.sh` 默认只生成新增 2 瓶（+ `_big`/`_outline`），**不再覆盖** 3.3.100 art-applier 的 4 瓶精细图标（旧图元已被取代）；确需重生成旧 4 瓶用 `ZHIJI_POTION_ALL=1`。首跑曾误覆盖 4 瓶 → 已从本次备份恢复（sha256 逐个核对一致）；备份 `/home/firefly/zhiji-art-backup/20261226-1900-potions/`（12 个旧药水文件）；`transform*`/开大动画本体/时长/裁切/来源未触碰、未入 git。
- **UI 代码**：`src/Potions.cs` 新增 `ReapOil`/`ForetellDew`（`IconName` → 本地图，`PotionImagePrefix` 自动命中；`PotionOutlinePrefix` 自动命中 `_outline`）；`ZhijiPotionPool` 4→6；`ModEntry` `potions` Loc 4 键（标题/描述，`MechanicTipsForPotion` 按描述含「收割/自助餐/预判」自动挂词条）；无新界面/布局/版式改动。
- **验证**：V1 `POTION potions=6 missingTitle=0 missingDesc=0 missingVar=0 iconsMissing=0 poolType=True rarities=Common:3,Rare:1,Uncommon:2`、`COUNTS potions=6`；V2 r57reg **204/204**：`t:potion count=6 pool=6/6 loc=12/12 icons=6/6 outlines=6/6 options=6/6 gameTitle=6/6 roll=300/300 seen=6/6 rarities=Common:3,Rare:1,Uncommon:2 ids=BLEED_FLASK,CRIMSON_FEAST,FORETELL_DEW,PULSE_DEW,REAP_OIL,VILE_BREW`、`potionfmt_reap`/`potionfmt_foretell` 占位符代入正确；`wave8` 39/39（真实发放/使用：回镰油幼年+25 收割、红神+5 自助餐；预判露+2 层预判、两次 hurt 预判闪避触发残影风铃、第三击不闪避）；V3 `zhs` 实拍见 `docs/优化/交接-验证.md` §59 / `evidence/w8v-3.3.105/`（药水栏 + 两瓶悬停 tooltip）。
- **未做/下一轮**：PotionLab 图鉴 6 瓶实拍（真实鼠标）；16:10 药水栏；美术 P2-3/4/5 无候选；**`transform*`/开大动画本体/帧/裁切/时长/来源永久禁止**。

## 51. 第 48 轮（3.3.106）：无美术/动画资源改动（v3-16 遗物详情遮挡层级修复 + 回合末守卫）

- **本 worker 未改任何美术资源或动画**：art 顶层/递归文件随 3.3.105 药水变为 **324**（agent-50 新增 2 瓶本地图标）；`transform*` 434 文件未触碰；开大动画本体/时长/裁切/来源未改；未入 git。
- **UI/层级（v3-16，代码非贴图）**：`BlockingUiTypes` 增 `NInspectRelicScreen`；`UpdateOstySkin` 在 `RelicInspect` 时跳过 `_statLayer/_ostyLayer` 重显（独立 `inspectOpen`，不复用 `_selfDrawnHidden`）；**未动** O-71 的 `_ostyLayer` 挂载（NGame 默认画布、HoverTipsContainer 之前）、`HideAllSelfDrawn`、GameOver 逻辑；关闭遗物详情后恢复。3.3.102 的 HUD 让位（`_statLabel.GetGlobalRect()` + 顶栏来源）保留。
- **V3 实拍（`evidence/r58v3-3.3.106-v3-16/`，GPU 1920×1080，3.3.106 最终 dll `c70b981d`，快照 `e7e3b80`）**：战斗内 `inspectrelic:ENDLESS_PLATE` >1.5s → `t:uistate … layers=8 ostyLayer=False …` + `01-inspect-endless-plate-osty-hidden.png`；`input.sh key Escape` 关闭 → `ostyLayer=True` + `02-after-escape-restored.png`；`t:winrun` → `victory: screen pushed` + `self-drawn hidden (game over) n=2` + `selfDrawnHidden=True statLayer=False ostyLayer=False`。O-71/UI 说明：3.3.102 的 `r53ui5`/`r54w` 仍为历史证据；wave5 ui 场景本次复验 hudYield/父子节点。
- **未做/下一轮**：3.3.106 的 zhs 多分辨率/16:10/真实鼠标事件页/结算截图（3.3.102 16:10 HUD 由 qa-runner 补；3.3.105 药水 V3 由 agent-50 拍）；美术 P2-3/4/5（无候选）；UX ②③⑤；**`transform*`/开大动画禁改**。

## 52. 第 49 轮（3.3.107）：Harvest 分镜收镜（P2 #6：保持 zoom/pulse/vignette 到 HarvestEnd，从当前 zoom/focus 收回）——无美术资源改动

- **问题**（第四波 P2 #6）：`HarvestStart` 推镜 0.45s 后 `OnZoomTick` 在 `p>=1` 直接 `StopScreenZoom()` 隐藏 zoom 层 → 约 0.45s 即收镜，后续斩击无缩放/暗角/红光；`HarvestEnd` 又固定从 1.9 + `_fx0/_f0`（中心）收回，推镜未完成时跳变、焦点从目标瞬跳回中心；4 轮均形态中段无缩放更明显。
- **修复**（`src/Visuals.cs`）：`PlayScreenZoomXY(..., bool hold=false)`；`HarvestStart` hold=true；`OnZoomTick` 在 hold 时停 timer 并保持 zoom 层/pulse/vignette（`zoom-xy held z=1.90`）；`HarvestEnd` 用 `_zCur/_fxCur/_fyCur` 从当前值收 `1.9->1 focus 0.75,0.709 -> 0.5,0.55 dur=0.4 hold=False`，0.4s 后 `screen zoom stopped`；pulse 仍钳 ≥0；`StopScreenZoom` 记 `screen zoom stopped`；**开大动画/`transform*`/其他美术资源未改**。
- **V3 截图（3.3.107 WIP，`evidence/r59f-3.3.107-harvest-cine-after/shots/`）**：`hit-01-2.42s.png`/`hit-02-4.67s.png` 为中段（1.9 缩放 + 红光 + 暗角 + 目标放大；鼠标默认停左上导致「猩红摇篮」tooltip 入镜）；`hit-03-6.93s.png` 为收镜后（正常视图）；`after.png`。`r59d-3.3.106-harvest-cine-before/shots/` 为 before 对照（无 hold；旧 End 从中心收回）。
- **终版（3.3.107 合并构建，`evidence/r60e-3.3.107-harvest-cine/`）**：脚本加 `mousemove 960,360` 去 tooltip 重拍；7/7 PASS（见交接 §61）。
- **未做/下一轮**：3.3.106 的 zhs 多分辨率/16:10/真实鼠标事件页/结算截图（qa）；美术 P2-3/4/5（无候选）；UX ②③⑤；**`transform*`/开大动画禁改**。

## 53. 第 50 轮（3.3.108）：P2-3 升级图错配重生（14 张）+ P2-4 近黑底图提亮（10 张）——24 个本地美术覆盖（不入 git）

- **范围**：应用 `docs/优化/美术候选-P2-3-P2-4-20261226.md` / `/home/firefly/zhiji-art-review/candidates-p2/` 的 24 张候选（10 底图 + 14 `_up`），**只覆盖既有文件、不新增/删除**；`pkg/zhiji/art` 仍 **entries=327 / pngs=323**（`tools/audit` `ART files=324`）；`transform*` 434 文件未触碰（mtime 2026-10-27 11:39；树 hash `b4b09e870af2ca7e479e020fe94872576e6c1249f6643f421b2f19cf3444c3f4` 前后一致）；未跑任何 `tools/art/make-*.sh`；**未改** `src/` 逻辑/数值/文案（仅版本行）与 `Visuals.cs`/`CharPatches.cs`/`Art.cs`；**开大动画/anim/transform 未触碰**。
- **来源/许可**：全部由本地自有素材派生（P2-4：主体 bbox 裁切 + p99 归一化 245 + gamma 0.65 + 程序化暖色径向微光 0.36；P2-3：`tools/art/make-up-art.sh` 同一 ImageMagick 金调公式 `-modulate 122,112,100 -fill '#e2b53a' -tint 35% -colorize 8%`），不引入外部素材；本项目自有（CC BY 4.0，随 mod 分发）。
- **应用（2026-12-26 23:41，`apply.sh`）**：dry-run `rows=24 applyable=24 already_applied=0 conflicts=0`、`entries=327 pngs=323`、`RESULT: READY` → `--apply` 备份 24 个旧文件到 `/home/firefly/zhiji-art-integration/backup-20261226-234115-p2/`（逐个旧 sha 校验）→ 覆盖 → 逐个新 sha 校验 `mismatches=0`、`transform_unchanged=yes`；报告 `/home/firefly/zhiji-art-integration/REPORT-20261226-234115-p2.md`；快照 `p2-pre-art.sha256`/`p2-post-art.sha256`/`p2-pre-transform.hash`/`backup-20261226-234115-p2.sha256`（24 行）。回滚：`cd /home/firefly/zhiji-art-review/candidates-p2 && ./apply.sh --restore /home/firefly/zhiji-art-integration/backup-20261226-234115-p2`。
- **P2-4 近黑底图 10 张（旧→新 均值/暗像素%）**：`blood_mist` 0.8/98.3%→10.4/64.0%；`blood_surge` 2.6/95.7%→11.0/62.1%；`detonate` 3.7/94.8%→11.4/63.4%；`multiply_guest` 6.1/87.6%→16.3/64.7%；`echo_of_blood` 7.0/95.2%→13.2/66.1%；`thousand_blades` 7.5/84.5%→18.3/56.0%；`blood_feast` 7.9/90.9%→18.0/53.7%；`vile_loop` 8.7/85.9%→32.8/57.4%；`glutton_instinct` 9.2/79.7%→19.6/58.5%；`blood_debt` 10.7/83.9%→19.8/59.4%；高光溢出（≥250）0.15–2.41%。旧/新 sha256 见 `report.tsv`/`manifest.tsv` 与 `docs/优化/美术候选-P2-3-P2-4-20261226.md` §2。
- **P2-3 升级图 14 张**：10 张跨卡错配修复（`blood_feast_up`/`grand_banquet_up`/`strength_offering_up`/`summon_guest_up` 旧=gluttony_up；`chew_up` 旧=prepare_up；`detonate_up` 旧=harvest_up；`second_helping_up` 旧=suture_up；`slit_throat_up` 旧=thorn_bloom_up；`tear_up` 旧=flesh_rend_up；`thousand_blades_up` 旧=balance_blade_up）+ 4 张旧底图派生重生（`blood_surge_up`/`multiply_guest_up`/`vile_loop_up`/`glutton_instinct_up`）；全部由各自底图（P2-4 新图）金调生成，与底图同源；暗卡新 `_up` 仍偏暗（`detonate_up` 13.7、`blood_feast_up` 16.3、`thousand_blades_up` 18.3、`slit_throat_up` 26.7）——与 3.3.61 起 47 张派生 `_up` 风格一致，若美术要更亮可改公式（`-modulate 132,118,100`）再出候选。
- **V1（`evidence/p2v1-3.3.108/`，终版 dll）**：`AUDIT cards=106 missingTitle=0 missingDesc=0 missingVar=0 noVars=9 notUpgradable=2 upTested=104 upFail=0 upNoop=0 upTextMissing=0`；`ART dir=… files=324 cards=106 baseOwn=106 baseFallback=0 baseMissing=0 upOwn=106 upFallback=0 upMissing=0`；`RELICART mapped=31 missing=0 noBig=0`；`POTION potions=6 … rarities=Common:3,Rare:1,Uncommon:2`；`LOC entries=228 inline=0 notes=106 tips=310 keywords=16 tipsBad=0`；`COUNTS cards=106 relics=31 powers=27 potions=6`；`IDCONFLICT conflicts=0`；`HOOKS regs=107 resolved=107 hooks=107 failed=0 skipped=0 inline=11 contracts=2 uncounted=0`；`SETTINGS/MOTION/ASC/POOL ok=True`；`DEADCODE 151/190/245 dead=0`；`ORPHANLOC 159/0/0`；与 3.3.107 基线 `r59v1-3.3.107/v1-audit-main.txt` 逐行 diff **0 行**（`v1-diff-vs-3.3.107.txt`），deadcode/orphanloc 相同。24 个目标文件 sha256 全部等于 `manifest.tsv` 的 `new_sha256`、备份 24 个全部等于 `old_sha256`（`verify-after-apply.txt`）。
- **V0**：`/home/firefly/dotnet9/dotnet build zhiji.csproj` → **0 error / 0 warning**；`bin/zhiji.dll` = `pkg/zhiji/zhiji.dll`，sha256 `1eeaabc4e7037403be23b49aa802e26f330bcc8b36ac8e296bf1803b76c2ace3`（769536 B）；版本两处 3.3.108（`entry build 3.3.108` + `pkg/zhiji/zhiji.json`）；`entry build 3.3.108` 在 V3 会话 `zhiji_log.txt`/`game.log` 各命中 1 次。
- **V3（GPU 1920×1080，zhs，真实鼠标；`evidence/p2v-3.3.108-gpu-final/`）**：会话 `p2v2`（profile `p2v2-profile` ← `w8v-profile`；真实鼠标点「继续游戏」(775,702)）。24 张手牌：10 底图 `give:`（BLOOD_MIST/BLOOD_SURGE/DETONATE/MULTIPLY_GUEST/ECHO_OF_BLOOD/THOUSAND_BLADES/BLOOD_FEAST/VILE_LOOP/GLUTTON_INSTINCT/BLOOD_DEBT）+ 14 升级图 `giveup:`（BLOOD_FEAST/SUMMON_GUEST/GRAND_BANQUET/STRENGTH_OFFERING/CHEW/SECOND_HELPING/DETONATE/TEAR/THOUSAND_BLADES/SLIT_THROAT/BLOOD_SURGE/MULTIPLY_GUEST/VILE_LOOP/GLUTTON_INSTINCT）；每张 give → `t:hand` 含该卡 → mousemove(960,360) 触发重绘 → 截图；**新鲜帧检查**：给牌前参考帧 vs 给牌后手牌区（y 800..1080）像素 diff > 0.5%，否则重试（≤6 次）；24/24 一次通过（hand_diff 0.25–0.63），**122/122 checks PASS**。牌库：`deckadd:` 10 底图 → 真实鼠标点右上牌组图标 (1783,40) → `deck-view.png`（网格上排）→ 滚轮下滚 → `deck-view-scrolled.png`（可见 增殖/血之回响/千刃/血宴/卑贱循环/暴食本能/血债，上缘 血雾/血涌/引爆；新图在 ~200px 网格可读）→ Esc → `deck-closed.png`。奖励页：`win`（`debug: win -> killed 1`）→ 战斗停在 ending（`t:foes n=0 ending=True`）→ `endturn` 后奖励钩子触发 → `reward-list.png`（搜刮：38金币/送货员/将一张牌添加到你的牌组）→ 真实鼠标点卡牌奖励行 (957,610) → `reward-choose.png`（选择一张牌：血债[新底图]/预兆/预判）。**首轮 `evidence/p2v-3.3.108-gpu/` 99/99 checks 但空闲不重绘导致 ~10 张截图与上一张同 sha（已废弃）**；重拍加 fresh 检查后 0 重复。
- **V3 16:10（软件 1920×1200，zhs，真实鼠标；`evidence/p2v1610-3.3.108-sw16b/`）**：会话 `p2v1610b`（profile `p2v1610b-profile` ← `p2v1610-base` = `r35reg-profile` + settings language=zhs / aspect_ratio=sixteen_by_ten / window_size=1920x1200；真实鼠标点「继续游戏」(792,690)）；8 张（底图 BLOOD_MIST/DETONATE/BLOOD_FEAST + 升级 BLOOD_FEAST/CHEW/DETONATE/TEAR/SLIT_THROAT）；每张 give/giveup + `t:hand` + mousemove + 新鲜帧检查（hand_diff 0.31–0.63）；**42/42 checks PASS**；16:10 为 1728×1080 居中黑边（与 QA 记录一致），手牌/卡图可读、无缺字、HUD 2 行。
- **工具**：新增 `tools/v3-art-cards.py`（可重复的卡图 V3 样本：zhs 真实鼠标点「继续游戏」、`give:`/`giveup:` 逐张 + `t:hand` 断言 + mousemove 触发重绘 + **新鲜帧检查**（手牌区像素 diff>0.5% 否则重试）、可选 `--deckview`（`deckadd:` 10 底图 + 点右上牌组图标）/`--reward`（`win`→`endturn`→奖励列表→点卡牌奖励行→选牌页）；GPU 1080p 24 张 122/122、软件 16:10 8 张 42/42 已验证；`--hover` 未验证）。
- **未做/限制**：P2-5 8 个不透明方底图标（`icon_craving/stage/stilts/stand/feast/hunger/pulse/bleed`）未做（lead：暂不做）；底图共享 2 组 `flesh_rend=coagulate`（sha `747da7c57c2a…`）、`gluttony=hunger_feast`（sha `e89a8491cafd…`）未改（保留同族；下一轮可出差异化候选）；16:10 只拍 8 张手牌（未拍 16:10 牌库/奖励页/全量 24 张）；暗卡新 `_up` 仍偏暗（见上）；**`transform*`/开大动画禁改**。

## 54. 第 51 轮（3.3.109）：选人页第三开关「饥约」+ Jmc 设置第三项「饥约」（UI 增量，无美术文件）

- **范围**：新增选人页第三按钮（Root 层，`(60,768) 240×52`，文本「饥约：关 / 1 级 薄餐 / 2 级 饥肠 / 3 级 慢宴 / 4 级 血祭 / 5 级 无归」；只循环 `0..contractUnlocked`）与 Jmc Mod Settings 第三项（`zhiji_contract_level`，6 选项同上）；与既有 anim/motion 两开关上下对齐（y=640/704/768），`EnsureAnimToggle` 在选中吱咿时创建、切到其它角色隐藏。
- **无美术文件改动**：`pkg/zhiji/art` 仍 entries=327/pngs=323（3.3.108 的 24 张覆盖后未变）；**`transform*`/开大动画禁改**、未触碰；未新增图标（按钮为纯文本，同 anim/motion 两开关）。
- **布局/坐标（GPU 1080p zhs 截图实测）**：选人页三按钮自下而上 变身演出：开 / 角色动态：完整 / 饥约：<label>；饥约按钮 y 768–820、中心约 (180,794)（V3 用真实鼠标点 (180,794) 循环验证）；16:10（软件 1920×1200）同一绝对坐标渲染正常（`c56s16` 截图/日志：`press:饥约` 三次 0→1→2→3，`zhiji_prefs.json` `contractLevel:3`）。
- **Jmc 第三项（GPU 1080p）**：设置 → Mod Settings 页（`settings bridge state: … contractKey=吱咿 Zhiji.zhiji_contract_level contractInstalled=True`；`t:anim:status` 同步输出）；第三行在「角色动态」下方（可能需下滚一屏），V3 截图（zhs 模组设置页）`evidence/c56vjmc-3.3.109-gpu/jmc-02-mod-settings.png` / `jmc-03-mod-settings-scrolled.png`：变身演出=开、角色动态=完整、**饥约=关**（`吱咿 Zhiji v3.3.109`）；GPU 1080p 主菜单无存档四按钮真实位置为 单人 757/多人 807/设置 857/退出 907；与 Jmc 1.10.0 注册不依赖（`ContractInstalled` 独立于旧 `Installed`）。
- **旧档/回退**：`--no-loader`（无 Jmc）下选人页第三开关照常工作（`ApplyContract` 直接写 prefs + 刷新），Jmc 桥 `contractInstalled=False`；`t:contract` 仍可用。
- **验证**：`docs/优化/审计.md` §1.58；证据 `evidence/c56v-3.3.109-gpu-final2/`、`evidence/c56s16-3.3.109-16x10/`（16:10 选人页截图/开关日志）；V1 `ORPHANLOC` 0（新增 Loc 无孤键）。**未做**：16:10 真新局/出战（软件 env 指针钳制；agent-53 独立 QA 的 1920×1080 真新局不覆盖 16:10）；Jmc 第三项下拉实际点选改值（V3 只截图默认值 + 开关/`t:contract` 覆盖读写）。

## 55. 第 51 轮（3.3.110）：无美术/动画资源改动（残余硬化 + prefs 修复 + 长局观察）

- **本 worker 未改任何美术资源或动画**：art 仍为 3.3.108 的 324 文件（entries=327/pngs=323）；`transform*`/开大动画本体/时长/裁切/来源未触碰；未入 git。
- 3.3.108 的 24 个本地美术覆盖（P2-3 升级图 14 + P2-4 近黑底 10）保留，未回退；3.3.109 饥约 UI/第三开关由 agent-51 覆盖。
- 本版仅 `State.cs` prefs 解析、`Events.cs` 测试台/注入、`ModEntry.cs` 回合末侧判定/`t:failmaxhp`/`t:runflags` 尾字段、`tools/v2-wave5.sh` 场景；无 UI 布局/贴图/动画变化，未重拍 V3。
- 下一轮：3.3.111 若只改 BLOOD_RAGE 数值/工具，无美术；UX ②③⑤/美术 P2-5 仍无候选；开大动画禁改保持。

## 56. 第 52 轮（3.3.111）：无美术/动画资源改动（BLOOD_RAGE 回落 A/B 评估只读 + `t:seed` + 报告）

- 本轮只做战形态 BLOOD_RAGE 回落 A/B 评估（只读，不落盘数值）、`t:seed` 测试台、`v3-redforms.py` 扩展与报告；**未改任何美术/动画资源**，art 324 不变；**开大动画/`transform*` 未触碰**。
- 评估报告：`docs/优化/3.3.111-BLOOD_RAGE-A-B评估-20261227.md`；数据见构筑 §64、交接 §65、审计 §1.60。
- **未做/下一轮**：3.3.106/107/108/109/110 的 zhs 多分辨率/16:10/真实鼠标事件页/结算（qa）；美术 P2-5 8 个不透明方底图标、底图共享 2 组差异化、暗卡 `_up` 更亮公式（可选）；UX ②③⑤；**`transform*`/开大动画禁改**。


## 57. 第 53 轮（2026-12-27，3.3.111 → 3.3.112）：HUD 追加「饥约 N」+ 第三开关右移 80px（P2 返修）+ 16:10 中文文本抽查；无美术/动画文件、无 transform* 改动

- **无美术/动画资源改动**：`art` 仍 327 条目（本地副本，不入 git）；未改 `transform*`、未碰开大动画、未碰 overlay 显隐逻辑（非吱咿立绘 P1 不纳入本版，lead 交 3.3.113 agent-47）。
- **HUD**：资源行末按快照 level>0 追加「饥约 N」（在「替身/卑贱/角色动态」同段；0 级不追加 → 布局逐像素不变；白字掩码 vs 3.3.109 基线 xor=6/7583）；16:10 首战截图 HUD 显示「饥约 3」/「饥约 5」不溢出（`c5616b/c5616c-3.3.112-16x10/03-combat-hud-*.png`）。
- **选人页三开关**（P2 返修）：第三开关「饥约」由 `(60,768)` **右移 80px 到 `(140,768)`**（240×52 → x 140..380, y 768..820），避开原返回箭头中心 (82,780)（原位置 x 60..300 覆盖箭头 x 20..115）；动画「变身演出」(60,640) /「角色动态」(60,704) 不动；文案/循环/功能不变。1080p+16:10 真鼠标：箭头 (82,780)/(82,900) 返回且不触发 toggle；第三开关 (180,794) 仍可点（`c56c-3.3.112-gpu-fix/`、`c5616e-3.3.112-16x10/`）。
- **16:10 中文文本抽查（zhs）**：选人页三开关（「变身演出：开 / 角色动态：完整 / 饥约：3 级 慢宴」与「5 级 无归」）、模组设置三行（变身演出=开/角色动态=完整/饥约=3 级 慢宴，无截断/溢出，`c5616f-3.3.112-16x10/03-modsettings-16x10.png`）、HUD、事件金币说明（红神的摇篮 lv1 选项含「饥约 1 级薄餐再 ×0.75」，`c5616h-3.3.112-16x10/`）。
- **Jmc 设置页**：第三项「饥约」6 项下拉与前置/回写逻辑不变；仅修复被钳到 unlocked 时的显示刷新（延迟 `CallDeferred` 回写）；弹窗可视约 1 行属 Jmc 1.10.0 既有现象（O-82）。
- **未做**：`zh_CN`→eng 回退独立会话；非吱咿角色立绘门控（3.3.113）。

## 58. 第 54 轮（2026-12-27，3.3.112 → 3.3.113）：无美术/动画资源改动（非吱咿 P1 门控）

- **本 worker 未改任何美术资源或动画**：art 仍 324 顶层文件（V1 `ART files=324 cards=106`）；`transform`+`transform_back` 434 文件、树 hash `b4b09e870af2ca7e479e020fe94872576e6c1249f6643f421b2f19cf3444c3f4`（mtime 2026-10-27 11:39）未触碰；未入 git。
- 3.3.113 只改 `Visuals.cs` 角色门控；不改立绘/贴图/动画帧/`transform*`/开大动画；不碰 O-71/结算/遗物详情/死亡贴图。
- V3 截图（`evidence/r62nj-3.3.113/`：`01-charselect-ironclad.png`、`02-map-ironclad.png`、`04-combat-ironclad.png`）显示原版铁甲立绘、无吱咿 overlay；红测 `a54-nonzhiji-3.3.111/` 显示旧版错误（吱咿立绘替代铁甲）。
- 3.3.112 的 HUD「饥约 N」/第三开关右移 `(60,768)→(140,768)` 由 agent-51 覆盖，本轮未改；3.3.108 的 24 张本地美术覆盖保留；开大动画禁改保持。

## 59. 第 55 轮（2026-12-27，3.3.113 → 3.3.114）：无美术/动画/UI 改动（旧档 `CARD.BRACE` 指纹门控）

- **本 worker 未改任何美术资源、动画或 UI 文件**：`pkg/zhiji/art` 仍 324 顶层文件（V1 `ART files=324 cards=106 baseOwn=106 upOwn=106`）；`transform*`/开大动画未触碰；未运行任何美术生成脚本；未改 `Visuals.cs`/`CharPatches.cs`/`Art.cs`/卡面/立绘/字体/布局。
- 3.3.114 只改 `src/LegacyDeck.cs`（新纯规则类）、`src/ModEntry.cs`（旧档迁移）与 `tools/audit/Program.cs`（`LEGACY` V1）；无玩家可见 UI/数值变化。V2/V3 旧档测试待 12-28 08:00 额度重置后补（见审计 §1.63/交接 §68）。

## 60. 第 56 轮（2026-12-27，Ralph 69，3.3.114 工具批次）：无美术/动画/UI 改动（O-80 V2 旧档回归工具）

- **本 worker 未改任何美术资源、动画或 UI 文件**：`pkg/zhiji/art` 仍 324 顶层文件（上轮 V1 `ART files=324`）；`transform*`/开大动画未触碰；未运行美术生成脚本；未改 `Visuals.cs`/`CharPatches.cs`/`Art.cs`/卡面/立绘/字体/布局。
- 本轮只改 `tools/oldsave.py`、新增 `tools/oldsave-brace-regress.sh`、`tools/v2.sh` 入口与文档；无玩家可见 UI/数值变化。`--prepare-only` 离线验证通过（证据 `r69-tools-3.3.114/tools-offline.txt`）；容器 V2 待 12-28 08:00 额度重置后跑（见审计 §1.64/交接 §69）。

## 61. 第 57 轮（2026-12-27，Ralph 70，3.3.114 工具批次）：无美术/动画/UI 改动（饥约 V2 门禁缺口工具）

- **本 worker 未改任何美术资源、动画或 UI 文件**：`pkg/zhiji/art` 仍 324 顶层文件；`transform*`/开大动画未触碰；未运行美术生成脚本；未改 `Visuals.cs`/`CharPatches.cs`/`Art.cs`/卡面/立绘/字体/布局/药水 UI。
- 本轮只改 `tools/oldsave.py`（`--potion-slots`）、新增 `tools/v2-wave12.sh`、`tools/v2.sh`（regress `settings` 断言补 `contractKey/contractInstalled`，用于固定门禁观测设置桥而非玩家可见 UI）与文档；无玩家可见 UI/数值变化。离线验证证据 `r70-tools-3.3.114/tools-offline.txt`；容器 V2 待 12-28 08:00 额度重置后跑（见审计 §1.65/交接 §70）。

## 62. 2026-12-28（Ralph 71，第 58 轮，3.3.114 发布门禁收口）：无美术/动画/UI 改动（仅验证）

- **本 worker 未改任何美术资源或动画**：art 顶层 324 文件；`transform`+`transform_back` 434 文件、树 hash `b4b09e870af2ca7e479e020fe94872576e6c1249f6643f421b2f19cf3444c3f4`（mtime 2026-10-27 11:39）未触碰；未入 git；开大动画禁改保持。
- 3.3.114 只验证：V1（ART files=324/cards=106、RELICART 31、POTION 6）、固定 regress 204、O-80 brace 两样本、wave12；均无 UI/美术/动画改动。
- 3.3.113 的 P1 非吱咿门控/3.3.112 HUD/第三开关/3.3.108 24 美术覆盖保留；不重拍 V3（3.3.114 无 UI/美术改动）。
## 63. 第 60 轮（Ralph 73，2026-12-28，3.3.115 → 3.3.116）：无美术/动画/UI 资源改动（战 Harvest hpCost 项上限 7 + 卡面文字/skill 数值文字）

- 本轮只改：`src/Cards.cs` 战 Harvest `Math.Min(hpCost / 3, 7)`；`src/ModEntry.cs` `harvest.description` 战句加“（上限 7；”文本；`tools/v2.sh` `desc_harvest` 断言；`docs/战斗设计.md` §5.3；`tools/v3-redforms.py` 加 `t:guide:off`（测试台）；版本 3.3.116。**未改任何美术/动画/`transform*` 资源**，art 324 不变；**开大动画/`transform*` 未触碰**。
- 卡面：仅 `harvest.description` 战句文字（`本次失去生命/3（上限 7；目标每15层流血再+25%）`）；守/均句、`{Damage}`/`vars=[Damage]`/升级不变；LOC 228 不变；V2 `desc_harvest` 已同步。
- 验证（main 最终 dll `146c3ef4…`）：V1 `evidence/r94v1-3.3.116-main/`（ART 324、LOC 228）；V2 `r94reg` 204/204（`desc_harvest` PASS）；V3 `r95-3.3.116-main-harvest-cine/` 7/7（五段/收镜/日志 + 8 张 1080p 截图）。
- **未做/下一轮**：美术 P2-5 8 个不透明方底图标、底图共享 2 组差异化、暗卡 `_up` 更亮公式（可选）；UX ②③⑤；**`transform*`/开大动画禁改**。
