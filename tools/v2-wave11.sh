#!/usr/bin/env bash
# 吱咿 Zhiji —— 3.3.112 饥约 B 批 V2 门禁（独立脚本；HUD「饥约 N」提示；基于 wave9 框架）
#
# 覆盖（docs/优化/饥约-实现设计.md §4.3 / 3.3.112）：
#   hud0     0 级：t:hudtext contract=0 contractHint=[]；t:hudtest 纯函数 contract0/1/3/5/9；
#            HUD 0 级不追加任何新段（文本层由 t:hudtext 断言；逐像素对比在 V3 截图）。
#   hud3     3 级：unlock5 → select3 → apply:3，战斗中 t:hudtext contract=3 contractHint=[饥约 3]。
#   hud5     5 级：apply:5，t:hudtext contract=5 contractHint=[饥约 5]；并验证 5 级药水栏 3->2 快照仍在。
#   hudback  apply:3 后再 apply:0（同局）：t:hudtext contract=0 contractHint=[]（>0 才显示、0 级回退）。
#   hud2     2 级：t:hudtext contract=2 contractHint=[饥约 2]；t:famine loss=ceil(max*7%) 自然预览路径（与 HUD SelfK 同源）。
# 用法（仓库根）：
#   tools/v2-wave11.sh [--base r35reg-profile] [--prefix w11] [--only hud0,hud3,hud5,hudback,hud2]
#                     [--evidence DIR] [--keep]
# GPU：ZHIJI_TESTENV=/home/firefly/zhiji-testenv-gpu tools/v2-wave11.sh
set -uo pipefail

ROOT="${ZHIJI_ROOT:-/home/firefly/zhiji-project}"
TESTENV="${ZHIJI_TESTENV:-/home/firefly/zhiji-testenv}"
BASE="r35reg-profile"
PREFIX="w11"
ONLY="hud0,hud3,hud5,hudback,hud2"
EVIDENCE=""
KEEP=0

while [ $# -gt 0 ]; do
    case "$1" in
        --base) BASE="${2:?}"; shift 2 ;;
        --prefix) PREFIX="${2:?}"; shift 2 ;;
        --only) ONLY="${2:?}"; shift 2 ;;
        --evidence) EVIDENCE="${2:?}"; shift 2 ;;
        --keep) KEEP=1; shift ;;
        -h|--help) sed -n '2,18p' "$0"; exit 0 ;;
        *) echo "v2-wave11: unknown option $1" >&2; exit 2 ;;
    esac
done

STAMP="$(date +%Y%m%d-%H%M%S)"
[ -n "$EVIDENCE" ] || EVIDENCE="$TESTENV/evidence/wave11-$PREFIX-$STAMP"
mkdir -p "$EVIDENCE"
REPORT="$EVIDENCE/report.txt"
: > "$REPORT"

FAIL=0
CHECKS=0
S=""
P=""
ACTIVE=0

record() { printf '%s\n' "$*" | tee -a "$REPORT"; }
pass() { CHECKS=$((CHECKS + 1)); record "PASS $*"; }
fail() { CHECKS=$((CHECKS + 1)); FAIL=1; record "FAIL $*"; }

check_has() { # name haystack needle
    if printf '%s' "$2" | grep -qF -- "$3"; then pass "$1"; else fail "$1 (missing: $3; got: $(printf '%s' "$2" | tail -c 240))"; fi
}
check_eq() { # name got want
    if [ "$2" = "$3" ]; then pass "$1=$2"; else fail "$1 (got: $2, want: $3)"; fi
}
glog() { echo "$TESTENV/runs/$S/work/game.log"; }
v2() { V2_SESSION="$S" V2_PROFILE="$P" ZHIJI_TESTENV="$TESTENV" V2_START_WAIT="${V2_START_WAIT:-240}" bash "$ROOT/tools/v2.sh" "$@"; }

stop_sess() {
    local label="$1"
    if [ "$ACTIVE" = "1" ]; then
        if [ "$KEEP" = "0" ]; then
            v2 evidence "$EVIDENCE/$label" >> "$REPORT" 2>&1 || true
            v2 stop >/dev/null 2>&1 || true
        else
            v2 evidence "$EVIDENCE/$label" >> "$REPORT" 2>&1 || true
            record "KEEP session=$S (profile=$P)"
        fi
        ACTIVE=0
    fi
}
cleanup() { stop_sess "cleanup"; }
trap cleanup EXIT

clean_profile() {
    python3 "$ROOT/tools/oldsave.py" --testenv "$TESTENV" --base "$BASE" --name "$P" --force \
        --remove-relic CRIMSON_CRADLE --remove-relic SATED_STOMACH --remove-relic SHADOW_CLOAK \
        --remove-relic BLOOD_HOURGLASS --remove-relic BLACK_NAPKIN --remove-relic DINNER_BELL \
        --remove-relic MEAT_ON_THE_BONE "$@" >> "$REPORT" 2>&1
}

start_sess() {
    local label="$1"
    mkdir -p "$EVIDENCE/$label"
    if v2 start > "$EVIDENCE/$label/start.log" 2>&1; then ACTIVE=1; pass "start [$label] session=$S profile=$P"; return 0; fi
    fail "start [$label] (see $EVIDENCE/$label/start.log)"; tail -n 12 "$EVIDENCE/$label/start.log" | tee -a "$REPORT" >/dev/null; v2 stop >/dev/null 2>&1 || true; return 1
}

CASE_OUT=""
case_cmd() { # name text pattern timeout
    local name="$1" text="$2" pat="$3" tmo="${4:-40}" out rc
    out=$(v2 cmd "$text" "$pat" "$tmo" 2>&1); rc=$?; CASE_OUT="$out"
    if [ "$rc" -eq 0 ]; then pass "$name | $text"; else fail "$name | $text (timeout /$pat/)"; printf '%s\n' "$out" | tail -n 5 | sed 's/^/    /' >> "$REPORT"; fi
    return "$rc"
}
wait_log() { # name pattern timeout
    local name="$1" pat="$2" tmo="${3:-90}" out rc
    out=$(v2 wait "$pat" "$tmo" 2>&1); rc=$?
    if [ "$rc" -eq 0 ]; then pass "$name | wait /$pat/"; else fail "$name | wait /$pat/"; printf '%s\n' "$out" | tail -n 5 | sed 's/^/    /' >> "$REPORT"; fi
    return "$rc"
}
enter_combat() { # label
    local label="$1"
    case_cmd "$label continue" "press:continue" "room entered: CombatRoom" 180 || return 1
    wait_log "$label turn" "turn start sync" 90 || return 1
    sleep 4
    return 0
}
hp_max() { printf '%s\n' "$1" | grep -oE "php=[0-9]+/[0-9]+" | head -n 1 | cut -d/ -f2; }
ceil_pct() { echo $(( ($1 * $2 + 99) / 100 )); }
hudtest_expect() {
    printf '%s' 't:hudtest war=\[下次变身→红神·战（攻3/守0） +变身就绪\] guard=\[下次变身→红神·守（攻0/守3）\] balance=\[下次变身→红神·均（攻1/守1）\] shroud=\[黄金寿衣：永久幼年\] red=\[攻3/守1\] contract0=\[\] contract1=\[饥约 1\] contract3=\[饥约 3\] contract5=\[饥约 5\] contract9=\[饥约 5\]'
}

# ------------------------------------------------------------------ hud0 ----
scenario_hud0() {
    local label="hud0" line
    S="${PREFIX}hud0"; P="${PREFIX}-hud0-profile"
    record "== $label session=$S profile=$P"
    if ! clean_profile; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    case_cmd "$label hudtest" "t:hudtest" "$(hudtest_expect)" 30
    case_cmd "$label hudtext" "t:hudtext" "t:hudtext form=Normal" 30
    line=$(grep -E 't:hudtext form=' "$(glog)" | tail -n 1); record "  $line"
    check_has "$label contract=0" "$line" " contract=0 "
    check_has "$label contractHint=[]" "$line" "contractHint=[]"
    case_cmd "$label run contract" "t:contract" "t:contract level=0 unlocked=1 select=0 label=关 run=0 runLabel=关" 30
    stop_sess "$label"
}

# ------------------------------------------------------------------ hud3 ----
scenario_hud3() {
    local label="hud3" line
    S="${PREFIX}hud3"; P="${PREFIX}-hud3-profile"
    record "== $label session=$S profile=$P"
    if ! clean_profile; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    case_cmd "$label unlock" "t:contract:unlock:5" "t:contract unlock unlocked=5 select=0" 30
    case_cmd "$label select3" "t:contract:3" "t:contract select=3 label=3 级 慢宴" 30
    case_cmd "$label apply3" "t:contract:apply:3" "t:contract applied level=3 relic=ok " 30 || { stop_sess "$label"; return; }
    sleep 2
    case_cmd "$label hudtext" "t:hudtext" "contractHint=\[饥约 3\]" 30
    line=$(grep -E 't:hudtext form=' "$(glog)" | tail -n 1); record "  $line"
    check_has "$label contract=3" "$line" " contract=3 "
    check_has "$label contractHint=[饥约 3]" "$line" "contractHint=[饥约 3]"
    case_cmd "$label run contract" "t:contract" "t:contract level=3 unlocked=5 select=3 label=3 级 慢宴 run=3 runLabel=3 级 慢宴" 30
    stop_sess "$label"
}

# ------------------------------------------------------------------ hud5 ----
scenario_hud5() {
    local label="hud5" line pot
    S="${PREFIX}hud5"; P="${PREFIX}-hud5-profile"
    record "== $label session=$S profile=$P"
    if ! clean_profile; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    case_cmd "$label unlock" "t:contract:unlock:5" "t:contract unlock unlocked=5 select=0" 30
    case_cmd "$label select5" "t:contract:5" "t:contract select=5 label=5 级 无归" 30
    case_cmd "$label apply5" "t:contract:apply:5" "t:contract applied level=5 relic=ok " 30 || { stop_sess "$label"; return; }
    line=$(grep -F 't:contract applied level=5' "$(glog)" | tail -n 1)
    pot=$(printf '%s\n' "$line" | sed -nE 's/.*potionSlots=([0-9]+->[0-9]+).*/\1/p')
    check_eq "$label 5级 potionSlots 3->2" "$pot" "3->2"
    sleep 2
    case_cmd "$label hudtext" "t:hudtext" "contractHint=\[饥约 5\]" 30
    line=$(grep -E 't:hudtext form=' "$(glog)" | tail -n 1); record "  $line"
    check_has "$label contract=5" "$line" " contract=5 "
    check_has "$label contractHint=[饥约 5]" "$line" "contractHint=[饥约 5]"
    stop_sess "$label"
}

# --------------------------------------------------------------- hudback ----
scenario_hudback() {
    local label="hudback" line
    S="${PREFIX}hudback"; P="${PREFIX}-hudback-profile"
    record "== $label session=$S profile=$P"
    if ! clean_profile; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    case_cmd "$label unlock" "t:contract:unlock:5" "t:contract unlock unlocked=5 select=0" 30
    case_cmd "$label apply3" "t:contract:apply:3" "t:contract applied level=3 relic=ok " 30 || { stop_sess "$label"; return; }
    sleep 1
    case_cmd "$label hudtext3" "t:hudtext" "contractHint=\[饥约 3\]" 30
    # 同一局把快照改回 0（模拟 0 级回退/重开）：HUD 应回到不追加
    case_cmd "$label apply0" "t:contract:apply:0" "t:contract applied level=0 relic=ok " 30 || { stop_sess "$label"; return; }
    sleep 2
    case_cmd "$label hudtext0" "t:hudtext" "contractHint=\[\]" 30
    line=$(grep -E 't:hudtext form=' "$(glog)" | tail -n 1); record "  $line"
    check_has "$label contract=0" "$line" " contract=0 "
    check_has "$label contractHint=[]" "$line" "contractHint=[]"
    stop_sess "$label"
}

# ------------------------------------------------------------------ hud2 ----
scenario_hud2() {
    local label="hud2" line maxh loss exp
    S="${PREFIX}hud2"; P="${PREFIX}-hud2-profile"
    record "== $label session=$S profile=$P"
    if ! clean_profile; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    case_cmd "$label unlock" "t:contract:unlock:5" "t:contract unlock unlocked=5 select=0" 30
    case_cmd "$label apply2" "t:contract:apply:2" "t:contract applied level=2 relic=ok " 30 || { stop_sess "$label"; return; }
    sleep 1
    case_cmd "$label hudtext" "t:hudtext" "contractHint=\[饥约 2\]" 30
    line=$(grep -E 't:hudtext form=' "$(glog)" | tail -n 1)
    check_has "$label contract=2" "$line" " contract=2 "
    check_has "$label contractHint=[饥约 2]" "$line" "contractHint=[饥约 2]"
    # 2 级自伤 7%：HUD 与 FaminePower/t:famine 同源 SelfK（t:hudtext 不直接给 selfLoss；用 t:famine 验证 7% 路径仍在）
    case_cmd "$label never" "t:forcedodge:never" "t:forcedodge force=False never=True" 30
    case_cmd "$label pulse" "pulse:400" "debug pulse \+400" 30
    case_cmd "$label state" "state" "state form=" 30
    line=$(grep -E ' state form=' "$(glog)" | tail -n 1); maxh=$(hp_max "$line")
    case_cmd "$label famine" "t:famine" "t:famine hunger=100 loss=" 30 || { stop_sess "$label"; return; }
    line=$(grep -E 't:famine hunger=100 loss=[0-9]+' "$(glog)" | tail -n 1)
    loss=$(printf '%s\n' "$line" | sed -nE 's/.*t:famine hunger=100 loss=([0-9]+).*/\1/p')
    exp=$(ceil_pct "$maxh" 7)
    record "  $line (expected ceil($maxh*7%)=$exp)"
    check_eq "$label 2级 famine loss=ceil(max*7%)" "$loss" "$exp"
    stop_sess "$label"
}

want() { printf '%s' ",$ONLY," | grep -qF ",$1,"; }

record "wave11 prefix=$PREFIX base=$BASE only=$ONLY start=$STAMP"
if want hud0; then scenario_hud0; fi
if want hud3; then scenario_hud3; fi
if want hud5; then scenario_hud5; fi
if want hudback; then scenario_hudback; fi
if want hud2; then scenario_hud2; fi
record "wave11 RESULT: $( [ "$FAIL" = "0" ] && echo PASS || echo FAIL ) checks=$CHECKS fail=$FAIL evidence=$EVIDENCE"
exit "$FAIL"
