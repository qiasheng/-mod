#!/usr/bin/env bash
# 3.3.90（第 33 轮，O-72）：「吱咿」自有药水池 4 瓶药水的本地图标（本地美术，不入 git）。
#
# 用法（仓库根目录）：
#   tools/art/make-potion-art.sh
#   ZHIJI_ART=/path/to/art tools/art/make-potion-art.sh
# 依赖：ImageMagick 7（magick）。
#
# 来源/许可：全部由本脚本用 ImageMagick 基础图元（圆、圆角矩形、多边形、椭圆）程序化绘制，
#   不取样、不复制任何原版或第三方素材；属本项目自有美术（CC BY 4.0 / 随 mod 分发）。
#   128×128 透明 PNG；游戏内 NPotion 节点按 60×60（expand/stretch=keep aspect）等比缩放。
#   potion_pulse_dew.png      悸动滴露（Common，搏动）——细长粉红药瓶
#   potion_bleed_flask.png    蚀血瓶（Common，流血）——圆肚深红药瓶
#   potion_vile_brew.png      卑贱血酿（Uncommon，卑贱之物）——三角绿药瓶
#   potion_crimson_feast.png  猩红圣餐（Rare，力量/自助餐）——金环红神圆瓶
# 只新增/覆盖这 4 个文件，不修改既有美术；重复执行会覆盖自身产物。
set -euo pipefail
ROOT="${ZHIJI_ROOT:-/home/firefly/zhiji-project}"
ART="${ZHIJI_ART:-$ROOT/pkg/zhiji/art}"
[ -d "$ART" ] || { echo "art dir missing: $ART" >&2; exit 1; }
cd "$ART"

# 悸动滴露：细长瓶，粉红药液
magick -size 128x128 xc:none \
  -fill '#1b1114' -draw 'roundrectangle 42,30 86,112 14,14' \
  -fill '#1b1114' -draw 'roundrectangle 46,18 82,48 8,8' \
  -fill '#e23b5a' -draw 'roundrectangle 46,40 82,108 12,12' \
  -fill '#e23b5a' -draw 'roundrectangle 50,22 78,48 7,7' \
  -fill '#ff8093' -draw 'circle 56,70 56,59' \
  -fill '#1b1114' -draw 'roundrectangle 44,8 84,32 5,5' \
  -fill '#c79a63' -draw 'roundrectangle 49,11 79,29 4,4' \
  -fill '#e8c58d' -draw 'roundrectangle 52,13 61,27 3,3' \
  -fill 'rgba(255,255,255,0.28)' -draw 'roundrectangle 49,44 53,100 2,2' \
  -depth 8 -strip potion_pulse_dew.png

# 蚀血瓶：圆肚瓶，深红药液
magick -size 128x128 xc:none \
  -fill '#1b1114' -draw 'circle 64,82 64,44' \
  -fill '#1b1114' -draw 'roundrectangle 48,26 80,66 10,10' \
  -fill '#c41f2b' -draw 'circle 64,82 64,49' \
  -fill '#c41f2b' -draw 'roundrectangle 52,30 76,62 8,8' \
  -fill '#1b1114' -draw 'roundrectangle 46,12 82,34 5,5' \
  -fill '#c79a63' -draw 'roundrectangle 51,15 77,31 4,4' \
  -fill '#e8c58d' -draw 'roundrectangle 54,17 62,29 3,3' \
  -fill 'rgba(255,255,255,0.55)' -draw 'circle 57,72 57,63' \
  -fill 'rgba(255,255,255,0.22)' -draw 'ellipse 56,80 3,10 0,360' \
  -depth 8 -strip potion_bleed_flask.png

# 卑贱血酿：三角瓶，绿色药液（卑贱之物的绿）
magick -size 128x128 xc:none \
  -fill '#0f1c0d' -draw 'polygon 50,44 78,44 106,100 22,100' \
  -fill '#0f1c0d' -draw 'roundrectangle 46,24 82,58 9,9' \
  -fill '#4e9b2f' -draw 'polygon 54,52 74,52 98,95 30,95' \
  -fill '#4e9b2f' -draw 'roundrectangle 50,28 78,58 7,7' \
  -fill '#8cd45a' -draw 'circle 56,76 56,64' \
  -fill '#0f1c0d' -draw 'roundrectangle 44,10 84,34 5,5' \
  -fill '#c79a63' -draw 'roundrectangle 49,13 79,31 4,4' \
  -fill '#e8c58d' -draw 'roundrectangle 52,15 61,29 3,3' \
  -fill 'rgba(255,255,255,0.45)' -draw 'circle 54,74 54,66' \
  -depth 8 -strip potion_vile_brew.png

# 猩红圣餐：金环圆瓶 + 金色瓶塞（红神/稀有）
magick -size 128x128 xc:none \
  -fill '#1a0d10' -draw 'circle 64,86 64,50' \
  -fill '#1a0d10' -draw 'roundrectangle 48,26 80,68 10,10' \
  -fill '#8e1524' -draw 'circle 64,86 64,55' \
  -fill '#8e1524' -draw 'roundrectangle 52,30 76,64 8,8' \
  -fill '#b82333' -draw 'circle 64,86 64,62' \
  -fill '#e2b53a' -draw 'ellipse 64,86 28,20 0,360' \
  -fill '#8e1524' -draw 'ellipse 64,86 25,17 0,360' \
  -fill '#c22a3a' -draw 'ellipse 64,88 22,13 0,360' \
  -fill '#1a0d10' -draw 'roundrectangle 46,10 82,32 5,5' \
  -fill '#e2b53a' -draw 'roundrectangle 50,13 78,29 4,4' \
  -fill '#8e1524' -draw 'roundrectangle 54,15 59,27 2,2' \
  -fill '#b82333' -draw 'roundrectangle 62,15 66,27 2,2' \
  -fill '#e2b53a' -draw 'roundrectangle 69,15 74,27 2,2' \
  -fill 'rgba(255,255,255,0.45)' -draw 'circle 55,74 55,66' \
  -fill 'rgba(255,255,255,0.6)' -draw 'circle 100,40 100,37' \
  -fill 'rgba(255,255,255,0.5)' -draw 'circle 108,54 108,52' \
  -depth 8 -strip potion_crimson_feast.png

echo "potion art: potion_pulse_dew.png potion_bleed_flask.png potion_vile_brew.png potion_crimson_feast.png -> $ART"
