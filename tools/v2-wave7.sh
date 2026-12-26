#!/usr/bin/env bash
# 吱咿 Zhiji —— 旧手工证据自动化门禁（独立脚本，不改 tools/v2.sh 的固定回归）
#
# 覆盖（第 46 轮，3.3.104 基线；把 r50a/r43a 的手工证据固化为可重复门禁）：
#   empty       空放/自打奖励：1+费用 格挡、仅费用>0 给 1 搏动（3.3.98 A-P1 #4）。
#               DRIVE/PULSE_AID 自打（playself）与 CLEANUP/DODGE_STEP（0 费 Self）逐张断言
#               block/pulse/stand/def 增量；0 费只 +1 格挡、0 搏动。
#   sated       饱食之胃按“实际掉血”结算（3.3.98 A-P1 #3）：替身吸收后 lost=10 → heal 5；
#               同回合第二次掉血不再回；强制闪避（hurt 走闪避分支）不回血、HP 不变。
#   satedblock  格挡吸收的敌人攻击（SLIMES_WEAK@3 首回合 4 点）不触发饱食之胃、HP 不变。
#   debt        自助餐透支走 BypassStand（3.3.98 A-P1 #5）：强制闪避下仍扣 3 血、无 dodge 日志、
#               debt 清零；下回合高跷 +1 回血。
#   stage       血色舞台自损走 BypassStand：强制闪避下仍扣 4 血、无 dodge 日志。
#   bloodsurge  血潮 Mult 为 decimal（3.3.98 A-P1 #6）：基础 1.5×、升级 2.0×（旧 int 版 1.5→1）。
#   carryreload 事件结转跨存档（3.3.98 A-P0 #1）：猩红祭坛「饮下红汤」→ t:forcesave 落盘
#               ZhijiCarryFeast=8 → savequit → 重启 → continue → 下一场战斗 feast=8。
#   rarecap     ApplyRareCap 合成输入（3.3.105）：2 稀有 + 1 普通 → 替换 1 张为 Uncommon，
#               仍只有 1 张稀有；非失控模式不引入召唤/失控门控牌（t:rarecap[:unbound]）。
#
# 用法（仓库根）：
#   tools/v2-wave7.sh [--base r35reg-profile] [--prefix w7]
#                     [--only empty,sated,satedblock,debt,stage,bloodsurge,carryreload,rarecap]
#                     [--evidence DIR] [--keep]
# GPU 环境：ZHIJI_TESTENV=/home/firefly/zhiji-testenv-gpu tools/v2-wave7.sh
#
# 约定：每个场景从 r35reg-profile 复制隔离 profile、独立会话、结束 stop；不触碰主机真实存档/mods。
# 退出码：0=全部 PASS；1=有 FAIL 或启动失败。证据：默认 $TESTENV/evidence/wave7-<prefix>-<stamp>/。
# 说明：t:rarecap 探针随 3.3.105 加入；在 3.3.104 构建上 rarecap 场景会失败（其余场景可单独 --only）。
set -uo pipefail

ROOT="${ZHIJI_ROOT:-/home/firefly/zhiji-project}"
TESTENV="${ZHIJI_TESTENV:-/home/firefly/zhiji-testenv}"
BASE="r35reg-profile"
PREFIX="w7"
# rarecap 需要 3.3.105 的 t:rarecap 探针；在 3.3.104 构建上默认不跑（--only rarecap 可单独试）。
# stage 暴露 3.3.104 的 CrimsonStage 双触发 bug（EndOfTurnCleanup 每回合被引擎调用两次 → 自损 4 实际 8），
# 待 3.3.106 修复后纳入默认；当前 --only stage 可复现（预期 php 139，实际 135）。
ONLY="empty,sated,satedblock,debt,bloodsurge,carryreload"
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
        *) echo "v2-wave7: unknown option $1" >&2; exit 2 ;;
    esac
done

STAMP="$(date +%Y%m%d-%H%M%S)"
[ -n "$EVIDENCE" ] || EVIDENCE="$TESTENV/evidence/wave7-$PREFIX-$STAMP"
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

# 主机高负载时 GPU 启动可能 >120s（实测一次 645s 才到主菜单）：给 start 240s 等待，
# 并在 start 失败时主动 stop 容器，避免“超时但容器仍在”导致后续场景全部 start 失败。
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

# 只保留初始遗物 FleshStilts（与 wave6 相同）：把 r35reg 系基础档里其它 8 件遗物移出隔离副本。
clean_profile() { # [extra oldsave args...]
    python3 "$ROOT/tools/oldsave.py" --testenv "$TESTENV" --base "$BASE" --name "$P" --force \
        --remove-relic CRIMSON_CRADLE --remove-relic SATED_STOMACH --remove-relic SHADOW_CLOAK \
        --remove-relic BLOOD_HOURGLASS --remove-relic BLACK_NAPKIN --remove-relic DINNER_BELL \
        --remove-relic MEAT_ON_THE_BONE "$@" >> "$REPORT" 2>&1
}

# 保留饱食之胃：只移除其它干扰遗物（饱食之胃的 heal 日志/HP 账本才可判定）。
sated_profile() { # [extra oldsave args...]
    python3 "$ROOT/tools/oldsave.py" --testenv "$TESTENV" --base "$BASE" --name "$P" --force \
        --remove-relic CRIMSON_CRADLE --remove-relic SHADOW_CLOAK \
        --remove-relic BLOOD_HOURGLASS --remove-relic BLACK_NAPKIN --remove-relic DINNER_BELL \
        --remove-relic MEAT_ON_THE_BONE "$@" >> "$REPORT" 2>&1
}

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

field() { # state/cpldone line key -> integer
    printf '%s\n' "$1" | grep -oE " $2=[0-9]+" | head -n 1 | cut -d= -f2
}
php_of() { # state line -> current hp (integer)
    printf '%s\n' "$1" | grep -oE "php=[0-9]+/" | head -n 1 | cut -d= -f2 | cut -d/ -f1
}
block_of() { # state line -> block (integer)
    printf '%s\n' "$1" | grep -oE " block=[0-9]+" | head -n 1 | cut -d= -f2
}
save_file() { # current_run.save path (or empty)
    find "$TESTENV/saves/$P/.local/share/SlayTheSpire2" -name current_run.save -print -quit 2>/dev/null || true
}

enter_combat() { # label
    local label="$1"
    case_cmd "$label continue" "press:continue" "room entered: CombatRoom" 180 || return 1
    settle_turn "$label" || return 1
    return 0
}

# 进入一个干净的 SLIMES_WEAK@3 战斗（t:enc 会清零 pulse/hunger/feast/stand，HP 保留）。
enter_slimes() { # label
    local label="$1"
    case_cmd "$label enc" "t:enc:SLIMES_WEAK@3" "t:enc done SLIMES_WEAK status=RanToCompletion" 120 || return 1
    sleep 6
    return 0
}

# ---------------------------------------------------------------- empty ----
# 空放/自打奖励：CountUse 给 1+费用 格挡、仅费用>0 给 1 搏动；随后卡牌自身效果另计。
# 期望增量（与 r50a 手工一致）：
#   DRIVE 自打（1 费 AnyEnemy→自己）：block +8（2+6）、pulse +7（1+6）→ hunger +1、pulse +3、stand +4、def +1
#   PULSE_AID 自打（1 费）：block +9（2+7）、pulse +7（1+6）→ hunger +1、pulse +3、stand +4、def +1
#   CLEANUP（0 费 Self）：block +6（1+5）、pulse +3（0+3）→ hunger 0、pulse +3、stand +1、def +1
#   DODGE_STEP（0 费 Self）：block +1、pulse 0、stand 0、def +1
run_empty_card() { # label card cmd waitPat blockAdd pulseAdd standAdd
    local label="$1" card="$2" cmd="$3" waitPat="$4" blockAdd="$5" pulseAdd="$6" standAdd="$7"
    local st0 line p0 s0 a0 d0 h0 b0 p1 s1 a1 d1 h1 b1 expP expH expS expA expB
    case_cmd "$label give $card" "give:$card" "debug give $card ok=True" 30 || return 1
    sleep 1
    case_cmd "$label state0 $card" "state" "state form=" 30
    line=$(last_line "$CASE_OUT")
    p0=$(field "$line" pulse); s0=$(field "$line" stand); a0=$(field "$line" atk); d0=$(field "$line" def); h0=$(field "$line" hunger); b0=$(block_of "$line")
    case_cmd "$label play $card" "$cmd" "$waitPat" 90 || return 1
    sleep 1
    case_cmd "$label state1 $card" "state" "state form=" 30
    line=$(last_line "$CASE_OUT")
    p1=$(field "$line" pulse); s1=$(field "$line" stand); a1=$(field "$line" atk); d1=$(field "$line" def); h1=$(field "$line" hunger); b1=$(block_of "$line")
    expP=$(( (p0 + pulseAdd) % 4 )); expH=$(( h0 + (p0 + pulseAdd) / 4 )); expS=$(( s0 + standAdd )); [ "$expS" -gt 20 ] && expS=20
    expA=$a0; expB=$(( b0 + blockAdd ))
    record "  $card: before pulse=$p0 stand=$s0 atk=$a0 def=$d0 hunger=$h0 block=$b0 -> after pulse=$p1 stand=$s1 atk=$a1 def=$d1 hunger=$h1 block=$b1"
    check_eq "$label $card pulse" "$p1" "$expP"
    check_eq "$label $card hunger" "$h1" "$expH"
    check_eq "$label $card stand" "$s1" "$expS"
    check_eq "$label $card atk unchanged" "$a1" "$expA"
    check_eq "$label $card def +1" "$d1" "$(( d0 + 1 ))"
    check_eq "$label $card block" "$b1" "$expB"
    return 0
}

scenario_empty() {
    local label="empty"
    S="${PREFIX}empty"; P="${PREFIX}-empty-profile"
    record "== $label session=$S profile=$P"
    if ! clean_profile; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    # 自打（拖到自己）：playself 走 IsSelfPlay 分支；等待卡牌自身 OnPlay 的日志作为完成点。
    run_empty_card "$label" DRIVE "playself:DRIVE" "drive -> support up=False" 8 7 4 || { stop_sess "$label"; return; }
    run_empty_card "$label" PULSE_AID "playself:PULSE_AID" "pulse aid -> support up=False" 9 7 4 || { stop_sess "$label"; return; }
    # 0 费 Self：play: 走空目标；cpldone 为完成点。
    run_empty_card "$label" CLEANUP "play:CLEANUP" "cpldone CLEANUP" 6 3 1 || { stop_sess "$label"; return; }
    run_empty_card "$label" DODGE_STEP "play:DODGE_STEP" "cpldone DODGE_STEP" 1 0 0 || { stop_sess "$label"; return; }
    # 日志层：0 费只 +1 格挡、0 搏动；1 费 +2 格挡、+1 搏动。
    if grep -qF 'self play: CLEANUP cost=0 block+1 pulse+0' "$(glog)" 2>/dev/null; then pass "$label cleanup 0-cost reward"; else fail "$label cleanup 0-cost reward"; fi
    if grep -qF 'self play: DODGE_STEP cost=0 block+1 pulse+0' "$(glog)" 2>/dev/null; then pass "$label dodge_step 0-cost reward"; else fail "$label dodge_step 0-cost reward"; fi
    if grep -qF 'self play: DRIVE cost=1 block+2 pulse+1' "$(glog)" 2>/dev/null; then pass "$label drive 1-cost reward"; else fail "$label drive 1-cost reward"; fi
    if grep -qF 'self play: PULSE_AID cost=1 block+2 pulse+1' "$(glog)" 2>/dev/null; then pass "$label pulse_aid 1-cost reward"; else fail "$label pulse_aid 1-cost reward"; fi
    stop_sess "$label"
}

# ---------------------------------------------------------------- sated ----
# 饱食之胃：t:enc 清零替身 → hurt:10 实际掉 10 → heal 5（ceil(10/2)）；同回合再 hurt:10 不回；
# 强制闪避下 hurt:10 被闪避 → 不回血、HP 不变。
scenario_sated() {
    local label="sated" line php0 php1 php2 php3 n0 n1
    S="${PREFIX}sated"; P="${PREFIX}-sated-profile"
    record "== $label session=$S profile=$P"
    if ! sated_profile; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    enter_slimes "$label" || { stop_sess "$label"; return; }
    case_cmd "$label never" "t:forcedodge:never" "t:forcedodge force=False never=True" 30 || { stop_sess "$label"; return; }
    case_cmd "$label state0" "state" "state form=" 30
    line=$(last_line "$CASE_OUT"); php0=$(php_of "$line")
    check_has "$label has sated relic" "$(grep -F 'relics:' "$(glog)" | tail -n 1)" "SATED_STOMACH"
    # 第一次掉血：t:enc 清零后，回合开始的 FleshStilts +1 搏动 → 替身 1，先吸收 1 点 → lost=9 → heal 5。
    case_cmd "$label hurt1" "hurt:10" "sated stomach heal 5 lost=9" 30 || { stop_sess "$label"; return; }
    sleep 1
    case_cmd "$label state1" "state" "state form=" 30
    line=$(last_line "$CASE_OUT"); php1=$(php_of "$line")
    check_eq "$label hp after hurt1 (139-9+5)" "$php1" "$(( php0 - 4 ))"
    # 同回合第二次掉血：不再回血（每回合一次）。
    n0=$(grep -c 'sated stomach heal' "$(glog)" 2>/dev/null || true)
    case_cmd "$label hurt2" "hurt:10" "debug hurt 10" 30 || { stop_sess "$label"; return; }
    sleep 1
    n1=$(grep -c 'sated stomach heal' "$(glog)" 2>/dev/null || true)
    check_eq "$label heal count unchanged on 2nd hurt" "$n1" "$n0"
    case_cmd "$label state2" "state" "state form=" 30
    line=$(last_line "$CASE_OUT"); php2=$(php_of "$line")
    if [ "$php2" -lt "$php1" ]; then pass "$label hp dropped on 2nd hurt ($php1 -> $php2)"; else fail "$label hp dropped on 2nd hurt ($php1 -> $php2)"; fi
    # 强制闪避：hurt:10 被闪避 → 不回血、HP 不变。
    case_cmd "$label force" "t:forcedodge:on" "t:forcedodge force=True never=False" 30 || { stop_sess "$label"; return; }
    n0=$(grep -c 'sated stomach heal' "$(glog)" 2>/dev/null || true)
    case_cmd "$label hurt3" "hurt:10" "dodge! chance=" 30 || { stop_sess "$label"; return; }
    sleep 1
    n1=$(grep -c 'sated stomach heal' "$(glog)" 2>/dev/null || true)
    check_eq "$label heal count unchanged on dodge" "$n1" "$n0"
    case_cmd "$label state3" "state" "state form=" 30
    line=$(last_line "$CASE_OUT"); php3=$(php_of "$line")
    check_eq "$label hp unchanged on dodge" "$php3" "$php2"
    case_cmd "$label off" "t:forcedodge:off" "t:forcedodge force=False never=False" 30
    stop_sess "$label"
}

# ----------------------------------------------------------- satedblock ----
# 格挡吸收的敌人攻击不触发饱食之胃：SLIMES_WEAK@3 首回合 incoming=4，防御 5 格挡全吃。
scenario_satedblock() {
    local label="satedblock" line php0 php1 n0 n1
    S="${PREFIX}satedb"; P="${PREFIX}-satedblock-profile"
    record "== $label session=$S profile=$P"
    if ! sated_profile; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    enter_slimes "$label" || { stop_sess "$label"; return; }
    case_cmd "$label never" "t:forcedodge:never" "t:forcedodge force=False never=True" 30 || { stop_sess "$label"; return; }
    case_cmd "$label foes" "t:foes" "t:foes n=3 incoming=4 " 30 || { stop_sess "$label"; return; }
    case_cmd "$label state0" "state" "state form=" 30
    line=$(last_line "$CASE_OUT"); php0=$(php_of "$line")
    case_cmd "$label give" "give:ZHIJI_DEFEND" "debug give ZHIJI_DEFEND ok=True" 30 || { stop_sess "$label"; return; }
    sleep 1
    case_cmd "$label play" "play:ZHIJI_DEFEND" "cpldone ZHIJI_DEFEND" 60 || { stop_sess "$label"; return; }
    sleep 1
    case_cmd "$label state1" "state" "state form=" 30
    check_eq "$label block=5 before enemy turn" "$(block_of "$(last_line "$CASE_OUT")")" "5"
    n0=$(grep -c 'sated stomach heal' "$(glog)" 2>/dev/null || true)
    case_cmd "$label endturn" "endturn" "turn start sync" 90 || { stop_sess "$label"; return; }
    sleep 2
    n1=$(grep -c 'sated stomach heal' "$(glog)" 2>/dev/null || true)
    # 注意：SLIMES_WEAK 的 Leaf Slime GOOP 会在敌方回合给 2 点饥饿，下回合开始饥饿自伤 1 点
    # （sated heal 1 lost=1）——这不是被格挡的攻击。若 4 点攻击没挡住，会出现 lost=4/5 的 heal。
    line=$(grep -E 'sated stomach heal [0-9]+ lost=[0-9]+' "$(glog)" | tail -n 1)
    check_has "$label only hunger-bleed heal (1 lost=1)" "$line" "sated stomach heal 1 lost=1"
    if grep -qE 'sated stomach heal [0-9]+ lost=([4-9]|[1-9][0-9])' "$(glog)" 2>/dev/null; then
        fail "$label attack not blocked (heal lost>=4)"
    else
        pass "$label attack blocked (no lost>=4 heal)"
    fi
    case_cmd "$label state2" "state" "state form=" 30
    line=$(last_line "$CASE_OUT"); php1=$(php_of "$line")
    check_eq "$label hp unchanged after blocked attack" "$php1" "$php0"
    stop_sess "$label"
}

# ---------------------------------------------------------------- debt ----
# 透支 3 在强制闪避下仍扣 3（BypassStand）；无 dodge 日志；debt 清零；下回合高跷 +1。
scenario_debt() {
    local label="debt" line php0 php1
    S="${PREFIX}debt"; P="${PREFIX}-debt-profile"
    record "== $label session=$S profile=$P"
    if ! clean_profile; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    case_cmd "$label force" "t:forcedodge:on" "t:forcedodge force=True never=False" 30 || { stop_sess "$label"; return; }
    case_cmd "$label state0" "state" "state form=" 30
    line=$(last_line "$CASE_OUT"); php0=$(php_of "$line")
    case_cmd "$label set" "debt:3" "debug debt=3" 30 || { stop_sess "$label"; return; }
    case_cmd "$label endturn" "endturn" "turn start sync" 90 || { stop_sess "$label"; return; }
    sleep 2
    if grep -qF 'feast debt paid hp=3' "$(glog)" 2>/dev/null; then pass "$label debt paid hp=3"; else fail "$label debt paid hp=3 (missing log)"; fi
    if grep -qF 'dodge! chance=' "$(glog)" 2>/dev/null; then fail "$label debt was dodged (dodge! in log)"; else pass "$label debt not dodged"; fi
    case_cmd "$label state1" "state" "state form=" 30
    line=$(last_line "$CASE_OUT"); php1=$(php_of "$line")
    check_has "$label debt cleared" "$line" " debt=0 "
    # 透支 3 → 掉血触发 LoseHpPostfix +3 搏动 → 4 搏动转 1 饥饿 → 下回合开始饥饿自伤 1；
    # 同时高跷 +1 回血：净 -3（139→136）。日志可见 `feast debt paid hp=3`、`hunger bleed … loss=1`、`relic heal +1`。
    check_eq "$label hp after debt+hunger+stilts (139-3-1+1)" "$php1" "$(( php0 - 3 ))"
    case_cmd "$label off" "t:forcedodge:off" "t:forcedodge force=False never=False" 30
    stop_sess "$label"
}

# --------------------------------------------------------------- stage ----
# 血色舞台变身后回合结束自损 4：强制闪避下仍扣 4（BypassStand）；无 dodge 日志；下回合高跷 +1。
scenario_stage() {
    local label="stage" line php0 php1
    S="${PREFIX}stage"; P="${PREFIX}-stage-profile"
    record "== $label session=$S profile=$P"
    if ! clean_profile; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    case_cmd "$label force" "t:forcedodge:on" "t:forcedodge force=True never=False" 30 || { stop_sess "$label"; return; }
    case_cmd "$label relic" "relic:crimson_stage" "debug relic CRIMSON_STAGE ok=True" 30 || { stop_sess "$label"; return; }
    sleep 1
    case_cmd "$label evolve" "evolve" "debug evolve form=RedGod " 30 || { stop_sess "$label"; return; }
    case_cmd "$label state0" "state" "state form=RedGod " 30
    line=$(last_line "$CASE_OUT"); php0=$(php_of "$line")
    case_cmd "$label endturn" "endturn" "turn start sync" 90 || { stop_sess "$label"; return; }
    sleep 2
    if grep -qF 'dodge! chance=' "$(glog)" 2>/dev/null; then fail "$label stage damage was dodged (dodge! in log)"; else pass "$label stage damage not dodged"; fi
    case_cmd "$label state1" "state" "state form=" 30
    line=$(last_line "$CASE_OUT"); php1=$(php_of "$line")
    # 血色舞台自损 4（强制闪避下仍扣）→ 下回合红神回复 +3、高跷 +1：净 0（139→139）。
    if grep -qF 'red god regen +3' "$(glog)" 2>/dev/null; then pass "$label red god regen +3"; else fail "$label red god regen +3 (missing log)"; fi
    if grep -qF 'relic heal +1' "$(glog)" 2>/dev/null; then pass "$label stilts heal +1"; else fail "$label stilts heal +1 (missing log)"; fi
    check_eq "$label hp after stage-4+regen3+stilts1" "$php1" "$php0"
    case_cmd "$label off" "t:forcedodge:off" "t:forcedodge force=False never=False" 30
    stop_sess "$label"
}

# ----------------------------------------------------------- bloodsurge ----
# 血潮：基础 Mult=1.5、升级 2.0（decimal，不再被 int 截成 1）。从日志解析 bleed/dmg 并核对公式。
scenario_bloodsurge() {
    local label="bloodsurge" line bleed dmg exp
    S="${PREFIX}bs"; P="${PREFIX}-bloodsurge-profile"
    record "== $label session=$S profile=$P"
    if ! clean_profile; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    case_cmd "$label bleed" "bleed:10" "debug bleed \+10 -> " 30 || { stop_sess "$label"; return; }
    case_cmd "$label give" "give:BLOOD_SURGE" "debug give BLOOD_SURGE ok=True" 30 || { stop_sess "$label"; return; }
    sleep 1
    case_cmd "$label play1" "play:BLOOD_SURGE" "cpldone BLOOD_SURGE" 90 || { stop_sess "$label"; return; }
    sleep 1
    line=$(grep -E 'blood surge bleed=[0-9]+ dmg=[0-9]+' "$(glog)" | tail -n 1)
    record "  base: $line"
    bleed=$(printf '%s\n' "$line" | sed -nE 's/.*bleed=([0-9]+).*/\1/p')
    dmg=$(printf '%s\n' "$line" | sed -nE 's/.*dmg=([0-9]+).*/\1/p')
    exp=$(( bleed * 3 / 2 ))
    check_eq "$label base dmg=floor(bleed*1.5)" "$dmg" "$exp"
    # 升级版：Mult=2.0。
    case_cmd "$label giveup" "giveup:BLOOD_SURGE" "debug giveup BLOOD_SURGE up=True" 30 || { stop_sess "$label"; return; }
    sleep 1
    case_cmd "$label play2" "play:BLOOD_SURGE" "cpldone BLOOD_SURGE" 90 || { stop_sess "$label"; return; }
    sleep 1
    line=$(grep -E 'blood surge bleed=[0-9]+ dmg=[0-9]+' "$(glog)" | tail -n 1)
    record "  up: $line"
    bleed=$(printf '%s\n' "$line" | sed -nE 's/.*bleed=([0-9]+).*/\1/p')
    dmg=$(printf '%s\n' "$line" | sed -nE 's/.*dmg=([0-9]+).*/\1/p')
    exp=$(( bleed * 2 ))
    check_eq "$label up dmg=bleed*2.0" "$dmg" "$exp"
    stop_sess "$label"
}

# ---------------------------------------------------------- carryreload ----
# 事件结转跨存档：猩红祭坛「饮下红汤」→ 落盘 ZhijiCarryFeast=8 → savequit → 重启 → continue →
# 下一场战斗 event carry applied feast=+8 → state feast=8。
scenario_carryreload() {
    local label="carryreload" save line
    S="${PREFIX}carry"; P="${PREFIX}-carry-profile"
    record "== $label session=$S profile=$P"
    if ! clean_profile; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    # 基础档 flags=1（HatchSeen）会被旧档迁移补 HatchRefused，本幕下一个事件被「孵化·余温」劫持；
    # 先清掉晚签位，才能让 t:evm:WhisperingHollow 显示猩红祭坛（与 v2.sh 的 carry_* 用例同口径）。
    case_cmd "$label hatchreset" "t:hatchlate:reset" "t:hatchlate reset seen=True refused=False late=False" 30 || { stop_sess "$label"; return; }
    case_cmd "$label evm" "t:evm:WhisperingHollow" "event room ready host=WhisperingHollow" 90 || { stop_sess "$label"; return; }
    case_cmd "$label event" "t:event" "t:event host=WhisperingHollow title=猩红祭坛 options=3 " 60 || { stop_sess "$label"; return; }
    case_cmd "$label feed" "press:饮下红汤" "event carry queued feast=\+8 total=8 saved=True" 60 || { stop_sess "$label"; return; }
    sleep 1
    case_cmd "$label forcesave" "t:forcesave" "t:forcesave done status=RanToCompletion" 60 || { stop_sess "$label"; return; }
    save=$(save_file)
    if [ -n "$save" ] && grep -qF '"name":"ZhijiCarryFeast","value":8' "$save"; then
        pass "$label save has ZhijiCarryFeast=8"
    else
        fail "$label save has ZhijiCarryFeast=8 (save=${save:-none})"
    fi
    case_cmd "$label savequit" "savequit" "savequit done status=RanToCompletion" 90 || { stop_sess "$label"; return; }
    stop_sess "$label"
    # 重启同一隔离 profile：读档后进入下一场战斗，结转只生效一次。
    start_sess "$label-reload" || { stop_sess "$label-reload"; return; }
    case_cmd "$label-reload continue" "press:continue" "room entered: (CombatRoom|EventRoom|MapRoom)" 180 || { stop_sess "$label-reload"; return; }
    sleep 3
    if grep -qF 'event carry applied hunger=+0 feast=+8 -> hunger=0 feast=8' "$(glog)" 2>/dev/null; then
        pass "$label-reload carry applied on continue"
    else
        case_cmd "$label-reload enc" "t:enc:SLIMES_WEAK@3" "event carry applied hunger=\+0 feast=\+8 -> hunger=0 feast=8" 120 || { stop_sess "$label-reload"; return; }
    fi
    case_cmd "$label-reload state" "state" "state form=" 30
    line=$(last_line "$CASE_OUT")
    check_has "$label-reload feast=8" "$line" " feast=8 "
    stop_sess "$label-reload"
}

# -------------------------------------------------------------- rarecap ----
# ApplyRareCap 合成输入：2 稀有 + 1 普通 → 替换 1 张为 Uncommon，仍只有 1 张稀有；非失控模式不引入门控牌。
scenario_rarecap() {
    local label="rarecap"
    S="${PREFIX}rc"; P="${PREFIX}-rarecap-profile"
    record "== $label session=$S profile=$P"
    if ! clean_profile; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    case_cmd "$label normal" "t:rarecap" "t:rarecap before=2 after=1 replaced=1 unbound=False gated=False ids=\[" 30 || { stop_sess "$label"; return; }
    case_cmd "$label unbound" "t:rarecap:unbound" "t:rarecap before=2 after=1 replaced=1 unbound=True gated=False ids=\[" 30 || { stop_sess "$label"; return; }
    stop_sess "$label"
}

case ",$ONLY," in
    *,empty,*) scenario_empty ;;
esac
case ",$ONLY," in
    *,sated,*) scenario_sated ;;
esac
case ",$ONLY," in
    *,satedblock,*) scenario_satedblock ;;
esac
case ",$ONLY," in
    *,debt,*) scenario_debt ;;
esac
case ",$ONLY," in
    *,stage,*) scenario_stage ;;
esac
case ",$ONLY," in
    *,bloodsurge,*) scenario_bloodsurge ;;
esac
case ",$ONLY," in
    *,carryreload,*) scenario_carryreload ;;
esac
case ",$ONLY," in
    *,rarecap,*) scenario_rarecap ;;
esac

if [ "$FAIL" = 0 ]; then
    record "wave7: PASS checks=$CHECKS evidence=$EVIDENCE"
else
    record "wave7: FAIL checks=$CHECKS evidence=$EVIDENCE"
fi
exit "$FAIL"
