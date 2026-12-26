# 3.3.101 晋升 P0 真实 UI 实测（2026-12-26 18:10，qa-runner）

> 对象：3.3.101 最终 dll `e6d21e7923aeb7177a3b7cc0f502ffcaceef7ede7d5cf66c3edda461add3ce46`、manifest 3.3.101；
> 开始时 pkg 已被 3.3.102 WIP 重建为 `eaeea5e8…`，改用冻结快照 `zhiji-snapshot-3.3.101-final`
> （来自 GPU r54reg，dll 一致）。软件 env、1080p、zhs、真实鼠标，唯一会话 `qa-asc-1712`；profile 复制自
> `qa-final-art-1712`，**人为将 ZHIJI 的 `max_ascension` 预置为 10**（并非自然解锁；自然上限为 1）。
> 证据 `/home/firefly/zhiji-qa-runner/evidence-asc-3.3.101/`（asc-01..20、logs），QA 报告 §10；容器已停、无残留。

- **选人页 PASS**：真实鼠标点右箭头到 10（双重 Boss，`asc-03`），并实拍、进局 1/3/7（`asc-18/11/04`）；左右箭头与
  记忆值正常。
- **进局生效 PASS**：7 级日志 `Embarking ... Ascension: 7`、`run setup ... asc=7`（13 张含 ASCENDERS_BANE）；
  3 级 `Ascension: 3`/`asc=3`；1 级 `Ascension: 1`/`asc=1`；asc 7/1 存档 `current_run.save` 分别 `ascension=7/1`。
- **7 级奖励样本 PASS**：asc 7 生成奖励日志 `reward hook: cards=3 ... asc=7 inject=False`，对照 1 级
  `asc=1 inject=True`；完整稀有率矩阵未重跑（V2/agent-48 覆盖）。
- **存档→Continue PASS**：asc 7 Save&Quit→继续后仍 `ascension=7`，再取奖励仍 `asc=7 inject=False`；
  asc 1 同样保留 `ascension=1`（`asc-06..08`、`asc-19/20`）。
- 错误：唯一新增是误点“多人模式→加入”造成的 ENet 连接超时（Peer not connected/Connection timed out，非晋升问题，
  已退出）；另有既有 Invalid Task ID/ERR_CANT_OPEN/ALSA 噪声；无晋升相关异常。
- 限制：`max_ascension=10` 人为预置；3 级仅验证进局、未单独存读档；仅 1080p 软件；未验 16:10、2560×1080、transform。
