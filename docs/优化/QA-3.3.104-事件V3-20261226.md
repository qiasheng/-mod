# 3.3.104 最终构建 V3 事件/旧档（2026-12-26 21:44，qa-runner）

> 对象：3.3.104 最终 dll `829f40f7…`、manifest 3.3.104（HEAD `74f3c3b`/代码 `99c67e7`，测试时 pkg 仍为该包，已冻结；
> 测试后 pkg 变 3.3.105 WIP，未使用）。两个唯一软件会话 `qa-104-hatch`（3.3.98 旧档，raw flags=0、无失控之心）、
> `qa-104-redheart`（3.3.103 旧档，RedHeartDone=True、新位未置）；1080p、zhs、真实鼠标；均 `entry build 3.3.104`、
> hooks `126/0`；事件经 `t:evm`/`redheart` debug 进入（非自然流程）。证据
> `/home/firefly/zhiji-qa-runner/evidence-3.3.104-events/`、QA 报告 §13；容器全停、无残留。

- **页面 PASS**：孵化完成 → 推开合同（+75 金、flags=33）→ 孵化·余温 → 红神之心；三页标题/正文/全部选项完整，无缺字/
  溢出；旧档加载 `lateRepair=0 heartRepair=0`，RedHeartDone 未被自动清位，离开后仍 `raw=3 redAccepted=False`。
- **failobtain PASS**（HatchLate“把手按回去”）：注入 `UNBOUND_HEART` 失败后日志 `injected fail`→restore，选项恢复
  （`ev-09` 与失败前 `ev-08` sha 相同），无扣血/无遗物/无新位（hp 132/132、raw 33）；`failobtain off` 后重试成功，
  HP 132→118（maxhp -14，恰为 ceil 10% 一次），gold 174 不变，raw=225（HatchLateDone/Signed），附魔 12 张；
  其余 8 处由 V2 wave5 events 9/9 覆盖。
- **P2 对照**：战斗内遗物详情被血肉 16/16 血条/立绘压字仍存在（`ev-14`），与 3.3.103 一致、未修。
- 两会话 0 Exception；仅既有 ERR_CANT_OPEN/Invalid Task ID/preload；无缺字/溢出。
- 限制：旧档且 act0；事件 debug 注入/强制，非自然到达；仅 HatchLate 做 failobtain；仅 1080p，未验 16:10；
  未触 transform。
