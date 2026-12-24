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
        "$TESTENV/bin/start.sh" --session "$SESSION" \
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
    *)
        sed -n '2,24p' "$0"
        exit 2
        ;;
esac
