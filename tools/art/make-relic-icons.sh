#!/usr/bin/env bash
# 生成遗物专属本地图标（自有、程序化绘制，不依赖外部素材；美术资源不入 git）。
#
# 用法（仓库根目录）：
#   tools/art/make-relic-icons.sh            重新生成全部遗物本地图标（128 小图 + 512 大图）
#   ZHIJI_ART=/path/to/art tools/art/make-relic-icons.sh
# 依赖：ImageMagick 7（magick）。
#
# 设计：暗红/暗紫圆底 + 金色/红色描边与高光（扁平风格，自有）。
# 3.3.74（W4）：补齐 8 件 noBig 遗物的 512 大图——icon_bell / icon_vile / icon_buff_reap /
#   icon_buff_dodge_chance / icon_redheart / icon_unboundheart 全部按 512 画布以同一套几何重绘
#   （p=4 坐标缩放，不把 128 小图放大充数）；同时把原先带不透明黑底的 icon_bell / icon_vile
#   改为透明圆底（与其余本地图标一致）。
set -euo pipefail
ROOT="${ZHIJI_ROOT:-/home/firefly/zhiji-project}"
ART="${ZHIJI_ART:-$ROOT/pkg/zhiji/art}"
[ -d "$ART" ] || { echo "art dir missing: $ART" >&2; exit 1; }

# 红神之心：金边红心 + 高光
make_redheart() {
  local s="$1" out="$2" p="$3"
  magick -size "${s}x${s}" xc:none \
    -fill '#3a0c0c' -stroke '#7a1010' -strokewidth $((4 * p)) -draw "circle $((64*p)),$((64*p)) $((64*p)),$((6*p))" \
    -fill '#b3121a' -stroke '#e2b53a' -strokewidth $((4 * p)) -draw "path \"M $((64*p)),$((108*p)) C $((30*p)),$((84*p)) $((14*p)),$((64*p)) $((14*p)),$((44*p)) C $((14*p)),$((28*p)) $((27*p)),$((16*p)) $((42*p)),$((16*p)) C $((51*p)),$((16*p)) $((59*p)),$((21*p)) $((64*p)),$((29*p)) C $((69*p)),$((21*p)) $((77*p)),$((16*p)) $((86*p)),$((16*p)) C $((101*p)),$((16*p)) $((114*p)),$((28*p)) $((114*p)),$((44*p)) C $((114*p)),$((64*p)) $((98*p)),$((84*p)) $((64*p)),$((108*p)) Z\"" \
    -fill none -stroke '#ffb4a8' -strokewidth $((3 * p)) -draw "path \"M $((38*p)),$((48*p)) C $((38*p)),$((36*p)) $((47*p)),$((28*p)) $((58*p)),$((28*p))\"" \
    -fill '#ffd166' -stroke none -draw "circle $((80*p)),$((34*p)) $((80*p)),$((38*p))" \
    -depth 8 -strip "$out"
}
# 失控之心：暗紫心 + 粉色轮廓 + 金色裂缝
make_unboundheart() {
  local s="$1" out="$2" p="$3"
  magick -size "${s}x${s}" xc:none \
    -fill '#160a12' -stroke '#3b0f28' -strokewidth $((4 * p)) -draw "circle $((64*p)),$((64*p)) $((64*p)),$((6*p))" \
    -fill '#3a0f1e' -stroke '#ff4f86' -strokewidth $((4 * p)) -draw "path \"M $((64*p)),$((108*p)) C $((30*p)),$((84*p)) $((14*p)),$((64*p)) $((14*p)),$((44*p)) C $((14*p)),$((28*p)) $((27*p)),$((16*p)) $((42*p)),$((16*p)) C $((51*p)),$((16*p)) $((59*p)),$((21*p)) $((64*p)),$((29*p)) C $((69*p)),$((21*p)) $((77*p)),$((16*p)) $((86*p)),$((16*p)) C $((101*p)),$((16*p)) $((114*p)),$((28*p)) $((114*p)),$((44*p)) C $((114*p)),$((64*p)) $((98*p)),$((84*p)) $((64*p)),$((108*p)) Z\"" \
    -fill none -stroke '#ffd166' -strokewidth $((3 * p)) -draw "path \"M $((64*p)),$((28*p)) L $((57*p)),$((44*p)) L $((68*p)),$((56*p)) L $((59*p)),$((72*p)) L $((66*p)),$((92*p))\"" \
    -fill none -stroke '#ff9ab5' -strokewidth $((2 * p)) -draw "path \"M $((36*p)),$((46*p)) C $((36*p)),$((36*p)) $((44*p)),$((28*p)) $((54*p)),$((27*p))\"" \
    -depth 8 -strip "$out"
}
make_redheart 128 "$ART/icon_redheart.png" 1
make_redheart 512 "$ART/icon_redheart_big.png" 4
make_unboundheart 128 "$ART/icon_unboundheart.png" 1
make_unboundheart 512 "$ART/icon_unboundheart_big.png" 4
echo "relic icons: icon_redheart.png icon_redheart_big.png icon_unboundheart.png icon_unboundheart_big.png -> $ART"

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

# 3.3.74（W4）：开饭铃（DinnerBell）——暗红圆底 + 金色铃身/底沿/铃舌 + 高光（128 小图 + 512 大图）。
# 旧 icon_bell.png 的圆外是不透明黑底（详情页可见黑色方块），改为透明圆底；几何按 p 缩放。
make_bell() {
  local s="$1" out="$2" p="$3"
  magick -size "${s}x${s}" xc:none \
    -fill '#4a0b0b' -stroke none -draw "circle $((64*p)),$((64*p)) $((64*p)),$((8*p))" \
    -fill '#6a1010' -stroke none -draw "circle $((64*p)),$((64*p)) $((64*p)),$((14*p))" \
    -fill '#ffe08a' -stroke none -draw "circle $((64*p)),$((23*p)) $((64*p)),$((16*p))" \
    -fill '#d4a017' -stroke none -draw "path \"M $((36*p)),$((75*p)) C $((46*p)),$((68*p)) $((48*p)),$((58*p)) $((48*p)),$((50*p)) C $((48*p)),$((32*p)) $((54*p)),$((26*p)) $((64*p)),$((26*p)) C $((74*p)),$((26*p)) $((80*p)),$((32*p)) $((80*p)),$((50*p)) C $((80*p)),$((58*p)) $((82*p)),$((68*p)) $((92*p)),$((75*p)) Z\"" \
    -fill '#d4a017' -stroke none -draw "roundrectangle $((35*p)),$((73*p)) $((93*p)),$((79*p)) $((2*p)),$((2*p))" \
    -fill '#ffe08a' -stroke none -draw "roundrectangle $((38*p)),$((75*p)) $((90*p)),$((77*p)) $((1*p)),$((1*p))" \
    -fill '#d4a017' -stroke none -draw "circle $((64*p)),$((89*p)) $((64*p)),$((95*p))" \
    -fill '#ffd166' -stroke none -draw "circle $((57*p)),$((43*p)) $((57*p)),$((46*p))" \
    -depth 8 -strip "$out"
}
make_bell 128 "$ART/icon_bell.png" 1
make_bell 512 "$ART/icon_bell_big.png" 4
echo "relic icons: icon_bell.png icon_bell_big.png -> $ART"

# 3.3.74（W4）：收割石（Reapstone）——暗色圆底 + 金色外环 + 金色镰弧与立柱（512 大图；128 小图沿用原图）。
make_reap() {
  local s="$1" out="$2" p="$3"
  magick -size "${s}x${s}" xc:none \
    -fill '#181214' -stroke '#7b671f' -strokewidth $((3 * p)) -draw "circle $((64*p)),$((64*p)) $((64*p)),$((4*p))" \
    -fill none -stroke '#f1ca3d' -strokewidth $((6 * p)) -draw "path \"M $((33*p)),$((58*p)) C $((34*p)),$((40*p)) $((48*p)),$((29*p)) $((70*p)),$((29*p)) C $((92*p)),$((29*p)) $((106*p)),$((40*p)) $((107*p)),$((58*p))\"" \
    -fill '#f1ca3d' -stroke none -draw "rectangle $((62*p)),$((68*p)) $((66*p)),$((96*p))" \
    -depth 8 -strip "$out"
}
make_reap 512 "$ART/icon_buff_reap_big.png" 4
echo "relic icons: icon_buff_reap_big.png -> $ART"

# 3.3.74（W4）：残影斗篷（ShadowCloak）——暗色圆底 + 暗红圆环 + 红色斜刃（512 大图；128 小图沿用原图）。
make_dodge() {
  local s="$1" out="$2" p="$3"
  magick -size "${s}x${s}" xc:none \
    -fill '#141012' -stroke '#71141a' -strokewidth $((3 * p)) -draw "circle $((64*p)),$((64*p)) $((64*p)),$((4*p))" \
    -fill '#dc282d' -stroke none -draw "path \"M $((74*p)),$((36*p)) C $((68*p)),$((48*p)) $((62*p)),$((60*p)) $((58*p)),$((72*p)) C $((56*p)),$((80*p)) $((52*p)),$((88*p)) $((49*p)),$((92*p)) C $((50*p)),$((84*p)) $((52*p)),$((74*p)) $((54*p)),$((64*p)) C $((57*p)),$((52*p)) $((64*p)),$((44*p)) $((74*p)),$((36*p)) Z\"" \
    -fill none -stroke '#7a1519' -strokewidth $((1 * p)) -draw "path \"M $((70*p)),$((43*p)) C $((64*p)),$((54*p)) $((58*p)),$((68*p)) $((52*p)),$((84*p))\"" \
    -depth 8 -strip "$out"
}
make_dodge 512 "$ART/icon_buff_dodge_chance_big.png" 4
echo "relic icons: icon_buff_dodge_chance_big.png -> $ART"

# 3.3.74（W4）：卑贱系列（VilePurse/VileCrown/VileWatch）——暗红圆底 + 深红长刃 + 中央红珠与高光。
# 旧 icon_vile.png 为不透明黑底方图；128 与 512 都改为透明圆底重绘。
make_vile() {
  local s="$1" out="$2" p="$3"
  magick -size "${s}x${s}" xc:none \
    -fill '#170608' -stroke '#4a1114' -strokewidth $((3 * p)) -draw "circle $((64*p)),$((64*p)) $((64*p)),$((6*p))" \
    -fill '#c81e24' -stroke '#7a1015' -strokewidth $((1 * p)) -draw "path \"M $((12*p)),$((12*p)) C $((36*p)),$((34*p)) $((80*p)),$((74*p)) $((114*p)),$((114*p)) C $((84*p)),$((96*p)) $((56*p)),$((70*p)) $((34*p)),$((44*p)) C $((24*p)),$((32*p)) $((16*p)),$((20*p)) $((12*p)),$((12*p)) Z\"" \
    -fill '#e23138' -stroke none -draw "circle $((62*p)),$((66*p)) $((62*p)),$((74*p))" \
    -fill '#ffd9d0' -stroke none -draw "circle $((58*p)),$((62*p)) $((58*p)),$((64*p))" \
    -depth 8 -strip "$out"
}
make_vile 128 "$ART/icon_vile.png" 1
make_vile 512 "$ART/icon_vile_big.png" 4
echo "relic icons: icon_vile.png icon_vile_big.png -> $ART"
