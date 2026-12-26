#!/usr/bin/env bash
# 吱咿 Zhiji —— O-80 旧档 CARD.BRACE 指纹门控 V2 回归（3.3.114+）
#
# 流程（全程隔离容器；只操作 ZHIJI_TESTENV/saves 与 evidence，不碰主机 Steam/真实存档）：
#   1. 由 --base（默认 r2-old-profile：3×STRIKE_IRONCLAD + 3×DEFEND_IRONCLAD + CARD.BRACE 的
#      3.3.86 前吱咿旧档）合成两个样本：
#        old : 原样复制。旧档指纹成立（牌组含旧铁甲基础牌）→ STRIKE/DEFEND/BRACE 全部迁为 ZHIJI_*。
#        new : 用 tools/oldsave.py 去掉旧铁甲基础牌、补 3×ZHIJI_STRIKE + 3×ZHIJI_DEFEND（保留 CARD.BRACE），
#              模拟 3.3.86+ 吱咿牌组 + 从奖励/三选一拿到的 v0.115 原版 Brace（无旧档指纹）→ 必须保留原版 BRACE。
#   2. 逐样本隔离启动 → press:continue → 等 legacy migrate done / CombatRoom → t:legacy + t:dumpdeck，
#      复制 game.log/存档/截图到 evidence/，停容器。期望值由样本牌组 JSON 在启动前离线推导。
#   3. 任一断言 FAIL 退出码非 0。--prepare-only 只合成样本并打印推导期望（离线预检，不启动容器）。
#
# 用法：
#   tools/oldsave-brace-regress.sh [--base r2-old-profile] [--session o80brace] [--wait 360] \
#                                  [--cmd-wait 180] [--report FILE] [--prepare-only]
#   tools/v2.sh regress-brace [同上参数]
#   ZHIJI_TESTENV=/home/firefly/zhiji-testenv-gpu tools/oldsave-brace-regress.sh ...  # GPU 环境（base 需先复制到该环境）
#
# 注意：
#   - --base 必须含至少一张旧铁甲基础牌与至少一张 CARD.BRACE（旧档指纹 + 迁移对象），否则准备阶段报错退出。
#   - 容器启动/读档在共享负载下可能很慢；--wait 默认 360s，可用 --wait 840 放宽。
#   - 脚本断言 t:legacy 的 nonZhiji = 原版 BRACE 保留数（该 base 除 Brace 外均为吱咿自有卡）。
#   - 本脚本只适用于 3.3.114+（已含 O-80 指纹门控）；在 3.3.113 及更早版本上 `new` 样本会把 CARD.BRACE
#     迁成 ZHIJI_BRACE（预期 FAIL），不能用来判定冻结的 3.3.113 RC。
set -uo pipefail

ROOT="${ZHIJI_ROOT:-/home/firefly/zhiji-project}"
TESTENV="${ZHIJI_TESTENV:-/home/firefly/zhiji-testenv}"
BASE="r2-old-profile"
SESSION="o80brace"
WAIT="360"
CMD_WAIT="180"
REPORT=""
PREPARE_ONLY=0

while [ $# -gt 0 ]; do
    case "$1" in
        --base) BASE="${2:?--base needs a profile name}"; shift 2 ;;
        --session) SESSION="${2:?--session needs a value}"; shift 2 ;;
        --wait) WAIT="${2:?--wait needs seconds}"; shift 2 ;;
        --cmd-wait) CMD_WAIT="${2:?--cmd-wait needs seconds}"; shift 2 ;;
        --report) REPORT="${2:?--report needs a path}"; shift 2 ;;
        --prepare-only) PREPARE_ONLY=1; shift ;;
        -h|--help) sed -n '2,23p' "$0"; exit 0 ;;
        *) echo "oldsave-brace-regress: unknown option '$1'" >&2; exit 2 ;;
    esac
done

OLD_SESSION="${SESSION}-old"
NEW_SESSION="${SESSION}-new"
OLD_PROFILE="obr-${SESSION}-old-profile"
NEW_PROFILE="obr-${SESSION}-new-profile"
STAMP="$(date +%Y%m%d-%H%M%S)"
EV="${TESTENV}/evidence/oldsave-brace-${SESSION}-${STAMP}"
[ -n "$REPORT" ] || REPORT="${TESTENV}/evidence/oldsave-brace-${SESSION}-${STAMP}.txt"
mkdir -p "$EV"
fail=0
report() { echo "$*" | tee -a "$REPORT"; }

stop_sample() {
    V2_SESSION="$1" V2_PROFILE="$2" "$ROOT/tools/v2.sh" stop >/dev/null 2>&1 || true
}
cleanup() {
    stop_sample "$OLD_SESSION" "$OLD_PROFILE"
    stop_sample "$NEW_SESSION" "$NEW_PROFILE"
}
[ "$PREPARE_ONLY" = 1 ] || trap cleanup EXIT

[ -d "$TESTENV/saves/$BASE" ] || { echo "oldsave-brace-regress: base profile missing: $TESTENV/saves/$BASE" >&2; exit 2; }

report "# zhiji oldsave BRACE fingerprint regression $(date '+%F %T') base=$BASE session=$SESSION wait=$WAIT"
report "# evidence: $EV"

# --- 1) base 预检：旧铁甲基础牌 + CARD.BRACE 必须都存在；记录 FleshStilts 数（t:legacy fleshRelics）---
base_info=$(python3 - "$TESTENV/saves/$BASE" <<'PY'
import json, sys
from pathlib import Path
root = Path(sys.argv[1])
hits = sorted(root.glob("**/current_run.save"))
hits = [p for p in hits if "modded" in p.parts] or hits
if not hits:
    print("ERROR no current_run.save"); sys.exit(0)
try:
    doc = json.loads(hits[0].read_text(encoding="utf-8"))
except Exception as e:
    print("ERROR " + str(e)); sys.exit(0)
pl = (doc.get("players") or [{}])[0]
ids = [c.get("id", "") for c in (pl.get("deck") or []) if isinstance(c, dict)]
flesh = sum(1 for r in (pl.get("relics") or []) if isinstance(r, dict) and r.get("id") == "RELIC.FLESH_STILTS")
print("OK total=%d strike=%d defend=%d brace=%d flesh=%d" % (
    len(ids), ids.count("CARD.STRIKE_IRONCLAD"), ids.count("CARD.DEFEND_IRONCLAD"), ids.count("CARD.BRACE"), flesh))
PY
)
report "base | $base_info"
case "$base_info" in
    OK\ total=*) ;;
    *) report "FAIL prepare | base unreadable: $base_info"; exit 2 ;;
esac
b_strike=$(printf '%s' "$base_info" | sed -n 's/.* strike=\([0-9]*\).*/\1/p')
b_defend=$(printf '%s' "$base_info" | sed -n 's/.* defend=\([0-9]*\).*/\1/p')
b_brace=$(printf '%s' "$base_info" | sed -n 's/.* brace=\([0-9]*\).*/\1/p')
if [ $((b_strike + b_defend)) -eq 0 ] || [ "$b_brace" -eq 0 ]; then
    report "FAIL prepare | base needs legacy Ironclad basics + CARD.BRACE (strike=$b_strike defend=$b_defend brace=$b_brace)"
    exit 2
fi

# --- 2) 合成样本（先旧后新；new 去旧基础牌、补自有基础牌、保留 BRACE）---
if ! python3 "$ROOT/tools/oldsave.py" --testenv "$TESTENV" --base "$BASE" --name "$OLD_PROFILE" --force >>"$REPORT" 2>&1; then
    report "FAIL prepare | old sample: oldsave.py failed"; exit 2
fi
if ! python3 "$ROOT/tools/oldsave.py" --testenv "$TESTENV" --base "$BASE" --name "$NEW_PROFILE" --force \
        --remove-card STRIKE_IRONCLAD --remove-card DEFEND_IRONCLAD \
        --add-card ZHIJI_STRIKE --add-card ZHIJI_STRIKE --add-card ZHIJI_STRIKE \
        --add-card ZHIJI_DEFEND --add-card ZHIJI_DEFEND --add-card ZHIJI_DEFEND >>"$REPORT" 2>&1; then
    report "FAIL prepare | new sample: oldsave.py failed (base must contain STRIKE_IRONCLAD + DEFEND_IRONCLAD)"; exit 2
fi

# --- 3) 由样本牌组 JSON 推导迁移后期望（old=指纹成立；new=指纹不成立）---
if ! python3 - "$TESTENV/saves/$OLD_PROFILE" "$TESTENV/saves/$NEW_PROFILE" >"$EV/expected.env" <<'PY'
import json, sys
from pathlib import Path

def deck_of(root):
    hits = sorted(Path(root).glob("**/current_run.save"))
    hits = [p for p in hits if "modded" in p.parts] or hits
    if not hits:
        raise SystemExit("no current_run.save under " + root)
    doc = json.loads(hits[0].read_text(encoding="utf-8"))
    return (doc.get("players") or [{}])[0]

def emit(prefix, root):
    pl = deck_of(root)
    ids = [c.get("id", "") for c in (pl.get("deck") or []) if isinstance(c, dict)]
    nS = ids.count("CARD.STRIKE_IRONCLAD")
    nD = ids.count("CARD.DEFEND_IRONCLAD")
    nB = ids.count("CARD.BRACE")
    zS = ids.count("CARD.ZHIJI_STRIKE")
    zD = ids.count("CARD.ZHIJI_DEFEND")
    zB = ids.count("CARD.ZHIJI_BRACE")
    flesh = sum(1 for r in (pl.get("relics") or []) if isinstance(r, dict) and r.get("id") == "RELIC.FLESH_STILTS")
    fp = 1 if (nS + nD) > 0 else 0
    # 迁移后预期（与 LegacyDeckRules.TargetOf 一致）
    vals = {
        "TOTAL": len(ids),
        "FINGERPRINT": fp,
        "LEGACY_BASICS_PRE": nS + nD,
        "OLD_BRACE_PRE": nB,
        "MIG_CARDS": (nS + nD + nB) if fp else 0,
        "MIG_S": nS,
        "MIG_D": nD,
        "BRACE_MIG": nB if fp else 0,
        "KEPT": 0 if fp else nB,
        "ZH_S": zS + nS,
        "ZH_D": zD + nD,
        "ZH_B": zB + (nB if fp else 0),
        "OLD_BRACE_POST": 0 if fp else nB,
        "NON_ZHIJI": 0 if fp else nB,
        "FLESH": flesh,
    }
    for k, v in vals.items():
        print(f"{prefix}_{k}={v}")

emit("OLD", sys.argv[1])
emit("NEW", sys.argv[2])
PY
then
    report "FAIL prepare | cannot derive expectations from prepared saves"; exit 2
fi
# shellcheck disable=SC1091
source "$EV/expected.env"
cat "$EV/expected.env" >>"$REPORT"

# 自检：new 必须无旧基础牌且指纹为 0；old 必须含旧基础牌且指纹为 1
if [ "$NEW_FINGERPRINT" != "0" ] || [ "$NEW_LEGACY_BASICS_PRE" != "0" ] || [ "$NEW_OLD_BRACE_PRE" -lt 1 ]; then
    report "FAIL prepare | new sample unexpected: $(grep '^NEW_' "$EV/expected.env" | tr '\n' ' ')"; exit 2
fi
if [ "$OLD_FINGERPRINT" != "1" ] || [ "$OLD_LEGACY_BASICS_PRE" -lt 1 ] || [ "$OLD_OLD_BRACE_PRE" -lt 1 ]; then
    report "FAIL prepare | old sample unexpected: $(grep '^OLD_' "$EV/expected.env" | tr '\n' ' ')"; exit 2
fi
report "# prepared | old=$OLD_PROFILE (fingerprint=1) new=$NEW_PROFILE (fingerprint=0)"

if [ "$PREPARE_ONLY" = 1 ]; then
    report "prepare-only: samples ready -> $EV/expected.env (not starting containers)"
    report "oldsave-brace-regress: PREPARED -> $REPORT"
    exit 0
fi

# --- 4) 逐样本启动/读档/断言 ---
check_count() { # $1 label, $2 file, $3 fixed substring, $4 want count
    local got
    got=$(grep -cF -- "$3" "$2" || true)
    if [ "$got" = "$4" ]; then
        report "PASS $1 | [$3] x$got"
    else
        report "FAIL $1 | [$3] x$got want $4"
        fail=1
    fi
}

run_sample() {
    # $1 label(old|new), $2 session, $3 profile
    # 期望值取 OLD_*/NEW_* 环境变量（由 expected.env 提供）
    local label="$1" sess="$2" prof="$3"
    local total mig_cards mig_s mig_d brace_mig kept zh_s zh_d zh_b old_brace non_zhiji flesh fp
    if [ "$label" = "old" ]; then
        total=$OLD_TOTAL; mig_cards=$OLD_MIG_CARDS; mig_s=$OLD_MIG_S; mig_d=$OLD_MIG_D
        brace_mig=$OLD_BRACE_MIG; kept=$OLD_KEPT; zh_s=$OLD_ZH_S; zh_d=$OLD_ZH_D; zh_b=$OLD_ZH_B
        old_brace=$OLD_OLD_BRACE_POST; non_zhiji=$OLD_NON_ZHIJI; flesh=$OLD_FLESH; fp=$OLD_FINGERPRINT
    else
        total=$NEW_TOTAL; mig_cards=$NEW_MIG_CARDS; mig_s=$NEW_MIG_S; mig_d=$NEW_MIG_D
        brace_mig=$NEW_BRACE_MIG; kept=$NEW_KEPT; zh_s=$NEW_ZH_S; zh_d=$NEW_ZH_D; zh_b=$NEW_ZH_B
        old_brace=$NEW_OLD_BRACE_POST; non_zhiji=$NEW_NON_ZHIJI; flesh=$NEW_FLESH; fp=$NEW_FINGERPRINT
    fi
    local dest="$EV/$label" line gl dd_out dd_rc
    mkdir -p "$dest"
    report "== $label session=$sess profile=$prof total=$total fingerprint=$fp migCards=$mig_cards kept=$kept"

    if ! V2_SESSION="$sess" V2_PROFILE="$prof" "$ROOT/tools/v2.sh" start >"$dest/start.log" 2>&1; then
        report "FAIL $label | start failed (see $dest/start.log)"
        tail -n 8 "$dest/start.log" >>"$REPORT" 2>/dev/null || true
        fail=1
        stop_sample "$sess" "$prof"
        return
    fi
    if line=$(V2_SESSION="$sess" V2_PROFILE="$prof" "$ROOT/tools/v2.sh" cmd "press:continue" "legacy migrate done cards=" "$WAIT" 2>>"$dest/continue.err"); then
        report "PASS $label | continue -> $(printf '%s' "$line" | tail -n 1 | sed 's/^\[zhiji\] //')"
    else
        report "FAIL $label | press:continue did not log /legacy migrate done/ within ${WAIT}s"
        fail=1
    fi
    if line=$(V2_SESSION="$sess" V2_PROFILE="$prof" "$ROOT/tools/v2.sh" wait "room entered: CombatRoom" "$WAIT" 2>>"$dest/wait.err"); then
        report "PASS $label | $(printf '%s' "$line" | tail -n 1 | sed 's/^\[zhiji\] //')"
    else
        report "FAIL $label | room entered: CombatRoom not logged within ${WAIT}s"
        fail=1
    fi
    if line=$(V2_SESSION="$sess" V2_PROFILE="$prof" "$ROOT/tools/v2.sh" cmd "t:legacy" "t:legacy total=$total " "$CMD_WAIT" 2>>"$dest/tlegacy.err"); then
        report "t:legacy | $(printf '%s' "$line" | tail -n 1 | sed 's/^\[zhiji\] //')"
    else
        report "FAIL $label | t:legacy not logged within ${CMD_WAIT}s"
        fail=1
    fi
    if line=$(V2_SESSION="$sess" V2_PROFILE="$prof" "$ROOT/tools/v2.sh" cmd "t:dumpdeck" "t:dumpdeck n=$total " "$CMD_WAIT" 2>>"$dest/dumpdeck.err"); then
        report "t:dumpdeck | $(printf '%s' "$line" | tail -n 1 | sed 's/^\[zhiji\] //')"
    else
        report "FAIL $label | t:dumpdeck not logged within ${CMD_WAIT}s"
        fail=1
    fi
    V2_SESSION="$sess" V2_PROFILE="$prof" "$ROOT/tools/v2.sh" shot "$dest/final.png" >/dev/null 2>&1 || true
    V2_SESSION="$sess" V2_PROFILE="$prof" "$ROOT/tools/v2.sh" evidence "$dest" >/dev/null 2>&1 || true
    stop_sample "$sess" "$prof"

    gl="$dest/game.log"
    if [ ! -f "$gl" ]; then
        report "FAIL $label | evidence game.log missing ($gl)"
        fail=1
        return
    fi
    # 迁移计数/日志（指纹成立 → 迁移；不成立 → 保留原版）
    if grep -qF -- "legacy migrate done cards=${mig_cards} bags=" "$gl"; then
        report "PASS $label | $(grep -F -- "legacy migrate done cards=${mig_cards} bags=" "$gl" | tail -n 1 | sed 's/^\[zhiji\] //')"
    else
        report "FAIL $label | missing [legacy migrate done cards=${mig_cards} bags=]"
        fail=1
    fi
    check_count "$label" "$gl" "legacy migrate: STRIKE_IRONCLAD -> ZHIJI_STRIKE" "$mig_s"
    check_count "$label" "$gl" "legacy migrate: DEFEND_IRONCLAD -> ZHIJI_DEFEND" "$mig_d"
    check_count "$label" "$gl" "legacy migrate: BRACE -> ZHIJI_BRACE" "$brace_mig"
    check_count "$label" "$gl" "legacy migrate: kept CARD.BRACE as vanilla (no legacy basic fingerprint)" "$kept"
    # t:legacy 逐字段
    legacy_pat="t:legacy total=${total} oldBasics=0 oldBrace=${old_brace} nonZhiji=${non_zhiji} zhijiStrike=${zh_s} zhijiDefend=${zh_d} zhijiBrace=${zh_b} playerBagFlesh=False sharedBagFlesh=False fleshRelics=${flesh}$"
    if grep -Eq -- "$legacy_pat" "$gl"; then
        report "PASS $label | $(grep -E -- "$legacy_pat" "$gl" | tail -n 1 | sed 's/^\[zhiji\] //')"
    else
        report "FAIL $label | t:legacy want: $legacy_pat"
        fail=1
    fi
    # t:dumpdeck 逐计数（BRACE 原版 vs ZHIJI_BRACE 区分；旧基础牌必须 0）
    dd_out=$(python3 - "$gl" "$label" "$total" "$zh_s" "$zh_d" "$zh_b" "$old_brace" <<'PY' 2>&1
import re, sys
gl, label = sys.argv[1], sys.argv[2]
total, zs, zd, zb, ob = [int(x) for x in sys.argv[3:8]]
line = None
for l in open(gl, encoding="utf-8", errors="replace"):
    if re.search(r"t:dumpdeck n=\d+ \[[^\]]*\]", l):
        line = l
if line is None:
    print(f"FAIL {label} dumpdeck | line missing")
    sys.exit(1)
m = re.search(r"t:dumpdeck n=(\d+) \[([^\]]*)\]", line)
ids = m.group(2).split()
want = {
    "ZHIJI_STRIKE": zs,
    "ZHIJI_DEFEND": zd,
    "ZHIJI_BRACE": zb,
    "BRACE": ob,
    "STRIKE_IRONCLAD": 0,
    "DEFEND_IRONCLAD": 0,
}
bad = [f"{k} got={ids.count(k)} want={v}" for k, v in want.items() if ids.count(k) != v]
if len(ids) != total:
    bad.append(f"total got={len(ids)} want={total}")
summary = " ".join(f"{k}={ids.count(k)}" for k in want)
if bad:
    print(f"FAIL {label} dumpdeck | n={len(ids)} {summary} | " + "; ".join(bad))
    sys.exit(1)
print(f"PASS {label} dumpdeck | n={len(ids)} {summary}")
PY
) && dd_rc=0 || dd_rc=$?
    report "$dd_out"
    [ "$dd_rc" = 0 ] || fail=1
}

run_sample "old" "$OLD_SESSION" "$OLD_PROFILE"
run_sample "new" "$NEW_SESSION" "$NEW_PROFILE"

# 清理残留检查（本轮容器已停；只看本脚本的两个会话）
left=""
for sess in "$OLD_SESSION" "$NEW_SESSION"; do
    if podman container exists "sts2-headless-${sess}" 2>/dev/null; then left="$left sts2-headless-${sess}"; fi
done
if [ -n "$left" ]; then
    report "FAIL cleanup | containers still present:$left"
    fail=1
else
    report "PASS cleanup | containers stopped ($OLD_SESSION, $NEW_SESSION)"
fi

if [ "$fail" = 0 ]; then
    report "oldsave-brace-regress: PASS -> $REPORT"
else
    report "oldsave-brace-regress: FAIL -> $REPORT"
fi
exit "$fail"
