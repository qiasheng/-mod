#!/usr/bin/env bash
# 生成遗物专属本地图标（自有、程序化绘制，不依赖外部素材；美术资源不入 git）。
#
# 用法（仓库根目录）：
#   tools/art/make-relic-icons.sh            重新生成 icon_redheart.png / icon_unboundheart.png
#   ZHIJI_ART=/path/to/art tools/art/make-relic-icons.sh
# 依赖：ImageMagick 7（magick）。
#
# 设计：与 icon_bell.png 同一视觉语言——暗红/暗紫圆底 + 金色描边/高光；
#       红神之心 = 金边红心 + 高光；失控之心 = 暗紫心 + 磁粉轮廓 + 金色裂缝。
# 这些图标是 128×128 RGBA，遗物大图（BigIcon）没有对应 `_big` 时会回退到它们。
set -euo pipefail
ROOT="${ZHIJI_ROOT:-/home/firefly/zhiji-project}"
ART="${ZHIJI_ART:-$ROOT/pkg/zhiji/art}"
[ -d "$ART" ] || { echo "art dir missing: $ART" >&2; exit 1; }

magick -size 128x128 xc:none \
  -fill '#3a0c0c' -stroke '#7a1010' -strokewidth 4 -draw 'circle 64,64 64,6' \
  -fill '#b3121a' -stroke '#e2b53a' -strokewidth 4 -draw 'path "M 64,108 C 30,84 14,64 14,44 C 14,28 27,16 42,16 C 51,16 59,21 64,29 C 69,21 77,16 86,16 C 101,16 114,28 114,44 C 114,64 98,84 64,108 Z"' \
  -fill none -stroke '#ffb4a8' -strokewidth 3 -draw 'path "M 38,48 C 38,36 47,28 58,28"' \
  -fill '#ffd166' -stroke none -draw 'circle 80,34 80,38' \
  -depth 8 -strip "$ART/icon_redheart.png"

magick -size 128x128 xc:none \
  -fill '#160a12' -stroke '#3b0f28' -strokewidth 4 -draw 'circle 64,64 64,6' \
  -fill '#3a0f1e' -stroke '#ff4f86' -strokewidth 4 -draw 'path "M 64,108 C 30,84 14,64 14,44 C 14,28 27,16 42,16 C 51,16 59,21 64,29 C 69,21 77,16 86,16 C 101,16 114,28 114,44 C 114,64 98,84 64,108 Z"' \
  -fill none -stroke '#ffd166' -strokewidth 3 -draw 'path "M 64,28 L 57,44 L 68,56 L 59,72 L 66,92"' \
  -fill none -stroke '#ff9ab5' -strokewidth 2 -draw 'path "M 36,46 C 36,36 44,28 54,27"' \
  -depth 8 -strip "$ART/icon_unboundheart.png"

echo "relic icons: icon_redheart.png icon_unboundheart.png -> $ART"

# 3.3.65（W3）：均衡纹章图标——暗红圆底 + 金色天平（128 小图 + 512 大图，均自有程序化绘制）。
# 128/512 用同一套 4px 基准几何按比例放大，避免把 128 直接插值成大图。
make_balance() {
  local s="$1" out="$2" p="$3"
  magick -size "${s}x${s}" xc:none \
    -fill '#3a0c0c' -stroke '#7a1010' -strokewidth $((4 * p)) -draw 'circle 64,64 64,6' \
    -fill none -stroke '#e2b53a' -strokewidth $((5 * p)) \
    -draw 'line 64,30 64,98' \
    -draw 'line 28,42 100,42' \
    -draw 'line 28,42 18,68' -draw 'line 28,42 38,68' \
    -draw 'line 100,42 90,68' -draw 'line 100,42 110,68' \
    -fill '#e2b53a' -stroke '#e2b53a' -strokewidth $((2 * p)) \
    -draw 'ellipse 28,72 16,7 0,180' -draw 'ellipse 100,72 16,7 0,180' \
    -fill '#e2b53a' -stroke '#7a1010' -strokewidth $((3 * p)) -draw 'circle 64,26 64,18' \
    -fill none -stroke '#ffd166' -strokewidth $((2 * p)) -draw 'line 64,50 88,50' \
    -depth 8 -strip "$out"
}
make_balance 128 "$ART/icon_balance.png" 1
make_balance 512 "$ART/icon_balance_big.png" 4
echo "relic icons: icon_balance.png icon_balance_big.png -> $ART"
