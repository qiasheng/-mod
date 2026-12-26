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
#   potion_reap_oil.png       回镰油（Common，收割/自助餐）——琥珀油瓶 + 月牙镰纹（3.3.105）
#   potion_foretell_dew.png   预判露（Uncommon，预判）——青蓝露瓶 + 眼纹（3.3.105）
# 3.3.105 起默认只生成新增的 2 瓶（回镰油/预判露）及其 _big/_outline；前 4 瓶的当前美术是
# art-applier 的精细版本（3.3.100 接入，见 docs/优化/美术接入-非动画-20261226.md），本脚本里
# 的 4 个旧图元已被取代——默认不覆盖它们；确需重生成旧 4 瓶时设 ZHIJI_POTION_ALL=1（先备份）。
set -euo pipefail
ROOT="${ZHIJI_ROOT:-/home/firefly/zhiji-project}"
ART="${ZHIJI_ART:-$ROOT/pkg/zhiji/art}"
[ -d "$ART" ] || { echo "art dir missing: $ART" >&2; exit 1; }
cd "$ART"

# 旧 4 瓶（已被 art-applier 版本取代）：默认跳过，避免误覆盖当前美术。
if [ "${ZHIJI_POTION_ALL:-0}" = "1" ]; then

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

fi

# 回镰油（3.3.105）：琥珀色油瓶 + 月牙镰刀纹（收割=金穗/镰刀色）
magick -size 128x128 xc:none \
  -fill '#1b1114' -draw 'circle 64,84 64,46' \
  -fill '#1b1114' -draw 'roundrectangle 48,24 80,66 10,10' \
  -fill '#c98a1e' -draw 'circle 64,84 64,51' \
  -fill '#c98a1e' -draw 'roundrectangle 52,28 76,62 8,8' \
  -fill '#f0c04a' -draw 'circle 58,74 58,64' \
  -fill '#1b1114' -draw 'roundrectangle 46,10 82,32 5,5' \
  -fill '#c79a63' -draw 'roundrectangle 51,13 77,29 4,4' \
  -fill '#e8c58d' -draw 'roundrectangle 54,15 62,27 3,3' \
  -fill '#fff2c0' -draw 'circle 80,78 80,64' \
  -fill '#c98a1e' -draw 'circle 86,74 86,64' \
  -fill 'rgba(255,255,255,0.5)' -draw 'circle 55,72 55,64' \
  -depth 8 -strip potion_reap_oil.png

# 预判露（3.3.105）：青蓝露瓶 + 眼纹（预判=看见下一次伤害）
magick -size 128x128 xc:none \
  -fill '#0d1a24' -draw 'roundrectangle 44,34 84,112 16,16' \
  -fill '#0d1a24' -draw 'roundrectangle 48,18 80,50 8,8' \
  -fill '#2f8fb8' -draw 'roundrectangle 48,42 80,108 12,12' \
  -fill '#2f8fb8' -draw 'roundrectangle 52,22 76,50 7,7' \
  -fill '#7fd4ef' -draw 'circle 64,76 64,62' \
  -fill '#0d1a24' -draw 'circle 64,76 64,70' \
  -fill '#7fd4ef' -draw 'circle 64,76 64,73' \
  -fill '#0d1a24' -draw 'roundrectangle 46,8 82,32 5,5' \
  -fill '#c79a63' -draw 'roundrectangle 51,11 77,29 4,4' \
  -fill '#e8c58d' -draw 'roundrectangle 54,13 62,27 3,3' \
  -fill 'rgba(255,255,255,0.35)' -draw 'roundrectangle 51,46 55,100 2,2' \
  -depth 8 -strip potion_foretell_dew.png

# 3.3.105：新药水的 512 大图与 128 白色剪影描边（与既有 4 瓶同规格；PotionLab 按池色染色）。
for p in potion_reap_oil potion_foretell_dew; do
  magick "$p.png" -filter Lanczos -resize 512x512 "${p}_big.png"
  magick "$p.png" -fill white -colorize 100 -morphology Dilate Disk:2 "${p}_outline.png"
done

if [ "${ZHIJI_POTION_ALL:-0}" = "1" ]; then
  echo "potion art: potion_pulse_dew.png potion_bleed_flask.png potion_vile_brew.png potion_crimson_feast.png potion_reap_oil.png potion_foretell_dew.png (+ _big/_outline) -> $ART"
else
  echo "potion art: potion_reap_oil.png potion_foretell_dew.png (+ _big/_outline) -> $ART (old 4 skipped; ZHIJI_POTION_ALL=1 to regenerate)"
fi
