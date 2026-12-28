# QA / 交付记录：3.3.115 内容提案 P0「第一课」+ P1「夜宵摊」（2026-12-28，Ralph 72 / 第 59 轮）

> 基线：main `94a2e4f`（3.3.114 FINAL-READY，dll `133d4230…`）；开发 worktree `/tmp/zhiji-115`（分支 `wip/3.3.115-agent51`），版本 **3.3.115**；worktree dll `f64e8c3c…`；已合入 **main** `bdd432c`（功能提交；父 `5755e57`），main 重建 dll **`a82b1a7d7f6cb8de2cc0a823259ef472fce5f98b4c40909b199cd29e1aa34c20`**（bin=pkg，0/0）；V2 脚本修正提交 `c54f9fd`（产品代码不变）。
> 来源：`docs/优化/并行提案-20261226-content2.md` P0/P1（P2 药水池 3.3.108 已完成，不在本轮）+ lead 2026-12-28 11 条决策 + agent-47 两轮复核（`/tmp/zhiji-47-content2-p0p1-review-20261228.md`、`/tmp/zhiji-47-3.3.115-wip-review-20261228.md` B1–B8）+ agent-54 WIP 实测（Jmc 行序、toast① 时序）。

## 1. 范围与边界

- **P0 第一课**：`zhiji_prefs.json` 增加 `guide`（5 位掩码）与 `guideOn`；新 `src/Guide.cs`；5 条一次性 toast，复用 `_toastLabel` + 新队列；Jmc 第 4 项（显示名 **「首局提示」**，Jmc 按显示名 Unicode 升序 → 视觉顺序 变身演出→角色动态→饥约→首局提示；内部 key `zhiji_guide_on` 不变）；**不改任何数值/机制/卡池/奖励/事件**；无新美术/无 `transform*`/`transform*` 动画未动。
- **P1 夜宵摊**：新 `NightStallEvent`（第 15 个事件类；不新建 EventModel，经 `GenerateInitialOptionsWrapper` 前缀劫持 vanilla 非远古宿主）；`NightStallDone = 1<<9`（512；旧 0..8 位不动）；3 分支（加辣 / 赊账 / 只喝汤）；11 条 events Loc（159→170）；**无新增美术（art 324，复用 `event_red_heart`）**；无离开/跳过选项（只喝汤=安全出口）。
- 约束：不 push/tag/Release；3.3.113 RC / 3.3.114 冻结文件未动；`art` 未入 git。

## 2. 决策落点（lead 2026-12-28）

| # | 决策 | 落点 |
|---|---|---|
| 1 | `NightStallDone = 1<<9`，旧 0..8 不动 | `State.cs` `ZhijiRun.NightStallDone = 1 << 9`；`t:runflags` 增 `nightstall=`/`nightEligible=`；旧档 flags 65→577 |
| 2 | P0 不改机制，只改准确文案 | ① 基础牌仍计防守、只无空放额外奖励；③ 自伤条件与 ≥75 仍 +2/-3（寿衣只免比例自伤）；④ 红神牌（【收获】除外）+15 收割、满 100 自动得【收获】；② 4 搏动=1 饥饿、满 100 得【童年的终结】打出变身；⑤ 悬停卡牌/关键词 |
| 3 | Jmc 第 4 项，保留第 3 项饥约；不加选人页开关 | `ZhijiSettingsBridge.GuideDisplayName="首局提示"`、`GuideStorageKey="zhiji_guide_on"`、Options=开/关；Jmc 不可用时=prefs + `t:guide`（开发命令，文档写明）。**显示名因 Jmc 按显示名 Unicode 排序改为「首局提示」**（首 U+9996 > 饥 U+9965），视觉 3=饥约、4=首局提示 |
| 4 | AutoSlay 静默可测 | 统一 `ZhijiGuide.Silent(Player)` = `ZhijiPatcher.GuideSilent()`（`_autoslayer != null`，`t:asstop` 清）或 `ZhijiState.AutoPlayPending`；`Fire/OnEvolve/Tick` 全走；静默不弹不置位；`t:guide` 输出 `autoslay=`；测试台 `t:auto:pending[:off]`（`AutoPlayHeld` 防引擎消费） |
| 5 | toast 队列 | 统一队列（`_guideQueue` + `_vileQueue`）：一次一条、4.5s；显示中到来的新 toast 入队不覆盖；Vile 无 toast 时立即显示（y=0.13，日志不变），忙时日志 `vile toast queued`、当前条结束后优先显示；guide 按触发顺序 FIFO；guide 位置 y=0.30*屏高（1080p 324 / 16:10 360），避开 HUD 150/272、手牌、意图；不吞 `ShowVileExtraTurn`/`t:viletoast` |
| 6 | 事件实际计数 15；Loc 170 | `NightStallEvent` 为第 15 个事件类；events Loc 159+11=170（orphan 0/dup 0）；无新 EventModel |
| 7 | 75/20 金走 EventGold/饥约缩放、逐次向下取整 | `AscScale.EventGold(pl, 75/20)`：75→(asc3)56→(contract1)42；20→15→11；Loc 注记；`ASC audit` `goldSites=13/helperCalls=13`（新增 2 处 `.Gold +=` 均 helper） |
| 8 | 先发奖成功再扣血/治疗；失败回滚/恢复选项/不置位；1 血不致死；无离开/跳过；选前退出不置位 | 事务式（见 §3.2）；`MaxHpLossFloor=1`；`EvGuard.RestoreOrFinish`；`v2-nightstall` gate（选前 proceed）/ `spicy` / `maxhpafter` / `souplow` / `creditfail` |
| 9 | 强制链 RedFeast→RedHeart→NightStall→Hatch→HatchLate；不抢宿主 | `HatchForceOptionsPrefix` 红心后插入；13 个 mod 专属宿主显式排除（`_nightStallExcludedHosts`）；资格同时排除 `UnboundHeart`/`RedGodHeart`/`RedHeartDone`(flag 或状态)；`t:runflags`/`t:evm` 15 宿主（13 排除 + RoundTeaParty/ShrineOfTheWarlord 强制） |
| 10 | 复用 `event_red_heart`，不改 art | `ShouldForceNightStall` 置 `_redHeartArtActive`；EventRoomReady/Portrait/Title/Desc/HookRoomEvents 覆盖；art 324、transform 未动 |
| 11 | 独立脚本，不破坏 regress 204 | 新增 `tools/v2-guide.sh`、`tools/v2-nightstall.sh`；固定 `v2.sh regress` 仅收紧 `settings` 行（追加 `guideKey=吱咿 Zhiji.zhiji_guide_on guideInstalled=True`，仍 204 例）；文档写明 |

## 3. 实现明细

### 3.1 P0「第一课」（`src/Guide.cs`、`src/State.cs`、`src/Visuals.cs`、`src/SettingsBridge.cs`、`src/Cards.cs`、`src/ModEntry.cs`）

- **prefs**（`State.cs` `ZhijiPrefs`）：`GuideOn`（默认 true）、`GuideMask`（默认 0，钳制 0..31）；Save 字段 `"guide":M,"guideOn":bool`；旧 prefs 缺键=on/0（仍会首次触发）；损坏/越界钳制；profile 级一次性（第二局/重启不重复）。
- **掩码位**：1=T1 空放、2=空放/首次饥饿、4=饥饿≥50、8=首次 Evolve、16=首次奖励屏。
- **Loc**：新表 `guide`（`GUIDE.turn/hunger/famine/evolve/reward`；`Loc.All()` 新增 `"guide"`；`GUIDE.famine` = `饥饿>0 时每回合开始按最大生命比例自伤（红神/寿衣/回落中免此项）；幼年≥75 仍 +2 搏动、-3 生命`）；`ZhijiGuide.Fallback` 与 Loc 逐字一致（audit 断言）。
- **触发**（不新增 Harmony 钩子；HOOKS 109/109）：
  - ① 首战**可操作**时：debug pump `ZhijiGuide.Tick` 检查 `TurnNumber>=1 && PlayerCombatState.Energy>0m`（记录 `ZhijiState.GuideReadyTurn=turn`；同回合能量花完仍可触发）；不在 combat setup/开场动画触发，4.5s 从可操作开始；
  - ② `ZhijiState.GuideSawEmptyPlay`（仅 `Cards.CountUse(play, emptyPlayReward=true)` 的守/空放路径置位；基础牌仍计防守但不置位）或 `Hunger>0`；
  - ③ `Hunger>=50`；②③ 与①共用 operable 门槛；
  - ④ `ZhijiState.Evolve(Player)` 末尾 `ZhijiGuide.OnEvolve(p)`（真实卡牌与 `t:evolve`/`evolve` 调试都会触发并消耗位，文档注明）；
  - ⑤ `NRewardsScreen` 可见（`Visuals.RewardScreenVisible()`；`t:rare` 采样不打开奖励屏，不触发）。
- **新战斗重置**：combat setup 状态清零处 `GuideReadyTurn=-1; GuideSawEmptyPlay=false`；日志 `combat state reset (hp kept) guideReady=-1 sawEmpty=False`（复核 P0 边界：第二场 setup 不提前 fired）。
- **toast**（`Visuals.cs`）：`ShowToastText` 统一 4.5s/位置/seq；`ShowGuideToast` 入队；`ShowNextToast`（Vile 优先、其次 guide FIFO）；`TickToast` 到期 → 下一条；`ShowVileExtraTurn` 不再覆盖（入队/立即显示）；`GuideQueueCount`；日志：`guide fired bit=N mask=M trigger=… text=…`、`guide toast shown: #K bit=B pos=0,Y size=WxH text=…`、`guide toast hidden`、`vile toast queued/shown/hidden`。
- **命令**：`t:guide`（状态：`on=True|False mask=M bits=xxxxx keys=5/5 autoslay=… queue=N`，仅局内可查）、`t:guide:off/on`（`guide on=… source=debug changed-from=…`）、`t:guide:reset`（`guide reset oldMask=… mask=0 source=debug`；注意 reset 后若条件仍成立会按 Trigger 重触发，V2 已按此断言）、测试台 `t:auto:pending[:off]`。
- **Jmc**：第 4 项 `首局提示`（`GuideInstalled/GuideRuntimeKey`、push/pull、`t:anim:status` 末尾 `guideKey=吱咿 Zhiji.zhiji_guide_on guideInstalled=True`）；旧 `Installed` 语义不变；第 3 项饥约保留；描述注明“Jmc 按显示名排序；本项显示在「饥约」之后”。

### 3.2 P1「夜宵摊」（`src/Events.cs` `NightStallEvent`、`src/ModEntry.cs`、`src/State.cs`）

- **资格** `Eligible(act, hasUnboundHeart, hasRedGodHeart, redHeartDone, nightStallDone)` = `act==1 && !hasUnboundHeart && !hasRedGodHeart && !redHeartDone && !nightStallDone`（`redHeartDone` 取 `ZhijiRun.Has` 或 `st.RedHeartDone`）；强制链 **RedFeast→RedHeart→NightStall→Hatch→HatchLate**；13 个宿主让位：WoodCarvings、TabletOfTruth、DollRoom、WhisperingHollow、SlipperyBridge、ThisOrThat、SunkenStatue、TeaMaster、RanwidTheElder、SelfHelpBook、Reflections、DenseVegetation、SunkenTreasury；远古/涅奥/废弃/Mock 不触发。
- **选项（3）**：
  - 加辣：4 选 2 **不同**牌（割喉/卑贱烙印/回旋/拾穗）入牌组（原子回滚，见下）→ 扣 `ceil(当前 maxHp*8%)`（至少留 1 最大/当前生命）；
  - 赊账：4 选 1 件**未拥有**遗物（旧镰刀/残影风铃/卑贱钱袋/血契之钉；`RelicGrant.Obtain<T>`）→ 扣 `ceil(当前 maxHp*10%)`；全拥有 → `AscScale.EventGold(75)`；
  - 只喝汤：`AscScale.EventGold(20)` → 回复 `ceil(maxHp*12%)`（capped）。
- **事务式顺序**（复核 B1/B5）：发奖（可失败即回滚：加辣删已加牌 `RemoveFromDeck`；赊账删遗物或减金币；只喝汤减金币）→ 扣血/治疗（`ApplyMaxHpLoss` 不吞异常；改前 `t:failmaxhp` / 改后 `t:failmaxhpafter` 注入；改后异常先在函数内恢复 max/current 再抛）→ 全部成功才 `ZhijiRun.Set(NightStallDone)`（标志最后）→ 结果页；任何失败 `EvGuard.RestoreOrFinish` 恢复初始 3 选项（可重试；恢复失败回退 ForceFinish 不软锁）。
- **结果页动态数值**：`Loc.Inject("events", key, text)` 运行期注入 `NIGHT_STALL.PAGES.{SPICY,CREDIT,SOUP}.RESULT`（首行数值，如 `最大生命 -12（139→127）；获得 2 张不同的牌：割喉、拾穗。` / `最大生命 -14（139→125）；获得遗物：旧镰刀。` / `最大生命 -9（90→81）；遗物已全部拥有，改为获得 75 金币（当前 298）。` / `回复生命 17（60→77）；获得金币 +20（当前 243）。`）；注入失败退回静态 `NIGHT_STALL.pages.*`（已改为规则+数值说明，不再只有风味）。
- **日志**：`night stall spicy: cards=ID1,ID2 maxhp -L max=M hp=C/M`；`night stall credit: relic=ID|- goldAdded=0|N gold=G maxhp -L max=M hp=C/M`（全拥有先 `night stall credit: allOwned gold +N (base=75 asc=A total=G)`）；`night stall soup: heal=H now=C/M gold +G (base=20 asc=A total=T) gained=R`；回滚/失败：`night stall spicy rollback cards removed=N/M`、`night stall credit rollback relic=ID ok=True`、`night stall maxhp restore after exception: max=… hp=… (was …/…)`、`night stall soup heal fail -> rollback gold: …`；`t:nightstall` 状态（`title=夜宵摊 options=3 keys=11/11 gate=True night=… act=… heart=… redheart=… redDone=… force=… hostsExcluded=13 gold=… hp=…`）；`t:nightstall:reset`/`:fail:cards`/`:fail:cards2`/`:fail:heal`；`t:failmaxhp`/`t:failmaxhpafter`。
- **美术**：`ShouldForceNightStall` 置 `_redHeartArtActive`（与红心/余宴/晚签一致，复用 `event_red_heart`；EventRoomReady/Portrait/Title/Desc/HookRoomEvents 清理）；无新 art 文件（324）。

### 3.3 变更文件

`src/Guide.cs`（新）、`src/Events.cs`（NightStallEvent + EvGuard 注入）、`src/ModEntry.cs`（强制链/标题/描述/美术/`t:nightstall`/`t:runflags`/Loc `guide` + events 11 条 + `Loc.Inject`/`t:guide`/`t:auto:*`/`t:failmaxhpafter`/`t:asstop`/重置字段）、`src/State.cs`（prefs/字段/flag）、`src/Visuals.cs`（toast 队列）、`src/SettingsBridge.cs`（第 4 项）、`src/Cards.cs`（`GuideSawEmptyPlay` 置位）、`tools/audit/Program.cs`（GUIDE/NIGHTSTALL/ASC 13/精确文案断言）、`tools/v2.sh`（settings 断言收紧）、`tools/v2-guide.sh`（新）、`tools/v2-nightstall.sh`（新）、`pkg/zhiji/zhiji.json`（3.3.115）+ 文档。**未改**：数值/卡牌/遗物/能力/事件奖励基数/卡池/初始牌组/美术/动画/`transform*`。

## 4. V1（离线静态审计，worktree 最终代码）

- 命令：`/home/firefly/dotnet9/dotnet build zhiji.csproj`（0 error/0 warning）→ 复制 `bin/zhiji.dll` → `pkg/zhiji/zhiji.dll`；`dotnet build tools/audit/zhiji_audit.csproj`；`dotnet run --no-build`；`python3 tools/audit/deadcode.py`；`python3 tools/audit/orphanloc.py`。
- 证据：`/home/firefly/zhiji-testenv-gpu/evidence/r72v1-3.3.115-final/`（`build.txt`、`audit.txt`、`deadcode.txt`、`orphanloc.txt`、`dll.txt`）。
- 关键行：`AUDIT cards=106 upFail=0`、`ART files=324`、`LOC entries=228 tips=310`、`HOOKS regs=109 hooks=109 failed=0`、`SETTINGS/MOTION ok=True`、`ASC goldSites=13 helperCalls=13 literal=0`、`CONTRACT ok`、`GUIDE keys=5/5 fallback=11111 masks=True defaults=True jmc4=True facts=True ok=True`、`NIGHTSTALL keys=11/11 events=170 options=3 gate=True flag=512 hosts=13 gold=75/56/42/20/15/11 pages=True dyn=True failHooks=True ok=True`、`LEGACY ok=True`、`POOL ok=True`、`DEADCODE publicMethods=302 dead=0`、`ORPHANLOC events keys=170 orphans=0 duplicates=0 allow=0`。
- dll：worktree `f64e8c3c27f1cab86979a0c4b725f587490f93ecccc928c5096225467d74b42c`（bin=pkg）；**main 重建 `a82b1a7d7f6cb8de2cc0a823259ef472fce5f98b4c40909b199cd29e1aa34c20`**（bin=pkg；main 证据 `evidence/r72v1-main-3.3.115/`，与 worktree 逐项一致）。

## 5. V2（GPU env `/home/firefly/zhiji-testenv-gpu`，独立脚本）

### 5.1 `tools/v2-guide.sh`（`ZHIJI_ROOT=/tmp/zhiji-115`）
- 场景（默认全跑）：`fresh`（旧 prefs 默认 on/0；① 在 turn start/可操作后触发并可见 `toast=1:1920x64@0,324`；②③④⑤ 各一次；mask=31；每 bit 恰一次）；`empty`（基础牌 `count only … def+1` 不触发 ②；非基础 `ZHIJI_BRACE` 空放 → ② trigger=empty-play；mask=3）；`queue`（FIFO 按触发序，4 条 fired/shown/hidden 各一次，shown/hidden 严格交替，mask=15，queue=0）；`vile`（guideOn=false 隔离：`t:viletoast` 立即显示 @0,140、4.5s 后隐藏，无 guide 干扰）；`overlap`（① 显示中 `t:viletoast` → `vile toast queued`；顺序 show1<queue<hide1<vileShow<hide1…<show2；①/② 各显示一次、fired 各一次、mask=3；不丢条不重发）；`off`（off 不弹不消耗位；`:on` 后补触发 ①②（mask=3）；运行时 `:off` 不触发 ③；`:on` 后 ③（mask=7）；`:reset` 后按条件重触发 ①②③（mask=7）；evolve → ④（mask=15）；prefs `"guide":15,"guideOn":true`）；`persist`（prefs guide=31/on：0 fired/0 toast、mask=31）；`autopending`（`t:auto:pending` 静默：reset+hunger:55 仍 mask=0/无新 toast；`:off` 后补触发 ①②③ mask=7）；`twocombat`（第一场 off+reset → `t:enc:SLIMES_WEAK@1` 第二场：新日志 `combat state reset (hp kept) guideReady=-1 sawEmpty=False`；setup 中 `t:guide:on`；断言 reset < turn start sync < fired bit=1 且其间无 fired；最终 mask=1）；`autoslay`（`t:autoslay` 0 fired/0 toast、prefs 未写 guide、`t:guide autoslay=True`；`t:asstop` → `cleared=True`、`t:guide autoslay=False`）；`nonzhiji`（`r36van-profile` 铁甲旧档：0 fired/0 toast/0 prefs saved；`t:` 分派在无玩家时跳过，故不查 `t:guide` 状态）。
- 证据：`/home/firefly/zhiji-testenv-gpu/evidence/guide-r71g8-3.3.115/`（`report.txt` + 各场景 `evidence/`）。
- 结果：最终轮 `guide-r71g10-3.3.115/` `v2-guide RESULT: PASS checks=145 fail=0`（main 最终 dll）；调试轮 r71g8（146 checks，2 处脚本期望已修）+ r71g9-fix 22/22（见 §7）。

### 5.2 `tools/v2-nightstall.sh`
- 场景：`gate`（纯函数/11 Loc/3 选项/force=True/选前 proceed 退出：不置位/不给金/不变血/不变牌）；`soup`（满血：heal 17 capped 139/139、gained=0、+20 金、动态页 `回复生命 0（139→139）；获得金币 +20（当前 243）。`、raw=577）；`souplow`（setph:60；`:fail:heal` → `heal fail -> rollback gold`、选项恢复、金/血不变、无 soup 日志；重试成功 heal 17 now=77/139 +20、动态页 `回复生命 17（60→77）…`、日志恰 1 条）；`spicy`（`:fail:cards` 第一张前失败；`:fail:cards2` 已加 1 张后失败 → `rollback cards removed=1/1`；重试成功 2 张不同、139→127、deck 12→14；`t:failmaxhp` 发牌成功后扣血失败 → `rollback cards removed=2/2`、选项恢复、不置位、无奖励日志；重试 127→116 只结算一次；采样至 4 张全出现、每对不相同、每步按 `ceil(当前max*8%)` 递减）；`maxhpafter`（`t:failmaxhpafter` 改后抛 → `night stall maxhp restore after exception: max=139 hp=139 (was 139/139)`、回滚 2 张、选项恢复、不置位、无奖励日志；重试 139→127、deck 14、日志 1 条）；`lowhp`（setph:1：加辣 hp=1/127；赊账 max 127→114、hp=1/114）；`credit`（4 件遗物不重复；逐次 `ceil(当前max*10%)`：139→125→112→100→90；第 5 次全拥有 90→81 + 75 金；动态页首行数值；金 223→298）；`creditfail`（`:failobtain:ALL` 遗物失败 → 恢复选项/不扣血/不置位、重试 139→125；`:failmaxhp` 已发遗物后扣血失败 → `rollback relic=ID ok=True`、`relics` 不含该 ID、恢复选项/不扣血/不置位；重试 125→112、credit 奖励日志 total=2）；`gold`（asc3：75→56、20→15；contract1：56/15；asc3+contract1：42/11；只喝汤治疗 15（125 max）；全部已拥有 + 金币缩放）；`hosts`（13 个 mod 专属宿主 `force=False` 且 `t:event` 真实事件非夜宵摊标题/选项；WoodCarvings→阴暗饭馆；RoundTeaParty/ShrineOfTheWarlord `force=True` 且 title=夜宵摊 options=3）；`oldsave`（A：flags=65 旧档 act1 触发一次 → 完成后 raw=577/旧位保留/force=False → proceed 到地图 → `savequit` 真实 Save & Quit→Continue → 重启 continue：raw=577/nightstall=True/force=False、再进 RoundTeaParty `force=False` 且非夜宵摊；B：`--no-flags` 老档 → 触发后 raw=512；C：act2 不触发、回 act1 可触发；D：UNBOUND_HEART（flags=1）→ nightEligible=False，红神之心旧优先级 force=True/title=红神之心；E：RED_GOD_HEART → act1 force=False；act2 RedFeast 旧优先级 force=True/title=红神余宴；F：RedHeartDone（flags=67）→ 排除）。
- 证据：`/home/firefly/zhiji-testenv-gpu/evidence/nightstall-r72n7-3.3.115/`。
- 结果：最终轮 `nightstall-r72n9-3.3.115/` `v2-nightstall RESULT: PASS checks=485 fail=0`（main 最终 dll）；调试轮 r72n7（444 checks，gold 变量/oldsave savequit 未写盘脚本问题已修）+ r72n8-fix 124/124（见 §7）。

### 5.3 回归
- 固定 regress **204**（GPU 单进程单会话，profile `r71reg115b-profile`←`r35reg-profile`）：**204/204 PASS**（`evidence/r71reg115b-3.3.115-regress.txt` + `r71reg115b-3.3.115-final/`）。
- `regress-brace`（`r71brace115`）：**20/20 PASS**（19 项 PASS + 汇总 PASS；与 3.3.114 `r71brace-3.3.114.txt` 19 项逐项同名 `diff` 为空，无漏项），`evidence/oldsave-brace-r71brace115-20261228-114506.txt` + 目录。
- 饥约 `wave12`（`r71w12c`）：**43/43 PASS**（`evidence/wave12-r71w12c-3.3.115/`）。

## 6. 复核修复对照（agent-47 B1–B8 + 追加项）

| 项 | 修复 | 证据（代码/测试） |
|---|---|---|
| B1 加辣部分失败 | `GrantSpicyCards` 原子化：逐张加、跟踪实例；失败（创建 null/throw/验证/`:fail:cards2`）`RemoveFromDeck` 回滚已加牌；V2 `spicy` deck 12→12→14、重试不重复/不多发 | `Events.cs` `GrantSpicyCards`/`RollbackCards`；`v2-nightstall.sh spicy` |
| B2 Vile 覆盖 guide | 统一队列（Vile 入队/优先显示，不覆盖）；`overlap` 场景验证顺序/次数 | `Visuals.cs`；`v2-guide.sh overlap` |
| B3 AutoSlay/AutoPlayPending/`t:asstop` | `Silent(Player)` 统一；`Fire/OnEvolve/Tick` 全走；`t:asstop` 清 `_autoslayer`；`t:auto:pending[:off]`（`AutoPlayHeld`）；`autopending`/`autoslay` 场景 | `Guide.cs`/`ModEntry.cs`/`State.cs`；`v2-guide.sh autopending,autoslay` |
| B4 结果页实际数值 | `Loc.Inject` 动态结果页（首行数值）+ 静态规则回退；V2 `t:event desc=` 断言 | `Events.cs`/`ModEntry.cs` `Loc.Inject`；`v2-nightstall.sh soup,souplow,spicy,credit` |
| B5 HP 失败/置位顺序 | 发奖→扣血/治疗→标志最后；`ApplyMaxHpLoss` 改前/改后注入均可回滚（改后恢复 max/current 再抛）；`spicy`/`maxhpafter`/`souplow`/`creditfail` 失败注入与重试只结算一次 | `Events.cs`；`v2-nightstall.sh` |
| B6 GUIDE.famine 文案 | 明确“（红神/寿衣/回落中免此项）；幼年≥75 仍 +2 搏动、-3 生命”（寿衣只免比例自伤）；V1 逐字断言 | `Guide.cs`/`ModEntry.cs`/`audit Program.cs` |
| B7 credit 脚本期望 | 逐次 `ceil(当前 max*10%)`：139→125→112→100→90→81；V2 动态断言 | `v2-nightstall.sh credit` |
| B8 覆盖缺口 | oldsave 改 `proceed`→`savequit`→Continue（不再 `t:forcesave`）；hosts 每宿主 `t:event` 真实事件非夜宵摊断言；`t:nightstall` 固定 RoundTeaParty 模型仅作纯函数门控（文档注明）；`overlap`/`t:auto`/`t:asstop`/`autopending` 已补 | `v2-nightstall.sh oldsave,hosts`；`v2-guide.sh` |
| 追加：改后 maxHP 异常 | `EvGuard.DebugFailMaxHpAfter`/`t:failmaxhpafter`/`InjectMaxHpFailAfter`；`ApplyMaxHpLoss` catch 恢复 max/current 再抛；`maxhpafter` 场景 | `Events.cs`/`ModEntry.cs`/`v2-nightstall.sh` |
| 追加：toast① 时序 | ①②③ 需“本回合可操作”（`Energy>0` 或 `GuideReadyTurn==turn`）；新战斗重置 `GuideReadyTurn=-1`/`GuideSawEmptyPlay=false`；V2 `fresh` 行号断言 + `twocombat` 两场边界 | `Guide.cs`/`ModEntry.cs`/`State.cs`；`v2-guide.sh fresh,twocombat` |
| 追加：Jmc 行序 | 显示名改「首局提示」；GUIDE audit 断言；文档/QA/V3 说明 | `SettingsBridge.cs`/`audit`；`agent-54 V3`（行序实测） |
| 追加：FIFO | guide 队列按触发顺序、一次一条；V2 `queue` 不写死序号 | `Visuals.cs`；`v2-guide.sh queue` |

## 7. 收口记录

### 7.1 主树合并与构建
- worktree 提交 `989a181` → cherry-pick 到 main：**`bdd432c`**（`feat: 3.3.115 内容提案 P0 第一课 + P1 夜宵摊…`；父 `5755e57` 仅 3.3.114 文档补记）；main 重建：**0 error / 0 warning**，`bin/zhiji.dll` = `pkg/zhiji/zhiji.dll` = **`a82b1a7d7f6cb8de2cc0a823259ef472fce5f98b4c40909b199cd29e1aa34c20`**。
- 主树 V1：`/home/firefly/zhiji-testenv-gpu/evidence/r72v1-main-3.3.115/`（`audit.txt`/`deadcode.txt`/`orphanloc.txt`/）：AUDIT 106/upFail0、ART 324、LOC 228、HOOKS 109/109、SETTINGS/MOTION/CONTRACT/LEGACY/POOL ok、GUIDE ok、NIGHTSTALL ok、ASC goldSites=13、DEADCODE 302/0、ORPHANLOC 170/0/0（与 worktree V1 逐项一致）。
- 后续提交：`c54f9fd`（V2 nightstall 脚本修正：补 `wait_log` helper、`:fail:cards2` 回滚日志实为 `removed=1/1`；产品代码/dll 不变）；文档回填提交见 main HEAD。

### 7.2 V2 最终轮（main 最终 dll `a82b1a7d…`）
- **guide**：`guide-r71g10-3.3.115/` → `v2-guide RESULT: PASS checks=145 fail=0`（全 11 场景：fresh/empty/queue/vile/overlap/off/persist/autopending/twocombat/autoslay/nonzhiji）。
- **nightstall**：`nightstall-r72n9-3.3.115/` → `v2-nightstall RESULT: PASS checks=485 fail=0`（全 12 场景：gate/soup/souplow/spicy/maxhpafter/lowhp/credit/creditfail/gold/hosts/oldsave）。
- 说明（调试轮，保留作记录）：`guide-r71g8-3.3.115/` 146 checks 仅 2 条脚本期望问题（twocombat 第二场可操作后实际 ①→② mask=3；autoslay `t:asstop` 后无玩家时 `t: no player` 不输出状态）→ 修正后 `guide-r71g9-fix/` 22/22 PASS；`nightstall-r72n7-3.3.115/` 444 checks 仅 2 条脚本问题（gold 误取 `t:runflags` 行而非 credit 日志行；oldsave A 事件房 `savequit` 未写盘）→ 修正（gold 取 credit 日志行；oldsave 改 `proceed`→地图→`t:forcesave` 写盘→`savequit`→Continue）后 `nightstall-r72n8-fix/` 124/124 PASS；另补 `wait_log` 在 nightstall 脚本中缺失（原 `:fail:cards2`/回滚/relic 回滚/restore 等待被跳过，已补并随最终轮实际断言）。

### 7.3 固定回归（main 最终 dll）
- **固定 regress 204**：`r71reg115b` → `regress: PASS -> evidence/r71reg115b-3.3.115-regress.txt`（**204/204 PASS**，0 FAIL；`evidence/r71reg115b-3.3.115-final/` 存档/日志；`settings` 断言含 `guideKey=吱咿 Zhiji.zhiji_guide_on guideInstalled=True` 通过）。
- **regress-brace**：`r71brace115` → **20/20 PASS**（19 项 PASS + 汇总 PASS；与 3.3.114 `r71brace-3.3.114.txt` 的 19 项检查逐项同名、无删减；`evidence/oldsave-brace-r71brace115-20261228-114506.txt` + 目录；旧档 BRACE 指纹门控保持：old `fingerprint=1` 迁移 7 张、new `fingerprint=0` 保留 1 张 BRACE）。
- **wave12**（饥约）：`r71w12c` → **43/43 PASS**；`evidence/wave12-r71w12c-3.3.115/`；goldasc（asc3+契约1）TeaMaster tear 67 / watch +33。

### 7.4 并行 e2e（已入主树）
- **报告**：`/home/firefly/zhiji-e2e/REPORT-3.3.115-20261228.md` → **34/34 CHECK PASS、0 Exception、无回归**；冻结快照 `/home/firefly/zhiji-e2e/zhiji-snapshot-3.3.115-final-20261228-1140`（11:39:43；HEAD `bdd432c`；dll `a82b1a7d…` 826,368 B；manifest 3.3.115）；证据目录 `/home/firefly/zhiji-e2e/evidence/e2e-20261228-1140/`（`guide-evidence.txt`、`checks.json` 34 项、`report.md`、`game.log` 等）。
- **P0 第一课纯鼠标实测**：新 profile（GuideOn 默认开、mask=0）真实触发 3 条一次性 toast（均 y=324、size 1920x64、自动隐藏、无残留）：
  - **#1 turn1**：shown 11:45:15.373 → hidden 11:45:28.873（主机高负载下约 13.5s，正常 4.5s+轮询延迟）；期间 11:45:27 真实鼠标 `DRAG play1 middle->enemy` → `PLAYED … PULSE_AID` 成功（**toast 可见时拖牌成功、不吞点击**）；
  - **#2 hunger>0**：shown 11:47:49.500 → hidden 11:47:55.429；无点击阻断；
  - **#5 reward-screen**：shown 11:54:26.791 → hidden 11:54:32.595；随后奖励页鼠标选牌 `CARD.NOURISH`、金币 +12 成功。
  - 掩码按 1→3→19 持久化（bits=1/2/16），本 profile 不重复；Jmc `settings push jmc guide label=开 ok=True`、`guideKey=吱咿 Zhiji.zhiji_guide_on guideOptions=开/关`。
  - **#3（饥饿≥50）/ #4（首次 Evolve）短局未到达，未作结论**——分别由 V2 `guide-r71g10`（③）、`t:evolve`/V2 与 V3 覆盖；**P1 夜宵摊 Act1 短路径未触发**（无 nightstall 日志；由 V2 `nightstall-r72n9` 与 V3 覆盖）。
- **其他**：默认饥约 0（contract snapshot level=0 label=关）；`Can't add child`/`already has a parent`/`Exception`/`patch fail` 均 0（`Invalid Task ID`=2 已知启动预载+Save/Quit）；与 3.3.114 逐项一致无回归。

### 7.5 未闭环/并行
- **V3 / 16:10 / 非吱咿 / 失败注入 / oldsave 全量**：**已完成（agent-54，见 §7.6）**——1080p/16:10 的 guide·jmc·ns、nsfail 35/35、nsold 六案、restart 13/13、非吱咿 26/26，全部 PASS（dll `a82b1a7d…`）；工具 `tools/v3-content2-115.py` 已入库。
- **并行 e2e**：已入主树（§7.4 / 审计 R61-06）——**34/34 PASS**；**最终旧档** oldsave-qa 全量已闭（见下 / 审计 R61-08）；**RC/安装冒烟/门禁清单** release-packager 同步中。
- **并行 oldsave-qa 全量（16c 已闭）**：`/home/firefly/zhiji-oldsave-qa/evidence-3.3.115/REPORT.md`（dll `a82b1a7d…`；18 份干净运行日志 `Exception=0`、`patch fail=0`、`freed=0`、`duplicate=0`、`migrate fail=0`，仅启动 `Invalid Task ID` 13 条噪声）：
  - **标准三项 PASS**：oldsave-regress（nofl/fl `cards=6 bags=1`；`force hatch cache=True` 进 EventRoom；fl `backfilled HatchRefused` `backfill=1`）、铁甲旧档两轮（`legacy migrate skip non-zhiji`、`dumpdeck n=11` 无 `ZHIJI_*`、BRACE 保留、save 无 ZHIJI、进 CombatRoom）、BRACE（`cards=7 bags=1`、`BRACE→ZHIJI_BRACE`、`t:legacy total=13 oldBrace=0`）。
  - **旧 flags 4 例 48 PASS / 0 FAIL**（A=65 `late=True`/`force=False` 保留；B=193→33 `lateRepair=1/backfill=1`、`refused=True`/`force=True`；C=97 保留；D=3+UNBOUND_HEART 优先级）；**全旧位 0..8 探针 19 PASS / 0 FAIL**（flags=**511** + UNBOUND_HEART + RED_GOD_HEART → `backfill=0 lateRepair=0 heartRepair=0`）。
  - **contract / prefs / guide 干净复跑 22 + 7 PASS**：旧 prefs 缺 contract/guide/guideOn 键 → `prefs loaded … contract=0/1 guide=on guideMask=0`、入局 `t:guide on=True mask=0 bits=00000 keys=5/5`；损坏 prefs -3/99 → `contract=0/5`（3.3.110 修复仍在）、`guide=on guideMask=0`；`guideOn=false` → `guide=off`、菜单/入局 guide fired/toast 均 0（不误触）；首跑菜单 `t:guide` 探针为测试台限制（菜单只记录 `t:guide start … inProgress=False` 不处理正文），移除菜单断言后复跑 22/0、7/0。
  - **O-80 19 PASS / 0 FAIL**：old `CARD.BRACE→ZHIJI_BRACE`×1（`done cards=7 bags=1`、`oldBrace=0`）；new `kept CARD.BRACE as vanilla`×1（`done cards=0 bags=1`、`oldBrace=1 nonZhiji=1`）；与 agent-47 GPU regress-brace 20/20 独立一致。
  - **NightStall A/B/C 43 PASS / 0 FAIL**：A flags=65 → act1 `force=True` → 夜宵摊 → 只喝汤（heal 17 capped、+20 金）→ `raw=577`（旧位 seen/late 保留+512）→ Save&Quit→Continue 后 `raw=577 nightstall=True`；B `--no-flags` → 完成后 `raw=512`；C flags=65 act2 → `force=False`、回 act1 `nightEligible=True force=True`（act2 不触发、回 act1 可触发）。
  - **限制（已记录）**：NightStall 为官方 A/B/C 裁剪，D/E/F（失控之心/红神之心/RedHeartDone）未纳入本轮（V2 `nightstall-r72n9` 已覆盖 D/E/F）；A 初始日志被同会话 reload 覆盖（保 report 断言+reload 日志）；oldsave-regress 用仅超时放宽 900s 的冻结副本；O-80 合成样本、未自然新局；未重跑 V2（3.3.115 新内容由 V1/V2/agent-54 覆盖）。
  - **16c 旧档全量已闭**；**V3/16:10/非吱咿/失败注入/oldsave 全量已闭（§7.6，agent-54，PASS）**；**FTUE 3.3.115 v2 已 PASS（lead 2026-12-28 明确接受，带证据缺口/既有已知限制；§7.7）**；**16d CLOSED、3.3.115 FINAL-READY（本地，不发布）**；RC 由 release-packager 同步。
- e2e / 旧档 / V3 已闭；**FTUE v2 PASS（lead 接受，带限制；§7.7）→ 16d CLOSED、3.3.115 FINAL-READY（本地，不发布）**；RC/安装包定稿由 release-packager/lead 同步；**未 push/tag/Release**。
- 残余：`ApplyMaxHpLoss` 若在 `SetMaxHpInternal/SetCurrentHpInternal` 已部分生效后异常，现由函数内 catch 恢复 max/current 再抛（`t:failmaxhpafter` + `maxhpafter` V2 已覆盖）；若恢复本身失败会记录 `night stall maxhp restore fail …` 并继续抛异常（调用方仍回滚奖励/恢复选项；极端情况下 max 可能未完全恢复——已最尽力，标注残余）。
- 月近 99% 停手保存证据（本轮证据均已落盘于 `/home/firefly/zhiji-testenv-gpu/evidence/` 与 main 提交）。

### 7.6 V3 / 16:10 / 非吱咿 / 失败注入 / oldsave 全量（agent-54，已完成）

- 状态：**PASS**。环境：私有 env（`/home/firefly/zhiji-testenv-1610`，1080p/16:10 各用独立 profile；不占共享 env/GPU），快照 `/home/firefly/zhiji-qa-115-final`（main `pkg/zhiji`，version 3.3.115，dll `a82b1a7d7f6cb8de2cc0a823259ef472fce5f98b4c40909b199cd29e1aa34c20`）；工具 `tools/v3-content2-115.py`（本次入库；接口/坐标/中间发现见 `/tmp/a54-115-qa/QA-3.3.115-独立抽查-计划.md`）；证据 `/home/firefly/zhiji-testenv/evidence/a54-final-*`（含 report.txt 与截图）及 WIP `a54-wip*`。
- **1080p**（真实鼠标；私有 env）：
  - **guide `--second-run`**：`a54-final-guide-3.3.115-1080p-v4`，**48/48 PASS**。toast① 在 `turn start sync` 后且玩家可操作时出现（`t:uistate toast=1:1920x64@0,324`），几何 y=324..388 vs HUD 130..290、意图 top 470 不重叠，HUD 白字掩码 xor≤2；5 条各 1 次、文案逐字、FIFO（触发序=显示序，本轮 2,4,8）、⑤ 奖励屏可见、mask=31 bits=11111 keys=5/5 queue=0、prefs guide=31/guideOn=true、0 异常；第二局（`savequit`→主菜单有存档→`press:放弃`→弹窗「不了/好的」→`press:好的`→`press:单人`→`press:标准模式`→选人页→新局→首战 T1）无新 fired（仍 5）、mask 仍 31、无 toast、0 异常。截图见同目录 `G1080-01-toast1-1080.png`、`G1080-05-toast5-reward-1080.png` 等。
  - **jmc**：`a54-final-jmc-3.3.115-1080p`，**21/21 PASS**。4 项注册（`settings bridge installed … guideKey=吱咿 Zhiji.zhiji_guide_on`、`guideInstalled=True`、`settings push jmc guide label=开 ok=True`）；行序 **变身演出/角色动态/饥约/首局提示**（行中心 692/774/856/938，截图 `J1080-03-modsettings-collapsed.png`）；关→`guide on=False source=jmc`+prefs guideOn=false；开→guideOn=true；再关→false；关后新局 T1 无 `guide fired`/无 toast、`t:guide on=False mask=0`、0 异常。
  - **ns**：`a54-final-ns-3.3.115-1080p-v2`，**60/60 PASS**（覆盖同 16:10；全有 4 遗物→75 金由 V2 `gold` 覆盖——V3 默认跳过：`relic:vile_purse`/`blood_nail` 调试命令需战斗态，非战斗态只加到 2 件）。
  - **nsfail**：`a54-final-nsfail-3.3.115-1080p-v2`，**35/35 PASS**：`:fail:cards`(step1) 与 `:fail:cards2`(step2；**rollback cards removed=1/1**、deck 恢复 12) → 恢复 3 选项/不置位/不变血金牌/无奖励、重试成功；`t:failmaxhp` 加辣（`injected maxhp fail` + `rollback cards removed=2/2`）；`t:failmaxhpafter`（`night stall maxhp restore after exception: max=121 hp=121 (was 121/121)` + `removed=2/2`）；`t:failobtain:ALL`（赊账恢复/无位/无金变）；`t:failmaxhp` 赊账（`rollback relic=<ID> ok=True`、回滚遗物不在 `relics`）；`:fail:heal`（`soup heal fail -> rollback gold`）；各失败后不置位/不变血金/无奖励、重试只结算一次；0 exception/patch fail/zhiji fail/节点错（预期注入 `fail` 日志由 err_scan 白名单排除、白名单外 0）。
  - **restart**：`a54-final-restart-3.3.115-1080p`，**13/13 PASS**：prefs guide=31 重启→新局首战 T1 无 fired/无 toast、mask 仍 31、0 异常。
  - **nsold 六案**（真实 Save & Quit：结果页 `proceed`→地图语境 `t:forcesave`→`savequit`→重启→Continue；`savequit` 本身只回主菜单不写盘，事件房内不 forcesave）：
    - act1（flags=65）：`a54-final-nsold-act1-3.3.115-1080p` **21/21 PASS**——raw 65→577、旧位保留、重载 MapRoom `raw=577 nightstall=True nightEligible=False`、`t:nightstall night=True force=False`、再进 RoundTeaParty `force=False`（标题「圆桌茶会」，不再强制）、0 异常。
    - act2（flags=65）：`a54-final-nsold-act2-3.3.115-1080p` **9/9 PASS**——act2 `nightEligible=False force=False`、RoundTeaParty 不被强制；切回 act1 `force=True`。
    - hasheart（flags=1+UNBOUND_HEART）：`a54-final-nsold-hasheart-3.3.115-1080p` **7/7 PASS**——`nightEligible=False redHeartEligible=True`；`t:evm:RoundTeaParty force=True` 标题「红神之心」options [接过心脏|剖开胸腔|关上门]、非夜宵摊。
    - noflags（无 flags 属性档）：`a54-final-nsold-noflags-3.3.115-1080p-v2` **19/19 PASS**（首跑 `…-noflags-…` 19/20 的唯一 FAIL 为脚本对无属性档断言 `seen/late=True`，已修并复跑全绿）。raw 0→512；真实 Save&Quit→Continue 载入 MapRoom `raw=512 nightstall=True nightEligible=False`、RoundTeaParty 不被强制、0 异常。
    - hasredheart（flags=65+RED_GOD_HEART）：`a54-final-nsold-hasredheart-3.3.115-1080p-v2` **8/8 PASS**（首跑 `…-hasredheart-…` 7/8 的唯一 FAIL 为脚本把 bool `redheart` 与字符串比较，已修并复跑全绿）。act1 `nightEligible=False hasRedGodHeart=True`、`t:nightstall force=False redheart=True`；切 act2→`t:evm:RoundTeaParty force=True` 标题「红神余宴」options [留下旧牌|留下血肉|什么也不留]、非夜宵摊。
    - reddone（flags=67）：`a54-final-nsold-reddone-3.3.115-1080p-v2` **6/6 PASS**（首跑 `…-reddone-…` 5/6 的唯一 FAIL 为 `t:runflags` 无 `redDone` 字段，已改由 `t:nightstall redDone=True` 断言、runflags `redheart=True`，复跑全绿）。`nightEligible=False`、`t:nightstall force=False redDone=True`、0 异常。
- **16:10（1920×1200，`--res 1610`，私有 env）**：
  - guide：`a54-final-guide-3.3.115-1610p`，**35/35 PASS**：toast① y=360..424（0.30H），HUD 120..230、意图 top 520 不重叠，HUD 白字 xor=0；5 条/队列/⑤/mask=31/prefs/0 异常。
  - jmc：`a54-final-jmc-3.3.115-1610p`，**21/21 PASS**：行序同上；折叠 JmcModLib 后 4 行中心 692/774/856/938（与 1080p 相同，无需滚动）；关/开/再关、prefs、关后新局 T1 无 fired/无 toast/`t:guide on=False mask=0`、0 异常。
  - ns：`a54-final-ns-3.3.115-1610p-v2`，**60/60 PASS**（强制/3 分支动态结果页/act2·act0/WoodCarvings·TeaMaster 排除/ShrineOfTheWarlord 强制/UnboundHeart 排除/0 异常）。
  - 16:10 备注（非产品缺陷）：新号主菜单「设置」= (780,917)（文本行中心：单人 817/多人 867/设置 917/退出 967）；模组设置 tab y=115 需窗口偏移 (-620,0)；首次渲染可能为 16:9 letterbox（内容 1728×1080 居中），先移动一次窗口重排，否则首个真实鼠标点击按 letterbox 坐标命中。
- **非吱咿**：`tools/v3-nonzhiji.py`（final 快照）`a54-final-nonzhiji-3.3.115-1080p` **26/26 PASS**：铁甲真实新局 n=10（无 ZHIJI_*）、无 contract snapshot、`t:contract` 仅 5/5（无 run=）、战斗无 contract enemy hp、无吱咿 overlay/spine 隐藏、存档 IRONCLAD 无 ZHIJI_*/FleshStilts、0 异常；日志 **0** `guide fired`/`guide toast shown`/`night stall`/`t:nightstall`/`NightStall`，prefs 保持 `guide:0,guideOn:true`（0 触发/0 改写）。
- **Jmc 实际行序**：**变身演出 / 角色动态 / 饥约 / 首局提示**（与预期一致；JmcModLib 按显示名 Unicode 升序：变 53D8 < 角 89D2 < 饥 9965 < 首 9996）。
- **失败注入**：见 nsfail（35/35；`:fail:cards2` 回滚日志为 `removed=1/1`，V2 已按 `c54f9fd` 修正为同一口径）。
- **0 Exception**：所有最终会话 `exception / patch_fail / zhiji_fail / cant_add_child / already_has_parent / ncard_already_freed / duplicate_card` 均 0（`invalid_task_id`/`error_line` 仅为引擎启动/读档噪声，与 3.3.111–114 基线一致）。
- 未在本轮重跑：V2 全量（由 agent-51 `guide-r71g10` 145/145、`nightstall-r72n9` 485/485、regress 204/204、brace 20/20、wave12 43/43 覆盖）；全有 4 遗物→75 金由 V2 `gold` 覆盖。
- 说明：V3 独立跑期间发现并即时反馈给 lead/agent-51 的 WIP 问题（toast① 在开场动画期耗尽 4.5s、Jmc 行序/显示名、`:fail:cards2` 回滚期望 1/2 vs 实际 1/1）均已修复并复验；本轮最终以 main `a82b1a7d…` 复跑通过。
- **未跑/遗留**：FTUE 由 qa-runner v2 补跑并 PASS（lead 接受，带限制；§7.7/R61-09）；V3 未重跑 V2 全量（见上，agent-51 已跑）；全有 4 遗物→75 金 V3 未跑（V2 `gold` 覆盖）；安装冒烟/RC 打包由 release-packager/lead 另行；本轮未 commit 工具/报告之外的文件，不改 src/版本/art，不 push/tag/Release。
- 本轮 V3 证据索引：1080p guide `a54-final-guide-3.3.115-1080p-v4`(48/48)、`-v3`(46/48，2 项已修脚本断言)、`-v2`(主流程 PASS，second-run 旧路径)、`a54-final-secondrun-3.3.115-1080p`(探针)；1080p jmc `a54-final-jmc-3.3.115-1080p`(21/21)；1080p ns `a54-final-ns-3.3.115-1080p-v2`(60/60)；1080p nsfail `a54-final-nsfail-3.3.115-1080p-v2`(35/35)；restart `a54-final-restart-3.3.115-1080p`(13/13)；nsold `a54-final-nsold-{act1,act2,hasheart}-3.3.115-1080p` 与 `…-{noflags,hasredheart,reddone}-3.3.115-1080p-v2`；16:10 guide `a54-final-guide-3.3.115-1610p`(35/35)、jmc `a54-final-jmc-3.3.115-1610p`(21/21)、ns `a54-final-ns-3.3.115-1610p-v2`(60/60)；非吱咿 `a54-final-nonzhiji-3.3.115-1080p`(26/26)；WIP 预验证 `a54-wip*`。

### 7.7 最终 FTUE / 首局第一课（并行 qa-runner v2；lead 接受）
- **证据**：`/home/firefly/zhiji-qa-runner/evidence-3.3.115-ftue-v2/`（`README.md` + 截图 `g115v2-*.png` + `logs/`）；qa-runner `QA报告-20261226.md` **§16**；run `qa-115-ftue-v2`（唯一会话，已 stop）；`mod-ready` 副本（`enable_ftues=True`、`ftue=[]`、无角色数据/run/`zhiji_prefs.json`）、Seed `0JS1WAZ1079N`、Asc 0、1080p zhs、真实鼠标；dll `a82b1a7d…`；开始 HEAD `02ae380`、收尾 `1044cda`（均 docs-only，dll/版本未变）。
- **首局流程 PASS**：新档主菜单→单人→标准→吱咿→进阶 FTUE→Embark→“不了”→地图→首战小啃兽 44/44→手牌 5 张→真实鼠标拖【驱力】（敌 42/44、饥饿 1/100）→`t:endcombat`→奖励 14 金+能量药水+卡牌→返回地图；未黑屏/未超时；首局 0 `Exception`。
- **P0 五条 toast（各 1 次）**：初始 `on=True mask=0 bits=00000`；最终 `on=True mask=31 bits=11111 queue=0`，prefs `guide=31, guideOn=true`。① `bit=1 trigger=turn1` 自然（首战可操作 T1）；② `bit=2 trigger=hunger>0` 自然（真实鼠标出【驱力】后首次饥饿）；③ `bit=4 trigger=hunger>=50`（调试 `hunger:50`）；④ `bit=8 trigger=evolve`（调试 `evolve`）；⑤ `bit=16 trigger=reward-screen` 自然到达（奖励屏；首战用 `t:endcombat` 推进）。①④⑤ 长文案单行完整显示于 `pos=0,324 size=1920x64`，无缺字/裁切/溢出，不遮挡 HUD/手牌/按钮。
- **不重复**：地图 `保存并退出`→主菜单 `继续游戏`（日志 `Continuing Standard run with character: CHARACTER.ZHIJI`）→ `guide fired` 5→5（0 新增）、无新 toast、`t:guide mask=31`。
- **Jmc 第 4 项**：行序 变身演出/角色动态/饥约/**首局提示**（`g115v2-23-modsettings-scrolled.png`）；`zhiji_guide_on=开`；下拉可打开但仅露 1.5 行、未成功选「关」（既有 O-82；agent-54 V3 jmc 21/21 覆盖切换）。
- **证据缺口 → 覆盖映射（lead 明确接受，带限制）**：②③无 toast 显示帧 → V3 `G1080-seq1/2/3` + 16:10 guide 35/35 覆盖；Jmc 关选项 1.5 行 = 既有 **O-82**（V3 jmc 21/21 覆盖）；进程级重启未做（唯一会话约束）→ V3 restart 13/13 覆盖；P0 五条未逐条做显示窗口内点击 → e2e #1 可见期间真实鼠标拖牌 `PLAYED PULSE_AID` 成功 + 共享 toast `t:viletoast` 显示期间点击“跳过”成功（`g115v2-27-vile-toast-click.png`）+ 代码 `_toastLabel.MouseFilter=Ignore` 覆盖。
- **附带观察（既有、非 3.3.115 回归；lead 已核对）**：Save&Quit→Continue 落于 FinishedCombat 奖励屏而非地图 = 既有保存边界（`纯鼠标短局-E2E` 新发现2 / `实现参数.md` §274.1）；奖励屏/暂停/设置背景显示铁甲战士立绘 = 既有非战斗房间隐藏玩家立绘显示原版铁甲（`实现参数.md` §57）。
- **结论**：**FTUE v2 PASS（lead 2026-12-28 明确接受作为 16d 的 FTUE 通过，带上述证据缺口/既有已知限制）**；**16d CLOSED、3.3.115 FINAL-READY（本地，不发布）**；未 push/tag/Release。

## 8. 已知限制 / 残余 / 后续

- `t:evolve`/`evolve` 调试 Evolve 会触发并消耗 ④（真实卡牌路径相同）；`t:rare` 不打开奖励屏不触发 ⑤（V2 未专门断言，代码路径无 RewardScreen）。
- `t:guide` 状态与 `t:nightstall` 等通用 `t:` 命令在无玩家（主菜单/非吱咿）时走 `t: no player`、不输出状态（引擎 DebugPlayer 为空）——非吱咿不触发已由 0 fired/toast/prefs 断言覆盖。
- `t:guide:reset` 后若 Turn1/饥饿条件仍满足，会按触发条件重新置位/重放（V2 已按此断言；文档写明）。
- V2 `fresh` 中 ① 可操作后显示由 `t:uistate toast=1` 与 `turn start sync` 行序证明；真实视觉持续时长以 agent-54 V3 1080p/16:10 截图为准。
- Jmc 行序以显示名 Unicode 升序：已改「首局提示」→ 预期 变身演出/角色动态/饥约/首局提示；agent-54 V3 实测若仍异序，按 lead 指示报 lead 并文档接受。
- `NightStall` 复用 `event_red_heart` 美术（无新 art）；事件房结果页动态文本依赖 `LocManager.GetTable("events")`，注入失败退回静态规则页（仍含规则/缩放说明）。
