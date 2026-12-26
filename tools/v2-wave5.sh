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
#   events      （3.3.104）9 处事件 Obtain 失败注入：注入失败→不扣 MaxHp/金币、遗物不入包、
#               选项恢复可重试；重按成功→扣费、遗物入包（红利：t:failobtain:<ID> 覆盖全部 9 处）。
#   oldsave     （3.3.104/3.3.106）旧档迁移安全版：旧档（无新位）不清位/不可重领；新位=1 且缺遗物可恢复；
#               成功晚签/领受红心置位、熄火/剖胸/关门不置位；HatchLateSigned/RedHeartAccepted 测试；
#               3.3.106 增红心/晚签失败注入、B/E 修复后重进事件、新位 save/reload、t:hatchlate reset signed。
#   stage       （3.3.106 第六波 P1）CrimsonStage 回合末自损每回合只触发一次：139→(endturn)
#               -4 +红神回复3 +高跷1 → 仍 139；并断言日志 `endturn cleanup skipped duplicate turn=`。
#   diner       （3.3.106 第六波 P2 #2）Dark Diner EAT 失败注入：不换牌/不加金/不置 GoldShroud/不 Finish，
#               恢复初始选项；重试成功 → 发 GoldenShroud + 商店页 options=2。
#   dinerfail   （3.3.106 第六波 P2 #2）Diner 吃饭成功但 ShowShop 的 RestoreOptions 被注入失败 →
#               ForceFinish(SHOP_FINISH)，事件 options=0 finished=True（无按钮软锁），遗物已发。
#   failrestore （3.3.106 第六波 P2 #5）t:failrestore 注入 RestoreOptions 失败 → RestoreOrFinish 回退
#               ForceFinish（无按钮软锁）：事件 options=0 finished=True，且未发遗物/未排队饥饿。
#   evsig       （3.3.106 第六波 P2 #3）t:evsig：SetEventFinished/SetEventState 精确唯一（matches=1）。
#
# 用法（仓库根）：
#   tools/v2-wave5.sh [--base r35reg-profile] [--prefix w5] [--only harvest,failobtain,ui,rare,events,oldsave,stage,extraturn,failmaxhp,prehold,diner,dinerfail,failrestore,evsig]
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
ONLY="harvest,failobtain,ui,rare,events,oldsave,stage,extraturn,failmaxhp,prehold,diner,dinerfail,failrestore,evsig"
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


rf_field() { # runflags-line field
    printf '%s\n' "$1" | sed -nE "s/.*[[:space:]]$2=([^[:space:]]+).*/\1/p" | tail -n 1
}
check_eq() { # name actual expected
    if [ "$2" = "$3" ]; then pass "$1"; else fail "$1 (got '$2' want '$3')"; fi
}
hp_max() { printf '%s' "$1" | sed -nE 's#^[0-9]+/([0-9]+)$#\1#p'; }
ceil_pct() { # value percent
    echo $(( ($1 * $2 + 99) / 100 ))
}

clean_profile() { # [extra oldsave args...] 只保留 FleshStilts（与 wave7/wave6 同口径）
    python3 "$ROOT/tools/oldsave.py" --testenv "$TESTENV" --base "$BASE" --name "$P" --force \
        --remove-relic CRIMSON_CRADLE --remove-relic SATED_STOMACH --remove-relic SHADOW_CLOAK \
        --remove-relic BLOOD_HOURGLASS --remove-relic BLACK_NAPKIN --remove-relic DINNER_BELL \
        --remove-relic MEAT_ON_THE_BONE "$@" >> "$REPORT" 2>&1
}
php_of() { printf '%s\n' "$1" | grep -oE "php=[0-9]+/" | head -n 1 | cut -d= -f2 | cut -d/ -f1; }
count_relic() { printf '%s\n' "$2" | grep -oF "$1" | wc -l | tr -d ' '; }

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


scenario_events() {
    # key|open-cmd|host|title|options|option-title|failKey|abort-pattern|success-pattern|relic|fee|relic-present
    local sites=(
        "redcradle|cradle|TabletOfTruth|红神的摇篮|4|躺进摇篮|CRIMSON_CRADLE|red cradle lie aborted|red cradle obtain ok=True count=3|CRIMSON_CRADLE|none|yes"
        "redchurch|church|DollRoom|红神教会|4|献上鲜血|STIGMATA|red church offer aborted|red church obtain ok=True count=1|STIGMATA|maxhp10|no"
        "vilemarket|market|SlipperyBridge|卑贱交易所|3|用血换王冠|VILE_CROWN|vile market pledge aborted|vile market obtain ok=True count=1|VILE_CROWN|maxhp10|no"
        "afterimage|crossroad|ThisOrThat|残影岔路|3|买下右影的铃|AFTERIMAGE_CHIME|afterimage fork buy aborted|afterimage fork obtain ok=True|AFTERIMAGE_CHIME|gold45|no"
        "giftsample|gift|SunkenStatue|血之馈赠|3|抽取血样|BLEED_BOARD|blood gift sample aborted|blood gift obtain ok=True count=1|BLEED_BOARD|none|no"
        "giftwear|gift|SunkenStatue|血之馈赠|3|披上寿衣|GOLDEN_SHROUD|blood gift wear aborted|blood gift obtain ok=True count=1|GOLDEN_SHROUD|maxhp15|no"
        "councilwar|council|RanwidTheElder|战备会议|4|签战纹章|WAR_SIGIL|war council war aborted|war council war obtain ok=True count=1|WAR_SIGIL|maxhp5|no"
        "councilguard|council|RanwidTheElder|战备会议|4|签守纹章|GUARD_SIGIL|war council guard aborted|war council guard obtain ok=True count=1|GUARD_SIGIL|maxhp5|no"
        "councilbalance|council|RanwidTheElder|战备会议|4|签均纹章|BALANCE_SIGIL|war council balance aborted|war council balance obtain ok=True count=1|BALANCE_SIGIL|maxhp5|no"
    )
    local spec key cmd host title opts option failKey abortPat okPat relic fee present label line preRaw preGold preHp preMax postRaw postGold postHp postMax loss relicLine
    for spec in "${sites[@]}"; do
        IFS='|' read -r key cmd host title opts option failKey abortPat okPat relic fee present <<< "$spec"
        S="${PREFIX}ev${key}"
        P="${PREFIX}-ev-${key}-profile"
        label="events-$key"
        record "== $label session=$S profile=$P"
        # flags=65（HatchSeen+HatchLateDone，无 heart）：Hatch 不劫持（seen）、HatchLate 不劫持（late），
        # 首幕 9 个自建事件才会各自出现（flags=0 会被 Hatch 劫持、flags=1 会被迁移补 refused 后被 HatchLate 劫持）。
        if ! new_profile --flags 65; then fail "$label newprofile"; continue; fi
        start_sess "$label" || { stop_sess "$label"; continue; }
        case_cmd "$label continue" "press:continue" "room entered: CombatRoom" 180 || { stop_sess "$label"; continue; }
        case_cmd "$label open" "$cmd" "$cmd room ok=True" 90
        sleep 2
        case_cmd "$label event" "t:event" "t:event host=$host title=$title options=$opts " 60
        check_has "$label event open finished=False" "$(last_line "$CASE_OUT")" "finished=False"
        case_cmd "$label pre" "t:runflags" "t:runflags raw=" 30
        line=$(last_line "$CASE_OUT")
        preRaw=$(rf_field "$line" raw); preGold=$(rf_field "$line" gold); preHp=$(rf_field "$line" hp); preMax=$(hp_max "$preHp")
        if [ "$present" = "no" ]; then
            case_cmd "$label relics pre" "relics" "relics: " 30
            check_not_has "$label no $relic before" "$(last_line "$CASE_OUT")" "$relic"
        fi
        case_cmd "$label inject" "t:failobtain:$failKey" "t:failobtain key=$failKey" 30
        case_cmd "$label abort" "press:$option" "$abortPat" 60
        sleep 2
        case_cmd "$label event after abort" "t:event" "t:event host=$host title=$title options=$opts .*finished=False" 30
        case_cmd "$label post-fail" "t:runflags" "t:runflags raw=" 30
        line=$(last_line "$CASE_OUT")
        check_eq "$label fail raw unchanged" "$(rf_field "$line" raw)" "$preRaw"
        check_eq "$label fail gold unchanged" "$(rf_field "$line" gold)" "$preGold"
        check_eq "$label fail hp unchanged" "$(rf_field "$line" hp)" "$preHp"
        case_cmd "$label relics after fail" "relics" "relics: " 30
        relicLine=$(last_line "$CASE_OUT")
        if [ "$present" = "no" ]; then
            check_not_has "$label no $relic after fail" "$relicLine" "$relic"
        fi
        case_cmd "$label retry" "press:$option" "$okPat" 60
        sleep 1
        # 结算后事件 finished=True、选项清空（options=0），标题仍保留。
        case_cmd "$label event after retry" "t:event" "t:event host=$host title=$title options=0 .*finished=True" 30
        case_cmd "$label post-ok" "t:runflags" "t:runflags raw=" 30
        line=$(last_line "$CASE_OUT")
        postRaw=$(rf_field "$line" raw); postGold=$(rf_field "$line" gold); postHp=$(rf_field "$line" hp); postMax=$(hp_max "$postHp")
        check_eq "$label ok raw unchanged" "$postRaw" "$preRaw"
        if [ "$present" = "no" ]; then
            case_cmd "$label relics after ok" "relics" "relics: " 30
            check_has "$label has $relic after ok" "$(last_line "$CASE_OUT")" "$relic"
        fi
        case "$fee" in
            none)
                check_eq "$label fee none gold" "$postGold" "$preGold"
                check_eq "$label fee none maxhp" "$postMax" "$preMax"
                ;;
            gold45)
                check_eq "$label fee gold-45" "$postGold" "$((preGold - 45))"
                check_eq "$label fee gold45 maxhp unchanged" "$postMax" "$preMax"
                ;;
            maxhp10|maxhp15|maxhp5)
                local pct
                case "$fee" in maxhp10) pct=10 ;; maxhp15) pct=15 ;; maxhp5) pct=5 ;; esac
                loss=$(ceil_pct "$preMax" "$pct")
                check_eq "$label fee $fee maxhp" "$postMax" "$((preMax - loss))"
                check_eq "$label fee $fee gold unchanged" "$postGold" "$preGold"
                ;;
        esac
        if [ "$key" = "redcradle" ]; then
            if grep -qF "red cradle: lie, next combat hunger +30" "$(glog)" 2>/dev/null; then
                pass "$label next hunger"
            else
                fail "$label next hunger (missing log)"
            fi
        fi
        printf '%s\n' "$(tail -n 80 "$(glog)" 2>/dev/null)" > "$EVIDENCE/$label/excerpt.txt" 2>/dev/null || true
        stop_sess "$label"
    done
}

scenario_oldsave() {
    local label line mig preHp preMax postMax loss probe
    # A：旧档 HatchLateDone=1（无新位）无失控之心 → 保留、不重领（不补 refused/不清位）
    S="${PREFIX}olA"; P="${PREFIX}-ol-old-late-profile"; label="oldsave-old-late"
    record "== $label session=$S profile=$P (flags=65 seen+late, 无新位)"
    if new_profile --flags 65; then
        start_sess "$label" || { stop_sess "$label"; true; }
        case_cmd "$label continue" "press:continue" "room entered: CombatRoom" 180
        sleep 1
        mig=$(grep -F 'legacy migrate done' "$(glog)" | tail -n 1)
        check_has "$label migrate backfill=0" "$mig" "backfill=0"
        check_has "$label migrate lateRepair=0" "$mig" "lateRepair=0"
        check_has "$label migrate heartRepair=0" "$mig" "heartRepair=0"
        case_cmd "$label probe" "t:runflags" "t:runflags raw=" 30
        line=$(last_line "$CASE_OUT")
        check_re "$label raw=65" "$line" ' raw=65 '
        check_re "$label seen=True" "$line" ' seen=True '
        check_re "$label late=True" "$line" ' late=True '
        check_re "$label lateSigned=False" "$line" ' lateSigned=False '
        check_re "$label refused=False" "$line" ' refused=False '
        check_re "$label lateEligible=False" "$line" ' lateEligible=False '
        case_cmd "$label hatchlate" "t:hatchlate" "t:hatchlate title=" 30
        # gate 是纯函数校验（恒 True）；真实“这场能不能出晚签”看 force。
        check_has "$label t:hatchlate force=False" "$(last_line "$CASE_OUT")" "force=False"
        stop_sess "$label"
    else fail "$label newprofile"; fi

    # B：新位损坏档 HatchLateDone+Signed=1 但无失控之心 → 清位 + 补 refused，可本幕重签
    S="${PREFIX}olB"; P="${PREFIX}-ol-new-late-profile"; label="oldsave-new-late"
    record "== $label session=$S profile=$P (flags=193 seen+late+lateSigned, 无 heart)"
    if new_profile --flags 193; then
        start_sess "$label" || { stop_sess "$label"; true; }
        case_cmd "$label continue" "press:continue" "room entered: CombatRoom" 180
        sleep 1
        mig=$(grep -F 'legacy migrate done' "$(glog)" | tail -n 1)
        check_has "$label migrate lateRepair=1" "$mig" "lateRepair=1"
        check_has "$label migrate backfill=1" "$mig" "backfill=1"
        case_cmd "$label probe" "t:runflags" "t:runflags raw=" 30
        line=$(last_line "$CASE_OUT")
        check_re "$label raw=33" "$line" ' raw=33 '
        check_re "$label late=False" "$line" ' late=False '
        check_re "$label lateSigned=False" "$line" ' lateSigned=False '
        check_re "$label refused=True" "$line" ' refused=True '
        check_re "$label lateEligible=True" "$line" ' lateEligible=True '
        check_re "$label no heart" "$line" ' hasUnboundHeart=False '
        case_cmd "$label hatchlate" "t:hatchlate" "t:hatchlate title=" 30
        check_has "$label t:hatchlate force=True" "$(last_line "$CASE_OUT")" "force=True"
        # B/E 修复后必须真的能重进事件（不只 flag 可领）
        case_cmd "$label hatch" "hatch" "hatch room ok=True" 90
        sleep 2
        case_cmd "$label event" "t:event" "t:event host=Reflections title=孵化·余温 options=2 " 60
        case_cmd "$label accept" "press:把手按回去" "hatchlate accepted:" 60
        sleep 1
        case_cmd "$label post" "t:runflags" "t:runflags raw=" 30
        line=$(last_line "$CASE_OUT")
        check_re "$label retry lateSigned=True" "$line" ' lateSigned=True '
        check_re "$label retry hasUnboundHeart=True" "$line" ' hasUnboundHeart=True '
        stop_sess "$label"
    else fail "$label newprofile"; fi

    # C：正常熄火（late+refused，无新位）→ 迁移不清位，late=True lateSigned=False，不可重领
    S="${PREFIX}olC"; P="${PREFIX}-ol-exit-profile"; label="oldsave-extinguish"
    record "== $label session=$S profile=$P (flags=97 seen+refused+late)"
    if new_profile --flags 97; then
        start_sess "$label" || { stop_sess "$label"; true; }
        case_cmd "$label continue" "press:continue" "room entered: CombatRoom" 180
        sleep 1
        mig=$(grep -F 'legacy migrate done' "$(glog)" | tail -n 1)
        check_has "$label migrate backfill=0" "$mig" "backfill=0"
        check_has "$label migrate lateRepair=0" "$mig" "lateRepair=0"
        case_cmd "$label probe" "t:runflags" "t:runflags raw=" 30
        line=$(last_line "$CASE_OUT")
        check_re "$label raw=97" "$line" ' raw=97 '
        check_re "$label late=True" "$line" ' late=True '
        check_re "$label lateSigned=False" "$line" ' lateSigned=False '
        check_re "$label lateEligible=False" "$line" ' lateEligible=False '
        stop_sess "$label"
    else fail "$label newprofile"; fi

    # D：旧档 RedHeartDone=1（无新位）+ 失控之心 → 保留、act2 不可重领
    S="${PREFIX}olD"; P="${PREFIX}-ol-old-heart-profile"; label="oldsave-old-heart"
    record "== $label session=$S profile=$P (flags=3 + UNBOUND_HEART)"
    if new_profile --flags 3 --add-relic UNBOUND_HEART; then
        start_sess "$label" || { stop_sess "$label"; true; }
        case_cmd "$label continue" "press:continue" "room entered: CombatRoom" 180
        sleep 1
        mig=$(grep -F 'legacy migrate done' "$(glog)" | tail -n 1)
        check_has "$label migrate heartRepair=0" "$mig" "heartRepair=0"
        check_has "$label migrate lateRepair=0" "$mig" "lateRepair=0"
        case_cmd "$label act" "t:act:1" "t:act " 30
        case_cmd "$label probe" "t:runflags" "t:runflags raw=" 30
        line=$(last_line "$CASE_OUT")
        check_re "$label raw=3" "$line" ' raw=3 '
        check_re "$label redheart=True" "$line" ' redheart=True '
        check_re "$label redAccepted=False" "$line" ' redAccepted=False '
        check_re "$label hasUnboundHeart=True" "$line" ' hasUnboundHeart=True '
        check_re "$label redHeartEligible=False" "$line" ' redHeartEligible=False '
        stop_sess "$label"
    else fail "$label newprofile"; fi

    # E：新位损坏档 RedHeartDone+Accepted=1 但无红神之心 → 清位，act2 可重领
    S="${PREFIX}olE"; P="${PREFIX}-ol-new-heart-profile"; label="oldsave-new-heart"
    record "== $label session=$S profile=$P (flags=259 + UNBOUND_HEART)"
    if new_profile --flags 259 --add-relic UNBOUND_HEART; then
        start_sess "$label" || { stop_sess "$label"; true; }
        case_cmd "$label continue" "press:continue" "room entered: CombatRoom" 180
        sleep 1
        mig=$(grep -F 'legacy migrate done' "$(glog)" | tail -n 1)
        check_has "$label migrate heartRepair=1" "$mig" "heartRepair=1"
        case_cmd "$label act" "t:act:1" "t:act " 30
        case_cmd "$label probe" "t:runflags" "t:runflags raw=" 30
        line=$(last_line "$CASE_OUT")
        check_re "$label raw=1" "$line" ' raw=1 '
        check_re "$label redheart=False" "$line" ' redheart=False '
        check_re "$label redAccepted=False" "$line" ' redAccepted=False '
        check_re "$label hasUnboundHeart=True" "$line" ' hasUnboundHeart=True '
        check_re "$label redHeartEligible=True" "$line" ' redHeartEligible=True '
        case_cmd "$label pre" "t:runflags" "t:runflags raw=" 30
        line=$(last_line "$CASE_OUT"); preHp=$(rf_field "$line" hp); preMax=$(hp_max "$preHp")
        case_cmd "$label redheart" "redheart" "red heart room ok=True" 90
        sleep 2
        case_cmd "$label event" "t:event" "t:event host=DenseVegetation title=红神之心 options=3 " 60
        case_cmd "$label accept" "press:接过心脏" "red heart accepted" 60
        sleep 1
        case_cmd "$label post" "t:runflags" "t:runflags raw=" 30
        line=$(last_line "$CASE_OUT")
        check_re "$label retry redheart=True" "$line" ' redheart=True '
        check_re "$label retry redAccepted=True" "$line" ' redAccepted=True '
        check_re "$label retry hasRedGodHeart=True" "$line" ' hasRedGodHeart=True '
        loss=$(ceil_pct "$preMax" 10)
        check_eq "$label retry maxhp -10%" "$(hp_max "$(rf_field "$line" hp)")" "$((preMax - loss))"
        stop_sess "$label"
    else fail "$label newprofile"; fi

    # RF：红神之心获物失败 → 不扣 MaxHp、不置位、恢复选项可重试；重试成功
    S="${PREFIX}olRF"; P="${PREFIX}-ol-heart-fail-profile"; label="oldsave-heart-fail"
    record "== $label session=$S profile=$P (flags=1 + UNBOUND_HEART, failobtain RED_GOD_HEART)"
    if new_profile --flags 1 --add-relic UNBOUND_HEART; then
        start_sess "$label" || { stop_sess "$label"; true; }
        case_cmd "$label continue" "press:continue" "room entered: CombatRoom" 180
        case_cmd "$label pre" "t:runflags" "t:runflags raw=" 30
        line=$(last_line "$CASE_OUT"); preHp=$(rf_field "$line" hp); preMax=$(hp_max "$preHp")
        case_cmd "$label redheart" "redheart" "red heart room ok=True" 90
        sleep 2
        case_cmd "$label event" "t:event" "t:event host=DenseVegetation title=红神之心 options=3 " 60
        case_cmd "$label inject" "t:failobtain:RED_GOD_HEART" "t:failobtain key=RED_GOD_HEART" 30
        case_cmd "$label abort" "press:接过心脏" "red heart accept aborted: obtain failed, restoring options for retry" 60
        sleep 2
        case_cmd "$label event after abort" "t:event" "t:event host=DenseVegetation title=红神之心 options=3 .*finished=False" 30
        case_cmd "$label post-fail" "t:runflags" "t:runflags raw=" 30
        line=$(last_line "$CASE_OUT")
        check_re "$label fail redheart=False" "$line" ' redheart=False '
        check_re "$label fail redAccepted=False" "$line" ' redAccepted=False '
        check_re "$label fail hasRedGodHeart=False" "$line" ' hasRedGodHeart=False '
        check_eq "$label fail hp unchanged" "$(rf_field "$line" hp)" "$preHp"
        case_cmd "$label retry" "press:接过心脏" "red heart accepted" 60
        sleep 1
        case_cmd "$label post-ok" "t:runflags" "t:runflags raw=" 30
        line=$(last_line "$CASE_OUT")
        check_re "$label ok redheart=True" "$line" ' redheart=True '
        check_re "$label ok redAccepted=True" "$line" ' redAccepted=True '
        loss=$(ceil_pct "$preMax" 10)
        check_eq "$label ok maxhp -10%" "$(hp_max "$(rf_field "$line" hp)")" "$((preMax - loss))"
        stop_sess "$label"
    else fail "$label newprofile"; fi

    # LF：晚签获物失败 → 不置位、恢复选项可重试；重试成功置位
    S="${PREFIX}olLF"; P="${PREFIX}-ol-late-fail-profile"; label="oldsave-late-fail"
    record "== $label session=$S profile=$P (flags=33, failobtain UNBOUND_HEART)"
    if new_profile --flags 33; then
        start_sess "$label" || { stop_sess "$label"; true; }
        case_cmd "$label continue" "press:continue" "room entered: CombatRoom" 180
        case_cmd "$label hatch" "hatch" "hatch room ok=True" 90
        sleep 2
        case_cmd "$label event" "t:event" "t:event host=Reflections title=孵化·余温 options=2 " 60
        case_cmd "$label inject" "t:failobtain:UNBOUND_HEART" "t:failobtain key=UNBOUND_HEART" 30
        case_cmd "$label abort" "press:把手按回去" "hatchlate accept aborted: heart obtain failed, restoring options for retry" 60
        sleep 2
        case_cmd "$label event after abort" "t:event" "t:event host=Reflections title=孵化·余温 options=2 .*finished=False" 30
        case_cmd "$label post-fail" "t:runflags" "t:runflags raw=" 30
        line=$(last_line "$CASE_OUT")
        check_re "$label fail late=False" "$line" ' late=False '
        check_re "$label fail lateSigned=False" "$line" ' lateSigned=False '
        check_re "$label fail no heart" "$line" ' hasUnboundHeart=False '
        case_cmd "$label retry" "press:把手按回去" "hatchlate accepted:" 60
        sleep 1
        case_cmd "$label post-ok" "t:runflags" "t:runflags raw=" 30
        line=$(last_line "$CASE_OUT")
        check_re "$label ok late=True" "$line" ' late=True '
        check_re "$label ok lateSigned=True" "$line" ' lateSigned=True '
        check_re "$label ok hasUnboundHeart=True" "$line" ' hasUnboundHeart=True '
        stop_sess "$label"
    else fail "$label newprofile"; fi

    # F：成功领受红心 → RedHeartDone + RedHeartAccepted + 红神之心 + 扣 10% MaxHp
    S="${PREFIX}olF"; P="${PREFIX}-ol-accept-heart-profile"; label="oldsave-accept-heart"
    record "== $label session=$S profile=$P (flags=1 + UNBOUND_HEART, 按 接过心脏)"
    if new_profile --flags 1 --add-relic UNBOUND_HEART; then
        start_sess "$label" || { stop_sess "$label"; true; }
        case_cmd "$label continue" "press:continue" "room entered: CombatRoom" 180
        case_cmd "$label pre" "t:runflags" "t:runflags raw=" 30
        line=$(last_line "$CASE_OUT"); preHp=$(rf_field "$line" hp); preMax=$(hp_max "$preHp")
        case_cmd "$label redheart" "redheart" "red heart room ok=True" 90
        sleep 2
        case_cmd "$label event" "t:event" "t:event host=DenseVegetation title=红神之心 options=3 " 60
        case_cmd "$label accept" "press:接过心脏" "red heart accepted" 60
        sleep 1
        case_cmd "$label probe" "t:runflags" "t:runflags raw=" 30
        line=$(last_line "$CASE_OUT")
        check_re "$label redheart=True" "$line" ' redheart=True '
        check_re "$label redAccepted=True" "$line" ' redAccepted=True '
        check_re "$label hasRedGodHeart=True" "$line" ' hasRedGodHeart=True '
        check_re "$label redHeartEligible=False" "$line" ' redHeartEligible=False '
        case_cmd "$label event finished" "t:event" "t:event host=DenseVegetation title=红神之心 options=0 .*finished=True" 30
        loss=$(ceil_pct "$preMax" 10)
        check_eq "$label maxhp -10%" "$(hp_max "$(rf_field "$line" hp)")" "$((preMax - loss))"
        # 新位落盘 + 重载：RedHeartDone/RedHeartAccepted 保留、迁移不误清
        case_cmd "$label forcesave" "t:forcesave" "t:forcesave done status=RanToCompletion" 60
        case_cmd "$label savequit" "savequit" "savequit done status=RanToCompletion" 90
        stop_sess "$label"
        # 重启同一隔离 profile：读档后迁移再跑一次，RedHeartDone/RedHeartAccepted 必须保留。
        start_sess "$label-reload" || { stop_sess "$label-reload"; true; }
        case_cmd "$label-reload continue" "press:continue" "room entered: (CombatRoom|EventRoom|MapRoom)" 180
        sleep 2
        case_cmd "$label-reload probe" "t:runflags" "t:runflags raw=" 30
        line=$(last_line "$CASE_OUT")
        check_re "$label reload redheart=True" "$line" ' redheart=True '
        check_re "$label reload redAccepted=True" "$line" ' redAccepted=True '
        check_re "$label reload hasRedGodHeart=True" "$line" ' hasRedGodHeart=True '
        mig=$(grep -F 'legacy migrate done' "$(glog)" | tail -n 1)
        check_has "$label reload heartRepair=0" "$mig" "heartRepair=0"
        stop_sess "$label-reload"
    else fail "$label newprofile"; fi

    # G1/G2：剖胸/关门不置 RedHeartAccepted
    local gspec gtitle glogpat key
    for gspec in "open|剖开胸腔|red heart opened rib" "leave|关上门|red heart left"; do
        IFS='|' read -r key gtitle glogpat <<< "$gspec"
        S="${PREFIX}olG${key}"; P="${PREFIX}-ol-heart-${key}-profile"; label="oldsave-heart-$key"
        record "== $label session=$S profile=$P (flags=1 + UNBOUND_HEART, 按 $gtitle)"
        if new_profile --flags 1 --add-relic UNBOUND_HEART; then
            start_sess "$label" || { stop_sess "$label"; true; }
            case_cmd "$label continue" "press:continue" "room entered: CombatRoom" 180
            case_cmd "$label redheart" "redheart" "red heart room ok=True" 90
            sleep 2
            case_cmd "$label accept" "press:$gtitle" "$glogpat" 60
            sleep 1
            case_cmd "$label probe" "t:runflags" "t:runflags raw=" 30
            line=$(last_line "$CASE_OUT")
            check_re "$label redheart=True" "$line" ' redheart=True '
            check_re "$label redAccepted=False" "$line" ' redAccepted=False '
            check_re "$label hasRedGodHeart=False" "$line" ' hasRedGodHeart=False '
            stop_sess "$label"
        else fail "$label newprofile"; fi
    done

    # H：成功晚签 → HatchLateDone + HatchLateSigned + UnboundHeart
    S="${PREFIX}olH"; P="${PREFIX}-ol-late-sign-profile"; label="oldsave-late-sign"
    record "== $label session=$S profile=$P (flags=33 seen+refused, 按 把手按回去)"
    if new_profile --flags 33; then
        start_sess "$label" || { stop_sess "$label"; true; }
        case_cmd "$label continue" "press:continue" "room entered: CombatRoom" 180
        case_cmd "$label hatch" "hatch" "hatch room ok=True" 90
        sleep 2
        case_cmd "$label event" "t:event" "t:event host=Reflections title=孵化·余温 options=2 " 60
        case_cmd "$label accept" "press:把手按回去" "hatchlate accepted:" 60
        sleep 1
        case_cmd "$label probe" "t:runflags" "t:runflags raw=" 30
        line=$(last_line "$CASE_OUT")
        check_re "$label late=True" "$line" ' late=True '
        check_re "$label lateSigned=True" "$line" ' lateSigned=True '
        check_re "$label hasUnboundHeart=True" "$line" ' hasUnboundHeart=True '
        check_re "$label lateEligible=False" "$line" ' lateEligible=False '
        case_cmd "$label forcesave" "t:forcesave" "t:forcesave done status=RanToCompletion" 60
        case_cmd "$label savequit" "savequit" "savequit done status=RanToCompletion" 90
        stop_sess "$label"
        # 重启同一隔离 profile：晚签 Done/Signed 与 UnboundHeart 必须保留，迁移不误清。
        start_sess "$label-reload" || { stop_sess "$label-reload"; true; }
        case_cmd "$label-reload continue" "press:continue" "room entered: (CombatRoom|EventRoom|MapRoom)" 180
        sleep 2
        case_cmd "$label-reload probe" "t:runflags" "t:runflags raw=" 30
        line=$(last_line "$CASE_OUT")
        check_re "$label reload late=True" "$line" ' late=True '
        check_re "$label reload lateSigned=True" "$line" ' lateSigned=True '
        check_re "$label reload hasUnboundHeart=True" "$line" ' hasUnboundHeart=True '
        mig=$(grep -F 'legacy migrate done' "$(glog)" | tail -n 1)
        check_has "$label reload lateRepair=0" "$mig" "lateRepair=0"
        # 第六波 P2 #6：debug reset/refuse 必须清 Signed（否则下次读档被迁移误判为新位损坏档）
        case_cmd "$label reset" "t:hatchlate:reset" "t:hatchlate reset " 30
        check_has "$label reset signed=False" "$(last_line "$CASE_OUT")" "signed=False"
        case_cmd "$label refuse" "t:hatchlate:refuse" "t:hatchlate refuse " 30
        check_has "$label refuse signed=False" "$(last_line "$CASE_OUT")" "signed=False"
        case_cmd "$label debug clear probe" "t:runflags" "t:runflags raw=" 30
        line=$(last_line "$CASE_OUT")
        check_re "$label debug late=False" "$line" ' late=False '
        check_re "$label debug lateSigned=False" "$line" ' lateSigned=False '
        stop_sess "$label-reload"
    else fail "$label newprofile"; fi

    # I：熄火 → HatchLateDone 置位但 HatchLateSigned 不置位
    S="${PREFIX}olI"; P="${PREFIX}-ol-late-exit-profile"; label="oldsave-late-extinguish"
    record "== $label session=$S profile=$P (flags=33 seen+refused, 按 把余温也熄了)"
    if new_profile --flags 33; then
        start_sess "$label" || { stop_sess "$label"; true; }
        case_cmd "$label continue" "press:continue" "room entered: CombatRoom" 180
        case_cmd "$label hatch" "hatch" "hatch room ok=True" 90
        sleep 2
        case_cmd "$label event" "t:event" "t:event host=Reflections title=孵化·余温 options=2 " 60
        case_cmd "$label exit" "press:把余温也熄了" "hatchlate extinguished:" 60
        sleep 1
        case_cmd "$label probe" "t:runflags" "t:runflags raw=" 30
        line=$(last_line "$CASE_OUT")
        check_re "$label late=True" "$line" ' late=True '
        check_re "$label lateSigned=False" "$line" ' lateSigned=False '
        check_re "$label no heart" "$line" ' hasUnboundHeart=False '
        stop_sess "$label"
    else fail "$label newprofile"; fi
}

scenario_stage() {
    local label="stage" line php0 php1
    S="${PREFIX}stage"; P="${PREFIX}-stage-profile"
    record "== $label session=$S profile=$P"
    if ! clean_profile; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    case_cmd "$label continue" "press:continue" "room entered: CombatRoom" 180 || { stop_sess "$label"; return; }
    settle_turn "$label"
    case_cmd "$label force" "t:forcedodge:on" "t:forcedodge force=True never=False" 30 || { stop_sess "$label"; return; }
    case_cmd "$label relic" "relic:crimson_stage" "debug relic CRIMSON_STAGE ok=True" 30 || { stop_sess "$label"; return; }
    sleep 1
    case_cmd "$label evolve" "evolve" "debug evolve form=RedGod " 30 || { stop_sess "$label"; return; }
    # 同一回合末钩子的 CrimsonCradle 效果（敌人流血≥10 → +5 搏动）也只能触发一次。
    case_cmd "$label cradle" "relic:crimson_cradle" "debug relic CRIMSON_CRADLE ok=True" 30 || { stop_sess "$label"; return; }
    case_cmd "$label bleed" "bleed:10" "debug bleed \+10 -> " 30 || { stop_sess "$label"; return; }
    case_cmd "$label state0" "state" "state form=RedGod " 30 || { stop_sess "$label"; return; }
    line=$(last_line "$CASE_OUT"); php0=$(php_of "$line")
    case_cmd "$label endturn" "endturn" "turn start sync" 90 || { stop_sess "$label"; return; }
    sleep 2
    if grep -qF 'dodge! chance=' "$(glog)" 2>/dev/null; then fail "$label stage damage was dodged (dodge! in log)"; else pass "$label stage damage not dodged"; fi
    case_cmd "$label state1" "state" "state form=" 30
    line=$(last_line "$CASE_OUT"); php1=$(php_of "$line")
    if grep -qF 'red god regen +3' "$(glog)" 2>/dev/null; then pass "$label red god regen +3"; else fail "$label red god regen +3 (missing log)"; fi
    if grep -qF 'relic heal +1' "$(glog)" 2>/dev/null; then pass "$label stilts heal +1"; else fail "$label stilts heal +1 (missing log)"; fi
    if grep -qF 'endturn cleanup skipped duplicate turn=' "$(glog)" 2>/dev/null; then pass "$label duplicate cleanup skipped"; else fail "$label duplicate cleanup skipped (missing log)"; fi
    cradleCount=$(grep -cF 'crimson cradle end-turn bleed total=' "$(glog)" 2>/dev/null || true)
    if [ "$cradleCount" = "1" ]; then pass "$label cradle pulse once (count=$cradleCount)"; else fail "$label cradle pulse once (count=$cradleCount, expect 1)"; fi
    if grep -qF 'crimson cradle end-turn bleed total=10 pulse+5' "$(glog)" 2>/dev/null; then pass "$label cradle total=10 pulse+5"; else fail "$label cradle total=10 pulse+5 (missing log)"; fi
    # 血色舞台每回合自损 4 只触发一次 → -4 + 红神回复 3 + 高跷 1 = 净 0（139→139）。
    if [ -n "$php0" ] && [ "$php0" = "$php1" ]; then pass "$label hp unchanged ($php0 -> $php1)"; else fail "$label hp ($php0 -> $php1, expect equal)"; fi
    case_cmd "$label off" "t:forcedodge:off" "t:forcedodge force=False never=False" 30
    stop_sess "$label"
}


scenario_extraturn() {
    local label="extraturn" line php0 php1 php2
    S="${PREFIX}xt"; P="${PREFIX}-extraturn-profile"
    record "== $label session=$S profile=$P (额外回合同 TurnNumber 的回合末守卫)"
    if ! clean_profile; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    case_cmd "$label continue" "press:continue" "room entered: CombatRoom" 180 || { stop_sess "$label"; return; }
    settle_turn "$label"
    case_cmd "$label force" "t:forcedodge:on" "t:forcedodge force=True never=False" 30 || { stop_sess "$label"; return; }
    case_cmd "$label relic" "relic:crimson_stage" "debug relic CRIMSON_STAGE ok=True" 30 || { stop_sess "$label"; return; }
    sleep 1
    case_cmd "$label evolve" "evolve" "debug evolve form=RedGod " 30 || { stop_sess "$label"; return; }
    # 先压到 100 HP，避免满血上限把 stage/regen 的净差吃掉，便于区分“额外回合末是否真的结算”。
    case_cmd "$label setph" "setph:100" "debug setph -> 100" 30 || { stop_sess "$label"; return; }
    case_cmd "$label vile" "vile:10" "debug vile \+10 now=10" 30 || { stop_sess "$label"; return; }
    case_cmd "$label state0" "state" "state form=RedGod " 30 || { stop_sess "$label"; return; }
    line=$(last_line "$CASE_OUT"); php0=$(php_of "$line")
    case_cmd "$label endturn1" "endturn" "vile thing: extra turn triggered \\(1/2\\)" 90 || { stop_sess "$label"; return; }
    sleep 3
    case_cmd "$label state1" "state" "state form=RedGod " 30 || { stop_sess "$label"; return; }
    line=$(last_line "$CASE_OUT"); php1=$(php_of "$line")
    # 正常回合末 stage -4 后进入额外回合：额外回合开始 red god +3/stilts +1 → 回到 100；
    # 若正常回合末被跳过则是 104。
    check_eq "$label normal end + extra start net 0" "$php1" "$php0"
    case_cmd "$label endturn2" "endturn" "turn start sync" 90 || { stop_sess "$label"; return; }
    sleep 2
    case_cmd "$label state2" "state" "state form=" 30 || { stop_sess "$label"; return; }
    line=$(last_line "$CASE_OUT"); php2=$(php_of "$line")
    # 额外回合末（TurnNumber 已递增）stage -4，下一正常回合开始 +4 → 100；若额外回合末被跳过则 104。
    check_eq "$label extra end stage -4 + next start net 0" "$php2" "$php0"
    if grep -qF 'endturn cleanup skipped duplicate turn=' "$(glog)" 2>/dev/null; then pass "$label duplicate skip still present"; else fail "$label duplicate skip still present"; fi
    stop_sess "$label"
}

scenario_failmaxhp() {
    local label line preHp preMax postHp postMax
    label="failmaxhp-heart"; S="${PREFIX}fmh"; P="${PREFIX}-fmh-profile"
    record "== $label session=$S profile=$P (flags=1 + UNBOUND_HEART, t:failmaxhp)"
    if new_profile --flags 1 --add-relic UNBOUND_HEART; then
        start_sess "$label" || { stop_sess "$label"; true; }
        case_cmd "$label continue" "press:continue" "room entered: CombatRoom" 180
        case_cmd "$label pre" "t:runflags" "t:runflags raw=" 30
        line=$(last_line "$CASE_OUT"); preHp=$(rf_field "$line" hp)
        case_cmd "$label redheart" "redheart" "red heart room ok=True" 90
        sleep 2
        case_cmd "$label inject" "t:failmaxhp" "t:failmaxhp armed" 30
        case_cmd "$label accept" "press:接过心脏" "red heart maxhp fail" 60
        sleep 1
        if grep -qF 'red heart accepted' "$(glog)" 2>/dev/null; then pass "$label accepted after local catch"; else fail "$label accepted after local catch"; fi
        case_cmd "$label event" "t:event" "t:event host=DenseVegetation title=红神之心 options=0 .*finished=True" 30
        case_cmd "$label post" "t:runflags" "t:runflags raw=" 30
        line=$(last_line "$CASE_OUT"); postHp=$(rf_field "$line" hp)
        check_eq "$label maxhp unchanged (injection)" "$postHp" "$preHp"
        check_re "$label redheart=True" "$line" ' redheart=True '
        check_re "$label redAccepted=True" "$line" ' redAccepted=True '
        check_re "$label hasRedGodHeart=True" "$line" ' hasRedGodHeart=True '
        stop_sess "$label"
    else fail "$label newprofile"; fi
    label="failmaxhp-wear"; S="${PREFIX}fmw"; P="${PREFIX}-fmw-profile"
    record "== $label session=$S profile=$P (flags=65, t:failmaxhp)"
    if new_profile --flags 65; then
        start_sess "$label" || { stop_sess "$label"; true; }
        case_cmd "$label continue" "press:continue" "room entered: CombatRoom" 180
        case_cmd "$label gift" "gift" "gift room ok=True" 90
        sleep 2
        case_cmd "$label event" "t:event" "t:event host=SunkenStatue title=血之馈赠 options=3 " 60
        case_cmd "$label pre" "t:runflags" "t:runflags raw=" 30
        line=$(last_line "$CASE_OUT"); preHp=$(rf_field "$line" hp)
        case_cmd "$label inject" "t:failmaxhp" "t:failmaxhp armed" 30
        case_cmd "$label wear" "press:披上寿衣" "blood gift wear maxhp fail" 60
        sleep 1
        if grep -qF 'blood gift wear maxhp fail' "$(glog)" 2>/dev/null; then pass "$label maxhp fail log"; else fail "$label maxhp fail log"; fi
        case_cmd "$label event finished" "t:event" "t:event host=SunkenStatue title=血之馈赠 options=0 .*finished=True" 30
        case_cmd "$label post" "t:runflags" "t:runflags raw=" 30
        line=$(last_line "$CASE_OUT"); postHp=$(rf_field "$line" hp)
        check_eq "$label maxhp unchanged after catch" "$postHp" "$preHp"
        check_re "$label goldShroud=True" "$line" ' goldShroud=True'
        case_cmd "$label relics" "relics" "relics: " 30
        check_has "$label shroud granted" "$(last_line "$CASE_OUT")" "GOLDEN_SHROUD"
        stop_sess "$label"
    else fail "$label newprofile"; fi
}

scenario_prehold() {
    local sites=(
        "diner|diner|WoodCarvings|阴暗饭馆|2|坐下吃饭|GOLDEN_SHROUD|diner obtain ok=True count=2|none"
        "redchurch|church|DollRoom|红神教会|4|献上鲜血|STIGMATA|red church obtain ok=True count=2|maxhp10"
        "vilemarket|market|SlipperyBridge|卑贱交易所|3|用血换王冠|VILE_CROWN|vile market obtain ok=True count=2|maxhp10"
        "giftsample|gift|SunkenStatue|血之馈赠|3|抽取血样|BLEED_BOARD|blood gift obtain ok=True count=2|none"
        "giftwear|gift|SunkenStatue|血之馈赠|3|披上寿衣|GOLDEN_SHROUD|blood gift obtain ok=True count=2|maxhp15"
        "councilwar|council|RanwidTheElder|战备会议|4|签战纹章|WAR_SIGIL|war council war obtain ok=True count=2|maxhp5"
        "councilguard|council|RanwidTheElder|战备会议|4|签守纹章|GUARD_SIGIL|war council guard obtain ok=True count=2|maxhp5"
        "councilbalance|council|RanwidTheElder|战备会议|4|签均纹章|BALANCE_SIGIL|war council balance obtain ok=True count=2|maxhp5"
    )
    local spec key cmd host title opts option relic okPat fee label line preHp preMax postHp postMax loss n openPat
    local filter="${PREHOLD_FILTER:-}"
    for spec in "${sites[@]}"; do
        IFS='|' read -r key cmd host title opts option relic okPat fee <<< "$spec"
        if [ -n "$filter" ] && [ "$key" != "$filter" ]; then continue; fi
        S="${PREFIX}ph$key"; P="${PREFIX}-ph-$key-profile"; label="prehold-$key"
        record "== $label session=$S profile=$P (--add-relic $relic)"
        if ! new_profile --flags 65 --add-relic "$relic"; then fail "$label newprofile"; continue; fi
        start_sess "$label" || { stop_sess "$label"; continue; }
        case_cmd "$label continue" "press:continue" "room entered: CombatRoom" 180 || { stop_sess "$label"; continue; }
        if [ "$key" = "diner" ]; then openPat="debug diner opened ok=True"; else openPat="$cmd room ok=True"; fi
        case_cmd "$label open" "$cmd" "$openPat" 90 || { stop_sess "$label"; continue; }
        sleep 2
        case_cmd "$label event" "t:event" "t:event host=$host title=$title options=$opts " 60 || { stop_sess "$label"; continue; }
        case_cmd "$label pre" "t:runflags" "t:runflags raw=" 30
        line=$(last_line "$CASE_OUT"); preHp=$(rf_field "$line" hp); preMax=$(hp_max "$preHp")
        case_cmd "$label choose" "press:$option" "$okPat" 60 || { stop_sess "$label"; continue; }
        sleep 1
        if [ "$key" = "diner" ]; then
            case_cmd "$label shop" "t:event" "t:event host=$host title=$title options=2 .*finished=False" 30
        else
            case_cmd "$label finished" "t:event" "t:event host=$host title=$title options=0 .*finished=True" 30
        fi
        case_cmd "$label post" "t:runflags" "t:runflags raw=" 30
        line=$(last_line "$CASE_OUT"); postHp=$(rf_field "$line" hp); postMax=$(hp_max "$postHp")
        case "$fee" in
            none) check_eq "$label fee none maxhp" "$postMax" "$preMax" ;;
            maxhp*)
                local pct; pct=${fee#maxhp}
                loss=$(ceil_pct "$preMax" "$pct")
                check_eq "$label fee $fee maxhp" "$postMax" "$((preMax - loss))"
                ;;
        esac
        case_cmd "$label relics" "relics" "relics: " 30
        n=$(count_relic "$relic" "$(last_line "$CASE_OUT")")
        if [ "$n" -ge 2 ]; then pass "$label duplicate granted ($relic x$n)"; else fail "$label duplicate granted ($relic x$n, expect>=2)"; fi
        stop_sess "$label"
    done
}


scenario_diner() {
    local label="diner" line preGold
    S="${PREFIX}diner"; P="${PREFIX}-diner-profile"
    record "== $label session=$S profile=$P"
    if ! new_profile --flags 65; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    case_cmd "$label continue" "press:continue" "room entered: CombatRoom" 180 || { stop_sess "$label"; return; }
    case_cmd "$label open" "diner" "debug diner opened ok=True" 90
    sleep 2
    case_cmd "$label event" "t:event" "t:event host=WoodCarvings title=阴暗饭馆 options=2 " 60
    check_has "$label event open finished=False" "$(last_line "$CASE_OUT")" "finished=False"
    case_cmd "$label pre" "t:runflags" "t:runflags raw=" 30
    line=$(last_line "$CASE_OUT"); preGold=$(rf_field "$line" gold)
    case_cmd "$label relics0" "relics" "relics: " 30
    check_not_has "$label no GOLDEN_SHROUD before" "$(last_line "$CASE_OUT")" "GOLDEN_SHROUD"
    case_cmd "$label inject" "t:failobtain:GOLDEN_SHROUD" "t:failobtain key=GOLDEN_SHROUD" 30
    case_cmd "$label abort" "press:坐下吃饭" "diner eat aborted: golden shroud obtain failed, restoring options for retry" 60
    sleep 2
    case_cmd "$label event after abort" "t:event" "t:event host=WoodCarvings title=阴暗饭馆 options=2 .*finished=False" 30
    case_cmd "$label post" "t:runflags" "t:runflags raw=" 30
    check_eq "$label fail gold unchanged" "$(rf_field "$(last_line "$CASE_OUT")" gold)" "$preGold"
    case_cmd "$label relics1" "relics" "relics: " 30
    check_not_has "$label no GOLDEN_SHROUD after fail" "$(last_line "$CASE_OUT")" "GOLDEN_SHROUD"
    case_cmd "$label retry" "press:坐下吃饭" "diner shop page options=2" 60
    sleep 1
    case_cmd "$label event shop" "t:event" "t:event host=WoodCarvings title=阴暗饭馆 options=2 .*finished=False" 30
    case_cmd "$label relics2" "relics" "relics: " 30
    check_has "$label has GOLDEN_SHROUD after ok" "$(last_line "$CASE_OUT")" "GOLDEN_SHROUD"
    if grep -qF 'diner: golden shroud obtained' "$(glog)" 2>/dev/null; then pass "$label diner shroud log"; else fail "$label diner shroud log"; fi
    if grep -qF 'diner: removed ' "$(glog)" 2>/dev/null; then pass "$label diner conversion log"; else fail "$label diner conversion log"; fi
    stop_sess "$label"
}

scenario_dinerfail() {
    local label="dinerfail"
    S="${PREFIX}df"; P="${PREFIX}-dinerfail-profile"
    record "== $label session=$S profile=$P (EAT 成功但 ShowShop RestoreOptions 注入失败)"
    if ! new_profile --flags 65; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    case_cmd "$label continue" "press:continue" "room entered: CombatRoom" 180 || { stop_sess "$label"; return; }
    case_cmd "$label open" "diner" "debug diner opened ok=True" 90 || { stop_sess "$label"; return; }
    sleep 2
    case_cmd "$label event" "t:event" "t:event host=WoodCarvings title=阴暗饭馆 options=2 " 60 || { stop_sess "$label"; return; }
    case_cmd "$label failrestore" "t:failrestore" "t:failrestore armed" 30 || { stop_sess "$label"; return; }
    case_cmd "$label eat" "press:坐下吃饭" "diner: shop page restore failed -> force finish" 60 || { stop_sess "$label"; return; }
    sleep 1
    case_cmd "$label event closed" "t:event" "t:event host=WoodCarvings title=阴暗饭馆 options=0 .*finished=True" 30
    case_cmd "$label relics" "relics" "relics: " 30
    check_has "$label shroud still granted" "$(last_line "$CASE_OUT")" "GOLDEN_SHROUD"
    if grep -qF 'restore options injected fail' "$(glog)" 2>/dev/null; then pass "$label restore injected fail log"; else fail "$label restore injected fail log"; fi
    stop_sess "$label"
}

scenario_failrestore() {
    local label="failrestore"
    S="${PREFIX}frs"; P="${PREFIX}-failrestore-profile"
    record "== $label session=$S profile=$P"
    if ! new_profile --flags 65; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    case_cmd "$label continue" "press:continue" "room entered: CombatRoom" 180 || { stop_sess "$label"; return; }
    case_cmd "$label open" "cradle" "cradle room ok=True" 90
    sleep 2
    case_cmd "$label event" "t:event" "t:event host=TabletOfTruth title=红神的摇篮 options=4 " 60
    case_cmd "$label inject" "t:failobtain:CRIMSON_CRADLE" "t:failobtain key=CRIMSON_CRADLE" 30
    case_cmd "$label failrestore" "t:failrestore" "t:failrestore armed" 30
    case_cmd "$label abort" "press:躺进摇篮" "red cradle lie aborted" 60
    sleep 2
    # RestoreOptions 被注入失败 → RestoreOrFinish 走 ForceFinish：选项清空、finished=True（初始页文案）。
    case_cmd "$label event closed" "t:event" "t:event host=TabletOfTruth title=红神的摇篮 options=0 .*finished=True" 30
    if grep -qF 'restore options failed -> force finish key=RED_CRADLE.pages.INITIAL.description' "$(glog)" 2>/dev/null; then pass "$label force finish fallback log"; else fail "$label force finish fallback log"; fi
    if grep -qF 'red cradle: lie, next combat hunger +30' "$(glog)" 2>/dev/null; then fail "$label hunger not queued after force finish"; else pass "$label hunger not queued after force finish"; fi
    stop_sess "$label"
}

scenario_evsig() {
    local label="evsig" line
    S="${PREFIX}sig"; P="${PREFIX}-sig-profile"
    record "== $label session=$S profile=$P"
    if ! new_profile --flags 65; then fail "$label newprofile"; return; fi
    start_sess "$label" || { stop_sess "$label"; return; }
    case_cmd "$label continue" "press:continue" "room entered: CombatRoom" 180 || { stop_sess "$label"; return; }
    case_cmd "$label sig" "t:evsig" "t:evsig " 30
    line=$(last_line "$CASE_OUT")
    check_has "$label precise unique signatures" "$line" "finish=SetEventFinished/1 finishMatches=1 state=SetEventState/2 stateMatches=1"
    check_has "$label overload probe" "$line" "overload=ok"
    stop_sess "$label"
}

want() { case ",$ONLY," in *",$1,"*) return 0 ;; *) return 1 ;; esac; }

record "# zhiji wave5 gates prefix=$PREFIX base=$BASE testenv=$TESTENV $(date '+%F %T')"
if want harvest; then scenario_harvest; fi
if want failobtain; then scenario_failobtain; fi
if want ui; then scenario_ui; fi
if want rare; then scenario_rare; fi
if want events; then scenario_events; fi
if want oldsave; then scenario_oldsave; fi
if want stage; then scenario_stage; fi
if want extraturn; then scenario_extraturn; fi
if want failmaxhp; then scenario_failmaxhp; fi
if want prehold; then scenario_prehold; fi
if want diner; then scenario_diner; fi
if want dinerfail; then scenario_dinerfail; fi
if want failrestore; then scenario_failrestore; fi
if want evsig; then scenario_evsig; fi

if [ "$FAIL" = "0" ]; then
    record "RESULT PASS checks=$CHECKS -> $REPORT"
    exit 0
fi
record "RESULT FAIL checks=$CHECKS -> $REPORT"
exit 1
