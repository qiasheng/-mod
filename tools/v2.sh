#!/usr/bin/env bash
# 吱咿 Zhiji —— V2 无头隔离测试辅助（可重复使用）
#
# 用法（环境变量 V2_SESSION=会话名 V2_PROFILE=存档目录名，默认 v2 / v2-profile）：
#   tools/v2.sh newprofile <base> [name]  复制 saves/<base> 为新的隔离存档（默认 saves/<name>）
#   tools/v2.sh start                     启动容器（带 mod、隔离存档），等待主菜单
#   tools/v2.sh cmd "<命令>" ["日志正则"] [超时秒]   写 zhiji_cmd 并等待匹配日志（默认超时 30s）
#   tools/v2.sh wait "<日志正则>" [超时秒] [文件]     等待日志出现匹配
#   tools/v2.sh log [行数]                查看 zhiji_log.txt 末尾
#   tools/v2.sh gamelog [行数]            查看容器 stdout game.log 末尾
#   tools/v2.sh shot [输出文件]           容器内截图（默认 testenv/shots/<session>-<时间>.png）
#   tools/v2.sh evidence <dir>            复制 zhiji_log/game.log/current_run.save 到证据目录
#   tools/v2.sh stop                     关闭并删除容器
#   tools/v2.sh status                   容器与日志状态
#   tools/v2.sh audit                    运行 tools/audit 反射/文案/卡图审计（V1，不进容器）
#   tools/v2.sh oldsave ...              合成/修改隔离存档（转调 tools/oldsave.py，见 --help）
#   tools/v2.sh regress-old [--base B] [--session S] [--flags N] [--report FILE]
#                                        旧档 flags 自动回归（转调 tools/oldsave-regress.sh）：
#                                        复制 base→no-flags 样本→再写回 flags→逐个 start/continue/断言/stop
#   tools/v2.sh regress-brace [--base B] [--session S] [--wait N] [--prepare-only]
#                                        O-80 旧档 CARD.BRACE 指纹门控回归（转调 tools/oldsave-brace-regress.sh）：
#                                        old（旧基础牌+BRACE→迁移）/ new（无旧基础牌+BRACE→保留原版）两样本
#   tools/v2.sh regress [报告文件]        在当前会话跑固定回归序列（poolsizes/descallall/state/desc/tips/
#                                        t:perf/t:mem/relics），每条按日志正则判定 PASS/FAIL 并写报告；
#                                        有 FAIL 时退出码非 0。默认报告 testenv/evidence/regress-<session>-<时间>.txt
#
# 约定的日志/命令路径（容器内隔离 HOME = saves/<profile>）：
#   <profile>/.local/share/SlayTheSpire2/zhiji_cmd
#   <profile>/.local/share/SlayTheSpire2/zhiji_log.txt
# 注意：容器内为软件渲染，启动/切场景较慢；根据日志证据轮询，不要靠固定 sleep。
set -uo pipefail

ROOT="${ZHIJI_ROOT:-/home/firefly/zhiji-project}"
TESTENV="${ZHIJI_TESTENV:-/home/firefly/zhiji-testenv}"
SESSION="${V2_SESSION:-v2}"
PROFILE_NAME="${V2_PROFILE:-$SESSION-profile}"
PROFILE="$TESTENV/saves/$PROFILE_NAME"
LOGDIR="$PROFILE/.local/share/SlayTheSpire2"
CMD="$LOGDIR/zhiji_cmd"
LOG="$LOGDIR/zhiji_log.txt"
GAMELOG="$TESTENV/runs/$SESSION/work/game.log"
DOTNET="${DOTNET:-/home/firefly/dotnet9/dotnet}"

die() { echo "v2: $*" >&2; exit 1; }

need_profile() {
    [ -d "$PROFILE" ] || die "存档目录不存在: $PROFILE（先 newprofile/start）"
    mkdir -p "$LOGDIR"
}

cmd_wait() {
    # $1 = pattern, $2 = timeout, $3 = file, $4 = skip_lines
    local pat="$1" timeout="${2:-30}" file="${3:-$LOG}" skip="${4:-0}"
    local i=0 newtext
    while [ "$i" -lt "$((timeout * 5))" ]; do
        [ -f "$file" ] || { sleep 0.2; i=$((i + 1)); continue; }
        # 用命令替换读取，避免 pipefail + grep -q 提前关闭管道导致误判超时
        newtext=$(tail -n "+$((skip + 1))" "$file" 2>/dev/null || true)
        if printf '%s\n' "$newtext" | grep -Eq -- "$pat"; then
            printf '%s\n' "$newtext" | grep -E -- "$pat" | tail -n 3
            return 0
        fi
        sleep 0.2
        i=$((i + 1))
    done
    echo "v2: TIMEOUT waiting /$pat/ in $file (last lines):" >&2
    tail -n 8 "$file" 2>/dev/null >&2 || true
    return 1
}

case "${1:-}" in
    newprofile)
        shift
        base="${1:?base profile name}"; name="${2:-$PROFILE_NAME}"
        [ -d "$TESTENV/saves/$base" ] || die "base profile missing: $TESTENV/saves/$base"
        rm -rf "$TESTENV/saves/$name"
        cp -a "$TESTENV/saves/$base" "$TESTENV/saves/$name"
        echo "v2: $TESTENV/saves/$base -> $TESTENV/saves/$name (V2_PROFILE=$name)"
        ;;
    start)
        need_profile
        mkdir -p "$TESTENV/runs"
        # 3.3.105：主菜单等待秒数可由 V2_START_WAIT 覆盖（默认 120，与原行为一致）；
        # 主机高负载时 GPU 启动可能 >120s，wave7 等脚本用 240s 避免“超时但容器仍在”的级联失败。
        "$TESTENV/bin/start.sh" --session "$SESSION" --wait "${V2_START_WAIT:-120}" \
            --mod "$ROOT/pkg/zhiji" --save-dir "$PROFILE"
        ;;
    cmd)
        shift
        text="${1:?command text}"; pat="${2:-debug: cmd}"; timeout="${3:-30}"
        need_profile
        # 默认等容器 stdout（game.log）：ZLog 的 zhiji_log 只在缓冲区满/距上次落盘 >1s 时刷新，
        # 命令刚结束的最后几行可能还在缓冲里；stdout 的 [zhiji] 行即时可见。
        skip=0; [ -f "$GAMELOG" ] && skip=$(wc -l < "$GAMELOG")
        printf '%s' "$text" > "$CMD"
        echo "v2: cmd '$text'"
        cmd_wait "$pat" "$timeout" "$GAMELOG" "$skip"
        ;;
    wait)
        shift
        pat="${1:?pattern}"; timeout="${2:-60}"; file="${3:-$GAMELOG}"
        cmd_wait "$pat" "$timeout" "$file" 0
        ;;
    log)
        need_profile; tail -n "${2:-60}" "$LOG"
        ;;
    gamelog)
        tail -n "${2:-60}" "$GAMELOG"
        ;;
    shot)
        out="${2:-$TESTENV/shots/$SESSION-$(date +%H%M%S).png}"
        "$TESTENV/bin/shot.sh" --session "$SESSION" "$out"
        ;;
    evidence)
        shift
        dest="${1:?evidence dir}"
        need_profile
        mkdir -p "$dest"
        cp -f "$LOG" "$dest/zhiji_log.txt" 2>/dev/null || true
        cp -f "$GAMELOG" "$dest/game.log" 2>/dev/null || true
        save=$(find "$PROFILE/.local/share/SlayTheSpire2" -name current_run.save -print -quit 2>/dev/null || true)
        [ -n "$save" ] && cp -f "$save" "$dest/current_run.save"
        echo "v2: evidence -> $dest"
        ;;
    stop)
        "$TESTENV/bin/stop.sh" --session "$SESSION"
        ;;
    status)
        "$TESTENV/bin/status.sh" --session "$SESSION"
        ;;
    audit)
        shift
        ( cd "$ROOT" && "$DOTNET" run --project tools/audit -c Release -- "$@" )
        ;;
    oldsave)
        shift
        python3 "$ROOT/tools/oldsave.py" --testenv "$TESTENV" "$@"
        ;;
    regress-old)
        shift
        "$ROOT/tools/oldsave-regress.sh" "$@"
        ;;
    regress-brace)
        shift
        "$ROOT/tools/oldsave-brace-regress.sh" "$@"
        ;;
    regress)
        shift
        need_profile
        [ -f "$GAMELOG" ] || die "game not running: $GAMELOG missing（先 start，并确认进入 run）"
        out="${1:-$TESTENV/evidence/regress-$SESSION-$(date +%Y%m%d-%H%M%S).txt}"
        mkdir -p "$(dirname "$out")"
        fail=0
        {
            echo "# zhiji V2 regress session=$SESSION profile=$PROFILE_NAME $(date '+%F %T')"
            grep -E "entry build" "$GAMELOG" | tail -n 1 || true
        } > "$out"
        # 读档后 Loc.Ensure("cards") 会稍晚一点构建机制词条（r6c 实测 room entered 后 ~11s）；
        # tips 命令依赖「cards」Loc 表（标题键合并进游戏 Loc 后 HoverTip 才能取到标题）；先等 Ensure 完成（已存在则立即返回）。
        if ! grep -q "loc cards mechanic notes=" "$GAMELOG"; then
            cmd_wait "loc cards mechanic notes=" 40 "$GAMELOG" 0 >/dev/null 2>&1 || true
        fi
        run_case() {
            local name="$1" cmdtext="$2" pat="$3" timeout="${4:-40}"
            local skip line
            skip=$(wc -l < "$GAMELOG")
            printf '%s' "$cmdtext" > "$CMD"
            if line=$(cmd_wait "$pat" "$timeout" "$GAMELOG" "$skip"); then
                printf 'PASS %-12s | %s\n' "$name" "$line" | tee -a "$out"
            else
                printf 'FAIL %-12s | %s\n' "$name" "$cmdtext" | tee -a "$out"
                fail=1
            fi
        }
        run_case poolsizes  "poolsizes"  "poolsizes cards="  30
        # 3.3.98（第三批 B-P1 #1/#2）：两处 Harmony 走 PatchCounted，动态发现命中数入 fail；
        # 运行时实际 inline 从 13 → 15（原 9 调用点展开为 13 + 地图标记 + 主菜单 = 15）。
        run_case hooks      "t:hooks"    "t:hooks ok=128 fail=0 inline=15 contracts=2$" 30
        # 3.3.93（第 36 轮，用户反馈）：变身演出三态「开/2x/关」——默认开；关=完全跳过；
        # JmcModLib 设置项应注册成功（无加载器时由选人页开关/t:anim 回退，另见手工会话）。
        # 3.3.109 饥约：第三项设置桥（contractKey/contractInstalled）纳入固定回归断言（此前仅人工看日志）。
        run_case settings   "t:anim:status" "t:anim mode=[0-2] animOn=(True|False) speed=[12] bridge=JmcModLib registered=True key=吱咿 Zhiji\.zhiji_anim_mode .*contractKey=吱咿 Zhiji\.zhiji_contract_level contractInstalled=True guideKey=吱咿 Zhiji\.zhiji_guide_on guideInstalled=True" 30
        run_case anim_off   "t:anim:0" "t:anim mode=0 animOn=False speed=1" 30
        run_case anim_skip  "t:anim"   "transform anim disabled, skip folder=transform" 30
        run_case anim_2x    "t:anim:2" "t:anim mode=2 animOn=True speed=2" 30
        run_case anim_2xrun "t:anim"   "transform anim done at .* ms=[0-4][0-9]{3} mode=2" 40
        run_case anim_on    "t:anim:1" "t:anim mode=1 animOn=True speed=1" 30
        # 3.3.94（第 37 轮，O-81）：角色动态三态「完整/精简/关闭」——映射、计划、行为探针与即时生效。
        # 默认完整=3.3.93 现状；精简动作 0.20s + 跳过冲刺/闪白 + 待机静止；关闭不播动作/分镜/滚动。
        run_case motion      "t:motion"    "t:motion motion mode=0 label=完整 plan=attack=0\.55 defend=0\.50 dodge=0\.45 hit=0\.45 lunge=True flash=True idlePaused=False harvest=full dice=full popup=float hud=\[\] bridge=JmcModLib registered=True key=吱咿 Zhiji\.zhiji_anim_mode motionKey=吱咿 Zhiji\.zhiji_motion_mode" 30
        run_case motion_red  "t:motion:1"  "t:motion motion mode=1 label=精简 plan=attack=0\.20 defend=0\.20 dodge=0\.20 hit=0\.20 lunge=False flash=False idlePaused=True harvest=reduced dice=reduced popup=static hud=\[角色动态 精简\]" 30
        run_case fx_red_attack "t:fx:attack" "anim attack motion=reduced secs=0\.20 lunge=False" 30
        run_case fx_red_defend "t:fx:defend" "anim defend red=False motion=reduced secs=0\.20" 30
        run_case fx_red_dodge  "t:fx:dodge"  "anim dodge red=False motion=reduced secs=0\.20" 30
        run_case fx_red_hit    "t:fx:hit"    "anim hit kid motion=reduced secs=0\.20" 30
        run_case motion_off  "t:motion:2"  "t:motion motion mode=2 label=关闭 plan=attack=0\.00 defend=0\.00 dodge=0\.00 hit=0\.00 lunge=False flash=False idlePaused=True harvest=skip dice=static popup=static hud=\[角色动态 关闭\]" 30
        run_case fx_off_attack "t:fx:attack" "anim attack skipped motion=off" 30
        run_case fx_off_defend "t:fx:defend" "anim defend skipped motion=off red=False" 30
        run_case fx_off_dodge  "t:fx:dodge"  "anim dodge skipped motion=off red=False" 30
        run_case fx_off_hit    "t:fx:hit"    "anim hit skipped motion=off red=False" 30
        run_case motion_full "t:motion:0"  "t:motion motion mode=0 label=完整" 30
        run_case fx_full_attack "t:fx:attack" "anim attack motion=full secs=0\.55 lunge=True" 30
        # 3.3.99（A-P1 #7）：非 DOT 玩家在「奖励缺 DOT」时才会掷 12% 兜底（旧实现几乎永不触发），
        # 且注入后有 1 张稀有上限不变式（maxBefore/maxAfter=1）；dotLists/dotEligible/dotFallback 直接观测。
        # 3.3.101（第 43 轮，晋升提案 P0）：t:asc 纯函数验证原生 Ascension 门槛/取整
        # （3=贫困 事件金币×0.75 向下取整；7=稀缺 关闭三处奖励注入），不依赖当前局等级。
        run_case asc0       "t:asc:0"  "t:asc level=0 poverty=False noInject=False gold60=60 gold120=120 gold75=75 gold25=25 gold30=30 gold50=50 gold100=100 diner2=70 diner6=210" 30
        run_case asc2       "t:asc:2"  "t:asc level=2 poverty=False noInject=False gold60=60 gold120=120 gold75=75 gold25=25 gold30=30 gold50=50 gold100=100 diner2=70 diner6=210" 30
        run_case asc3       "t:asc:3"  "t:asc level=3 poverty=True noInject=False gold60=45 gold120=90 gold75=56 gold25=18 gold30=22 gold50=37 gold100=75 diner2=52 diner6=157" 30
        run_case asc6       "t:asc:6"  "t:asc level=6 poverty=True noInject=False gold60=45 gold120=90 gold75=56 gold25=18 gold30=22 gold50=37 gold100=75 diner2=52 diner6=157" 30
        run_case asc7       "t:asc:7"  "t:asc level=7 poverty=True noInject=True gold60=45 gold120=90 gold75=56 gold25=18 gold30=22 gold50=37 gold100=75 diner2=52 diner6=157" 30
        run_case asc10      "t:asc:10" "t:asc level=10 poverty=True noInject=True" 30
        # 3.3.100（第四波 P2 #4）：自然 12% DOT 兜底必须真正掷中（400 次下期望 ~14 次，漏掷概率 <1e-6），
        # 不再像旧断言 dotFallback=[0-9]+ 那样允许“12% 分支永不触发”也 PASS。
        # 3.3.102（第五波 P2 #1）：`dotFallback=[1-9][0-9]*` 仍允许“任意非零率”（0.1%/50% 都能过）；
        # 收紧到 2..35 次（400 次下 dotEligible≈100、12% 期望≈12；0 次/1 次与 50% 的 ~50 次都会失败）。
        run_case rare       "t:rare:400" "t:rare rolls=400 .*maxBefore=1 maxAfter=1 unbound=False gated=0 redgod=0 dot=False dotLists=[1-9][0-9]* dotEligible=[1-9][0-9]* dotFallback=([2-9]|[12][0-9]|3[0-5]) rareGuarded=[0-9]+ generalFallback=[0-9]+ unboundPool=24 unboundInjected=0 unboundDistinct=0 unboundMissing=\[FEAST_CALL,.* asc=0 inject=True" 120
        # 3.3.95（红队 P1 #9）：FilterThroughEpochs 输出（奖励池 95 = 106 - 9 红神 - 2 特殊；无 null；三档齐全）
        run_case poolreward "t:rare:20"  "pool reward filter in=106 out=95 skippedNull=0 redGod=9 special=2 rarities=ok" 90
        # 3.3.99（A-P1 #7）：t:rbforce 强制 12% DOT 兜底命中——缺 DOT 的奖励全部被注入 DOT（dotLists=500），
        # 已有稀有时过滤稀有候选（rareGuarded>0），全程 maxBefore=1 无第二张稀有。500 次降低无碰撞概率。
        run_case rbforce_on  "t:rbforce"     "t:rbforce on=True" 30
        run_case rare_forced "t:rare:500"    "t:rare rolls=500 .*maxBefore=1 maxAfter=1 unbound=False gated=0 redgod=0 dot=False dotLists=500 dotEligible=[1-9][0-9]* dotFallback=[1-9][0-9]* rareGuarded=[1-9][0-9]* generalFallback=[0-9]+ unboundPool=24 unboundInjected=0.* asc=0 inject=True" 120
        run_case rbforce_off "t:rbforce:off" "t:rbforce on=False" 30
        run_case descallall "descallall" "descallall cards=.* bad=0" 60
        run_case state      "state"      "state form=.* block=[0-9]+ energy=[0-9]+ debt=0 reap=0 \\| enemy" 30
        # 3.3.100（第四波 P2 #3）：旧档迁移会给「HatchSeen=1、无失控之心、未晚签」的旧档补 HatchRefused；
        # 本回归的基础档正是这种旧档。先清掉补位，避免本幕后续事件被「孵化·余温」劫持；
        # 补位本身由 r53hl 旧档样本验证（`backfill=1`），晚签/熄火流程由后面的 hatchlate_* 用例重新构造。
        run_case hatchlate_reset0 "t:hatchlate:reset" "t:hatchlate reset seen=True refused=False late=False" 30
        # 3.3.95（红队 P1 #5）：基础牌【打击】【防御】只计攻防、不发空放奖励（旧实现不调用 CountUse）。
        # 固定回归档（r35reg 系）进入战斗时 atk=0 def=0 pulse=0 block=0 energy=3；打 1 张打击 1 张防御后
        # 应为 atk=1 def=1 block=5（仅防御牌面 5 点，没有空放 +5 格挡/+1 搏动）、pulse=0、energy=1。
        run_case base_give_strike   "give:ZHIJI_STRIKE"  "debug give ZHIJI_STRIKE ok=True" 30
        run_case base_play_strike   "play:ZHIJI_STRIKE"  "cpldone ZHIJI_STRIKE pulse=0 .*atk=1 def=0 block=0" 60
        run_case base_give_defend   "give:ZHIJI_DEFEND"  "debug give ZHIJI_DEFEND ok=True" 30
        run_case base_play_defend   "play:ZHIJI_DEFEND"  "cpldone ZHIJI_DEFEND pulse=0 .*atk=1 def=1 block=5" 60
        run_case base_count_state   "state"              "state form=.* pulse=0 .* atk=1 def=1 .* block=5 energy=1 debt=0 reap=0 \\| enemy" 30
        run_case desc       "desc:GLEAN" "desc GLEAN up="   30
        run_case tips       "tips:GLEAN" "tips GLEAN cards=1 withTips=1 entries=2 .*\[tip title=攻防计数 text=.*\[tip title=收割 text=" 30
        # 3.3.65：新红神三牌 + 本轮重做牌的文案/变量回归（防 Loc/升级值再次漂移）
        run_case desc_rage  "desc:BLOOD_RAGE" "desc BLOOD_RAGE up=.*vars=\[Str\]" 30
        run_case desc_lance "desc:BLOOD_LANCE" "desc BLOOD_LANCE up=.*vars=\[Damage,Per\]" 30
        # 3.3.95（红队 P1 #7）：红神牌总公式（基础/骰点 + 自助餐加成 + 目标每15层流血再+25%）、流血施加链、卑贱公式
        run_case desc_gluttony "desc:GLUTTONY"    "desc GLUTTONY up=.*vars=\[Damage\] text=.*自助餐加成.*目标每 15 层流血再 \+25%" 30
        run_case desc_missing  "desc:THE_MISSING" "desc THE_MISSING up=.*vars=\[Damage\] text=.*自助餐加成.*目标每 15 层流血再 \+25%" 30
        run_case desc_rend     "desc:FLESH_REND"  "desc FLESH_REND up=.*vars=\[Damage\] text=.*自助餐加成.*两段.*目标每 15 层流血再 \+25%" 30
        run_case desc_balance  "desc:BALANCE_BLADE" "desc BALANCE_BLADE up=.*vars=\[Damage\] text=.*自助餐加成.*攻防计数之和" 30
        run_case desc_lancepop "desc:BLOOD_LANCE" "desc BLOOD_LANCE up=.*vars=\[Damage,Per\] text=.*力量×2）×骰点倍率" 30
        # 3.3.99（A-P1 #8）：均形态收获改 4 轮 + 每段含攻防计数之和；卡面与公式同步断言
        run_case desc_harvest  "desc:HARVEST"     "desc HARVEST up=.*vars=\[Damage\] text=.*本次失去生命/3（上限 7；目标每15层流血再\+25%）.*均：全体4轮，每段 2/3×12×骰点 \+ 自助餐加成/2 \+ 本次失去生命/4 \+ 攻防计数之和.*每次打出额外获得2点.*永久累积.*持【失控之心】时不会回落" 30
        run_case desc_poise "desc:POISE" "desc POISE up=.*vars=\[Block,Grow\]" 30
        run_case desc_blade "desc:BALANCE_BLADE" "每打出一次，攻防计数各 \+1" 30
        run_case desc_rain  "desc:BLOOD_RAIN" "desc BLOOD_RAIN up=.*vars=\[Bleed\]" 30
        run_case desc_bloom "desc:THORN_BLOOM" "desc THORN_BLOOM up=.*vars=\[Damage,Block,Bleed\]" 30
        run_case desc_siphon "desc:SIPHON" "desc SIPHON up=.*vars=\[Damage,Block,Pulse\]" 30
        run_case desc_bank  "desc:BLOOD_BANK" "desc BLOOD_BANK up=.*vars=\[Pulse,MaxHp\]" 30
        # 3.3.66：召唤成长牌/流血易伤牌的文案与升级变量回归
        run_case desc_growth "desc:GIANT_GROWTH" "desc GIANT_GROWTH up=.*vars=\[MaxHp,Heal\]" 30
        run_case desc_summon "desc:SUMMON_GUEST" "desc SUMMON_GUEST up=.*vars=\[Hp\]" 30
        run_case desc_banquet "desc:GRAND_BANQUET" "desc GRAND_BANQUET up=.*vars=\[Hp\]" 30
        run_case desc_spike "desc:BLOOD_SPIKE" "desc BLOOD_SPIKE up=.*vars=\[Damage,Bonus,Vuln\]" 30
        run_case desc_tear  "desc:TEAR" "desc TEAR up=.*vars=\[Damage,Bleed\]" 30
        # 3.3.67：召唤能力叠层/上限/增殖重做的文案与变量回归
        run_case desc_cmd   "desc:COMMAND_GUEST" "desc COMMAND_GUEST up=.*vars=\[Stacks\]" 30
        run_case desc_left  "desc:LEFTOVER_USE" "desc LEFTOVER_USE up=.*vars=\[Stacks\]" 30
        run_case desc_mult  "desc:MULTIPLY_GUEST" "desc MULTIPLY_GUEST up=.*最大生命翻倍" 30
        run_case desc_res   "desc:BLOOD_RESONANCE" "desc BLOOD_RESONANCE up=.*对所有敌人" 30
        run_case desc_stack "desc:SUMMON_GUEST" "desc SUMMON_GUEST up=.*已有则叠加" 30
        # 3.3.68：O-41 五张牌改为数值升级后的文案与变量回归
        run_case desc_bite  "desc:RELENTLESS_BITE" "desc RELENTLESS_BITE up=.*vars=\[Hits\] text=造成 2 次伤害" 30
        run_case desc_dine  "desc:DINE_TOGETHER" "desc DINE_TOGETHER up=.*vars=\[Pct\] text=.*其当前生命的 50%" 30
        run_case desc_pounce "desc:FLESH_POUNCE" "desc FLESH_POUNCE up=.*vars=\[Cap\] text=.*失去至多 8 点生命" 30
        run_case desc_claw  "desc:BLOOD_CLAW" "desc BLOOD_CLAW up=.*vars=\[Damage,Pct\] text=造成 5 点伤害.*最大生命的 25%" 30
        run_case desc_sac   "desc:SACRIFICE_GUEST" "desc SACRIFICE_GUEST up=.*vars=\[Pct\] text=.*其当前生命的 50%" 30
        # 3.3.69：O-46 加餐升级变量化 + 全卡升级有效性审计（费用或变量必须变化）
        run_case desc_help  "desc:SECOND_HELPING" "desc SECOND_HELPING up=.*vars=\[Add\] text=.*获得 6 点最大生命" 30
        run_case desc_echo  "desc:BLOOD_ECHO" "desc BLOOD_ECHO up=.*vars=\[\] text=获得 1 层【余响】：每回合第一次施加\[gold\]流血\[/gold\]时，抽 1 张牌。 / 升级：费用 -1。" 30
        # 3.3.88（第 31 轮，O-69）：DOT Common Power「渗血」卡面/升级变量（desc 必须在仍处于战斗态的早期跑）
        run_case desc_seep "desc:BLEED_SEEP" "desc BLEED_SEEP up=.*vars=\[Bleed\] text=.*每回合开始时，对随机一名敌人施加 2 层" 30
        # 3.3.87（O-70）：PulseAid 去掉「（拖到空白/自己）」定义括注；卡面只留空放规则
        run_case desc_pulseaid "desc:PULSE_AID" "desc PULSE_AID up=.*vars=\[Damage,Block,Pulse,Extra\] text=.*空放.*：获得" 30
        # 3.3.103（第 44 轮）：文案剩余项——16 张骰点牌补“×骰点倍率”、空放/自打另计、断肢删死句、能力层数。
        run_case desc_chew "desc:CHEW" "desc CHEW up=False proto=True vars=\[Damage,Pulse\] text=造成4×骰点倍率 点伤害，获得3点\[gold\]搏动\[/gold\]。" 30
        run_case desc_dismember "desc:DISMEMBER" "desc DISMEMBER up=False proto=True vars=\[Draw\] text=\[gold\]血肉\[/gold\]若在场，失去至多 4 点生命（至少保留 1 点）；抽 2 张牌。" 30
        run_case desc_drive "desc:DRIVE" "desc DRIVE up=.*text=造成8×骰点倍率 点伤害，获得5点\[gold\]搏动\[/gold\]（骰点≥10 爆击时额外 \+2）；击杀回复 2 点生命（升级 3 点）。 / \[gold\]空放\[/gold\]：获得6点格挡与6点搏动（另计通用空放：额外 \+2 格挡、\+1 搏动）。" 30
        run_case desc_escape "desc:ESCAPE" "desc ESCAPE up=False proto=True vars=\[Damage,Block,Bleed,Pulse\] text=造成4×骰点倍率 点伤害，获得4点\[gold\]搏动\[/gold\]；骰点≥9 时施加3层\[gold\]流血\[/gold\]与1层\[gold\]易伤\[/gold\]。 / \[gold\]空放\[/gold\]：获得3点格挡与3点搏动（另计通用空放：额外 \+1 格挡）。" 30
        run_case desc_glutton_rite "desc:GLUTTON_RITE" "desc GLUTTON_RITE up=.*text=本场战斗【\[gold\]自助餐\[/gold\]】\+" 30
        run_case upaudit    "t:upaudit" "t:upaudit total=.* noop=0 failed=0" 60
        # 3.3.74（O-55）：新基准格式 + 零分配守卫——整树 UI 扫描（occlusionRaw/uiTop）每调用
        # 托管分配须 <10KB（旧 GetChildren() 遍历约 70~90KB/次），且输出含 GC 计数。
        run_case perf       "t:perf"     "t:perf avg/max/med/p95@allocB\\(30x,warm=2\\).*occlusionRaw=[^ ]*@[0-9]{1,4}B.*uiTop=[^ ]*@[0-9]{1,4}B.*\\| gc0="   60
        run_case mem        "t:mem"      "t:mem fps="       60
        # 3.3.78（第 20 轮）：多敌 V3 测试台——t:foes 逐敌 ID/HP/格挡/流血/意图（固定回归仍在 Bygone 单敌战）
        run_case foes       "t:foes"     "t:foes n=1 incoming=[0-9]+ \\| 0:BYGONE_EFFIGY\\[Bygone Effigy\\] hp=" 30
        run_case relics     "relics"     "relics: "         30
        # 3.3.70（W4）：红神变身规则可见化（卡面+机制词条）与 HUD 形态预告（t:hudtest 验证 HUD 共用的 StatFormHint）
        run_case desc_child "desc:CHILDHOOD_END" "desc CHILDHOOD_END up=.*变身形态由攻防计数决定" 30
        run_case tips_count "tips:CHILDHOOD_END" "tips CHILDHOOD_END cards=1 withTips=1 entries=5 .*\[tip title=搏动 text=.*\[tip title=饥饿 text=.*\[tip title=自助餐 text=.*\[tip title=攻防计数 text=.*\[tip title=替身 text=" 30
        run_case tips_count_base "tips:CHILDHOOD_END" "tips CHILDHOOD_END cards=1 withTips=1 entries=5 .*\[tip title=攻防计数 text=.*含基础牌【打击】【防御】" 30
        run_case hudtest    "t:hudtest" "t:hudtest war=\[下次变身→红神·战（攻3/守0） +变身就绪\] guard=\[下次变身→红神·守（攻0/守3）\] balance=\[下次变身→红神·均（攻1/守1）\] shroud=\[黄金寿衣：永久幼年\] red=\[攻3/守1\] contract0=\[\] contract1=\[饥约 1\] contract3=\[饥约 3\] contract5=\[饥约 5\] contract9=\[饥约 5\]" 30
        # 3.3.83（W4/HUD）：替身可见化纯函数（0/负数隐藏、常规、上限、超限按上限显示）
        run_case standhud   "t:standhud" "t:standhud zero=\[\] neg=\[\] one=\[替身 1/20\] nine=\[替身 9/20\] full=\[替身 20/20\] over=\[替身 20/20\]" 30
        # 3.3.71：闪避流补全（回旋/影袭/影返）之文案、变量与「闪避」机制词条
        run_case desc_whirl  "desc:DODGE_WHIRL" "desc DODGE_WHIRL up=.*vars=\[Block,Pct\] text=.*获得 5 点格挡" 30
        run_case desc_strike "desc:SHADOW_STRIKE" "desc SHADOW_STRIKE up=.*vars=\[Damage\] text=.*闪避概率至少 20%" 30
        run_case desc_retort "desc:DODGE_RETORT" "desc DODGE_RETORT up=.*vars=\[Amt\] text=.*每当你闪避成功" 30
        run_case tips_dodge  "tips:DODGE_STEP" "tips DODGE_STEP cards=1 withTips=1 entries=3 .*\[tip title=空放 text=.*\[tip title=攻防计数 text=.*\[tip title=闪避 text=" 30
        # 3.3.72：闪避流遗物「残影风铃」（每回合首次闪避成功抽 1）——发放 + 纯函数回合门控断言
        run_case relic_chime "relic:afterimage_chime" "afterimage chime granted" 30
        run_case chimetest   "t:chimetest" "t:chimetest has=True turn11=True again=False turn12=True" 30
        # 3.3.73：卑贱流补强——新牌「卑贱壁垒」文案/升级变量 + HUD 卑贱提示纯函数
        run_case give_bulwark "give:VILE_BULWARK" "debug give VILE_BULWARK ok=True" 30
        run_case desc_bulwark "desc:VILE_BULWARK" "desc VILE_BULWARK up=.*vars=\[Block,Per,Cap\] text=.*每2层" 30
        run_case vilehud    "t:vilehud" "t:vilehud zero=\[\] low=\[卑贱 4（额外回合 0/2）\] ready=\[卑贱 12（回合结束触发额外回合，已用 1/2）\] capped=\[卑贱 15（额外回合已用尽 2/2）\]" 30
        # 3.3.75：卑贱额外回合触发提示（纯函数文本 + 触发时独立 Toast 层）
        run_case viletoast  "t:viletoast" "t:viletoast one=\[卑贱之物：额外回合（1/2）\] two=\[卑贱之物：额外回合（2/2）\] zero=\[\] bad=\[\]" 30
        # 3.3.76：残影岔路（闪避事件）——13 个 Loc 键/3 选项/闪避牌池/价格与代价常量
        # 3.3.84：闪避牌池加入「预判」（5→6）
        run_case forktest   "t:forktest" "t:forktest title=残影岔路 options=3 keys=13/13 pool=6 price=45 loss=8" 30
        # 3.3.79（第 21 轮）：战备会议（三纹章）——14 个 Loc 键/4 选项（补均衡纹章）/均衡纹章可解析
        run_case counciltest "t:counciltest" "t:counciltest title=战备会议 options=4 keys=14/14 balanceSigil=True" 30
        # 3.3.80（第 22 轮）：第三层「红神余宴」——11 个 Loc 键/3 选项/常量/门槛纯函数
        run_case redfeast   "t:redfeast" "t:redfeast title=红神余宴 options=3 keys=11/11 gold=60 loss=8 upgrade=2 heal=15 leaveGold=30 gate=True" 30
        # 3.3.81（第 23 轮）：收割流补强（穗盾/秋收）——2 张新卡与秋收能力的 Loc/原型/升级变量
        run_case desc_reapguard "desc:REAP_GUARD" "desc REAP_GUARD up=.*vars=\[Block,Reap\]" 30
        run_case desc_autumn "desc:AUTUMN_HARVEST" "desc AUTUMN_HARVEST up=.*vars=\[Reap\] text=.*幼年形态下，每回合开始时获得" 30
        run_case reaptest   "t:reaptest" "t:reaptest title=穗盾 keys=4/4 powerLoc=True/True guard=True autumn=True" 30
        # 3.3.84（第 27 轮）：闪避流「预判」——卡牌/能力 Loc、原型/入池、升级变量（Amt 1→2）
        run_case desc_foretell "desc:FORETELL" "desc FORETELL up=.*vars=\[Amt\] text=获得 1 层【\[gold\]预判\[/gold\]】" 30
        run_case foretell  "t:foretell" "t:foretell title=预判 keys=4/4 card=True inPool=True amt=1" 30
        # 3.3.85（第 28 轮）：闪避流「预兆」（消耗 1 层预判换第二段+抽 1）与遗物「先见之匣」（战斗开始 1 层预判）
        run_case desc_omen "desc:OMEN" "desc OMEN up=.*vars=\[Damage\] text=.*若目标仍存活且你有【\[gold\]预判\[/gold\]】" 30
        run_case omen      "t:omen" "t:omen title=预兆 keys=2/2 card=True inPool=True dmg=6" 30
        run_case foresee   "t:foresee" "t:foresee title=先见之匣 keys=3/3 relic=True inPool=True" 30
        run_case relic_foresee "relic:foresee_charm" "foresee charm granted" 30
        # 3.3.86（第 29 轮）：牌池去铁甲 + 自有 Basic 打击/防御（Strike/Defend 标签）+ LargeCapsule 原生路径
        # + 召唤物公开名（血肉/眷属，PetOwner）+ 先古开局选项 ToyBox 剔除
        run_case poolcount "poolcount" "poolcount total=106 vanilla=0" 30
        # 3.3.95（红队 P1 #9）：卡池/遗物池启动与 t:poolcount 硬校验（期望模型/稀有度/Basic 标签/空值）
        run_case poolvalidate "poolcount" "pool validate cards: cards=106 expected=106 types=106 null=0 vanilla=0 common=38 uncommon=38 rare=17 basic=13 strike=1 defend=1 ok=True" 30
        run_case relicpoolvalidate "poolcount" "pool validate relics: relics=29 expected=29 types=31 null=0 common=8 uncommon=12 rare=8 starter=1 other=0 sigils=111 ok=True" 30
        run_case desc_zstrike "desc:ZHIJI_STRIKE" "desc ZHIJI_STRIKE up=.*vars=\[Damage\] text=造成 6 点伤害" 30
        run_case desc_zdefend "desc:ZHIJI_DEFEND" "desc ZHIJI_DEFEND up=.*vars=\[Block\] text=获得 5 点格挡" 30
        run_case capsulecheck "t:capsulecheck" "t:capsulecheck strike=ZHIJI_STRIKE defend=ZHIJI_DEFEND" 30
        run_case startdeck "t:startdeck" "t:startdeck n=12 strike=3 defend=3 " 30
        # 3.3.103（P2 #9）：猩红圣痕 Rare→Uncommon（与战纹章 +2 分层）；t:reliccheck 直接断言池内稀有度分布。
        run_case reliccheck "t:reliccheck" "t:reliccheck flesh=Starter poolCommon=8 poolUncommon=12 poolRare=8 poolStarter=1" 30
        # 3.3.89（第 32 轮）：旧档迁移——铁甲基础牌/旧 Brace → 自有牌，抓取袋 FleshStilts 清理（读档时迁移，新档为零操作）
        run_case legacy "t:legacy" "t:legacy total=12 oldBasics=0 oldBrace=0 nonZhiji=0 zhijiStrike=3 zhijiDefend=3 zhijiBrace=1 playerBagFlesh=False sharedBagFlesh=False" 30
        run_case give_summon "give:SUMMON_GUEST" "debug give SUMMON_GUEST ok=True" 30
        run_case play_summon "play:SUMMON_GUEST" "cpldone SUMMON_GUEST " 120
        run_case ostyname "t:ostyname" "t:ostyname name=血肉 log=血肉 heart=False vassal=False" 30
        run_case relic_redheart "relic:red_god_heart" "debug relic red god heart" 30
        run_case ostyname_vassal "t:ostyname" "t:ostyname name=眷属 log=眷属 heart=True vassal=False" 30
        run_case capsule "capsule" "debug capsule obtain ok=True ex=$" 90
        run_case deck_capsule "deck" "deck\(14\).*ZHIJI_STRIKE.*ZHIJI_DEFEND" 30
        run_case evm_tezcatara "t:evm:Tezcatara" "t:evm tezcatara ok=" 90
        run_case ancientopts "t:ancientopts" "t:ancientopts host=Tezcatara .*wrappedToy=0" 180
        # 3.3.87（第 30 轮，O-70）：机制定义从卡面/单条「机制说明」改为每个关键词一条独立 HoverTip
        # （原生 易伤/虚弱/力量 直接借用游戏 HoverTipFactory.FromPower）；卡面只留规则与数字。
        run_case tips_escape  "tips:ESCAPE" "tips ESCAPE cards=1 withTips=1 entries=6 .*\[tip title=空放 text=.*\[tip title=搏动 text=.*\[tip title=攻防计数 text=.*\[tip title=流血 text=.*\[tip title=骰点 text=.*\[tip title=Vulnerable text=" 30
        run_case tips_bleed   "tips:ESCAPE" "\[tip title=流血 text=回合开始受到等同层数.*施加时加成：红神形态×1\.5；黄金寿衣再×1\.5（向上取整）；越割越深每层再\+50%（向上取整）；血肉砧板 \+2；血之本能 \+层；血契之钉每场首次 \+2；血之容器 \+层；血之漏斗每回合首次 \+1。.*红神伤害牌对流血目标每 15 层再 \+25%（【收获】守/均形态除外）。 / 卡面数值为基础值；经卡牌施加时按上述顺序加成。【蚀血瓶】、漆黑餐巾、血之沙漏、渗血等直接施加的来源不吃这些加成" 30
        run_case tips_bleed_esc "tips:ESCAPE" "\[tip title=流血 text=.*红神伤害牌对流血目标每 15 层再 \+25%（【收获】守/均形态除外）" 30
        run_case tips_vile    "tips:VILE_RECKONING" "tips VILE_RECKONING cards=1 withTips=1 entries=2 .*\[tip title=攻防计数 text=.*\[tip title=卑贱之物 text=.*叠满 10 层消耗 10 层获得一次额外回合（每场最多 2 次）；【卑贱清算】消耗全部层数，每层造成 3 点伤害（升级 4；至少 1）" 30
        run_case tips_snarl   "tips:SNARL" "tips SNARL cards=1 withTips=1 entries=4 .*\[tip title=搏动 text=.*\[tip title=攻防计数 text=.*\[tip title=Vulnerable text=.*\[tip title=Weak text=" 30
        run_case tips_summon  "tips:SUMMON_GUEST" "tips SUMMON_GUEST cards=1 withTips=1 entries=4 .*\[tip title=空放 text=.*\[tip title=攻防计数 text=.*\[tip title=血肉 text=.*\[tip title=眷属 text=" 30
        run_case tips_foretell "tips:FORETELL" "tips FORETELL cards=1 withTips=1 entries=3 .*\[tip title=空放 text=.*\[tip title=攻防计数 text=.*\[tip title=预判 text=" 30
        run_case tips_omen    "tips:OMEN" "tips OMEN cards=1 withTips=1 entries=2 .*\[tip title=攻防计数 text=.*\[tip title=预判 text=" 30
        run_case tips_pulseaid "tips:PULSE_AID" "tips PULSE_AID cards=1 withTips=1 entries=4 .*\[tip title=空放 text=.*\[tip title=搏动 text=.*\[tip title=攻防计数 text=.*\[tip title=骰点 text=" 30
        run_case tips_pulseaid_base "tips:PULSE_AID" "\[tip title=空放 text=.*基础牌【打击】【防御】只计攻防，不获得此奖励" 30
        # 3.3.103（C11）：基础牌强制挂「攻防计数」；自身牌挂「空放」；红神牌挂「收割」。
        run_case tips_strike  "tips:ZHIJI_STRIKE" "tips ZHIJI_STRIKE cards=1 withTips=1 entries=1 .*\[tip title=攻防计数 text=" 30
        run_case tips_guard   "tips:ZHIJI_DEFEND" "tips ZHIJI_DEFEND cards=1 withTips=1 entries=2 .*\[tip title=空放 text=.*\[tip title=攻防计数 text=" 30
        run_case tips_cleanup "tips:CLEANUP" "tips CLEANUP cards=1 withTips=1 entries=3 .*\[tip title=空放 text=.*\[tip title=搏动 text=.*\[tip title=攻防计数 text=" 30
        run_case tips_drive   "tips:DRIVE" "tips DRIVE cards=1 withTips=1 entries=4 .*\[tip title=空放 text=.*\[tip title=搏动 text=.*\[tip title=攻防计数 text=.*\[tip title=骰点 text=" 30
        run_case tips_chew    "tips:CHEW" "tips CHEW cards=1 withTips=1 entries=3 .*\[tip title=搏动 text=.*\[tip title=攻防计数 text=.*\[tip title=骰点 text=" 30
        run_case tips_gluttony "tips:GLUTTONY" "tips GLUTTONY cards=1 withTips=1 entries=4 .*\[tip title=自助餐 text=.*\[tip title=流血 text=.*\[tip title=收割 text=.*\[tip title=骰点 text=" 30
        run_case tips_pact    "tips:HUNGER_PACT" "tips HUNGER_PACT cards=1 withTips=1 entries=3 .*\[tip title=空放 text=.*\[tip title=饥饿 text=.*\[tip title=攻防计数 text=" 30
        run_case tips_vessel  "tips:BLOOD_VESSEL" "tips BLOOD_VESSEL cards=1 withTips=1 entries=3 .*\[tip title=空放 text=.*\[tip title=攻防计数 text=.*\[tip title=流血 text=" 30
        run_case tips_bloodecho "tips:BLOOD_ECHO" "tips BLOOD_ECHO cards=1 withTips=1 entries=3 .*\[tip title=空放 text=.*\[tip title=攻防计数 text=.*\[tip title=流血 text=" 30
        run_case tips_resonance "tips:VILE_RESONANCE" "tips VILE_RESONANCE cards=1 withTips=1 entries=3 .*\[tip title=空放 text=.*\[tip title=攻防计数 text=.*\[tip title=卑贱之物 text=" 30
        run_case tips_rage    "tips:BLOOD_RAGE" "tips BLOOD_RAGE cards=1 withTips=1 entries=2 .*\[tip title=收割 text=.*\[tip title=Strength text=" 30
        run_case tips_leftover "tips:LEFTOVER_USE" "tips LEFTOVER_USE cards=1 withTips=1 entries=3 .*\[tip title=空放 text=.*\[tip title=攻防计数 text=.*\[tip title=残渣 text=" 30
        # 关键词同时扫描卡名与描述：失控·撕咬（卡名「失控」）、血肉撕裂（卡名「血肉」+ 描述「自助餐」）、饥饿共鸣（卡名「饥饿」+ 描述「搏动」）
        run_case tips_unbound "tips:UNBOUND_BITE" "tips UNBOUND_BITE cards=1 withTips=1 entries=2 .*\[tip title=攻防计数 text=.*\[tip title=失控 text=" 30
        run_case tips_fleshrend "tips:FLESH_REND" "tips FLESH_REND cards=1 withTips=1 entries=4 .*\[tip title=自助餐 text=.*\[tip title=流血 text=.*\[tip title=血肉 text=.*\[tip title=收割 text=" 30
        run_case tips_hungerecho "tips:HUNGER_ECHO" "tips HUNGER_ECHO cards=1 withTips=1 entries=4 .*\[tip title=空放 text=.*\[tip title=搏动 text=.*\[tip title=饥饿 text=.*\[tip title=攻防计数 text=" 30
        # 3.3.98（A-P0 #2）：替身词条——返还搏动不再累积替身、额外 +10 饥饿每回合仅一次。
        run_case tips_stand "tips:CHILDHOOD_END" "\[tip title=替身 text=每层挡 1 点，每次最多挡该次伤害的一半；每消耗 5 层获得 10 搏动与 1 饥饿（返搏动不增加替身）；每回合首次吸收伤害额外 \+10 饥饿；上限 20\]" 30
        # 3.3.88（第 31 轮，O-69）：DOT Common Power「渗血」——每回合开始对随机敌人施加流血；
        # 自建 DOT/Common Power 后 Diner DOT 商店移除 3 张原版 Power 兜底。
        run_case seep      "t:seep" "t:seep title=渗血 keys=4/4 card=True inPool=True bleed=2 dot=True power=True" 30
        run_case tips_seep "tips:BLEED_SEEP" "tips BLEED_SEEP cards=1 withTips=1 entries=3 .*\[tip title=空放 text=.*\[tip title=攻防计数 text=.*\[tip title=流血 text=" 30
        run_case tips_dismember "tips:DISMEMBER" "tips DISMEMBER cards=1 withTips=1 entries=3 .*\[tip title=空放 text=.*\[tip title=攻防计数 text=.*\[tip title=血肉 text=" 30
        run_case tips_strength "tips:STRENGTH_OFFERING" "tips STRENGTH_OFFERING cards=1 withTips=1 entries=5 .*\[tip title=空放 text=.*\[tip title=搏动 text=.*\[tip title=自助餐 text=.*\[tip title=攻防计数 text=.*\[tip title=Strength text=" 30
        # 3.3.90（第 33 轮，O-72）：自有药水池 4 瓶——Loc/图标/池成员/选项/随机生成/游戏内标题；
        # 3.3.105（第 47 轮）：补全收割/预判线，池 4→6（Common×3 / Uncommon×2 / Rare×1）。
        # 行为（发放+真实使用）在独立 V2 会话里覆盖，避免改变固定回归中的战斗状态。
        run_case potion    "t:potion" "t:potion count=6 pool=6/6 loc=12/12 icons=6/6 outlines=6/6 options=6/6 gameTitle=6/6 poolIsZhiji=True roll=300/300 seen=6/6 err=0 rarities=Common:3,Rare:1,Uncommon:2" 60
        # 3.3.90：药水描述 {Pulse}/{Bleed}/... 必须由游戏 SmartFormat 代入（r34b 实测 tooltip 显示字面量
        # {Pulse}：LocTextPrefix 直接返回原文绕过了格式化；已对 potions 表放行原生 GetFormattedText）。
        run_case potionfmt "t:potion" "t:potion detail PULSE_DEW vars=\[Pulse\] text=\[获得 7 点【搏动】。\]" 60
        run_case potionfmt_reap "t:potion" "t:potion detail REAP_OIL vars=\[Reap,Feast\] text=\[幼年形态：获得 25 点【收割】；红神形态：改为获得 5 点【自助餐】。\]" 60
        run_case potionfmt_foretell "t:potion" "t:potion detail FORETELL_DEW vars=\[Amt\] text=\[获得 2 层【预判】。\]" 60
        # 3.3.98（A-P0 #1，第三批 A1/C3）：事件奖励的「下一场战斗开始时」饥饿/自助餐，
        # 由开战清零后注入（CarryHunger/CarryFeast + 初始遗物 SavedProperty 存档镜像）。
        # 在 hatchlate（会先拿失控之心）之前跑，避免失控自动召唤/自动出牌干扰资源账本。
        run_case carry_ev    "t:evm:WhisperingHollow" "event room ready host=WhisperingHollow" 90
        run_case carry_event "t:event" "t:event host=WhisperingHollow title=猩红祭坛 options=3 \[饮下红汤\|偷走火种\|离开\]" 60
        run_case carry_feed  "press:饮下红汤" "event carry queued feast=\+8 total=8 saved=True" 60
        run_case carry_leave "proceed" "debug proceed invoked" 30
        run_case carry_enc   "t:enc:SLIMES_WEAK@3" "event carry applied hunger=\+0 feast=\+8 -> hunger=0 feast=8" 120
        run_case carry_state "state" "state form=.* feast=8 .* php=139/139 " 30
        # 第二场战斗不再注入（一次性消耗）。
        skip_carry=$(wc -l < "$GAMELOG")
        run_case carry_enc2  "t:enc:SLIMES_WEAK@4" "t:enc done SLIMES_WEAK status=RanToCompletion" 120
        cmd_wait "turn start sync" 30 "$GAMELOG" "$skip_carry" >/dev/null 2>&1 || true
        run_case carry_state2 "state" "state form=.* feast=0 " 30
        # 3.3.98（A-P0 #2）：替身循环验证。pulse:400 把替身补到 20、饥饿补到 100，再把饥饿归零；
        # 第一次 hurt:20：最多吸收 10，返 20 搏动但不再回替身，额外 +10 饥饿仅本回合首次；
        # 第二次 hurt:20 同回合：不再有 +10，替身降到 2（旧实现两次后替身回满、饥饿暴涨）。
        run_case stand_never "t:forcedodge:never" "t:forcedodge force=False never=True" 30
        # 固定回归档在 earlier 用例获得先见之匣：本场第一次受伤会被【预判】确定闪避，
        # 先吃 1 点消耗掉它，再构造替身样本（否则第一次 hurt:20 被闪避、样本错位）。
        run_case stand_foretell "hurt:1" "foretell dodge! chance=" 30
        sleep 1
        run_case stand_pulse "pulse:400" "debug pulse \+400" 30
        run_case stand_zero  "hunger:0" "debug hunger=0" 30
        sleep 1
        run_case stand_hurt1 "hurt:20" "stand absorbed=10 " 60
        sleep 1
        run_case stand_state1 "state" "state form=.* hunger=(1[4-9]|2[0-3]) pulse=[0-3] .* stand=11 " 30
        run_case stand_hurt2 "hurt:20" "stand absorbed=10 " 60
        sleep 1
        run_case stand_state2 "state" "state form=.* hunger=(2[2-9]) pulse=[0-3] .* stand=2 " 30
        # 复核要求：≤2 点伤害时每次只吸收 ceil(dmg/2)=1，受击回流 +3 搏动补 1 替身 → 替身净 0；
        # 这是 O-16 已决定保留的受击回流，不是 5→5 循环；用两次 hurt:2 固化（HP 每次仍 -1）。
        run_case stand_low1 "hurt:2" "stand absorbed=1 " 30
        sleep 1
        run_case stand_low2 "hurt:2" "stand absorbed=1 " 30
        sleep 1
        run_case stand_lowstate "state" "state form=.* stand=2 .* php=117/139 " 30
        run_case stand_off   "t:forcedodge:off" "t:forcedodge force=False never=False" 30
        # 3.3.97（并行内容提案 P0）：「孵化·余温」晚签——拒绝 Hatch 后本幕下一个事件可补签或熄火。
        # 初始 state：HatchSeen 已置（旧档/真实拒绝后）、无 HatchRefused、无 UnboundHeart、首幕。
        run_case hatchlate_pure  "t:hatchlate" "t:hatchlate title=孵化·余温 options=2 keys=8/8 loss=10 gold=25 heal=8 gate=True seen=True refused=False late=False signed=False act=0 heart=False force=False" 30
        run_case hatchlate_reset "t:hatchlate:reset" "t:hatchlate reset seen=True refused=False late=False" 30
        run_case hatchlate_refuse "t:hatchlate:refuse" "t:hatchlate refuse seen=True refused=True late=False" 30
        run_case hatchlate_force "t:hatchlate" "t:hatchlate title=孵化·余温 .*refused=True late=False signed=False act=0 heart=False force=True" 30
        # 出事件房 → 进入本幕下一个事件（RoundTeaParty 真实宿主）；force=True / 标题与 2 选项被替换。
        run_case hatchlate_leave "proceed" "debug proceed invoked" 30
        run_case hatchlate_evm   "t:evm:RoundTeaParty" "event room ready host=RoundTeaParty force=True" 90
        run_case hatchlate_event "t:event" "t:event host=RoundTeaParty title=孵化·余温 options=2 \[把手按回去\|把余温也熄了\]" 60
        # 熄火分支：+25 金、回复 8% 最大生命、置 HatchLateDone；完成后 force=False 且回到宿主标题/结果页。
        run_case hatchlate_ext   "press:把余温也熄了" "hatchlate extinguished: gold \+25 heal [0-9]+ now=[0-9]+/[0-9]+ gold=[0-9]+" 60
        run_case hatchlate_after_ext "t:hatchlate" "t:hatchlate title=孵化·余温 .*late=True signed=False act=0 heart=False force=False" 30
        run_case hatchlate_page  "t:event" "t:event host=RoundTeaParty .*finished=True desc=你把最后一盏灯也关了" 30
        # 晚签分支：另一个宿主（ShrineOfTheWarlord）重新触发 → 接受：失控之心 + 全牌组附魔 + 1 张召唤牌 −10% 生命。
        run_case hatchlate_leave2 "proceed" "debug proceed invoked" 30
        run_case hatchlate_reset2 "t:hatchlate:reset" "t:hatchlate reset seen=True refused=False late=False" 30
        run_case hatchlate_refuse2 "t:hatchlate:refuse" "t:hatchlate refuse seen=True refused=True late=False" 30
        run_case hatchlate_evm2  "t:evm:ShrineOfTheWarlord" "event room ready host=ShrineOfTheWarlord force=True" 90
        run_case hatchlate_event2 "t:event" "t:event host=ShrineOfTheWarlord title=孵化·余温 options=2 \[把手按回去\|把余温也熄了\]" 60
        run_case hatchlate_accept "press:把手按回去" "hatchlate accepted: enchanted [0-9]+ cards maxhp -[0-9]+ max=[0-9]+" 60
        run_case hatchlate_done  "t:hatchlate" "t:hatchlate title=孵化·余温 .*late=True signed=True act=0 heart=True force=False" 30
        run_case hatchlate_deck  "deck" "deck\(15\): .*(FEAST_CALL|MULTIPLY_GUEST|SACRIFICE_GUEST)" 30
        run_case hatchlate_page2 "t:event" "t:event host=ShrineOfTheWarlord .*finished=True desc=你把手按回底座" 30
        # 3.3.100（第四波 P2 #4）：此时已持有失控之心（HatchLate 晚签）——500 次奖励的失控定向注入应覆盖
        # 全部 24 张 _summonOnlyCards（unboundMissing 为空），不再只靠 r52q 手工会话。
        run_case rare_unbound "t:rare:500" "t:rare rolls=500 .*maxBefore=1 maxAfter=1 unbound=True gated=0 redgod=0 dot=False .*unboundPool=24 unboundInjected=500 unboundDistinct=24 unboundMissing=\[\] asc=0 inject=True" 150
        # 注：晚签后 Act2 红神之心照常出现，由独立 V2 会话（干净 profile，= 无调试红神之心）验证：
        # t:act:1 + t:evm:RoundTeaParty -> event room ready host=RoundTeaParty force=True / title=红神之心 options=3；
        # 固定回归档在 relic_redheart 用例后已持 RED_GOD_HEART（人为状态），ShouldForceRedGodHeart 会跳过，故此处不重复。
        if [ "$fail" = 0 ]; then echo "regress: PASS -> $out"; else echo "regress: FAIL -> $out" >&2; fi
        exit "$fail"
        ;;
    *)
        sed -n '2,23p' "$0"
        exit 2
        ;;
esac
