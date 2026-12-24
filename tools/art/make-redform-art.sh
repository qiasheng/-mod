#!/usr/bin/env bash
# 3.3.65（W3 红神三形态深化）：为新红神牌生成派生卡图（本地美术，不入 git，不使用外部素材）。
#
# 用法（仓库根目录）：
#   tools/art/make-redform-art.sh
#   ZHIJI_ART=/path/to/art tools/art/make-redform-art.sh
# 依赖：ImageMagick 7（magick）。
#
# 来源：全部派生自项目既有本地卡图（自有/已授权在 mod 内使用的素材），
#       仅做水平翻转、灰度化与双色调着色，不改动源文件；升级图沿用 make-up-art.sh 的保留黑底公式。
#   blood_rage  <- gluttony.png      （战形态：血怒）
#   blood_lance <- the_missing.png   （守形态：血矛）
#   poise       <- balance_blade.png （均形态：均势）
set -euo pipefail
ROOT="${ZHIJI_ROOT:-/home/firefly/zhiji-project}"
ART="${ZHIJI_ART:-$ROOT/pkg/zhiji/art}"
[ -d "$ART" ] || { echo "art dir missing: $ART" >&2; exit 1; }
cd "$ART"

duotone() {
  local src="$1" color="$2" out="$3"
  magick "$src" -flop -colorspace Gray -fill "$color" -tint 100% -depth 8 -strip "$out"
}

duotone gluttony.png      '#c1272d' blood_rage.png
duotone the_missing.png   '#3a8fd6' blood_lance.png
duotone balance_blade.png '#2f8fb3' poise.png

for key in blood_rage blood_lance poise; do
  magick "$key.png" -modulate 122,112,100 -fill '#e2b53a' -tint 35% -colorize 8% -depth 8 -strip "${key}_up.png"
done

echo "red form art: blood_rage(.png/_up) blood_lance(.png/_up) poise(.png/_up) -> $ART"
