#!/usr/bin/env bash
# 吱咿 Zhiji —— 3.3.115 P1「夜宵摊」V2 套件（独立脚本；不并入固定 regress 204）
#
# 覆盖（docs/优化/并行提案-20261226-content2.md P1 + lead 2026-12-28 决策 + agent-47 复核）：
#   gate      t:nightstall 纯函数门控/11 条 Loc/3 选项；t:act:1 后 force=True / nightEligible=True；
#             t:evm:RoundTeaParty 被强制成夜宵摊（标题/3 选项）；**选前 proceed 退出**：不置位/不给金/不变血/不变牌。
#   soup      只喝汤（满血）：heal 17 但 capped 139/139（gained=0）；+20 金（asc0/contract0）；旗标 1<<9（raw 65→577）；
#             结果页动态写实际数值（`回复生命 0（139→139）；获得金币 +20（当前 243）。`）。
#   souplow   只喝汤（低血 setph:60）+ 治疗失败注入：先 +20 金、治疗抛错 → 金币回滚/恢复选项/不置位；
#             重试成功只结算一次：heal 17、60→77/139、+20 金、动态页 `回复生命 17（60→77）…`。
#   spicy     加辣（事务式复核 B1/B5）：先发牌成功再扣血（139→127，ceil(139*8%)）；2 张不同牌（4 选 2）入牌组（12→14）。
#             注入 `:fail:cards`（第一张前失败）与 `:fail:cards2`（已加 1 张后失败）→ 回滚已加牌（removed=0/0、1/2）、
#             恢复选项、不扣血/不置位/不变牌；重试成功。`t:failmaxhp`（发牌成功→扣血失败）→ 回滚 2 张（removed=2/2）、
#             恢复选项、max/hp 不变、无奖励日志；重试成功（127→116，ceil(127*8%)）只结算一次。
#             多次 reset 采样直至 4 张全部出现且每对不相同（最多 9 轮；每次按当前 max 的 8% ceil 递减）。
#   maxhpafter `t:failmaxhpafter`（SetMaxHpInternal 已生效后抛，复核 B5 残余）：ApplyMaxHpLoss 先回滚 max/current 到 139/139
#             再抛 → 调用方回滚 2 张牌、恢复选项、不置位、无奖励日志；重试成功（139→127，deck 14，标志 577）。
#   lowhp     setph:1 → 加辣后 hp=1/127（不致死）；赊账后 max 127→114（ceil(127%*10%)）、hp 仍 1。
#   credit    赊账：只从未拥有的 4 件遗物中随机；4 次后全部拥有（4 件不重复；每次 maxhp 按当前 max 10% ceil：
#             139→125→112→100→90；第 5 次全拥有 → 90→81 且改为 75 金）；动态结果页写实际数值。
#             注入失败 `t:failobtain:ALL` → 恢复选项/不扣血/不置位，重试成功（独立会话）；
#             `t:failmaxhp`（已发遗物后扣血失败）→ 回滚遗物/恢复选项/不置位/不扣血，重试只结算一次。
#   gold      asc3/contract1 金缩放：asc3 → 75→56、20→15；contract1 → 56/15；asc3+contract1 → 42/11（逐次向下取整）；
#             只喝汤治疗 ceil(125*12%)=15（先赊账降最大生命后）。
#   hosts     t:evm 15 宿主：13 个 mod 专属宿主 force=False（含 WoodCarvings→阴暗饭馆 Diner 让位），
#             2 个 vanilla（RoundTeaParty/ShrineOfTheWarlord）force=True 且标题=夜宵摊。
#   oldsave   旧档兼容：flags=65 无 1<<9 → 本幕可触发一次；置位后 raw=577 旧位不动；真实 Save & Quit→Continue
#             （先 proceed 离开事件房到地图 → 地图语境 t:forcesave 写盘 → savequit→Continue；不在事件房内 forcesave）
#             重启后不重复、且再进 RoundTeaParty 不被强制；
#             --no-flags 老档可触发并写 512；act2 不触发、回到 act1 可触发；hasUnboundHeart / RedGodHeart / RedHeartDone
#             均排除；红神之心（act1）/红神余宴（act2）旧优先级保留（force=True 且标题为旧事件）。
#
# 用法（仓库根；每场景独立 profile/会话，串行；结束停容器）：
#   ZHIJI_TESTENV=/home/firefly/zhiji-testenv-gpu tools/v2-nightstall.sh [--base r35reg-profile] [--prefix r72n]
#       [--only gate,soup,spicy,lowhp,credit,gold,hosts,oldsave] [--evidence DIR] [--keep]
# 退出码：0=全 PASS；1=有 FAIL/启动失败；2=参数/预检错误。
set -uo pipefail

ROOT="${ZHIJI_ROOT:-/home/firefly/zhiji-project}"
TESTENV="${ZHIJI_TESTENV:-/home/firefly/zhiji-testenv}"
BASE="r35reg-profile"
PREFIX="r72n"
ONLY="gate,soup,souplow,spicy,maxhpafter,lowhp,credit,gold,hosts,oldsave"
EVIDENCE=""
KEEP=0

while [ $# -gt 0 ]; do
    case "$1" in
        --base) BASE="${2:?}"; shift 2 ;;
        --prefix) PREFIX="${2:?}"; shift 2 ;;
        --only) ONLY="${2:?}"; shift 2 ;;
        --evidence) EVIDENCE="${2:?}"; shift 2 ;;
        --keep) KEEP=1; shift ;;
        -h|--help) sed -n '2,32p' "$0"; exit 0 ;;
        *) echo "v2-nightstall: unknown option $1" >&2; exit 2 ;;
    esac
done

[ -d "$TESTENV/saves/$BASE" ] || { echo "v2-nightstall: base profile missing: $TESTENV/saves/$BASE" >&2; exit 2; }

STAMP="$(date +%Y%m%d-%H%M%S)"
[ -n "$EVIDENCE" ] || EVIDENCE="$TESTENV/evidence/nightstall-$PREFIX-$STAMP"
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
check_has() { if printf '%s' "$2" | grep -qF -- "$3"; then pass "$1"; else fail "$1 (missing: $3; got: $(printf '%s' "$2" | tail -c 220))"; fi; }
check_not_has() { if printf '%s' "$2" | grep -qF -- "$3"; then fail "$1 (unexpected: $3)"; else pass "$1"; fi; }
check_eq() { if [ "$2" = "$3" ]; then pass "$1=$2"; else fail "$1 (got: '$2', want: '$3')"; fi; }
check_re() { if printf '%s' "$2" | grep -qE -- "$3"; then pass "$1"; else fail "$1 (no match: $3; got: $(printf '%s' "$2" | tail -c 220))"; fi; }

glog() { echo "$TESTENV/runs/$S/work/game.log"; }
count_re() { grep -cE -- "$2" "$(glog)" 2>/dev/null || true; }
last_line() { printf '%s\n' "$1" | grep -E '^\[(zhiji|INFO|WARN|ERROR)\] ' | tail -n 1; }
rf_field() { printf '%s\n' "$1" | sed -nE "s/.*[[:space:]]$2=([^[:space:]]+).*/\1/p" | tail -n 1; }
hp_max() { printf '%s' "$1" | sed -nE 's#^[0-9]+/([0-9]+)$#\1#p'; }
ceil_pct() { echo $(( ($1 * $2 + 99) / 100 )); }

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

wait_log() { # name pattern timeout（v2 wait 扫描日志；用于回滚/恢复等异步/后续日志断言）
    local name="$1" pat="$2" tmo="${3:-90}" out rc
    out=$(v2 wait "$pat" "$tmo" 2>&1)
    rc=$?
    if [ "$rc" -eq 0 ]; then pass "$name | wait /$pat/"; else fail "$name | wait /$pat/"; printf '%s\n' "$out" | tail -n 4 | sed 's/^/    /' >> "$REPORT"; fi
    return "$rc"
}

enter_combat_act1() { # label
    local label="$1"
    case_cmd "$label continue" "press:continue" "room entered: CombatRoom" 420 || return 1
    sleep 1
    case_cmd "$label act1" "t:act:1" "t:act " 40 || return 1
    return 0
}

open_stall() { # label
    local label="$1"
    case_cmd "$label evm" "t:evm:RoundTeaParty" "event room ready host=RoundTeaParty force=True" 120 || return 1
    case_cmd "$label event" "t:event" "t:event host=RoundTeaParty title=夜宵摊 options=3 \[加辣\|赊账\|只喝汤\] finished=False" 60 || return 1
    return 0
}

leave_stall() { # label (finished page → map → clear flag)
    local label="$1"
    case_cmd "$label proceed" "proceed" "debug proceed invoked" 40 || return 1
    case_cmd "$label reset" "t:nightstall:reset" "t:nightstall reset night=False" 30 || return 1
    return 0
}

want() { printf '%s' ",$ONLY," | grep -qF ",$1,"; }

# ----------------------------------------------------------------- gate ----
scenario_gate() {
    local label="gate" line
    S="${PREFIX}ngate"; P="${PREFIX}-ngate-profile"
    record "== $label session=$S profile=$P"
    if ! new_profile "$P" --flags 65; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat_act1 "$label" || { stop_sess "$label"; return; }
    case_cmd "$label pure" "t:nightstall" "t:nightstall title=夜宵摊 options=3 keys=11/11 gate=True night=False act=1 heart=False redheart=False redDone=False force=True hostsExcluded=13 gold=[0-9]+ hp=139/139" 40
    case_cmd "$label flags" "t:runflags" "t:runflags raw=65 .*nightstall=False nightEligible=True .*hasUnboundHeart=False hasRedGodHeart=False" 30
    line=$(last_line "$CASE_OUT")
    check_has "$label lateEligible False" "$line" "lateEligible=False"
    check_has "$label redHeartEligible False" "$line" "redHeartEligible=False"
    # 开启：标题/3 选项被替换
    open_stall "$label" || { stop_sess "$label"; return; }
    case_cmd "$label flags open" "t:runflags" "t:runflags raw=65 .*nightstall=False nightEligible=True" 30
    # 选前退出（proceed）：不置位/不给金/不变血/不变牌
    local preGold preHp preDeck
    case_cmd "$label pre" "t:runflags" "t:runflags raw=" 30
    line=$(last_line "$CASE_OUT"); preGold=$(rf_field "$line" gold); preHp=$(rf_field "$line" hp)
    case_cmd "$label deck pre" "deck" "deck\\(12\\)" 30
    preDeck=$(last_line "$CASE_OUT" | sed -nE 's/^.*deck\(([0-9]+)\).*$/\1/p')
    case_cmd "$label proceed" "proceed" "debug proceed invoked" 40
    case_cmd "$label after exit" "t:nightstall" "t:nightstall title=夜宵摊 options=3 keys=11/11 gate=True night=False act=1 heart=False redheart=False redDone=False force=True host" 40
    case_cmd "$label flags exit" "t:runflags" "t:runflags raw=65 .*nightstall=False nightEligible=True" 30
    line=$(last_line "$CASE_OUT")
    check_eq "$label exit gold unchanged" "$(rf_field "$line" gold)" "$preGold"
    check_eq "$label exit hp unchanged" "$(rf_field "$line" hp)" "$preHp"
    case_cmd "$label deck exit" "deck" "deck\\(12\\)" 30
    check_eq "$label exit deck unchanged" "$(last_line "$CASE_OUT" | sed -nE 's/^.*deck\(([0-9]+)\).*$/\1/p')" "$preDeck"
    check_eq "$label exit no nightstall reward log" "$(count_re . 'night stall (spicy|credit|soup):')" "0"
    stop_sess "$label"
}

# ----------------------------------------------------------------- soup ----
# 只喝汤（满血）：治疗 capped 139/139（gained=0）；+20 金；旗标 1<<9；结果页动态写实际数值。
scenario_soup() {
    local label="soup" line preGold preHp
    S="${PREFIX}nsoup"; P="${PREFIX}-nsoup-profile"
    record "== $label session=$S profile=$P"
    if ! new_profile "$P" --flags 65; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat_act1 "$label" || { stop_sess "$label"; return; }
    case_cmd "$label pre" "t:runflags" "t:runflags raw=" 30
    line=$(last_line "$CASE_OUT"); preGold=$(rf_field "$line" gold); preHp=$(rf_field "$line" hp)
    check_has "$label pre 139/139" "$preHp" "139/139"
    open_stall "$label" || { stop_sess "$label"; return; }
    case_cmd "$label soup" "press:只喝汤" "night stall soup: heal=17 now=139/139 gold \\+20 \\(base=20 asc=0 total=$((preGold + 20))\\) gained=0" 90 || { stop_sess "$label"; return; }
    case_cmd "$label done" "t:nightstall" "t:nightstall title=夜宵摊 options=3 keys=11/11 gate=True night=True act=1 heart=False redheart=False redDone=False force=False hostsExcluded=13 gold=$((preGold + 20)) hp=139/139" 40
    case_cmd "$label flags" "t:runflags" "t:runflags raw=577 .*nightstall=True nightEligible=False" 30
    line=$(last_line "$CASE_OUT")
    check_has "$label flags old bits kept" "$line" "seen=True"
    check_has "$label flags late kept" "$line" "late=True"
    check_has "$label flags gold" "$line" "gold=$((preGold + 20))"
    check_has "$label flags hp" "$line" "hp=139/139"
    case_cmd "$label page" "t:event" "t:event host=RoundTeaParty .*finished=True desc=回复生命 0（139→139）；获得金币 \\+20（当前 $((preGold + 20))）。" 40
    stop_sess "$label"
}

# ---------------------------------------------------------------- souplow ----
# 只喝汤（低血 60/139）+ 治疗失败注入回滚：先 +20 金，治疗抛错 → 回滚金币/恢复选项/不置位；
# 重试成功只结算一次 → heal 17、60→77/139、+20 金、动态结果页写实际数值。
scenario_souplow() {
    local label="souplow" line preGold preHp
    S="${PREFIX}nsouplow"; P="${PREFIX}-nsouplow-profile"
    record "== $label session=$S profile=$P"
    if ! new_profile "$P" --flags 65; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat_act1 "$label" || { stop_sess "$label"; return; }
    case_cmd "$label setph" "setph:60" "debug setph -> 60" 30
    case_cmd "$label pre" "t:runflags" "t:runflags raw=65 .*nightstall=False nightEligible=True" 30
    line=$(last_line "$CASE_OUT"); preGold=$(rf_field "$line" gold); preHp=$(rf_field "$line" hp)
    check_has "$label pre 60/139" "$preHp" "60/139"
    open_stall "$label" || { stop_sess "$label"; return; }
    # 治疗失败注入：金币先加后回滚、恢复选项、不置位、无奖励日志
    case_cmd "$label failarm" "t:nightstall:fail:heal" "t:nightstall fail:heal armed" 30
    case_cmd "$label abort" "press:只喝汤" "night stall soup heal fail -> rollback gold: injected heal fail" 60
    sleep 2
    case_cmd "$label event open" "t:event" "t:event host=RoundTeaParty title=夜宵摊 options=3 \[加辣\|赊账\|只喝汤\] finished=False" 40
    case_cmd "$label flags fail" "t:runflags" "t:runflags raw=65 .*nightstall=False nightEligible=True" 30
    line=$(last_line "$CASE_OUT")
    check_eq "$label fail gold unchanged" "$(rf_field "$line" gold)" "$preGold"
    check_eq "$label fail hp unchanged" "$(rf_field "$line" hp)" "$preHp"
    check_eq "$label fail no soup reward log" "$(count_re . 'night stall soup:')" "0"
    # 重试成功：heal 17、60→77/139、+20 金、动态页
    case_cmd "$label soup" "press:只喝汤" "night stall soup: heal=17 now=77/139 gold \\+20 \\(base=20 asc=0 total=$((preGold + 20))\\) gained=17" 90 || { stop_sess "$label"; return; }
    case_cmd "$label flags ok" "t:runflags" "t:runflags raw=577 .*nightstall=True nightEligible=False" 30
    line=$(last_line "$CASE_OUT"); check_has "$label flags hp" "$line" "hp=77/139"; check_has "$label flags gold" "$line" "gold=$((preGold + 20))"
    case_cmd "$label done" "t:nightstall" "t:nightstall title=夜宵摊 .*night=True .*force=False .*gold=$((preGold + 20)) hp=77/139" 40
    case_cmd "$label page" "t:event" "t:event host=RoundTeaParty .*finished=True desc=回复生命 17（60→77）；获得金币 \\+20（当前 $((preGold + 20))）。" 40
    check_eq "$label soup reward log once" "$(count_re . 'night stall soup:')" "1"
    stop_sess "$label"
}

# ---------------------------------------------------------------- spicy ----
scenario_spicy() {
    local label="spicy" line ids seen i s1 s2 c1 c2 curMax loss newMax nreward
    S="${PREFIX}nspicy"; P="${PREFIX}-nspicy-profile"
    record "== $label session=$S profile=$P"
    if ! new_profile "$P" --flags 65; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat_act1 "$label" || { stop_sess "$label"; return; }
    open_stall "$label" || { stop_sess "$label"; return; }
    # 注入1：第一张前失败 → 恢复选项、无牌/无血/无位变化
    case_cmd "$label failarm1" "t:nightstall:fail:cards" "t:nightstall fail:cards armed step=1" 30
    case_cmd "$label abort1" "press:加辣" "night stall spicy aborted: cards grant failed, restoring options for retry" 60
    sleep 2
    case_cmd "$label event open1" "t:event" "t:event host=RoundTeaParty title=夜宵摊 options=3 \[加辣\|赊账\|只喝汤\] finished=False" 40
    case_cmd "$label flags1" "t:runflags" "t:runflags raw=65 .*nightstall=False nightEligible=True" 30
    line=$(last_line "$CASE_OUT"); check_has "$label fail1 hp unchanged" "$line" "hp=139/139"
    case_cmd "$label deck1" "deck" "deck\\(12\\)" 30
    check_eq "$label fail1 no spicy reward log" "$(count_re . 'night stall spicy:')" "0"
    # 注入2（B1：已加第一张后失败）：必须回滚已加 1 张（rollback 1/2）
    case_cmd "$label failarm2" "t:nightstall:fail:cards2" "t:nightstall fail:cards2 armed step=2" 30
    case_cmd "$label abort2" "press:加辣" "night stall spicy cards injected fail step=after1" 60
    wait_log "$label rollback1" "night stall spicy rollback cards removed=1/1" 20
    sleep 2
    case_cmd "$label event open2" "t:event" "t:event host=RoundTeaParty title=夜宵摊 options=3 \[加辣\|赊账\|只喝汤\] finished=False" 40
    case_cmd "$label flags2" "t:runflags" "t:runflags raw=65 .*nightstall=False nightEligible=True" 30
    line=$(last_line "$CASE_OUT"); check_has "$label fail2 hp unchanged" "$line" "hp=139/139"
    case_cmd "$label deck2" "deck" "deck\\(12\\)" 30
    check_eq "$label fail2 no spicy reward log" "$(count_re . 'night stall spicy:')" "0"
    # 重试成功：2 张不同牌 + 扣 8% 最大生命（ceil(139*8%)=12 → 127）
    case_cmd "$label retry" "press:加辣" "night stall spicy: cards=" 90
    line=$(last_line "$CASE_OUT")
    check_re "$label retry cards 2 distinct" "$line" 'night stall spicy: cards=[A-Z_]+,[A-Z_]+ maxhp -12 max=127 hp=127/127'
    ids=$(printf '%s' "$line" | sed -nE 's/.*cards=([A-Z_]+),([A-Z_]+) .*/\1 \2/p')
    s1=$(printf '%s' "$ids" | cut -d' ' -f1); s2=$(printf '%s' "$ids" | cut -d' ' -f2)
    if [ -n "$s1" ] && [ "$s1" != "$s2" ]; then pass "$label retry different cards $s1/$s2"; else fail "$label retry different cards ($s1/$s2)"; fi
    case_has_card() { case " $1 " in *" $2 "*) return 0 ;; *) return 1 ;; esac; }
    if case_has_card "$s1 $s2" "SLIT_THROAT" || case_has_card "$s1 $s2" "VILE_BRAND" || case_has_card "$s1 $s2" "DODGE_WHIRL" || case_has_card "$s1 $s2" "GLEAN"; then pass "$label retry card in pool"; else fail "$label retry card in pool ($s1/$s2)"; fi
    case_cmd "$label done" "t:nightstall" "t:nightstall title=夜宵摊 .*night=True .*force=False" 30
    case_cmd "$label flags" "t:runflags" "t:runflags raw=577 .*nightstall=True nightEligible=False" 30
    line=$(last_line "$CASE_OUT"); check_has "$label flags hp" "$line" "hp=127/127"
    case_cmd "$label deck ok" "deck" "deck\\(14\\): .*($s1|$s2)" 30
    case_cmd "$label page" "t:event" "t:event host=RoundTeaParty .*finished=True desc=最大生命 -12（139→127）；获得 2 张不同的牌：" 40
    # B5：发牌成功 → 扣血失败（t:failmaxhp）→ 回滚 2 张、恢复选项、不置位、不扣血、max/hp/deck 不变；重试只结算一次
    leave_stall "$label" || { stop_sess "$label"; return; }
    case_cmd "$label failarmhp" "t:failmaxhp" "t:failmaxhp armed" 30
    open_stall "$label" || { stop_sess "$label"; return; }
    case_cmd "$label abort3" "press:加辣" "night stall spicy maxhp fail -> rollback cards: injected maxhp fail" 60
    wait_log "$label rollback2" "night stall spicy rollback cards removed=2/2" 20
    sleep 2
    case_cmd "$label event open3" "t:event" "t:event host=RoundTeaParty title=夜宵摊 options=3 \[加辣\|赊账\|只喝汤\] finished=False" 40
    case_cmd "$label flags3" "t:runflags" "t:runflags raw=65 .*nightstall=False nightEligible=True" 30
    line=$(last_line "$CASE_OUT"); check_has "$label failhp hp unchanged" "$line" "hp=127/127"
    case_cmd "$label deck3" "deck" "deck\\(14\\)" 30
    check_eq "$label failhp no new reward log" "$(count_re . 'night stall spicy:')" "1"
    # 重试成功一次：127 → 116（ceil(127*8%)=11）；deck 16；只多一条奖励日志
    case_cmd "$label retry2" "press:加辣" "night stall spicy: cards=" 90
    line=$(last_line "$CASE_OUT")
    check_re "$label retry2 dynamic maxhp" "$line" 'night stall spicy: cards=[A-Z_]+,[A-Z_]+ maxhp -11 max=116 hp=116/116'
    check_eq "$label retry2 reward log total=2" "$(count_re . 'night stall spicy:')" "2"
    case_cmd "$label flags4" "t:runflags" "t:runflags raw=577 .*nightstall=True nightEligible=False" 30
    line=$(last_line "$CASE_OUT"); check_has "$label flags4 hp 116" "$line" "hp=116/116"
    case_cmd "$label deck4" "deck" "deck\\(16\\)" 30
    nreward=2
    # 采样：reset→reopen→加辣，直至 4 张全部出现（最多 9 轮；每次按当前 max 的 8% ceil 递减）
    curMax=116; seen=" $s1 $s2 "
    for i in $(seq 1 9); do
        case_has_card "$seen" "SLIT_THROAT" && case_has_card "$seen" "VILE_BRAND" && case_has_card "$seen" "DODGE_WHIRL" && case_has_card "$seen" "GLEAN" && break
        leave_stall "$label" || { stop_sess "$label"; return; }
        open_stall "$label" || { stop_sess "$label"; return; }
        case_cmd "$label sample$i" "press:加辣" "night stall spicy: cards=" 90 || break
        sleep 1
        line=$(grep -F 'night stall spicy: cards=' "$(glog)" | tail -n 1)
        loss=$(ceil_pct "$curMax" 8); newMax=$((curMax - loss))
        check_has "$label sample$i maxhp -$loss max=$newMax" "$line" "maxhp -$loss max=$newMax hp=$newMax/$newMax"
        ids=$(printf '%s' "$line" | sed -nE 's/.*cards=([A-Z_]+),([A-Z_]+) .*/\1 \2/p')
        c1=$(printf '%s' "$ids" | cut -d' ' -f1); c2=$(printf '%s' "$ids" | cut -d' ' -f2)
        if [ -n "$c1" ] && [ "$c1" != "$c2" ]; then pass "$label sample$i distinct $c1/$c2"; else fail "$label sample$i distinct ($c1/$c2)"; fi
        seen="$seen $c1 $c2 "; curMax=$newMax; nreward=$((nreward + 1))
    done
    local sampleAll=1
    for c in SLIT_THROAT VILE_BRAND DODGE_WHIRL GLEAN; do case_has_card "$seen" "$c" || sampleAll=0; done
    check_eq "$label sampled all 4 cards" "$sampleAll" "1"
    check_eq "$label reward logs once each" "$(count_re . 'night stall spicy:')" "$nreward"
    stop_sess "$label"
}

# ------------------------------------------------------------ maxhpafter ----
# 改后异常：SetMaxHpInternal 已生效后抛（t:failmaxhpafter）→ ApplyMaxHpLoss 先恢复 max/current 再抛 →
# 调用方回滚已加 2 张牌 + 恢复选项 + 不置位 + 无奖励日志；重试成功只结算一次。
scenario_maxhpafter() {
    local label="maxhpafter" line
    S="${PREFIX}nmaxafter"; P="${PREFIX}-nmaxafter-profile"
    record "== $label session=$S profile=$P"
    if ! new_profile "$P" --flags 65; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat_act1 "$label" || { stop_sess "$label"; return; }
    open_stall "$label" || { stop_sess "$label"; return; }
    case_cmd "$label failarm" "t:failmaxhpafter" "t:failmaxhpafter armed" 30
    case_cmd "$label abort" "press:加辣" "night stall spicy maxhp fail -> rollback cards: injected maxhp after fail" 60
    wait_log "$label restore" "night stall maxhp restore after exception: max=139 hp=139 \\(was 139/139\\)" 20
    wait_log "$label rollback" "night stall spicy rollback cards removed=2/2" 20
    sleep 2
    case_cmd "$label event open" "t:event" "t:event host=RoundTeaParty title=夜宵摊 options=3 \[加辣\|赊账\|只喝汤\] finished=False" 40
    case_cmd "$label flags" "t:runflags" "t:runflags raw=65 .*nightstall=False nightEligible=True" 30
    line=$(last_line "$CASE_OUT"); check_has "$label fail hp unchanged" "$line" "hp=139/139"
    case_cmd "$label deck" "deck" "deck\\(12\\)" 30
    check_eq "$label fail no reward log" "$(count_re . 'night stall spicy:')" "0"
    case_cmd "$label retry" "press:加辣" "night stall spicy: cards=" 90 || { stop_sess "$label"; return; }
    line=$(last_line "$CASE_OUT")
    check_re "$label retry cards 2 distinct" "$line" 'night stall spicy: cards=[A-Z_]+,[A-Z_]+ maxhp -12 max=127 hp=127/127'
    case_cmd "$label flags2" "t:runflags" "t:runflags raw=577 .*nightstall=True nightEligible=False" 30
    line=$(last_line "$CASE_OUT"); check_has "$label flags2 hp" "$line" "hp=127/127"
    case_cmd "$label deck2" "deck" "deck\\(14\\)" 30
    case_cmd "$label done" "t:nightstall" "t:nightstall title=夜宵摊 .*night=True .*force=False" 30
    check_eq "$label reward log once" "$(count_re . 'night stall spicy:')" "1"
    stop_sess "$label"
}

# ---------------------------------------------------------------- lowhp ----
scenario_lowhp() {
    local label="lowhp"
    S="${PREFIX}nlowhp"; P="${PREFIX}-nlowhp-profile"
    record "== $label session=$S profile=$P"
    if ! new_profile "$P" --flags 65; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat_act1 "$label" || { stop_sess "$label"; return; }
    case_cmd "$label setph" "setph:1" "debug setph -> 1" 30
    open_stall "$label" || { stop_sess "$label"; return; }
    # 加辣：最大 139→127（-12）；1 血不致死 → hp=1/127
    case_cmd "$label spicy" "press:加辣" "night stall spicy: cards=[A-Z_]+,[A-Z_]+ maxhp -12 max=127 hp=1/127" 90 || { stop_sess "$label"; return; }
    case_cmd "$label flags1" "t:runflags" "t:runflags raw=577 .*nightstall=True" 30
    check_has "$label hp 1 after spicy" "$(last_line "$CASE_OUT")" "hp=1/127"
    # 赊账：最大 127→114（ceil(127*10%)=13）；hp 仍 1（不致死）
    leave_stall "$label" || { stop_sess "$label"; return; }
    open_stall "$label" || { stop_sess "$label"; return; }
    case_cmd "$label credit" "press:赊账" "night stall credit: relic=[A-Z_]+ goldAdded=0 gold=.*maxhp -13 max=114 hp=1/114" 90
    case_cmd "$label flags2" "t:runflags" "t:runflags raw=577 .*nightstall=True" 30
    check_has "$label hp 1 after credit" "$(last_line "$CASE_OUT")" "hp=1/114"
    stop_sess "$label"
}

# --------------------------------------------------------------- credit ----
scenario_credit() {
    local label="credit" line preGold preMax i nRelic seen ids id loss newMax curMax goldLine maxLine
    S="${PREFIX}ncredit"; P="${PREFIX}-ncredit-profile"
    record "== $label session=$S profile=$P"
    if ! new_profile "$P" --flags 65; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat_act1 "$label" || { stop_sess "$label"; return; }
    case_cmd "$label pre" "t:runflags" "t:runflags raw=" 30
    line=$(last_line "$CASE_OUT"); preGold=$(rf_field "$line" gold); preMax=$(hp_max "$(rf_field "$line" hp)")
    check_eq "$label pre max 139" "$preMax" "139"
    nRelic=0; seen=" "; curMax=$preMax
    for i in $(seq 1 6); do
        open_stall "$label" || { stop_sess "$label"; return; }
        case_cmd "$label credit$i" "press:赊账" "night stall credit: " 90 || { stop_sess "$label"; return; }
        sleep 2
        if grep -F 'night stall credit: allOwned' "$(glog)" | grep -q .; then
            goldLine=$(grep -F 'night stall credit: allOwned' "$(glog)" | tail -n 1)
            maxLine=$(grep -F 'night stall credit: relic=-' "$(glog)" | tail -n 1)
            check_has "$label sample$i allOwned +75" "$goldLine" "night stall credit: allOwned gold +75 (base=75 asc=0 total=$((preGold + 75)))"
            loss=$(ceil_pct "$curMax" 10); newMax=$((curMax - loss))
            check_has "$label sample$i allOwned maxhp -$loss" "$maxLine" "maxhp -$loss max=$newMax hp=$newMax/"
            check_has "$label sample$i allOwned goldAdded" "$maxLine" "goldAdded=75 gold=$((preGold + 75))"
            check_eq "$label allOwned after 4 relics" "$nRelic" "4"
            case_cmd "$label page$i" "t:event" "t:event host=RoundTeaParty .*finished=True desc=最大生命 -$loss（$curMax→$newMax）；遗物已全部拥有，改为获得 75 金币（当前 $((preGold + 75))）。" 40
            nRelic=$((nRelic + 1)); curMax=$newMax
            break
        fi
        line=$(grep -F 'night stall credit: relic=' "$(glog)" | tail -n 1)
        id=$(printf '%s' "$line" | sed -nE 's/.*night stall credit: relic=([A-Z_]+) .*/\1/p')
        check_has "$label sample$i relic in pool" "$line" "night stall credit: relic="
        if [ -n "$id" ] && printf '%s' "$seen" | grep -qF " $id "; then fail "$label sample$i duplicate relic $id"; else pass "$label sample$i new relic $id"; fi
        case " OLD_SCYTHE AFTERIMAGE_CHIME VILE_PURSE BLOOD_NAIL " in *" $id "*) pass "$label sample$i relic pool ok" ;; *) fail "$label sample$i relic pool bad ($id)" ;; esac
        loss=$(ceil_pct "$curMax" 10); newMax=$((curMax - loss))
        check_has "$label sample$i maxhp -$loss" "$line" "maxhp -$loss max=$newMax hp=$newMax/"
        check_has "$label sample$i gold unchanged" "$line" "goldAdded=0 gold=$preGold"
        if [ "$i" -eq 1 ]; then
            case_cmd "$label page1" "t:event" "t:event host=RoundTeaParty .*finished=True desc=最大生命 -$loss（$curMax→$newMax）；获得遗物：" 40
        fi
        seen="$seen$id "; nRelic=$((nRelic + 1)); curMax=$newMax
        case_cmd "$label sample$i flag" "t:runflags" "t:runflags raw=577 .*nightstall=True" 30
        if [ "$i" -lt 5 ]; then leave_stall "$label" || { stop_sess "$label"; return; }; fi
    done
    check_eq "$label 4 relics collected" "$nRelic" "5"
    case_cmd "$label flags" "t:runflags" "t:runflags raw=577 .*nightstall=True" 30
    check_has "$label gold +75" "$(last_line "$CASE_OUT")" "gold=$((preGold + 75))"
    stop_sess "$label"
}

scenario_creditfail() {
    local label="creditfail" line preGold preHp rid
    S="${PREFIX}ncreditf"; P="${PREFIX}-ncreditf-profile"
    record "== $label session=$S profile=$P"
    if ! new_profile "$P" --flags 65; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat_act1 "$label" || { stop_sess "$label"; return; }
    case_cmd "$label pre" "t:runflags" "t:runflags raw=" 30
    line=$(last_line "$CASE_OUT"); preGold=$(rf_field "$line" gold); preHp=$(rf_field "$line" hp)
    open_stall "$label" || { stop_sess "$label"; return; }
    # 遗物发放失败：恢复选项/不扣血/不置位/无奖励日志；重试成功
    case_cmd "$label inject" "t:failobtain:ALL" "t:failobtain key=ALL" 30
    case_cmd "$label abort" "press:赊账" "night stall credit aborted: relic grant failed, restoring options for retry" 60
    sleep 2
    case_cmd "$label event open" "t:event" "t:event host=RoundTeaParty title=夜宵摊 options=3 \[加辣\|赊账\|只喝汤\] finished=False" 40
    case_cmd "$label flags fail" "t:runflags" "t:runflags raw=65 .*nightstall=False nightEligible=True" 30
    line=$(last_line "$CASE_OUT")
    check_eq "$label fail gold unchanged" "$(rf_field "$line" gold)" "$preGold"
    check_eq "$label fail hp unchanged" "$(rf_field "$line" hp)" "$preHp"
    check_eq "$label fail no credit log" "$(count_re . 'night stall credit:')" "0"
    case_cmd "$label retry" "press:赊账" "night stall credit: relic=[A-Z_]+ goldAdded=0" 90
    line=$(last_line "$CASE_OUT")
    check_has "$label retry maxhp -14" "$line" "maxhp -14 max=125 hp=125/125"
    case_cmd "$label flags ok" "t:runflags" "t:runflags raw=577 .*nightstall=True" 30
    # B5：已发遗物后扣最大生命失败（t:failmaxhp）→ 回滚遗物/恢复选项/不置位/不扣血；重试成功只结算一次
    leave_stall "$label" || { stop_sess "$label"; return; }
    case_cmd "$label failarmhp" "t:failmaxhp" "t:failmaxhp armed" 30
    open_stall "$label" || { stop_sess "$label"; return; }
    case_cmd "$label abort2" "press:赊账" "night stall credit maxhp fail -> rollback: injected maxhp fail" 60
    wait_log "$label rollback2" "night stall credit rollback relic=[A-Z_]+ ok=True" 20
    sleep 2
    case_cmd "$label event open2" "t:event" "t:event host=RoundTeaParty title=夜宵摊 options=3 \[加辣\|赊账\|只喝汤\] finished=False" 40
    case_cmd "$label flags fail2" "t:runflags" "t:runflags raw=65 .*nightstall=False nightEligible=True" 30
    line=$(last_line "$CASE_OUT")
    check_eq "$label fail2 gold unchanged" "$(rf_field "$line" gold)" "$preGold"
    check_eq "$label fail2 hp unchanged" "$(rf_field "$line" hp)" "125/125"
    check_eq "$label fail2 no new credit log" "$(count_re . 'night stall credit:')" "1"
    rid=$(grep -F 'night stall credit rollback relic=' "$(glog)" | tail -n 1 | sed -nE 's/.*rollback relic=([A-Z_]+) ok=True.*/\1/p')
    if [ -n "$rid" ]; then
        case_cmd "$label relics2" "relics" "relics: " 30
        check_not_has "$label rolled-back relic absent ($rid)" "$(last_line "$CASE_OUT")" "$rid"
    else fail "$label rolled-back relic id missing"; fi
    # 重试成功：max 125→112（ceil(12.5)=13）；奖励日志 total=2
    case_cmd "$label retry2" "press:赊账" "night stall credit: relic=[A-Z_]+ goldAdded=0" 90
    line=$(last_line "$CASE_OUT")
    check_has "$label retry2 dynamic maxhp" "$line" "maxhp -13 max=112 hp=112/112"
    check_eq "$label retry2 credit log total=2" "$(count_re . 'night stall credit:')" "2"
    case_cmd "$label flags ok2" "t:runflags" "t:runflags raw=577 .*nightstall=True" 30
    stop_sess "$label"
}

# ----------------------------------------------------------------- gold ----
scenario_gold() {
    # key|asc|contract|expCredit|expSoup|expHealAfterCredit
    local specs=(
        "asc3|3|0|56|15|15"
        "c1|0|1|56|15|15"
        "asc3c1|3|1|42|11|15"
    )
    local spec key asc contract expC expS expHeal label line preGold baseGold=75
    for spec in "${specs[@]}"; do
        IFS='|' read -r key asc contract expC expS expHeal <<< "$spec"
        S="${PREFIX}ngold${key}"; P="${PREFIX}-ngold-${key}-profile"; label="gold-$key"
        record "== $label session=$S profile=$P (asc=$asc contract=$contract)"
        local extra=(--flags 65 --add-relic OLD_SCYTHE --add-relic AFTERIMAGE_CHIME --add-relic VILE_PURSE --add-relic BLOOD_NAIL)
        if [ "$asc" != "0" ]; then extra+=(--ascension "$asc"); fi
        if ! new_profile "$P" "${extra[@]}"; then fail "$label newprofile"; continue; fi
        start_sess "$label" || { stop_sess "$label"; continue; }
        enter_combat_act1 "$label" || { stop_sess "$label"; continue; }
        if [ "$contract" != "0" ]; then
            case_cmd "$label apply" "t:contract:apply:$contract" "t:contract applied level=$contract relic=ok gold=[0-9]+->75" 40 || { stop_sess "$label"; continue; }
        fi
        case_cmd "$label setph" "setph:60" "debug setph -> 60" 30
        case_cmd "$label pre" "t:runflags" "t:runflags raw=" 30
        line=$(last_line "$CASE_OUT"); preGold=$(rf_field "$line" gold)
        # 赊账（全部已拥有）→ 金币按 asc/contract 缩放，仍扣 10% 最大生命（ceil(139*10%)=14 → 125）
        open_stall "$label" || { stop_sess "$label"; continue; }
        case_cmd "$label credit" "press:赊账" "night stall credit: allOwned gold \\+$expC \\(base=75 asc=$asc total=$((preGold + expC))\\)" 90 || { stop_sess "$label"; continue; }
        case_cmd "$label credit line" "t:event" "t:event host=RoundTeaParty .*finished=True" 40
        case_cmd "$label flags" "t:runflags" "t:runflags raw=577 .*nightstall=True" 30
        line=$(last_line "$CASE_OUT")
        check_has "$label credit gold" "$line" "gold=$((preGold + expC))"
        local cline
        cline=$(grep -F 'night stall credit: relic=-' "$(glog)" | tail -n 1)
        check_has "$label credit maxhp 125" "$cline" "maxhp -14 max=125 hp=60/125"
        # 只喝汤 → heal=ceil(125*12%)=15；金按缩放
        leave_stall "$label" || { stop_sess "$label"; continue; }
        open_stall "$label" || { stop_sess "$label"; continue; }
        case_cmd "$label soup" "press:只喝汤" "night stall soup: heal=$expHeal now=[0-9]+/125 gold \\+$expS \\(base=20 asc=$asc " 90 || { stop_sess "$label"; continue; }
        line=$(last_line "$CASE_OUT")
        case_cmd "$label flags2" "t:runflags" "t:runflags raw=577 .*nightstall=True" 30
        line2=$(last_line "$CASE_OUT")
        check_has "$label soup gold total" "$line2" "gold=$((preGold + expC + expS))"
        stop_sess "$label"
    done
}

# ---------------------------------------------------------------- hosts ----
scenario_hosts() {
    local label="hosts" h
    local hosts=(WoodCarvings TabletOfTruth DollRoom WhisperingHollow SlipperyBridge ThisOrThat SunkenStatue TeaMaster RanwidTheElder SelfHelpBook Reflections DenseVegetation SunkenTreasury)
    S="${PREFIX}nhosts"; P="${PREFIX}-nhosts-profile"
    record "== $label session=$S profile=$P"
    if ! new_profile "$P" --flags 65; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    enter_combat_act1 "$label" || { stop_sess "$label"; return; }
    local hline
    for h in "${hosts[@]}"; do
        case_cmd "$label host-$h" "t:evm:$h" "event room ready host=$h force=False" 120
        # 真实事件检查（复核 B8）：宿主事件本身照常出现（不是夜宵摊标题/选项）
        case_cmd "$label host-$h event" "t:event" "t:event host=$h title=" 40
        hline=$(last_line "$CASE_OUT")
        check_not_has "$label host-$h not stall title" "$hline" "title=夜宵摊"
        check_not_has "$label host-$h not stall options" "$hline" "[加辣|赊账|只喝汤]"
        case_cmd "$label host-$h still" "t:nightstall" "t:nightstall title=夜宵摊 options=3 keys=11/11 gate=True night=False act=1 heart=False redheart=False redDone=False force=True hostsExcluded=13" 40
    done
    # Diner 让位：WoodCarvings 宿主被 Diner 接管（title=阴暗饭馆），而不是夜宵摊
    case_cmd "$label diner" "t:evm:WoodCarvings" "event room ready host=WoodCarvings force=False" 120
    case_cmd "$label diner title" "t:event" "t:event host=WoodCarvings title=阴暗饭馆 options=" 40
    # vanilla 宿主：RoundTeaParty / ShrineOfTheWarlord 被强制成夜宵摊
    case_cmd "$label vanilla1" "t:evm:RoundTeaParty" "event room ready host=RoundTeaParty force=True" 120
    case_cmd "$label vanilla1 event" "t:event" "t:event host=RoundTeaParty title=夜宵摊 options=3 \[加辣\|赊账\|只喝汤\] finished=False" 60
    case_cmd "$label vanilla2" "t:evm:ShrineOfTheWarlord" "event room ready host=ShrineOfTheWarlord force=True" 120
    case_cmd "$label vanilla2 event" "t:event" "t:event host=ShrineOfTheWarlord title=夜宵摊 options=3 \[加辣\|赊账\|只喝汤\] finished=False" 60
    stop_sess "$label"
}

# -------------------------------------------------------------- oldsave ----
scenario_oldsave() {
    local label line
    # A：旧存档 flags=65（无 1<<9）→ 第二幕可触发一次；完成后 raw=577（旧位不动）；forcesave 重启后不重复
    S="${PREFIX}noldA"; P="${PREFIX}-noldA-profile"; label="oldsave-old-nobit"
    record "== $label session=$S profile=$P"
    if new_profile "$P" --flags 65; then
        start_sess "$label" || { stop_sess "$label"; true; }
        enter_combat_act1 "$label" || { stop_sess "$label"; true; }
        case_cmd "$label probe" "t:runflags" "t:runflags raw=65 .*nightstall=False nightEligible=True" 30
        case_cmd "$label stall" "t:nightstall" "t:nightstall title=夜宵摊 options=3 keys=11/11 gate=True night=False act=1 heart=False redheart=False redDone=False force=True hostsExcluded=13" 40
        open_stall "$label" || { stop_sess "$label"; true; }
        case_cmd "$label soup" "press:只喝汤" "night stall soup: heal=17 now=139/139 gold \\+20" 90
        case_cmd "$label flags" "t:runflags" "t:runflags raw=577 .*nightstall=True nightEligible=False" 30
        line=$(last_line "$CASE_OUT")
        check_has "$label old seen kept" "$line" "seen=True"
        check_has "$label old late kept" "$line" "late=True"
        case_cmd "$label page" "t:event" "t:event host=RoundTeaParty .*finished=True desc=回复生命 0（139→139）；" 40
        case_cmd "$label done" "t:nightstall" "t:nightstall title=夜宵摊 .*night=True .*force=False" 30
        # 真实 Save & Quit → Continue（复核 B8）：先 proceed 离开事件房到地图；地图入口语境下 t:forcesave 写盘
        # （3.3.113 注记：forcesave 仅适合非战斗/地图入口语义，不在事件房内使用）；再 savequit→主菜单→Continue。
        case_cmd "$label proceed" "proceed" "debug proceed invoked" 40
        sleep 3
        case_cmd "$label forcesave" "t:forcesave" "t:forcesave done status=RanToCompletion" 60
        case_cmd "$label savequit" "savequit" "savequit done status=RanToCompletion" 90
        stop_sess "$label-reload"
        start_sess "$label-reload" || { stop_sess "$label-reload"; true; }
        case_cmd "$label-reload continue" "press:continue" "room entered: (CombatRoom|EventRoom|MapRoom)" 300
        case_cmd "$label-reload probe" "t:runflags" "t:runflags raw=577 .*nightstall=True nightEligible=False" 40
        line=$(last_line "$CASE_OUT")
        check_has "$label-reload seen kept" "$line" "seen=True"
        check_has "$label-reload late kept" "$line" "late=True"
        case_cmd "$label-reload stall" "t:nightstall" "t:nightstall title=夜宵摊 options=3 keys=11/11 gate=True night=True act=[0-9]+ .*force=False" 40
        # 再进 RoundTeaParty 宿主：已置位 → 不被强制（真实事件，不是夜宵摊）
        case_cmd "$label-reload evm" "t:evm:RoundTeaParty" "event room ready host=RoundTeaParty force=False" 120
        case_cmd "$label-reload event" "t:event" "t:event host=RoundTeaParty title=" 40
        line=$(last_line "$CASE_OUT")
        check_not_has "$label-reload not stall title" "$line" "title=夜宵摊"
        check_not_has "$label-reload not stall options" "$line" "[加辣|赊账|只喝汤]"
        stop_sess "$label-reload"
    else fail "$label newprofile"; fi

    # B：--no-flags 更老档（无 ZhijiRunFlags 属性）→ act1 可触发；完成后 raw=512
    S="${PREFIX}noldB"; P="${PREFIX}-noldB-profile"; label="oldsave-noflags"
    record "== $label session=$S profile=$P"
    if new_profile "$P" --no-flags; then
        start_sess "$label" || { stop_sess "$label"; true; }
        case_cmd "$label continue" "press:continue" "room entered: CombatRoom" 420
        case_cmd "$label act1" "t:act:1" "t:act " 40
        case_cmd "$label stall" "t:nightstall" "t:nightstall title=夜宵摊 options=3 keys=11/11 gate=True night=False act=1 heart=False redheart=False redDone=False force=True" 40
        open_stall "$label" || { stop_sess "$label"; true; }
        case_cmd "$label soup" "press:只喝汤" "night stall soup: heal=17 now=139/139 gold \\+20" 90
        case_cmd "$label flags" "t:runflags" "t:runflags raw=512 .*nightstall=True nightEligible=False" 30
        stop_sess "$label"
    else fail "$label newprofile"; fi

    # C：act2 不触发（force=False/nightEligible=False），回 act1 可触发
    S="${PREFIX}noldC"; P="${PREFIX}-noldC-profile"; label="oldsave-act2"
    record "== $label session=$S profile=$P"
    if new_profile "$P" --flags 65; then
        start_sess "$label" || { stop_sess "$label"; true; }
        case_cmd "$label continue" "press:continue" "room entered: CombatRoom" 420
        case_cmd "$label act2" "t:act:2" "t:act " 40
        case_cmd "$label probe" "t:runflags" "t:runflags raw=65 .*nightstall=False nightEligible=False" 30
        case_cmd "$label stall" "t:nightstall" "t:nightstall title=夜宵摊 options=3 keys=11/11 gate=True night=False act=2 heart=False redheart=False redDone=False force=False" 40
        case_cmd "$label evm2" "t:evm:RoundTeaParty" "event room ready host=RoundTeaParty force=False" 120
        case_cmd "$label act1" "t:act:1" "t:act " 40
        case_cmd "$label probe1" "t:runflags" "t:runflags raw=65 .*nightstall=False nightEligible=True" 30
        case_cmd "$label stall1" "t:nightstall" "t:nightstall title=夜宵摊 .*force=True" 40
        stop_sess "$label"
    else fail "$label newprofile"; fi

    # D：持失控之心（act1）→ 排除；红神之心旧优先级保留（force=True + title=红神之心）
    S="${PREFIX}noldD"; P="${PREFIX}-noldD-profile"; label="oldsave-hasheart"
    record "== $label session=$S profile=$P"
    if new_profile "$P" --flags 1 --add-relic UNBOUND_HEART; then
        start_sess "$label" || { stop_sess "$label"; true; }
        case_cmd "$label continue" "press:continue" "room entered: CombatRoom" 420
        case_cmd "$label act1" "t:act:1" "t:act " 40
        case_cmd "$label probe" "t:runflags" "t:runflags raw=1 .*nightstall=False nightEligible=False .*hasUnboundHeart=True hasRedGodHeart=False" 30
        line=$(last_line "$CASE_OUT")
        check_has "$label redHeartEligible True" "$line" "redHeartEligible=True"
        case_cmd "$label stall" "t:nightstall" "t:nightstall title=夜宵摊 .*night=False .*act=1 heart=True redheart=False redDone=False force=False" 40
        case_cmd "$label evm" "t:evm:RoundTeaParty" "event room ready host=RoundTeaParty force=True" 120
        case_cmd "$label event" "t:event" "t:event host=RoundTeaParty title=红神之心 options=3" 60
        stop_sess "$label"
    else fail "$label newprofile"; fi

    # E：持红神之心 → 排除 NightStall；第三幕红神余宴旧优先级保留（force=True + title=红神余宴）
    S="${PREFIX}noldE"; P="${PREFIX}-noldE-profile"; label="oldsave-hasredheart"
    record "== $label session=$S profile=$P"
    if new_profile "$P" --flags 65 --add-relic RED_GOD_HEART; then
        start_sess "$label" || { stop_sess "$label"; true; }
        case_cmd "$label continue" "press:continue" "room entered: CombatRoom" 420
        case_cmd "$label act1" "t:act:1" "t:act " 40
        case_cmd "$label probe" "t:runflags" "t:runflags raw=65 .*nightstall=False nightEligible=False .*hasUnboundHeart=False hasRedGodHeart=True" 30
        case_cmd "$label stall" "t:nightstall" "t:nightstall title=夜宵摊 .*redheart=True .*force=False" 40
        case_cmd "$label act2" "t:act:2" "t:act " 40
        case_cmd "$label probe2" "t:runflags" "t:runflags raw=65 .*nightstall=False nightEligible=False .*hasRedGodHeart=True" 30
        case_cmd "$label evm" "t:evm:RoundTeaParty" "event room ready host=RoundTeaParty force=True" 120
        case_cmd "$label event" "t:event" "t:event host=RoundTeaParty title=红神余宴 options=" 60
        stop_sess "$label"
    else fail "$label newprofile"; fi

    # F：RedHeartDone 位（旧档 flags=67）→ 排除
    S="${PREFIX}noldF"; P="${PREFIX}-noldF-profile"; label="oldsave-reddone"
    record "== $label session=$S profile=$P"
    if new_profile "$P" --flags 67; then
        start_sess "$label" || { stop_sess "$label"; true; }
        case_cmd "$label continue" "press:continue" "room entered: CombatRoom" 420
        case_cmd "$label act1" "t:act:1" "t:act " 40
        case_cmd "$label probe" "t:runflags" "t:runflags raw=67 .*nightstall=False nightEligible=False" 30
        case_cmd "$label stall" "t:nightstall" "t:nightstall title=夜宵摊 .*night=False .*redDone=True force=False" 40
        stop_sess "$label"
    else fail "$label newprofile"; fi
}

if want gate; then scenario_gate; fi
if want soup; then scenario_soup; fi
if want souplow; then scenario_souplow; fi
if want spicy; then scenario_spicy; fi
if want maxhpafter; then scenario_maxhpafter; fi
if want lowhp; then scenario_lowhp; fi
if want credit; then scenario_credit; scenario_creditfail; fi
if want gold; then scenario_gold; fi
if want hosts; then scenario_hosts; fi
if want oldsave; then scenario_oldsave; fi

record "v2-nightstall RESULT: $( [ "$FAIL" = "0" ] && echo PASS || echo FAIL ) checks=$CHECKS fail=$FAIL evidence=$EVIDENCE"
exit "$FAIL"
