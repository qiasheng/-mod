#!/usr/bin/env bash
# 吱咿 Zhiji —— 3.3.105 药水池补全固定门禁（独立脚本，不改 tools/v2.sh 的固定回归）
#
# 覆盖（第 46 轮，3.3.105）：
#   reapoil   回镰油（Common）：幼年形态 +25 收割（reap 0→25）；红神形态改为 +5 自助餐且收割不变。
#   foretell  预判露（Uncommon）：+2 层【预判】；两次 hurt:10 均走 foretell dodge（各消耗 1 层、HP 不变）；
#             第三击不再闪避（HP 下降）。
#
# 用法（仓库根）：
#   tools/v2-wave8.sh [--base r35reg-profile] [--prefix w8] [--only reapoil,foretell]
#                     [--evidence DIR] [--keep]
# GPU 环境：ZHIJI_TESTENV=/home/firefly/zhiji-testenv-gpu tools/v2-wave8.sh
#
# 约定：每个场景从 r35reg-profile 复制隔离 profile、独立会话、结束 stop；不触碰主机真实存档/mods。
# 退出码：0=全部 PASS；1=有 FAIL 或启动失败。证据：默认 $TESTENV/evidence/wave8-<prefix>-<stamp>/。
set -uo pipefail

ROOT="${ZHIJI_ROOT:-/home/firefly/zhiji-project}"
TESTENV="${ZHIJI_TESTENV:-/home/firefly/zhiji-testenv}"
BASE="r35reg-profile"
PREFIX="w8"
ONLY="reapoil,foretell"
EVIDENCE=""
KEEP=0

while [ $# -gt 0 ]; do
    case "$1" in
        --base) BASE="${2:?}"; shift 2 ;;
        --prefix) PREFIX="${2:?}"; shift 2 ;;
        --only) ONLY="${2:?}"; shift 2 ;;
        --evidence) EVIDENCE="${2:?}"; shift 2 ;;
        --keep) KEEP=1; shift ;;
        -h|--help) sed -n '2,20p' "$0"; exit 0 ;;
        *) echo "v2-wave8: unknown option $1" >&2; exit 2 ;;
    esac
done

STAMP="$(date +%Y%m%d-%H%M%S)"
[ -n "$EVIDENCE" ] || EVIDENCE="$TESTENV/evidence/wave8-$PREFIX-$STAMP"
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

clean_profile() { # [extra oldsave args...]
    python3 "$ROOT/tools/oldsave.py" --testenv "$TESTENV" --base "$BASE" --name "$P" --force \
        --remove-relic CRIMSON_CRADLE --remove-relic SATED_STOMACH --remove-relic SHADOW_CLOAK \
        --remove-relic BLOOD_HOURGLASS --remove-relic BLACK_NAPKIN --remove-relic DINNER_BELL \
        --remove-relic MEAT_ON_THE_BONE "$@" >> "$REPORT" 2>&1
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

settle_turn() { # label
    wait_log "$1 turn" "turn start sync" 90
    sleep 5
}

field() { # state/powers line key -> integer
    printf '%s\n' "$1" | grep -oE " $2=[0-9]+" | head -n 1 | cut -d= -f2
}
php_of() { # state line -> current hp (integer)
    printf '%s\n' "$1" | grep -oE "php=[0-9]+/" | head -n 1 | cut -d= -f2 | cut -d/ -f1
}
power_of() { # powers line powerId -> amount (or "-")
    local v
    v=$(printf '%s\n' "$1" | grep -oE " $2=[0-9]+" | head -n 1 | cut -d= -f2)
    printf '%s' "${v:--}"
}

enter_combat() { # label
    local label="$1"
    case_cmd "$label continue" "press:continue" "room entered: CombatRoom" 180 || return 1
    settle_turn "$label" || return 1
    return 0
}

# -------------------------------------------------------------- reapoil ----
# 回镰油：幼年 +25 收割；红神 +5 自助餐（收割不变）。
scenario_reapoil() {
    local label="reapoil" line reap0 feast0 reap1 feast1 exp
    S="${PREFIX}reap"; P="${PREFIX}-reapoil-profile"
    record "== $label session=$S profile=$P"
    if ! clean_profile; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    case_cmd "$label state0" "state" "state form=" 30
    line=$(last_line "$CASE_OUT"); reap0=$(field "$line" reap); feast0=$(field "$line" feast)
    record "  before: reap=$reap0 feast=$feast0"
    case_cmd "$label give1" "t:potiongive:REAP_OIL" "t:potiongive REAP_OIL ok=True slot=0" 30 || { stop_sess "$label"; return; }
    case_cmd "$label use1" "t:potionuse:REAP_OIL" "potion reap red=False reap $reap0->$((reap0 + 25)) feast $feast0->$feast0" 60 || { stop_sess "$label"; return; }
    case_cmd "$label state1" "state" "state form=" 30
    line=$(last_line "$CASE_OUT"); reap1=$(field "$line" reap)
    check_eq "$label kid reap +25" "$reap1" "$(( reap0 + 25 ))"
    # 红神形态：改为 +5 自助餐，收割不变。
    case_cmd "$label evolve" "evolve" "debug evolve form=RedGod " 30 || { stop_sess "$label"; return; }
    case_cmd "$label state2" "state" "state form=RedGod " 30
    line=$(last_line "$CASE_OUT"); reap1=$(field "$line" reap); feast1=$(field "$line" feast)
    record "  red before: reap=$reap1 feast=$feast1"
    case_cmd "$label give2" "t:potiongive:REAP_OIL" "t:potiongive REAP_OIL ok=True slot=0" 30 || { stop_sess "$label"; return; }
    case_cmd "$label use2" "t:potionuse:REAP_OIL" "potion reap red=True reap $reap1->$reap1 feast $feast1->$((feast1 + 5))" 60 || { stop_sess "$label"; return; }
    case_cmd "$label state3" "state" "state form=RedGod " 30
    line=$(last_line "$CASE_OUT")
    check_eq "$label red reap unchanged" "$(field "$line" reap)" "$reap1"
    check_eq "$label red feast +5" "$(field "$line" feast)" "$(( feast1 + 5 ))"
    stop_sess "$label"
}

# ------------------------------------------------------------- foretell ----
# 预判露：+2 层预判；两次 hurt:10 均被预判闪避（HP 不变、层数 2→1→0）；第三击不再闪避（HP 下降）。
scenario_foretell() {
    local label="foretell" line php0 php1 php2 php3 n
    S="${PREFIX}ft"; P="${PREFIX}-foretell-profile"
    record "== $label session=$S profile=$P"
    if ! clean_profile; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    case_cmd "$label never" "t:forcedodge:never" "t:forcedodge force=False never=True" 30 || { stop_sess "$label"; return; }
    # 残影风铃：预判闪避走同一成功分支，每回合第一次闪避成功应抽 1 张牌。
    case_cmd "$label chime" "relic:afterimage_chime" "afterimage chime granted" 30 || { stop_sess "$label"; return; }
    case_cmd "$label state0" "state" "state form=" 30
    line=$(last_line "$CASE_OUT"); php0=$(php_of "$line")
    case_cmd "$label give" "t:potiongive:FORETELL_DEW" "t:potiongive FORETELL_DEW ok=True slot=0" 30 || { stop_sess "$label"; return; }
    case_cmd "$label use" "t:potionuse:FORETELL_DEW" "potion foretell \+2 now=2" 60 || { stop_sess "$label"; return; }
    case_cmd "$label powers0" "powers" "powers player\[ZHIJI\].*FORETELL_POWER=2" 30 || { stop_sess "$label"; return; }
    # 第一次受击：预判闪避，层数 2→1，HP 不变。
    case_cmd "$label hurt1" "hurt:10" "foretell dodge! chance=" 30 || { stop_sess "$label"; return; }
    sleep 1
    if grep -qF 'afterimage chime draw' "$(glog)" 2>/dev/null; then pass "$label foretell dodge triggers chime"; else fail "$label foretell dodge triggers chime (missing log)"; fi
    case_cmd "$label powers1" "powers" "powers player\[ZHIJI\]" 30
    check_eq "$label foretell 2->1" "$(power_of "$(last_line "$CASE_OUT")" FORETELL_POWER)" "1"
    case_cmd "$label state1" "state" "state form=" 30
    line=$(last_line "$CASE_OUT"); php1=$(php_of "$line")
    check_eq "$label hp unchanged on 1st foretell" "$php1" "$php0"
    # 第二次受击：预判闪避，层数 1→0，HP 不变。
    case_cmd "$label hurt2" "hurt:10" "foretell dodge! chance=" 30 || { stop_sess "$label"; return; }
    sleep 1
    case_cmd "$label powers2" "powers" "powers player\[ZHIJI\]" 30
    check_eq "$label foretell consumed" "$(power_of "$(last_line "$CASE_OUT")" FORETELL_POWER)" "-"
    case_cmd "$label state2" "state" "state form=" 30
    line=$(last_line "$CASE_OUT"); php2=$(php_of "$line")
    check_eq "$label hp unchanged on 2nd foretell" "$php2" "$php0"
    # 第三次受击：没有预判层数 → 不再闪避，HP 下降。
    case_cmd "$label hurt3" "hurt:10" "debug hurt 10" 30 || { stop_sess "$label"; return; }
    sleep 1
    case_cmd "$label state3" "state" "state form=" 30
    line=$(last_line "$CASE_OUT"); php3=$(php_of "$line")
    if [ "$php3" -lt "$php2" ]; then pass "$label hp dropped on 3rd hurt ($php2 -> $php3)"; else fail "$label hp dropped on 3rd hurt ($php2 -> $php3)"; fi
    n=$(grep -c 'foretell dodge! chance=' "$(glog)" 2>/dev/null || true)
    check_eq "$label foretell dodge count" "$n" "2"
    stop_sess "$label"
}

case ",$ONLY," in
    *,reapoil,*) scenario_reapoil ;;
esac
case ",$ONLY," in
    *,foretell,*) scenario_foretell ;;
esac

if [ "$FAIL" = 0 ]; then
    record "wave8: PASS checks=$CHECKS evidence=$EVIDENCE"
else
    record "wave8: FAIL checks=$CHECKS evidence=$EVIDENCE"
fi
exit "$FAIL"
