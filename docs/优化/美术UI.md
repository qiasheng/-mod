# 吱咿 Zhiji — 美术 / UI 台账

> 本文件记录 `pkg/zhiji/art` 与 UI 相关代码（`Visuals.cs`、`CharPatches.cs`、`Art.cs`、卡面/立绘/事件/排版）的改动、截图证据、备份与许可。
> 规则：美术资源永不提交到 git；新增/修改前先备份；只使用自有或有许可的素材；不删除本地美术目录。
> 当前版本：**3.3.59**（2026-12-25，5 天优化第 1 轮）。

## 0. 备份与回滚

- 基线备份：`/home/firefly/zhiji-art-backup/20261224/art/`（816 个文件，来源为 3.3.58 时点的 `pkg/zhiji/art/`）。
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
