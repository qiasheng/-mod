#!/usr/bin/env bash
# 3.3.84（第 27 轮 W2 闪避流）：「预判」的派生卡图、升级卡图与能力图标（本地美术，不入 git）。
#
# 用法（仓库根目录）：
#   tools/art/make-foretell-art.sh
#   ZHIJI_ART=/path/to/art tools/art/make-foretell-art.sh
# 依赖：ImageMagick 7（magick）。
#
# 来源：全部派生自项目既有本地卡图/图标（自有/已授权在 mod 内使用的素材），
#       只做水平翻转、色相偏移与升级图公式，不改动源文件。
#   foretell.png            <- dodge_whirl.png     （水平翻转 + 冷青色调：从“回旋”的红影改为“预判”的冷光）
#   foretell_up.png         <- foretell.png        （沿用 make-up-art.sh 的保留黑底金色公式）
#   icon_buff_foretell.png  <- icon_buff_dodge_chance.png（能力栏图标：色相偏移到冷青，与红色系图标区分）
set -euo pipefail
ROOT="${ZHIJI_ROOT:-/home/firefly/zhiji-project}"
ART="${ZHIJI_ART:-$ROOT/pkg/zhiji/art}"
[ -d "$ART" ] || { echo "art dir missing: $ART" >&2; exit 1; }
cd "$ART"

magick dodge_whirl.png -flop -modulate 100,115,195 -depth 8 -strip foretell.png
magick foretell.png -modulate 122,112,100 -fill '#e2b53a' -tint 35% -colorize 8% -depth 8 -strip foretell_up.png
magick icon_buff_dodge_chance.png -modulate 100,120,195 -depth 8 -strip icon_buff_foretell.png

echo "foretell art: foretell(.png/_up) icon_buff_foretell.png -> $ART"
