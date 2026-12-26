# tools/audit — 吱咿 Zhiji 反射/静态审计

从 3.3.61 起，原先散落在 `/tmp/zhiji_verify` 的反射审计工程迁入本目录，成为可重复执行的 V1 审计工具。

## 覆盖内容

- **卡牌（106 个 `ZhijiCard`，3.3.90）**：标题/描述缺失、`{占位符}` 未定义变量、重名卡；**升级审计覆盖全部可升级卡**（3.3.69 起不只带有变量卡）：对每张 `MaxUpgradeLevel>0` 的卡调用 `OnUpgrade`，比较 `DynamicVars` 值是否变化或基础费用是否 >0（canonical 模型的 `EnergyCost.UpgradeBy` 因 `AssertMutable` 不会真正降费，真实费用由 V2 `t:upaudit` 验证）；无任何变量变化且基础费用为 0 → `upNoop`（纳入失败条件）；`MaxUpgradeLevel<=0` 的卡计入 `notUpgradable`（当前 `CHILDHOOD_END`/`HUNGER_FEAST`，0 费且升级原本是空操作）；无变量可升级卡的卡面必须写明“升级”（`upTextMissing`，纳入失败条件）。
  当前 `AUDIT cards=106 missingTitle=0 missingDesc=0 missingVar=0 noVars=9 notUpgradable=2 upTested=104 upFail=0 upNoop=0 upTextMissing=0`；`NOVARS` 列出 9 张无变量卡（其中 7 张可升级、均为降费升级，`CHILDHOOD_END`/`HUNGER_FEAST` 不可升级）。3.3.86 起含两张自有基础牌 `ZHIJI_STRIKE`/`ZHIJI_DEFEND`（Basic + Strike/Defend 标签，升级 +3）。
- **升级卡图互审**：调用运行时同一个 `Zhiji.CharPatches.ArtCandidates(id, upgraded)`，对照 `pkg/zhiji/art` 中是否存在基础图和 `_up` 图；`baseOwn/upOwn` 为自带图，`*Fallback` 为借用 alias/通用图。
- **遗物图标互审（3.3.64 起）**：`RELICART` 行——对每个 `RelicModel` 调用运行时 `CharPatches.RelicIconKey`，检查映射 key 的本地小图是否存在、是否有 `_big` 大图（没有 `_big` 时详情页回退小图）；`missing` 是真正缺图。
- **药水（3.3.90 起）**：`POTION` 行——`Build("potions")` 的 title/description 齐全、描述 `{占位符}` ⊆ `DynamicVars.Keys`、`ZhijiPotion.IconName` 对应本地 `potion_*.png` 存在、`ZhijiPotionPool` 类型存在、标题不重复；当前 `POTION potions=4 missingTitle=0 missingDesc=0 missingVar=0 iconsMissing=0 poolType=True rarities=Common:2,Rare:1,Uncommon:1`（池成员/选项/随机生成由 V2 `t:potion` 验证）。
- **文案覆盖**：`Loc.Build("cards")` 的条目数、内联“机制说明：”残留；**3.3.87（O-70）起**改为校验 `Loc.MechanicTips`（16 条关键词：term/titleKey/text 必填且 titleKey 在 cards 表、icon 若给出须有本地图）与 `Loc.MechanicTipsForCard`（与运行时同口径：卡名+描述命中，notes=有词条的卡数、tips=卡面关键词总命中数）；遗物 31 个的 Loc 描述与 **flavor**（3.3.68 起；原版遗物详情页读 `{id}.flavor`，缺失会在运行期抛 KeyNotFound 并中断渲染）、能力 27 个的 Loc 描述缺失；`potions` 表由 POTION 段单列。当前 `LOC entries=228 inline=0 notes=100 tips=136 keywords=16 tipsBad=0`（3.3.99 均形态【收获】描述新增「攻防计数之和」→ 收获多命中【攻防计数】词条；3.3.98 新增【失控】引用为 tips 135）。
- **ID 冲突（3.3.66 起；3.3.90 加药水）**：`IDCONFLICT` 行——反射 `sts2.dll` 里原版 `CardModel`/`RelicModel`/`PowerModel`/`PotionModel` 子类的 `Id.Entry`（不依赖 `ModelDb` 初始化；实例化失败的类型跳过），与吱咿 106 卡/31 遗物/27 能力/4 药水比较；`refs` 行报告对照规模（当前 cards=725 relics=316 powers=322 potions=69），`conflicts=0` 为通过。
- **Harmony 钩子参数名漂移（3.3.92 起；红队 P1；3.3.96 O-79 收尾）**：`HOOKS` 行——扫描 `src/ModEntry.cs` 里所有 `TryPatch*`
  注册（含 `cm` 局部变量与 `DinerEvent.Hijacked` 等事件常量解析），反射目标方法与 `ZhijiPatcher` 里的钩子方法，
  要求钩子的每个非特殊参数（不以 `__`/`___` 开头）都能在目标方法（或任一重载）的参数名中找到；当前
  `HOOKS regs=106 resolved=106 hooks=106 failed=0 skipped=0 inline=11 contracts=2 uncounted=0`（3.3.98 起地图标记/主菜单也走 `PatchCounted`；3.3.99 未新增补丁）。v0.115.0 的 `SelectCharacter` 删掉
  `characterModel` 参数后旧钩子正是因此静默失效。
  - `inline=`：`PatchCounted(` 调用点数（3.3.96 起内联/动态 `harmony.Patch` 统一入口；运行时每个实际 patch 计入启动 `hooks ok/fail`，3.3.98 为 11 个调用点 → 15 个实际 patch；动态发现循环另有期望命中数，不足会 `HookFail`）。
  - `contracts=`：反射契约数（`EventModel.SetEventFinished(LocString)`、`SetEventState(LocString, IEnumerable<EventOption>)`；运行时 `CheckReflectionContracts` 同口径，计入 `hooks`）。
  - `uncounted=`：用大括号匹配提取 `TryPatch*`/`TryAddFinalizer`/`PatchCounted` 方法体，任何出现在这些 helper 之外的 `<实例>.Patch(`（3.3.98 起扫描所有实例，不再只认 `harmony.Patch`）都会让 V1 失败（并在 `failed=` 里给出 `uncounted:<callee>.Patch@lineN`）。如新增补丁请走 `TryPatch*` 或 `PatchCounted`。
- 输出 `AUDIT` / `NOVARS` / `NOTUPGRADABLE` / `UPNOOP` / `UPNOTEXT` / `ART` / `RELICART` / `POTION` / `LOC` / `COVER` / `COUNTS` / `IDCONFLICT` / `HOOKS` / `DUP` 行，退出码在存在缺标题/描述/占位符/升级失败/`upNoop`/`upTextMissing`/重名/ID 冲突/钩子漂移时为 1。
- **离线运行注意（3.3.69）**：本工具无 Godot 引擎，`Zhiji.ZLog.W` 内部的 `Godot.GD.Print` 会原生段错误；`Main` 开头已置 `Zhiji.ZLog.Muted = true`（`ZLog` 的测试开关，游戏内默认 false），因此可安全调用 `OnUpgrade` 的降费日志分支。

## 前置

- 已构建 `bin/zhiji.dll`（`/home/firefly/dotnet9/dotnet build zhiji.csproj`）。
- `refs/` 下存在 `sts2.dll`、`GodotSharp.dll`、`0Harmony.dll`（均 gitignore）以及从游戏目录复制来的
  `System.IO.Hashing.dll`（`<游戏>/data_sts2_linuxbsd_x86_64/System.IO.Hashing.dll`；工具在无 Godot 引擎
  的进程里加载模型程序集时需要它，不入库）。换机器时按此自行补齐。

## 用法

```bash
cd /home/firefly/zhiji-project
/home/firefly/dotnet9/dotnet run --project tools/audit -c Release
# 详细输出（每张卡的标题/描述/卡图状态）：
/home/firefly/dotnet9/dotnet run --project tools/audit -c Release -- --verbose
# 指定美术目录 / 列出所有缺少自有 _up 图的卡（生成升级图脚本用）：
/home/firefly/dotnet9/dotnet run --project tools/audit -c Release -- --art=/path/to/art --ignore-up
```

## 与 3.3.61 卡图脚本的关系

`tools/art/make-up-art.sh` 调用本工具（`--ignore-up`）取得缺少 `_up` 的卡清单，再用 ImageMagick 从基础图
生成金色调升级图。升级图是本地美术资源，**不提交 git**；脚本只进仓库，改动范围记录在
`docs/优化/美术UI.md`。

## 死补丁/死方法检查（3.3.82 起；3.3.84 扩展私有方法）

`tools/audit/deadcode.py` 是独立的离线 V1 检查（不加载游戏程序集）：扫描 `src/ModEntry.cs` 中
`ZhijiPatcher` 的 `public static` 方法，在去掉 C# 注释后的 `src/*.cs` 里统计名字出现次数；
只出现 1 次（即只有声明、没有任何注册/调用，包括被注释掉的注册）就报告为死方法，退出码 1。
它专门防 3.3.80 修复过的同类缺陷：`RedHeartOptionsPrefix` 写了实现但从未注册，编译器不会报错，
玩家侧则表现为事件永远不替换宿主选项。

```bash
python3 tools/audit/deadcode.py
# DEADCODE publicHooks=148 dead=0
# DEADCODE privateMethods=161 dead=0
```

新增 Harmony 钩子后请同时跑本检查；确需保留但暂不注册的 API 不应以 `public static` 形式留在
`ZhijiPatcher`（改为私有/移出或加显式说明并在脚本里维护白名单，当前无需白名单）。

3.3.84 起追加第二轮扫描：`src/*.cs` 中以 4 空格缩进的顶层 `class` 切块，匹配 8 空格成员缩进的
**非 public 方法**声明，统计裸名在该类块内出现次数；只出现 1 次（只有声明）即报告。
这覆盖了 3.3.82 的 public 钩子检查看不到的私有死代码（3.3.84 清理了 `DinerEvent.Buy`/`GiveCard`、
`BloodGiftEvent.Offer`、`ZhijiPatcher.TryPatchAllOverloads`/`AutoProceedEvent`/`ShowHint`/
`ApplyEventPortrait`/`HasRelic`）。Harmony 反射名 `TargetMethod`/`Prefix`/`Postfix`/`Transpiler`/
`Finalizer`/`Prepare`/`Cleanup` 因为由反射按名调用，列入白名单。当前 `privateMethods=156 dead=0`（3.3.87 删除 `Loc.MechanicNote` 后减少）。

## 机制词条悬停（3.3.87 起，O-70）

`ZhijiCard.ExtraHoverTips` 不再返回一条「机制说明」长文本，而是对卡名/描述里命中的每个
`Loc.MechanicTips` 关键词各生成一条 `HoverTip`（标题来自 `cards` 表的 `mechanic_*.title`，图标来自
`pkg/zhiji/art` 的本地文件，可为 null）；原生 易伤/虚弱/力量 另由 `HoverTipFactory.FromPower<...>`
提供（标题随游戏语言，当前英文环境为 Vulnerable/Weak/Strength）。`tools/audit` 的 `LOC` 行因此
同时检查“词条表完整”与“每张卡命中数”，V2 用 `t:tips:<ID>` 与 `tools/v2.sh regress` 的 13 条
`tips_*`/`desc_pulseaid` 断言做行为回归。

## 孤立 Loc 键检查（3.3.85 起，`tools/audit/orphanloc.py`）

`Zhiji.Loc.Build("events")` 是手写字典；事件重做/迁移后旧选项文案可能留在字典里但没有任何代码引用
（3.3.85 清理的饭馆 19 个 `DARK_DINER` 旧键就是这类：`pages.DONE.description`、`options.NEXT.*`、
8 组 `options.BUY_*.title/description`）。`deadcode.py` 只看方法，看不到 Loc 孤键。

```bash
python3 tools/audit/orphanloc.py
# ORPHANLOC events keys=151 orphans=0 duplicates=0 allow=0
python3 tools/audit/orphanloc.py --root /tmp/orphan-head   # 对照旧树（实测 keys=170 orphans=19）
python3 tools/audit/orphanloc.py --list                    # 列出每个 events 键的引用次数
```

规则：取 `src/ModEntry.cs` 中 `case "events":` 到 `case "cards":` 的字典块；去掉 C# `//`、`/* */` 注释后，
在 `src/*.cs` 中除定义行之外统计键字符串字面量出现次数；0 次（不在 `ALLOW`）即孤立，同表重复键也算失败，退出码 1。
`events` 表没有 cards/relics/powers 那种“按模型 Id 自动查找”的引擎约定；若将来有字符串拼接生成的 key，
在脚本 `ALLOW` 中显式登记并写明原因。当前 `ALLOW` 为空。
