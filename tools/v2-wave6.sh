#!/usr/bin/env bash
# 吱咿 Zhiji —— 3.3.103 文案/P2 #9/#10 固定门禁（独立脚本，不改 tools/v2.sh 的固定回归）
#
# 覆盖（第 44 轮，3.3.103）：
#   chew      CHEW 改 0 费 4 伤 + 3 搏动：t:hand CHEW(0)；打出后 +3 搏动（按 /4 转饥饿）、替身 +1、攻计 +1。
#   dismember 断肢：血肉在场时失去至多 4 生命（至少留 1）；抽牌恒为 2（删掉不可达的“死亡再抽 1”死句）。
#   summon    召唤代价：血肉不在场时扣 2 生命（tear flesh -2 ×1）；已在场成长不再扣 2（×0）。
#   plate     无尽餐盘重做：变身保留 10 点替身并 +6 自助餐（pulse:400→hunger:0→evolve：feast=16 / stand=10）。
#   control   无餐盘对照：同序列 feast=13 / stand=0。
#   relic     猩红圣痕降 Uncommon：t:reliccheck poolCommon=8 poolUncommon=12 poolRare=8 poolStarter=1。
#
# 用法（仓库根）：
#   tools/v2-wave6.sh [--base r35reg-profile] [--prefix w6] [--only chew,dismember,summon,plate,control]
#                     [--evidence DIR] [--keep]
# GPU 环境：ZHIJI_TESTENV=/home/firefly/zhiji-testenv-gpu tools/v2-wave6.sh
#
# 约定：每个场景从 r35reg-profile 复制隔离 profile，并移除除初始遗物 FleshStilts 外的干扰遗物
#       （致命餐刀/餐巾/沙漏/开饭铃/饱食之胃/残影斗篷/第二次猩红摇篮/带骨肉），保证资源账本可判定；
#       独立会话、结束 stop；不触碰主机真实存档/mods。
# 退出码：0=全部 PASS；1=有 FAIL 或启动失败。证据：默认 $TESTENV/evidence/wave6-<prefix>-<stamp>/。
set -uo pipefail

ROOT="${ZHIJI_ROOT:-/home/firefly/zhiji-project}"
TESTENV="${ZHIJI_TESTENV:-/home/firefly/zhiji-testenv}"
BASE="r35reg-profile"
PREFIX="w6"
ONLY="chew,dismember,summon,plate,control,relic"
EVIDENCE=""
KEEP=0

while [ $# -gt 0 ]; do
    case "$1" in
        --base) BASE="${2:?}"; shift 2 ;;
        --prefix) PREFIX="${2:?}"; shift 2 ;;
        --only) ONLY="${2:?}"; shift 2 ;;
        --evidence) EVIDENCE="${2:?}"; shift 2 ;;
        --keep) KEEP=1; shift ;;
        -h|--help) sed -n '2,24p' "$0"; exit 0 ;;
        *) echo "v2-wave6: unknown option $1" >&2; exit 2 ;;
    esac
done

STAMP="$(date +%Y%m%d-%H%M%S)"
[ -n "$EVIDENCE" ] || EVIDENCE="$TESTENV/evidence/wave6-$PREFIX-$STAMP"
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
check_not_has() { # name haystack needle
    if printf '%s' "$2" | grep -qF -- "$3"; then fail "$1 (unexpected: $3)"; else pass "$1"; fi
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

# 只保留初始遗物 FleshStilts：把 r35reg 系基础档里其它 8 件遗物移出隔离副本（不动原档）。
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

field() { # state/cpldone line key -> integer
    printf '%s\n' "$1" | grep -oE " $2=[0-9]+" | head -n 1 | cut -d= -f2
}
osty_of() { # state line -> hp/max (or "-")
    printf '%s\n' "$1" | grep -oE "osty=[0-9]+/[0-9]+" | head -n 1 | cut -d= -f2
}
php_of() { # state line -> current hp (integer)
    printf '%s\n' "$1" | grep -oE "php=[0-9]+/" | head -n 1 | cut -d= -f2 | cut -d/ -f1
}

enter_combat() { # label
    local label="$1"
    case_cmd "$label continue" "press:continue" "room entered: CombatRoom" 180 || return 1
    settle_turn "$label" || return 1
    return 0
}

scenario_chew() {
    local label="chew" line p0 s0 a0 h0 expP expH expS expA
    S="${PREFIX}chew"; P="${PREFIX}-chew-profile"
    record "== $label session=$S profile=$P"
    if ! clean_profile; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    case_cmd "$label give" "give:CHEW" "debug give CHEW ok=True" 30 || { stop_sess "$label"; return; }
    sleep 1
    case_cmd "$label hand0" "t:hand" "t:hand .*CHEW\(0\)" 30
    case_cmd "$label state0" "state" "state form=" 30
    local st0="$CASE_OUT" line0
    line0=$(last_line "$st0")
    p0=$(field "$line0" pulse); s0=$(field "$line0" stand); a0=$(field "$line0" atk); h0=$(field "$line0" hunger)
    record "  before: pulse=$p0 stand=$s0 atk=$a0 hunger=$h0"
    case_cmd "$label play" "play:CHEW" "cpldone CHEW" 120 || { stop_sess "$label"; return; }
    sleep 1
    line=$(last_line "$CASE_OUT")
    expP=$(( (p0 + 3) % 4 )); expH=$(( h0 + (p0 + 3) / 4 )); expS=$(( s0 + 1 )); [ "$expS" -gt 20 ] && expS=20; expA=$(( a0 + 1 ))
    check_has "$label pulse" "$line" " pulse=$expP "
    check_has "$label hunger" "$line" " hunger=$expH "
    check_has "$label stand" "$line" " stand=$expS "
    check_has "$label atk" "$line" " atk=$expA "
    case_cmd "$label state1" "state" "state form=" 30
    check_has "$label state atk" "$(last_line "$CASE_OUT")" " atk=$expA "
    stop_sess "$label"
}

scenario_dismember() {
    local label="dismember" hp i line
    S="${PREFIX}dis"; P="${PREFIX}-dismember-profile"
    record "== $label session=$S profile=$P"
    if ! clean_profile; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    # 血肉/眷属继承 10% 闪避：断肢的自损会被闪避吃掉（r55 首跑 6→6/6→2/2），先关掉强制闪避再测。
    case_cmd "$label neverdodge" "t:forcedodge:never" "t:forcedodge force=False never=True" 30 || { stop_sess "$label"; return; }
    # 加餐（不在场→直接召唤）以 6 生命召唤血肉（比唤醒血肉 12 少一半，3 次断肢即可到 1 血，手牌不溢出）。
    case_cmd "$label giveHelp" "give:SECOND_HELPING" "debug give SECOND_HELPING ok=True" 30 || { stop_sess "$label"; return; }
    sleep 1
    case_cmd "$label playHelp" "play:SECOND_HELPING" "cpldone SECOND_HELPING" 120 || { stop_sess "$label"; return; }
    sleep 2
    case_cmd "$label stateHelp" "state" "osty=6/6" 30
    check_eq "$label osty after second helping" "$(osty_of "$(last_line "$CASE_OUT")")" "6/6"
    # 断肢：6→2（-4）、2→1（-1，至少留 1）、1→1（代价 0，不再掉血）；三次都抽 2，无“死亡额外抽 1”。
    for i in 0 1 2; do
        case_cmd "$label giveDis$i" "give:DISMEMBER" "debug give DISMEMBER ok=True" 30 || { stop_sess "$label"; return; }
        sleep 1
        case_cmd "$label playDis$i" "play:DISMEMBER" "cpldone DISMEMBER" 120 || { stop_sess "$label"; return; }
        sleep 1
        case "$i" in
            0) hp=2 ;;
            1) hp=1 ;;
            *) hp=1 ;;
        esac
        case_cmd "$label stateDis$i" "state" "osty=$hp/6" 30
        check_eq "$label osty play$i" "$(osty_of "$(last_line "$CASE_OUT")")" "$hp/6"
    done
    line=$(grep -c 'dismember draw=2' "$(glog)" 2>/dev/null || true)
    check_eq "$label draw=2 count" "$line" "3"
    if grep -qE 'dismember draw=[3-9]' "$(glog)" 2>/dev/null; then fail "$label dead draw+1 clause (draw>2)"; else pass "$label no dead draw+1 clause"; fi
    stop_sess "$label"
}

scenario_summon() {
    local label="summon" st line php0 php1 php2 n1 n2
    S="${PREFIX}sum"; P="${PREFIX}-summon-profile"
    record "== $label session=$S profile=$P"
    if ! clean_profile; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    case_cmd "$label state0" "state" "state form=" 30
    php0=$(php_of "$(last_line "$CASE_OUT")")
    case_cmd "$label give1" "give:SUMMON_GUEST" "debug give SUMMON_GUEST ok=True" 30 || { stop_sess "$label"; return; }
    sleep 1
    case_cmd "$label play1" "play:SUMMON_GUEST" "cpldone SUMMON_GUEST" 120 || { stop_sess "$label"; return; }
    sleep 2
    case_cmd "$label state1" "state" "osty=12/12" 30
    st=$(last_line "$CASE_OUT")
    php1=$(php_of "$st")
    check_eq "$label osty after 1st" "$(osty_of "$st")" "12/12"
    check_eq "$label hp -2 on first summon" "$php1" "$(( php0 - 2 ))"
    n1=$(grep -c 'tear flesh -2' "$(glog)" 2>/dev/null || true)
    check_eq "$label tear flesh count after 1st" "$n1" "1"
    case_cmd "$label give2" "give:SUMMON_GUEST" "debug give SUMMON_GUEST ok=True" 30 || { stop_sess "$label"; return; }
    sleep 1
    case_cmd "$label play2" "play:SUMMON_GUEST" "cpldone SUMMON_GUEST" 120 || { stop_sess "$label"; return; }
    sleep 2
    case_cmd "$label state2" "state" "osty=24/24" 30
    st=$(last_line "$CASE_OUT")
    php2=$(php_of "$st")
    check_eq "$label osty after 2nd (in-field grow)" "$(osty_of "$st")" "24/24"
    check_eq "$label hp unchanged on in-field grow" "$php2" "$php1"
    n2=$(grep -c 'tear flesh -2' "$(glog)" 2>/dev/null || true)
    check_eq "$label tear flesh count after 2nd" "$n2" "1"
    stop_sess "$label"
}

run_plate() { # label withPlate(1/0) wantFeast wantStand
    local label="$1" withPlate="$2" wantFeast="$3" wantStand="$4" st
    S="${PREFIX}${label}"; P="${PREFIX}-${label}-profile"
    record "== $label session=$S profile=$P"
    if ! clean_profile; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    if [ "$withPlate" = "1" ]; then
        case_cmd "$label relic" "relic:endless_plate" "debug relic PLATE ok=True" 30 || { stop_sess "$label"; return; }
        sleep 1
    fi
    case_cmd "$label pulse" "pulse:400" "debug pulse \+400" 30 || { stop_sess "$label"; return; }
    sleep 1
    case_cmd "$label hunger0" "hunger:0" "debug hunger=0" 30 || { stop_sess "$label"; return; }
    sleep 1
    case_cmd "$label evolve" "evolve" "debug evolve form=RedGod .*feast=$wantFeast " 30 || { stop_sess "$label"; return; }
    case_cmd "$label state" "state" "state form=RedGod " 30
    st=$(last_line "$CASE_OUT")
    check_has "$label feast=$wantFeast" "$st" " feast=$wantFeast "
    check_has "$label stand=$wantStand" "$st" " stand=$wantStand "
    stop_sess "$label"
}

scenario_plate() {
    local label="plate"
    # 矿脉：Pulse 400 → Stand 20（上限）/Hunger 100 → 归零；变身前 Pulse 为 0（r35reg 干净档 FleshStilts 回合开始 +1 已转 Hunger 1）。
    # 变身：Stilts +8；EndlessPlate 保留 10 替身（不转化）+6 → (20-10)/4=2 → 8+6+2=16，Stand=10。
    run_plate "plate" 1 16 10
}

scenario_control() {
    # 对照：无餐盘 → 替身全转化 20/4=5，Stilts +8 → 13，Stand=0。
    run_plate "control" 0 13 0
}

scenario_relic() {
    local label="relic" line
    S="${PREFIX}rel"; P="${PREFIX}-relic-profile"
    record "== $label session=$S profile=$P"
    if ! clean_profile; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    case_cmd "$label reliccheck" "t:reliccheck" "t:reliccheck flesh=Starter" 30 || { stop_sess "$label"; return; }
    line=$(last_line "$CASE_OUT")
    check_has "$label pool counts" "$line" "poolCommon=8 poolUncommon=12 poolRare=8 poolStarter=1"
    stop_sess "$label"
}

case ",$ONLY," in
    *,chew,*) scenario_chew ;;
esac
case ",$ONLY," in
    *,dismember,*) scenario_dismember ;;
esac
case ",$ONLY," in
    *,summon,*) scenario_summon ;;
esac
case ",$ONLY," in
    *,plate,*) scenario_plate ;;
esac
case ",$ONLY," in
    *,control,*) scenario_control ;;
esac
case ",$ONLY," in
    *,relic,*) scenario_relic ;;
esac

if [ "$FAIL" = 0 ]; then
    record "wave6: PASS checks=$CHECKS evidence=$EVIDENCE"
else
    record "wave6: FAIL checks=$CHECKS evidence=$EVIDENCE"
fi
exit "$FAIL"
