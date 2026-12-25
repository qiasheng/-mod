#!/usr/bin/env bash
# 3.3.85（第 28 轮 W2 闪避流）：「预兆」派生卡图/升级图 + 「先见之匣」遗物图标（本地美术，不入 git）。
#
# 用法（仓库根目录）：
#   tools/art/make-omen-art.sh
#   ZHIJI_ART=/path/to/art tools/art/make-omen-art.sh
# 依赖：ImageMagick 7（magick）。
#
# 来源：卡图派生自项目既有本地卡图 foretell.png（自有/已授权在 mod 内使用的素材），
#       只做色相/亮度调整与升级图公式，不改动源文件；遗物图标为自有程序化绘制（128 小图 + 512 大图）。
#   omen.png             <- foretell.png（色相从冷青转为琥珀橙：同族但区分“预判/预兆”）
#   omen_up.png          <- omen.png（沿用 make-up-art.sh 的保留黑底金色公式）
#   icon_foresee.png     <- 程序化绘制（128，暗紫圆底 + 金匣 + 青色预判之瞳）
#   icon_foresee_big.png <- 同一套几何按 p=4 绘制（512 详情页大图）
set -euo pipefail
ROOT="${ZHIJI_ROOT:-/home/firefly/zhiji-project}"
ART="${ZHIJI_ART:-$ROOT/pkg/zhiji/art}"
[ -d "$ART" ] || { echo "art dir missing: $ART" >&2; exit 1; }
cd "$ART"

magick foretell.png -modulate 108,118,20 -depth 8 -strip omen.png
magick omen.png -modulate 122,112,100 -fill '#e2b53a' -tint 35% -colorize 8% -depth 8 -strip omen_up.png

make_foresee() {
  local s="$1" out="$2" p="$3"
  magick -size "${s}x${s}" xc:none \
    -fill '#140d18' -stroke '#5a1630' -strokewidth $((4 * p)) -draw "circle $((64*p)),$((64*p)) $((64*p)),$((6*p))" \
    -fill '#241528' -stroke '#e2b53a' -strokewidth $((3 * p)) -draw "roundrectangle $((24*p)),$((38*p)) $((104*p)),$((90*p)) $((6*p)),$((6*p))" \
    -fill '#f5ead0' -stroke '#8a5c14' -strokewidth $((2 * p)) -draw "path \"M $((32*p)),$((64*p)) C $((46*p)),$((46*p)) $((82*p)),$((46*p)) $((96*p)),$((64*p)) C $((82*p)),$((82*p)) $((46*p)),$((82*p)) $((32*p)),$((64*p)) Z\"" \
    -fill '#2f7f78' -stroke '#163a38' -strokewidth $((2 * p)) -draw "circle $((64*p)),$((64*p)) $((64*p)),$((51*p))" \
    -fill '#0d1f1e' -stroke none -draw "circle $((64*p)),$((64*p)) $((64*p)),$((57*p))" \
    -fill '#ffd166' -stroke none -draw "circle $((73*p)),$((57*p)) $((73*p)),$((60*p))" \
    -fill none -stroke '#2f7f78' -strokewidth $((3 * p)) -draw "path \"M $((20*p)),$((28*p)) L $((36*p)),$((36*p))\"" \
    -fill none -stroke '#e2b53a' -strokewidth $((2 * p)) -draw "path \"M $((24*p)),$((100*p)) L $((104*p)),$((100*p))\"" \
    -depth 8 -strip "$out"
}
make_foresee 128 "$ART/icon_foresee.png" 1
make_foresee 512 "$ART/icon_foresee_big.png" 4

echo "omen art: omen(.png/_up) icon_foresee(.png/_big.png) -> $ART"
