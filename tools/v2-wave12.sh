#!/usr/bin/env bash
# 吱咿 Zhiji —— 饥约（0–5 级契约，3.3.109）V2 **门禁缺口补齐**（独立脚本；R70 工具批次，3.3.114+）
#
# 补 docs/优化/QA-饥约-3.3.109-独立复核-20261227.md #4 与 docs/优化/饥约-实现设计.md §7.2 的 V2 缺口
# （不需要真实鼠标/新局；新局快照与晋升先后顺序由设计 §7.1 反编译证据 + RunSetUpPostfix 代码保证）：
#   bloodrite  契约 4 满流程：清空其它遗物（仅 FleshStilts；clean profile）→ t:contract:apply:4 →
#              setph:100 → pulse:400（hunger=100）→ war 发 CHILDHOOD_END → play:CHILDHOOD_END：
#              `contract blood rite cost=10 hp=100 -> 90 (lv=4)`；`evolved: feast=6`（2 级转化 0/4 + 20/8 +
#              高跷 8/2=4）；state `form=RedGod … php=90/… pulse=0 … feast=6`；`+3 搏动` 不触发（SetCurrentHpInternal）、
#              不致死、无 hunger<100 refused。
#   asc4lv5    `oldsave.py --ascension 4 --potion-slots 2`（模拟晋升 4 级先 3→2 后的药水栏；晋升在
#              RunSetUpPostfix 之前，见设计 §7.1）→ 契约 5 `t:contract:apply:5`：
#              `t:contract applied level=5 relic=ok gold=…->75 potionSlots=2->1`；再次 apply：
#              `potionSlots=1->1`（已是 1 不再减）；`t:contract` run=5。
#   goldasc    `--ascension 3 --flags 65`（HatchSeen|HatchLateDone，避免「孵化·余温」劫持 TeaMaster）+ 契约 1：
#              红神摇篮「拆掉摇篮」= `red cradle: tear, gold=67 (base=120 asc=3`（120×0.75→90，×0.75→67 逐次向下取整）；
#              饥饿剧场「坐着当观众」= `hunger theater: watch +33 gold -5% maxhp (base=60 asc=3`
#              （60×0.75→45，×0.75→33）。
#
# 用法（仓库根；每场景独立 profile/会话，串行；结束停容器）：
#   ZHIJI_TESTENV=/home/firefly/zhiji-testenv-gpu tools/v2-wave12.sh [--base r35reg-profile] [--prefix r70w12]
#       [--only bloodrite,asc4lv5,goldasc] [--evidence DIR] [--keep]
#   tools/v2-wave12.sh --prepare-only     # 离线：解析 src/Contract.cs 常量核对脚本内期望值（不启动容器）
# 退出码：0=全 PASS；1=有 FAIL/启动失败；2=参数/预检错误。
#
# 注意：
#   - 默认 base `r35reg-profile`（金 223、HP 139/139、12 张牌、仅 flags=1；软件/GPU 环境的 saves 内均存在）。
#   - `enter_combat` 等真实玩家回合（能量≥1）再出牌；软件 env 读档的 turn-start 预热时序见 QA §4。
#   - 这是 V2 工具，不改源码/数值；真实新局（0/1/3/5）与晋升 4 真新局仍由 V3（tools/v3-contract-newrun.py 等）覆盖。
set -uo pipefail

ROOT="${ZHIJI_ROOT:-/home/firefly/zhiji-project}"
TESTENV="${ZHIJI_TESTENV:-/home/firefly/zhiji-testenv}"
BASE="r35reg-profile"
PREFIX="r70w12"
ONLY="bloodrite,asc4lv5,goldasc"
EVIDENCE=""
KEEP=0
PREPARE_ONLY=0

while [ $# -gt 0 ]; do
    case "$1" in
        --base) BASE="${2:?}"; shift 2 ;;
        --prefix) PREFIX="${2:?}"; shift 2 ;;
        --only) ONLY="${2:?}"; shift 2 ;;
        --evidence) EVIDENCE="${2:?}"; shift 2 ;;
        --keep) KEEP=1; shift ;;
        --prepare-only) PREPARE_ONLY=1; shift ;;
        -h|--help) sed -n '2,33p' "$0"; exit 0 ;;
        *) echo "v2-wave12: unknown option $1" >&2; exit 2 ;;
    esac
done

# 期望值（脚本断言用；--prepare-only 会从 src/Contract.cs 常量重算并核对，防止常量改了脚本没改）
EXP_BLOOD_COST=10
EXP_BLOOD_HP_AFTER=90
EXP_FEAST=6
EXP_TEAR_GOLD=67
EXP_WATCH_GOLD=33
EXP_ASC4_POT=1

if [ "$PREPARE_ONLY" = 1 ]; then
    python3 - "$ROOT/src/Contract.cs" "$EXP_BLOOD_COST" "$EXP_BLOOD_HP_AFTER" "$EXP_FEAST" "$EXP_TEAR_GOLD" "$EXP_WATCH_GOLD" "$EXP_ASC4_POT" <<'PY'
import math, re, sys
src = open(sys.argv[1], encoding="utf-8").read()

def const(pat, cast=float):
    m = re.search(pat, src)
    if not m:
        raise SystemExit("PREPARE FAIL: pattern missing in Contract.cs: " + pat)
    return cast(m.group(1))

thin = const(r"ThinMealMult\s*=\s*([0-9.]+)m?")
pdiv = const(r"HungryGutPulseDiv\s*=\s*([0-9]+)", int)
sdiv = const(r"HungryGutStandDiv\s*=\s*([0-9]+)", int)
hpct = const(r"BloodRiteHpPct\s*=\s*([0-9.]+)m?")
noret_min = const(r"NoReturnMinPotion\s*=\s*([0-9]+)", int)

# 门槛同 Contract.cs：ThinMeal>=1、HungryGut>=2、BloodRite>=4、NoReturn>=5
def ev_gold(asc, contract, base):
    v = int(base * 0.75) if asc >= 3 else base          # 晋升 3 贫困：×0.75 向下取整
    if contract >= 1:
        v = int(v * thin)                               # 饥约 1 薄餐：在晋升结果上再 ×0.75 向下取整
    return v

feast4 = (1 // pdiv) + (20 // sdiv) + (8 // 2)          # pulse=1(+400 后余 1)、stand=20（封顶）、高跷 8→/2
cost = math.ceil(100 * hpct)
tear = ev_gold(3, 1, 120)
watch = ev_gold(3, 1, 60)
pot_from2 = 2 - 1 if 2 > noret_min else 2
pot_from1 = 1 - 1 if 1 > noret_min else 1
got = [cost, 100 - cost, feast4, tear, watch, pot_from2]
want = [int(x) for x in sys.argv[2:8]]
bad = [f"#{i+1} got={g} want={w}" for i, (g, w) in enumerate(zip(got, want)) if g != w]
if pot_from1 != pot_from2:
    bad.append(f"potFrom1={pot_from1} want={pot_from2} (already at min must not shrink)")
print("PREPARE Contract.cs: ThinMealMult=%s HungryGutPulseDiv=%d HungryGutStandDiv=%d BloodRiteHpPct=%s NoReturnMinPotion=%d"
      % (thin, pdiv, sdiv, hpct, noret_min))
print("PREPARE computed: blood_cost=%d blood_hp_after=%d feast4=%d tear=%d watch=%d pot5_from2=%d pot5_from1=%d"
      % (cost, 100 - cost, feast4, tear, watch, pot_from2, pot_from1))
if bad:
    print("PREPARE FAIL: " + "; ".join(bad))
    raise SystemExit(1)
print("PREPARE OK (offline; no container started)")
PY
    exit $?
fi

[ -d "$TESTENV/saves/$BASE" ] || { echo "v2-wave12: base profile missing: $TESTENV/saves/$BASE" >&2; exit 2; }

STAMP="$(date +%Y%m%d-%H%M%S)"
[ -n "$EVIDENCE" ] || EVIDENCE="$TESTENV/evidence/wave12-$PREFIX-$STAMP"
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
count_re() { grep -cE -- "$2" "$(glog)" 2>/dev/null || true; }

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

strip_debug() { # profile
    rm -f "$TESTENV/saves/$1/.local/share/SlayTheSpire2/zhiji_debug" \
          "$TESTENV/saves/$1/.local/share/SlayTheSpire2/zhiji_hpmult" \
          "$TESTENV/saves/$1/.local/share/SlayTheSpire2/zhiji_cmd"
}

new_profile() { # name [extra oldsave args...]
    local name="$1"; shift
    python3 "$ROOT/tools/oldsave.py" --testenv "$TESTENV" --base "$BASE" --name "$name" --force "$@" >> "$REPORT" 2>&1
    local rc=$?
    strip_debug "$name"
    return $rc
}

clean_profile() { # 仅保留初始遗物 FleshStilts（与 wave9/wave10 同口径；$P 已设）
    python3 "$ROOT/tools/oldsave.py" --testenv "$TESTENV" --base "$BASE" --name "$P" --force \
        --remove-relic CRIMSON_CRADLE --remove-relic SATED_STOMACH --remove-relic SHADOW_CLOAK \
        --remove-relic BLOOD_HOURGLASS --remove-relic BLACK_NAPKIN --remove-relic DINNER_BELL \
        --remove-relic MEAT_ON_THE_BONE "$@" >> "$REPORT" 2>&1
    local rc=$?
    strip_debug "$P"
    return $rc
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
case_cmd() { # name text regex timeout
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

# 等真正玩家回合可行动（energy>=1）：软件 env 读档时 AfterSetUpCombat 的 0.8s 兜底会先打一次
# `turn start sync`（能量仍 0）；真正 SetupPlayerTurn 后 ResetEnergy 才补上（QA §4）。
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

# --------------------------------------------------------------- bloodrite ----
# 契约 4 满流程（QA #4 的 contract4_bloodrite）：clean profile 仅 FleshStilts。
# 经过 enter_combat 的回合开始 +1 搏动后：pulse=1、stand=1；pulse:400 → pulse=1、stand=20（封顶）、hunger=100。
# 4 级「饥肠」：FeastsFromConvert(4, 1, 20) = 1/4 + 20/8 = 2；RelicGift(4, 8) = 4 → evolved feast=6。
# 4 级「血祭」：hp=100 → ceil(100×10%)=10 → 90（直接 SetCurrentHpInternal，不触发 +3 搏动；至少留 1）。
scenario_bloodrite() {
    local label="bloodrite" line st
    S="${PREFIX}br"; P="${PREFIX}-br-profile"
    record "== bloodrite（契约 4 满流程：setph:100 → pulse:400 → CHILDHOOD_END）session=$S profile=$P"
    if ! clean_profile; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    case_cmd "$label unlock4" "t:contract:unlock:4" "t:contract unlock unlocked=4 select=0" 30 || { stop_sess "$label"; return; }
    case_cmd "$label select4" "t:contract:4" "t:contract select=4 label=4 级 血祭" 30 || { stop_sess "$label"; return; }
    case_cmd "$label apply4" "t:contract:apply:4" "t:contract applied level=4 relic=ok gold=[0-9]+->75 potionSlots=3->3$" 30 || { stop_sess "$label"; return; }
    case_cmd "$label run4" "t:contract" "select=4 label=4 级 血祭 run=4 runLabel=4 级 血祭" 30
    case_cmd "$label setph" "setph:100" "debug setph -> 100" 30 || { stop_sess "$label"; return; }
    case_cmd "$label pulse" "pulse:400" "debug pulse \+400 : pulse [0-9]+->[0-9]+ hunger [0-9]+->100" 30 || { stop_sess "$label"; return; }
    line=$(grep -F 'debug pulse +400' "$(glog)" | tail -n 1)
    record "  $line"
    case_cmd "$label war" "war" "granted CHILDHOOD_END" 30 || { stop_sess "$label"; return; }
    sleep 2
    case_cmd "$label play" "play:CHILDHOOD_END" "cpldone CHILDHOOD_END" 120 || { stop_sess "$label"; return; }
    sleep 2
    line=$(grep -F "contract blood rite cost=${EXP_BLOOD_COST} hp=100 -> ${EXP_BLOOD_HP_AFTER} (lv=4)" "$(glog)" | tail -n 1)
    if [ -n "$line" ]; then pass "$label blood rite cost=${EXP_BLOOD_COST} hp=100->${EXP_BLOOD_HP_AFTER} (lv=4)"; else fail "$label blood rite cost=${EXP_BLOOD_COST} hp=100->${EXP_BLOOD_HP_AFTER} (missing; last: $(grep -F 'contract blood rite' "$(glog)" | tail -n 1))"; fi
    line=$(grep -E 'evolved: feast=[0-9]+ craving=[0-9]+' "$(glog)" | tail -n 1)
    record "  $line"
    check_has "$label evolved feast=${EXP_FEAST} (0/4 + 20/8 + 高跷 4)" "$line" "evolved: feast=${EXP_FEAST} "
    line=$(grep -F 'evolve relic stilts +4' "$(glog)" | tail -n 1)
    if [ -n "$line" ]; then pass "$label evolve relic stilts +4 (HungryGut 8/2)"; else fail "$label evolve relic stilts +4 missing"; fi
    case_cmd "$label state" "state" "state form=RedGod" 30
    st=$(last_line "$CASE_OUT")
    record "  $st"
    check_has "$label state php=${EXP_BLOOD_HP_AFTER}/" "$st" "php=${EXP_BLOOD_HP_AFTER}/"
    check_has "$label no +3 pulse from blood rite" "$st" " pulse=0 "
    check_has "$label state feast=${EXP_FEAST}" "$st" " feast=${EXP_FEAST} "
    if grep -qF 'childhood end: hunger=' "$(glog)" 2>/dev/null; then fail "$label childhood end refused (hunger<100)"; else pass "$label childhood end accepted"; fi
    if grep -qF ': death settle start' "$(glog)" 2>/dev/null; then fail "$label no death from blood rite"; else pass "$label no death from blood rite"; fi
    stop_sess "$label"
}

# ---------------------------------------------------------------- asc4lv5 ----
# 晋升 4 级（TightBelt：3→2）之后再叠饥约 5 级（2→1）。V2 用 --ascension 4 --potion-slots 2 模拟
# “晋升结算完成后的药水栏”（读档 SetMaxPotionCountInternal；真新局顺序见设计 §7.1 反编译）。
# 两次 apply：第一次 2→1，第二次 1→1（最低 1，不再减）。
scenario_asc4lv5() {
    local label="asc4lv5" line
    S="${PREFIX}a4"; P="${PREFIX}-a4-profile"
    record "== asc4lv5（--ascension 4 --potion-slots 2 + 契约 5；session=$S profile=$P）"
    if ! new_profile "$P" --ascension 4 --potion-slots 2; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    case_cmd "$label unlock5" "t:contract:unlock:5" "t:contract unlock unlocked=5 select=0" 30 || { stop_sess "$label"; return; }
    case_cmd "$label select5" "t:contract:5" "t:contract select=5 label=5 级 无归" 30 || { stop_sess "$label"; return; }
    case_cmd "$label apply5" "t:contract:apply:5" "t:contract applied level=5 relic=ok gold=[0-9]+->75 potionSlots=2->${EXP_ASC4_POT}$" 30 || { stop_sess "$label"; return; }
    line=$(grep -F 't:contract applied level=5' "$(glog)" | tail -n 1)
    record "  $line"
    case_cmd "$label run5" "t:contract" "t:contract level=5 unlocked=5 select=5 label=5 级 无归 run=5 runLabel=5 级 无归" 30
    # 已是 1 时不再减（5 级叠扣上限）
    case_cmd "$label apply5again" "t:contract:apply:5" "t:contract applied level=5 relic=ok gold=[0-9]+->75 potionSlots=1->1$" 30 || { stop_sess "$label"; return; }
    line=$(grep -E 't:contract applied level=5 .*potionSlots=1->1$' "$(glog)" | tail -n 1)
    record "  $line"
    case_cmd "$label run5b" "t:contract" "run=5 runLabel=5 级 无归" 30
    stop_sess "$label"
}

# ---------------------------------------------------------------- goldasc ----
# 晋升 3（贫困：自建事件金币 ×0.75）+ 饥约 1（薄餐：在晋升结果上再 ×0.75，逐次向下取整）。
# 红神摇篮「拆掉摇篮」base=120 → 90 → 67；饥饿剧场「坐着当观众」base=60 → 45 → 33。
# --flags 65 = HatchSeen(1)|HatchLateDone(64)：首幕不再被「孵化·余温」劫持 TeaMaster（Eligible 需 !late）。
scenario_goldasc() {
    local label="goldasc" line
    S="${PREFIX}ga"; P="${PREFIX}-ga-profile"
    record "== goldasc（--ascension 3 --flags 65 + 契约 1；真实事件金币）session=$S profile=$P"
    if ! new_profile "$P" --ascension 3 --flags 65; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    case_cmd "$label select1" "t:contract:1" "t:contract select=1 label=1 级 薄餐" 30 || { stop_sess "$label"; return; }
    case_cmd "$label apply1" "t:contract:apply:1" "t:contract applied level=1 relic=ok gold=[0-9]+->75 potionSlots=3->3$" 30 || { stop_sess "$label"; return; }
    case_cmd "$label run1" "t:contract" "select=1 label=1 级 薄餐 run=1 runLabel=1 级 薄餐" 30
    # 红神的摇篮（TabletOfTruth 宿主）
    case_cmd "$label open" "cradle" "cradle room ok=True" 90 || { stop_sess "$label"; return; }
    sleep 2
    case_cmd "$label event" "t:event" "t:event host=TabletOfTruth title=红神的摇篮 options=4 " 60
    case_cmd "$label tear" "press:拆掉摇篮" "red cradle: tear, gold=" 60 || { stop_sess "$label"; return; }
    line=$(grep -F 'red cradle: tear, gold=' "$(glog)" | tail -n 1)
    record "  $line"
    check_has "$label tear gold=${EXP_TEAR_GOLD} (base=120 asc=3, 饥约 1)" "$line" "red cradle: tear, gold=${EXP_TEAR_GOLD} (base=120 asc=3 "
    sleep 3
    # 饥饿剧场（TeaMaster 宿主；flags 65 已跳过晚签劫持）
    case_cmd "$label evm" "t:evm:TeaMaster" "t:evm teamaster ok=True" 90 || { stop_sess "$label"; return; }
    sleep 2
    case_cmd "$label theater" "t:event" "t:event host=TeaMaster title=饥饿剧场 options=3 " 60
    case_cmd "$label watch" "press:坐着当观众" "hunger theater: watch " 60 || { stop_sess "$label"; return; }
    line=$(grep -F 'hunger theater: watch ' "$(glog)" | tail -n 1)
    record "  $line"
    check_has "$label watch +${EXP_WATCH_GOLD} (base=60 asc=3, 饥约 1)" "$line" "hunger theater: watch +${EXP_WATCH_GOLD} gold -5% maxhp (base=60 asc=3 "
    stop_sess "$label"
}

want() { printf '%s' ",$ONLY," | grep -qF ",$1,"; }

record "wave12 prefix=$PREFIX base=$BASE only=$ONLY env=$TESTENV start=$STAMP"
if want bloodrite; then scenario_bloodrite; fi
if want asc4lv5; then scenario_asc4lv5; fi
if want goldasc; then scenario_goldasc; fi

record "wave12 RESULT: $( [ "$FAIL" = "0" ] && echo PASS || echo FAIL ) checks=$CHECKS fail=$FAIL evidence=$EVIDENCE"
exit "$FAIL"
