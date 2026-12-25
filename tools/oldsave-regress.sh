#!/usr/bin/env bash
# 吱咿 Zhiji —— 旧档 flags 自动回归（O-35 余项 / R2-01）
#
# 流程（全程隔离容器，不碰主机 Steam/桌面/真实存档/真实 mods）：
#   1. 从 --base 存档（默认 r16b-profile：带 ZhijiRunFlags=1、无 UnboundHeart 的战斗中存档）
#      用 tools/oldsave.py --no-flags 复制出「缺 flags」旧档样本（模拟 3.3.55 及更早），
#      再以该样本为 base 用 --flags N 写回 flags，得到「有 flags」样本——删/写两个方向都被覆盖。
#   2. 逐样本启动隔离会话 → press:continue → 断言：
#        nofl : force hatch cache=True  → room entered: CombatRoom → hatch → hatch room ok=True
#        fl   : force hatch cache=False → room entered: CombatRoom（且不进孵化事件）
#   3. 复制日志/存档/截图到 evidence/，停止并删除容器，写 PASS/FAIL 报告；任一 FAIL 退出码非 0。
#
# 用法：
#   tools/oldsave-regress.sh [--base r16b-profile] [--session r17old] [--flags 1] [--report FILE]
#   tools/v2.sh regress-old --base r16b-profile --session r17old       # 等价包装
#
# 注意：每个样本从 press:continue 到读档进战斗约 3~4 分钟（容器内 llvmpipe 预加载 ~195s），
# 默认单样本超时 360s；两样本串行执行。失败时也会在 EXIT trap 里停止两个会话。
set -uo pipefail

ROOT="${ZHIJI_ROOT:-/home/firefly/zhiji-project}"
TESTENV="${ZHIJI_TESTENV:-/home/firefly/zhiji-testenv}"
BASE="r16b-profile"
SESSION="oldsave"
FLAGS="1"
REPORT=""

while [ $# -gt 0 ]; do
    case "$1" in
        --base) BASE="${2:?--base needs a profile name}"; shift 2 ;;
        --session) SESSION="${2:?--session needs a value}"; shift 2 ;;
        --flags) FLAGS="${2:?--flags needs an int}"; shift 2 ;;
        --report) REPORT="${2:?--report needs a path}"; shift 2 ;;
        -h|--help) sed -n '2,20p' "$0"; exit 0 ;;
        *) echo "oldsave-regress: unknown option '$1'" >&2; exit 2 ;;
    esac
done

NOFLAGS_SESSION="${SESSION}-nofl"
FLAGS_SESSION="${SESSION}-fl"
NOFLAGS_PROFILE="ols-${SESSION}-nofl-profile"
FLAGS_PROFILE="ols-${SESSION}-fl-profile"
STAMP="$(date +%Y%m%d-%H%M%S)"
EV="${TESTENV}/evidence/oldsave-${SESSION}-${STAMP}"
[ -n "$REPORT" ] || REPORT="${TESTENV}/evidence/oldsave-${SESSION}-${STAMP}.txt"
mkdir -p "$EV"
fail=0
report() { echo "$*" | tee -a "$REPORT"; }

stop_sample() {
    V2_SESSION="$1" V2_PROFILE="$2" "$ROOT/tools/v2.sh" stop >/dev/null 2>&1 || true
}
cleanup() {
    stop_sample "$NOFLAGS_SESSION" "$NOFLAGS_PROFILE"
    stop_sample "$FLAGS_SESSION" "$FLAGS_PROFILE"
}
trap cleanup EXIT

[ -d "$TESTENV/saves/$BASE" ] || { echo "oldsave-regress: base profile missing: $TESTENV/saves/$BASE" >&2; exit 2; }

report "# zhiji oldsave flags regression $(date '+%F %T') base=$BASE flags=$FLAGS session=$SESSION"
report "# evidence: $EV"

# 先生成两个样本（在启动任何容器之前，避免运行中的游戏写脏样本）
if ! python3 "$ROOT/tools/oldsave.py" --testenv "$TESTENV" --base "$BASE" --name "$NOFLAGS_PROFILE" --no-flags --force >>"$REPORT" 2>&1; then
    report "FAIL prepare | oldsave.py --no-flags failed"
    exit 2
fi
if ! python3 "$ROOT/tools/oldsave.py" --testenv "$TESTENV" --base "$NOFLAGS_PROFILE" --name "$FLAGS_PROFILE" --flags "$FLAGS" --force >>"$REPORT" 2>&1; then
    report "FAIL prepare | oldsave.py --flags $FLAGS failed"
    exit 2
fi
report "# prepared: nofl=$NOFLAGS_PROFILE fl=$FLAGS_PROFILE"

run_sample() {
    # $1 label, $2 session, $3 profile, $4 expected "force hatch cache=..." line, $5 1=进入孵化事件验证
    local label="$1" sess="$2" prof="$3" expect="$4" do_hatch="$5"
    local dest="$EV/$label"
    local other
    mkdir -p "$dest"
    if [ "$expect" = "force hatch cache=True" ]; then other="force hatch cache=False"; else other="force hatch cache=True"; fi
    report "== $label session=$sess profile=$prof expect=[$expect]"
    if ! V2_SESSION="$sess" V2_PROFILE="$prof" "$ROOT/tools/v2.sh" start >"$dest/start.log" 2>&1; then
        report "FAIL $label | start failed (see $dest/start.log)"
        tail -n 8 "$dest/start.log" >>"$REPORT" 2>/dev/null || true
        fail=1
        stop_sample "$sess" "$prof"
        return
    fi
    local line
    if line=$(V2_SESSION="$sess" V2_PROFILE="$prof" "$ROOT/tools/v2.sh" cmd "press:continue" "$expect" 360 2>>"$dest/continue.err"); then
        report "PASS $label | continue -> $(printf '%s' "$line" | tail -n 1 | sed 's/^\[zhiji\] //')"
    else
        report "FAIL $label | press:continue did not log /$expect/ within 360s"
        fail=1
    fi
    if line=$(V2_SESSION="$sess" V2_PROFILE="$prof" "$ROOT/tools/v2.sh" wait "room entered: CombatRoom" 360 2>>"$dest/wait.err"); then
        report "PASS $label | $(printf '%s' "$line" | tail -n 1 | sed 's/^\[zhiji\] //')"
    else
        report "FAIL $label | room entered: CombatRoom not logged within 360s"
        fail=1
    fi
    if line=$(V2_SESSION="$sess" V2_PROFILE="$prof" "$ROOT/tools/v2.sh" cmd "state" "state form=" 60 2>>"$dest/state.err"); then
        report "PASS $label | $(printf '%s' "$line" | tail -n 1 | sed 's/^\[zhiji\] //')"
    else
        report "FAIL $label | state not logged"
        fail=1
    fi
    if [ "$do_hatch" = "1" ]; then
        if line=$(V2_SESSION="$sess" V2_PROFILE="$prof" "$ROOT/tools/v2.sh" cmd "hatch" "hatch room ok=True" 180 2>>"$dest/hatch.err"); then
            report "PASS $label | hatch -> $(printf '%s' "$line" | tail -n 1 | sed 's/^\[zhiji\] //')"
        else
            report "FAIL $label | hatch event room not entered within 180s"
            fail=1
        fi
        sleep 2
    fi
    V2_SESSION="$sess" V2_PROFILE="$prof" "$ROOT/tools/v2.sh" shot "$dest/final.png" >/dev/null 2>&1 || true
    V2_SESSION="$sess" V2_PROFILE="$prof" "$ROOT/tools/v2.sh" evidence "$dest" >/dev/null 2>&1 || true
    stop_sample "$sess" "$prof"

    # 复核落盘日志：期望分支出现、相反分支不得出现
    if [ -f "$dest/game.log" ]; then
        local n_expect n_other
        n_expect=$(grep -cF -- "$expect" "$dest/game.log" || true)
        n_other=$(grep -cF -- "$other" "$dest/game.log" || true)
        if [ "$n_expect" -ge 1 ] && [ "$n_other" -eq 0 ]; then
            report "PASS $label | game.log has [$expect] x$n_expect, opposite x0"
        else
            report "FAIL $label | game.log [$expect] x$n_expect, opposite [$other] x$n_other"
            fail=1
        fi
    else
        report "FAIL $label | evidence game.log missing ($dest/game.log)"
        fail=1
    fi
}

run_sample "nofl" "$NOFLAGS_SESSION" "$NOFLAGS_PROFILE" "force hatch cache=True" 1
run_sample "fl" "$FLAGS_SESSION" "$FLAGS_PROFILE" "force hatch cache=False" 0

# 清理残留检查（本轮容器已停；只看本脚本的两个会话，不干扰其它用户会话）
left=""
for sess in "$NOFLAGS_SESSION" "$FLAGS_SESSION"; do
    if podman container exists "sts2-headless-${sess}" 2>/dev/null; then left="$left sts2-headless-${sess}"; fi
done
if [ -n "$left" ]; then
    report "FAIL cleanup | containers still present:$left"
    fail=1
else
    report "PASS cleanup | containers stopped (${NOFLAGS_SESSION}, ${FLAGS_SESSION})"
fi

if [ "$fail" = 0 ]; then
    report "oldsave-regress: PASS -> $REPORT"
else
    report "oldsave-regress: FAIL -> $REPORT"
fi
exit "$fail"
