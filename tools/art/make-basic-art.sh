#!/usr/bin/env bash
# 吱咿自有基础牌（ZhijiStrike/ZhijiDefend）本地派生卡图（3.3.86）
# 源文件均为项目自有素材（drive/home 与 brace），只做轻微调色区分；不覆盖任何既有文件。
# 用法：bash tools/art/make-basic-art.sh   （从仓库根执行；输出到 pkg/zhiji/art/，不入 git）
set -euo pipefail
cd "$(dirname "$0")/../.."
ART=pkg/zhiji/art
[ -f "$ART/drive.png" ] && [ -f "$ART/drive_up.png" ] && [ -f "$ART/brace.png" ] && [ -f "$ART/brace_up.png" ]
magick "$ART/drive.png"    -modulate 95,110,100  "$ART/zhiji_strike.png"
magick "$ART/drive_up.png" -modulate 95,110,100  "$ART/zhiji_strike_up.png"
magick "$ART/brace.png"    -modulate 105,95,100  "$ART/zhiji_defend.png"
magick "$ART/brace_up.png" -modulate 105,95,100  "$ART/zhiji_defend_up.png"
echo "made zhiji_strike(_up).png zhiji_defend(_up).png"
