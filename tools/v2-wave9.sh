#!/usr/bin/env bash
# 吱咿 Zhiji —— 饥约（0–5 级契约）V2 门禁（独立脚本；3.3.109 新增）
#
# 覆盖（docs/优化/饥约-实现设计.md §7.2；基线 r35reg-profile，clean_profile 只留 FleshStilts）：
#   c0      0 级=现状：无敌人加成、evolve feast=13（高跷+8）、红神回合抽牌 5；t:contract 默认 level=0/unlocked=1/run=0。
#           （pulse:400 经 AddPulse → 400 转 100 饥饿后余 1；高跷回合开始 +1。）
#   c1      1 级薄餐：开局快照之后金币封顶 75、apply:1 后敌人生命 +ceil(base*4%)、事件金币走 Player 重载（V1 纯函数）；
#           中途改选 select=4 不改当前局（run=1）；再开战仍 lv=1。
#   c2      2 级饥肠：敌人 +8%；变身后转化 0/4+20/8+4 → feast=6（pulse:400 实测余 1，饥饿 100）；饥饿自伤 7%（t:famine loss=ceil(max*7/100)）；
#           真·童年的终结变身手牌仍 5、无血祭日志。
#   c3      3 级慢宴：红神每回合抽牌 4（连续两回合 reddraw done: … -> 4），无 -> 5。
#   c4      4 级血祭：童年终结变身 cost=ceil(100*10%)=10（100->90）、pulse=0（不走 LoseHpInternal）；
#           回落治疗 missing/4、aoe=max(15,heal)。
#   c5      5 级无归：apply:5 potionSlots 3->2；累计 2/3/4 级效果（feast=6、红神抽 4、血祭 10）；
#           回落 heal=0、aoe=15。
#   event0  0 级 红神摇篮「拆掉摇篮」gold=120（base=120 asc=0）。
#   event1  1 级薄餐：同事件 gold=90（120×0.75 逐次向下取整）。
#   unlock  通关 1 级 → contract unlocked=2（只一次；prefs 落盘 contractUnlocked=2）。
#   lose    失败结算（OnEnded(false)）不解锁（run=2 unlocked=2 保持）。
#   unbound 失控之心（永久红神）：3 级慢宴不作用于失控流正常牌组抽牌（正常 5 张；settle 时可能 4..5 张，
#            无 reddraw done/无 turn draw intercepted）；敌人 +4%/级仍生效（lv3 新战斗 3 行）、形态保持 RedGod；
#            记录设计 §3.4 #6 与 §2.3 一致后的行为。
#
# 用法（仓库根）：
#   tools/v2-wave9.sh [--base r35reg-profile] [--prefix w9]
#                     [--only c0,c1,c2,c3,c4,c5,event0,event1,unlock,lose,unbound] [--evidence DIR] [--keep]
# GPU 环境：ZHIJI_TESTENV=/home/firefly/zhiji-testenv-gpu tools/v2-wave9.sh
# 约定：每个场景独立 profile/会话，结束 stop；不触碰主机真实存档/mods。
# 退出码：0=全部 PASS；1=有 FAIL 或启动失败。证据：默认 $TESTENV/evidence/wave9-<prefix>-<stamp>/。
# 说明：t:contract:apply:<lv> 是 3.3.109 测试台探针（在既有进行中存档里模拟新局快照，写 FleshStilts.ZhijiContract
#       + 1 级金币/5 级药水栏）；真实“新局开局快照”由 RunSetUpPostfix 执行，由 V3 鼠标选级复验。
set -uo pipefail

ROOT="${ZHIJI_ROOT:-/home/firefly/zhiji-project}"
TESTENV="${ZHIJI_TESTENV:-/home/firefly/zhiji-testenv}"
BASE="r35reg-profile"
PREFIX="w9"
ONLY="c0,c1,c2,c3,c4,c5,event0,event1,unlock,lose,unbound"
EVIDENCE=""
KEEP=0

while [ $# -gt 0 ]; do
    case "$1" in
        --base) BASE="${2:?}"; shift 2 ;;
        --prefix) PREFIX="${2:?}"; shift 2 ;;
        --only) ONLY="${2:?}"; shift 2 ;;
        --evidence) EVIDENCE="${2:?}"; shift 2 ;;
        --keep) KEEP=1; shift ;;
        -h|--help) sed -n '2,30p' "$0"; exit 0 ;;
        *) echo "v2-wave9: unknown option $1" >&2; exit 2 ;;
    esac
done

STAMP="$(date +%Y%m%d-%H%M%S)"
[ -n "$EVIDENCE" ] || EVIDENCE="$TESTENV/evidence/wave9-$PREFIX-$STAMP"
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
    if printf '%s' "$2" | grep -qF -- "$3"; then pass "$1"; else fail "$1 (missing: $3; got: $(printf '%s' "$2" | tail -c 200))"; fi
}
check_not_has() { # name haystack needle
    if printf '%s' "$2" | grep -qF -- "$3"; then fail "$1 (unexpected: $3)"; else pass "$1"; fi
}
check_re() { # name haystack extended-regex
    if printf '%s' "$2" | grep -qE -- "$3"; then pass "$1"; else fail "$1 (no match: $3)"; fi
}
check_eq() { # name got want
    if [ "$2" = "$3" ]; then pass "$1=$2"; else fail "$1 (got: $2, want: $3)"; fi
}
last_line() { printf '%s\n' "$1" | grep -E '^\[(zhiji|INFO|WARN|ERROR)\] ' | tail -n 1; }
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

new_profile() { # [extra oldsave args...]
    python3 "$ROOT/tools/oldsave.py" --testenv "$TESTENV" --base "$BASE" --name "$P" --force "$@" >> "$REPORT" 2>&1
}

# 只保留初始遗物 FleshStilts（与 wave6/wave7 同口径；无餐盘/面甲/饱食之胃等干扰）。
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
    v2 stop >/dev/null 2>&1 || true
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

php_of() { printf '%s\n' "$1" | grep -oE "php=[0-9]+/" | head -n 1 | cut -d= -f2 | cut -d/ -f1; }
hp_max() { printf '%s\n' "$1" | grep -oE "php=[0-9]+/[0-9]+" | head -n 1 | cut -d/ -f2; }
rf_field() { printf '%s\n' "$1" | grep -oE " $2=[0-9A-Za-z_-]+" | head -n 1 | cut -d= -f2; }

enter_combat() { # label
    local label="$1"
    case_cmd "$label continue" "press:continue" "room entered: CombatRoom" 180 || return 1
    settle_turn "$label" || return 1
    return 0
}

# 自伤/敌人加成的 ceil 百分比（整数运算）：ceil_pct 139 7 -> 10
ceil_pct() { echo $(( ($1 * $2 + 99) / 100 )); }

# 校验最近 want 条 `contract enemy hp base=B -> N (lv=K id=…)`：N == B + ceil(B*4*K/100)。
verify_enemy_boost() { # label want
    local label="$1" want="$2" lines line b n k exp cnt
    lines=$(grep -E 'contract enemy hp base=[0-9]+ -> [0-9]+ \(lv=[0-9]+ id=' "$(glog)" | tail -n "$want")
    cnt=$(printf '%s\n' "$lines" | grep -c 'contract enemy hp' || true)
    check_eq "$label enemy boost lines" "$cnt" "$want"
    while IFS= read -r line; do
        [ -z "$line" ] && continue
        b=$(printf '%s\n' "$line" | sed -nE 's/.*base=([0-9]+) ->.*/\1/p')
        n=$(printf '%s\n' "$line" | sed -nE 's/.*-> ([0-9]+) \(lv=.*/\1/p')
        k=$(printf '%s\n' "$line" | sed -nE 's/.*\(lv=([0-9]+) id=.*/\1/p')
        exp=$(( b + (b * 4 * k + 99) / 100 ))
        check_eq "$label enemy base=$b lv=$k" "$n" "$exp"
    done <<< "$lines"
}

count_re() { grep -cE -- "$2" "$(glog)" 2>/dev/null || true; }

# ------------------------------------------------------------------ c0 ----
scenario_c0() {
    local label="c0" line n
    S="${PREFIX}c0"; P="${PREFIX}-c0-profile"
    record "== $label session=$S profile=$P"
    if ! clean_profile; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    case_cmd "$label menu contract" "t:contract" "t:contract level=0 unlocked=1 select=0 label=关" 30
    enter_combat "$label" || { stop_sess "$label"; return; }
    case_cmd "$label run contract" "t:contract" "t:contract level=0 unlocked=1 select=0 label=关 run=0 runLabel=关" 30
    case_cmd "$label enc" "t:enc:SLIMES_WEAK@3" "t:enc done SLIMES_WEAK status=RanToCompletion" 120 || { stop_sess "$label"; return; }
    sleep 6
    n=$(count_re "$label" 'contract enemy hp')
    check_eq "$label no enemy boost at lv0" "$n" "0"
    case_cmd "$label never" "t:forcedodge:never" "t:forcedodge force=False never=True" 30
    case_cmd "$label pulse" "pulse:400" "debug pulse \+400" 30 || { stop_sess "$label"; return; }
    case_cmd "$label state0" "state" "state form=" 30
    line=$(last_line "$CASE_OUT")
    check_has "$label hunger=100" "$line" " hunger=100 "
    check_has "$label pulse=1 (400=100 hunger + 1 leftover)" "$line" " pulse=1 "
    check_has "$label stand=20" "$line" " stand=20 "
    case_cmd "$label evolve" "evolve" "debug evolve form=RedGod " 30 || { stop_sess "$label"; return; }
    line=$(grep -E 'debug evolve form=RedGod' "$(glog)" | tail -n 1)
    check_has "$label lv0 evolve feast=13" "$line" " feast=13 "
    line=$(grep -E 'evolve relic stilts' "$(glog)" | tail -n 1)
    check_has "$label lv0 stilts +8" "$line" "evolve relic stilts +8"
    case_cmd "$label redhand5" "endturn" "reddraw done: before=[0-9]+ -> 5" 90 || { stop_sess "$label"; return; }
    sleep 2
    n=$(count_re "$label" 'reddraw done: before=[0-9]+ -> 5')
    if [ "$n" -ge 1 ]; then pass "$label lv0 red hand 5"; else fail "$label lv0 red hand 5 (no reddraw -> 5)"; fi
    stop_sess "$label"
}

# ------------------------------------------------------------------ c1 ----
scenario_c1() {
    local label="c1" line g0 g1 n before after newlines pot
    S="${PREFIX}c1"; P="${PREFIX}-c1-profile"
    record "== $label session=$S profile=$P"
    if ! clean_profile; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    case_cmd "$label menu" "t:contract" "t:contract level=0 unlocked=1 select=0 label=关" 30
    case_cmd "$label select1" "t:contract:1" "t:contract select=1 label=1 级 薄餐" 30 || { stop_sess "$label"; return; }
    case_cmd "$label reject4" "t:contract:4" "t:contract select rejected lv=4 unlocked=1" 30
    case_cmd "$label menu after" "t:contract" "t:contract level=1 unlocked=1 select=1 label=1 级 薄餐" 30
    enter_combat "$label" || { stop_sess "$label"; return; }
    case_cmd "$label old run snapshot0" "t:contract" "t:contract level=1 unlocked=1 select=1 label=1 级 薄餐 run=0 runLabel=关" 30
    case_cmd "$label gold0" "t:runflags" "t:runflags raw=" 30
    line=$(last_line "$CASE_OUT"); g0=$(rf_field "$line" gold)
    record "  pre-apply gold=$g0"
    case_cmd "$label apply1" "t:contract:apply:1" "t:contract applied level=1 relic=ok " 30 || { stop_sess "$label"; return; }
    line=$(grep -F 't:contract applied level=1' "$(glog)" | tail -n 1)
    record "  $line"
    g1=$(printf '%s\n' "$line" | sed -nE 's/.*gold=[0-9]+->([0-9]+).*/\1/p')
    pot=$(printf '%s\n' "$line" | sed -nE 's/.*potionSlots=([0-9]+->[0-9]+).*/\1/p')
    if [ "$g0" -gt 75 ]; then check_eq "$label 1级 gold capped 75" "$g1" "75"; else record "  NOTE gold0=$g0 <=75 so cap not provable in this profile (expected $g0)"; check_eq "$label 1级 gold unchanged" "$g1" "$g0"; fi
    check_eq "$label 1级 potion slots unchanged" "$pot" "3->3"
    case_cmd "$label run snapshot1" "t:contract" "t:contract level=1 unlocked=1 select=1 label=1 级 薄餐 run=1 runLabel=1 级 薄餐" 30
    case_cmd "$label enc" "t:enc:SLIMES_WEAK@3" "t:enc done SLIMES_WEAK status=RanToCompletion" 120 || { stop_sess "$label"; return; }
    sleep 6
    verify_enemy_boost "$label lv1" 3
    # 中途改选只影响下一局：select=4，但当前局 run=1、新开战仍 lv=1。
    case_cmd "$label unlock4" "t:contract:unlock:4" "t:contract unlock unlocked=4 select=1" 30
    case_cmd "$label select4" "t:contract:4" "t:contract select=4 label=4 级 血祭" 30
    case_cmd "$label run snapshot stays 1" "t:contract" "t:contract level=4 unlocked=4 select=4 label=4 级 血祭 run=1 runLabel=1 级 薄餐" 30
    before=$(count_re "$label" 'contract enemy hp')
    case_cmd "$label enc2" "t:enc:SLIMES_WEAK@3" "t:enc done SLIMES_WEAK status=RanToCompletion" 120 || { stop_sess "$label"; return; }
    sleep 6
    after=$(count_re "$label" 'contract enemy hp')
    newlines=$(grep -E 'contract enemy hp' "$(glog)" | tail -n "$((after - before))")
    check_re "$label new combat still lv1" "$newlines" '\(lv=1 id='
    if printf '%s' "$newlines" | grep -q '(lv=4'; then fail "$label new combat not lv4"; else pass "$label new combat not lv4"; fi
    stop_sess "$label"
}

# ------------------------------------------------------------------ c2 ----
scenario_c2() {
    local label="c2" line maxh h0 loss exp
    S="${PREFIX}c2"; P="${PREFIX}-c2-profile"
    record "== $label session=$S profile=$P"
    if ! clean_profile; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    case_cmd "$label unlock2" "t:contract:unlock:2" "t:contract unlock unlocked=2 select=0" 30
    case_cmd "$label select2" "t:contract:2" "t:contract select=2 label=2 级 饥肠" 30
    case_cmd "$label apply2" "t:contract:apply:2" "t:contract applied level=2 relic=ok " 30 || { stop_sess "$label"; return; }
    case_cmd "$label enc" "t:enc:SLIMES_WEAK@3" "t:enc done SLIMES_WEAK status=RanToCompletion" 120 || { stop_sess "$label"; return; }
    sleep 6
    verify_enemy_boost "$label lv2" 3
    case_cmd "$label never" "t:forcedodge:never" "t:forcedodge force=False never=True" 30
    case_cmd "$label pulse" "pulse:400" "debug pulse \+400" 30 || { stop_sess "$label"; return; }
    case_cmd "$label state0" "state" "state form=" 30
    line=$(last_line "$CASE_OUT")
    check_has "$label hunger=100" "$line" " hunger=100 "
    check_has "$label pulse=1 (400=100 hunger + 1 leftover)" "$line" " pulse=1 "
    check_has "$label stand=20" "$line" " stand=20 "
    maxh=$(hp_max "$line")
    record "  maxHp=$maxh"
    case_cmd "$label evolve" "evolve" "debug evolve form=RedGod " 30 || { stop_sess "$label"; return; }
    line=$(grep -E 'debug evolve form=RedGod' "$(glog)" | tail -n 1)
    check_has "$label lv2 evolve feast=6 (0/4+20/8+4)" "$line" " feast=6 "
    line=$(grep -E 'evolve relic stilts' "$(glog)" | tail -n 1)
    check_has "$label lv2 stilts +4" "$line" "evolve relic stilts +4"
    # 饥饿自伤 7%（hunger=100，无血肉；t:famine 直接按同一 SelfK 结算）。
    case_cmd "$label famine" "t:famine" "t:famine hunger=100 loss=" 30 || { stop_sess "$label"; return; }
    line=$(grep -E 't:famine hunger=100 loss=[0-9]+' "$(glog)" | tail -n 1)
    loss=$(printf '%s\n' "$line" | sed -nE 's/.*t:famine hunger=100 loss=([0-9]+).*/\1/p')
    exp=$(ceil_pct "$maxh" 7)
    record "  $line (expected loss=$exp = ceil($maxh*7%))"
    check_eq "$label 2级 famine loss=ceil(max*7%)" "$loss" "$exp"
    # 真·童年的终结：变身手牌仍 5（D1），2 级不触发血祭。
    case_cmd "$label normal" "normal" "debug normal form=Normal" 30
    case_cmd "$label war" "war" "granted CHILDHOOD_END" 30 || { stop_sess "$label"; return; }
    sleep 2
    case_cmd "$label playend" "play:CHILDHOOD_END" "cpldone CHILDHOOD_END" 90 || { stop_sess "$label"; return; }
    wait_log "$label transform hand 5" "reddraw done: before=[0-9]+ -> 5" 90
    if grep -qF 'contract blood rite' "$(glog)" 2>/dev/null; then fail "$label no blood rite below lv4"; else pass "$label no blood rite below lv4"; fi
    stop_sess "$label"
}

# ------------------------------------------------------------------ c3 ----
scenario_c3() {
    local label="c3" n
    S="${PREFIX}c3"; P="${PREFIX}-c3-profile"
    record "== $label session=$S profile=$P"
    if ! clean_profile; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    case_cmd "$label unlock3" "t:contract:unlock:3" "t:contract unlock unlocked=3 select=0" 30
    case_cmd "$label select3" "t:contract:3" "t:contract select=3 label=3 级 慢宴" 30
    case_cmd "$label apply3" "t:contract:apply:3" "t:contract applied level=3 relic=ok " 30 || { stop_sess "$label"; return; }
    case_cmd "$label enc" "t:enc:SLIMES_WEAK@3" "t:enc done SLIMES_WEAK status=RanToCompletion" 120 || { stop_sess "$label"; return; }
    sleep 6
    verify_enemy_boost "$label lv3" 3
    case_cmd "$label evolve" "evolve" "debug evolve form=RedGod " 30 || { stop_sess "$label"; return; }
    # 回合抽牌 5→4（连续两回合）。
    case_cmd "$label redturn1" "endturn" "reddraw done: before=[0-9]+ -> 4" 90 || { stop_sess "$label"; return; }
    sleep 3
    case_cmd "$label redturn2" "endturn" "reddraw done: before=[0-9]+ -> 4" 90 || { stop_sess "$label"; return; }
    sleep 2
    n=$(count_re "$label" 'reddraw done: before=[0-9]+ -> 4')
    if [ "$n" -ge 2 ]; then pass "$label lv3 red hand 4 twice"; else fail "$label lv3 red hand 4 twice (count=$n)"; fi
    n=$(count_re "$label" 'reddraw done: before=[0-9]+ -> 5')
    check_eq "$label lv3 no red hand 5" "$n" "0"
    stop_sess "$label"
}

# ------------------------------------------------------------------ c4 ----
scenario_c4() {
    local label="c4" line y heal aoe missing exp_heal exp_aoe
    S="${PREFIX}c4"; P="${PREFIX}-c4-profile"
    record "== $label session=$S profile=$P"
    if ! clean_profile; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    case_cmd "$label unlock4" "t:contract:unlock:4" "t:contract unlock unlocked=4 select=0" 30
    case_cmd "$label select4" "t:contract:4" "t:contract select=4 label=4 级 血祭" 30
    case_cmd "$label apply4" "t:contract:apply:4" "t:contract applied level=4 relic=ok " 30 || { stop_sess "$label"; return; }
    case_cmd "$label enc" "t:enc:SLIMES_WEAK@3" "t:enc done SLIMES_WEAK status=RanToCompletion" 120 || { stop_sess "$label"; return; }
    sleep 6
    verify_enemy_boost "$label lv4" 3
    case_cmd "$label never" "t:forcedodge:never" "t:forcedodge force=False never=True" 30
    case_cmd "$label setph" "setph:100" "debug setph -> 100" 30 || { stop_sess "$label"; return; }
    case_cmd "$label war" "war" "granted CHILDHOOD_END" 30 || { stop_sess "$label"; return; }
    sleep 2
    case_cmd "$label playend" "play:CHILDHOOD_END" "cpldone CHILDHOOD_END" 90 || { stop_sess "$label"; return; }
    sleep 2
    line=$(grep -F 'contract blood rite cost=10 hp=100 -> 90 (lv=4)' "$(glog)" | tail -n 1)
    if [ -n "$line" ]; then pass "$label blood rite cost=10 hp=100->90"; else fail "$label blood rite cost=10 hp=100->90 (missing)"; fi
    line=$(grep -E 'evolved: feast=[0-9]+' "$(glog)" | tail -n 1)
    check_has "$label lv4 evolve feast=4 (0+0+4)" "$line" "evolved: feast=4 "
    case_cmd "$label state1" "state" "state form=RedGod" 30
    line=$(last_line "$CASE_OUT")
    check_has "$label blood rite pulse stays 0" "$line" " pulse=0 "
    check_has "$label hp=90 after blood rite" "$line" "php=90/"
    # 回落：reap=100 → 收获（PendingRevert）→ setph:100 → endturn → heal=missing/4、aoe=max(15,heal)。
    case_cmd "$label reap" "reap:100" "debug reap=100" 30 || { stop_sess "$label"; return; }
    case_cmd "$label giveharvest" "give:HARVEST" "debug give HARVEST ok=True" 30
    sleep 1
    case_cmd "$label playharvest" "play:HARVEST" "cpldone HARVEST" 90 || { stop_sess "$label"; return; }
    case_cmd "$label setph2" "setph:100" "debug setph -> 100" 30 || { stop_sess "$label"; return; }
    case_cmd "$label state2" "state" "state form=RedGod" 30
    line=$(last_line "$CASE_OUT"); y=$(hp_max "$line")
    check_has "$label pre-revert php=100" "$line" "php=100/"
    case_cmd "$label endturn" "endturn" "revert: heal=[0-9]+ aoe=[0-9]+ missing=[0-9]+ lv=4" 90 || { stop_sess "$label"; return; }
    sleep 2
    line=$(grep -E 'revert: heal=[0-9]+ aoe=[0-9]+ missing=[0-9]+ lv=4' "$(glog)" | tail -n 1)
    record "  $line"
    heal=$(printf '%s\n' "$line" | sed -nE 's/.*heal=([0-9]+) aoe=.*/\1/p')
    aoe=$(printf '%s\n' "$line" | sed -nE 's/.*aoe=([0-9]+) missing=.*/\1/p')
    missing=$(printf '%s\n' "$line" | sed -nE 's/.*missing=([0-9]+) lv=.*/\1/p')
    exp_heal=$(( missing / 4 )); exp_aoe=$([ "$exp_heal" -gt 15 ] && echo "$exp_heal" || echo 15)
    check_eq "$label lv4 revert heal=missing/4" "$heal" "$exp_heal"
    check_eq "$label lv4 revert aoe=max(15,heal)" "$aoe" "$exp_aoe"
    check_eq "$label lv4 missing=maxHp-100" "$missing" "$(( y - 100 ))"
    line=$(grep -E 'reverted to kid: heal=' "$(glog)" | tail -n 1)
    check_has "$label reverted to kid values" "$line" "reverted to kid: heal=$exp_heal aoe=$exp_aoe missing=$missing lv=4"
    stop_sess "$label"
}

# ------------------------------------------------------------------ c5 ----
scenario_c5() {
    local label="c5" line y pot n
    S="${PREFIX}c5"; P="${PREFIX}-c5-profile"
    record "== $label session=$S profile=$P"
    if ! clean_profile; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    case_cmd "$label unlock5" "t:contract:unlock:5" "t:contract unlock unlocked=5 select=0" 30
    case_cmd "$label select5" "t:contract:5" "t:contract select=5 label=5 级 无归" 30
    case_cmd "$label apply5" "t:contract:apply:5" "t:contract applied level=5 relic=ok " 30 || { stop_sess "$label"; return; }
    line=$(grep -F 't:contract applied level=5' "$(glog)" | tail -n 1)
    record "  $line"
    pot=$(printf '%s\n' "$line" | sed -nE 's/.*potionSlots=([0-9]+->[0-9]+).*/\1/p')
    check_eq "$label 5级 potionSlots 3->2" "$pot" "3->2"
    case_cmd "$label enc" "t:enc:SLIMES_WEAK@3" "t:enc done SLIMES_WEAK status=RanToCompletion" 120 || { stop_sess "$label"; return; }
    sleep 6
    verify_enemy_boost "$label lv5" 3
    case_cmd "$label never" "t:forcedodge:never" "t:forcedodge force=False never=True" 30
    # 累计：2 级转化（feast=6）+ 3 级抽牌 4。
    case_cmd "$label pulse" "pulse:400" "debug pulse \+400" 30
    case_cmd "$label evolve" "evolve" "debug evolve form=RedGod " 30 || { stop_sess "$label"; return; }
    line=$(grep -E 'debug evolve form=RedGod' "$(glog)" | tail -n 1)
    check_has "$label lv5 cumulative evolve feast=6" "$line" " feast=6 "
    case_cmd "$label redturn" "endturn" "reddraw done: before=[0-9]+ -> 4" 90 || { stop_sess "$label"; return; }
    sleep 3
    # 4 级血祭 + 5 级无归（回落 0 治疗、aoe 15）。
    case_cmd "$label normal" "normal" "debug normal form=Normal" 30
    case_cmd "$label setph" "setph:100" "debug setph -> 100" 30
    case_cmd "$label war" "war" "granted CHILDHOOD_END" 30 || { stop_sess "$label"; return; }
    sleep 2
    case_cmd "$label playend" "play:CHILDHOOD_END" "cpldone CHILDHOOD_END" 90 || { stop_sess "$label"; return; }
    sleep 2
    line=$(grep -F 'contract blood rite cost=10 hp=100 -> 90 (lv=5)' "$(glog)" | tail -n 1)
    if [ -n "$line" ]; then pass "$label lv5 blood rite cost=10"; else fail "$label lv5 blood rite cost=10 (missing)"; fi
    case_cmd "$label reap" "reap:100" "debug reap=100" 30 || { stop_sess "$label"; return; }
    case_cmd "$label giveharvest" "give:HARVEST" "debug give HARVEST ok=True" 30
    sleep 1
    case_cmd "$label playharvest" "play:HARVEST" "cpldone HARVEST" 90 || { stop_sess "$label"; return; }
    case_cmd "$label setph2" "setph:100" "debug setph -> 100" 30 || { stop_sess "$label"; return; }
    case_cmd "$label state2" "state" "state form=RedGod" 30
    line=$(last_line "$CASE_OUT"); y=$(hp_max "$line")
    case_cmd "$label endturn" "endturn" "revert: heal=0 aoe=15 missing=[0-9]+ lv=5" 90 || { stop_sess "$label"; return; }
    sleep 2
    line=$(grep -E 'revert: heal=0 aoe=15 missing=[0-9]+ lv=5' "$(glog)" | tail -n 1)
    if [ -n "$line" ]; then pass "$label lv5 revert heal=0 aoe=15"; else fail "$label lv5 revert heal=0 aoe=15 (missing)"; fi
    check_has "$label lv5 missing" "$line" "missing=$(( y - 100 )) "
    stop_sess "$label"
}

# --------------------------------------------------------------- event0 ----
# 0 级：红神摇篮「拆掉摇篮」= 120 金（base=120 asc=0）。
scenario_event0() {
    local label="event0" line
    S="${PREFIX}ev0"; P="${PREFIX}-ev0-profile"
    record "== $label session=$S profile=$P"
    if ! new_profile --flags 65; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    case_cmd "$label open" "cradle" "cradle room ok=True" 90 || { stop_sess "$label"; return; }
    sleep 2
    case_cmd "$label event" "t:event" "t:event host=TabletOfTruth title=红神的摇篮 options=4 " 60
    case_cmd "$label tear" "press:拆掉摇篮" "red cradle: tear, gold=" 60 || { stop_sess "$label"; return; }
    line=$(grep -F 'red cradle: tear, gold=' "$(glog)" | tail -n 1)
    record "  $line"
    check_has "$label lv0 tear gold=120" "$line" "red cradle: tear, gold=120 (base=120 asc=0"
    stop_sess "$label"
}

# --------------------------------------------------------------- event1 ----
# 1 级薄餐：同一事件 120 → 90（120×0.75 向下取整）。
scenario_event1() {
    local label="event1" line
    S="${PREFIX}ev1"; P="${PREFIX}-ev1-profile"
    record "== $label session=$S profile=$P"
    if ! new_profile --flags 65; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    case_cmd "$label unlock1" "t:contract:unlock:1" "t:contract unlock unlocked=1 select=0" 30
    case_cmd "$label select1" "t:contract:1" "t:contract select=1 label=1 级 薄餐" 30
    case_cmd "$label apply1" "t:contract:apply:1" "t:contract applied level=1 relic=ok " 30 || { stop_sess "$label"; return; }
    case_cmd "$label open" "cradle" "cradle room ok=True" 90 || { stop_sess "$label"; return; }
    sleep 2
    case_cmd "$label event" "t:event" "t:event host=TabletOfTruth title=红神的摇篮 options=4 " 60
    case_cmd "$label tear" "press:拆掉摇篮" "red cradle: tear, gold=" 60 || { stop_sess "$label"; return; }
    line=$(grep -F 'red cradle: tear, gold=' "$(glog)" | tail -n 1)
    record "  $line"
    check_has "$label lv1 tear gold=90 (120*0.75)" "$line" "red cradle: tear, gold=90 (base=120 asc=0"
    stop_sess "$label"
}

# --------------------------------------------------------------- unlock ----
# 通关 1 级 → unlocked=2（只一次）；prefs 落盘。
scenario_unlock() {
    local label="unlock" line n pf
    S="${PREFIX}unlock"; P="${PREFIX}-unlock-profile"
    record "== $label session=$S profile=$P"
    if ! clean_profile; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    case_cmd "$label prefs0" "t:contract" "t:contract level=0 unlocked=1 select=0 label=关 run=0 runLabel=关" 30
    case_cmd "$label apply1" "t:contract:apply:1" "t:contract applied level=1 relic=ok " 30 || { stop_sess "$label"; return; }
    case_cmd "$label win" "t:winrun" "victory: screen pushed" 90 || { stop_sess "$label"; return; }
    sleep 3
    line=$(grep -F 'contract unlocked=' "$(glog)" | tail -n 1)
    record "  $line"
    check_has "$label cleared level=1 -> unlocked=2" "$line" "contract unlocked=2 (cleared level=1 asc=0)"
    n=$(count_re "$label" 'contract unlocked=')
    check_eq "$label unlock logged once" "$n" "1"
    pf=$(find "$TESTENV/saves/$P" -name 'zhiji_prefs.json' -print -quit 2>/dev/null || true)
    if [ -n "$pf" ] && grep -qF '"contractUnlocked":2' "$pf"; then pass "$label prefs contractUnlocked=2"; else fail "$label prefs contractUnlocked=2 (file=${pf:-none})"; fi
    stop_sess "$label"
}

# ----------------------------------------------------------------- lose ----
# 失败结算（OnEnded(false)）不解锁：run=2、unlocked=2 保持。
scenario_lose() {
    local label="lose" line n pf
    S="${PREFIX}lose"; P="${PREFIX}-lose-profile"
    record "== $label session=$S profile=$P"
    if ! clean_profile; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    case_cmd "$label unlock2" "t:contract:unlock:2" "t:contract unlock unlocked=2 select=0" 30
    case_cmd "$label apply2" "t:contract:apply:2" "t:contract applied level=2 relic=ok " 30 || { stop_sess "$label"; return; }
    case_cmd "$label never" "t:forcedodge:never" "t:forcedodge force=False never=True" 30
    case_cmd "$label hurt" "hurt:300" "debug hurt 300" 30 || { stop_sess "$label"; return; }
    sleep 4
    line=$(grep -E 'contract run ended: win=False run=2 unlocked=2' "$(glog)" | tail -n 1)
    if [ -n "$line" ]; then pass "$label defeat OnEnded(false) hooked"; else fail "$label defeat OnEnded(false) hooked (missing log)"; fi
    if grep -qF 'contract unlocked=3' "$(glog)" 2>/dev/null; then fail "$label defeat must not unlock"; else pass "$label defeat must not unlock"; fi
    pf=$(find "$TESTENV/saves/$P" -name 'zhiji_prefs.json' -print -quit 2>/dev/null || true)
    if [ -n "$pf" ] && grep -qF '"contractUnlocked":2' "$pf"; then pass "$label prefs contractUnlocked stays 2"; else fail "$label prefs contractUnlocked stays 2 (file=${pf:-none})"; fi
    stop_sess "$label"
}

# --------------------------------------------------------------- unbound ----
# 失控之心（永久红神）：按 §2.3 主设计，失控流保持正常牌组抽牌 5，慢宴（3 级）不作用；
# 但敌人 +4%/级仍加成、4/5 级变身/回落不触发。V2 固定门禁（3.3.112 新增）。
scenario_unbound() {
    local label="unbound" line n
    S="${PREFIX}unbound"; P="${PREFIX}-unbound-profile"
    record "== $label session=$S profile=$P"
    if ! clean_profile --add-relic UNBOUND_HEART; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    case_cmd "$label unlock5" "t:contract:unlock:5" "t:contract unlock unlocked=5 select=0" 30
    case_cmd "$label select3" "t:contract:3" "t:contract select=3 label=3 级 慢宴" 30
    case_cmd "$label apply3" "t:contract:apply:3" "t:contract applied level=3 relic=ok " 30 || { stop_sess "$label"; return; }
    case_cmd "$label run contract" "t:contract" "t:contract level=3 unlocked=5 select=3 label=3 级 慢宴 run=3 runLabel=3 级 慢宴" 30
    case_cmd "$label enc" "t:enc:SLIMES_WEAK@3" "t:enc done SLIMES_WEAK status=RanToCompletion" 120 || { stop_sess "$label"; return; }
    sleep 6
    verify_enemy_boost "$label lv3" 3
    case_cmd "$label state0" "state" "state form=RedGod" 30
    line=$(grep -E ' state form=' "$(glog)" | tail -n 1)
    check_has "$label unbound form=RedGod" "$line" " form=RedGod "
    # 回合开始：失控流正常抽 5（无 reddraw done），慢宴不作用
    case_cmd "$label endturn" "endturn" "turn start sync" 90 || { stop_sess "$label"; return; }
    sleep 4
    case_cmd "$label hand" "t:hand" "t:hand" 30
    line=$(grep -E 't:hand' "$(glog)" | tail -n 1); record "  $line"
    n=$(printf '%s\n' "$line" | grep -oE '[A-Z0-9_]+\([0-9]+\)' | wc -l)
    # 失控自动出牌/抽牌动画可能使 settle 时手牌为 4（agent-53 实测 4 张 → 5.37s 后补到 5）；关键断言是无 reddraw/无拦截。
    if [ "$n" -ge 4 ] && [ "$n" -le 5 ]; then pass "$label unbound normal draw hand=$n (4..5; auto-play settle; slow banquet not applied)"
    else fail "$label unbound hand=$n (want 4..5)"; fi
    n=$(count_re "$label" 'reddraw done:')
    check_eq "$label unbound no reddraw log" "$n" "0"
    n=$(count_re "$label" 'turn draw intercepted')
    check_eq "$label unbound no turn draw intercepted" "$n" "0"
    case_cmd "$label state1" "state" "state form=RedGod" 30
    line=$(grep -E ' state form=' "$(glog)" | tail -n 1)
    check_has "$label unbound still RedGod" "$line" " form=RedGod "
    stop_sess "$label"
}

want() { printf '%s' ",$ONLY," | grep -qF ",$1,"; }

record "wave9 prefix=$PREFIX base=$BASE only=$ONLY start=$STAMP"
if want c0; then scenario_c0; fi
if want c1; then scenario_c1; fi
if want c2; then scenario_c2; fi
if want c3; then scenario_c3; fi
if want c4; then scenario_c4; fi
if want c5; then scenario_c5; fi
if want event0; then scenario_event0; fi
if want event1; then scenario_event1; fi
if want unlock; then scenario_unlock; fi
if want lose; then scenario_lose; fi
if want unbound; then scenario_unbound; fi

record "wave9 RESULT: $( [ "$FAIL" = "0" ] && echo PASS || echo FAIL ) checks=$CHECKS fail=$FAIL evidence=$EVIDENCE"
exit "$FAIL"
