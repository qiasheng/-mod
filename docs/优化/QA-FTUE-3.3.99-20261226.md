# 3.3.99 全新档 FTUE 复验（2026-12-26 16:25，qa-runner）

> 来源：qa-runner；证据 `/home/firefly/zhiji-qa-runner/evidence-ftue-3.3.99/`、QA 报告 §7；会话
> `qa-ftue399-1613`，软件 1080p，语言 `zhs`，全程真实鼠标。qa 容器已停止，未改仓库/其它会话。

- 版本：3.3.99 最终构建，dll `78806355b052fbf2c11e7d44157f8ee87c7fee6f64b845ae667f062e0894ce0b`，manifest 3.3.99。
  取快照时 `pkg` manifest 已被 3.3.100 WIP 覆写（dll 仍 3.3.99），故从 GPU `runs/r52reg2/mods/zhiji` 取与
  3.3.99 最终包逐字节一致的副本（`zhiji-snapshot-3.3.99`）。启动日志：`entry build 3.3.99`、hooks
  `ok=125 fail=0 inline=15 contracts=2`，加载 `res://localization/zhs`。
- 流程：全新 profile → 单人 → 铁甲 → 吱咿 →「进阶难度已解锁！」→ 了解了 → Embark →「要看教程吗？」→
  「不了」→ 地图 → 首个节点 → 首战第 1 回合。日志：`Player has seen ftue accept_tutorials_ftue!`、
  `Player has set FTUEs enabled: False`、`Embarking on a singleplayer ZHIJI run`、`progress.save` 为
  `enable_ftues=False`、`ftue_completed=['ascension_singleplayer_ftue','accept_tutorials_ftue']`。
- 首战正常（HP 132/132、5 手牌、中文 HUD、结束第 1 回合），9 张截图无缺字方框/中文溢出。
- 异常：Exception/freed/`Can't add child`/duplicate/`Invalid Task ID`/`Attempt to disconnect` 均 0；
  仅启动期 `ERR_CANT_OPEN` 与 `preload skip (missing) vfx_osty_death.tscn`。3.3.96 的两条 `Attempt to disconnect`
  本轮未再现；教程弹窗可正常关闭，未复现卡住。
- 限制：只点「不了」，「好的」分支未在 3.3.99 复测；只到首战第 1 回合，未出牌/完整局；未重复多分辨率矩阵。
