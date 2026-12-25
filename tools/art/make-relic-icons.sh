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
# 3.3.72（W4 修复）：旧版只放大了线宽，坐标仍按 128 基准写死，512 大图的天平只画在左上角
# 131×131 区域（详情页出现小图标浮在空白大图左上角）。现在所有坐标按 p 比例缩放，
# 128 与 512 使用同一套几何；128 输出与原图逐像素一致，512 正确铺满画布。
make_balance() {
  local s="$1" out="$2" p="$3"
  magick -size "${s}x${s}" xc:none \
    -fill '#3a0c0c' -stroke '#7a1010' -strokewidth $((4 * p)) -draw "circle $((64*p)),$((64*p)) $((64*p)),$((6*p))" \
    -fill none -stroke '#e2b53a' -strokewidth $((5 * p)) \
    -draw "line $((64*p)),$((30*p)) $((64*p)),$((98*p))" \
    -draw "line $((28*p)),$((42*p)) $((100*p)),$((42*p))" \
    -draw "line $((28*p)),$((42*p)) $((18*p)),$((68*p))" -draw "line $((28*p)),$((42*p)) $((38*p)),$((68*p))" \
    -draw "line $((100*p)),$((42*p)) $((90*p)),$((68*p))" -draw "line $((100*p)),$((42*p)) $((110*p)),$((68*p))" \
    -fill '#e2b53a' -stroke '#e2b53a' -strokewidth $((2 * p)) \
    -draw "ellipse $((28*p)),$((72*p)) $((16*p)),$((7*p)) 0,180" -draw "ellipse $((100*p)),$((72*p)) $((16*p)),$((7*p)) 0,180" \
    -fill '#e2b53a' -stroke '#7a1010' -strokewidth $((3 * p)) -draw "circle $((64*p)),$((26*p)) $((64*p)),$((18*p))" \
    -fill none -stroke '#ffd166' -strokewidth $((2 * p)) -draw "line $((64*p)),$((50*p)) $((88*p)),$((50*p))" \
    -depth 8 -strip "$out"
}
make_balance 128 "$ART/icon_balance.png" 1
make_balance 512 "$ART/icon_balance_big.png" 4
echo "relic icons: icon_balance.png icon_balance_big.png -> $ART"

# 3.3.72：残影风铃（闪避流）图标——暗紫红圆底 + 青绿残影风弧 + 金色风铃/短册（128 小图 + 512 大图）。
# 自有程序化绘制，不使用外部素材；与 icon_bell.png / icon_balance.png 同一扁平金色视觉语言。
make_chime() {
  local s="$1" out="$2" p="$3"
  magick -size "${s}x${s}" xc:none \
    -fill '#150c16' -stroke '#5a1630' -strokewidth $((4 * p)) -draw "circle $((64*p)),$((64*p)) $((64*p)),$((6*p))" \
    -fill none -stroke '#2f7f78' -strokewidth $((4 * p)) -draw "path \"M $((16*p)),$((80*p)) C $((28*p)),$((52*p)) $((46*p)),$((40*p)) $((68*p)),$((38*p))\"" \
    -fill none -stroke '#2f7f78' -strokewidth $((3 * p)) -draw "path \"M $((20*p)),$((98*p)) C $((32*p)),$((86*p)) $((46*p)),$((82*p)) $((60*p)),$((84*p))\"" \
    -fill '#e2b53a' -stroke '#8a5c14' -strokewidth $((3 * p)) -draw "circle $((64*p)),$((20*p)) $((64*p)),$((15*p))" \
    -fill none -stroke '#e2b53a' -strokewidth $((3 * p)) -draw "line $((64*p)),$((25*p)) $((64*p)),$((32*p))" \
    -fill '#e2b53a' -stroke '#8a5c14' -strokewidth $((3 * p)) -draw "path \"M $((40*p)),$((60*p)) C $((40*p)),$((42*p)) $((50*p)),$((32*p)) $((64*p)),$((32*p)) C $((78*p)),$((32*p)) $((88*p)),$((42*p)) $((88*p)),$((60*p)) L $((92*p)),$((66*p)) L $((36*p)),$((66*p)) Z\"" \
    -fill none -stroke '#ffe08a' -strokewidth $((2 * p)) -draw "path \"M $((48*p)),$((50*p)) C $((50*p)),$((42*p)) $((56*p)),$((38*p)) $((62*p)),$((37*p))\"" \
    -fill '#b3121a' -stroke '#e2b53a' -strokewidth $((2 * p)) -draw "circle $((64*p)),$((73*p)) $((64*p)),$((68*p))" \
    -fill none -stroke '#e2b53a' -strokewidth $((2 * p)) -draw "line $((64*p)),$((66*p)) $((64*p)),$((79*p))" \
    -fill '#efe6cf' -stroke '#b3121a' -strokewidth $((2 * p)) -draw "path \"M $((58*p)),$((82*p)) L $((70*p)),$((82*p)) L $((74*p)),$((108*p)) L $((54*p)),$((108*p)) Z\"" \
    -fill none -stroke '#b3121a' -strokewidth $((2 * p)) -draw "line $((60*p)),$((90*p)) $((70*p)),$((90*p))" -draw "line $((59*p)),$((99*p)) $((69*p)),$((99*p))" \
    -depth 8 -strip "$out"
}
make_chime 128 "$ART/icon_chime.png" 1
make_chime 512 "$ART/icon_chime_big.png" 4
echo "relic icons: icon_chime.png icon_chime_big.png -> $ART"
