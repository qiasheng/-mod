# PotionLab / 游戏内语言切换 / O-71 续测（2026-12-26，qa-runner，3.3.98 最终快照）

> 来源：qa-runner 续做；报告 §6 见 `/home/firefly/zhiji-qa-runner/QA报告-20261226.md`，证据
> `/home/firefly/zhiji-qa-runner/evidence-potionlab/`（含 `logs-3.3.98-a/b`）。测试用 3.3.98 最终快照
> （dll caadf22c…d2691）；测试期间仓库推进到 3.3.99（b5bcf6b），未另跑 3.3.99 实机；qa 容器全部停止。

## ① PotionLab（真实鼠标，zhs）

- 真实鼠标：主菜单→百科大全→药水研究所；在隔离 profile 的 `discovered_potions` 补入 4 个药水 ID（共 11 已发现，
  **非自然跑团发现**）后，4 瓶按稀有度显示为已发现。
- 中文 tooltip 正常：悸动滴露、蚀血瓶（含完整流血链）、卑贱血酿、猩红圣餐（自助餐/力量）；无缺字/溢出。
- **池色描边未实现**：4 瓶只有平涂图标，原版已发现药水有彩色描边。原因：`PotionModel.Outline` 没有对应
  `potion_*_outline` 资源，且 3.3.98/3.3.99 都未加 `get_Outline` 前缀，`LabOutlineColor=B01818` 未生效。
  对照裁图 `evidence-potionlab/pl-04-crop-*.png`，tooltip 见 `pl-04/05/06/08`。
- 对应解决：`art-quality-review` 已做 4 张 `potion_<id>_outline.png` 候选 + `PotionOutlinePrefix` 方案；需按
  `docs/优化/并行提案-20261226-art.md` 接入（先备份、不入 git、截图验证；**不要重跑 make-potion-art**）。

## ② 游戏 UI 切换语言（真实鼠标）

- 主菜单设置→语言下拉：选 English → 日志加载 `eng`、settings.save `language=eng`、主菜单英文；再选中文 → 日志
  加载 `zhs`、settings.save `language=zhs`、主菜单中文；随后 Mod Settings 仍中文、读档进战斗 HUD 中文正常。
- 无回退警告/缺字/损坏，无需重启。默认 `zhs`（`zh_CN` 非法）。未测非主菜单切换（游戏只允许主菜单改）。

## ③ O-71：血肉召唤物遮挡提示框

- 3.3.98 仍可复现：进入带 UnboundHeart 的战斗（开战自动召唤血肉），悬停【逃离】5 条 tips（或【喂食】4 条）→
  血肉立绘和“血肉16/16”血条盖住【空放】等文字（`evidence-potionlab/o71-02`、`o71-02-crop-overlap.png`）。
- 无召唤物对照（仅 FLESH_STILTS）同坐标悬停，5 条 tips 全部完整（`o71-09`）；不悬停则无提示框，O-71 不适用。
- **根因方向**：`Visuals.cs:554-556` 中 `_statLayer.Layer=5`，`_ostySkin/_ostyBg/_ostyFill/_ostyHp` 都加到该层
  （582-632），盖在原生 tooltip 之上。修复需调整层级/让 osty 在 tooltip 下，并实拍验证；注意不要动开大动画。

## 未做/后续

- 自然药水发现、PotionLab 16:10/21:9、3.3.99 实机复测。
- 3.3.99 尚无 outline 前缀/资源；`_statLayer.Layer=5` 未变（grep）。
