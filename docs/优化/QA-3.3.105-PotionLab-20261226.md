# 3.3.105 最终构建 PotionLab 6 瓶 + 16:10（2026-12-26 22:35，qa-runner）

> 对象：3.3.105 最终 dll `582bc405…`、manifest 3.3.105（HEAD `d8ae987`、修复 `52bd8d6`；测试开始 pkg 即该包，已冻结；
> 事后 pkg 变 3.3.106 WIP，未用）。两个唯一软件会话 `qa-105-1080`/`qa-105-1610`，zhs、真实鼠标；16:10 经
> `STS2_SCREEN`+xrandr；`entry build 3.3.105`、hooks `126/0`。profile 旧档补 2 个已发现位
> （`REAP_OIL`/`FORETELL_DEW`，非自然发现）。证据 `/home/firefly/zhiji-qa-runner/evidence-3.3.105-potionlab/`、
> QA 报告 §14；容器全停、无残留。

- **① PASS**：PotionLab 6 瓶（蚀血瓶/悸动滴露/回镰油/预判露/卑贱血酿/猩红圣餐）图标与 tooltip 齐全；新 2 瓶——
  回镰油“幼年 25 收割/红神 5 自助餐”+自助餐/收割词条，预判露“2 层预判”+预判词条；旧 4 瓶（含流血长词条）完整；
  1080p 顶部+下滚、16:10 一屏（Common 3/Uncommon 2/Rare 1）布局正常，无裁切/溢出。
- **② PASS**：新 2 瓶暗红池色描边可见；`t:potion` `icons=6/6 outlines=6/6`；新增 6 文件均在（图标/outline 128、
  big 512×512 RGBA；art 327）；`_big` 仍无 UI 调用方。
- **③ PASS**：1080p run 内 `t:potion count=6 pool=6/6 loc=12/12 icons=6/6 outlines=6/6 roll=300/300 seen=6/6 err=0`；
  给药后药水栏两瓶显示，悬停见回镰油/预判露 tooltip+词条。
- **④** 两会话 0 Exception；仅既有 ERR_CANT_OPEN、Invalid Task ID、preload vfx；无缺字/溢出/贴图缺失。
- 限制：旧档+补发现位；16:10 仅做 PotionLab、未做药水栏；药水栏悬停在地图、未战斗内使用（agent-50 V3 覆盖）；
  `_big` 未显示；仅 1080p/16:10；未触 transform。
