# tools/audit — 吱咿 Zhiji 反射/静态审计

从 3.3.61 起，原先散落在 `/tmp/zhiji_verify` 的反射审计工程迁入本目录，成为可重复执行的 V1 审计工具。

## 覆盖内容

- **卡牌（95 个 `ZhijiCard`，3.3.68）**：标题/描述缺失、`{占位符}` 未定义变量、有变量卡的升级变化（`upNoVarChange` 视为提示，不失败）、重名卡；当前 `noVars=10 upTested=85`（3.3.68 给 `RELENTLESS_BITE` 加 `Hits`、`DINE_TOGETHER`/`SACRIFICE_GUEST` 加 `Pct`、`FLESH_POUNCE` 加 `Cap`、`BLOOD_CLAW` 加 `Damage`+`Pct`，升级不再只降费）。
- **升级卡图互审**：调用运行时同一个 `Zhiji.CharPatches.ArtCandidates(id, upgraded)`，对照 `pkg/zhiji/art` 中是否存在基础图和 `_up` 图；`baseOwn/upOwn` 为自带图，`*Fallback` 为借用 alias/通用图。
- **遗物图标互审（3.3.64 起）**：`RELICART` 行——对每个 `RelicModel` 调用运行时 `CharPatches.RelicIconKey`，检查映射 key 的本地小图是否存在、是否有 `_big` 大图（没有 `_big` 时详情页回退小图）；`missing` 是真正缺图。
- **文案覆盖**：`Loc.Build("cards")` 的条目数、内联“机制说明：”残留、机制词条数；遗物 29 个的 Loc 描述与 **flavor**（3.3.68 起；原版遗物详情页读 `{id}.flavor`，缺失会在运行期抛 KeyNotFound 并中断渲染）、能力 23 个的 Loc 描述缺失。
- **ID 冲突（3.3.66 起）**：`IDCONFLICT` 行——反射 `sts2.dll` 里原版 `CardModel`/`RelicModel`/`PowerModel` 子类的 `Id.Entry`（不依赖 `ModelDb` 初始化；实例化失败的类型跳过），与吱咿 95 卡/29 遗物/23 能力比较；`refs` 行报告对照规模（当前 cards=725 relics=316 powers=322），`conflicts=0` 为通过。
- 输出 `AUDIT` / `ART` / `RELICART` / `LOC` / `COVER` / `COUNTS` / `IDCONFLICT` / `DUP` 行，退出码在存在缺标题/描述/占位符/升级失败/重名/ID 冲突时为 1。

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
