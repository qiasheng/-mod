#!/usr/bin/env bash
# 为缺少升级卡图的卡生成金色调 *_up.png（本地美术资源，不入 git）。
#
# 用法（仓库根目录）：
#   tools/art/make-up-art.sh            只补缺失的 _up 图
#   tools/art/make-up-art.sh --force    对全部 92 张卡重新生成升级图（会跳过 TEST_ 调试卡？不跳，按审计清单）
# 依赖：ImageMagick 7（magick）、.NET 9（dotnet9）、已构建 bin/zhiji.dll。
# 说明：候选清单来自 tools/audit 的 CharPatches.ArtCandidates（与运行时同一份映射）；
#       基础图缺失的卡不会生成（先补基础图）。新文件不会覆盖已有 _up，除非 --force。
set -euo pipefail
ROOT="${ZHIJI_ROOT:-/home/firefly/zhiji-project}"
ART="${ZHIJI_ART:-$ROOT/pkg/zhiji/art}"
DOTNET="${DOTNET:-/home/firefly/dotnet9/dotnet}"
FORCE=0
[ "${1:-}" = "--force" ] && FORCE=1

[ -d "$ART" ] || { echo "art dir missing: $ART" >&2; exit 1; }
[ -f "$ROOT/bin/zhiji.dll" ] || { echo "bin/zhiji.dll missing: build first" >&2; exit 1; }

args=()
[ "$FORCE" = 1 ] && args+=(--ignore-up)
line=$("$DOTNET" run --project "$ROOT/tools/audit" -c Release -- "${args[@]}" 2>/dev/null \
    | grep '^ART_UPFALLBACK ' || true)
if [ -z "$line" ]; then
    echo "no cards need _up art (already complete)"
    exit 0
fi
ids="${line#ART_UPFALLBACK }"
made=0; kept=0; skipped=0
IFS=',' read -ra arr <<< "$ids"
for id in "${arr[@]}"; do
    key="$(printf '%s' "$id" | tr 'A-Z' 'a-z')"
    [ "$key" = "zhiji_brace" ] && key="brace"
    base="$ART/$key.png"; up="$ART/${key}_up.png"
    if [ ! -f "$base" ]; then echo "skip $id (no $base)"; skipped=$((skipped+1)); continue; fi
    if [ -f "$up" ] && [ "$FORCE" != 1 ]; then kept=$((kept+1)); continue; fi
    # 3.3.63（R9-06）：改用「保留黑底」的亮度着色公式。
    # 旧公式 `-colorize 40%` 会把纯黑背景整体染成橄榄棕（与 45 张独立升级图的黑底风格不一致）；
    # `-tint` 按亮度着色，黑色仍是黑色，再用轻微 `-colorize` 统一暖色黑位。
    magick "$base" -modulate 122,112,100 -fill '#e2b53a' -tint 35% -colorize 8% -depth 8 -strip "$up"
    made=$((made+1))
done
echo "upgrade art: made=$made kept=$kept skipped=$skipped (list=$ids)"
