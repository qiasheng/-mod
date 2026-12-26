# 3.3.102 最终 HUD 16:10 / 结算自绘隐藏（2026-12-26 18:50，qa-runner）

> 3.3.102 最终 dll `fdad360dc801fc0671f950da62c4d7ff136842deb5b58f5cf565d31d3cfb42fbb`、manifest 3.3.102；
> 测试开始 pkg 为 3.3.102、源码已有 3.3.103 WIP，未重建，冻结为 `zhiji-snapshot-3.3.102-final`。两个唯一软件
> 会话 `qa-102-1610`（16:10）、`qa-102-1080`（1080p），zhs、真实鼠标；profile 为含 UnboundHeart 的旧档副本
> （非全新档）；均 `entry build 3.3.102`、hooks `126/0`。证据
> `/home/firefly/zhiji-qa-runner/evidence-3.3.102-final/`，QA 报告 §11；容器已全部停止，无残留。

- **HUD 16:10 PASS**：真实鼠标悬停顶栏第二枚遗物“猩红摇篮”→ `hudYield=True`，HUD 三行整块让位；2 秒内两次采样
  稳定（日志 1 true/1 false）；移到手牌 → `hudYield=False`，HUD 保持，卡牌提示不误藏 HUD；1080p 对照相同；
  无整块闪烁。
- **结算自绘隐藏 PASS**：基线 `selfDrawnHidden=False ostyLayer=True`；16:10 `t:winrun` 胜利日志
  `game over screen pushed -> hide self-drawn`、`self-drawn hidden (game over) n=2`，`overlay skipped` 持续 87 次；
  `t:uistate` 为 `selfDrawnHidden=True ostyLayer=False statLayer=False`，胜利横幅/分数页无血肉/立绘。
  1080p `hurt:300` 败北：1s/3s/结算页 `t:uistate` 同上，结算“你已被杀死”无血肉/立绘（红披风死亡贴图为设计保留）。
  压入同帧即抑制，3s/结算未回弹，≤0.7s 残影未复现；软件渲染下画面比逻辑滞后（胜利 1s 帧仍是压入前战斗帧，3s 帧已无血肉）。
- 错误：0 Exception，仅既有 Invalid Task ID/ERR_CANT_OPEN/preload vfx 噪声。
- 限制：结算页只拍“16:10 胜利 + 1080p 败北”，另一组合未拍；16:10 为 1728×1080 居中黑边；未验 2560×1080、transform。
