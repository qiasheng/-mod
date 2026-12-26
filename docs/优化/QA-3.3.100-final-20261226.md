# 3.3.100 最终 dll 关键复验（2026-12-26 17:40，qa-runner）

> 对象：dll `61a2d5b49e02307e157b5be8937871fbdf054ae8fee8a6630271f43f8be9ddb8`、manifest 3.3.100；
> 复验 HEAD `5b8ff2b`（代码 3dc99b7，抓取时工作树干净）；启动 `entry build 3.3.100`、hooks
> `ok=126 fail=0 inline=15`；软件 env 1080p、zhs、真实鼠标。复验期间仓库推进到 3.3.101，未用于本轮。
> 证据 `/home/firefly/zhiji-qa-runner/evidence-3.3.100-final/`（final-art-*、final-o71-*、final-ftue-*、
> logs-*），QA 报告 §9；qa 容器全部停止，无残留，未改仓库/其它会话。

- **O-71 PASS（已修）**：带 UnboundHeart 存档真实鼠标 Continue → `t:enc:NIBBITS_WEAK@1`；日志
  `osty layer ready parent=Game before=HoverTipsContainer`、`unbound osty auto summon hp=16 ok=True`；悬停
  【逃离】5 条 tips 完整可见，血肉立绘/“血肉 16/16”血条在提示框之下；【喂食】4 条 tips 同样完整
  （`final-o71-04/05-*.png`）。无召唤物对照本轮未复跑（可选）。
- **PotionLab/art PASS**：四瓶新图标+中文 tooltip 正常；`t:potion count=4 … icons=4/4 outlines=4/4 … err=0`，
  无 outline/icon missing；`get_Outline` 前缀生效（hooks 126），已发现态可见暗红池色描边；选人页 1080p 新背景
  无水印（`final-art-08`、`final-art-08-crop-bottom-right.png`），标题/双开关可读；卡图/背景哈希与 WIP 快照一致。
- **全新档 FTUE PASS**：从 mod-ready 复制全新 profile；单人→标准→吱咿→进阶「了解了！」→Embark→
  「要看教程吗？」→不了；日志 `accept_tutorials_ftue!`、`FTUEs enabled: False`、`Embarking...`；
  progress.save `enable_ftues=False`、`ftue_completed` 含两项；真实鼠标点首节点进首战回合 1。仅既有启动
  `vfx_osty_death.tscn` skip、Invalid Task ID/ERR_CANT_OPEN、ALSA 噪声；无 Exception/freed/add-child/duplicate/
  disconnect/贴图缺失。
- 限制：16:10 未在最终 dll 复跑（WIP 已验、背景哈希不变）；FTUE 只点「不了」；初始牌新图最终 dll 未单独放大悬停
  （哈希同 WIP、首战手牌可见）；未验 2560×1080、transform、3.3.101。
