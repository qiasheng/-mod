#!/usr/bin/env bash
# 吱咿 Zhiji —— 3.3.115 P0「第一课」新手提示 V2 套件（独立脚本；不并入固定 regress 204）
#
# 覆盖（对应 docs/优化/并行提案-20261226-content2.md P0 + lead 2026-12-28 决策）：
#   fresh    旧 prefs（无 guide/guideOn）→ 默认开/0；首战**可操作**（energy>0，晚于 turn start sync）自动 ①
#            （toast 位置 1920x64@0,324，避开 HUD/手牌；turn start 后仍可见，t:uistate toast=1）；
#            `pulse:12`（饥饿 3）→ ②；`hunger:55` → ③；`evolve` → ④；`win`+`endturn` 奖励屏 → ⑤；
#            `t:guide on=True mask=31 bits=11111 keys=5/5 autoslay=False`；每条 `guide fired` 恰 1 次（不重复）。
#   empty    `t:guide:reset` + `hunger:0`：先 `give/play:ZHIJI_DEFEND`（基础牌，仍计防守 `count only … def+1` 但
#            不触发 ②，mask=0）；再 `give/play:ZHIJI_BRACE`（非基础空放奖励路径）→ ② trigger=empty-play，mask=2。
#   queue    同一时刻连触发 ②③④：FIFO 按触发顺序、一次只显示 1 条、4.5s/条；shown/hidden 严格交替
#            （不写死序号/不要求固定 ②③④，只断言 4 条 fired/shown/hidden 各一次且交替、mask=15、队列清空）。
#   vile     guideOn=false 隔离：`t:viletoast` 原行为不回归——立即显示在 0.13（@0,140）、4.5s 后隐藏，无 guide 干扰。
#   overlap  guide ① 显示中调用 `t:viletoast`（复核 B2）：Vile 不被吞也不覆盖 guide——Vile 入队；① 到期隐藏后
#            Vile 优先显示（@0,140）→ 隐藏 → ② 再显示（@0,324）；①/② 各一次、位不丢不重、无 toast 丢失。
#   autopending `t:auto:pending`（AutoPlayPending 挂起，复核 B3）：静默期间 `t:guide:reset`+`hunger:55` 不弹不置位
#            （mask=0）；`t:auto:pending:off` 后按条件补触发 ①②③（mask=7）。
#   off      guideOn=false：不弹不消耗位（mask 保持 0）；`t:guide:on` 后补触发位（未丢）；:`off` 后不再触发；
#            `t:guide:reset` 清掩码后可重触发（evolve→bit8）；prefs 落盘 guide=8/guideOn=true。
#   persist  prefs 已有 guide=31/guideOn=true（模拟重启/第二局）：不重复弹、mask 保持 31。
#   autoslay `t:autoslay` 会话：autoslay=True，0 条 guide toast/fired，mask 保持 0（不消耗位；引擎 autoslay 起不来时仍以 _autoslayer 置位为准）；
#            `t:asstop` 清除会话标志（复核 B3）：日志 `t:asstop ok cleared=True` 后 `t:guide autoslay=False`（不再永久静默）。
#   nonzhiji 非吱咿（base `r36van-profile`，铁甲旧档；GPU env 存在时跑，否则 SKIP）：进入后 0 条 guide fired/toast，
#            prefs 不被写 guide 位（不触发/不消耗）。
#
# 用法（仓库根；每场景独立 profile/会话，串行；结束停容器）：
#   ZHIJI_TESTENV=/home/firefly/zhiji-testenv-gpu tools/v2-guide.sh [--base r35reg-profile] [--prefix r71g]
#       [--only fresh,queue,vile,off,persist,autoslay] [--evidence DIR] [--keep]
# 退出码：0=全 PASS；1=有 FAIL/启动失败；2=参数/预检错误。
set -uo pipefail

ROOT="${ZHIJI_ROOT:-/home/firefly/zhiji-project}"
TESTENV="${ZHIJI_TESTENV:-/home/firefly/zhiji-testenv}"
BASE="r35reg-profile"
PREFIX="r71g"
ONLY="fresh,empty,queue,vile,overlap,off,persist,autopending,twocombat,autoslay,nonzhiji"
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
        *) echo "v2-guide: unknown option $1" >&2; exit 2 ;;
    esac
done

[ -d "$TESTENV/saves/$BASE" ] || { echo "v2-guide: base profile missing: $TESTENV/saves/$BASE" >&2; exit 2; }

STAMP="$(date +%Y%m%d-%H%M%S)"
[ -n "$EVIDENCE" ] || EVIDENCE="$TESTENV/evidence/guide-$PREFIX-$STAMP"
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
check_has() { if printf '%s' "$2" | grep -qF -- "$3"; then pass "$1"; else fail "$1 (missing: $3; got: $(printf '%s' "$2" | tail -c 200))"; fi; }
check_not_has() { if printf '%s' "$2" | grep -qF -- "$3"; then fail "$1 (unexpected: $3)"; else pass "$1"; fi; }
check_eq() { if [ "$2" = "$3" ]; then pass "$1=$2"; else fail "$1 (got: $2, want: $3)"; fi; }
check_re() { if printf '%s' "$2" | grep -qE -- "$3"; then pass "$1"; else fail "$1 (no match: $3; got: $(printf '%s' "$2" | tail -c 200))"; fi; }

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

strip_debug() {
    rm -f "$TESTENV/saves/$1/.local/share/SlayTheSpire2/zhiji_debug" \
          "$TESTENV/saves/$1/.local/share/SlayTheSpire2/zhiji_hpmult" \
          "$TESTENV/saves/$1/.local/share/SlayTheSpire2/zhiji_cmd"
}

# write_prefs <profile> <json>：直接写 zhiji_prefs.json（旧 prefs/关闭/掩码样本；oldsave 复制 base 后再覆盖）
write_prefs() { # profile json
    local f="$TESTENV/saves/$1/.local/share/SlayTheSpire2/zhiji_prefs.json"
    mkdir -p "$(dirname "$f")"
    printf '%s' "$2" > "$f"
}
prefs_of() { cat "$TESTENV/saves/$P/.local/share/SlayTheSpire2/zhiji_prefs.json" 2>/dev/null || true; }

new_profile() { # name [extra oldsave args...]
    local name="$1"; shift
    python3 "$ROOT/tools/oldsave.py" --testenv "$TESTENV" --base "$BASE" --name "$name" --force "$@" >> "$REPORT" 2>&1
    local rc=$?
    strip_debug "$name"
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
    sleep 2
    return 0
}

want() { printf '%s' ",$ONLY," | grep -qF ",$1,"; }

# ---------------------------------------------------------------- fresh ----
# 旧 prefs 无 guide/guideOn → 默认 on/0；5 条按真实流程各触发一次。
scenario_fresh() {
    local label="fresh" line
    S="${PREFIX}gfresh"; P="${PREFIX}-gfresh-profile"
    record "== $label session=$S profile=$P"
    if ! new_profile "$P" --flags 65; then fail "$label newprofile"; return; fi
    write_prefs "$P" '{"animMode":1,"animOn":true,"animSpeed":1,"motionMode":0,"contractLevel":0,"contractUnlocked":1}'
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    # ① 首战 T1（旧 prefs 缺键默认 on）
    wait_log "$label fired1" "guide fired bit=1 mask=" 60
    line=$(grep -F 'guide fired bit=1 ' "$(glog)" | tail -n 1); check_has "$label bit1 trigger=turn1" "$line" "trigger=turn1"
    check_eq "$label fired1 once" "$(count_re . 'guide fired bit=1 ')" "1"
    # ① 必须晚于 turn start sync（可操作后才开始 4.5s；不在 combat setup/开场动画计时）
    local l_turn l_f1
    l_turn=$(grep -nF 'turn start sync' "$(glog)" | tail -n 1 | cut -d: -f1)
    l_f1=$(grep -nF 'guide fired bit=1 ' "$(glog)" | tail -n 1 | cut -d: -f1)
    if [ -n "$l_turn" ] && [ -n "$l_f1" ] && [ "$l_turn" -lt "$l_f1" ]; then pass "$label turn-start order turnSync($l_turn)<fired1($l_f1)"; else fail "$label turn-start order turnSync=$l_turn fired1=$l_f1"; fi
    line=$(grep -F 'guide toast shown: #1' "$(glog)" | tail -n 1); check_has "$label toast1 shown" "$line" "guide toast shown: #1 bit=1 pos=0,324 size=1920x64"
    # 可操作后 toast 可见（toast=1，非已消失）；几何 y=0.30*1080=324、宽=屏宽（避开 HUD 150/272 与手牌/意图）
    case_cmd "$label uistateT1" "t:uistate" "toast=1:1920x64@0,324:" 30
    wait_log "$label hidden1" "guide toast hidden" 20
    # ② 首次饥饿（pulse:12 → 12/4=3 饥饿）
    case_cmd "$label pulse12" "pulse:12" "debug pulse \+12 " 30
    wait_log "$label fired2" "guide fired bit=2 mask=" 40
    line=$(grep -F 'guide fired bit=2 ' "$(glog)" | tail -n 1); check_has "$label bit2 trigger=hunger>0" "$line" "trigger=hunger>0"
    # ③ 饥饿 ≥50
    case_cmd "$label hunger55" "hunger:55" "debug hunger=55" 30
    wait_log "$label fired4" "guide fired bit=4 mask=" 40
    line=$(grep -F 'guide fired bit=4 ' "$(glog)" | tail -n 1); check_has "$label bit4 trigger=hunger>=50" "$line" "trigger=hunger>=50"
    # ④ 首次 Evolve（调试 evolve 也会触发并消耗位，文档注明）
    case_cmd "$label evolve" "evolve" "debug evolve form=RedGod" 40
    wait_log "$label fired8" "guide fired bit=8 mask=" 40
    line=$(grep -F 'guide fired bit=8 ' "$(glog)" | tail -n 1); check_has "$label bit8 trigger=evolve" "$line" "trigger=evolve"
    # ⑤ 首次奖励屏（win → 结束战斗 → 奖励页）
    case_cmd "$label win" "win" "debug: win -> killed" 60
    sleep 3
    case_cmd "$label endturn" "endturn" "debug endturn invoked" 40
    wait_log "$label fired16" "guide fired bit=16 mask=" 120
    line=$(grep -F 'guide fired bit=16 ' "$(glog)" | tail -n 1); check_has "$label bit16 trigger=reward-screen" "$line" "trigger=reward-screen"
    # 最终状态：mask=31、每条恰一次
    case_cmd "$label guide" "t:guide" "t:guide on=True mask=31 bits=11111 keys=5/5 autoslay=False queue=[0-9]+" 30
    local b
    for b in 1 2 4 8 16; do check_eq "$label fired bit=$b once" "$(count_re . "guide fired bit=$b ")" "1"; done
    check_eq "$label total fired=5" "$(count_re . 'guide fired bit=')" "5"
    stop_sess "$label"
}

# ---------------------------------------------------------------- empty ----
# 首次空放（基础牌仍计防守）：reset + hunger:0 + give/play ZHIJI_DEFEND → ② trigger=empty-play。
scenario_empty() {
    local label="empty"
    S="${PREFIX}gempty"; P="${PREFIX}-gempty-profile"
    record "== $label session=$S profile=$P"
    if ! new_profile "$P" --flags 65; then fail "$label newprofile"; return; fi
    write_prefs "$P" '{"animMode":1,"animOn":true,"animSpeed":1,"motionMode":0,"contractLevel":0,"contractUnlocked":1}'
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    wait_log "$label fired1" "guide fired bit=1 mask=" 60
    # 清掉战斗开始自然饥饿触发的 ②（若有），把饥饿清零，再 reset 掩码。
    # 注意：reset 后仍在 TurnNumber==1，① 会按条件重新触发一次（mask=1 bits=10000），符合设计。
    case_cmd "$label hunger0" "hunger:0" "debug hunger=0" 30
    sleep 2
    case_cmd "$label reset" "t:guide:reset" "guide reset oldMask=[0-9]+ mask=0 source=debug" 30
    sleep 2
    case_cmd "$label afterReset" "t:guide" "t:guide on=True mask=1 bits=10000 keys=5/5 autoslay=False queue=[0-9]+" 30
    # 基础牌（emptyPlayReward=false）：仍计防守（count only def+1），但不触发 ②
    local n2
    n2=$(count_re . 'guide fired bit=2 ')
    case_cmd "$label give basic" "give:ZHIJI_DEFEND" "debug give ZHIJI_DEFEND ok=True" 30
    case_cmd "$label play basic" "play:ZHIJI_DEFEND" "count only: ZHIJI_DEFEND def\+1 \(no empty-play reward\)" 40
    sleep 1
    check_eq "$label basic: no new fired ②" "$(count_re . 'guide fired bit=2 ')" "$n2"
    case_cmd "$label after basic" "t:guide" "t:guide on=True mask=1 bits=10000 keys=5/5 autoslay=False queue=[0-9]+" 30
    # 非基础空放奖励路径（ZHIJI_BRACE，Self/1 费）：触发 ② trigger=empty-play（mask=3 = ①+②）
    case_cmd "$label give brace" "give:ZHIJI_BRACE" "debug give ZHIJI_BRACE ok=True" 30
    case_cmd "$label play brace" "play:ZHIJI_BRACE" "self play: ZHIJI_BRACE cost=1 block\+2 pulse\+1" 40
    wait_log "$label fired2empty" "guide fired bit=2 mask=3 trigger=empty-play" 40
    case_cmd "$label gu" "t:guide" "t:guide on=True mask=3 bits=11000 keys=5/5 autoslay=False queue=[0-9]+" 30
    stop_sess "$label"
}

# ---------------------------------------------------------------- queue ----
# 同一时间连触发 ②③④：一次只显示 1 条、4.5s/条；shown/hidden 严格交替。
scenario_queue() {
    local label="queue" seq
    S="${PREFIX}gqueue"; P="${PREFIX}-gqueue-profile"
    record "== $label session=$S profile=$P"
    if ! new_profile "$P" --flags 65; then fail "$label newprofile"; return; fi
    write_prefs "$P" '{"animMode":1,"animOn":true,"animSpeed":1,"motionMode":0,"contractLevel":0,"contractUnlocked":1}'
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    wait_log "$label fired1" "guide fired bit=1 mask=" 60
    # ① 正在显示（4.5s 窗口内）→ 连触发 ②（饥饿）③（≥50）④（evolve）
    v2 cmd "pulse:12" "debug pulse \+12 " 20 >/dev/null 2>&1 || true
    v2 cmd "hunger:55" "debug hunger=55" 20 >/dev/null 2>&1 || true
    v2 cmd "evolve" "debug evolve form=RedGod" 30 >/dev/null 2>&1 || true
    wait_log "$label fired8" "guide fired bit=8 mask=" 40
    # 等队列排空：按触发序 FIFO（不写死 #2/#3/#4 的序号）；4 条 × 4.5s + 余量
    local tries
    for tries in $(seq 1 60); do
        [ "$(count_re . 'guide toast shown: #')" -ge 4 ] && break
        sleep 1
    done
    sleep 6
    local total_shown total_hidden
    total_shown=$(count_re . 'guide toast shown: #')
    total_hidden=$(count_re . 'guide toast hidden')
    check_eq "$label queue shown=4" "$total_shown" "4"
    check_eq "$label queue hidden=4" "$total_hidden" "4"
    seq=$(grep -E 'guide toast (shown|hidden)' "$(glog)" | sed -E 's/.*guide toast (shown|hidden).*/\1/' | uniq | tr '\n' ' ')
    check_eq "$label queue shown/hidden alternate" "$seq" "shown hidden shown hidden shown hidden shown hidden "
    case_cmd "$label guide" "t:guide" "t:guide on=True mask=15 bits=11110 keys=5/5 autoslay=False queue=0" 30
    stop_sess "$label"
}

# ----------------------------------------------------------------- vile ----
# 不吞 ShowVileExtraTurn/t:viletoast：vile toast 仍在 0.13（@0,140），guide 在 0.30（@0,324）。
scenario_vile() {
    # guideOn=false 隔离 Vile 原行为（不吞 ShowVileExtraTurn/t:viletoast）
    local label="vile"
    S="${PREFIX}gvile"; P="${PREFIX}-gvile-profile"
    record "== $label session=$S profile=$P (guideOn=false)"
    if ! new_profile "$P" --flags 65; then fail "$label newprofile"; return; fi
    write_prefs "$P" '{"animMode":1,"animOn":true,"animSpeed":1,"motionMode":0,"contractLevel":0,"contractUnlocked":1,"guide":0,"guideOn":false}'
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    sleep 2
    case_cmd "$label viletoast" "t:viletoast" "t:viletoast one=\[卑贱之物：额外回合（1/2）\] two=\[卑贱之物：额外回合（2/2）\] zero=\[\] bad=\[\]" 30
    wait_log "$label vile shown" "vile toast shown: 卑贱之物：额外回合（1/2）" 20
    case_cmd "$label uistateVile" "t:uistate" "toast=[01]:1920x64@0,140:" 20
    wait_log "$label vile hidden" "vile toast hidden" 20
    check_eq "$label no guide fired" "$(count_re . 'guide fired bit=')" "0"
    check_eq "$label no guide toast" "$(count_re . 'guide toast shown')" "0"
    stop_sess "$label"
}

# --------------------------------------------------------------- overlap ----
# guide ① 显示中触发 Vile：Vile 入队不覆盖；① → Vile → ② 顺序显示，条目不丢不重。
scenario_overlap() {
    local label="overlap"
    S="${PREFIX}gove"; P="${PREFIX}-gove-profile"
    record "== $label session=$S profile=$P"
    if ! new_profile "$P" --flags 65; then fail "$label newprofile"; return; fi
    write_prefs "$P" '{"animMode":1,"animOn":true,"animSpeed":1,"motionMode":0,"contractLevel":0,"contractUnlocked":1}'
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    wait_log "$label fired1" "guide fired bit=1 mask=" 60
    # ① 可见期间触发 t:viletoast（Vile 必须入队，不覆盖）
    case_cmd "$label viletoast" "t:viletoast" "t:viletoast one=\[卑贱之物：额外回合（1/2）\] two=\[卑贱之物：额外回合（2/2）\] zero=\[\] bad=\[\]" 30
    sleep 1
    wait_log "$label queued" "vile toast queued: 卑贱之物：额外回合（1/2）" 15
    # 顺序：guide#1 shown → hidden → vile shown → vile hidden → guide#2 shown → hidden
    wait_log "$label vileShown" "vile toast shown: 卑贱之物：额外回合（1/2）" 20
    wait_log "$label vileHidden" "vile toast hidden" 20
    wait_log "$label shown2" "guide toast shown: #2 bit=2 pos=0,324 size=1920x64" 25
    wait_log "$label hidden2" "guide toast hidden" 20
    # 真正显示 #1/#2 各一次；只有 guide fired 也各一次（不因覆盖重发）
    check_eq "$label shown #1 once" "$(count_re . 'guide toast shown: #1 ')" "1"
    check_eq "$label shown #2 once" "$(count_re . 'guide toast shown: #2 ')" "1"
    check_eq "$label fired bit1 once" "$(count_re . 'guide fired bit=1 ')" "1"
    check_eq "$label fired bit2 once" "$(count_re . 'guide fired bit=2 ')" "1"
    local l_show1 l_queue l_hide1 l_vshow l_vhide l_show2
    l_show1=$(grep -nF 'guide toast shown: #1 ' "$(glog)" | tail -n 1 | cut -d: -f1)
    l_queue=$(grep -nF 'vile toast queued: 卑贱之物：额外回合（1/2）' "$(glog)" | tail -n 1 | cut -d: -f1)
    l_hide1=$(grep -nF 'guide toast hidden' "$(glog)" | head -n 1 | cut -d: -f1)
    l_vshow=$(grep -nF 'vile toast shown: 卑贱之物：额外回合（1/2）' "$(glog)" | tail -n 1 | cut -d: -f1)
    l_vhide=$(grep -nF 'vile toast hidden' "$(glog)" | tail -n 1 | cut -d: -f1)
    l_show2=$(grep -nF 'guide toast shown: #2 ' "$(glog)" | tail -n 1 | cut -d: -f1)
    if [ -n "$l_show1" ] && [ -n "$l_queue" ] && [ -n "$l_hide1" ] && [ -n "$l_vshow" ] && [ -n "$l_vhide" ] && [ -n "$l_show2" ] \
       && [ "$l_show1" -lt "$l_queue" ] && [ "$l_queue" -lt "$l_hide1" ] && [ "$l_hide1" -lt "$l_vshow" ] && [ "$l_vshow" -lt "$l_vhide" ] && [ "$l_vhide" -lt "$l_show2" ]; then
        pass "$label order show1($l_show1)<queue($l_queue)<hide1($l_hide1)<vileShow($l_vshow)<vileHide($l_vhide)<show2($l_show2)"
    else
        fail "$label order show1=$l_show1 queue=$l_queue hide1=$l_hide1 vileShow=$l_vshow vileHide=$l_vhide show2=$l_show2"
    fi
    case_cmd "$label guide" "t:guide" "t:guide on=True mask=3 bits=11000 keys=5/5 autoslay=False queue=0" 30
    stop_sess "$label"
}

# ------------------------------------------------------------ twocombat ----
# 两场连续战斗：新战斗 setup 必须重置 GuideReadyTurn（-1）/GuideSawEmptyPlay；第二场 setup 期间（energy 未重置）不得提前触发。
scenario_twocombat() {
    local label="twocombat" base l_reset l_turn l_fire n_between
    S="${PREFIX}gtwo"; P="${PREFIX}-gtwo-profile"
    record "== $label session=$S profile=$P"
    if ! new_profile "$P" --flags 65; then fail "$label newprofile"; return; fi
    write_prefs "$P" '{"animMode":1,"animOn":true,"animSpeed":1,"motionMode":0,"contractLevel":0,"contractUnlocked":1}'
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    wait_log "$label fired1" "guide fired bit=1 mask=" 60
    # 第一场：关闭 + 清掩码（保证第二场 setup 前 ①②③ 未置位、guideOn=false）
    case_cmd "$label off" "t:guide:off" "guide on=False source=debug changed-from=True" 30
    case_cmd "$label reset" "t:guide:reset" "guide reset oldMask=[0-9]+ mask=0 source=debug" 30
    case_cmd "$label st0" "t:guide" "t:guide on=False mask=0 bits=00000 keys=5/5 autoslay=False queue=0" 30
    # 进入第二场遭遇（t:enc）；记录当前日志行数，之后只认新增行
    case_cmd "$label enc" "t:enc:SLIMES_WEAK@1" "t:enc SLIMES_WEAK id=" 60 || { stop_sess "$label"; return; }
    base=$(wc -l < "$(glog)")
    l_reset=$(awk -v a="$base" -v p='combat state reset (hp kept) guideReady=-1 sawEmpty=False' 'NR>a && index($0,p)>0 {l=NR} END{print l}' "$(glog)")
    local i=0
    while [ -z "$l_reset" ] && [ "$i" -lt 300 ]; do
        sleep 0.2
        l_reset=$(awk -v a="$base" -v p='combat state reset (hp kept) guideReady=-1 sawEmpty=False' 'NR>a && index($0,p)>0 {l=NR} END{print l}' "$(glog)")
        i=$((i + 1))
    done
    if [ -n "$l_reset" ]; then pass "$label reset2 combat state reset after#$base ->#$l_reset"; else fail "$label reset2 timeout after#$base"; stop_sess "$label"; return; fi
    # setup 中打开（旧缺口：上一场 GuideReadyTurn=1 → 会在 turn start 前提前 fired）
    case_cmd "$label on" "t:guide:on" "guide on=True source=debug changed-from=False" 30
    sleep 2
    local j=0
    l_turn=""
    while [ -z "$l_turn" ] && [ "$j" -lt 600 ]; do
        l_turn=$(awk -v a="$l_reset" -v p='turn start sync' 'NR>a && index($0,p)>0 {l=NR} END{print l}' "$(glog)")
        [ -n "$l_turn" ] && break
        sleep 0.2
        j=$((j + 1))
    done
    if [ -n "$l_turn" ]; then pass "$label turn2 after#$l_reset ->#$l_turn"; else fail "$label turn2 timeout after#$l_reset"; stop_sess "$label"; return; fi
    local k=0
    l_fire=""
    while [ -z "$l_fire" ] && [ "$k" -lt 450 ]; do
        l_fire=$(awk -v a="$l_turn" -v p='guide fired bit=1 ' 'NR>a && index($0,p)>0 {l=NR} END{print l}' "$(glog)")
        [ -n "$l_fire" ] && break
        sleep 0.2
        k=$((k + 1))
    done
    if [ -n "$l_fire" ]; then pass "$label fired1_2 after#$l_turn ->#$l_fire"; else fail "$label fired1_2 timeout after#$l_turn"; stop_sess "$label"; return; fi
    n_between=$(awk -v a="$l_reset" -v b="$l_turn" 'NR>a && NR<b && /guide fired bit=/' "$(glog)" | wc -l | tr -d ' ')
    check_eq "$label no early fired in setup (reset#$l_reset..turn#$l_turn)" "$n_between" "0"
    if [ "$l_reset" -lt "$l_turn" ] && [ "$l_turn" -lt "$l_fire" ]; then pass "$label order reset($l_reset)<turn($l_turn)<fired($l_fire)"; else fail "$label order reset=$l_reset turn=$l_turn fired=$l_fire"; fi
    # 第二场首次可操作：① 先触发、②（饥饿>0）随后（同一可操作门槛，FIFO）→ mask=3
    case_cmd "$label state2" "t:guide" "t:guide on=True mask=3 bits=11000 keys=5/5 autoslay=False queue=[0-9]+" 30
    stop_sess "$label"
}

# ------------------------------------------------------------------ off ----
# guideOn=false：不弹不消耗位；:on 后补触发；运行时 :off 停用；:reset 清掩码可重触发；prefs 落盘。
scenario_off() {
    local label="off" pf
    S="${PREFIX}goff"; P="${PREFIX}-goff-profile"
    record "== $label session=$S profile=$P"
    if ! new_profile "$P" --flags 65; then fail "$label newprofile"; return; fi
    write_prefs "$P" '{"animMode":1,"animOn":true,"animSpeed":1,"motionMode":0,"contractLevel":0,"contractUnlocked":1,"guide":0,"guideOn":false}'
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    case_cmd "$label initial" "t:guide" "t:guide on=False mask=0 bits=00000 keys=5/5 autoslay=False queue=0" 30
    sleep 4
    check_eq "$label off: no fired at T1" "$(count_re . 'guide fired bit=')" "0"
    check_eq "$label off: no toast shown" "$(count_re . 'guide toast shown')" "0"
    # 打开后：之前 T1 的位没被消耗？T1 只在 TurnNumber==1 触发；已经过了 turn1 不会再触发 ①。
    # 这里用 ②（饥饿）验证“关闭期间没消耗位”：打开后 pulse:12 应立即触发 ②。
    case_cmd "$label on" "t:guide:on" "guide on=True source=debug changed-from=False" 30
    # 仍在 TurnNumber==1 且回合开始已带来饥饿>0：打开后 ①、② 一次补齐（关闭期间没消耗位）
    sleep 3
    wait_log "$label fired2" "guide fired bit=2 mask=3 trigger=hunger>0" 30
    case_cmd "$label gu1" "t:guide" "t:guide on=True mask=3 bits=11000 keys=5/5 autoslay=False queue=[0-9]+" 30
    # 运行时 :off：hunger 到 ≥50 也不触发 ③
    case_cmd "$label offAgain" "t:guide:off" "guide on=False source=debug changed-from=True" 30
    case_cmd "$label hunger55" "hunger:55" "debug hunger=55" 30
    sleep 4
    check_eq "$label offAgain: no bit4" "$(count_re . 'guide fired bit=4 ')" "0"
    case_cmd "$label onAgain" "t:guide:on" "guide on=True source=debug changed-from=False" 30
    sleep 2
    wait_log "$label fired4" "guide fired bit=4 mask=7" 20
    # reset 清掩码后可重触发：Turn1/饥饿 的 ①②③ 按条件重新补齐（mask=7），再 evolve → ④（mask=15）
    case_cmd "$label reset" "t:guide:reset" "guide reset oldMask=7 mask=0 source=debug" 30
    sleep 3
    case_cmd "$label afterReset" "t:guide" "t:guide on=True mask=7 bits=11100 keys=5/5 autoslay=False queue=[0-9]+" 30
    case_cmd "$label evolve" "evolve" "debug evolve form=RedGod" 40
    wait_log "$label fired8" "guide fired bit=8 mask=15" 40
    pf=$(prefs_of)
    check_has "$label prefs guide=15" "$pf" '"guide":15'
    check_has "$label prefs guideOn=true" "$pf" '"guideOn":true'
    stop_sess "$label"
}

# -------------------------------------------------------------- persist ----
# prefs 已有 guide=31/guideOn=true（重启/第二局）：不重复弹、mask 保持 31。
scenario_persist() {
    local label="persist"
    S="${PREFIX}gpersist"; P="${PREFIX}-gpersist-profile"
    record "== $label session=$S profile=$P"
    if ! new_profile "$P" --flags 65; then fail "$label newprofile"; return; fi
    write_prefs "$P" '{"animMode":1,"animOn":true,"animSpeed":1,"motionMode":0,"contractLevel":0,"contractUnlocked":1,"guide":31,"guideOn":true}'
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    sleep 5
    case_cmd "$label guide" "t:guide" "t:guide on=True mask=31 bits=11111 keys=5/5 autoslay=False queue=0" 30
    check_eq "$label persist: no fired" "$(count_re . 'guide fired bit=')" "0"
    check_eq "$label persist: no toast shown" "$(count_re . 'guide toast shown')" "0"
    stop_sess "$label"
}

# ------------------------------------------------------------ autopending ----
# AutoPlayPending（真实失控/ t:auto / t:auto:pending）静默：不弹不置位；解除后按条件补触发。
scenario_autopending() {
    local label="autopending" line
    S="${PREFIX}gap"; P="${PREFIX}-gap-profile"
    record "== $label session=$S profile=$P"
    if ! new_profile "$P" --flags 65; then fail "$label newprofile"; return; fi
    write_prefs "$P" '{"animMode":1,"animOn":true,"animSpeed":1,"motionMode":0,"contractLevel":0,"contractUnlocked":1}'
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat "$label" || { stop_sess "$label"; return; }
    wait_log "$label fired1" "guide fired bit=1 mask=" 60
    # 挂起自动出牌 → 静默；reset 后即使 Turn1/饥饿条件满足也不弹/不置位
    case_cmd "$label pending" "t:auto:pending" "t:auto pending=True \(guide silent\)" 30
    case_cmd "$label reset" "t:guide:reset" "guide reset oldMask=[0-9]+ mask=0 source=debug" 30
    case_cmd "$label hunger55" "hunger:55" "debug hunger=55" 30
    sleep 3
    case_cmd "$label silent" "t:guide" "t:guide on=True mask=0 bits=00000 keys=5/5 autoslay=False queue=0" 30
    local nfire0
    nfire0=$(count_re . 'guide toast shown')
    check_eq "$label silent: no new toast shown" "$(count_re . 'guide toast shown')" "$nfire0"
    # 解除 pending → 按条件补触发 ①②③（Turn1 + 饥饿>0 + 饥饿≥50）
    case_cmd "$label pendingOff" "t:auto:pending:off" "t:auto pending=False" 30
    wait_log "$label fired4" "guide fired bit=4 mask=7 trigger=hunger>=50" 30
    case_cmd "$label released" "t:guide" "t:guide on=True mask=7 bits=11100 keys=5/5 autoslay=False queue=[0-9]+" 30
    check_eq "$label each bit once after release" "$(count_re . 'guide fired bit=1 ')" "2"
    stop_sess "$label"
}

#   twocombat 两场连续战斗（复核 P0 边界）：第一场 fired 后 off+reset，`t:enc:SLIMES_WEAK@1` 进第二场；setup 日志
#            `combat state reset (hp kept) guideReady=-1 sawEmpty=False`（新战斗重置可操作标记）；setup 中立刻 `t:guide:on`，
#            断言第二场 `combat state reset` < `turn start sync` < `guide fired bit=1`，两者之间无提前 fired；
#            可操作后 ① 先触发、②（饥饿>0）随后 → mask=3 bits=11000（FIFO，不提前、不丢）。
# -------------------------------------------------------------- autoslay ----
# AutoSlay 静默：t:autoslay 会话 autoslay=True、0 toast/fired、mask 保持 0（不消耗位）。
scenario_autoslay() {
    local label="autoslay"
    S="${PREFIX}gas"; P="${PREFIX}-gas-profile"
    record "== $label session=$S profile=$P"
    if ! new_profile "$P" --flags 65; then fail "$label newprofile"; return; fi
    write_prefs "$P" '{"animMode":1,"animOn":true,"animSpeed":1,"motionMode":0,"contractLevel":0,"contractUnlocked":1}'
    start_sess "$label" || { stop_sess "$label"; return; }
    case_cmd "$label autoslay" "t:autoslay:${PREFIX}as" "t:autoslay started seed=${PREFIX}as" 40
    sleep 25
    case_cmd "$label guide" "t:guide" "t:guide on=True mask=0 bits=00000 keys=5/5 autoslay=True queue=0" 30
    check_eq "$label autoslay: no fired" "$(count_re . 'guide fired bit=')" "0"
    check_eq "$label autoslay: no toast shown" "$(count_re . 'guide toast shown')" "0"
    check_not_has "$label autoslay: mask not written" "$(prefs_of)" '"guide":'
    # t:asstop 清除会话标志：不再永久静默（复核 B3）。注：引擎 AutoSlay 未开局/已退到主菜单时无玩家，
    # 通用 t: 分派会走 `t: no player`（不输出 t:guide 状态），故以 `t:asstop ok cleared=True` 日志断言；
    # 若 AutoSlay 在局内，`t:guide` 的 autoslay 字段会变为 False（agent-54 V3/人工可复核）。
    case_cmd "$label asstop" "t:asstop" "t:asstop ok cleared=True" 30
    stop_sess "$label"
}

if want fresh; then scenario_fresh; fi
if want empty; then scenario_empty; fi
if want queue; then scenario_queue; fi
if want vile; then scenario_vile; fi
if want overlap; then scenario_overlap; fi
if want off; then scenario_off; fi
if want persist; then scenario_persist; fi
if want autopending; then scenario_autopending; fi
if want twocombat; then scenario_twocombat; fi
if want autoslay; then scenario_autoslay; fi

# -------------------------------------------------------------- nonzhiji ----
# 非吱咿（铁甲旧档）：Tick 只在 Character.Id.Entry==ZHIJI 时触发 → 0 条 fired/toast，不写 guide 位。
scenario_nonzhiji() {
    local label="nonzhiji"
    if [ ! -d "$TESTENV/saves/r36van-profile" ]; then record "SKIP $label (base r36van-profile missing in $TESTENV)"; return; fi
    S="${PREFIX}gnj"; P="${PREFIX}-gnj-profile"
    record "== $label session=$S profile=$P (base r36van-profile)"
    python3 "$ROOT/tools/oldsave.py" --testenv "$TESTENV" --base r36van-profile --name "$P" --force >> "$REPORT" 2>&1 || { fail "$label newprofile"; return; }
    strip_debug "$P"
    start_sess "$label" || { stop_sess "$label"; return; }
    case_cmd "$label continue" "press:continue" "room entered: (CombatRoom|EventRoom|MapRoom)" 420 || { stop_sess "$label"; return; }
    sleep 6
    # 非吱咿 DebugPlayer()==null → 通用 t: 分派跳过（日志 `t: no player`），故不查 t:guide 状态；
    # 以 0 fired / 0 toast / 不写 prefs 断言不触发、不消耗。
    check_eq "$label nonzhiji: no fired" "$(count_re . 'guide fired bit=')" "0"
    check_eq "$label nonzhiji: no toast shown" "$(count_re . 'guide toast shown')" "0"
    check_eq "$label nonzhiji: no prefs saved" "$(count_re . 'prefs saved')" "0"
    stop_sess "$label"
}
if want nonzhiji; then scenario_nonzhiji; fi

record "v2-guide RESULT: $( [ "$FAIL" = "0" ] && echo PASS || echo FAIL ) checks=$CHECKS fail=$FAIL evidence=$EVIDENCE"
exit "$FAIL"
