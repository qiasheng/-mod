# 3.3.100 WIP 非动画美术实机视觉验证（2026-12-26 16:40，qa-runner）

> 版本：开始快照 HEAD `0c2159a` 脏工作树、dll `6bab3c56…a8667`、manifest 3.3.100；启动日志
> `entry build 3.3.100`、`hooks ok=126 fail=0 inline=15`（相比 3.3.99 的 125，新增 `get_Outline` 前缀）。
> 软件渲染 1080p 与 16:10，zhs，真实鼠标；快照 `zhiji-snapshot-3.3.100-wip-1633`；证据
> `/home/firefly/zhiji-qa-runner/evidence-art-3.3.100/`、QA 报告 §8。全为 **WIP**（现 3.3.100 已提交为
> 3dc99b7/c825a8f，dll 61a2d5b4…，最终需复验），qa 容器已停、无残留。

- **选人背景 PASS**：1080p/16:10 均无“豆包 AI 生成”水印；左侧标题/简介/两个开关可读无裁切。
- **初始牌 PASS**：牌库/手牌/悬停显示新 `brace.png` 与 `zhiji_defend.png`；升级视图 `zhiji_defend_up.png` 生效；
  `brace_up.png` 不在本次接入清单，仍是旧金色图（正常显示，不算缺图；全套升级需另行补充）。
- **PotionLab PASS，描边已生效**：`get_Outline` 前缀已接（`ModEntry.cs:1154`），hooks 126；`t:potion` 报
  `icons=4/4 outlines=4/4 err=0`，无 outline missing；4 瓶新图标与中文 tooltip 正常，可见暗红池色描边
  `B01818`（`art-02-crop-common-row3.png`）。`_big.png` 存在但游戏无 LargeImage 调用方，不在 UI 出现。
- **日志 PASS**：无贴图/缺图/icon/outline 错误，无 Exception/freed/add-child/duplicate；仅既有
  `vfx_osty_death.tscn` preload skip、启动期 Invalid Task ID/ERR_CANT_OPEN、ALSA 噪声。
- 限制：3.3.100 WIP 非最终；16:10 只验了选人页；药水已发现态由 profile 预置、非自然获得；未验 2560×1080；
  未触碰 transform 动画；未重复 3.3.96 全景。
