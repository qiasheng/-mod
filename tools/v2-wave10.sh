#!/usr/bin/env bash
# 吱咿 Zhiji —— 饥约（0–5 级契约，3.3.109）V2 **边界门禁**（独立脚本；agent-53 2026-12-27）
#
# 目的：补 tools/v2-wave9.sh（主路径 + 测试台 apply 模拟）与 1080p V3 都不覆盖的边界。
#   本脚本在软件环境（默认 /home/firefly/zhiji-testenv）用唯一会话串行运行；每场景独立 profile。
#
# 覆盖：
#   prefs      旧/损坏 zhiji_prefs.json 的缺键/越界/负数钳制（真实开局前从 user:// 读取）：
#                old     无 prefs 文件 → level=0 unlocked=1
#                neg99   contractLevel=-3（负号）、contractUnlocked=99 → 期望 level=0 unlocked=5（设计 §3.2/§7.4）
#                lv5only {"contractLevel":5} 且无 unlocked → unlocked=1 → level 钳到 1
#                lv3low  contractLevel=3、contractUnlocked=2 → level 钳到 2
#                unl0    contractUnlocked=0 → 钳到 1
#   oldsave    旧档（current_run.save 无 ZhijiContract 字段 + 无 prefs 文件）：
#                t:contract menu level=0 unlocked=1；continue 后 run=0 runLabel=关；
#                t:enc 无 contract enemy hp 行；pulse:400 → evolve feast=13（0 级旧公式）；无二次快照
#   pet        2 级「饥肠」有血肉在场：FEED_GUEST 召唤 osty=4/4（hp -2）；
#                hunger=100：powers 的 FaminePower 预览 == ceil(maxHp×3.5%) == t:famine loss（真实结算）；
#                中途改选（unlock:5 → select 4）不改当前局 run=2；再开战仍 lv=2（新敌 HP = ceil(base×1.08)）。
#   bloodedge  4 级「血祭」边界：hp=9 → cost=1 → hp=8；normal 复位后再变身 hp=1 → cost=0（不留 0、不致死）；
#                两次均确认 form=Normal 才发 CHILDHOOD_END、不出现 `+3 搏动`（pulse 保持 0）。
#   unbound    3 级「慢宴」× 失控之心（oldsave --add-relic UNBOUND_HEART + apply:3）：按 lead 决策/引擎语义
#                = 正常牌组抽 5（慢宴不作用）。断言：form=RedGod、hasUnboundHeart=True；
#                全程 0 条 `reddraw done` / `turn draw intercepted` / `reddraw done: ... -> 4`；
#                每回合手牌 ∈ {5, 4}（4 仅当 15% `unbound auto play` 异步打出 1 张；日志 hand refresh cards=4）。
#
# 用法（仓库根）：
#   ZHIJI_TESTENV=/home/firefly/zhiji-testenv tools/v2-wave10.sh [--base r35reg-profile] [--prefix a53w10]
#                       [--only prefs,oldsave,pet,bloodedge,unbound] [--evidence DIR] [--keep]
# 退出码：0=全 PASS；1=有 FAIL/启动失败。
set -uo pipefail

ROOT="${ZHIJI_ROOT:-/home/firefly/zhiji-project}"
TESTENV="${ZHIJI_TESTENV:-/home/firefly/zhiji-testenv}"
BASE="r35reg-profile"
PREFIX="a53w10"
ONLY="prefs,oldsave,pet,bloodedge,unbound"
EVIDENCE=""
KEEP=0

while [ $# -gt 0 ]; do
    case "$1" in
        --base) BASE="${2:?}"; shift 2 ;;
        --prefix) PREFIX="${2:?}"; shift 2 ;;
        --only) ONLY="${2:?}"; shift 2 ;;
        --evidence) EVIDENCE="${2:?}"; shift 2 ;;
        --keep) KEEP=1; shift ;;
        -h|--help) sed -n '2,34p' "$0"; exit 0 ;;
        *) echo "v2-wave10: unknown option $1" >&2; exit 2 ;;
    esac
done

STAMP="$(date +%Y%m%d-%H%M%S)"
[ -n "$EVIDENCE" ] || EVIDENCE="$TESTENV/evidence/wave10-$PREFIX-$STAMP"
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

check_has() { if printf '%s' "$2" | grep -qF -- "$3"; then pass "$1"; else fail "$1 (missing: $3; got: $(printf '%s' "$2" | tail -c 240))"; fi; }
check_not_has() { if printf '%s' "$2" | grep -qF -- "$3"; then fail "$1 (unexpected: $3)"; else pass "$1"; fi; }
check_eq() { if [ "$2" = "$3" ]; then pass "$1=$2"; else fail "$1 (got: $2, want: $3)"; fi; }
check_re() { if printf '%s' "$2" | grep -qE -- "$3"; then pass "$1"; else fail "$1 (no match: $3; got: $(printf '%s' "$2" | tail -c 200))"; fi; }

last_line() { printf '%s\n' "$1" | grep -E '^\[(zhiji|INFO|WARN|ERROR)\] ' | tail -n 1; }
glog() { echo "$TESTENV/runs/$S/work/game.log"; }
zlog() { echo "$TESTENV/saves/$P/.local/share/SlayTheSpire2/zhiji_log.txt"; }
prefs_file() { echo "$TESTENV/saves/$P/.local/share/SlayTheSpire2/zhiji_prefs.json"; }
run_save() { find "$TESTENV/saves/$P/.local/share/SlayTheSpire2" -name current_run.save -print -quit 2>/dev/null || true; }

v2() { V2_SESSION="$S" V2_PROFILE="$P" ZHIJI_TESTENV="$TESTENV" V2_START_WAIT="${V2_START_WAIT:-300}" bash "$ROOT/tools/v2.sh" "$@"; }

stop_sess() {
    local label="$1"
    if [ "$ACTIVE" = "1" ]; then
        v2 evidence "$EVIDENCE/$label" >> "$REPORT" 2>&1 || true
        if [ "$KEEP" = "0" ]; then v2 stop >/dev/null 2>&1 || true; else record "KEEP session=$S (profile=$P)"; fi
        ACTIVE=0
    fi
}
trap 'stop_sess cleanup' EXIT

# 拷贝 base profile；去掉 debug 文件（zhiji_debug/zhiji_hpmult），使敌人 HP 为真实值（不被 ×400 放大）。
new_profile() { # name prefix: raw | clean
    local name="$1" kind="${2:-raw}"
    P="$name"
    if [ "$kind" = "clean" ]; then
        python3 "$ROOT/tools/oldsave.py" --testenv "$TESTENV" --base "$BASE" --name "$P" --force \
            --remove-relic CRIMSON_CRADLE --remove-relic SATED_STOMACH --remove-relic SHADOW_CLOAK \
            --remove-relic BLOOD_HOURGLASS --remove-relic BLACK_NAPKIN --remove-relic DINNER_BELL \
            --remove-relic MEAT_ON_THE_BONE >> "$REPORT" 2>&1
    else
        v2 newprofile "$BASE" "$P" >> "$REPORT" 2>&1
    fi
    rm -f "$TESTENV/saves/$P/.local/share/SlayTheSpire2/zhiji_debug" \
          "$TESTENV/saves/$P/.local/share/SlayTheSpire2/zhiji_hpmult" \
          "$TESTENV/saves/$P/.local/share/SlayTheSpire2/zhiji_cmd"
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
    if [ "$rc" -eq 0 ]; then pass "$name | $text"
    else
        fail "$name | $text (timeout /$pat/)"
        printf '%s\n' "$out" | tail -n 4 | sed 's/^/    /' >> "$REPORT"
    fi
    return "$rc"
}

wait_log() { # name pattern timeout
    local name="$1" pat="$2" tmo="${3:-90}" out rc
    out=$(v2 wait "$pat" "$tmo" 2>&1)
    rc=$?
    if [ "$rc" -eq 0 ]; then pass "$name | wait /$pat/"; else fail "$name | wait /$pat/"; printf '%s\n' "$out" | tail -n 4 | sed 's/^/    /' >> "$REPORT"; fi
    return "$rc"
}

# 等真正玩家回合可行动（energy>=1）。3.3.109 软件 env 读档时：AfterSetUpCombat 的 0.8s 兜底会先调用
# 一次 OnPlayerTurnStart（提前打 `turn start sync`，能量仍为 0）；真正 SetupPlayerTurn 之后 ResetEnergy
# 才把能量补上，并再次 OnPlayerTurnStart（`turn init skipped dup turn=`）。费用>0 的牌（如 FEED_GUEST）
# 必须在真实回合之后 play，否则 TryManualPlay=False（0 费 CHILDHOOD_END 不受影响）。
wait_player_turn() { # label [tries]
    local label="$1" tries="${2:-40}" out e i
    for i in $(seq 1 "$tries"); do
        out=$(v2 cmd "state" "state form=" 20 2>&1) || true
        e=$(printf '%s\n' "$out" | grep -oE 'energy=[0-9]+' | tail -n 1 | cut -d= -f2)
        if [ -n "$e" ] && [ "$e" -ge 1 ]; then
            record "  player turn ready after $i poll(s) (${label} energy=$e)"
            return 0
        fi
        sleep 2
    done
    record "  WARN player turn not ready (${label}) after $tries polls"
    return 1
}

enter_combat() { # label
    local label="$1"
    case_cmd "$label continue" "press:continue" "room entered: CombatRoom" 420 || return 1
    wait_log "$label turn" "turn start sync" 150 || return 1
    wait_player_turn "$label" 40 || true
    sleep 3
    return 0
}

php_of() { printf '%s\n' "$1" | grep -oE "php=[0-9]+/" | head -n 1 | cut -d= -f2 | cut -d/ -f1; }
hp_max() { printf '%s\n' "$1" | grep -oE "php=[0-9]+/[0-9]+" | head -n 1 | cut -d/ -f2; }
osty_of() { printf '%s\n' "$1" | grep -oE "osty=[0-9]+/[0-9]+" | head -n 1 | cut -d= -f2; }
count_re() { grep -cE -- "$2" "$(glog)" 2>/dev/null || true; }
# 最近一次 t:hand 的牌数（注意 game.log 里先有 `t:hand start ...` 调度日志，最后一行才是牌表）
hand_count() { grep -E '^\[zhiji\] t:hand ' "$(glog)" | tail -n 1 | sed -E 's/^.*t:hand //; s/\([^)]*\)//g' | wc -w; }

# 校验最近 want 条 contract enemy hp：N == B + ceil(B*4*K/100)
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

# ------------------------------------------------------------------ prefs ----
run_pref_case() { # label json("__NONE__"=删除) expected-pattern
    local label="$1" json="$2" expect="$3"
    S="${PREFIX}pf${label}"; P=""
    record "== prefs/$label session=$S"
    new_profile "${PREFIX}-pf-${label}" raw
    rm -f "$(prefs_file)"
    if [ "$json" != "__NONE__" ]; then printf '%s' "$json" > "$(prefs_file)"; fi
    record "  prefs: $(cat "$(prefs_file)" 2>/dev/null || echo '<absent>')"
    start_sess "prefs-$label" || { stop_sess "prefs-$label"; return; }
    case_cmd "prefs/$label t:contract" "t:contract" "$expect" 40
    # 失败时 CASE_OUT 可能只有 v2 的超时提示；从 game.log 取最后的真实 t:contract 输出行做证据。
    line=$(grep -E '^\[zhiji\] t:contract level=' "$(glog)" 2>/dev/null | tail -n 1)
    [ -n "$line" ] || line=$(last_line "$CASE_OUT")
    record "  actual: $line"
    stop_sess "prefs-$label"
}

scenario_prefs() {
    record "== prefs（旧/损坏 prefs 钳制）"
    run_pref_case "old" "__NONE__" "t:contract level=0 unlocked=1 select=0 label=关"
    run_pref_case "neg99" '{"animMode":1,"animOn":true,"animSpeed":1,"motionMode":0,"contractLevel":-3,"contractUnlocked":99}' \
        "t:contract level=0 unlocked=5 select=0 label=关"
    run_pref_case "lv5only" '{"animMode":1,"animOn":true,"animSpeed":1,"motionMode":0,"contractLevel":5}' \
        "t:contract level=1 unlocked=1 select=1 label=1 级 薄餐"
    run_pref_case "lv3low" '{"animMode":1,"animOn":true,"animSpeed":1,"motionMode":0,"contractLevel":3,"contractUnlocked":2}' \
        "t:contract level=2 unlocked=2 select=2 label=2 级 饥肠"
    run_pref_case "unl0" '{"animMode":1,"animOn":true,"animSpeed":1,"motionMode":0,"contractLevel":0,"contractUnlocked":0}' \
        "t:contract level=0 unlocked=1 select=0 label=关"
}

# ---------------------------------------------------------------- oldsave ----
scenario_oldsave() {
    local label="oldsave" line n
    S="${PREFIX}old"; record "== oldsave session=$S"
    new_profile "${PREFIX}-old-profile" clean
    local save; save="$(run_save)"
    record "  current_run.save=$save"
    if [ -n "$save" ] && grep -q 'ZhijiContract' "$save"; then
        fail "$label base save unexpectedly contains ZhijiContract (cannot simulate old save)"
    else
        pass "$label base save has no ZhijiContract (old save)"
    fi
    rm -f "$(prefs_file)"
    start_sess "$label" || { stop_sess "$label"; return; }
    case_cmd "$label menu" "t:contract" "t:contract level=0 unlocked=1 select=0 label=关" 40
    enter_combat "$label" || { stop_sess "$label"; return; }
    case_cmd "$label run=0" "t:contract" "t:contract level=0 unlocked=1 select=0 label=关 run=0 runLabel=关" 30
    if grep -qF 'contract snapshot' "$(glog)" 2>/dev/null; then fail "$label no contract snapshot on old save"; else pass "$label no contract snapshot on old save"; fi
    case_cmd "$label enc" "t:enc:SLIMES_WEAK@3" "t:enc done SLIMES_WEAK status=RanToCompletion" 300 || { stop_sess "$label"; return; }
    sleep 5
    n=$(count_re "$label" 'contract enemy hp')
    check_eq "$label old save no enemy boost" "$n" "0"
    case_cmd "$label never" "t:forcedodge:never" "t:forcedodge force=False never=True" 30
    case_cmd "$label pulse" "pulse:400" "debug pulse \+400" 30
    case_cmd "$label evolve" "evolve" "debug evolve form=RedGod " 30 || { stop_sess "$label"; return; }
    line=$(grep -E 'debug evolve form=RedGod' "$(glog)" | tail -n 1)
    check_has "$label old save lv0 evolve feast=13" "$line" " feast=13 "
    line=$(grep -E 'evolve relic stilts' "$(glog)" | tail -n 1)
    check_has "$label old save lv0 stilts +8" "$line" "evolve relic stilts +8"
    if grep -qF 'contract blood rite' "$(glog)" 2>/dev/null; then fail "$label old save no blood rite"; else pass "$label old save no blood rite"; fi
    stop_sess "$label"
}

# -------------------------------------------------------------------- pet ----
scenario_pet() {
    local label="pet" line maxh exp loss st n before after newlines
    S="${PREFIX}pet"; record "== pet（2 级有血肉 3.5%）session=$S"
    new_profile "${PREFIX}-pet-profile" clean
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    case_cmd "$label unlock2" "t:contract:unlock:2" "t:contract unlock unlocked=2 select=0" 30
    case_cmd "$label select2" "t:contract:2" "t:contract select=2 label=2 级 饥肠" 30
    case_cmd "$label apply2" "t:contract:apply:2" "t:contract applied level=2 relic=ok " 30 || { stop_sess "$label"; return; }
    case_cmd "$label give" "give:FEED_GUEST" "debug give FEED_GUEST ok=True" 30 || { stop_sess "$label"; return; }
    sleep 1
    case_cmd "$label play" "play:FEED_GUEST" "cpldone FEED_GUEST" 120 || { stop_sess "$label"; return; }
    sleep 2
    case_cmd "$label state pet" "state" "state form=" 30
    st=$(last_line "$CASE_OUT")
    check_has "$label osty alive=4/4" "$st" "osty=4/4"
    maxh=$(hp_max "$st")
    record "  after FEED_GUEST: $(printf '%s' "$st" | grep -oE 'php=[0-9]+/[0-9]+') maxHp=$maxh"
    case_cmd "$label never" "t:forcedodge:never" "t:forcedodge force=False never=True" 30
    case_cmd "$label pulse" "pulse:400" "debug pulse \+400" 30 || { stop_sess "$label"; return; }
    sleep 2
    # pulse: 测试台只改 ZhijiState，不调用 ZhijiPowers.Sync → FaminePower 预览不会马上刷新（真实出牌在 Sync 末尾刷新）。
    # 再打一张 ZHIJI_DEFEND（1 费，基础防御；不改变饥饿/血肉）触发 Sync，再读预览。
    # 注意不要用第二张 FEED_GUEST 触发：它会 AddHunger(-6)（100→94），预览值就不在 hunger=100 口径上了。
    case_cmd "$label give2" "give:ZHIJI_DEFEND" "debug give ZHIJI_DEFEND ok=True" 30 || { stop_sess "$label"; return; }
    sleep 1
    case_cmd "$label play2" "play:ZHIJI_DEFEND" "cpldone ZHIJI_DEFEND" 120 || { stop_sess "$label"; return; }
    sleep 2
    case_cmd "$label powers" "powers" "player\[ZHIJI\]" 30
    line=$(grep -E '^\[zhiji\] powers ' "$(glog)" | tail -n 1)
    record "  $line"
    exp=$(( (maxh * 35 + 999) / 1000 ))
    check_re "$label FAMINE_POWER preview=ceil(max*3.5%)" "$line" "FAMINE_POWER=$exp( |$)"
    check_re "$label HUNGER_POWER=100" "$line" "HUNGER_POWER=100( |$)"
    case_cmd "$label famine" "t:famine" "t:famine hunger=100 loss=" 30 || { stop_sess "$label"; return; }
    line=$(grep -E 't:famine hunger=100 loss=[0-9]+' "$(glog)" | tail -n 1)
    loss=$(printf '%s\n' "$line" | sed -nE 's/.*t:famine hunger=100 loss=([0-9]+).*/\1/p')
    record "  $line (expected $exp = ceil($maxh*3.5%))"
    check_eq "$label famine loss" "$loss" "$exp"
    # 中途改选只影响下一局：unlock:5 → select 4，但当前局 run=2；新开战仍 lv=2。
    case_cmd "$label unlock5" "t:contract:unlock:5" "t:contract unlock unlocked=5 select=2" 30
    case_cmd "$label select4" "t:contract:4" "t:contract select=4 label=4 级 血祭" 30
    case_cmd "$label run stays 2" "t:contract" "t:contract level=4 unlocked=5 select=4 label=4 级 血祭 run=2 runLabel=2 级 饥肠" 30
    before=$(count_re "$label" 'contract enemy hp')
    case_cmd "$label enc2" "t:enc:SLIMES_WEAK@3" "t:enc done SLIMES_WEAK status=RanToCompletion" 300 || { stop_sess "$label"; return; }
    sleep 5
    after=$(count_re "$label" 'contract enemy hp')
    newlines=$(grep -E 'contract enemy hp' "$(glog)" | tail -n "$((after - before))")
    check_re "$label new combat still lv=2" "$newlines" '\(lv=2 id='
    if printf '%s' "$newlines" | grep -q '(lv=4'; then fail "$label new combat not lv4"; else pass "$label new combat not lv4"; fi
    stop_sess "$label"
}

# -------------------------------------------------------------- bloodedge ----
scenario_bloodedge() {
    local label="bloodedge" line st
    S="${PREFIX}ble"; record "== bloodedge（4 级 hp=9 / hp=1）session=$S"
    new_profile "${PREFIX}-ble-profile" clean
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    case_cmd "$label unlock4" "t:contract:unlock:4" "t:contract unlock unlocked=4 select=0" 30
    case_cmd "$label select4" "t:contract:4" "t:contract select=4 label=4 级 血祭" 30
    case_cmd "$label apply4" "t:contract:apply:4" "t:contract applied level=4 relic=ok " 30 || { stop_sess "$label"; return; }
    # hp=9 → cost=ceil(0.9)=1 → 8
    case_cmd "$label setph9" "setph:9" "debug setph -> 9" 30 || { stop_sess "$label"; return; }
    case_cmd "$label war1" "war" "granted CHILDHOOD_END" 30 || { stop_sess "$label"; return; }
    sleep 2
    case_cmd "$label play1" "play:CHILDHOOD_END" "cpldone CHILDHOOD_END" 120 || { stop_sess "$label"; return; }
    sleep 2
    line=$(grep -F 'contract blood rite cost=1 hp=9 -> 8 (lv=4)' "$(glog)" | tail -n 1)
    if [ -n "$line" ]; then pass "$label hp=9 cost=1 -> 8"; else fail "$label hp=9 cost=1 -> 8 (missing; log: $(grep -F 'contract blood rite' "$(glog)" | tail -n 1))"; fi
    case_cmd "$label state1" "state" "state form=RedGod" 30
    st=$(last_line "$CASE_OUT")
    check_has "$label hp=8 after first" "$st" "php=8/"
    check_has "$label no pulse from blood rite" "$st" " pulse=0 "
    case_cmd "$label nolethal" "powers" "player\[ZHIJI\]" 30
    # 复位 → hp=1 → cost=0（至少留 1、不致死）
    case_cmd "$label normal" "normal" "debug normal form=Normal" 30 || { stop_sess "$label"; return; }
    case_cmd "$label setph1" "setph:1" "debug setph -> 1" 30 || { stop_sess "$label"; return; }
    case_cmd "$label war2" "war" "granted CHILDHOOD_END" 30 || { stop_sess "$label"; return; }
    sleep 2
    case_cmd "$label play2" "play:CHILDHOOD_END" "cpldone CHILDHOOD_END" 120 || { stop_sess "$label"; return; }
    sleep 2
    line=$(grep -F 'contract blood rite cost=0 hp=1' "$(glog)" | tail -n 1)
    if [ -n "$line" ]; then pass "$label hp=1 cost=0"; else fail "$label hp=1 cost=0 (missing; log: $(grep -F 'contract blood rite' "$(glog)" | tail -n 1))"; fi
    if grep -qF 'contract blood rite cost=1 hp=1' "$(glog)" 2>/dev/null; then fail "$label hp=1 must not cost 1"; else pass "$label hp=1 must not cost 1"; fi
    case_cmd "$label state2" "state" "state form=RedGod" 30
    st=$(last_line "$CASE_OUT")
    check_has "$label hp stays 1 alive" "$st" "php=1/"
    # 注意：战斗建立时会打 `death settle timer ready`（setup），不是死亡；只看真实死亡结算 `: death settle start`。
    if grep -qF ': death settle start' "$(glog)" 2>/dev/null; then fail "$label no death from blood rite"; else pass "$label no death from blood rite"; fi
    stop_sess "$label"
}

# ---------------------------------------------------------------- unbound ----
# 3 级「慢宴」× 失控之心：按 lead 决策/引擎语义 = 正常牌组抽 5（慢宴不作用；unboundDraw 直接 return true）。
# 实测（3.3.111，agent-53）：turn1 抽 5；apply3 后 turn2 抽 5（15% 自动出牌打出 1 张时手牌=4）；turn3 抽 5；
# 全程 reddraw/intercepted/reddraw -> 4 均为 0。15% 自动出牌是异步的（`unbound auto play X ok=True` →
# `playing card X` → `hand refresh cards=4`），所以手牌只断言 ∈ {4,5}，不断言固定 5。
scenario_unbound() {
    local label="unbound" h a base now i
    S="${PREFIX}unb"; P="${PREFIX}-unb-profile"
    record "== unbound（3 级慢宴 × 失控之心）session=$S profile=$P"
    python3 "$ROOT/tools/oldsave.py" --testenv "$TESTENV" --base "$BASE" --name "$P" --force \
        --remove-relic CRIMSON_CRADLE --remove-relic SATED_STOMACH --remove-relic SHADOW_CLOAK \
        --remove-relic BLOOD_HOURGLASS --remove-relic BLACK_NAPKIN --remove-relic DINNER_BELL \
        --remove-relic MEAT_ON_THE_BONE --add-relic UNBOUND_HEART >> "$REPORT" 2>&1
    rm -f "$TESTENV/saves/$P/.local/share/SlayTheSpire2/zhiji_debug" \
          "$TESTENV/saves/$P/.local/share/SlayTheSpire2/zhiji_hpmult" \
          "$TESTENV/saves/$P/.local/share/SlayTheSpire2/zhiji_prefs.json" \
          "$TESTENV/saves/$P/.local/share/SlayTheSpire2/zhiji_cmd"
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    sleep 8
    case_cmd "$label red form" "state" "state form=RedGod" 30
    case_cmd "$label heart" "t:runflags" "hasUnboundHeart=True" 30
    case_cmd "$label hand1" "t:hand" "t:hand " 30 || { stop_sess "$label"; return; }
    sleep 2
    h=$(hand_count); record "  turn1 hand_count=$h"
    if [ "$h" -eq 5 ] || [ "$h" -eq 4 ]; then pass "$label turn1 hand in {4,5} (normal draw 5; 4=autoplay)"; else fail "$label turn1 hand_count=$h (want 4|5)"; fi
    case_cmd "$label unlock3" "t:contract:unlock:3" "t:contract unlock unlocked=3" 30
    case_cmd "$label select3" "t:contract:3" "t:contract select=3" 30
    case_cmd "$label apply3" "t:contract:apply:3" "t:contract applied level=3" 30 || { stop_sess "$label"; return; }
    case_cmd "$label run3" "t:contract" "run=3" 30
    base=$(count_re "$label" 'turn start sync')
    case_cmd "$label endturn" "endturn" "debug endturn" 30 || { stop_sess "$label"; return; }
    now=$base; for i in $(seq 1 75); do now=$(count_re "$label" 'turn start sync'); [ "$now" -gt "$base" ] && break; sleep 2; done
    record "  turn2 started sync=$now (base=$base)"
    sleep 20
    case_cmd "$label hand2" "t:hand" "t:hand " 30 || { stop_sess "$label"; return; }
    sleep 2
    h=$(hand_count); a=$(count_re "$label" 'unbound auto play .* ok=True')
    record "  turn2 hand_count=$h autoplay_ok(cumulative)=$a"
    if [ "$h" -eq 5 ] || [ "$h" -eq 4 ]; then pass "$label turn2 hand in {4,5} (normal draw 5; 4=autoplay played 1)"; else fail "$label turn2 hand_count=$h (want 4|5; autoplay_ok=$a)"; fi
    check_eq "$label no reddraw done" "$(count_re "$label" 'reddraw done')" "0"
    check_eq "$label no turn draw intercepted" "$(count_re "$label" 'turn draw intercepted')" "0"
    check_eq "$label no reddraw -> 4" "$(count_re "$label" 'reddraw done: before=[0-9]+ -> 4')" "0"
    stop_sess "$label"
}

want() { printf '%s' ",$ONLY," | grep -qF ",$1,"; }

record "wave10 prefix=$PREFIX base=$BASE only=$ONLY env=$TESTENV start=$STAMP"
if want prefs; then scenario_prefs; fi
if want oldsave; then scenario_oldsave; fi
if want pet; then scenario_pet; fi
if want bloodedge; then scenario_bloodedge; fi
if want unbound; then scenario_unbound; fi

record "wave10 RESULT: $( [ "$FAIL" = "0" ] && echo PASS || echo FAIL ) checks=$CHECKS fail=$FAIL evidence=$EVIDENCE"
exit "$FAIL"
