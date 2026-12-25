#!/usr/bin/env bash
# 3.3.81（W2 收割流补强）：为「穗盾」「秋收」生成派生卡图与秋收能力图标（本地美术，不入 git，不使用外部素材）。
#
# 用法（仓库根目录）：
#   tools/art/make-reapwave-art.sh
#   ZHIJI_ART=/path/to/art tools/art/make-reapwave-art.sh
# 依赖：ImageMagick 7（magick）。
#
# 来源：全部派生自项目既有本地卡图/图标（自有/已授权在 mod 内使用的素材），
#       仅做水平翻转、灰度化与双色调着色/色相偏移，不改动源文件；升级图沿用 make-up-art.sh 的保留黑底公式。
#   reap_guard               <- reap_scythe.png （防御件：盾形六边形卡框，染成冷绿）
#   autumn_harvest           <- reap_rite.png   （引擎/能力：金色权杖与光环，染成琥珀）
#   icon_buff_autumn_harvest <- icon_buff_reap.png（能力图标色相偏移，128x128）
set -euo pipefail
ROOT="${ZHIJI_ROOT:-/home/firefly/zhiji-project}"
ART="${ZHIJI_ART:-$ROOT/pkg/zhiji/art}"
[ -d "$ART" ] || { echo "art dir missing: $ART" >&2; exit 1; }
cd "$ART"

duotone() {
  local src="$1" color="$2" out="$3"
  magick "$src" -flop -colorspace Gray -fill "$color" -tint 100% -depth 8 -strip "$out"
}

duotone reap_scythe.png '#3f8f6a' reap_guard.png
duotone reap_rite.png   '#c98a2e' autumn_harvest.png
magick icon_buff_reap.png -modulate 100,110,90 -depth 8 -strip icon_buff_autumn_harvest.png

for key in reap_guard autumn_harvest; do
  magick "$key.png" -modulate 122,112,100 -fill '#e2b53a' -tint 35% -colorize 8% -depth 8 -strip "${key}_up.png"
done

echo "reap wave art: reap_guard(.png/_up) autumn_harvest(.png/_up) icon_buff_autumn_harvest.png -> $ART"
