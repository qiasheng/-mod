#!/usr/bin/env bash
# 3.3.88（第 31 轮 O-69）：「渗血」的派生卡图、升级卡图与能力图标（本地美术，不入 git）。
#
# 用法（仓库根目录）：
#   tools/art/make-bleedseep-art.sh
#   ZHIJI_ART=/path/to/art tools/art/make-bleedseep-art.sh
# 依赖：ImageMagick 7（magick）。
#
# 来源：全部派生自项目既有本地卡图/图标（自有/已授权在 mod 内使用的素材），
#       只做水平翻转、色相偏移与升级图公式，不改动源文件。
#   bleed_seep.png            <- bleed_instinct.png            （水平翻转 + 色相偏向紫红：与“血之本能”的爪痕区分）
#   bleed_seep_up.png         <- bleed_seep.png                （沿用 make-up-art.sh 的保留黑底金色公式）
#   icon_buff_bleed_seep.png  <- icon_buff_bleed_instinct.png  （能力栏图标：同一色相偏移，保持卡图/图标一致）
set -euo pipefail
ROOT="${ZHIJI_ROOT:-/home/firefly/zhiji-project}"
ART="${ZHIJI_ART:-$ROOT/pkg/zhiji/art}"
[ -d "$ART" ] || { echo "art dir missing: $ART" >&2; exit 1; }
cd "$ART"

magick bleed_instinct.png -flop -modulate 100,105,80 -depth 8 -strip bleed_seep.png
magick bleed_seep.png -modulate 122,112,100 -fill '#e2b53a' -tint 35% -colorize 8% -depth 8 -strip bleed_seep_up.png
magick icon_buff_bleed_instinct.png -modulate 100,108,80 -depth 8 -strip icon_buff_bleed_seep.png

echo "bleed_seep art: bleed_seep(.png/_up) icon_buff_bleed_seep.png -> $ART"
