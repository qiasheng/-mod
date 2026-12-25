#!/usr/bin/env bash
# 吱咿 Zhiji —— V3 长局脚本化样本（第 17 轮 / 3.3.75）：
#   卑贱流：卑贱循环(2) + 卑贱共鸣(2) + 卑贱烙印/终末/低语/壁垒/清算，逐回合记录层数/格挡/伤害，
#           验证 10 层额外回合 1/2、2/2、每场 2 次上限（capped 不再触发、不弹提示）。
#   闪避流：疾影/回旋/侧步/影返 x2 + 残影风铃；强制闪避下同一回合两次受击（风铃仅首次抽 1、影返每次 6），
#           跨回合再次触发；最后影袭在 ≥20% 时二段。
# 前置：隔离会话已启动并 press:continue 进入 CombatRoom（v2.sh start → cmd press:continue →
#       wait "room entered: CombatRoom"；V2_SESSION/V2_PROFILE 指向该会话与存档）。
# 用法：V2_SESSION=r17 V2_PROFILE=r17-profile tools/v3-vile-dodge.sh <evidence-dir>
#   写入 <evidence-dir>/sequence.log 与 r17-vile-extra{1,2}.png；任一步超时/失败退出码非 0（继续跑完收集证据）。
# 注意：额外回合内用 energy:9 保证两张牌都能打出（普通回合仍用自然 3 能量）；其余全部走真实发牌/出牌/回合。
set -uo pipefail
ROOT="${ZHIJI_ROOT:-/home/firefly/zhiji-project}"
TESTENV="${ZHIJI_TESTENV:-/home/firefly/zhiji-testenv}"
EVID="${1:?usage: V2_SESSION=.. V2_PROFILE=.. tools/v3-vile-dodge.sh <evidence-dir>}"
OUT="$EVID/sequence.log"
mkdir -p "$EVID"
exec > >(tee "$OUT") 2>&1
V2="$ROOT/tools/v2.sh"
fail=0

say()  { echo; echo "===== $(date '+%T') $*"; }
run()  { local text="$1" pat="$2" to="${3:-60}" label="${4:-$1}"; echo ">>> $label :: $text"; if ! "$V2" cmd "$text" "$pat" "$to"; then echo "!!! FAIL $label (no /$pat/ in ${to}s)"; fail=$((fail+1)); fi; }
give() { run "give:$1" "debug give $1 ok=True" 30 "give $1"; }
play() { run "play:$1" "$2" 60 "play $1"; }
st()   { run "state" "state form=" 30 "state"; }
hp()   { run "state" "state form=" 30 "state"; }
shot() { echo ">>> shot $1"; "$V2" shot "$EVID/$1" || true; }
nap()  { echo ">>> sleep $1s"; sleep "$1"; }

say "0. initial"
st
run "powers" "powers player" 30 "powers"
run "t:dodgeinfo" "t:dodgeinfo chance=" 30 "dodgeinfo"
run "t:hand" "t:hand " 30 "hand"
run "t:vilehud" "t:vilehud zero=" 30 "vilehud"

say "1. T1 卑贱循环(2) + 卑贱烙印(1)"
give VILE_LOOP
give VILE_BRAND
play VILE_LOOP "vile loop applied"
play VILE_BRAND "vile brand \\+"
st
run "endturn" "debug endturn invoked" 20 "endturn T1"
nap 45
st

say "2. T2 卑贱共鸣(2) + 卑贱烙印(1)"
give VILE_RESONANCE
give VILE_BRAND
play VILE_RESONANCE "vile resonance applied"
play VILE_BRAND "vile brand \\+"
st
run "endturn" "debug endturn invoked" 20 "endturn T2"
nap 45
st

say "3. T3 卑贱终末(2) + 卑贱低语(0) -> 回合结束触发额外回合 1/2"
give VILE_END
give VILE_WHISPER
play VILE_END "vile end \\+"
play VILE_WHISPER "vile whisper \\+"
st
run "endturn" "vile thing: extra turn triggered \\(1/2\\)" 90 "endturn T3 -> extra 1"
shot "r17-vile-extra1.png"
nap 25
st
say "3b. 额外回合：卑贱壁垒(1) + 卑贱清算(2)"
run "energy:9" "debug energy=" 20 "energy 9 (测试台保证额外回合两张可打)"
give VILE_BULWARK
give VILE_RECKONING
play VILE_BULWARK "vile bulwark stacks="
st
play VILE_RECKONING "vile reckoning stacks="
st
run "endturn" "debug endturn invoked" 20 "endturn T3-extra"
nap 45
st

say "4. T4 卑贱烙印(1) + 卑贱壁垒(1)"
give VILE_BRAND
give VILE_BULWARK
play VILE_BRAND "vile brand \\+"
play VILE_BULWARK "vile bulwark stacks="
st
run "endturn" "debug endturn invoked" 20 "endturn T4"
nap 45
st

say "5. T5 卑贱终末(2) + 卑贱低语(0) + 卑贱壁垒(1) -> 额外回合 2/2"
give VILE_END
give VILE_WHISPER
give VILE_BULWARK
play VILE_END "vile end \\+"
play VILE_WHISPER "vile whisper \\+"
play VILE_BULWARK "vile bulwark stacks="
st
run "endturn" "vile thing: extra turn triggered \\(2/2\\)" 90 "endturn T5 -> extra 2"
shot "r17-vile-extra2.png"
nap 25
st
run "energy:9" "debug energy=" 20 "energy 9 (测试台保证额外回合清算可打)"
give VILE_RECKONING
play VILE_RECKONING "vile reckoning stacks="
st
run "endturn" "debug endturn invoked" 20 "endturn T5-extra"
nap 45
st

say "6. T6 冲层 -> 回合结束命中上限（不弹提示）"
give VILE_END
give VILE_BRAND
give VILE_WHISPER
play VILE_END "vile end \\+"
play VILE_BRAND "vile brand \\+"
play VILE_WHISPER "vile whisper \\+"
st
run "endturn" "vile thing: extra turn capped \\(2/2\\)" 90 "endturn T6 -> capped"
nap 45
st

say "7. 闪避流：疾影/回旋/侧步/影返 叠概率(基础10+斗篷5)；本场已有 VileLoop 继续叠层但不再额外回合"
run "t:dodgeinfo" "t:dodgeinfo chance=" 30 "dodgeinfo before"
give DODGE_INSTINCT
give DODGE_WHIRL
give DODGE_STEP
give DODGE_RETORT
play DODGE_INSTINCT "dodge instinct \\+10%"
play DODGE_WHIRL "whirl \\+4% dodge"
play DODGE_STEP "sidestep \\+5% dodge"
play DODGE_RETORT "dodge retort applied amt=3"
run "t:dodgeinfo" "t:dodgeinfo chance=" 30 "dodgeinfo 34"
st
run "endturn" "debug endturn invoked" 20 "endturn T7"
nap 45
st

say "8. T8 影返 x1 -> 6 层 + 回旋x2 + 侧步 -> 47%"
give DODGE_RETORT
give DODGE_WHIRL
give DODGE_WHIRL
give DODGE_STEP
play DODGE_RETORT "dodge retort applied amt=3"
play DODGE_WHIRL "whirl \\+4% dodge"
play DODGE_WHIRL "whirl \\+4% dodge"
play DODGE_STEP "sidestep \\+5% dodge"
run "t:dodgeinfo" "t:dodgeinfo chance=" 30 "dodgeinfo 47"
st
run "t:hand" "t:hand " 30 "hand before forcedodge"

say "9. 强制闪避 x2（同回合仅风铃抽 1 张，影返每次 6）+ 跨回合再触发"
run "t:forcedodge:on" "t:forcedodge force=True" 20 "forcedodge on"
run "hurt:10" "afterimage chime draw done=True" 40 "hurt#1 forced dodge (chime+retort)"
st
run "t:hand" "t:hand " 30 "hand after hurt#1"
run "hurt:10" "dodge! chance=47" 40 "hurt#2 forced dodge (retort only)"
nap 3
st
run "t:hand" "t:hand " 30 "hand after hurt#2"
run "endturn" "debug endturn invoked" 20 "endturn T8"
nap 45
st
run "hurt:10" "afterimage chime draw done=True" 40 "hurt#3 new turn forced dodge (chime+retort)"
st
run "t:hand" "t:hand " 30 "hand after hurt#3"
run "t:forcedodge:off" "t:forcedodge force=False" 20 "forcedodge off"

say "10. 影袭（闪避>=20% 二段）"
give SHADOW_STRIKE
play SHADOW_STRIKE "shadow strike dodge="
st

say "done fail=$fail"
exit "$fail"
