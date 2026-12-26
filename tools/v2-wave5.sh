#!/usr/bin/env bash
# 吱咿 Zhiji —— 第五波 P2 固定门禁（独立脚本，不改 tools/v2.sh 的 180 条固定回归）
#
# 覆盖（第五波只读审计的 P2 门禁缺口）：
#   harvest     Harvest 三形态：守/均/战各在独立会话击杀主目标，断言 feast=9 且 HARVEST 段
#               `kill bonus +2 feast` 恰好 1 次（守/均重复结算回归会变成 feast=16 / kill bonus=2）。
#   failobtain  Hatch 遗物发放注入失败：必须中止、恢复选项、未置 HatchSeen/未入包；重试成功。
#   ui          t:uistate：osty/玩家立绘挂在 ZhijiOstyLayer（NGame 默认画布、提示框之前）；
#               真实鼠标悬停顶栏遗物 → hudYield=True；移开 → hudYield=False tips=-；
#               出牌 summon_guest 后 ostySkinParent=ZhijiOstyLayer。
#   rare        自然 12% DOT 兜底必须命中且不能是任意非零率（dotFallback/dotEligible ∈ [0.02,0.35]）；
#               授予失控之心后 t:rare:500 → unboundInjected=500 unboundDistinct=24 unboundMissing=[]。
#
# 用法（仓库根）：
#   tools/v2-wave5.sh [--base r35reg-profile] [--prefix w5] [--only harvest,failobtain,ui,rare]
#                     [--evidence DIR] [--keep]
#   GPU 环境：ZHIJI_TESTENV=/home/firefly/zhiji-testenv-gpu tools/v2-wave5.sh
#
# 约定：每个场景独立复制隔离 profile、独立会话、结束 stop；不触碰主机真实存档/mods。
# 退出码：0=全部 PASS；1=有 FAIL 或启动失败。证据：默认 $TESTENV/evidence/wave5-<prefix>-<stamp>/。
set -uo pipefail

ROOT="${ZHIJI_ROOT:-/home/firefly/zhiji-project}"
TESTENV="${ZHIJI_TESTENV:-/home/firefly/zhiji-testenv}"
BASE="r35reg-profile"
PREFIX="w5"
ONLY="harvest,failobtain,ui,rare"
EVIDENCE=""
KEEP=0

while [ $# -gt 0 ]; do
    case "$1" in
        --base) BASE="${2:?}"; shift 2 ;;
        --prefix) PREFIX="${2:?}"; shift 2 ;;
        --only) ONLY="${2:?}"; shift 2 ;;
        --evidence) EVIDENCE="${2:?}"; shift 2 ;;
        --keep) KEEP=1; shift ;;
        -h|--help) sed -n '2,22p' "$0"; exit 0 ;;
        *) echo "v2-wave5: unknown option $1" >&2; exit 2 ;;
    esac
done

STAMP="$(date +%Y%m%d-%H%M%S)"
[ -n "$EVIDENCE" ] || EVIDENCE="$TESTENV/evidence/wave5-$PREFIX-$STAMP"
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
    if printf '%s' "$2" | grep -qF -- "$3"; then pass "$1"; else fail "$1 (missing: $3)"; fi
}
check_not_has() { # name haystack needle
    if printf '%s' "$2" | grep -qF -- "$3"; then fail "$1 (unexpected: $3)"; else pass "$1"; fi
}
check_re() { # name haystack extended-regex
    if printf '%s' "$2" | grep -qE -- "$3"; then pass "$1"; else fail "$1 (no match: $3)"; fi
}
last_line() { printf '%s\n' "$1" | grep -E '^\[(zhiji|INFO|WARN|ERROR)\] ' | tail -n 1; }
glog() { echo "$TESTENV/runs/$S/work/game.log"; }

v2() { V2_SESSION="$S" V2_PROFILE="$P" ZHIJI_TESTENV="$TESTENV" bash "$ROOT/tools/v2.sh" "$@"; }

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

new_profile() { # [extra oldsave args...]
    python3 "$ROOT/tools/oldsave.py" --testenv "$TESTENV" --base "$BASE" --name "$P" --force "$@" >> "$REPORT" 2>&1
}

start_sess() { # label
    local label="$1"
    mkdir -p "$EVIDENCE/$label"
    if v2 start > "$EVIDENCE/$label/start.log" 2>&1; then
        ACTIVE=1
        pass "start [$label] session=$S profile=$P"
        return 0
    fi
    fail "start [$label] (see $EVIDENCE/$label/start.log)"
    tail -n 12 "$EVIDENCE/$label/start.log" | tee -a "$REPORT" >/dev/null
    return 1
}

CASE_OUT=""
case_cmd() { # name text pattern timeout
    local name="$1" text="$2" pat="$3" tmo="${4:-40}" out rc
    out=$(v2 cmd "$text" "$pat" "$tmo" 2>&1)
    rc=$?
    CASE_OUT="$out"
    if [ "$rc" -eq 0 ]; then
        pass "$name | $text"
    else
        fail "$name | $text (timeout /$pat/)"
        printf '%s\n' "$out" | tail -n 5 | sed 's/^/    /' >> "$REPORT"
    fi
    return "$rc"
}

wait_log() { # name pattern timeout
    local name="$1" pat="$2" tmo="${3:-90}" out rc
    out=$(v2 wait "$pat" "$tmo" 2>&1)
    rc=$?
    if [ "$rc" -eq 0 ]; then
        pass "$name | wait /$pat/"
    else
        fail "$name | wait /$pat/"
        printf '%s\n' "$out" | tail -n 5 | sed 's/^/    /' >> "$REPORT"
    fi
    return "$rc"
}

# 等首回合抽牌/红神替换手牌（reddraw done）落定再给牌：
# 实测 room entered 后立刻 rform+give:HARVEST，turn-start 的红神抽牌会在 ~1s 后把刚给的
# HARVEST 冲掉（debug play: HARVEST not in hand）；等待 turn start sync 后再静置 5s 稳定。
settle_turn() { # label
    wait_log "$1 turn" "turn start sync" 90
    sleep 5
}

scenario_harvest() {
    local spec=("guard:Guard:g" "balance:Balance:b" "war:War:w")
    local entry form formcap suffix label before seg cl kb line
    for entry in "${spec[@]}"; do
        IFS=':' read -r form formcap suffix <<< "$entry"
        S="${PREFIX}h${suffix}"
        P="${PREFIX}-h-${form}-profile"
        label="harvest-$form"
        record "== $label session=$S profile=$P"
        if ! new_profile; then fail "$label newprofile"; continue; fi
        start_sess "$label" || { stop_sess "$label"; continue; }
        case_cmd "$label continue" "press:continue" "room entered: CombatRoom" 180 || { stop_sess "$label"; continue; }
        settle_turn "$label"
        case_cmd "$label rform" "rform:$form" "debug rform=$formcap form=RedGod" 30
        case_cmd "$label reap" "reap:100" "debug reap=100" 30
        case_cmd "$label give" "give:HARVEST" "debug give HARVEST ok=True" 30
        case_cmd "$label ehp" "ehp:20" "debug ehp=20" 30
        sleep 1
        before=$(wc -l < "$(glog)" 2>/dev/null || echo 0)
        case_cmd "$label play" "play:HARVEST" "cpldone HARVEST" 120
        sleep 1
        seg=$(tail -n +$((before + 1)) "$(glog)" 2>/dev/null || true)
        cl=$(printf '%s\n' "$seg" | grep -F 'cpldone HARVEST' | tail -n 1)
        check_has "$label feast=9" "$cl" " feast=9 "
        check_has "$label form=$formcap" "$seg" "harvest form=$formcap"
        kb=$(printf '%s\n' "$seg" | grep -cF 'kill bonus +2 feast' || true)
        if [ "$kb" = "1" ]; then pass "$label kill bonus count=1"; else fail "$label kill bonus count=$kb (expect 1; guard/balance double reward regression)"; fi
        printf '%s\n' "$seg" | grep -E 'harvest |kill bonus|cpldone HARVEST' > "$EVIDENCE/$label/excerpt.txt" 2>/dev/null || true
        stop_sess "$label"
    done
}

scenario_failobtain() {
    S="${PREFIX}obt"
    P="${PREFIX}-obt-profile"
    local label="failobtain" line
    record "== $label session=$S profile=$P (no-flags 旧档，HatchSeen=0)"
    if ! new_profile --no-flags; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    case_cmd "$label continue" "press:continue" "room entered: CombatRoom" 180 || { stop_sess "$label"; return; }
    case_cmd "$label hatch" "hatch" "hatch room ok=True" 180
    sleep 2
    case_cmd "$label event" "t:event" "t:event host=Reflections title=孵化完成 options=2" 60
    case_cmd "$label inject" "t:failobtain:UNBOUND_HEART" "t:failobtain key=UNBOUND_HEART" 30
    case_cmd "$label abort" "press:签下名字" "hatch accept aborted: heart obtain failed, restoring options" 60
    sleep 2
    case_cmd "$label event_open" "t:event" "t:event host=Reflections title=孵化完成 options=2 .*finished=False" 30
    case_cmd "$label flags0" "t:hatchlate" "t:hatchlate title=.*seen=False.*heart=False" 30
    case_cmd "$label relics0" "relics" "relics: " 30
    line=$(last_line "$CASE_OUT")
    check_not_has "$label no heart after fail" "$line" "UNBOUND_HEART"
    case_cmd "$label retry" "press:签下名字" "hatch accepted: enchanted" 60
    case_cmd "$label flags1" "t:hatchlate" "t:hatchlate title=.*seen=True.*heart=True" 30
    case_cmd "$label relics1" "relics" "relics: " 30
    line=$(last_line "$CASE_OUT")
    check_has "$label heart after retry" "$line" "UNBOUND_HEART"
    stop_sess "$label"
}

scenario_ui() {
    S="${PREFIX}ui"
    P="${PREFIX}-ui-profile"
    local label="uistate" line input
    input="$TESTENV/bin/input.sh"
    record "== $label session=$S profile=$P"
    if ! new_profile; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    case_cmd "$label continue" "press:continue" "room entered: CombatRoom" 180 || { stop_sess "$label"; return; }
    settle_turn "$label"
    sleep 3
    case_cmd "$label layer" "t:uistate" "t:uistate .*ostyParent=Game" 30
    line=$(last_line "$CASE_OUT")
    check_has "$label overlay parent=ZhijiOstyLayer" "$line" "overlayParent=ZhijiOstyLayer"
    case_cmd "$label give summon" "give:SUMMON_GUEST" "debug give SUMMON_GUEST ok=True" 30
    case_cmd "$label play summon" "play:SUMMON_GUEST" "cpldone SUMMON_GUEST" 120
    sleep 2
    case_cmd "$label osty skin" "t:uistate" "t:uistate .*ostySkinParent=ZhijiOstyLayer" 30
    if [ -x "$input" ]; then
        "$input" --session "$S" mousemove 42 120 >/dev/null 2>&1 || record "WARN input mousemove relic failed"
        sleep 2
        case_cmd "$label relic hover" "t:uistate" "t:uistate .*hudYield=True" 30
        check_has "$label relic hover tips" "$(last_line "$CASE_OUT")" "HoverTip:"
        "$input" --session "$S" mousemove 960 60 >/dev/null 2>&1 || record "WARN input mousemove away failed"
        sleep 2
        case_cmd "$label away" "t:uistate" "t:uistate .*hudYield=False" 30
        check_has "$label away tips=-" "$(last_line "$CASE_OUT")" "tips=-"
    else
        fail "$label input.sh not executable: $input"
    fi
    stop_sess "$label"
}

scenario_rare() {
    S="${PREFIX}rare"
    P="${PREFIX}-rare-profile"
    local label="rare" line elig fb ratio
    record "== $label session=$S profile=$P"
    if ! new_profile; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    case_cmd "$label continue" "press:continue" "room entered: CombatRoom" 180 || { stop_sess "$label"; return; }
    case_cmd "$label natural" "t:rare:400" "t:rare rolls=400 " 150
    line=$(last_line "$CASE_OUT")
    check_has "$label rolls=400" "$line" "rolls=400"
    check_re "$label maxBefore=1 maxAfter=1" "$line" 'maxBefore=1 maxAfter=1'
    check_has "$label unbound=False" "$line" "unbound=False"
    check_has "$label gated=0" "$line" "gated=0"
    check_has "$label redgod=0" "$line" "redgod=0"
    elig=$(printf '%s\n' "$line" | sed -nE 's/.* dotEligible=([0-9]+).*/\1/p')
    fb=$(printf '%s\n' "$line" | sed -nE 's/.* dotFallback=([0-9]+).*/\1/p')
    if [ -n "$elig" ] && [ -n "$fb" ] && [ "$elig" -gt 0 ]; then
        # 12% 兜底：400 次下 dotEligible≈100、dotFallback≈12；要求比例在 [0.02,0.35]
        # （1% 期望 1 次、50% 期望 50 次都会失败）；用 awk 做浮点比较。
        ratio=$(awk -v f="$fb" -v e="$elig" 'BEGIN { printf "%.4f", f / e }')
        if awk -v f="$fb" -v e="$elig" 'BEGIN { r=f/e; exit !(r>=0.02 && r<=0.35) }'; then
            pass "$label 12% rate dotFallback=$fb dotEligible=$elig ratio=$ratio"
        else
            fail "$label 12% rate dotFallback=$fb dotEligible=$elig ratio=$ratio (expect 0.02..0.35)"
        fi
    else
        fail "$label cannot parse dotEligible/dotFallback (elig='$elig' fb='$fb')"
    fi
    case_cmd "$label grant unbound" "relic:unbound_heart" "debug relic unbound heart" 30
    sleep 1
    case_cmd "$label unbound" "t:rare:500" "t:rare rolls=500 " 150
    line=$(last_line "$CASE_OUT")
    check_has "$label unbound=True" "$line" "unbound=True"
    check_has "$label unboundInjected=500" "$line" "unboundInjected=500"
    check_has "$label unboundDistinct=24" "$line" "unboundDistinct=24"
    check_has "$label unboundMissing=[]" "$line" "unboundMissing=[]"
    check_re "$label maxBefore=1 maxAfter=1 (unbound)" "$line" 'maxBefore=1 maxAfter=1'
    check_has "$label gated=0 (unbound)" "$line" "gated=0"
    check_has "$label redgod=0 (unbound)" "$line" "redgod=0"
    stop_sess "$label"
}

want() { case ",$ONLY," in *",$1,"*) return 0 ;; *) return 1 ;; esac; }

record "# zhiji wave5 gates prefix=$PREFIX base=$BASE testenv=$TESTENV $(date '+%F %T')"
if want harvest; then scenario_harvest; fi
if want failobtain; then scenario_failobtain; fi
if want ui; then scenario_ui; fi
if want rare; then scenario_rare; fi

if [ "$FAIL" = "0" ]; then
    record "RESULT PASS checks=$CHECKS -> $REPORT"
    exit 0
fi
record "RESULT FAIL checks=$CHECKS -> $REPORT"
exit 1
