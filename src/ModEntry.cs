using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;

namespace Zhiji
{
    public static class ZLog
    {
        const string AndroidDir = "/storage/emulated/0/Android/data/com.megacrit.sts2re/files";

        // ===== 缓冲写入（3.3.15）=====
        // 原来每行 File.AppendAllText 一次 open/write/close；长局 1600+ 行，在手机上累积成 I/O 抖动。
        // 现在攒到 8KB 或每 1s 刷一次；异常/关键行立即刷，保证崩溃时也留有现场。
        static readonly System.Text.StringBuilder _buf = new System.Text.StringBuilder();
        static readonly object _bufLock = new object();
        static long _lastFlushMs;
        public static long FlushCount;
        public static long LinesWritten;
        // 3.3.69（O-46 审计）：离线反射工具（tools/audit）没有 Godot 引擎，调用 Godot.GD.Print 会段错误。
        // 审计时置 true 静默日志；游戏内始终为 false。
        public static bool Muted;
        static readonly string[] Quiet = { "sync pulse", "famine preview", "autotest probe", "engine log copied", "engine log not found", "relic packed path", "patched-pre", "patched-post", "debug: cmd" };

        // 日志目录按平台解析（254.3 的 Windows 跳过保留；3.3.2 起 Linux/PC 也落盘，方便无头测试）
        static string _logDir;
        static bool _logDirDone;
        static string LogDir()
        {
            if (_logDirDone) return _logDir;
            _logDirDone = true;
            try
            {
                string os = Godot.OS.GetName();
                if (os == "Android")
                {
                    _logDir = AndroidDir;
                }
                else if (os == "Windows")
                {
                    _logDir = null;   // 保持 254.3：Windows 不再逐行写文件
                }
                else
                {
                    // Linux/其他桌面：user:// 即 ~/.local/share/<游戏名>
                    var ud = Godot.OS.GetUserDataDir();
                    if (!string.IsNullOrEmpty(ud))
                    {
                        try { System.IO.Directory.CreateDirectory(ud); } catch { }
                        _logDir = ud;
                    }
                }
            }
            catch { _logDir = null; }
            return _logDir;
        }

        public static string LogDirPublic() { return LogDir(); }

        static void Flush(string path, bool evenIfEmpty)
        {
            try
            {
                if (_buf.Length == 0 && !evenIfEmpty) return;
                if (_buf.Length == 0) return;
                System.IO.File.AppendAllText(path, _buf.ToString());
                _buf.Clear();
                _lastFlushMs = System.Environment.TickCount64;
                FlushCount++;
            }
            catch { }
        }

        // 3.3.60：无头测试/长局时，最后一条日志可能一直留在 8KB 缓冲里（只有下一条 W 才会触发 >1s 刷新）。
        // 由每帧 DebugHotkeyTick 调用：缓冲非空且距上次落盘 >1s 就刷盘，保证日志证据及时完整。
        public static void TickFlush()
        {
            try
            {
                if (_buf.Length == 0) return;
                if (System.Environment.TickCount64 - _lastFlushMs < 1000) return;
                var dir = LogDir();
                if (dir == null) return;
                lock (_bufLock) Flush(System.IO.Path.Combine(dir, "zhiji_log.txt"), false);
            }
            catch { }
        }

        public static void W(string s)
        {
            if (Muted) return;
            bool quiet = false;
            try { foreach (var q in Quiet) if (s.StartsWith(q)) { quiet = true; break; } } catch { }
            if (!quiet) { try { Godot.GD.Print("[zhiji] " + s); } catch { } }
            if (quiet) return;
            try
            {
                var dir = LogDir();
                if (dir == null) return;
                var path = System.IO.Path.Combine(dir, "zhiji_log.txt");
                // 4MB 上限：长局/长测时避免日志无限增长（轮转成 .old，只留一份）
                try
                {
                    var fi = new System.IO.FileInfo(path);
                    if (fi.Exists && fi.Length > 4 * 1024 * 1024)
                    {
                        Flush(path, true);
                        var old = System.IO.Path.Combine(dir, "zhiji_log.old.txt");
                        try { System.IO.File.Delete(old); } catch { }
                        System.IO.File.Move(path, old);
                    }
                }
                catch { }
                lock (_bufLock)
                {
                    _buf.Append('[').Append(DateTime.Now.ToString("HH:mm:ss.fff")).Append("] ").Append(s).Append('\n');
                    LinesWritten++;
                    bool urgent = s.Contains("fail") || s.Contains("exception") || s.Contains("Fail")
                        || s.StartsWith("entry build") || s.Contains("defeat") || s.Contains("death settle")
                        || s.Contains("force finish");
                    long nowMs = System.Environment.TickCount64;
                    if (urgent || _buf.Length > 8192 || nowMs - _lastFlushMs > 1000)
                        Flush(path, false);
                }
            }
            catch { }
        }
    }

    public static class ZhijiHooks
    {
        static readonly System.Random _autoRng = new System.Random();
        // 渗血目标选择独立随机源（不与奖励偏向/自动出牌共用）
        static readonly System.Random _seepRng = new System.Random();

        public static void OnCombatSetUp()
        {
            ZhijiStore.ResetAll();
            try { Visuals.HideDeathSprite("combat setup"); } catch { }
            try
            {
                var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                var rs = rm != null ? rm.DebugOnlyGetState() : null;
                if (rs != null && rs.Players != null && rs.Players.Count > 0)
                {
                    var pl = rs.Players[0];
                    if (pl.Relics != null && pl.Relics.Any(r => r is CrimsonCradle))
                    {
                        ZhijiStore.Of(pl).AddPulse(3);
                        ZLog.W("crimson cradle: +3 pulse at combat start");
                    }
                    if (pl.Relics != null && pl.Relics.Any(r => r is VileCrown))
                    {
                        _ = MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<VileThingPower>(null, pl.Creature, 2m, pl.Creature, null, true);
                        ZLog.W("vile crown: +2 vile at combat start");
                    }
                    if (pl.Relics != null && pl.Relics.Any(r => r is ForeseeCharm))
                    {
                        // 3.3.85：先见之匣——战斗开始 1 层【预判】（与受击/预兆共用同一能力层数）
                        _ = MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<ForetellPower>(null, pl.Creature, 1m, pl.Creature, null, true);
                        ZLog.W("foresee charm: +1 foretell at combat start");
                    }
                }
            }
            catch { }
        }

        public static void OnPlayerTurnStart(Player player)
        {
            if (player == null) return;
            try { if (player.Character == null || player.Character.Id.Entry != "ZHIJI") return; } catch { return; }
            // 同一回合只初始化一次（防止 SetupPlayerTurn 与战斗初始化兜底重复触发）
            try
            {
                int turnNow = player.PlayerCombatState != null ? player.PlayerCombatState.TurnNumber : -1;
                var stD = ZhijiStore.Of(player);
                if (turnNow >= 0 && stD.LastInitTurn == turnNow) { ZLog.W("turn init skipped dup turn=" + turnNow); return; }
                stD.LastInitTurn = turnNow;
            }
            catch { }
            // 玩家已经死亡：不要再跑回合逻辑，并主动补一次死亡结算
            try
            {
                if (player.Creature == null || player.Creature.IsDead || (int)player.Creature.CurrentHp <= 0)
                {
                    var stDead = ZhijiStore.Of(player);
                    stDead.AutoPlayPending = false;
                    ZhijiPatcher.EnsureDeathSettled(player, "turn-start");
                    ZLog.W("turn start skipped (player dead)");
                    return;
                }
            }
            catch { }
            var st = ZhijiStore.Of(player);
            // 红神形态：缝补血肉，每回合回复 2 点生命
            try
            {
                if (st.Form == ZhijiForm.RedGod && player.Creature != null && player.Creature.CurrentHp < player.Creature.MaxHp)
                {
                    player.Creature.HealInternal(3);
                    ZLog.W("red god regen +3");
                }
            }
            catch { }
            if (player.Relics != null && Enumerable.Any(player.Relics, r => r is FleshStilts))
                st.AddPulse(1);   // 被动再削：+2 -> +1，变身速度交给卡片

            var state = player.Creature != null ? player.Creature.CombatState : null;
            if (state == null) return;
            // 3.3.61（O-14）：召唤物已统一为引擎 Osty「血肉」，旧 MinionHp 双槽删除。
            // 卡面承诺的每回合咬击（开饭铃 +4）与资源回流在这里对 Osty 结算：+1 搏动 / -1 饥饿。
            try
            {
                var osty = player.Osty;
                if (osty != null && !osty.IsDead && osty.CurrentHp > 0 && state.Enemies != null)
                {
                    int atk = 3;
                    bool bell = false;
                    try { bell = player.Relics != null && player.Relics.Any(r => r is DinnerBell); } catch { }
                    if (bell) atk += 4;
                    foreach (var enemy in state.Enemies)
                    {
                        if (enemy == null || enemy.IsDead) continue;
                        enemy.LoseHpInternal(atk);
                        st.AddPulse(1);   // 3.3.19：召唤物输出计入搏动，召唤流也能过饥饿
                        st.AddHunger(-1);  // 3.3.20：咬一口也在"进食"，饥饿下降
                        ZLog.W("osty bite=" + atk + " hp=" + osty.CurrentHp + "/" + osty.MaxHp + (bell ? " dinner bell+4" : "") + " pulse+1 hunger-1");
                        break;
                    }
                }
            }
            catch (Exception eM) { ZLog.W("osty bite fail " + eM.Message); }

            // 常态代价：按饥饿百分比自流血（每回合，寿衣/红神/回落中不触发）
            try
            {
                if (st.Form == ZhijiForm.Normal && !st.GoldShroud && !st.PendingRevert && !st.Restoring && st.Hunger > 0)
                {
                    int maxHp = (int)player.Creature.MaxHp;
                    // 3.3.109：饥约 2 级「饥肠」6%→7%（有血肉仍减半）；与预览/调试共用 ZhijiContract.SelfK。
                    bool hasPet = player.Osty != null && !player.Osty.IsDead && player.Osty.CurrentHp > 0;
                    double selfK = ZhijiContract.SelfK(ZhijiContract.LevelOf(player), hasPet);
                    int loss = (int)System.Math.Ceiling(maxHp * (st.Hunger / 100.0) * selfK);
                    // 3.3.20（U9）：封顶，避免"拖长战局被自损暴毙"的设计漏洞
                    int capLoss = (int)System.Math.Ceiling(maxHp * 0.08);
                    if (loss > capLoss) loss = capLoss;
                    if (loss > 0)
                    {
                        decimal hpBefore = player.Creature.CurrentHp;
                        ZhijiPatcher.BypassStand = true;
                        player.Creature.LoseHpInternal(loss);
                        ZhijiPatcher.BypassStand = false;
                        // 3.3.21（N1/U9）：引擎会把玩家的 HP 损失钳在 1 —— 自损永远打不死人，
                        // 导致"对爆"流派零风险（玩家只会抓抽卡+直伤）。这里让饥饿真正致命。
                        if (loss >= hpBefore && !player.Creature.IsDead && (int)player.Creature.CurrentHp > 0)
                        {
                            player.Creature.SetCurrentHpInternal(0);
                            ZLog.W("hunger bleed LETHAL: hunger=" + st.Hunger + " loss=" + loss + " hp " + hpBefore + " -> 0");
                            ZhijiPatcher.EnsureDeathSettled(player, "famine");
                        }
                        else ZLog.W("hunger bleed: hunger=" + st.Hunger + " loss=" + loss + " hp=" + player.Creature.CurrentHp);
                    }
                }
            }
            catch (Exception eHG) { ZLog.W("hunger bleed fail " + eHG.Message); }
            // 饥饿契约（能力牌）：每回合开始额外饥饿
            try
            {
                int pact = player.Creature != null ? player.Creature.GetPowerAmount<HungerPactPower>() : 0;
                if (pact > 0) { st.AddHunger(pact); ZLog.W("hunger pact +" + pact + " hunger"); }
            }
            catch { }
            // 暴食本能（能力牌）：红神形态每回合 +自助餐
            try
            {
                int glut = player.Creature != null ? player.Creature.GetPowerAmount<GluttonInstinctPower>() : 0;
                if (glut > 0 && st.Form == ZhijiForm.RedGod) { st.AddFeast(glut); ZLog.W("glutton instinct +" + glut + " feast"); }
            }
            catch { }
            // 秋收（能力牌，3.3.81）：幼年形态每回合开始 +收割（红神形态不触发，避免加速已有 +15/牌的 Harvest）
            try
            {
                int autumn = player.Creature != null ? player.Creature.GetPowerAmount<AutumnHarvestPower>() : 0;
                if (autumn > 0 && st.Form == ZhijiForm.Normal)
                {
                    int beforeReap = st.Reap;
                    st.AddReap(autumn);
                    ZLog.W("autumn harvest +" + autumn + " reap " + beforeReap + " -> " + st.Reap);
                }
            }
            catch { }
            // 不灭血肉（失控之心）：用原版 Osty——没有就召唤，有就 +1 生命
            try
            {
                bool unboundFlesh = player.Relics != null && player.Relics.Any(r => r is UnboundHeart);
                if (unboundFlesh)
                {
                    bool alive = player.Osty != null && !player.Osty.IsDead && player.Osty.CurrentHp > 0;
                    if (!alive)
                    {
                        // 眷属复活：每场第一次免费，之后消耗 2 自助餐
                        bool blocked = false;
                        if (st.Vassal)
                        {
                            if (!st.VassalFreeRevive) st.VassalFreeRevive = true;
                            else if (st.Feast >= 2) { st.Feast -= 2; ZLog.W("vassal revive cost feast-2"); }
                            else { ZLog.W("vassal revive blocked (feast<2)"); blocked = true; }
                        }
                        int actIdx = 0;
                        try { actIdx = player.RunState.CurrentActIndex; } catch { }
                        int actHp = 4 + (actIdx + 1) * 2;
                        int baseHp = System.Math.Max(actHp, System.Math.Min(20, actHp + st.Feast / 4));
                        int bellHp = ZhijiStore.DinnerBellBonus(player);
                        if (bellHp > 0) baseHp += bellHp;
                        // 3.3.63（R9-02）：自动复活也是“召唤血肉”，应与卡牌召唤一致吃红神之心的 +50%（上限60）
                        // 与一次性的 +10 进化成长；否则同一条规则在复活动线上消失（V2 复现：Osty 16/16 而非 34/34）。
                        bool hasRedHeart = player.Relics != null && player.Relics.Any(r => r is RedGodHeart);
                        bool growInSummon = false;
                        if (hasRedHeart)
                        {
                            baseHp = System.Math.Min(60, baseHp + baseHp / 2);
                            if (!ZhijiRun.Has(player, ZhijiRun.VassalGrown))
                            {
                                baseHp += 10;
                                growInSummon = true;
                            }
                        }
                        if (!blocked)
                        {
                            try
                            {
                                MegaCrit.Sts2.Core.GameActions.Multiplayer.PlayerChoiceContext ctxA = new MegaCrit.Sts2.Core.GameActions.Multiplayer.ThrowingPlayerChoiceContext();
                                st.OstySummonPending = true;
                                var tA = MegaCrit.Sts2.Core.Commands.OstyCmd.Summon(ctxA, player, baseHp, null);
                                _ = tA.ContinueWith(x =>
                                {
                                    st.OstySummonPending = false;
                                    ZLog.W("unbound osty auto summon hp=" + baseHp + " ok=" + (x.Status == System.Threading.Tasks.TaskStatus.RanToCompletion));
                                });
                                if (growInSummon)
                                {
                                    ZhijiRun.Set(player, ZhijiRun.VassalGrown);
                                    st.Vassal = true;
                                    ZLog.W("vassal grow +10 baked into auto revive");
                                }
                            }
                            catch (Exception eOA) { st.OstySummonPending = false; ZLog.W("unbound osty summon fail " + eOA.GetBaseException().Message); }
                        }
                    }
                    else if (player.Osty.MaxHp < 40)
                    {
                        st.OstySummonPending = false;
                        player.Osty.SetMaxHpInternal(player.Osty.MaxHp + 1);
                        player.Osty.HealInternal(1);
                        ZLog.W("unbound osty grow +1 max=" + player.Osty.MaxHp);
                    }
                }
                // 3.3.67（O-43）：红神眷属/血神共鸣/号令不再要求失控之心。
                // 旧实现把它们误包在 `if (unboundFlesh)` 内，导致未选孵化的玩家
                // 打出号令/血神共鸣完全不触发；红神之心的眷属进化与自动攻击也随之失效。
                // 红神眷属：进化 + 每回合自动攻击
                try
                {
                    if (player.Relics != null && player.Relics.Any(r => r is RedGodHeart) && !st.Vassal)
                    {
                            st.Vassal = true;
                            if (!ZhijiRun.Has(player, ZhijiRun.VassalGrown))
                            {
                                bool grownNow = false;
                                try
                                {
                                    if (player.Osty != null && !player.Osty.IsDead)
                                    {
                                        // 3.3.67（O-39）：一次性 +10 也受血肉成长上限约束
                                        int vg = ZhijiStore.GrowOstyMaxHp(player, 10, 0);
                                        if (vg > 0) player.Osty.HealInternal(vg);
                                        grownNow = vg > 0 || (int)player.Osty.MaxHp >= ZhijiStore.OstyMaxHpCap(player);
                                        ZLog.W("vassal evolve grow +" + vg + " max=" + player.Osty.MaxHp);
                                    }
                                }
                                catch { }
                                // 3.3.63（R9-02）：只有真的加到血肉身上才记“已领取”；没有活着的血肉时留给下次召唤并入 +10。
                                if (grownNow)
                                {
                                    ZhijiRun.Set(player, ZhijiRun.VassalGrown);
                                    ZLog.W("vassal evolved: flesh -> red god vassal (+10 max)");
                                }
                                else ZLog.W("vassal evolve pending (no living osty), +10 will bake into next summon");
                            }
                            else
                            {
                                // 3.3.56：读档/重开后只恢复状态，不重复加最大生命
                                ZLog.W("vassal already grown (persisted), skip +10 max");
                            }
                        }
                        if (st.Vassal && !st.OstySummonPending && player.Osty != null && !player.Osty.IsDead && player.Osty.CurrentHp > 0)
                        {
                            var csV = player.Creature != null ? player.Creature.CombatState : null;
                            if (csV != null && csV.Enemies != null)
                                foreach (var enV in csV.Enemies)
                                {
                                    if (enV == null || enV.IsDead) continue;
                                    int biteV = System.Math.Max(4, (int)player.Osty.MaxHp / 3);
                                    enV.LoseHpInternal(biteV);
                                    ZLog.W("vassal bite=" + biteV);
                                    break;
                                }
                        }
                        if (st.Vassal && !st.OstySummonPending && player.Osty != null && !player.Osty.IsDead && player.Osty.CurrentHp > 0)
                        {
                            player.Osty.LoseHpInternal(2);
                            ZLog.W("vassal hunger -2");
                        }
                    }
                    catch { }
                    // 血神共鸣（3.3.67/O-37）：每层每回合一次，对全体敌人造成血肉最大生命 1/5 的伤害
                    try
                    {
                        int resN = player.Creature != null ? player.Creature.GetPowerAmount<ResonancePower>() : 0;
                        if (resN > 0 && !st.OstySummonPending && player.Osty != null && !player.Osty.IsDead && player.Osty.CurrentHp > 0)
                        {
                            var csR = player.Creature.CombatState;
                            if (csR != null && csR.Enemies != null)
                            {
                                int biteR = System.Math.Max(3, (int)player.Osty.MaxHp / 5);
                                int hitsR = 0;
                                for (int kR = 0; kR < resN; kR++)
                                {
                                    foreach (var enR in csR.Enemies)
                                    {
                                        if (enR == null || enR.IsDead) continue;
                                        enR.LoseHpInternal(biteR);
                                        hitsR++;
                                    }
                                }
                                ZLog.W("resonance aoe x" + resN + " bite=" + biteR + " hits=" + hitsR);
                            }
                        }
                    }
                    catch { }
                    // 号令（3.3.67/O-37）：每层每回合自动攻击一次（每次最大生命 1/4）
                    try
                    {
                        int cmdN = player.Creature != null ? player.Creature.GetPowerAmount<CommandPower>() : 0;
                        if (cmdN > 0 && !st.OstySummonPending && player.Osty != null && !player.Osty.IsDead && player.Osty.CurrentHp > 0)
                        {
                            var csA = player.Creature.CombatState;
                            if (csA != null && csA.Enemies != null)
                            {
                                int bite = System.Math.Max(3, (int)player.Osty.MaxHp / 4);
                                int bites = 0;
                                for (int kA = 0; kA < cmdN; kA++)
                                {
                                    MegaCrit.Sts2.Core.Entities.Creatures.Creature targetA = null;
                                    foreach (var en in csA.Enemies)
                                    {
                                        if (en == null || en.IsDead) continue;
                                        targetA = en;
                                        break;
                                    }
                                    if (targetA == null) break;
                                    targetA.LoseHpInternal(bite);
                                    bites++;
                                }
                                ZLog.W("command guest x" + cmdN + " bites=" + bites + " bite=" + bite + " max=" + player.Osty.MaxHp);
                            }
                        }
                    }
                    catch { }
            }
            catch { }
            // 失控症状：手不听使唤（永久红神 15%，force 时 100%）
            try
            {
                bool unboundAuto = player.Relics != null && player.Relics.Any(r => r is UnboundHeart);
                bool forceAuto = ZhijiStore.Once(player, "force_auto");
                if (unboundAuto && (forceAuto || _autoRng.Next(100) < 15))
                {
                    // 回合开始钩子早于能量重置，这里只挂起，等能量就绪后由 UI 定时器执行
                    st.AutoPlayPending = true;
                    ZLog.W("unbound auto play pending");
                }
            }
            catch { }
            // 永久红神：失控在烧她（每回合 2 点）
            try
            {
                bool unboundBurn = player.Relics != null && player.Relics.Any(r => r is UnboundHeart);
                if (unboundBurn && player.Creature != null)
                {
                    ZhijiPatcher.BypassStand = true;
                    player.Creature.LoseHpInternal(2);
                    ZhijiPatcher.BypassStand = false;
                    ZLog.W("unbound self burn 2");
                }
            }
            catch { }
            // 旧镰刀：每场战斗第一次回合开始，收割 +15（3.3.62：10→15，配合收割流补强）
            try
            {
                if (player.Relics != null && player.Relics.Any(r => r is OldScythe) && !ZhijiStore.Once(player, "old_scythe"))
                {
                    st.Reap = System.Math.Min(100, st.Reap + 15);
                    ZLog.W("old scythe +15 reap (" + st.Reap + ")");
                }
            }
            catch { }
            // 回刃石（3.3.63/R9-01）：每场战斗第一次回合开始 +10 收割；收割之镰的保留效果见 ReapScythe
            try
            {
                if (player.Relics != null && player.Relics.Any(r => r is Reapstone) && !ZhijiStore.Once(player, "reapstone"))
                {
                    st.Reap = System.Math.Min(100, st.Reap + 10);
                    ZLog.W("reapstone +10 reap (" + st.Reap + ")");
                }
            }
            catch { }
            // 干粮袋：每场战斗第一次回合开始，饥饿 -20 并回复 4
            try
            {
                if (player.Relics != null && player.Relics.Any(r => r is RationBag) && !ZhijiStore.Once(player, "ration_bag"))
                {
                    st.Hunger = System.Math.Max(0, st.Hunger - 20);
                    if (player.Creature != null) player.Creature.HealInternal(4);
                    ZLog.W("ration bag: hunger -20, heal 4");
                }
            }
            catch { }
            // 饥饿反噬：饥饿 >=75 时，每回合 +2 搏动但失去 3 生命（变身前的风险收益）
            try
            {
                if (st.Form == ZhijiForm.Normal && st.Hunger >= 75 && player.Creature != null)
                {
                    st.AddPulse(2);
                    ZhijiPatcher.BypassStand = true;
                    player.Creature.LoseHpInternal(3);
                    ZhijiPatcher.BypassStand = false;
                    ZLog.W("starvation surge: +2 pulse -3 hp (hunger=" + st.Hunger + ")");
                }
            }
            catch (Exception eSt) { ZLog.W("starvation surge fail " + eSt.Message); }
            // 饥饿律动（能力牌）：每回合开始获得搏动
            try
            {
                int rhythm = player.Creature != null ? player.Creature.GetPowerAmount<HungerRhythmPower>() : 0;
                if (rhythm > 0) { st.AddPulse(rhythm); ZLog.W("hunger rhythm +" + rhythm + " pulse"); }
            }
            catch { }
            // 卑贱循环（能力牌）：每回合自动叠层
            try
            {
                int loop = player.Creature != null ? player.Creature.GetPowerAmount<VileLoopPower>() : 0;
                if (loop > 0)
                {
                    _ = MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<VileThingPower>(null, player.Creature, loop, player.Creature, null, true);
                    ZLog.W("vile loop +" + loop + " vile");
                }
            }
            catch { }
            // 卑贱钱袋：本场第一回合 +1 层
            try
            {
                if (player.Relics != null && player.Relics.Any(r => r is VilePurse) && !ZhijiStore.Once(player, "vile_purse"))
                {
                    _ = MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<VileThingPower>(null, player.Creature, 1m, player.Creature, null, true);
                    ZLog.W("vile purse: +1 vile");
                }
            }
            catch { }
            // 饿钟：每回合饥饿 +1
            try
            {
                if (player.Relics != null && player.Relics.Any(r => r is HungerBell))
                {
                    st.AddHunger(1);
                    ZLog.W("hunger bell: +1 hunger");
                }
            }
            catch { }
            // 血之沙漏：本场第一回合对当前生命最高的敌人施加 4 层流血
            // 3.3.59（O-10）：与「漆黑餐巾」（全体 2 层）区分开，避免两件同稀有度遗物完全重复
            try
            {
                if (player.Relics != null && player.Relics.Any(r => r is BloodHourglass) && !ZhijiStore.Once(player, "blood_hourglass"))
                {
                    MegaCrit.Sts2.Core.Entities.Creatures.Creature pick = null;
                    if (state.Enemies != null)
                        foreach (var e in state.Enemies)
                            if (e != null && !e.IsDead && (pick == null || e.CurrentHp > pick.CurrentHp)) pick = e;
                    if (pick != null)
                    {
                        _ = MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<BleedPower>(null, pick, 4m, player.Creature, null, true);
                        ZLog.W("blood hourglass: 4 bleed to highest hp " + pick.Name);
                    }
                }
            }
            catch { }
            // 漆黑餐巾：战斗第一次回合开始时对所有敌人施加 2 层流血
            try
            {
                if (player.Relics != null && player.Relics.Any(r => r is BlackNapkin) && !ZhijiStore.Once(player, "black_napkin"))
                {
                    if (state.Enemies != null)
                        foreach (var e in state.Enemies)
                            if (e != null && !e.IsDead)
                                _ = MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<BleedPower>(null, e, 2m, player.Creature, null, true);
                    ZLog.W("black napkin: 2 bleed to all");
                }
            }
            catch (Exception eBN) { ZLog.W("black napkin fail " + eBN.Message); }
            // 猩红圣痕：红神形态每回合开始 +1 自助餐
            try
            {
                if (player.Relics != null && player.Relics.Any(r => r is Stigmata) && st.Form == ZhijiForm.RedGod)
                {
                    st.AddFeast(1);
                    ZLog.W("stigmata: +1 feast");
                }
            }
            catch { }
            // 战纹章：红神形态每回合 +2 自助餐
            try
            {
                if (player.Relics != null && player.Relics.Any(r => r is WarSigil) && st.Form == ZhijiForm.RedGod)
                {
                    st.AddFeast(2);
                    ZLog.W("war sigil +2 feast");
                }
            }
            catch { }
            // 守纹章：红神形态每回合 +3 格挡
            try
            {
                if (player.Relics != null && player.Relics.Any(r => r is GuardSigil) && st.Form == ZhijiForm.RedGod && player.Creature != null)
                {
                    _ = MegaCrit.Sts2.Core.Commands.CreatureCmd.GainBlock(player.Creature, 3m, MegaCrit.Sts2.Core.ValueProps.ValueProp.Move, null, false);
                    ZLog.W("guard sigil +3 block");
                }
            }
            catch { }
            // 均衡纹章（3.3.65）：红神·均形态每回合攻防计数各 +1 并获得 2 点格挡。
            // 与均衡之刃/均势的计数成长同轴；只在 RForm.Balance 生效，不改变战/守形态。
            try
            {
                if (player.Relics != null && player.Relics.Any(r => r is BalanceSigil)
                    && st.Form == ZhijiForm.RedGod && st.RForm == RedForm.Balance && player.Creature != null)
                {
                    st.AtkCount += 1;
                    st.DefCount += 1;
                    _ = MegaCrit.Sts2.Core.Commands.CreatureCmd.GainBlock(player.Creature, 2m, MegaCrit.Sts2.Core.ValueProps.ValueProp.Move, null, false);
                    ZLog.W("balance sigil: atk=" + st.AtkCount + " def=" + st.DefCount + " +2 block");
                }
            }
            catch (Exception eBS) { ZLog.W("balance sigil fail " + eBS.Message); }
            // 猩红摇篮：红神形态每回合开始 +2 格挡
            try
            {
                if (player.Relics != null && player.Relics.Any(r => r is CrimsonCradle) && st.Form == ZhijiForm.RedGod && player.Creature != null)
                {
                    _ = MegaCrit.Sts2.Core.Commands.CreatureCmd.GainBlock(player.Creature, 2m, MegaCrit.Sts2.Core.ValueProps.ValueProp.Move, null, false);
                    ZLog.W("crimson cradle: red form +2 block");
                }
            }
            catch (Exception eCC) { ZLog.W("cradle block fail " + eCC.Message); }
            // 渗血（能力牌，3.3.88，O-69）：每回合开始对随机一名敌人施加等同于层数的流血。
            // 放在流血结算循环之前：新补的层数当回合立即跳一次伤害并 -1 层（之后每回合继续叠加）。
            try
            {
                int seep = player.Creature != null ? player.Creature.GetPowerAmount<BleedSeepPower>() : 0;
                if (seep > 0 && state.Enemies != null)
                {
                    int alive = 0;
                    foreach (var e in state.Enemies) if (e != null && !e.IsDead) alive++;
                    if (alive > 0)
                    {
                        int pick = _seepRng.Next(alive);
                        int idx = 0;
                        foreach (var e in state.Enemies)
                        {
                            if (e == null || e.IsDead) continue;
                            if (idx++ == pick)
                            {
                                _ = MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<BleedPower>(null, e, seep, player.Creature, null, true);
                                ZLog.W("bleed seep: +" + seep + " bleed -> " + e.Name + " now=" + e.GetPowerAmount<BleedPower>());
                                break;
                            }
                        }
                    }
                }
            }
            catch (Exception eSeep) { ZLog.W("bleed seep fail " + eSeep.Message); }
            // 遗物续航：餐刀每回合 +2；血玉酒杯在敌人有流血时 +3；血肉高跷 +1
            try
            {
                if (player.Relics != null && player.Creature != null)
                {
                    bool anyBleed = false;
                    if (state.Enemies != null)
                        foreach (var e in state.Enemies) { if (e != null && !e.IsDead && e.GetPowerAmount<BleedPower>() > 0) { anyBleed = true; break; } }
                    bool hasKnife = player.Relics.Any(r => r is CarvingKnife);
                    bool hasStilts = player.Relics.Any(r => r is FleshStilts);
                    bool hasGoblet = player.Relics.Any(r => r is BloodGoblet);
                    int healAmt = (hasKnife ? 1 : 0) + (hasStilts ? 1 : 0) + (anyBleed && hasGoblet ? 2 : 0);
                    if (healAmt > 4) healAmt = 4;   // 每回合遗物回复上限 4，防止多遗物叠成永动机
                    if (healAmt > 0 && player.Creature.CurrentHp < player.Creature.MaxHp)
                    {
                        player.Creature.HealInternal(healAmt);
                        ZLog.W("relic heal +" + healAmt + " (knife=" + hasKnife + " stilts=" + hasStilts + " goblet=" + hasGoblet + ")");
                    }
                }
            }
            catch (Exception eRH) { ZLog.W("relic heal fail " + eRH.Message); }
            foreach (var enemy in state.Enemies)
            {
                if (enemy == null || enemy.IsDead) continue;
                int bleed = enemy.GetPowerAmount<BleedPower>();
                if (bleed <= 0) continue;
                enemy.LoseHpInternal(bleed);
                // 每回合只掉 1 层，而不是全部掉光
                try
                {
                    _ = MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<BleedPower>(null, enemy, -1m, player.Creature, null, true);
                    st.BleedTicks++;
                    ZLog.W("bleed tick dmg=" + bleed + " left=" + (bleed - 1) + " ticks=" + st.BleedTicks);
                } catch (Exception eB) { ZLog.W("bleed decay fail " + eB.Message); }
            }
            // DOT 直伤绕过了引擎死亡处理：这里补一次结算，避免敌人显示"死亡"却不结束战斗
            try { Visuals.CleanupDeadEnemies(); } catch (Exception eCD) { ZLog.W("cleanup after dot fail " + eCD.Message); }
            // 3.3.81（W4/W5）：回合开始的资源变化（秋收/旧镰刀/回刃石/血肉高跷/饥饿律动/号令咬击等）此前
            // 只在下次 Sync 才反映到力量图标数值；HUD 直接读状态是正确的，但力量栏会短暂显示旧值。
            // 钩子末尾统一同步一次，让本回合新增/回复的资源与非资源力量立即一致。
            try { ZhijiPowers.Sync(player); ZLog.W("turn start sync"); } catch (Exception eTS) { ZLog.W("turn start sync fail " + eTS.Message); }
        }
    }

    [HarmonyPatch]
    public static class EntryPatch
    {
        static MethodBase TargetMethod()
        {
            try
            {
            ZLog.W("entry build 3.3.116");
            try
            {
                var treeW = Godot.Engine.GetMainLoop() as Godot.SceneTree;
                if (treeW != null && treeW.Root != null)
                {
                    var wt = new Godot.Timer(); wt.WaitTime = 1.0; wt.OneShot = true; wt.Autostart = true;
                    wt.Timeout += () => { try { Visuals.EnsureWatcher(); } catch { } };
                    treeW.Root.CallDeferred(Godot.Node.MethodName.AddChild, wt);
                }
            }
            catch { }
                ZhijiPatcher.Install();
                ZhijiPatcher.LogSignatures();
                ZhijiPatcher.StartAutoTestWatcher();
                ZhijiPatcher.HookRoomEvents();
                ZhijiPatcher.TryPatchMapMarker();
                ZhijiPatcher.TryEnableMenuDebugPatch();
                // 3.3.98（B-P1 #1）：地图标记/主菜单补丁也计入 hooks；汇总日志必须在这两条之后输出。
                ZhijiPatcher.LogHookSummary();
                ZhijiPatcher.AutoTestTickPublic();
                ZhijiPatcher.SelfCheckCards();
            }
            catch (Exception e) { ZLog.W("entry error " + e.Message); }
            return AccessTools.Method(typeof(EntryPatch), nameof(Noop));
        }
        static void Noop() { }
        static void Postfix() { }
    }

    public static class ZhijiPatcher
    {
        static readonly System.Random _autoRng = new System.Random();
        static bool _done;
        // 3.3.92（红队 P1）：所有 TryPatch* 注册的成功/失败计数。启动日志输出 hooks ok/fail，
        // 调试命令 t:hooks 可查；防止游戏 API 变更后某条钩子静默失效而回归仍全绿。
        static int _hookOk;
        static int _hookFail;
        // 3.3.96（O-79）：内联/动态 harmony.Patch 与反射契约的计数（计入 _hookOk，另列展示）。
        static int _inlineOk;
        static int _contractOk;
        static readonly System.Collections.Generic.List<string> _hookFailNames = new System.Collections.Generic.List<string>();

        static void HookOk() { _hookOk++; }

        static void HookFail(string typeName, string methodName, string hookName, string why)
        {
            _hookFail++;
            try { _hookFailNames.Add(typeName + "." + methodName + " <- " + hookName + " : " + why); } catch { }
        }

        static System.Reflection.MethodInfo HookMethod(string hookName)
        {
            try { return typeof(ZhijiPatcher).GetMethod(hookName, BindingFlags.Public | BindingFlags.Static); } catch { return null; }
        }

        static int CostOf(MegaCrit.Sts2.Core.Models.CardModel c)
        {
            try { return c != null && c.EnergyCost != null ? (int)c.EnergyCost.GetWithModifiers(MegaCrit.Sts2.Core.Entities.Cards.CostModifiers.None) : 99; }
            catch { return 99; }
        }

        public static void TryConsumeAutoPlay()
        {
            try
            {
                var pl = ZhijiPatcher.DebugPlayerPublic();
                if (pl == null || pl.Creature == null) return;
                if (pl.Creature.IsDead || (int)pl.Creature.CurrentHp <= 0) { ZhijiStore.Of(pl).AutoPlayPending = false; return; }
                var st = ZhijiStore.Of(pl);
                if (!st.AutoPlayPending) return;
                if (st.AutoPlayHeld) return;   // 3.3.115 测试台：t:auto:pending 挂起（不被自动消费；guide 静默测试用）
                var pcs = pl.PlayerCombatState;
                decimal energy = pcs != null ? pcs.Energy : 0m;
                if (energy <= 0m) return;
                var hand = MegaCrit.Sts2.Core.Entities.Cards.CardPile.Get(MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand, pl);
                if (hand == null || hand.Cards == null) return;
                var cands = new System.Collections.Generic.List<MegaCrit.Sts2.Core.Models.CardModel>();
                foreach (var c in hand.Cards)
                {
                    if (c == null) continue;
                    try { if (c.EnergyCost != null && c.EnergyCost.GetWithModifiers(MegaCrit.Sts2.Core.Entities.Cards.CostModifiers.None) <= energy) cands.Add(c); } catch { }
                }
                if (cands.Count == 0) return;
                MegaCrit.Sts2.Core.Entities.Creatures.Creature tgt = null;
                try
                {
                    var cs = MegaCrit.Sts2.Core.Combat.CombatManager.Instance != null ? MegaCrit.Sts2.Core.Combat.CombatManager.Instance.DebugOnlyGetState() : null;
                    if (cs != null && cs.Enemies != null) foreach (var e in cs.Enemies) if (e != null && !e.IsDead) { tgt = e; break; }
                }
                catch { }
                bool ok = false;
                MegaCrit.Sts2.Core.Models.CardModel pick = null;
                int tried = 0, failed = 0;
                var fails = new System.Text.StringBuilder();
                // 3.3.5：旧实现只随机试 3 张，手牌里有「需要选择/无目标」的牌时容易 ok=False；
                // 改为把候选全部试完（先打费的），仍不行再用空放（无目标）兜底。
                try { cands.Sort((a, b) => CostOf(a).CompareTo(CostOf(b))); } catch { }
                foreach (var pass in new MegaCrit.Sts2.Core.Entities.Creatures.Creature[] { tgt, null })
                {
                    foreach (var cand in cands)
                    {
                        if (cand == null) continue;
                        tried++;
                        try
                        {
                            BypassEmptyGate = (pass == null);      // 3.3.36：自动出牌的空放放行
                            bool playedNow = cand.TryManualPlay(pass);
                            BypassEmptyGate = false;
                            if (playedNow) { ok = true; pick = cand; break; }
                            failed++;
                            fails.Append(cand.Id.Entry + " ");
                        }
                        catch (Exception e2) { failed++; fails.Append(cand.Id.Entry + "!"); ZLog.W("auto play fail " + cand.Id.Entry + " " + e2.Message); }
                    }
                    if (ok) break;
                    if (tgt == null) break;      // 本来就没有目标，不必再跑一遍
                }
                st.AutoPlayPending = false;
                ZLog.W("unbound auto play " + (pick != null ? pick.Id.Entry : "none") + " ok=" + ok
                    + " tried=" + tried + " failed=" + failed + " blocked=[" + fails.ToString().Trim() + "]");
            }
            catch { }
        }

        public static void Install()
        {
            if (_done) return;
            _done = true;
            _hookOk = 0;
            _hookFail = 0;
            _inlineOk = 0;
            _contractOk = 0;
            _hookFailNames.Clear();
            var harmony = new Harmony("zhiji");
            TryPatchPostfixTwo(harmony, "MegaCrit.Sts2.Core.Runs.RunManager", "SetUpNewSingleplayer", "RunSetUpPostfix");
            // 3.3.109（饥约）：开战在场敌人 +4%/级（CombatState.CreateCreature；仅开战建怪阶段，战中召唤不加；读档进战斗会重建并从 base 再各加成一次、非叠加）；
            // 通关解锁 N+1（RunManager.OnEnded 唯一收口）。二者都计入 hooks ok/fail。
            TryPatchPostfixRef(harmony, "MegaCrit.Sts2.Core.Combat.CombatState", "CreateCreature", "CombatCreateCreaturePostfix");
            TryPatchPostfixTwo(harmony, "MegaCrit.Sts2.Core.Runs.RunManager", "OnEnded", "ContractRunEndedPostfix");
            TryPatch(harmony, "MegaCrit.Sts2.Core.Combat.CombatManager", "SetUpCombat", "AfterSetUpCombat");
            TryPatchPrefix(harmony, "MegaCrit.Sts2.Core.Combat.CombatManager", "SetUpCombat", "BeforeSetUpCombat");
            TryPatch(harmony, "MegaCrit.Sts2.Core.Entities.Players.PlayerCombatState", "ResetEnergy", "AfterResetEnergy");
            TryPatch(harmony, "MegaCrit.Sts2.Core.Models.ModelDb", "Init", "AfterModelDbInit");
            TryPatch(harmony, "MegaCrit.Sts2.Core.Localization.LocManager", "GetTable", "AfterGetTable");
            TryPatchPrefix(harmony, "MegaCrit.Sts2.Core.Models.ModelDb", "get_AllAbstractModelSubtypes", "BeforeGetSubtypes");
            TryPatchPostfixRef(harmony, "MegaCrit.Sts2.Core.Models.ModelDb", "get_AllAbstractModelSubtypes", "AfterGetSubtypes");
            TryPatchPrefix(harmony, "MegaCrit.Sts2.Core.Models.ModelDb", "Init", "BeforeInit");
            TryPatchPostfixRef(harmony, "MegaCrit.Sts2.Core.Models.ModelDb", "get_AllCharacters", "AfterAllCharacters");
            TryPatchPrefix(harmony, "MegaCrit.Sts2.Core.Entities.Players.PlayerCombatState", "EndOfTurnCleanup", "BeforeEndTurnCleanup");
            TryPatchPrefix(harmony, "MegaCrit.Sts2.Core.Models.CardModel", "get_Portrait", "CardPortraitPrefix");
            var cm = "MegaCrit.Sts2.Core.Models.CharacterModel";
            TryPatchPrefix(harmony, cm, "get_VisualsPath", "VisualsPathPrefix");
            TryPatchPrefix(harmony, cm, "get_IconPath", "IconPathPrefix");
            TryPatchPrefix(harmony, cm, "get_IconTexture", "IconTexturePrefix");
            TryPatchPrefix(harmony, cm, "get_IconOutlineTexture", "IconTexturePrefix");
            TryPatchPrefix(harmony, cm, "get_CharacterSelectIconPath", "SelectIconPrefix");
            TryPatchPrefix(harmony, cm, "get_CharacterSelectLockedIconPath", "SelectLockedPrefix");
            TryPatchPrefix(harmony, cm, "get_CharacterSelectBg", "SelectBgPrefix");
            TryPatchPrefix(harmony, cm, "get_EnergyCounterPath", "EnergyCounterPrefix");
            TryPatchPrefix(harmony, cm, "get_RestSiteAnimPath", "RestSitePrefix");
            TryPatchPrefix(harmony, cm, "get_MerchantAnimPath", "MerchantPrefix");
            TryPatchPrefix(harmony, cm, "get_CharacterSelectTransitionPath", "TransitionPrefix");
            TryPatchPrefix(harmony, cm, "get_MapMarkerPath", "MapMarkerPrefix");
            TryPatchPrefix(harmony, cm, "get_TrailPath", "TrailPrefix");
            TryPatchPrefix(harmony, cm, "get_IconTexturePath", "TopIconPrefix");
            TryPatchPrefix(harmony, cm, "get_IconOutlineTexturePath", "TopIconOutlinePrefix");
            TryPatchPostfixTwo(harmony, "MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect.NCharacterSelectButton", "Init", "ButtonInitPostfix");
            TryPatchPostfixTwo(harmony, "MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect.NCharacterSelectButton", "Select", "ButtonSelectPostfix");
            TryPatchPostfixRef(harmony, "MegaCrit.Sts2.Core.Unlocks.UnlockState", "get_Characters", "AfterUnlockCharacters");
            TryPatchPostfixRef(harmony, "MegaCrit.Sts2.Core.Unlocks.UnlockState", "get_Relics", "AfterUnlockRelics");
            TryPatchPostfixTwo(harmony, "MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect.NCharacterSelectScreen", "SelectCharacter", "ScreenSelectPostfix");
            // 3.3.92：离开选人页（ESC/返回）时隐藏 Root 层的「变身演出」开关，避免它留在主菜单上。
            TryPatchPostfixTwo(harmony, "MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect.NCharacterSelectScreen", "OnSubmenuClosed", "SelectScreenClosedPostfix");
            TryAddFinalizer(harmony, "MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect.NCharacterSelectScreen", "SelectCharacter", "SelectFinalizer");
            TryAddFinalizer(harmony, "MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect.NCharacterSelectButton", "Select", "SelectFinalizer");
            TryPatchPrefix(harmony, "MegaCrit.Sts2.Core.Localization.LocString", "GetFormattedText", "LocTextPrefix");
            TryPatchPostfixTwo(harmony, "MegaCrit.Sts2.Core.Models.CharacterModel", "CreateVisuals", "CreateVisualsPostfix");
            TryPatchPostfixTwo(harmony, "MegaCrit.Sts2.Core.Nodes.Combat.NCombatUi", "_ExitTree", "CombatUiExitPostfix");
            try
            {
                var gbT = GameAsm() != null ? GameAsm().GetType("MegaCrit.Sts2.Core.Commands.CreatureCmd", false) : null;
                if (gbT == null) { HookFail("MegaCrit.Sts2.Core.Commands.CreatureCmd", "GainBlock", "GainBlockPrefix", "no type"); }
                else
                {
                    var gbHook2 = HookMethod("GainBlockPrefix");
                    int gbN = 0;
                    if (gbHook2 == null) { HookFail("MegaCrit.Sts2.Core.Commands.CreatureCmd", "GainBlock", "GainBlockPrefix", "no hook method"); }
                    else
                        foreach (var mm in gbT.GetMethods(BindingFlags.Public | BindingFlags.Static))
                        {
                            if (mm.Name != "GainBlock") continue;
                            if (PatchCounted(harmony, "CreatureCmd.GainBlock/" + mm.GetParameters().Length, mm, prefix: gbHook2)) gbN++;
                        }
                    ZLog.W("patched GainBlock overloads=" + gbN + " expected>=2");
                    // 3.3.98（第三批 B-P1 #2）：动态发现零命中/少命中必须计入 hooks fail，防止 API 改名后静默漏补。
                    if (gbN < 2) HookFail("MegaCrit.Sts2.Core.Commands.CreatureCmd", "GainBlock", "GainBlockPrefix", "expected>=2 got=" + gbN);
                }
            }
            catch (Exception eGB) { HookFail("MegaCrit.Sts2.Core.Commands.CreatureCmd", "GainBlock", "GainBlockPrefix", eGB.GetBaseException().Message); ZLog.W("GainBlock patch fail " + eGB.Message); }
            TryPatchExact(harmony, "MegaCrit.Sts2.Core.Combat.CombatManager", "EndCombatInternal", 0, "CombatEndPrefix");
            TryPatchPrefix(harmony, "MegaCrit.Sts2.Core.Models.CardModel", "OnPlayWrapper", "CardPlayPrefix");
            try
            {
                var cfT2 = GameAsm() != null ? GameAsm().GetType("MegaCrit.Sts2.Core.Factories.CardFactory", false) : null;
                System.Reflection.MethodInfo cmPick = null;
                if (cfT2 != null)
                {
                    foreach (var m in cfT2.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                    {
                        if (m.Name != "CreateForMerchant") continue;
                        var ps = m.GetParameters();
                        if (ps.Length == 3 && ps[0].ParameterType.Name == "Player" && ps[2].ParameterType.Name == "CardType") { cmPick = m; break; }
                    }
                }
                // 商人生成阶段替换卡池（在订阅/UI 之前完成，避免货架为空）
                // 商人卖卡：在"生成商人库存"的上下文里，让角色卡池只返回 DOT 基础卡
                try
                {
                    TryPatchPrefix(harmony, "MegaCrit.Sts2.Core.Entities.Merchant.MerchantInventory", "CreateForNormalMerchant", "MerchantCtxPrefix");
                    TryPatchPostfixRef(harmony, "MegaCrit.Sts2.Core.Entities.Merchant.MerchantInventory", "CreateForNormalMerchant", "MerchantCtxPostfix");
                    TryPatchPrefix(harmony, "MegaCrit.Sts2.Core.Models.CardPoolModel", "GetUnlockedCards", "PoolMerchantPrefix");
                    // 3.3.56：统一卡池出口——未持有失控之心时过滤全部召唤/失控牌（奖励/商店/变形共用）
                    TryPatchPostfixTwo(harmony, "MegaCrit.Sts2.Core.Models.CardPoolModel", "GetUnlockedCards", "PoolUnlockedPostfix");
                }
                catch (Exception eM3) { ZLog.W("merchant ctx patch fail " + eM3.Message); }
            }
            catch (Exception eMC) { ZLog.W("merchant pick patch fail " + eMC.Message); }
            try
            {
                var cfT = GameAsm() != null ? GameAsm().GetType("MegaCrit.Sts2.Core.Factories.CardFactory", false) : null;
                System.Reflection.MethodInfo cfPick = null;
                if (cfT != null)
                {
                    foreach (var m in cfT.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                    {
                        if (m.Name != "CreateForReward") continue;
                        var ps = m.GetParameters();
                        if (ps.Length == 3 && ps[1].ParameterType == typeof(int)) { cfPick = m; break; }
                    }
                }
                if (cfPick != null)
                {
                    // 3.3.98（第三批 B-P1 #3）：CreateForReward 必须同时挂上前缀（改卡池）和后缀（奖励偏向）；
                    // 任一反射缺失都算失败，不能只挂一半还计成功。
                    var rwPre = HookMethod("RewardPoolPrefix");
                    var rwPost = HookMethod("RewardBiasPostfix");
                    if (rwPre == null || rwPost == null)
                    {
                        HookFail("MegaCrit.Sts2.Core.Factories.CardFactory", "CreateForReward", "RewardPoolPrefix+RewardBiasPostfix",
                            "missing hook(s) prefix=" + (rwPre != null) + " postfix=" + (rwPost != null));
                        ZLog.W("reward bias hook missing prefix=" + (rwPre != null) + " postfix=" + (rwPost != null));
                    }
                    else PatchCounted(harmony, "CardFactory.CreateForReward(Player,int,CardType)", cfPick, prefix: rwPre, postfix: rwPost);
                }
                else { HookFail("MegaCrit.Sts2.Core.Factories.CardFactory", "CreateForReward", "RewardBiasPostfix", "no method"); ZLog.W("reward bias: method not found"); }
            }
            catch (Exception eRB) { ZLog.W("reward bias hook fail " + eRB.Message); }
            try
            {
                TryPatchPrefix(harmony, DinerEvent.Hijacked, "GenerateInitialOptions", "DinerOptionsPrefix");
                // 测试用"第一层必出饭馆"已下线：饭馆回归随机事件（WoodCarvings 位置）
                TryPatchPrefix(harmony, "MegaCrit.Sts2.Core.Models.EventModel", "get_Title", "DinerTitlePrefix");
                TryPatchPrefix(harmony, "MegaCrit.Sts2.Core.Models.EventModel", "get_InitialDescription", "DinerDescPrefix");
            try { TryPatchPostfixRef(harmony, "MegaCrit.Sts2.Core.Models.EnchantmentModel", "get_IconPath", "EnchantIconPostfix"); } catch { }
            // 卡面附魔图标：使用原版贴图（不再自定义）
            try { TryPatchPostfixRef(harmony, "MegaCrit.Sts2.Core.Models.CardModel", "GetResultLocationForCardPlay", "PowerExhaustPostfix"); } catch { }
            try { TryPatchPostfixRef(harmony, "MegaCrit.Sts2.Core.Entities.Creatures.Creature", "get_Name", "CreatureNamePostfix"); } catch { }
            // 3.3.86：LogName 同样按怪物 Title 返回「Osty」，与 Name 共用同一改名规则（PetOwner 判定）
            try { TryPatchPostfixRef(harmony, "MegaCrit.Sts2.Core.Entities.Creatures.Creature", "get_LogName", "CreatureLogNamePostfix"); } catch { }
            try { TryPatchPostfixRef(harmony, "MegaCrit.Sts2.Core.Models.PowerModel", "get_Description", "PowerDescPostfix"); } catch { }
            try { TryPatchPostfixRef(harmony, "MegaCrit.Sts2.Core.Models.PowerModel", "get_IconPath", "PowerIconPostfix"); } catch { }
            try { TryPatchPostfixRef(harmony, "MegaCrit.Sts2.Core.Nodes.Combat.NPower", "_Ready", "PowerNodeIconPostfix"); } catch { }
            try { TryPatchPostfixRef(harmony, "MegaCrit.Sts2.Core.Nodes.NRun", "_Process", "NRunProcessPostfix"); } catch (Exception eRH1) { ZLog.W("nrun patch fail " + eRH1.Message); }
            // 3.3.4：战败/结算界面出现时，强制收起 mod 自绘层（防止立绘盖住分数面板）
            try
            {
                var ovT = GameAsm() != null ? GameAsm().GetType("MegaCrit.Sts2.Core.Nodes.Screens.Overlays.NOverlayStack", false) : null;
                var ovM = ovT != null ? ovT.GetMethod("Push", BindingFlags.Public | BindingFlags.Instance) : null;
                if (ovM != null)
                {
                    PatchCounted(harmony, "NOverlayStack.Push", ovM, postfix: HookMethod("OverlayPushPostfix"));
                }
                else { HookFail("MegaCrit.Sts2.Core.Nodes.Screens.Overlays.NOverlayStack", "Push", "OverlayPushPostfix", "no method"); ZLog.W("overlay stack push not found"); }
            }
            catch (Exception eOV) { ZLog.W("overlay push patch fail " + eOV.Message); }
            try { TryPatchPostfixRef(harmony, "MegaCrit.Sts2.Core.Nodes.Rooms.NEventRoom", "_Ready", "EventRoomReadyPostfix"); } catch (Exception eRH2) { ZLog.W("event ready patch fail " + eRH2.Message); }
            try { TryPatchPrefix(harmony, "MegaCrit.Sts2.Core.Nodes.Rooms.NEventRoom", "SetPortrait", "EventPortraitPrefix"); } catch (Exception eRH3) { ZLog.W("setportrait patch fail " + eRH3.Message); }
            // 所有覆盖了 Title/InitialDescription 的事件也要经过我们的前缀（保证强制孵化完成时标题也替换）
            try
            {
                var asmEv = GameAsm();
                if (asmEv == null) { HookFail("MegaCrit.Sts2.Core.Models.EventModel", "get_Title", "DinerTitlePrefix", "no asm"); }
                else
                {
                    int nEv = 0, nEvOk = 0;
                    foreach (var t in asmEv.GetTypes())
                    {
                        try
                        {
                            if (!typeof(MegaCrit.Sts2.Core.Models.EventModel).IsAssignableFrom(t) || t.IsAbstract) continue;
                            if (t == typeof(MegaCrit.Sts2.Core.Models.EventModel)) continue;
                            foreach (var m in new[] { "get_Title", "get_InitialDescription" })
                            {
                                var mi = t.GetMethod(m, BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                                if (mi == null) continue;
                                var hookN = m == "get_Title" ? "DinerTitlePrefix" : "DinerDescPrefix";
                                var hm = HookMethod(hookN);
                                if (hm == null) { HookFail(t.FullName, m, hookN, "no hook method"); continue; }
                                nEv++;
                                if (PatchCounted(harmony, "EventTitle:" + t.Name + "." + m, mi, prefix: hm)) nEvOk++;
                            }
                        }
                        catch { }
                    }
                    ZLog.W("event title overrides patched=" + nEvOk + "/" + nEv + " expected>=2");
                    if (nEvOk < 2) HookFail("MegaCrit.Sts2.Core.Models.EventModel", "get_Title", "DinerTitlePrefix", "expected>=2 got=" + nEvOk);
                }
            }
            catch (Exception eEv) { ZLog.W("event title patch fail " + eEv.Message); }
                TryPatchPrefix(harmony, RedCradleEvent.Hijacked, "GenerateInitialOptions", "CradleOptionsPrefix");
                TryPatchPrefix(harmony, RedChurchEvent.Hijacked, "GenerateInitialOptions", "ChurchOptionsPrefix");
                TryPatchPrefix(harmony, CrimsonAltarEvent.Hijacked, "GenerateInitialOptions", "AltarOptionsPrefix");
                TryPatchPrefix(harmony, VileMarketEvent.Hijacked, "GenerateInitialOptions", "MarketOptionsPrefix");
                TryPatchPrefix(harmony, AfterimageForkEvent.Hijacked, "GenerateInitialOptions", "ForkOptionsPrefix");
                TryPatchPrefix(harmony, BloodGiftEvent.Hijacked, "GenerateInitialOptions", "GiftOptionsPrefix");
                TryPatchPrefix(harmony, HungerTheaterEvent.Hijacked, "GenerateInitialOptions", "TheaterOptionsPrefix");
                TryPatchPrefix(harmony, WarCouncilEvent.Hijacked, "GenerateInitialOptions", "CouncilOptionsPrefix");
                TryPatchPrefix(harmony, HarvestFestivalEvent.Hijacked, "GenerateInitialOptions", "FestivalOptionsPrefix");
                TryPatchPrefix(harmony, HatchEvent.Hijacked, "GenerateInitialOptions", "HatchOptionsPrefix");
                TryPatchPrefix(harmony, HatchEvent.HijackedB, "GenerateInitialOptions", "HatchOptionsPrefix");
                TryPatchPrefix(harmony, HatchEvent.HijackedC, "GenerateInitialOptions", "HatchOptionsPrefix");
            }
            catch (Exception eOV) { ZLog.W("diner hook fail " + eOV.Message); }
            try
            {
                var cmT2 = GameAsm() != null ? GameAsm().GetType("MegaCrit.Sts2.Core.Models.CardModel", false) : null;
                if (cmT2 == null) { HookFail("MegaCrit.Sts2.Core.Models.CardModel", "GetDescriptionForPile", "CardDescPostfix", "no type"); }
                else
                {
                    System.Reflection.MethodInfo pickDesc = null;
                    foreach (var m in cmT2.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
                    {
                        if (m.Name != "GetDescriptionForPile") continue;
                        var ps = m.GetParameters();
                        if (ps.Length == 2 && ps[0].ParameterType.Name == "PileType") { pickDesc = m; break; }
                    }
                    var dHookAll = HookMethod("CardDescPostfix");
                    int descN = 0, descOk = 0;
                    if (dHookAll == null) { HookFail("MegaCrit.Sts2.Core.Models.CardModel", "GetDescriptionForPile", "CardDescPostfix", "no hook method"); }
                    else
                    {
                        foreach (var m in cmT2.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
                        {
                            if (m.Name != "GetDescriptionForPile" && m.Name != "GetDescriptionForUpgradePreview") continue;
                            if (m.ReturnType != typeof(string)) continue;
                            descN++;
                            if (PatchCounted(harmony, "CardModel." + m.Name + "/" + m.GetParameters().Length, m, postfix: dHookAll)) descOk++;
                        }
                    }
                    ZLog.W("patched card desc overloads=" + descOk + "/" + descN + " expected>=3");
                    // 3.3.98（第三批 B-P1 #2）：动态发现命中数不足即 fail。
                    if (descOk < 3) HookFail("MegaCrit.Sts2.Core.Models.CardModel", "GetDescriptionForPile", "CardDescPostfix", "expected>=3 got=" + descOk);
                }
            }
            catch (Exception eDsc) { ZLog.W("desc patch fail " + eDsc.Message); }
            try
            {
                var necT = GameAsm() != null ? GameAsm().GetType("MegaCrit.Sts2.Core.Nodes.Combat.NEnergyCounter", false) : null;
                var createM = necT != null ? necT.GetMethod("Create", BindingFlags.Public | BindingFlags.Static) : null;
                if (createM != null)
                {
                    PatchCounted(harmony, "NEnergyCounter.Create", createM, postfix: HookMethod("EnergyOrbPostfix"));
                }
                else { HookFail("MegaCrit.Sts2.Core.Nodes.Combat.NEnergyCounter", "Create", "EnergyOrbPostfix", "no method"); }
            }
            catch (Exception eEO) { ZLog.W("energy orb patch fail " + eEO.Message); }
            try
            {
                var cmEN = GameAsm() != null ? GameAsm().GetType("MegaCrit.Sts2.Core.Models.CardModel", false) : null;
                var pE = cmEN != null ? cmEN.GetProperty("EnergyIcon", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) : null;
                var gE = pE != null ? pE.GetGetMethod(true) : null;
                if (gE != null)
                {
                    PatchCounted(harmony, "CardModel.get_EnergyIcon", gE, postfix: HookMethod("CardEnergyIconPostfix"));
                }
                else { HookFail("MegaCrit.Sts2.Core.Models.CardModel", "get_EnergyIcon", "CardEnergyIconPostfix", "no getter"); ZLog.W("energy icon getter not found"); }
            }
            catch (Exception eEI) { ZLog.W("energy icon patch fail " + eEI.Message); }
            TryPatchPrefix(harmony, "MegaCrit.Sts2.Core.Models.CardModel", "TryManualPlay", "ManualPlayPrefix");
            TryPatchPrefixEx(harmony, "MegaCrit.Sts2.Core.Entities.Creatures.Creature", "LoseHpInternal", "LoseHpPrefix");
            // 3.3.3：黄金寿衣 —— 流血中的敌人无法回复生命
            TryPatchPrefix(harmony, "MegaCrit.Sts2.Core.Entities.Creatures.Creature", "HealInternal", "HealInternalPrefix");
            TryPatchPrefix(harmony, "MegaCrit.Sts2.Core.Commands.CardCmd", "Exhaust", "ExhaustPrefix");
            TryPatchPrefix(harmony, "MegaCrit.Sts2.Core.Commands.CardPileCmd", "DrawInternal", "DrawInternalPrefix");
            TryPatchPrefix(harmony, "MegaCrit.Sts2.Core.Saves.Managers.ProgressSaveManager", "UpdateAfterCombatWon", "ProgressCombatWonPrefix");
            TryPatchPrefix(harmony, "MegaCrit.Sts2.Core.Saves.Managers.ProgressSaveManager", "CheckFifteenElitesDefeatedEpoch", "ProgressEpochSkipPrefix");
            TryPatchPrefix(harmony, "MegaCrit.Sts2.Core.Saves.Managers.ProgressSaveManager", "CheckFifteenBossesDefeatedEpoch", "ProgressEpochSkipPrefix");
            TryPatchPostfixTwo(harmony, "MegaCrit.Sts2.Core.Entities.Cards.CardPile", "AddInternal", "PileAddPostfix");
            // 3.3.60：双用牌（驱力/逃离/搏动）拖到自己打出的目标选择路径
            TryPatchPrefix(harmony, "MegaCrit.Sts2.Core.Nodes.Combat.NMouseCardPlay", "TargetSelection", "TargetSelectPrefix");
            TryPatchPrefix(harmony, "MegaCrit.Sts2.Core.Nodes.Combat.NControllerCardPlay", "SingleCreatureTargeting", "TargetSelectPrefix");
            TryPatchPrefix(harmony, "MegaCrit.Sts2.Core.Nodes.Combat.NTargetManager", "AllowedToTargetNode", "AllowedTargetNodePrefix");
            TryPatchPostfixTwo(harmony, "MegaCrit.Sts2.Core.Nodes.Combat.NTargetManager", "FinishTargeting", "TargetingFinishedPostfix");
            TryPatchPrefix(harmony, "MegaCrit.Sts2.Core.Models.PowerModel", "get_Icon", "PowerIconPrefix");
            TryPatchPrefix(harmony, "MegaCrit.Sts2.Core.Models.PowerModel", "get_BigIcon", "PowerIconPrefix");
            // 3.3.90（第 33 轮）：自有药水图标——原版药水图标走 pck 里的 potion_atlas 图集（按 Id.Entry 查 .tres），
            // 新药水没有该资源；在 get_Image 处重定向到本地 art（Art.Get ≤128px PNG，界面按 60×60 等比缩放）。
            TryPatchPrefix(harmony, "MegaCrit.Sts2.Core.Models.PotionModel", "get_Image", "PotionImagePrefix");
            // 3.3.100（第 42 轮，QA PotionLab 续测）：原生药水有 potion_outline_atlas 描边（PotionLab 按池色着色、
            // 顶栏/商店描边）。自建药水没有该图集资源，PotionModel.Outline 恒为 null；重定向 get_Outline 到
            // art/potion_<id>_outline.png（art-applier 提供的 128px 白色剪影），缺失时回退原生（null）。
            TryPatchPrefix(harmony, "MegaCrit.Sts2.Core.Models.PotionModel", "get_Outline", "PotionOutlinePrefix");
            TryPatchPrefix(harmony, "MegaCrit.Sts2.Core.Models.RelicModel", "get_Icon", "RelicIconPrefix");
            TryPatchPostfixRef(harmony, "MegaCrit.Sts2.Core.Nodes.Relics.NRelic", "Create", "NRelicCreatePostfix");
            TryPatchPostfixRef(harmony, "MegaCrit.Sts2.Core.Nodes.Cards.NCard", "UpdatePortrait", "NCardPortraitPostfix");
            TryPatchPrefix(harmony, "MegaCrit.Sts2.Core.Models.RelicModel", "get_DynamicDescription", "RelicDynamicDescPrefix");
            TryPatchPrefix(harmony, "MegaCrit.Sts2.Core.Models.RelicModel", "get_BigIcon", "RelicBigIconPrefix");
            TryPatchPrefix(harmony, "MegaCrit.Sts2.Core.Models.RelicModel", "get_Pool", "RelicPoolPrefix");
            TryPatchPrefix(harmony, "MegaCrit.Sts2.Core.Models.CardModel", "IsValidTarget", "IsValidTargetPrefix");
            TryPatchPrefix(harmony, "MegaCrit.Sts2.Core.Nodes.Combat.NCardPlay", "TryPlayCard", "TryPlayCardPrefix");
            TryPatchPostfixTwo(harmony, "MegaCrit.Sts2.Core.Models.AncientEventModel", "GenerateInitialOptionsWrapper", "AncientOptionsPostfix");
            TryPatchPrefix(harmony, "MegaCrit.Sts2.Core.Models.EventModel", "GenerateInitialOptionsWrapper", "HatchForceOptionsPrefix");
            // 最终幕「建筑师」：吱咿没有专属对话 → Dialogue 为 null，点继续会 NRE 卡死
            TryPatchPostfixRef(harmony, "MegaCrit.Sts2.Core.Models.Events.TheArchitect", "LoadDialogue", "ArchitectDialoguePostfix");
            TryPatchVoidPrefix(harmony, "MegaCrit.Sts2.Core.Models.Events.TheArchitect", "WinRun", "ArchitectWinRunPrefix");
            // 童年的终结 / 收获：不进弃牌堆
            try
            {
                var cpcT = GameAsm() != null ? GameAsm().GetType("MegaCrit.Sts2.Core.Commands.CardPileCmd", false) : null;
                if (cpcT == null) { HookFail("MegaCrit.Sts2.Core.Commands.CardPileCmd", "Add", "PileAddPrefix", "no type"); }
                else
                {
                    var pre = typeof(ZhijiPatcher).GetMethod(nameof(PileAddPrefix), BindingFlags.Public | BindingFlags.Static);
                    int n = 0, nOk = 0;
                    if (pre != null)
                    {
                        foreach (var m in cpcT.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                        {
                            if (m.Name != "Add") continue;
                            var ps = m.GetParameters();
                            if (ps.Length >= 2 && ps[0].ParameterType.Name == "CardModel" && ps[0].Name == "card" && ps[1].ParameterType.Name == "PileType")
                            { n++; if (PatchCounted(harmony, "CardPileCmd.Add/" + ps.Length, m, prefix: pre)) nOk++; }
                        }
                    }
                    ZLog.W("pile add patched: " + nOk + "/" + n + " expected>=1");
                    // 3.3.98（第三批 B-P1 #2）：动态发现命中数不足即 fail。
                    if (nOk < 1) HookFail("MegaCrit.Sts2.Core.Commands.CardPileCmd", "Add", "PileAddPrefix", "expected>=1 got=" + nOk);
                    var pileT = GameAsm().GetType("MegaCrit.Sts2.Core.Entities.Cards.CardPile", false);
                    var aiM = pileT != null ? pileT.GetMethod("AddInternal", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) : null;
                    if (aiM != null)
                    {
                        PatchCounted(harmony, "CardPile.AddInternal", aiM, postfix: typeof(ZhijiPatcher).GetMethod(nameof(PileAddInternalPostfix), BindingFlags.Public | BindingFlags.Static));
                    }
                    else { HookFail("MegaCrit.Sts2.Core.Entities.Cards.CardPile", "AddInternal", "PileAddInternalPostfix", "no method"); }
                }
            }
            catch (Exception ep) { ZLog.W("pile patch fail " + ep.Message); }
            TryPatchPostfixTwo(harmony, "MegaCrit.Sts2.Core.Entities.Players.PlayerCombatState", "get_MaxEnergy", "MaxEnergyPostfix");
            TryPatchPostfixRef(harmony, "MegaCrit.Sts2.Core.Combat.CombatManager", "SetupPlayerTurn", "AfterSetupPlayerTurn");
            TryPatchPostfixTwo(harmony, "MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect.NCharacterSelectButton", "get_IsLocked", "CharLockPostfix");
            // 3.3.32：新角色（吱咿）没有历史战绩 -> CharacterStats.MaxAscension = 0 -> 难度选择被禁用
            TryPatchPostfixTwo(harmony, "MegaCrit.Sts2.Core.Saves.CharacterStats", "get_MaxAscension", "CharMaxAscensionPostfix");
            TryPatchPrefix(harmony, "MegaCrit.Sts2.Core.Models.RelicModel", "get_IconOutline", "RelicIconPrefix");
            TryPatchPrefix(harmony, "MegaCrit.Sts2.Core.Models.RelicModel", "get_Icon", "RelicIconPrefix");
            TryPatchPostfixRef(harmony, "MegaCrit.Sts2.Core.Nodes.Relics.NRelic", "Create", "NRelicCreatePostfix");
            TryPatchPostfixRef(harmony, "MegaCrit.Sts2.Core.Nodes.Cards.NCard", "UpdatePortrait", "NCardPortraitPostfix");
            TryPatchPrefix(harmony, "MegaCrit.Sts2.Core.Models.RelicModel", "get_PackedIconPath", "RelicPackedPathPrefix");
            TryPatchPrefix(harmony, "MegaCrit.Sts2.Core.Models.RelicModel", "get_PackedIconOutlinePath", "RelicPackedOutlinePrefix");
            TryPatchPrefix(harmony, "MegaCrit.Sts2.Core.Localization.LocString", "GetRawText", "LocRawPrefix");
            CheckReflectionContracts();
            // 3.3.93：玩家偏好「变身演出（开/2x/关）」——先读盘，再尝试注册到 JmcModLib 设置界面。
            // 纯反射、无硬依赖；失败只写日志，选人页开关与 t:anim 仍可用（回退入口）。
            try { ZhijiPrefs.Load(); } catch { }
            try { ZhijiSettingsBridge.TryInstall(); } catch (Exception eSB) { ZLog.W("settings bridge error " + eSB.Message); }
            ZLog.W("settings bridge state: " + ZhijiSettingsBridge.StatusLine());
            // 3.3.94：角色动态（完整/精简/关闭）启动状态，便于无头/日志核对。
            ZLog.W("motion pref: " + ZhijiSettingsBridge.MotionStateLine() + " plan=" + Visuals.MotionPlan(ZhijiPrefs.MotionMode));
            try
            {
                MegaCrit.Sts2.Core.Runs.RunManager.Instance.RunStarted += st2 =>
                {
                    try { MigrateLegacyRun(st2); } catch (Exception eM) { ZLog.W("legacy migrate fail " + eM.GetBaseException().Message); }
                    try { if (st2 != null && st2.Players != null && st2.Players.Count > 0) Visuals.ShowDifficultyToggle(st2.Players[0]); } catch { }
                    try { Visuals.ResetTransformCount(); } catch { }
                    try { if (!ZhijiSettingsBridge.Installed) ZhijiSettingsBridge.TryInstall(); } catch { }
                    try { ZhijiPrefs.Load(); RefreshForceHatchCache(); ZLog.W("force hatch cache=" + _forceHatchCached); }
                    catch (Exception e) { ZLog.W("diff toggle hook fail " + e.Message); }
                };
            }
            catch (Exception e) { ZLog.W("run started hook fail " + e.Message); }
            // 调试按钮已移除
            // 预载 Osty 相关资源（否则召唤时缺资源会崩溃）
            try
            {
                foreach (var path in new[] {
                    "res://scenes/creature_visuals/osty.tscn",
                    "res://scenes/vfx/vfx_heal_osty.tscn",
                    "res://scenes/vfx/vfx_osty_death.tscn" })
                {
                    try
                    {
                        if (!Godot.ResourceLoader.Exists(path)) { ZLog.W("preload skip (missing) " + path); continue; }
                        var res = Godot.ResourceLoader.Load(path, "PackedScene");
                        ZLog.W("preload " + path + " ok=" + (res != null));
                    }
                    catch (Exception eP) { ZLog.W("preload fail " + path + " " + eP.Message); }
                }
            }
            catch { }
            StartEngineLogTimer();
        }

        static Assembly GameAsm()
        {
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                try { if (a.GetName().Name == "sts2") return a; } catch { }
            }
            return null;
        }

        static void TryPatchPostfixRef(Harmony harmony, string typeName, string methodName, string hookName)
        {
            try
            {
                var asm = GameAsm();
                var t = asm != null ? asm.GetType(typeName, false) : null;
                if (t == null) { ZLog.W("no type " + typeName); HookFail(typeName, methodName, hookName, "no type"); return; }
                var m = t.GetMethod(methodName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
                if (m == null) { ZLog.W("no method " + methodName); HookFail(typeName, methodName, hookName, "no method"); return; }
                var hook = typeof(ZhijiPatcher).GetMethod(hookName, BindingFlags.Public | BindingFlags.Static);
                harmony.Patch(m, postfix: new HarmonyMethod(hook));
                ZLog.W("patched-ref " + typeName + "." + methodName);
                HookOk();
            }
            catch (Exception e) { ZLog.W("patch fail " + typeName + "." + methodName + " " + e.Message); HookFail(typeName, methodName, hookName, e.Message); }
        }

        static void TryPatchPrefix(Harmony harmony, string typeName, string methodName, string hookName)
        {
            try
            {
                var asm = GameAsm();
                var t = asm != null ? asm.GetType(typeName, false) : null;
                if (t == null) { ZLog.W("no type " + typeName); HookFail(typeName, methodName, hookName, "no type"); return; }
                var m = t.GetMethod(methodName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
                if (m == null) { ZLog.W("no method " + methodName); HookFail(typeName, methodName, hookName, "no method"); return; }
                var hook = typeof(ZhijiPatcher).GetMethod(hookName, BindingFlags.Public | BindingFlags.Static);
                harmony.Patch(m, prefix: new HarmonyMethod(hook));
                ZLog.W("patched-pre " + typeName + "." + methodName);
                HookOk();
            }
            catch (Exception e) { ZLog.W("patch fail " + typeName + "." + methodName + " " + e.Message); HookFail(typeName, methodName, hookName, e.Message); }
        }

        static void TryPatchExact(Harmony harmony, string typeName, string methodName, int argc, string hookName)
        {
            try
            {
                var asm = GameAsm();
                var t = asm != null ? asm.GetType(typeName, false) : null;
                if (t == null) { ZLog.W("no type " + typeName); HookFail(typeName, methodName, hookName, "no type"); return; }
                MethodInfo found = null;
                foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static))
                {
                    if (m.Name == methodName && m.GetParameters().Length == argc) { found = m; break; }
                }
                if (found == null) { ZLog.W("no method " + methodName + "/" + argc); HookFail(typeName, methodName, hookName, "no method/" + argc); return; }
                var hook = typeof(ZhijiPatcher).GetMethod(hookName, BindingFlags.Public | BindingFlags.Static);
                harmony.Patch(found, prefix: new HarmonyMethod(hook));
                ZLog.W("patched-exact " + typeName + "." + methodName + "/" + argc);
                HookOk();
            }
            catch (Exception e) { ZLog.W("patch exact fail " + methodName + " " + e.Message); HookFail(typeName, methodName, hookName, e.Message); }
        }

        static void TryPatchPostfixTwo(Harmony harmony, string typeName, string methodName, string hookName)
        {
            try
            {
                var asm = GameAsm();
                var t = asm != null ? asm.GetType(typeName, false) : null;
                if (t == null) { ZLog.W("no type " + typeName); HookFail(typeName, methodName, hookName, "no type"); return; }
                var m = t.GetMethod(methodName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
                if (m == null) { ZLog.W("no method " + methodName); HookFail(typeName, methodName, hookName, "no method"); return; }
                var hook = typeof(ZhijiPatcher).GetMethod(hookName, BindingFlags.Public | BindingFlags.Static);
                harmony.Patch(m, postfix: new HarmonyMethod(hook));
                ZLog.W("patched-post2 " + typeName + "." + methodName);
                HookOk();
            }
            catch (Exception e) { ZLog.W("patch fail " + typeName + "." + methodName + " " + e.Message); HookFail(typeName, methodName, hookName, e.Message); }
        }

        // 3.3.96（O-79）：内联/动态补丁（重载循环、动态发现、同方法 prefix+postfix）统一入口。
        // 每一次真实的 harmony.Patch 都计入 hooks ok/fail；V1 HookAudit 会拒绝 helper 之外的裸
        // harmony.Patch 调用，避免以后再出现“注册失败却全绿”的静默失效。
        static bool PatchCounted(Harmony harmony, string label, System.Reflection.MethodBase target,
            System.Reflection.MethodInfo prefix = null, System.Reflection.MethodInfo postfix = null,
            System.Reflection.MethodInfo finalizer = null)
        {
            try
            {
                if (target == null) { HookFail("inline", label, "inline", "no target"); ZLog.W("inline patch skip (no target) " + label); return false; }
                if (prefix == null && postfix == null && finalizer == null) { HookFail("inline", label, "inline", "no hook method"); ZLog.W("inline patch skip (no hook) " + label); return false; }
                harmony.Patch(target,
                    prefix: prefix != null ? new HarmonyMethod(prefix) : null,
                    postfix: postfix != null ? new HarmonyMethod(postfix) : null,
                    finalizer: finalizer != null ? new HarmonyMethod(finalizer) : null);
                _inlineOk++;
                HookOk();
                ZLog.W("inline-patched " + label);
                return true;
            }
            catch (Exception e) { HookFail("inline", label, "inline", e.GetBaseException().Message); ZLog.W("inline patch fail " + label + " " + e.GetBaseException().Message); return false; }
        }

        // 3.3.96（O-79）：反射契约（EvGuard 等）与 Harmony 补丁一样会在游戏改签名后静默失效。
        // 启动时校验精确参数类型，成功/失败计入 hooks；V1 HOOKS 的 contracts 段做同样的离线校验。
        static bool ContractMethod(string owner, Type t, string methodName, params Type[] paramTypes)
        {
            try
            {
                if (t == null) { HookFail(owner, methodName, "contract", "no type"); ZLog.W("contract fail " + owner + "." + methodName + " (no type)"); return false; }
                // 3.3.106（第六波 P2 #3）：契约要求“恰好一个”匹配签名（与 EvGuard 精确反射同口径）。
                // 引擎若新增同名重载，反射 GetMethod/契约必须拒绝而不是任取一个；多匹配按失败计。
                int matches = 0;
                foreach (var m in t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (m.Name != methodName) continue;
                    var ps = m.GetParameters();
                    if (ps.Length != paramTypes.Length) continue;
                    bool match = true;
                    for (int i = 0; i < ps.Length; i++) { if (ps[i].ParameterType != paramTypes[i]) { match = false; break; } }
                    if (!match) continue;
                    matches++;
                }
                if (matches == 1)
                {
                    _contractOk++;
                    HookOk();
                    ZLog.W("contract ok " + owner + "." + methodName + "/" + paramTypes.Length);
                    return true;
                }
                if (matches > 1)
                {
                    HookFail(owner, methodName, "contract", "ambiguous " + matches + " matches");
                    ZLog.W("contract fail " + owner + "." + methodName + " (ambiguous " + matches + " matches)");
                    return false;
                }
                HookFail(owner, methodName, "contract", "no matching method");
                ZLog.W("contract fail " + owner + "." + methodName + " (no matching method)");
                return false;
            }
            catch (Exception e) { HookFail(owner, methodName, "contract", e.GetBaseException().Message); return false; }
        }

        static void CheckReflectionContracts()
        {
            // Events.cs 的 EvGuard / 各事件选项用反射调用 EventModel.SetEventFinished / SetEventState
            //（v0.115.0 为 protected）；签名漂移会让事件选项页永不结算 → 卡死。
            ContractMethod("EvGuard", typeof(MegaCrit.Sts2.Core.Models.EventModel), "SetEventFinished",
                typeof(MegaCrit.Sts2.Core.Localization.LocString));
            ContractMethod("EvGuard", typeof(MegaCrit.Sts2.Core.Models.EventModel), "SetEventState",
                typeof(MegaCrit.Sts2.Core.Localization.LocString),
                typeof(System.Collections.Generic.IEnumerable<MegaCrit.Sts2.Core.Events.EventOption>));
        }


        static readonly System.Collections.Generic.HashSet<string> _summonOnlyCards = new System.Collections.Generic.HashSet<string>
        {
            "FEAST_CALL","MULTIPLY_GUEST","PROTECT_GUEST","LULLABY_GUEST","DEVOUR_GUEST",
            "FEED_GUEST","DINE_TOGETHER","SACRIFICE_GUEST",
            "SUMMON_GUEST","SECOND_HELPING","GRAND_BANQUET","FEAST_FINALE",
            "FLESH_POUNCE","RELENTLESS_BITE","BLOOD_CLAW","COMMAND_GUEST",
            "DISMEMBER","BLOOD_RESONANCE","GIANT_GROWTH","LEFTOVER_USE",
            "UNBOUND_BITE","UNBOUND_GLUTTONY","UNBOUND_FEAST","UNBOUND_ROAR"
        };

        public static bool IsSummonOnlyCard(MegaCrit.Sts2.Core.Models.CardModel c)
        {
            try { return c != null && _summonOnlyCards.Contains(c.Id.Entry); } catch { return false; }
        }

        public static bool PlayerHasUnbound(MegaCrit.Sts2.Core.Entities.Players.Player pl)
        {
            try
            {
                if (pl == null || pl.Relics == null) return false;
                foreach (var r in pl.Relics) if (r is UnboundHeart) return true;
            }
            catch { }
            return false;
        }

        static bool PlayerHasUnbound()
        {
            try
            {
                var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                var rs = rm != null ? rm.DebugOnlyGetState() : null;
                var pl = rs != null && rs.Players != null && rs.Players.Count > 0 ? rs.Players[0] : null;
                return PlayerHasUnbound(pl);
            }
            catch { }
            return false;
        }

        /// 3.3.56：所有从角色卡池取牌的出口（奖励、商店、变形等）统一走这里。
        /// 未持有【失控之心】时，召唤/失控牌不应离开卡池被玩家看到。
        /// 事件里点名发放的卡（HatchEvent 的三张召唤牌等）不经此出口，不受影响。
        public static void PoolUnlockedPostfix(MegaCrit.Sts2.Core.Models.CardPoolModel __instance,
            ref System.Collections.Generic.IEnumerable<MegaCrit.Sts2.Core.Models.CardModel> __result)
        {
            try
            {
                if (!(__instance is ZhijiCardPool) || __result == null) return;
                if (PlayerHasUnbound()) return;
                var keep = new System.Collections.Generic.List<MegaCrit.Sts2.Core.Models.CardModel>();
                int removed = 0;
                foreach (var c in __result)
                {
                    if (c == null) continue;
                    if (_summonOnlyCards.Contains(c.Id.Entry)) { removed++; continue; }
                    keep.Add(c);
                }
                if (removed == 0) return;
                __result = keep;
                ZLog.W("pool unlocked filtered summon=" + removed + " left=" + keep.Count);
            }
            catch (Exception e) { ZLog.W("pool unlocked filter fail " + e.Message); }
        }

        // 3.3.98（B-P1 #1）：启动补丁汇总。必须在 Install、TryPatchMapMarker、TryEnableMenuDebugPatch
        // 全部执行完后输出，才能把地图标记/主菜单补丁也计入 ok/inline。
        public static void LogHookSummary()
        {
            ZLog.W("patched all hooks ok=" + _hookOk + " fail=" + _hookFail + " inline=" + _inlineOk + " contracts=" + _contractOk
                + (_hookFailNames.Count > 0 ? " failed=[" + string.Join("; ", _hookFailNames) + "]" : ""));
        }

        // 启动时打印关键 API 的签名（用于精确写 Harmony 补丁）
        public static void LogSignatures()
        {
            try
            {
                var asm = GameAsm();
                if (asm == null) { ZLog.W("SIG no asm"); return; }
                var names = new[] { "MegaCrit.Sts2.Core.Commands.CardCmd", "MegaCrit.Sts2.Core.Commands.CardPileCmd" };
                var want = new System.Collections.Generic.HashSet<string> { "Transform", "TransformTo", "TransformToRandom", "Draw", "DrawInternal", "Discard", "Exhaust", "Upgrade" };
                foreach (var tn in names)
                {
                    var t = asm.GetType(tn, false);
                    if (t == null) { ZLog.W("SIG no type " + tn); continue; }
                    foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance))
                    {
                        if (!want.Contains(m.Name)) continue;
                        var parts = new System.Text.StringBuilder();
                        foreach (var pr in m.GetParameters())
                            parts.Append(pr.ParameterType.Name).Append(" ").Append(pr.Name).Append(", ");
                        ZLog.W("SIG " + t.Name + "." + m.Name + "(" + parts.ToString().TrimEnd(' ', ',') + ") -> " + m.ReturnType.Name
                            + (m.IsStatic ? " [static]" : ""));
                    }
                }
            }
            catch (Exception e) { ZLog.W("SIG fail " + e.Message); }
        }

        // 红神形态能量上限：战/守 +1，均 +3
        public static void MaxEnergyPostfix(MegaCrit.Sts2.Core.Entities.Players.PlayerCombatState __instance, ref int __result)
        {
            try
            {
                var f = typeof(MegaCrit.Sts2.Core.Entities.Players.PlayerCombatState).GetField("_player",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                var pl = f != null ? f.GetValue(__instance) as MegaCrit.Sts2.Core.Entities.Players.Player : null;
                if (pl == null || pl.Character == null || pl.Character.Id.Entry != "ZHIJI") return;
                var st = ZhijiStore.Of(pl);
                if (st.Form != ZhijiForm.RedGod) return;
                __result += 1;   // 3.3.19：红神形态统一 3+1=4 能量（平衡不再 +3；旧代码两个分支都是 +1）
            }
            catch { }
        }

        // 启动自检：确保每张自定义卡都能取到 CanonicalVars（缺了会导致开局崩溃）
        public static void SelfCheckCards()
        {
            try
            {
                int ok = 0, bad = 0;
                foreach (var t in typeof(ZhijiCard).Assembly.GetTypes())
                {
                    if (t.IsAbstract || !typeof(ZhijiCard).IsAssignableFrom(t)) continue;
                    try
                    {
                        var inst = System.Activator.CreateInstance(t) as ZhijiCard;
                        if (inst == null) { ZLog.W("SELFTEST null " + t.Name); bad++; continue; }
                        // CanonicalVars 是 protected：用反射取，确认不为 null
                        var pi = typeof(MegaCrit.Sts2.Core.Models.CardModel).GetProperty("CanonicalVars",
                            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                        var vars = pi != null ? pi.GetValue(inst) : null;
                        if (vars == null) { ZLog.W("SELFTEST NOVARS " + t.Name); bad++; }
                        else ok++;
                    }
                    catch (Exception e)
                    {
                        var ie0 = e;
                        while (ie0.InnerException != null) ie0 = ie0.InnerException;
                        ZLog.W("SELFTEST FAIL " + t.Name + " " + ie0.GetType().Name + ": " + ie0.Message + " @" + (ie0.StackTrace ?? "").Split('\n')[0]);
                        bad++;
                    }
                }
                ZLog.W("SELFTEST cards ok=" + ok + " bad=" + bad);
            }
            catch (Exception e) { ZLog.W("SELFTEST error " + e.Message); }
        }

        /// 供"难度开关"点击时立即重新强化（按开关当下的档位重算，不叠加）
        public static void ReapplyEnemyBuff()
        {
            try
            {
                var cm = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                var cs = cm != null ? cm.DebugOnlyGetState() : null;
                if (cs == null || cs.Players == null || cs.Players.Count == 0) return;
                ApplyEnemyBuff(cs.Players[0]);
            }
            catch (Exception e) { ZLog.W("reapply buff fail " + e.Message); }
        }

        // 敌人强化：在玩家第一回合开始时执行（此时敌人血量已初始化完毕）
        public static void ApplyEnemyBuff(MegaCrit.Sts2.Core.Entities.Players.Player pl)
        {
            try
            {
                if (pl == null || Visuals.BuffMode == 0) return;
                var cs = pl.Creature != null ? pl.Creature.CombatState : null;
                if (cs == null || cs.Enemies == null) return;
                int act = 1;
                try { var rs = pl.RunState; if (rs != null) act = rs.CurrentActIndex + 1; } catch { }
                int mult = Visuals.BuffMode == 2 ? 4000 : (act <= 1 ? 5 : (act == 2 ? 10 : 20));
                int n = 0;
                foreach (var e in cs.Enemies)
                {
                    if (e == null) continue;
                    object key = e;
                    if (!_enemyBaseHp.ContainsKey(key)) _enemyBaseHp[key] = (int)e.MaxHp;
                    int baseHp = _enemyBaseHp[key];
                    e.SetMaxHpInternal(baseHp * mult);
                    if (!e.IsDead) e.SetCurrentHpInternal(e.MaxHp);
                    n++;
                }
                ZLog.W("buff enemies(late): act=" + act + " x" + mult + " count=" + n);
                Visuals.RefreshEnemyHpBars();
            }
            catch (Exception e) { ZLog.W("buff late fail " + e.Message); }
        }

        // 红神形态：拦截引擎的"回合抽牌"，改由我们发放红神牌（彻底避免双份手牌）
        public static bool DrawInternalPrefix(
            MegaCrit.Sts2.Core.Entities.Players.Player player,
            decimal count,
            bool fromHandDraw,
            ref System.Threading.Tasks.Task<System.Collections.Generic.IEnumerable<MegaCrit.Sts2.Core.Models.CardModel>> __result)
        {
            try
            {
                if (player == null) return true;
                if (player.Character == null || player.Character.Id.Entry != "ZHIJI") return true;
                var st = ZhijiStore.Of(player);
                if (st.Form != ZhijiForm.RedGod) return true;
                // 永久失控：不做红神手牌替换，正常从牌组抽牌（否则召唤卡永远摸不到）
                bool unboundDraw = player.Relics != null && player.Relics.Any(r => r is UnboundHeart);
                if (unboundDraw) return true;

                __result = System.Threading.Tasks.Task.FromResult<System.Collections.Generic.IEnumerable<MegaCrit.Sts2.Core.Models.CardModel>>(
                    System.Array.Empty<MegaCrit.Sts2.Core.Models.CardModel>());

                if (fromHandDraw)
                {
                    ZLog.W("red form: turn draw intercepted");
                    // 3.3.109 饥约 3 级「慢宴」：红神每回合抽牌 5→4（额外抽牌 AddRedCards 与变身手牌不变）。
                    __result = RedDrawAsync(player, ZhijiContract.RedHandDraw(ZhijiContract.LevelOf(player)));
                    return false;
                }
                else
                {
                    int n = count > 0m ? (int)System.Math.Ceiling(count) : 0;
                    if (n > 0) { ZLog.W("red form: extra draw " + n + " -> red cards"); AddRedCards(player, n); }
                }
                return false;
            }
            catch (Exception e) { ZLog.W("draw prefix fail " + e.Message); }
            return true;
        }


        // ===== 自动测试（仅当我手动放置 /sdcard/Download/zhiji_autotest 时启用）=====
        static bool _autoStarted;

        public static void StartAutoTestWatcher()
        {
            try
            {
                var tree = Godot.Engine.GetMainLoop() as Godot.SceneTree;
                if (tree == null || _autoWatcher != null) return;
                _autoWatcher = new Godot.Timer();
                _autoWatcher.WaitTime = 2.0;
                _autoWatcher.Autostart = true;
                _autoWatcher.Timeout += AutoTestTick;
                // 启动阶段直接加节点会失败，改为延迟挂载（AutoTestTick 本身也由 pump 驱动，节点只是保险）
                tree.Root.CallDeferred(Godot.Node.MethodName.AddChild, _autoWatcher);
                try { tree.ProcessFrame += DebugHotkeyTick; ZLog.W("process-frame hook ok"); } catch (Exception e9) { ZLog.W("process-frame hook fail " + e9.Message); }
                StartDebugPump();
                ZLog.W("autotest watcher ready");
            }
            catch (Exception e) { ZLog.W("autotest watcher fail " + e.Message); }
        }

        static Godot.Timer _autoWatcher;

        public static void AutoTestTickPublic() { AutoTestTick(); }

        static bool _f10Down;
        static bool _pumpStarted;

        // 用 SceneTreeTimer 自我重排，保证每 0.25s 跑一次（Godot Timer 在早期加节点不可靠）
        public static void StartDebugPump()
        {
            if (_pumpStarted) return;
            try
            {
                var tree = Godot.Engine.GetMainLoop() as Godot.SceneTree;
                if (tree == null) return;
                _pumpStarted = true;
                Godot.SceneTreeTimer Next()
                {
                    var t = tree.CreateTimer(0.25);
                    // 3.3.106（v3-16 实测）：OverlayWatcher._Process 在当前加载路径不 tick（occlAge 达系统运行时长），
                    // SyncUiOcclusion 必须在可靠节拍里驱动；否则 BlockingUiTypes 加了 NInspectRelicScreen 也不会隐藏
                    // _ostyLayer（战斗内遗物详情仍被遮字）。放到 0.25s debug pump（内部 150ms 节流）。
                    t.Timeout += () => { try { DebugHotkeyTick(); AutoTestTick(); Visuals.TickSceneCharacters(); Visuals.SyncUiOcclusion(); Visuals.SyncOverlayForRoom(); Visuals.SyncOverlayScale(); Visuals.SyncOverlayForUI(); Visuals.SyncStatPanel(); Visuals.TickToast(); ZhijiGuide.Tick(); } catch { } Next(); };
                    return t;
                }
                Next();
                ZLog.W("debug pump started");
            }
            catch (Exception e) { ZLog.W("debug pump fail " + e.Message); }
        }

        // 3.3.61（W5）：t:mem / t:fps 的统一内存后缀。Godot 的 MemoryStatic 在 Linux 上恒为 0，
        // 补上进程 RSS/私有内存与 GC 次数，性能基线才有可比性。
        static string PerfMemSuffix()
        {
            try
            {
                using var pr = System.Diagnostics.Process.GetCurrentProcess();
                long rss = pr.WorkingSet64 / 1048576;
                long priv = pr.PrivateMemorySize64 / 1048576;
                return " rssMB=" + rss + " privMB=" + priv
                    + " gc=" + System.GC.CollectionCount(0) + "/" + System.GC.CollectionCount(1) + "/" + System.GC.CollectionCount(2);
            }
            catch { return ""; }
        }

        // 调试热键（仅当 user://zhiji_debug 存在）：F10 = 饥饿拉满并塞一张「童年的终结」
        static long _lastCmdPollMs;
        static void DebugHotkeyTick()
        {
            try
            {
                ZLog.TickFlush();
                // 始终启用：避免"无存档+已解锁纪元"时单人模式被时间线按钮顶掉（原版逻辑）
                bool cmd = false;
                string cmdText = "";
                // 3.3.61（W5）：命令文件轮询从每帧降到 200ms。原实现每帧 File.Exists + ReadAllText，
                // 在 60fps 下每秒 60 次系统调用；0.25s debug pump 已经足以驱动 V2 命令。
                long nowCmd = System.Environment.TickCount64;
                if (nowCmd - _lastCmdPollMs >= 200)
                {
                    _lastCmdPollMs = nowCmd;
                    try
                    {
                        var cp = Godot.ProjectSettings.GlobalizePath("user://zhiji_cmd");
                        if (System.IO.File.Exists(cp))
                        {
                            cmd = true;
                            try { cmdText = System.IO.File.ReadAllText(cp).Trim().ToLowerInvariant(); } catch { }
                            try { System.IO.File.Delete(cp); } catch { }
                            ZLog.W("debug: cmd '" + cmdText + "'");
                        }
                    }
                    catch { }
                }
                if (cmd && cmdText.StartsWith("press:"))
                {
                    // 调试：按界面文字点击按钮（无头环境鼠标不可靠时用）
                    try
                    {
                        string key = cmdText.Substring(6);
                        // press:@<节点名> 按节点名称匹配（无文字的图标按钮，如 ConfirmButton）
                        string nameKey = key.StartsWith("@") ? key.Substring(1) : null;
                        if (nameKey != null) key = "";
                        var treeP = Godot.Engine.GetMainLoop() as Godot.SceneTree;
                        int hit = 0;
                        bool NameHas(Godot.Node n, string k)
                        {
                            try { return !string.IsNullOrEmpty(k) && n.Name.ToString().ToLowerInvariant().Contains(k); }
                            catch { return false; }
                        }
                        bool LabelHas(Godot.Node n, string k)
                        {
                            if (n is Godot.Label lb && !string.IsNullOrEmpty(lb.Text) && lb.Text.ToLowerInvariant().Contains(k)) return true;
                            if (n is Godot.RichTextLabel rl && !string.IsNullOrEmpty(rl.Text) && rl.Text.ToLowerInvariant().Contains(k)) return true;
                            foreach (var c in n.GetChildren()) { if (LabelHas(c, k)) return true; }
                            return false;
                        }
                        bool AncestorsVisible(Godot.Node n)
                        {
                            try
                            {
                                var p = n.GetParent();
                                int guard = 0;
                                while (p != null && guard++ < 32)
                                {
                                    if (p is Godot.CanvasItem ci2 && !ci2.Visible) return false;
                                    p = p.GetParent();
                                }
                            }
                            catch { }
                            return true;
                        }
                        void Walk(Godot.Node n)
                        {
                            if (n == null) return;
                            if (n is Godot.BaseButton b && (b.Visible) && !b.Disabled && AncestorsVisible(b))
                            {
                                string btext = (b as Godot.Button)?.Text;
                                bool nameHit = nameKey != null && NameHas(b, nameKey);
                                bool textHit = nameKey == null && !string.IsNullOrEmpty(btext) && btext.ToLowerInvariant().Contains(key);
                                bool labelHit = nameKey == null && !textHit && LabelHas(b, key);
                                if (nameHit || textHit || labelHit)
                                {
                                    b.CallDeferred(Godot.BaseButton.MethodName.EmitSignal, Godot.BaseButton.SignalName.Pressed);
                                    hit++;
                                    ZLog.W("debug: press hit " + b.GetType().Name + " label=" + labelHit + " name=" + nameHit);
                                }
                            }
                            else if (n is Godot.Control ctl && ctl.Visible && AncestorsVisible(ctl)
                                && ((nameKey != null && NameHas(n, nameKey)) || (nameKey == null && LabelHas(n, key)))
                                && !(n is Godot.Label) && !(n is Godot.RichTextLabel))
                            {
                                // v0.115.0 的菜单/确认/免责声明按钮是 NClickableControl（NButton 等）：
                                // 真实点击走 OnPressHandler -> OnReleaseHandler（内部调用 OnRelease 并发出 Released）。
                                // 只调 OnRelease 不会触发菜单的 Released 监听。
                                bool invoked = false;
                                try
                                {
                                    System.Reflection.MethodInfo FindM(Type t0, string name)
                                    {
                                        for (var tt = t0; tt != null; tt = tt.BaseType)
                                        {
                                            var mi = tt.GetMethod(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                                            if (mi != null && mi.GetParameters().Length == 0) return mi;
                                        }
                                        return null;
                                    }
                                    var pressH = FindM(n.GetType(), "OnPressHandler");
                                    var releaseH = FindM(n.GetType(), "OnReleaseHandler");
                                    if (pressH != null && releaseH != null)
                                    {
                                        pressH.Invoke(n, null);
                                        releaseH.Invoke(n, null);
                                        hit++;
                                        invoked = true;
                                        ZLog.W("debug: press ctl handlers " + n.GetType().Name);
                                    }
                                }
                                catch (Exception es) { ZLog.W("debug: press handlers fail " + es.Message); }
                                // 自定义控件（如事件选项 NEventOptionButton）：反射调用 OnRelease/Press
                                foreach (var mn in invoked ? new string[0] : new[] { "OnRelease", "Press", "OnPress", "Clicked" })
                                {
                                    var mi = n.GetType().GetMethod(mn, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                                    if (mi == null || mi.GetParameters().Length != 0) continue;
                                    try { mi.Invoke(n, null); hit++; ZLog.W("debug: press ctl " + n.GetType().Name + "." + mn); }
                                    catch (Exception ei) { ZLog.W("debug: press ctl fail " + ei.Message); }
                                    break;
                                }
                            }
                            foreach (var c in n.GetChildren()) Walk(c);
                        }
                        if (treeP != null) Walk(treeP.Root);
                        ZLog.W("debug: press '" + key + "' -> " + hit);
                    }
                    catch (Exception eP) { ZLog.W("debug press fail " + eP.Message); }
                }
                if (cmd && cmdText == "t:hooks")
                {
                    // 3.3.92（红队 P1）：查询 TryPatch* 注册结果；启动日志也有 "patched all hooks ok=.. fail=.."。
                    // 3.3.96（O-79）：总计含内联 patch 与反射契约，另列 inline=/contracts=。
                    ZLog.W("t:hooks ok=" + _hookOk + " fail=" + _hookFail + " inline=" + _inlineOk + " contracts=" + _contractOk
                        + (_hookFailNames.Count > 0 ? " failed=[" + string.Join("; ", _hookFailNames) + "]" : ""));
                }
                if (cmd && (cmdText == "next" || cmdText == "n"))
                {
                    try
                    {
                        bool mapOk = false;
                        try { var msN = MegaCrit.Sts2.Core.Nodes.Screens.Map.NMapScreen.Instance; mapOk = msN != null && Godot.GodotObject.IsInstanceValid(msN) && msN.Visible; } catch { }
                        if (!mapOk)
                        {
                            ZLog.W("debug: travel skipped (map not visible)");
                        }
                        else
                        {
                        var rmN = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                        var rsN = rmN != null ? rmN.DebugOnlyGetState() : null;
                        var curN = rsN != null ? rsN.CurrentMapPoint : null;
                        if (curN == null && rsN != null && rsN.Map != null) curN = rsN.Map.StartingMapPoint;
                        MegaCrit.Sts2.Core.Map.MapPoint childN = null;
                        if (curN != null && curN.Children != null)
                            foreach (var cc in curN.Children) { if (cc != null) { childN = cc; break; } }
                        if (childN != null)
                        {
                            ZLog.W("debug: travel -> " + childN.coord);
                            _ = MegaCrit.Sts2.Core.Nodes.Screens.Map.NMapScreen.Instance.TravelToMapCoord(childN.coord);
                        }
                        else ZLog.W("debug: no child node");
                        }
                    }
                    catch (Exception eN) { ZLog.W("debug travel fail " + eN.Message); }
                }
                if (cmd && (cmdText == "arch" || cmdText == "architect"))
                {
                    try
                    {
                        var rmA2 = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                        var rsA = rmA2 != null ? rmA2.DebugOnlyGetState() : null;
                        var curA = rsA != null ? rsA.CurrentRoom : null;
                        string curName = curA != null ? curA.GetType().Name : "null";
                        bool mapVisible = false;
                        try { var ms = MegaCrit.Sts2.Core.Nodes.Screens.Map.NMapScreen.Instance; mapVisible = ms != null && Godot.GodotObject.IsInstanceValid(ms) && ms.Visible; } catch { }
                        if (curName != "MapRoom" && !mapVisible)
                        {
                            ZLog.W("arch: not on map (" + curName + ", ui=" + mapVisible + ") -> ignored");
                        }
                        else
                        {
                            MegaCrit.Sts2.Core.Models.EventModel evModel = null;
                            try
                            {
                                var gm = typeof(MegaCrit.Sts2.Core.Models.ModelDb).GetMethod("Event", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                                var generic = gm != null ? gm.MakeGenericMethod(new[] { GameAsm().GetType("MegaCrit.Sts2.Core.Models.Events.TheArchitect", true) }) : null;
                                evModel = generic != null ? generic.Invoke(null, null) as MegaCrit.Sts2.Core.Models.EventModel : null;
                            }
                            catch (Exception eG) { ZLog.W("arch model fail " + eG.Message); }
                            if (evModel == null) ZLog.W("arch: no event model");
                            else
                            {
                                ZLog.W("arch: entering architect event");
                                _ = rmA2.EnterRoomDebug(MegaCrit.Sts2.Core.Rooms.RoomType.Event, MegaCrit.Sts2.Core.Map.MapPointType.Ancient, evModel, true);
                            }
                        }
                    }
                    catch (Exception eA2) { ZLog.W("arch fail " + eA2.Message); }
                }
                if (cmd && cmdText == "fmttest")
                {
                    try
                    {
                        var ls = new MegaCrit.Sts2.Core.Localization.LocString("cards", "DRIVE.description");
                        ls.Add(new MegaCrit.Sts2.Core.Localization.DynamicVars.DamageVar(9m, MegaCrit.Sts2.Core.ValueProps.ValueProp.Move));
                        ls.Add(new MegaCrit.Sts2.Core.Localization.DynamicVars.BlockVar(7m, MegaCrit.Sts2.Core.ValueProps.ValueProp.Move));
                        ZLog.W("fmttest raw=" + ls.GetRawText().Replace("\n", " / "));
                        ZLog.W("fmttest fmt=" + ls.GetFormattedText().Replace("\n", " / "));
                    }
                    catch (Exception eF) { ZLog.W("fmttest fail " + eF.Message); }
                }
                if (cmd && cmdText == "goldshroud")
                {
                    try
                    {
                        var cmG2 = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                        var csG2 = cmG2 != null ? cmG2.DebugOnlyGetState() : null;
                        var plG2 = csG2 != null && csG2.Players != null && csG2.Players.Count > 0 ? csG2.Players[0] : null;
                        if (plG2 != null) { var stG2 = ZhijiStore.Of(plG2); stG2.GoldShroud = !stG2.GoldShroud; ZLog.W("gold shroud=" + stG2.GoldShroud); }
                    }
                    catch (Exception eGS) { ZLog.W("goldshroud fail " + eGS.Message); }
                }
                if (cmd && cmdText == "relic:dinner_bell")
                {
                    try
                    {
                        var cmD2 = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                        var csD2 = cmD2 != null ? cmD2.DebugOnlyGetState() : null;
                        var plD2 = csD2 != null && csD2.Players != null && csD2.Players.Count > 0 ? csD2.Players[0] : null;
                        if (plD2 != null)
                        {
                            var trD2 = MegaCrit.Sts2.Core.Commands.RelicCmd.Obtain<DinnerBell>(plD2);
                            _ = trD2.ContinueWith(x => ZLog.W("debug relic DINNER_BELL ok=" + (x.Status == System.Threading.Tasks.TaskStatus.RanToCompletion)));
                        }
                    }
                    catch (Exception eDb) { ZLog.W("debug dinner bell fail " + eDb.Message); }
                }
                if (cmd && cmdText == "relic:carving_knife")
                {
                    try
                    {
                        var cmK = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                        var csK = cmK != null ? cmK.DebugOnlyGetState() : null;
                        var plK = csK != null && csK.Players != null && csK.Players.Count > 0 ? csK.Players[0] : null;
                        if (plK != null) { var trK = MegaCrit.Sts2.Core.Commands.RelicCmd.Obtain<CarvingKnife>(plK); _ = trK.ContinueWith(x => ZLog.W("debug relic KNIFE ok=" + (x.Status == System.Threading.Tasks.TaskStatus.RanToCompletion))); }
                    }
                    catch (Exception eK) { ZLog.W("debug knife fail " + eK.Message); }
                }
                if (cmd && (cmdText == "relic:crimson_visor" || cmdText == "relic:blood_hourglass"))
                {
                    try
                    {
                        var cmX = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                        var csX = cmX != null ? cmX.DebugOnlyGetState() : null;
                        var plX = csX != null && csX.Players != null && csX.Players.Count > 0 ? csX.Players[0] : null;
                        if (plX != null)
                        {
                            if (cmdText == "relic:crimson_visor") _ = MegaCrit.Sts2.Core.Commands.RelicCmd.Obtain<CrimsonVisor>(plX);
                            else _ = MegaCrit.Sts2.Core.Commands.RelicCmd.Obtain<BloodHourglass>(plX);
                            ZLog.W("debug relic " + cmdText);
                        }
                    }
                    catch (Exception eX) { ZLog.W("debug relic fail " + eX.Message); }
                }
                if (cmd && (cmdText == "relic:vile_purse" || cmdText == "relic:hunger_bell"))
                {
                    try
                    {
                        var cmP = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                        var csP = cmP != null ? cmP.DebugOnlyGetState() : null;
                        var plP = csP != null && csP.Players != null && csP.Players.Count > 0 ? csP.Players[0] : null;
                        if (plP != null)
                        {
                            if (cmdText == "relic:vile_purse") _ = MegaCrit.Sts2.Core.Commands.RelicCmd.Obtain<VilePurse>(plP);
                            else _ = MegaCrit.Sts2.Core.Commands.RelicCmd.Obtain<HungerBell>(plP);
                            ZLog.W("debug relic " + cmdText);
                        }
                    }
                    catch (Exception eP2) { ZLog.W("debug purse fail " + eP2.Message); }
                }
                if (cmd && (cmdText == "relic:vile_watch" || cmdText == "relic:vile_crown"))
                {
                    try
                    {
                        var cmV = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                        var csV = cmV != null ? cmV.DebugOnlyGetState() : null;
                        var plV = csV != null && csV.Players != null && csV.Players.Count > 0 ? csV.Players[0] : null;
                        if (plV != null)
                        {
                            if (cmdText == "relic:vile_watch") _ = MegaCrit.Sts2.Core.Commands.RelicCmd.Obtain<VileWatch>(plV);
                            else _ = MegaCrit.Sts2.Core.Commands.RelicCmd.Obtain<VileCrown>(plV);
                            ZLog.W("debug relic " + cmdText);
                        }
                    }
                    catch (Exception eV) { ZLog.W("debug vile relic fail " + eV.Message); }
                }
                if (cmd && (cmdText == "relic:blood_funnel" || cmdText == "relic:black_napkin"))
                {
                    try
                    {
                        var cmR = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                        var csR = cmR != null ? cmR.DebugOnlyGetState() : null;
                        var plR = csR != null && csR.Players != null && csR.Players.Count > 0 ? csR.Players[0] : null;
                        if (plR != null)
                        {
                            if (cmdText == "relic:blood_funnel") _ = MegaCrit.Sts2.Core.Commands.RelicCmd.Obtain<BloodFunnel>(plR);
                            else _ = MegaCrit.Sts2.Core.Commands.RelicCmd.Obtain<BlackNapkin>(plR);
                            ZLog.W("debug relic " + cmdText);
                        }
                    }
                    catch (Exception eRN) { ZLog.W("debug relic fail " + eRN.Message); }
                }
                if (cmd && cmdText == "relic:blood_nail")
                {
                    try
                    {
                        var cmN = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                        var csN = cmN != null ? cmN.DebugOnlyGetState() : null;
                        var plN = csN != null && csN.Players != null && csN.Players.Count > 0 ? csN.Players[0] : null;
                        if (plN != null) { var trN = MegaCrit.Sts2.Core.Commands.RelicCmd.Obtain<BloodNail>(plN); _ = trN.ContinueWith(x => ZLog.W("debug relic NAIL ok=" + (x.Status == System.Threading.Tasks.TaskStatus.RanToCompletion))); }
                    }
                    catch (Exception eN) { ZLog.W("debug nail fail " + eN.Message); }
                }
                if (cmd && cmdText == "relic:blood_goblet")
                {
                    try
                    {
                        var cmG = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                        var csG = cmG != null ? cmG.DebugOnlyGetState() : null;
                        var plG = csG != null && csG.Players != null && csG.Players.Count > 0 ? csG.Players[0] : null;
                        if (plG != null) { var trG = MegaCrit.Sts2.Core.Commands.RelicCmd.Obtain<BloodGoblet>(plG); _ = trG.ContinueWith(x => ZLog.W("debug relic GOBLET ok=" + (x.Status == System.Threading.Tasks.TaskStatus.RanToCompletion))); }
                    }
                    catch (Exception eG) { ZLog.W("debug goblet fail " + eG.Message); }
                }
                if (cmd && cmdText == "relic:endless_plate")
                {
                    try
                    {
                        var cmP = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                        var csP2 = cmP != null ? cmP.DebugOnlyGetState() : null;
                        var plP = csP2 != null && csP2.Players != null && csP2.Players.Count > 0 ? csP2.Players[0] : null;
                        if (plP != null) { var trP = MegaCrit.Sts2.Core.Commands.RelicCmd.Obtain<EndlessPlate>(plP); _ = trP.ContinueWith(x => ZLog.W("debug relic PLATE ok=" + (x.Status == System.Threading.Tasks.TaskStatus.RanToCompletion))); }
                    }
                    catch (Exception eP) { ZLog.W("debug plate fail " + eP.Message); }
                }
                if (cmd && cmdText == "relic:bleed_board")
                {
                    try
                    {
                        var cmB = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                        var csB = cmB != null ? cmB.DebugOnlyGetState() : null;
                        var plB = csB != null && csB.Players != null && csB.Players.Count > 0 ? csB.Players[0] : null;
                        if (plB != null)
                        {
                            var trB = MegaCrit.Sts2.Core.Commands.RelicCmd.Obtain<BleedBoard>(plB);
                            _ = trB.ContinueWith(x => ZLog.W("debug relic BLEED_BOARD ok=" + (x.Status == System.Threading.Tasks.TaskStatus.RanToCompletion)));
                        }
                    }
                    catch (Exception eBd) { ZLog.W("debug bleed board fail " + eBd.Message); }
                }
                if (cmd && cmdText == "relic:golden_shroud")
                {
                    try
                    {
                        var cmR2 = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                        var csR2 = cmR2 != null ? cmR2.DebugOnlyGetState() : null;
                        var plR2 = csR2 != null && csR2.Players != null && csR2.Players.Count > 0 ? csR2.Players[0] : null;
                        if (plR2 != null)
                        {
                            var rm = MegaCrit.Sts2.Core.Models.ModelDb.Relic<GoldenShroud>();
                            if (rm != null)
                            {
                                var tr = MegaCrit.Sts2.Core.Commands.RelicCmd.Obtain<GoldenShroud>(plR2);
                                _ = tr.ContinueWith(x => ZLog.W("debug relic GOLDEN_SHROUD ok=" + (x.Status == System.Threading.Tasks.TaskStatus.RanToCompletion) + (x.Exception != null ? (" err=" + x.Exception.GetBaseException().Message) : "")));
                            }
                        }
                    }
                    catch (Exception eRl) { ZLog.W("debug relic fail " + eRl.Message); }
                }
                if (cmd && cmdText == "diner")
                {
                    try
                    {
                        var rmD = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                        var rsD = rmD != null ? rmD.DebugOnlyGetState() : null;
                        if (rsD != null)
                        {
                            var evD = MegaCrit.Sts2.Core.Models.ModelDb.Event<MegaCrit.Sts2.Core.Models.Events.WoodCarvings>();
                            MegaCrit.Sts2.Core.Map.MapCoord coord = rsD.CurrentMapCoord.HasValue ? rsD.CurrentMapCoord.Value : new MegaCrit.Sts2.Core.Map.MapCoord(0, 0);
                            var tD = rmD.EnterMapCoordDebug(coord, MegaCrit.Sts2.Core.Rooms.RoomType.Event, MegaCrit.Sts2.Core.Map.MapPointType.Unassigned, evD, true);
                            _ = tD.ContinueWith(x => ZLog.W("debug diner opened ok=" + (x.Status == System.Threading.Tasks.TaskStatus.RanToCompletion) + (x.Exception != null ? (" err=" + x.Exception.GetBaseException().Message) : "")));
                        }
                    }
                    catch (Exception eD2) { ZLog.W("debug diner fail " + eD2.Message); }
                }
                if (cmd && cmdText == "relic:crimson_cradle")
                {
                    try
                    {
                        var plCc = DebugPlayer();
                        if (plCc != null) { var trCc = MegaCrit.Sts2.Core.Commands.RelicCmd.Obtain<CrimsonCradle>(plCc); _ = trCc.ContinueWith(x => ZLog.W("debug relic CRIMSON_CRADLE ok=" + (x.Status == System.Threading.Tasks.TaskStatus.RanToCompletion))); }
                        else ZLog.W("debug relic crimson_cradle: no player");
                    }
                    catch (Exception eCc) { ZLog.W("debug cradle fail " + eCc.Message); }
                }
                if (cmd && cmdText == "relic:shadow_cloak")
                {
                    try
                    {
                        var plSc = DebugPlayer();
                        if (plSc != null) { var trSc = MegaCrit.Sts2.Core.Commands.RelicCmd.Obtain<ShadowCloak>(plSc); _ = trSc.ContinueWith(x => ZLog.W("debug relic SHADOW_CLOAK ok=" + (x.Status == System.Threading.Tasks.TaskStatus.RanToCompletion))); }
                        else ZLog.W("debug relic shadow_cloak: no player");
                    }
                    catch (Exception eSc) { ZLog.W("debug shadow cloak fail " + eSc.Message); }
                }
                if (cmd && cmdText == "relic:afterimage_chime")
                {
                    try
                    {
                        var plAc = DebugPlayer();
                        if (plAc != null)
                        {
                            var trAc = MegaCrit.Sts2.Core.Commands.RelicCmd.Obtain<AfterimageChime>(plAc);
                            _ = trAc.ContinueWith(x => ZLog.W("debug relic AFTERIMAGE_CHIME ok=" + (x.Status == System.Threading.Tasks.TaskStatus.RanToCompletion)));
                            ZLog.W("afterimage chime granted");
                        }
                        else ZLog.W("debug relic afterimage_chime: no player");
                    }
                    catch (Exception eAc) { ZLog.W("debug afterimage chime fail " + eAc.Message); }
                }
                if (cmd && cmdText == "relic:foresee_charm")
                {
                    try
                    {
                        var plFc = DebugPlayer();
                        if (plFc != null)
                        {
                            var trFc = MegaCrit.Sts2.Core.Commands.RelicCmd.Obtain<ForeseeCharm>(plFc);
                            _ = trFc.ContinueWith(x => ZLog.W("debug relic FORESEE_CHARM ok=" + (x.Status == System.Threading.Tasks.TaskStatus.RanToCompletion)));
                            ZLog.W("foresee charm granted");
                        }
                        else ZLog.W("debug relic foresee_charm: no player");
                    }
                    catch (Exception eFc) { ZLog.W("debug foresee charm fail " + eFc.Message); }
                }
                if (cmd && cmdText == "relic:crimson_stage")
                {
                    try
                    {
                        var plCs = DebugPlayer();
                        if (plCs != null) { var trCs = MegaCrit.Sts2.Core.Commands.RelicCmd.Obtain<CrimsonStage>(plCs); _ = trCs.ContinueWith(x => ZLog.W("debug relic CRIMSON_STAGE ok=" + (x.Status == System.Threading.Tasks.TaskStatus.RanToCompletion))); }
                        else ZLog.W("debug relic crimson_stage: no player");
                    }
                    catch (Exception eCs) { ZLog.W("debug crimson stage fail " + eCs.Message); }
                }
                if (cmd && cmdText == "relic:stigmata")
                {
                    try
                    {
                        var plStg = DebugPlayer();
                        if (plStg != null) { var trStg = MegaCrit.Sts2.Core.Commands.RelicCmd.Obtain<Stigmata>(plStg); _ = trStg.ContinueWith(x => ZLog.W("debug relic STIGMATA ok=" + (x.Status == System.Threading.Tasks.TaskStatus.RanToCompletion))); }
                        else ZLog.W("debug relic stigmata: no player");
                    }
                    catch (Exception eStg) { ZLog.W("debug stigmata fail " + eStg.Message); }
                }
                if (cmd && cmdText.StartsWith("bleed:"))
                {
                    try
                    {
                        int nB = 5; int.TryParse(cmdText.Substring(6), out nB);
                        var cmBl = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                        var csBl = cmBl != null ? cmBl.DebugOnlyGetState() : null;
                        if (csBl != null && csBl.Enemies != null)
                        {
                            foreach (var e in csBl.Enemies)
                            {
                                if (e == null || e.IsDead) continue;
                                _ = MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<BleedPower>(null, e, nB, e, null, true);
                                ZLog.W("debug bleed +" + nB + " -> " + e.GetPowerAmount<BleedPower>() + " on " + e.Name);
                                break;
                            }
                        }
                    }
                    catch (Exception eBl) { ZLog.W("debug bleed fail " + eBl.Message); }
                }
                if (cmd && cmdText == "deck")
                {
                    try
                    {
                        var rmDk = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                        var rsDk = rmDk != null ? rmDk.DebugOnlyGetState() : null;
                        var plDk = rsDk != null && rsDk.Players != null && rsDk.Players.Count > 0 ? rsDk.Players[0] : null;
                        if (plDk != null && plDk.Deck != null)
                        {
                            var sb = new System.Text.StringBuilder();
                            foreach (var c in plDk.Deck.Cards) sb.Append(c.Id.Entry + " ");
                            ZLog.W("deck(" + plDk.Deck.Cards.Count + "): " + sb.ToString());
                        }
                    }
                    catch (Exception eDk) { ZLog.W("deck fail " + eDk.Message); }
                }
                if (cmd && cmdText.StartsWith("ticks:"))
                {
                    try
                    {
                        int nT = 0; int.TryParse(cmdText.Substring(6), out nT);
                        var cmT = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                        var csT = cmT != null ? cmT.DebugOnlyGetState() : null;
                        var plT = csT != null && csT.Players != null && csT.Players.Count > 0 ? csT.Players[0] : null;
                        if (plT != null) { ZhijiStore.Of(plT).BleedTicks = nT; ZLog.W("debug ticks=" + nT); }
                    }
                    catch (Exception eT) { ZLog.W("debug ticks fail " + eT.Message); }
                }
                if (cmd && cmdText == "proceed")
                {
                    try
                    {
                        var tNR = GameAsm() != null ? GameAsm().GetType("MegaCrit.Sts2.Core.Nodes.Rooms.NEventRoom", false) : null;
                        if (tNR != null)
                        {
                            // 3.3.59：v0.115.0 的 NEventRoom.Proceed 是 static Task（旧命令按实例方法查找，
                            // 日志一直是 "debug proceed: no method"）；带 Instances 的旧签名也保留兼容。
                            var mP = tNR.GetMethod("Proceed", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                            if (mP != null)
                            {
                                mP.Invoke(null, null);
                                ZLog.W("debug proceed invoked (static)");
                            }
                            else
                            {
                                var instP = tNR.GetProperty("Instance", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)?.GetValue(null);
                                var mP2 = tNR.GetMethod("Proceed", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                                if (instP != null && mP2 != null) { mP2.Invoke(instP, null); ZLog.W("debug proceed invoked (instance)"); }
                                else ZLog.W("debug proceed: no method");
                            }
                        }
                    }
                    catch (Exception eP3) { ZLog.W("debug proceed fail " + eP3.GetBaseException().Message); }
                }
                if (cmd && cmdText == "endturn")
                {
                    // 3.3.59 测试台：直接调用当前战斗界面 EndTurnButton.CallReleaseLogic()。
                    // 等价于真实点击「结束回合」，用于 V2 回合切换/额外回合/召唤/持续伤害验证。
                    try
                    {
                        var treeEt = Godot.Engine.GetMainLoop() as Godot.SceneTree;
                        Godot.Node btnEt = null;
                        void FindEt(Godot.Node n)
                        {
                            if (btnEt != null || n == null) return;
                            try { if (n.Name != null && n.Name.ToString() == "EndTurnButton") { btnEt = n; return; } } catch { }
                            foreach (var c in n.GetChildren()) FindEt(c);
                        }
                        if (treeEt != null) FindEt(treeEt.Root);
                        if (btnEt == null) ZLog.W("debug endturn: button not found");
                        else
                        {
                            var mEt = btnEt.GetType().GetMethod("CallReleaseLogic", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                            if (mEt != null) { mEt.Invoke(btnEt, null); ZLog.W("debug endturn invoked"); }
                            else ZLog.W("debug endturn: no CallReleaseLogic");
                        }
                    }
                    catch (Exception eEt) { ZLog.W("debug endturn fail " + eEt.GetBaseException().Message); }
                }
                if (cmd && cmdText == "scene:off") { Visuals.SceneEnabled = false; ZLog.W("scene sprites off"); }
                if (cmd && cmdText == "scene:on") { Visuals.SceneEnabled = true; ZLog.W("scene sprites on"); }
                if (cmd && cmdText == "proceedroom")
                {
                    try
                    {
                        var treeP = Godot.Engine.GetMainLoop() as Godot.SceneTree;
                        int hitP = 0;
                        if (treeP != null) hitP = PressProceedButtons(treeP.Root);
                        ZLog.W("proceedroom hit=" + hitP);
                    }
                    catch (Exception eP) { ZLog.W("proceedroom fail " + eP.GetBaseException().Message); }
                }
                if (cmd && cmdText == "shopinfo")
                {
                    try
                    {
                        var rmSI = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                        var rsSI = rmSI != null ? rmSI.DebugOnlyGetState() : null;
                        var roomSI = rsSI != null ? rsSI.CurrentRoom : null;
                        ZLog.W("shopinfo room=" + (roomSI != null ? roomSI.GetType().Name : "null"));
                        // 3.3.60：v0.115.0 的商店库存挂在 RunManager.MerchantSynchronizer.GetLocalInventory()，
                        // MerchantRoom 本身没有 GetLocalInventory（旧命令永远 inv null）；保留旧反射作兜底。
                        object inv = null;
                        try
                        {
                            var syncSI = rmSI != null ? rmSI.MerchantSynchronizer : null;
                            if (syncSI != null) inv = syncSI.GetLocalInventory();
                        }
                        catch (Exception eSync) { ZLog.W("shopinfo sync fail " + eSync.Message); }
                        if (inv == null && roomSI != null)
                        {
                            var gm = roomSI.GetType().GetMethod("GetLocalInventory", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                            inv = gm != null ? gm.Invoke(roomSI, null) : null;
                        }
                        if (inv == null) ZLog.W("shopinfo inv null");
                        else
                        {
                            try
                            {
                                var allP = inv.GetType().GetProperty("AllEntries");
                                var all = allP != null ? allP.GetValue(inv) as System.Collections.IEnumerable : null;
                                int n = 0, stocked = 0;
                                var sb = new System.Text.StringBuilder();
                                if (all != null)
                                {
                                    foreach (var e in all)
                                    {
                                        n++;
                                        var crP = e.GetType().GetProperty("CreationResult");
                                        var cr = crP != null ? crP.GetValue(e) : null;
                                        var stP = e.GetType().GetProperty("IsStocked");
                                        bool st = stP != null && (bool)stP.GetValue(e);
                                        if (st) stocked++;
                                        if (n <= 12)
                                        {
                                            string card = "null";
                                            if (cr != null)
                                            {
                                                var cardP = cr.GetType().GetProperty("Card");
                                                var c = cardP != null ? cardP.GetValue(cr) : null;
                                                if (c != null) card = (string)c.GetType().GetProperty("Id").GetValue(c).ToString();
                                            }
                                            sb.Append(e.GetType().Name).Append(":").Append(st ? "S" : "-").Append(":").Append(card).Append(" ");
                                        }
                                    }
                                }
                                ZLog.W("shopinfo entries=" + n + " stocked=" + stocked + " | " + sb.ToString());
                            }
                            catch (Exception eInv) { ZLog.W("shopinfo inv parse fail " + eInv.GetBaseException().Message); }
                        }
                    }
                    catch (Exception eSI) { ZLog.W("shopinfo fail " + eSI.GetBaseException().Message); }
                }
                if (cmd && cmdText == "shroud:off")
                {
                    try
                    {
                        var rmS = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                        var rsS2 = rmS != null ? rmS.DebugOnlyGetState() : null;
                        var plS = rsS2 != null && rsS2.Players != null && rsS2.Players.Count > 0 ? rsS2.Players[0] : null;
                        if (plS != null)
                        {
                            var found = new System.Collections.Generic.List<GoldenShroud>();
                            if (plS.Relics != null) foreach (var r in plS.Relics) { if (r is GoldenShroud g) found.Add(g); }
                            foreach (var g in found) { try { _ = MegaCrit.Sts2.Core.Commands.RelicCmd.Remove(g); } catch { } }
                            ZLog.W("shroud:off removed " + found.Count + " relic(s)");
                            var tOff = (Godot.Engine.GetMainLoop() as Godot.SceneTree)?.CreateTimer(0.6);
                            if (tOff != null) tOff.Timeout += () => { try { ZhijiStore.Of(plS).GoldShroud = false; ZLog.W("shroud:off flag cleared"); } catch { } };
                        }
                    }
                    catch (Exception eSO) { ZLog.W("shroud:off fail " + eSO.GetBaseException().Message); }
                }
                if (cmd && cmdText.StartsWith("frenzy:"))
                {
                    try
                    {
                        string wantF = cmdText.Substring(7).Trim().ToUpperInvariant();
                        var plF = DebugPlayer();
                        MegaCrit.Sts2.Core.Models.CardModel cardF = null;
                        if (plF != null)
                        {
                            var handF = MegaCrit.Sts2.Core.Entities.Cards.CardPile.Get(MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand, plF);
                            if (handF != null) foreach (var c in handF.Cards) if (c != null && c.Id.Entry == wantF) { cardF = c; break; }
                        }
                        if (cardF == null) ZLog.W("frenzy: card not in hand");
                        else
                        {
                            var enchF = MegaCrit.Sts2.Core.Commands.CardCmd.Enchant<UnboundRage>(cardF, 1m);
                            ZLog.W("frenzy enchant " + wantF + " -> " + (enchF != null ? enchF.Id.Entry : "null"));
                        }
                    }
                    catch (Exception eF) { ZLog.W("frenzy fail " + eF.GetBaseException().Message); }
                }
                if (cmd && cmdText.StartsWith("enchant:"))
                {
                    try
                    {
                        string wantE = cmdText.Substring(8).Trim().ToUpperInvariant();
                        var cmE = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                        var csE = cmE != null ? cmE.DebugOnlyGetState() : null;
                        var plE = csE != null && csE.Players != null && csE.Players.Count > 0 ? csE.Players[0] : null;
                        if (plE != null && plE.Creature != null)
                        {
                            MegaCrit.Sts2.Core.Models.CardModel cardE = null;
                            try { if (plE != null) { var handE = MegaCrit.Sts2.Core.Entities.Cards.CardPile.Get(MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand, plE); if (handE != null) foreach (var c in handE.Cards) if (c != null && c.Id.Entry == wantE) { cardE = c; break; } } } catch { }
                            if (cardE != null)
                            {
                                var ench = MegaCrit.Sts2.Core.Commands.CardCmd.Enchant<MegaCrit.Sts2.Core.Models.Enchantments.Sharp>(cardE, 2m);
                                ZLog.W("debug enchant " + wantE + " -> " + (ench != null ? ench.Id.Entry : "null"));
                            }
                            else ZLog.W("debug enchant: card not in hand");
                        }
                    }
                    catch (Exception eE) { ZLog.W("debug enchant fail " + eE.GetBaseException().Message); }
                }
                if (cmd && cmdText.StartsWith("giveup:"))
                {
                    try
                    {
                        string wantU = cmdText.Substring(7).Trim().ToUpperInvariant();
                        var cmU2 = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                        var csU2 = cmU2 != null ? cmU2.DebugOnlyGetState() : null;
                        var plU2 = csU2 != null && csU2.Players != null && csU2.Players.Count > 0 ? csU2.Players[0] : null;
                        if (plU2 != null && csU2 != null)
                        {
                            MegaCrit.Sts2.Core.Models.CardModel protoU = null;
                            foreach (var c in MegaCrit.Sts2.Core.Models.ModelDb.AllCards) if (c != null && c.Id.Entry == wantU) { protoU = c; break; }
                            if (protoU != null)
                            {
                                var instU = csU2.CreateCard(protoU, plU2);
                                instU.UpgradeInternal();
                                try { instU.FinalizeUpgradeInternal(); } catch { }
                                _ = MegaCrit.Sts2.Core.Commands.CardPileCmd.Add(instU,
                                    MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand,
                                    MegaCrit.Sts2.Core.Entities.Cards.CardPilePosition.Top, null, false);
                                ZLog.W("debug giveup " + wantU + " up=" + instU.IsUpgraded);
                            }
                        }
                    }
                    catch (Exception eGU) { ZLog.W("giveup fail " + eGU.GetBaseException().Message); }
                }
                if (cmd && cmdText == "poolcount")
                {
                    try
                    {
                        var pool = MegaCrit.Sts2.Core.Models.ModelDb.CardPool<ZhijiCardPool>();
                        int total = 0, vanilla = 0, nulls = 0;
                        var sb = new System.Text.StringBuilder();
                        if (pool != null && pool.AllCards != null)
                            foreach (var c in pool.AllCards)
                            {
                                total++;
                                if (c == null) { nulls++; continue; }
                                if (!(c is ZhijiCard)) { vanilla++; if (vanilla <= 12) sb.Append(c.Id.Entry).Append(" "); }
                            }
                        ZLog.W("poolcount total=" + total + " vanilla=" + vanilla + " null=" + nulls + " | " + sb.ToString());
                        // 3.3.95（红队 P1 #9）：卡池/遗物池硬校验（期望模型/三稀有度/Basic+Strike+Defend/空值）
                        ZLog.W("pool validate cards: " + ZhijiCardPool.ValidateRuntime());
                        ZLog.W("pool validate relics: " + ZhijiRelicPool.ValidateRuntime());
                    }
                    catch (Exception ePC) { ZLog.W("poolcount fail " + ePC.GetBaseException().Message); }
                }
                if (cmd && cmdText == "church")
                {
                    try
                    {
                        var evD2 = MegaCrit.Sts2.Core.Models.ModelDb.Event<MegaCrit.Sts2.Core.Models.Events.DollRoom>();
                        if (evD2 != null)
                        {
                            var rmD2 = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                            var tD2 = rmD2.EnterRoomDebug(MegaCrit.Sts2.Core.Rooms.RoomType.Event, MegaCrit.Sts2.Core.Map.MapPointType.Unassigned, evD2, true);
                            _ = tD2.ContinueWith(x => ZLog.W("church room ok=" + (x.Status == System.Threading.Tasks.TaskStatus.RanToCompletion)));
                        }
                    }
                    catch (Exception eC2) { ZLog.W("church open fail " + eC2.GetBaseException().Message); }
                }
                if (cmd && cmdText == "hatch")
                {
                    try
                    {
                        var evH2 = MegaCrit.Sts2.Core.Models.ModelDb.Event<MegaCrit.Sts2.Core.Models.Events.Reflections>();
                        if (evH2 != null)
                        {
                            var tH2 = MegaCrit.Sts2.Core.Runs.RunManager.Instance.EnterRoomDebug(MegaCrit.Sts2.Core.Rooms.RoomType.Event, MegaCrit.Sts2.Core.Map.MapPointType.Unassigned, evH2, true);
                            _ = tH2.ContinueWith(x => ZLog.W("hatch room ok=" + (x.Status == System.Threading.Tasks.TaskStatus.RanToCompletion)));
                        }
                    }
                    catch (Exception eH3) { ZLog.W("hatch open fail " + eH3.GetBaseException().Message); }
                }
                if (cmd && cmdText == "festival")
                {
                    try
                    {
                        var evF = MegaCrit.Sts2.Core.Models.ModelDb.Event<MegaCrit.Sts2.Core.Models.Events.SelfHelpBook>();
                        if (evF != null)
                        {
                            var tF = MegaCrit.Sts2.Core.Runs.RunManager.Instance.EnterRoomDebug(MegaCrit.Sts2.Core.Rooms.RoomType.Event, MegaCrit.Sts2.Core.Map.MapPointType.Unassigned, evF, true);
                            _ = tF.ContinueWith(x => ZLog.W("festival room ok=" + (x.Status == System.Threading.Tasks.TaskStatus.RanToCompletion)));
                        }
                    }
                    catch (Exception eF2) { ZLog.W("festival open fail " + eF2.GetBaseException().Message); }
                }
                if (cmd && cmdText == "council")
                {
                    try
                    {
                        var evC = MegaCrit.Sts2.Core.Models.ModelDb.Event<MegaCrit.Sts2.Core.Models.Events.RanwidTheElder>();
                        if (evC != null)
                        {
                            var tC = MegaCrit.Sts2.Core.Runs.RunManager.Instance.EnterRoomDebug(MegaCrit.Sts2.Core.Rooms.RoomType.Event, MegaCrit.Sts2.Core.Map.MapPointType.Unassigned, evC, true);
                            _ = tC.ContinueWith(x => ZLog.W("council room ok=" + (x.Status == System.Threading.Tasks.TaskStatus.RanToCompletion)));
                        }
                    }
                    catch (Exception eC2) { ZLog.W("council open fail " + eC2.GetBaseException().Message); }
                }
                if (cmd && cmdText == "feast")
                {
                    // 3.3.80：打开第三层宿主（RoundTeaParty）；满足「第三层 + 红神之心 + 未完成」时
                    // 前缀会把标题/描述/选项替换为「红神余宴」。
                    try
                    {
                        var evF2 = MegaCrit.Sts2.Core.Models.ModelDb.Event<MegaCrit.Sts2.Core.Models.Events.RoundTeaParty>();
                        if (evF2 != null)
                        {
                            var tF2 = MegaCrit.Sts2.Core.Runs.RunManager.Instance.EnterRoomDebug(MegaCrit.Sts2.Core.Rooms.RoomType.Event, MegaCrit.Sts2.Core.Map.MapPointType.Unassigned, evF2, true);
                            _ = tF2.ContinueWith(x => ZLog.W("feast room ok=" + (x.Status == System.Threading.Tasks.TaskStatus.RanToCompletion)));
                        }
                    }
                    catch (Exception eF3) { ZLog.W("feast open fail " + eF3.GetBaseException().Message); }
                }
                if (cmd && cmdText == "theater")
                {
                    try
                    {
                        var evT = MegaCrit.Sts2.Core.Models.ModelDb.Event<MegaCrit.Sts2.Core.Models.Events.TeaMaster>();
                        if (evT != null)
                        {
                            var tT = MegaCrit.Sts2.Core.Runs.RunManager.Instance.EnterRoomDebug(MegaCrit.Sts2.Core.Rooms.RoomType.Event, MegaCrit.Sts2.Core.Map.MapPointType.Unassigned, evT, true);
                            _ = tT.ContinueWith(x => ZLog.W("theater room ok=" + (x.Status == System.Threading.Tasks.TaskStatus.RanToCompletion)));
                        }
                    }
                    catch (Exception eT2) { ZLog.W("theater open fail " + eT2.GetBaseException().Message); }
                }
                if (cmd && cmdText == "gift")
                {
                    try
                    {
                        var evG2 = MegaCrit.Sts2.Core.Models.ModelDb.Event<MegaCrit.Sts2.Core.Models.Events.SunkenStatue>();
                        if (evG2 != null)
                        {
                            var tG2 = MegaCrit.Sts2.Core.Runs.RunManager.Instance.EnterRoomDebug(MegaCrit.Sts2.Core.Rooms.RoomType.Event, MegaCrit.Sts2.Core.Map.MapPointType.Unassigned, evG2, true);
                            _ = tG2.ContinueWith(x => ZLog.W("gift room ok=" + (x.Status == System.Threading.Tasks.TaskStatus.RanToCompletion)));
                        }
                    }
                    catch (Exception eG3) { ZLog.W("gift open fail " + eG3.GetBaseException().Message); }
                }
                if (cmd && cmdText == "market")
                {
                    try
                    {
                        var evM = MegaCrit.Sts2.Core.Models.ModelDb.Event<MegaCrit.Sts2.Core.Models.Events.SlipperyBridge>();
                        if (evM != null)
                        {
                            var tM = MegaCrit.Sts2.Core.Runs.RunManager.Instance.EnterRoomDebug(MegaCrit.Sts2.Core.Rooms.RoomType.Event, MegaCrit.Sts2.Core.Map.MapPointType.Unassigned, evM, true);
                            _ = tM.ContinueWith(x => ZLog.W("market room ok=" + (x.Status == System.Threading.Tasks.TaskStatus.RanToCompletion)));
                        }
                    }
                    catch (Exception eM2) { ZLog.W("market open fail " + eM2.GetBaseException().Message); }
                }
                if (cmd && cmdText == "crossroad")
                {
                    try
                    {
                        var evFk = MegaCrit.Sts2.Core.Models.ModelDb.Event<MegaCrit.Sts2.Core.Models.Events.ThisOrThat>();
                        if (evFk != null)
                        {
                            var tFk = MegaCrit.Sts2.Core.Runs.RunManager.Instance.EnterRoomDebug(MegaCrit.Sts2.Core.Rooms.RoomType.Event, MegaCrit.Sts2.Core.Map.MapPointType.Unassigned, evFk, true);
                            _ = tFk.ContinueWith(x => ZLog.W("crossroad room ok=" + (x.Status == System.Threading.Tasks.TaskStatus.RanToCompletion)));
                        }
                    }
                    catch (Exception eFk) { ZLog.W("crossroad open fail " + eFk.GetBaseException().Message); }
                }
                if (cmd && cmdText == "altar")
                {
                    try
                    {
                        var evA = MegaCrit.Sts2.Core.Models.ModelDb.Event<MegaCrit.Sts2.Core.Models.Events.WhisperingHollow>();
                        if (evA != null)
                        {
                            var tA = MegaCrit.Sts2.Core.Runs.RunManager.Instance.EnterRoomDebug(MegaCrit.Sts2.Core.Rooms.RoomType.Event, MegaCrit.Sts2.Core.Map.MapPointType.Unassigned, evA, true);
                            _ = tA.ContinueWith(x => ZLog.W("altar room ok=" + (x.Status == System.Threading.Tasks.TaskStatus.RanToCompletion)));
                        }
                    }
                    catch (Exception eA) { ZLog.W("altar open fail " + eA.GetBaseException().Message); }
                }
                if (cmd && cmdText == "autoplay")
                {
                    try { var plAp = DebugPlayer(); if (plAp != null) { ZhijiStore.Once(plAp, "force_auto"); ZLog.W("debug autoplay armed"); } } catch { }
                }
                if (cmd && cmdText.StartsWith("popup:"))
                {
                    try { Visuals.Popup(cmdText.Substring(6), new Godot.Color(1f, 0.25f, 0.2f)); ZLog.W("debug popup"); } catch { }
                }
                if (cmd && cmdText.StartsWith("pulse:"))
                {
                    try
                    {
                        int nP = 0; int.TryParse(cmdText.Substring(6), out nP);
                        var plP2 = DebugPlayer();
                        if (plP2 != null)
                        {
                            var stP = ZhijiStore.Of(plP2);
                            int before = stP.Pulse, beforeH = stP.Hunger;
                            stP.AddPulse(nP);
                            ZLog.W("debug pulse +" + nP + " : pulse " + before + "->" + stP.Pulse + " hunger " + beforeH + "->" + stP.Hunger);
                        }
                    }
                    catch (Exception eP2) { ZLog.W("debug pulse fail " + eP2.Message); }
                }
                if (cmd && cmdText.StartsWith("hunger:"))
                {
                    try
                    {
                        int nH = 0; int.TryParse(cmdText.Substring(7), out nH);
                        var plH = DebugPlayer();
                        if (plH != null) { ZhijiStore.Of(plH).Hunger = nH; ZLog.W("debug hunger=" + nH); }
                    }
                    catch (Exception eH) { ZLog.W("debug hunger fail " + eH.Message); }
                }
                if (cmd && cmdText.StartsWith("debt:"))
                {
                    try
                    {
                        int nD = 0; int.TryParse(cmdText.Substring(5), out nD);
                        var plD = DebugPlayer();
                        if (plD != null) { ZhijiStore.Of(plD).Debt = System.Math.Max(0, nD); ZLog.W("debug debt=" + ZhijiStore.Of(plD).Debt); }
                    }
                    catch (Exception eD) { ZLog.W("debug debt fail " + eD.Message); }
                }
                if (cmd && cmdText.StartsWith("hurt:"))
                {
                    try
                    {
                        int nHurt = 0; int.TryParse(cmdText.Substring(5), out nHurt);
                        var plHu = DebugPlayer();
                        if (plHu != null && plHu.Creature != null && nHurt > 0)
                        { plHu.Creature.LoseHpInternal(nHurt); ZLog.W("debug hurt " + nHurt); }
                    }
                    catch (Exception eHu) { ZLog.W("debug hurt fail " + eHu.Message); }
                }
                if (cmd && cmdText.StartsWith("dryrun:"))
                {
                    // 3.3.59 测试台：以 dryRun=true 调用 LoseHpInternal（v0.115 伤害预览使用的路径），
                    // 验证 LoseHpPrefix/Postfix 的 dryRun 早退——替身/闪避/血肉/搏动/饱食之胃等都不应变化。
                    try
                    {
                        int nDry = 0; int.TryParse(cmdText.Substring(7), out nDry);
                        var plDry = DebugPlayer();
                        if (plDry != null && plDry.Creature != null && nDry > 0)
                        {
                            var stDry = ZhijiStore.Of(plDry);
                            int hp0 = plDry.Creature.CurrentHp;
                            int pulse0 = stDry.Pulse, stand0 = stDry.Stand, sated0 = stDry.SatedTurn;
                            plDry.Creature.LoseHpInternal(nDry, true);
                            ZLog.W("debug dryrun " + nDry + " hp " + hp0 + "->" + plDry.Creature.CurrentHp
                                + " pulse " + pulse0 + "->" + stDry.Pulse
                                + " stand " + stand0 + "->" + stDry.Stand
                                + " satedTurn " + sated0 + "->" + stDry.SatedTurn);
                        }
                    }
                    catch (Exception eDr) { ZLog.W("debug dryrun fail " + eDr.GetBaseException().Message); }
                }
                // 临时调试：逐个试引擎的「死亡/战败」入口（定案后删掉）
                if (cmd && cmdText == "t:asstop")
                {
                    try
                    {
                        if (_autoslayer == null) { ZLog.W("t:asstop: no inst"); }
                        else
                        {
                            var mStop = _autoslayer.GetType().GetMethod("Stop", BindingFlags.Public | BindingFlags.Instance);
                            mStop?.Invoke(_autoslayer, null);
                            // 3.3.115：清除会话级 AutoSlay 标志，避免之后 guide 永久静默
                            _autoslayer = null;
                            ZLog.W("t:asstop ok cleared=True");
                        }
                    }
                    catch (Exception eSt) { ZLog.W("t:asstop fail " + eSt.GetBaseException().Message); }
                }
                if (cmd && (cmdText == "t:autoslay" || cmdText.StartsWith("t:autoslay:")))
                {
                    // 引擎自带 AutoSlayer：程序化开局并自动打牌（无需鼠标输入，适合整局自然跑团/性能测试）。
                    // 3.3.91（R39-01）：v0.115.0 的 AutoSlayer.Start 是
                    //   Start(string seed, string? mode, string? logFile, bool showPopups)
                    // 4 个参数；旧测试台按早期 2 参数签名 Invoke，实测报
                    //   "Parameter count mismatch"（r35a），整局自动跑团入口因此失效。
                    // 这里按参数名填充（seed/mode/logFile/showPopups），兼容 2/3/4 参数的历史签名。
                    // 用法：t:autoslay（默认 seed=zhiji_perf）或 t:autoslay:<seed>。
                    try
                    {
                        var asT = GameAsm() != null ? GameAsm().GetType("MegaCrit.Sts2.Core.AutoSlay.AutoSlayer", false) : null;
                        if (asT == null) { ZLog.W("t:autoslay: type not found"); }
                        else
                        {
                            var inst = Activator.CreateInstance(asT);
                            _autoslayer = inst;
                            var startM = asT.GetMethod("Start", BindingFlags.Public | BindingFlags.Instance);
                            if (startM == null) { ZLog.W("t:autoslay: Start not found"); }
                            else
                            {
                                string seedA = cmdText.StartsWith("t:autoslay:")
                                    ? cmdText.Substring("t:autoslay:".Length) : "zhiji_perf";
                                if (string.IsNullOrEmpty(seedA)) seedA = "zhiji_perf";
                                var logPath = System.IO.Path.Combine(ZLog.LogDirPublic() ?? "/tmp", "autoslay.log");
                                var ps = startM.GetParameters();
                                var argsA = new object[ps.Length];
                                for (int pi = 0; pi < ps.Length; pi++)
                                {
                                    string pn = ps[pi].Name ?? "";
                                    if (pn.IndexOf("seed", StringComparison.OrdinalIgnoreCase) >= 0) argsA[pi] = seedA;
                                    else if (pn.IndexOf("mode", StringComparison.OrdinalIgnoreCase) >= 0) argsA[pi] = null;
                                    else if (pn.IndexOf("log", StringComparison.OrdinalIgnoreCase) >= 0) argsA[pi] = logPath;
                                    else if (ps[pi].ParameterType == typeof(bool)) argsA[pi] = false;
                                    else if (ps[pi].HasDefaultValue) argsA[pi] = ps[pi].DefaultValue;
                                    else argsA[pi] = null;
                                }
                                startM.Invoke(inst, argsA);
                                ZLog.W("t:autoslay started seed=" + seedA + " params=" + ps.Length + " log=" + logPath);
                            }
                        }
                    }
                    catch (Exception eAS) { ZLog.W("t:autoslay fail " + eAS.GetBaseException().Message); }
                }
                if (cmd && cmdText == "t:preloadzhiji")
                {
                    // 3.3.91（R39-02）：v0.115 的 AutoSlayer 在开局后只等 nodeWaitTimeout=10s 就要
                    // RunState.CurrentRoom 已分配；真实流程要等 PreloadManager.LoadRunAssets("characters=ZHIJI")
                    // 的 41 个资源 + 7 个 vfx 在 llvmpipe 下加载完（r35a 实测 >10s），因此 AutoSlay
                    // 必然以 "Room type not assigned" 退出（r35a/r35b）。
                    // 在主菜单先做一次与 LoadRunAssets 相同的角色资源预载（不依赖不存在的 RunManager.NetService），
                    // 等日志出现 characters=ZHIJI Complete 后再 t:autoslay，开局时 needLoaded 为空即可在 10s 内进房。
                    try
                    {
                        var pmT = GameAsm() != null ? GameAsm().GetType("MegaCrit.Sts2.Core.Assets.PreloadManager", false) : null;
                        var asT2 = GameAsm() != null ? GameAsm().GetType("MegaCrit.Sts2.Core.Assets.AssetSets", false) : null;
                        if (pmT == null || asT2 == null) { ZLog.W("t:preloadzhiji: types not found"); }
                        else
                        {
                            var gp = pmT.GetMethod("GetRunAssetPaths", BindingFlags.NonPublic | BindingFlags.Static);
                            var las = pmT.GetMethod("LoadAssetSets", BindingFlags.NonPublic | BindingFlags.Static);
                            var runSetP = asT2.GetProperty("RunSet", BindingFlags.Public | BindingFlags.Static);
                            var commonP = asT2.GetProperty("CommonAssets", BindingFlags.Public | BindingFlags.Static);
                            if (gp == null || las == null || runSetP == null || commonP == null)
                                ZLog.W("t:preloadzhiji: members missing gp=" + (gp != null) + " las=" + (las != null)
                                    + " runSet=" + (runSetP != null) + " common=" + (commonP != null));
                            else
                            {
                                var chArr = new CharacterModel[] { ModelDb.Character<Zhiji>() };
                                var paths = gp.Invoke(null, new object[] { chArr, false }) as System.Collections.IEnumerable;
                                var hs = new HashSet<string>();
                                if (paths != null) foreach (var p in paths) { var sp = p as string; if (sp != null) hs.Add(sp); }
                                runSetP.SetValue(null, hs);
                                var common = commonP.GetValue(null) as System.Collections.Generic.IEnumerable<string>;
                                var setArr = common != null
                                    ? new System.Collections.Generic.IEnumerable<string>[] { common, hs }
                                    : new System.Collections.Generic.IEnumerable<string>[] { hs };
                                var taskObj = las.Invoke(null, new object[] { "characters=ZHIJI", setArr });
                                ZLog.W("t:preloadzhiji started paths=" + hs.Count + " task=" + (taskObj != null));
                            }
                        }
                    }
                    catch (Exception ePL) { ZLog.W("t:preloadzhiji fail " + ePL.GetBaseException().Message); }
                }
                // 3.3.94：t:motion:* / t:fx:* 由后面的专用块处理，不走通用 t: 分派（否则会多输出一条 "t: unknown motion:1"）。
                if (cmd && cmdText.StartsWith("t:") && !cmdText.StartsWith("t:motion") && !cmdText.StartsWith("t:fx") && !cmdText.StartsWith("t:contract"))
                {
                    try
                    {
                        string which = cmdText.Substring(2);
                        var plT = DebugPlayer();
                        var cmT = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                        ZLog.W("t:" + which + " start hp=" + (plT?.Creature?.CurrentHp.ToString() ?? "null")
                            + " dead=" + (plT?.Creature?.IsDead.ToString() ?? "-")
                            + " inProgress=" + (cmT?.IsInProgress.ToString() ?? "-")
                            + " aboutToLose=" + (cmT?.IsAboutToLose.ToString() ?? "-")
                            + " ending=" + (cmT?.IsEnding.ToString() ?? "-"));
                        if (plT == null) { ZLog.W("t: no player"); }
                        else if (which == "foes")
                        {
                            // 3.3.78（第 20 轮 · 多敌 V3 测试台）：逐敌输出 ID/名称/HP/格挡/流血/下个行动与预计攻击伤害。
                            // powers 只有 Power 与 HP，没有格挡/意图；多敌样本需要这些数据判断群体承伤/格挡消耗。
                            try
                            {
                                var csF = MegaCrit.Sts2.Core.Combat.CombatManager.Instance != null
                                    ? MegaCrit.Sts2.Core.Combat.CombatManager.Instance.DebugOnlyGetState() : null;
                                if (csF == null || csF.Enemies == null) ZLog.W("t:foes no combat");
                                else
                                {
                                    int nF = 0, incF = 0;
                                    var sbF = new System.Text.StringBuilder();
                                    foreach (var eF in csF.Enemies)
                                    {
                                        if (eF == null || eF.IsDead) continue;
                                        int blF = 0; try { blF = eF.GetPowerAmount<BleedPower>(); } catch { }
                                        string mvF = "-"; int dF = 0;
                                        try
                                        {
                                            var moF = eF.Monster;
                                            var nmF = moF != null ? moF.NextMove : null;
                                            if (nmF != null)
                                            {
                                                mvF = !string.IsNullOrEmpty(nmF.StateId) ? nmF.StateId : (nmF.Id ?? "?");
                                                if (nmF.Intents != null && plT.Creature != null)
                                                    foreach (var itF in nmF.Intents)
                                                        if (itF is MegaCrit.Sts2.Core.MonsterMoves.Intents.AttackIntent atF)
                                                            dF += atF.GetTotalDamage(new[] { plT.Creature }, eF);
                                            }
                                        }
                                        catch { }
                                        incF += dF;
                                        sbF.Append(nF).Append(':').Append(eF.ModelId.Entry)
                                            .Append('[').Append(eF.Name).Append("] hp=").Append(eF.CurrentHp).Append('/').Append(eF.MaxHp)
                                            .Append(" block=").Append(eF.Block).Append(" bleed=").Append(blF)
                                            .Append(" move=").Append(mvF).Append(" dmg=").Append(dF).Append(" | ");
                                        nF++;
                                    }
                                    ZLog.W("t:foes n=" + nF + " incoming=" + incF + " | " + sbF.ToString());
                                }
                            }
                            catch (Exception eFo) { ZLog.W("t:foes fail " + eFo.GetBaseException().Message); }
                        }
                        else if (which.StartsWith("seed:"))
                        {
                            // 3.3.111 A/B 评估（测试台）：固定红神抽牌 RNG 与骰点 RNG，使基线/候选样本可复现。
                            try
                            {
                                int seedS;
                                if (int.TryParse(which.Substring(5).Trim(), out seedS))
                                {
                                    _redRng = new Random(seedS);
                                    Dice.Seed(seedS);
                                    ZLog.W("t:seed red=" + seedS + " dice=" + seedS);
                                }
                                else ZLog.W("t:seed bad seed");
                            }
                            catch (Exception eS) { ZLog.W("t:seed fail " + eS.GetBaseException().Message); }
                        }
                        else if (which.StartsWith("enc:"))
                        {
                            // 3.3.78（第 20 轮 · 多敌 V3 测试台）：按遭遇 ID 进入战斗，镜像游戏控制台 fight 命令
                            // （ModelId ENCOUNTER → ModelDb.GetById<EncounterModel> → ToMutable → 固定/随机 RNG →
                            // RunManager.EnterRoomDebug(RoomType.Monster, ...)）。用法：t:enc:SLIMES_WEAK[@<seed>]。
                            try
                            {
                                string specE = which.Substring(4).Trim();
                                string nameE = specE; ulong seedE = 0; bool hasSeedE = false;
                                int atE = specE.IndexOf('@');
                                if (atE >= 0)
                                {
                                    nameE = specE.Substring(0, atE);
                                    hasSeedE = ulong.TryParse(specE.Substring(atE + 1), out seedE);
                                }
                                var rmE2 = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                                if (rmE2 == null || !rmE2.IsInProgress) ZLog.W("t:enc no run in progress");
                                else if (string.IsNullOrEmpty(nameE)) ZLog.W("t:enc missing encounter id");
                                else
                                {
                                    var idE = new MegaCrit.Sts2.Core.Models.ModelId(
                                        MegaCrit.Sts2.Core.Models.ModelId.SlugifyCategory<MegaCrit.Sts2.Core.Models.EncounterModel>(),
                                        nameE.ToUpperInvariant());
                                    var encE = MegaCrit.Sts2.Core.Models.ModelDb.GetById<MegaCrit.Sts2.Core.Models.EncounterModel>(idE).ToMutable();
                                    ulong actualE;
                                    if (hasSeedE) { encE.DebugSetRng(seedE); actualE = seedE; }
                                    else actualE = encE.DebugRandomizeRng();
                                    ZLog.W("t:enc " + idE.Entry + " id=" + encE.Id + " seed=" + actualE + " fixedSeed=" + hasSeedE);
                                    var taskE = rmE2.EnterRoomDebug(MegaCrit.Sts2.Core.Rooms.RoomType.Monster,
                                        MegaCrit.Sts2.Core.Map.MapPointType.Unassigned, encE);
                                    if (taskE != null)
                                        _ = taskE.ContinueWith(t =>
                                        {
                                            try
                                            {
                                                var csE3 = MegaCrit.Sts2.Core.Combat.CombatManager.Instance != null
                                                    ? MegaCrit.Sts2.Core.Combat.CombatManager.Instance.DebugOnlyGetState() : null;
                                                int nE3 = csE3 != null && csE3.Enemies != null
                                                    ? csE3.Enemies.Count(x => x != null && !x.IsDead) : -1;
                                                ZLog.W("t:enc done " + idE.Entry + " status=" + t.Status + " enemies=" + nE3
                                                    + " err=" + (t.Exception != null ? t.Exception.GetBaseException().Message : "-"));
                                            }
                                            catch (Exception eEc) { ZLog.W("t:enc done check fail " + eEc.Message); }
                                        });
                                }
                            }
                            catch (Exception eEnc) { ZLog.W("t:enc fail " + eEnc.GetBaseException().Message); }
                        }
                        else if (which == "kill")
                        {
                            _ = MegaCrit.Sts2.Core.Commands.CreatureCmd.Kill(plT.Creature, true)
                                .ContinueWith(t => ZLog.W("t:kill done=" + t.IsCompleted + " err=" + (t.Exception?.GetBaseException().Message ?? "-")));
                            ZLog.W("t:kill fired");
                        }
                        else if (which == "invoke")
                        {
                            plT.Creature.InvokeDiedEvent();
                            ZLog.W("t:invoke done");
                        }
                        else if (which == "endrun")
                        {
                            var rmT = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                            var rT = rmT.OnEnded(false);
                            ZLog.W("t:endrun returned " + rT.GetType().Name + " success=" + rT.success);
                        }
                        else if (which == "pending" && cmT != null)
                        {
                            var tsT0 = LiveTurnState(cmT);
                            bool okT = MarkPendingLoss(cmT, tsT0);
                            ZLog.W("t:pending ok=" + okT + " ts=" + (tsT0 == null ? "null" : "ok") + " aboutToLose=" + (cmT.IsAboutToLose.ToString()));
                        }
                        else if (which == "process" && cmT != null)
                        {
                            var tsT = LiveTurnState(cmT);
                            bool okT = ProcessPendingLoss(cmT, tsT);
                            ZLog.W("t:process ok=" + okT + " aboutToLose=" + cmT.IsAboutToLose + " ending=" + cmT.IsEnding);
                        }
                        else if (which == "over")
                        {
                            bool okT = ShowDefeatScreen();
                            ZLog.W("t:over ok=" + okT);
                        }
                        else if (which == "heal")
                        {
                            var csH = cmT != null ? cmT.DebugOnlyGetState() : null;
                            int nH = 0;
                            if (csH != null && csH.Enemies != null)
                                foreach (var eH in csH.Enemies)
                                {
                                    if (eH == null || eH.IsDead) continue;
                                    int before = eH.CurrentHp;
                                    // 先扣 10 再回 10：能直观看出治疗是否被拦截
                                    eH.LoseHpInternal(10);
                                    int mid = eH.CurrentHp;
                                    eH.HealInternal(10);
                                    ZLog.W("t:heal enemy hp " + before + " -10 -> " + mid + " +10 -> " + eH.CurrentHp
                                        + " max=" + eH.MaxHp + " bleed=" + eH.GetPowerAmount<BleedPower>());
                                    nH++;
                                    if (nH >= 1) break;
                                }
                            ZLog.W("t:heal done n=" + nH);
                        }
                        else if (which == "anim" || which == "animsync" || which == "animback")
                        {
                            try
                            {
                                Visuals.NoPrefetch = (which == "animsync");
                                Visuals.TransformPlayed = 0;      // 允许重复播放全屏演出
                                Visuals.TransformBackPlayed = 0;  // 3.3.93：回落演出同样重置
                                Visuals.PlayTransform(which == "animback" ? "transform_back" : "transform");
                                ZLog.W("t:" + which + " started noPrefetch=" + Visuals.NoPrefetch + " " + ZhijiSettingsBridge.ModeStateLine());
                            }
                            catch (Exception eA2) { ZLog.W("t:anim fail " + eA2.GetBaseException().Message); }
                        }
                        else if (which == "upaudit")
                        {
                            // 逐张升级所有吱咿卡，找出「升级后数值/费用都没变」的静默无效升级
                            try
                            {
                                var rmU = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                                var rsU = rmU != null ? rmU.DebugOnlyGetState() : null;
                                var plU = rsU != null && rsU.Players != null && rsU.Players.Count > 0 ? rsU.Players[0] : null;
                                if (plU == null) { ZLog.W("t:upaudit no player"); }
                                else
                                {
                                    int total = 0, noop = 0, failed = 0;
                                    var noopNames = new System.Text.StringBuilder();
                                    foreach (var canon in MegaCrit.Sts2.Core.Models.ModelDb.AllCards)
                                    {
                                        if (!(canon is ZhijiCard)) continue;
                                        if (canon.MaxUpgradeLevel <= 0) continue;
                                        total++;
                                        try
                                        {
                                            var inst = rsU.CreateCard(canon, plU);
                                            if (inst == null) { failed++; continue; }
                                            string sig0 = CardSig(inst);
                                            MegaCrit.Sts2.Core.Commands.CardCmd.Upgrade(inst, MegaCrit.Sts2.Core.Nodes.CommonUi.CardPreviewStyle.None);
                                            string sig1 = CardSig(inst);
                                            if (sig0 == sig1) { noop++; noopNames.Append(canon.Id.Entry + " "); }
                                        }
                                        catch (Exception eUA) { failed++; if (failed <= 3) ZLog.W("upaudit fail " + canon.Id.Entry + " " + eUA.GetBaseException().Message); }
                                    }
                                    ZLog.W("t:upaudit total=" + total + " noop=" + noop + " failed=" + failed + " noopCards=[" + noopNames.ToString().Trim() + "]");
                                }
                            }
                            catch (Exception eU2) { ZLog.W("t:upaudit fail " + eU2.GetBaseException().Message); }
                        }
                        else if (which == "mem")
                        {
                            try
                            {
                                double fps = Godot.Engine.GetFramesPerSecond();
                                double memStatic = Godot.Performance.GetMonitor(Godot.Performance.Monitor.MemoryStatic);
                                double objs = Godot.Performance.GetMonitor(Godot.Performance.Monitor.ObjectCount);
                                double nodes = Godot.Performance.GetMonitor(Godot.Performance.Monitor.ObjectNodeCount);
                                double orphans = Godot.Performance.GetMonitor(Godot.Performance.Monitor.ObjectOrphanNodeCount);
                                double res = Godot.Performance.GetMonitor(Godot.Performance.Monitor.ObjectResourceCount);
                                double draws = Godot.Performance.GetMonitor(Godot.Performance.Monitor.RenderTotalDrawCallsInFrame);
                                long managed = System.GC.GetTotalMemory(false);
                                ZLog.W("t:mem fps=" + fps.ToString("0.0")
                                    + " memStaticMB=" + ((long)memStatic / 1048576)
                                    + " objs=" + (long)objs + " nodes=" + (long)nodes + " orphans=" + (long)orphans
                                    + " res=" + (long)res + " draws=" + (long)draws
                                    + " managedMB=" + (managed / 1048576)
                                    + " enemyHpCache=" + EnemyBaseHpCount()
                                    + " logLines=" + ZLog.LinesWritten + " logFlushes=" + ZLog.FlushCount
                                    + PerfMemSuffix());
                            }
                            catch (Exception eM2) { ZLog.W("t:mem fail " + eM2.GetBaseException().Message); }
                        }
                        else if (which == "hudtext")
                        {
                            // 3.3.70（W4）：输出 HUD 形态提示的唯一计算结果（HUD 与回归共用 Visuals.StatFormHint）
                            try
                            {
                                var plHt = DebugPlayer();
                                if (plHt == null) ZLog.W("t:hudtext no player");
                                else
                                {
                                    var zHt = ZhijiStore.Of(plHt);
                                    ZLog.W("t:hudtext form=" + zHt.Form + " rform=" + zHt.RForm
                                        + " atk=" + zHt.AtkCount + " def=" + zHt.DefCount
                                        + " debt=" + zHt.Debt + " stand=" + zHt.Stand
                                        + " standHint=[" + Visuals.StatStandHint(zHt.Stand) + "]"
                                        + " hint=[" + Visuals.StatFormHint(zHt) + "]"
                                        + " contract=" + ZhijiContract.LevelOf(plHt) + " contractHint=[" + Visuals.StatContractHint(ZhijiContract.LevelOf(plHt)) + "]");
                                }
                            }
                            catch (Exception eHt) { ZLog.W("t:hudtext fail " + eHt.GetBaseException().Message); }
                        }
                        else if (which == "standhud")
                        {
                            // 3.3.83（W4）：替身 HUD 提示纯函数回归（0 隐藏 / 常规 / 上限 / 超限按上限显示 / 负数隐藏）
                            try
                            {
                                ZLog.W("t:standhud zero=[" + Visuals.StatStandHint(0) + "] neg=[" + Visuals.StatStandHint(-3)
                                    + "] one=[" + Visuals.StatStandHint(1) + "] nine=[" + Visuals.StatStandHint(9)
                                    + "] full=[" + Visuals.StatStandHint(ZhijiState.StandCap) + "] over=[" + Visuals.StatStandHint(25) + "]");
                            }
                            catch (Exception eSh) { ZLog.W("t:standhud fail " + eSh.GetBaseException().Message); }
                        }
                        else if (which == "foretell")
                        {
                            // 3.3.84（第 27 轮）：闪避流新牌「预判」——卡牌/能力 Loc、原型可解析、入卡池、基础层数
                            try
                            {
                                int nFt = 0; string titleFt = "?";
                                foreach (var kFt in new[] { "foretell.title", "foretell.description" })
                                    if (Loc.TryGet("cards", kFt, out string vFt)) { nFt++; if (kFt == "foretell.title") titleFt = vFt; }
                                bool pTFt = false, pDFt = false;
                                try { pTFt = Loc.TryGet("powers", "foretell_power.title", out _); } catch { }
                                try { pDFt = Loc.TryGet("powers", "foretell_power.description", out _); } catch { }
                                bool cardFt = false; int amtFt = -1;
                                try
                                {
                                    var protoFt = MegaCrit.Sts2.Core.Models.ModelDb.Card<Foretell>();
                                    cardFt = protoFt != null;
                                    if (protoFt != null) amtFt = (int)protoFt.DynamicVars["Amt"].BaseValue;
                                }
                                catch { }
                                bool poolFt = false;
                                try
                                {
                                    var poolFt2 = MegaCrit.Sts2.Core.Models.ModelDb.CardPool<ZhijiCardPool>();
                                    if (poolFt2 != null && poolFt2.AllCards != null)
                                        foreach (var cFt in poolFt2.AllCards) if (cFt is Foretell) { poolFt = true; break; }
                                }
                                catch { }
                                ZLog.W("t:foretell title=" + titleFt + " keys=" + (nFt + (pTFt ? 1 : 0) + (pDFt ? 1 : 0)) + "/4"
                                    + " card=" + cardFt + " inPool=" + poolFt + " amt=" + amtFt);
                            }
                            catch (Exception eFt2) { ZLog.W("t:foretell fail " + eFt2.GetBaseException().Message); }
                        }
                        else if (which == "omen")
                        {
                            // 3.3.85（第 28 轮）：闪避流「预兆」——卡牌 Loc、原型可解析、入卡池、基础伤害
                            try
                            {
                                int nOm = 0; string titleOm = "?";
                                foreach (var kOm in new[] { "omen.title", "omen.description" })
                                    if (Loc.TryGet("cards", kOm, out string vOm)) { nOm++; if (kOm == "omen.title") titleOm = vOm; }
                                bool cardOm = false; int dmgOm = -1;
                                try
                                {
                                    var protoOm = MegaCrit.Sts2.Core.Models.ModelDb.Card<Omen>();
                                    cardOm = protoOm != null;
                                    if (protoOm != null) dmgOm = (int)protoOm.DynamicVars["Damage"].BaseValue;
                                }
                                catch { }
                                bool poolOm = false;
                                try
                                {
                                    var poolOm2 = MegaCrit.Sts2.Core.Models.ModelDb.CardPool<ZhijiCardPool>();
                                    if (poolOm2 != null && poolOm2.AllCards != null)
                                        foreach (var cOm in poolOm2.AllCards) if (cOm is Omen) { poolOm = true; break; }
                                }
                                catch { }
                                ZLog.W("t:omen title=" + titleOm + " keys=" + nOm + "/2 card=" + cardOm + " inPool=" + poolOm + " dmg=" + dmgOm);
                            }
                            catch (Exception eOm2) { ZLog.W("t:omen fail " + eOm2.GetBaseException().Message); }
                        }
                        else if (which == "seep")
                        {
                            // 3.3.88（第 31 轮，O-69）：DOT Common Power「渗血」——卡牌/能力 Loc、原型/入池、升级变量
                            try
                            {
                                int nSp = 0; string titleSp = "?";
                                foreach (var kSp in new[] { "bleed_seep.title", "bleed_seep.description" })
                                    if (Loc.TryGet("cards", kSp, out string vSp)) { nSp++; if (kSp == "bleed_seep.title") titleSp = vSp; }
                                bool pTSp = false, pDSp = false;
                                try { pTSp = Loc.TryGet("powers", "bleed_seep_power.title", out _); } catch { }
                                try { pDSp = Loc.TryGet("powers", "bleed_seep_power.description", out _); } catch { }
                                bool cardSp = false; int bleedSp = -1; bool dotSp = false;
                                try
                                {
                                    var protoSp = MegaCrit.Sts2.Core.Models.ModelDb.Card<BleedSeep>();
                                    cardSp = protoSp != null;
                                    if (protoSp != null)
                                    {
                                        bleedSp = (int)protoSp.DynamicVars["Bleed"].BaseValue;
                                        dotSp = protoSp.DotStyle;
                                    }
                                }
                                catch { }
                                bool poolSp = false;
                                try
                                {
                                    var poolSp2 = MegaCrit.Sts2.Core.Models.ModelDb.CardPool<ZhijiCardPool>();
                                    if (poolSp2 != null && poolSp2.AllCards != null)
                                        foreach (var cSp in poolSp2.AllCards) if (cSp is BleedSeep) { poolSp = true; break; }
                                }
                                catch { }
                                ZLog.W("t:seep title=" + titleSp + " keys=" + (nSp + (pTSp ? 1 : 0) + (pDSp ? 1 : 0)) + "/4"
                                    + " card=" + cardSp + " inPool=" + poolSp + " bleed=" + bleedSp + " dot=" + dotSp + " power=" + (pTSp && pDSp));
                            }
                            catch (Exception eSp2) { ZLog.W("t:seep fail " + eSp2.GetBaseException().Message); }
                        }
                        else if (which == "potion")
                        {
                            // 3.3.90（第 33 轮）：自有药水池（4 瓶）——Loc/图标/池成员/选项/随机生成/游戏内标题全覆盖
                            try
                            {
                                int nPo = 0, locPo = 0, iconPo = 0, outlinePo = 0, poolPo = 0, optPo = 0, gtPo = 0;
                                var rarPo = new SortedDictionary<string, int>();
                                var idsPo = new List<string>();
                                var listPo = new List<MegaCrit.Sts2.Core.Models.PotionModel>();
                                var zpool = MegaCrit.Sts2.Core.Models.ModelDb.PotionPool<ZhijiPotionPool>();
                                var optsPo = new List<MegaCrit.Sts2.Core.Models.PotionModel>();
                                if (plT != null)
                                {
                                    try { optsPo.AddRange(MegaCrit.Sts2.Core.Factories.PotionFactory.GetPotionOptions(plT)); }
                                    catch (Exception eO) { ZLog.W("t:potion options fail " + eO.GetBaseException().Message); }
                                }
                                foreach (var pPo in MegaCrit.Sts2.Core.Models.ModelDb.AllPotions)
                                {
                                    if (pPo == null || !(pPo is ZhijiPotion)) continue;
                                    listPo.Add(pPo);
                                    nPo++;
                                    string idPo = pPo.Id.Entry;
                                    idsPo.Add(idPo);
                                    string tiPo = null, dePo = null;
                                    bool okT = Loc.TryGet("potions", idPo + ".title", out tiPo);
                                    bool okD = Loc.TryGet("potions", idPo + ".description", out dePo);
                                    if (okT && okD && !string.IsNullOrEmpty(tiPo) && !string.IsNullOrEmpty(dePo)) locPo += 2;
                                    bool iconOk = false;
                                    try { iconOk = pPo.Image != null; } catch { }
                                    if (iconOk) iconPo++;
                                    // 3.3.100：药水池描边（PotionOutlinePrefix → art/potion_<id>_outline.png）
                                    bool outlineOk = false;
                                    try { outlineOk = pPo.Outline != null; } catch { }
                                    if (outlineOk) outlinePo++;
                                    bool inPool = false;
                                    try
                                    {
                                        if (zpool != null && zpool.AllPotionIds != null)
                                            foreach (var pid in zpool.AllPotionIds) if (pid == pPo.Id) { inPool = true; break; }
                                    }
                                    catch { }
                                    if (inPool) poolPo++;
                                    bool inOpt = false;
                                    foreach (var oPo in optsPo) if (oPo != null && oPo.Id == pPo.Id) { inOpt = true; break; }
                                    if (inOpt) optPo++;
                                    try
                                    {
                                        var gt = pPo.Title.GetFormattedText();
                                        if (!string.IsNullOrEmpty(gt) && gt == tiPo) gtPo++;
                                    }
                                    catch { }
                                    // 3.3.90 回归护栏：验证 DynamicVars 被 PotionModel 的 DynamicDescription 正确代入
                                    // （r34b 曾显示字面量 {Pulse}；r34c/r34d 定位为 LocTextPrefix 绕过 SmartFormat +
                                    //  Loc.Ensure 缺混合大小写键，已修；本行防止占位符再次裸露）
                                    try
                                    {
                                        string keysD = string.Join(",", pPo.DynamicVars.Keys);
                                        string fmtD = pPo.DynamicVars.Count > 0 ? pPo.DynamicDescription.GetFormattedText() : "";
                                        ZLog.W("t:potion detail " + idPo + " vars=[" + keysD + "] text=[" + fmtD + "]");
                                    }
                                    catch (Exception eD) { ZLog.W("t:potion detail " + idPo + " fail " + eD.GetBaseException().Message); }
                                    string rn = pPo.Rarity.ToString();
                                    int rc; rarPo.TryGetValue(rn, out rc); rarPo[rn] = rc + 1;
                                }
                                int rollOk = 0, rollSeen = 0, rollErr = 0;
                                var seenPo = new bool[listPo.Count];
                                if (plT != null)
                                {
                                    try
                                    {
                                        var rngPo = new MegaCrit.Sts2.Core.Random.Rng(20261226UL);
                                        for (int iPo = 0; iPo < 300; iPo++)
                                        {
                                            try
                                            {
                                                var rpPo = MegaCrit.Sts2.Core.Factories.PotionFactory.CreateRandomPotionOutOfCombat(plT, rngPo);
                                                if (rpPo != null)
                                                {
                                                    rollOk++;
                                                    for (int jPo = 0; jPo < listPo.Count; jPo++) if (listPo[jPo].Id == rpPo.Id) seenPo[jPo] = true;
                                                }
                                            }
                                            catch { rollErr++; }
                                        }
                                        foreach (var sPo in seenPo) if (sPo) rollSeen++;
                                    }
                                    catch (Exception eR) { ZLog.W("t:potion roll fail " + eR.GetBaseException().Message); }
                                }
                                string rarStr = "";
                                foreach (var kv in rarPo) rarStr += (rarStr.Length > 0 ? "," : "") + kv.Key + ":" + kv.Value;
                                bool poolIsZhiji = false;
                                try { poolIsZhiji = plT != null && plT.Character != null && plT.Character.PotionPool is ZhijiPotionPool; } catch { }
                                ZLog.W("t:potion count=" + nPo + " pool=" + poolPo + "/" + nPo + " loc=" + locPo + "/" + (nPo * 2)
                                    + " icons=" + iconPo + "/" + nPo + " outlines=" + outlinePo + "/" + nPo + " options=" + optPo + "/" + nPo + " gameTitle=" + gtPo + "/" + nPo
                                    + " poolIsZhiji=" + poolIsZhiji + " roll=" + rollOk + "/300 seen=" + rollSeen + "/" + nPo + " err=" + rollErr
                                    + " rarities=" + rarStr + " ids=" + string.Join(",", idsPo));
                            }
                            catch (Exception ePo2) { ZLog.W("t:potion fail " + ePo2.GetBaseException().Message); }
                        }
                        else if (which.StartsWith("potiongive:"))
                        {
                            // 3.3.90：发放一瓶自带药水到药水栏（V2 测试/截图用）
                            try
                            {
                                string entryPo = which.Substring("potiongive:".Length).Trim().ToUpperInvariant();
                                var plPo = plT;
                                MegaCrit.Sts2.Core.Models.PotionModel protoPo = null;
                                foreach (var pPo in MegaCrit.Sts2.Core.Models.ModelDb.AllPotions)
                                    if (pPo != null && pPo.Id.Entry == entryPo) { protoPo = pPo; break; }
                                if (plPo == null || protoPo == null) ZLog.W("t:potiongive missing " + entryPo + " player=" + (plPo != null));
                                else
                                {
                                    var mutPo = protoPo.ToMutable();
                                    // silent=false：必须发出 PotionProcured 事件，让 NPotionContainer 建药水栏节点；
                                    // 否则随后 UsePotionAction 的 RemoveBeforeUse 会因 UI 里找不到该药水而抛异常（r34a 实测）。
                                    var resPo = plPo.AddPotionInternal(mutPo, -1, false);
                                    int slotPo = -1;
                                    try
                                    {
                                        for (int iPo = 0; iPo < plPo.PotionSlots.Count; iPo++)
                                            if (plPo.PotionSlots[iPo] != null && plPo.PotionSlots[iPo].Id.Entry == entryPo) slotPo = iPo;
                                    }
                                    catch { }
                                    ZLog.W("t:potiongive " + entryPo + " ok=" + (resPo != null && resPo.success) + " slot=" + slotPo);
                                }
                            }
                            catch (Exception ePg) { ZLog.W("t:potiongive fail " + ePg.GetBaseException().Message); }
                        }
                        else if (which.StartsWith("potionuse:"))
                        {
                            // 3.3.90：走真实 UsePotionAction 路径喝下药水（EnqueueManualUse，与 UI 一致）
                            try
                            {
                                string entryPu = which.Substring("potionuse:".Length).Trim().ToUpperInvariant();
                                var plPu = plT;
                                MegaCrit.Sts2.Core.Models.PotionModel potPu = null;
                                if (plPu != null)
                                {
                                    try
                                    {
                                        for (int iPu = 0; iPu < plPu.PotionSlots.Count; iPu++)
                                            if (plPu.PotionSlots[iPu] != null && plPu.PotionSlots[iPu].Id.Entry == entryPu) { potPu = plPu.PotionSlots[iPu]; break; }
                                    }
                                    catch { }
                                }
                                if (potPu == null) ZLog.W("t:potionuse missing " + entryPu);
                                else
                                {
                                    MegaCrit.Sts2.Core.Entities.Creatures.Creature tgtPu = null;
                                    try
                                    {
                                        if (potPu.TargetType == MegaCrit.Sts2.Core.Entities.Cards.TargetType.AnyEnemy)
                                        {
                                            var cmPu = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                                            var csPu = cmPu != null ? cmPu.DebugOnlyGetState() : null;
                                            if (csPu != null && csPu.Enemies != null)
                                                foreach (var ePu in csPu.Enemies) if (ePu != null && !ePu.IsDead) { tgtPu = ePu; break; }
                                        }
                                        else tgtPu = plPu.Creature;
                                    }
                                    catch { }
                                    potPu.EnqueueManualUse(tgtPu);
                                    ZLog.W("t:potionuse " + entryPu + " queued=True target=" + (tgtPu != null ? tgtPu.Name : "none"));
                                }
                            }
                            catch (Exception ePu2) { ZLog.W("t:potionuse fail " + ePu2.GetBaseException().Message); }
                        }
                        else if (which == "foresee")
                        {
                            // 3.3.85（第 28 轮）：闪避流遗物「先见之匣」——文案/原型/入遗物池
                            try
                            {
                                int nFc = 0; string titleFc = "?";
                                foreach (var kFc in new[] { "foresee_charm.title", "foresee_charm.description", "foresee_charm.flavor" })
                                    if (Loc.TryGet("relics", kFc, out string vFc)) { nFc++; if (kFc == "foresee_charm.title") titleFc = vFc; }
                                bool relicFc = false;
                                try { relicFc = MegaCrit.Sts2.Core.Models.ModelDb.Relic<ForeseeCharm>() != null; } catch { }
                                bool poolFc = false;
                                try
                                {
                                    var poolFc2 = MegaCrit.Sts2.Core.Models.ModelDb.RelicPool<ZhijiRelicPool>();
                                    if (poolFc2 != null && poolFc2.AllRelics != null)
                                        foreach (var rFc in poolFc2.AllRelics) if (rFc is ForeseeCharm) { poolFc = true; break; }
                                }
                                catch { }
                                ZLog.W("t:foresee title=" + titleFc + " keys=" + nFc + "/3 relic=" + relicFc + " inPool=" + poolFc);
                            }
                            catch (Exception eFc2) { ZLog.W("t:foresee fail " + eFc2.GetBaseException().Message); }
                        }
                        else if (which == "uistate")
                        {
                            // 3.3.83（W4 诊断）：地图/HUD 层/遮挡全屏界面/心声标签可见性
                            try { ZLog.W("t:uistate " + Visuals.DebugUiState()); }
                            catch (Exception eUs) { ZLog.W("t:uistate fail " + eUs.GetBaseException().Message); }
                        }
                        else if (which == "hudtest")
                        {
                            // 3.3.70（W4）：不依赖当前对局状态的 StatFormHint 纯函数回归（V2 固定样本，四种形态提示+寿衣+红神计数）
                            try
                            {
                                var sW = new ZhijiState { AtkCount = 3, DefCount = 0, Hunger = 100 };
                                var sG = new ZhijiState { AtkCount = 0, DefCount = 3, Hunger = 99 };
                                var sB = new ZhijiState { AtkCount = 1, DefCount = 1, Hunger = 0 };
                                var sS = new ZhijiState { AtkCount = 3, DefCount = 0, Hunger = 100, GoldShroud = true };
                                var sR = new ZhijiState { AtkCount = 3, DefCount = 1, Form = ZhijiForm.RedGod, RForm = RedForm.War };
                                ZLog.W("t:hudtest war=[" + Visuals.StatFormHint(sW) + "] guard=[" + Visuals.StatFormHint(sG)
                                    + "] balance=[" + Visuals.StatFormHint(sB) + "] shroud=[" + Visuals.StatFormHint(sS)
                                    + "] red=[" + Visuals.StatFormHint(sR) + "]"
                                    + " contract0=[" + Visuals.StatContractHint(0) + "] contract1=[" + Visuals.StatContractHint(1) + "]"
                                    + " contract3=[" + Visuals.StatContractHint(3) + "] contract5=[" + Visuals.StatContractHint(5) + "]"
                                    + " contract9=[" + Visuals.StatContractHint(9) + "]");
                            }
                            catch (Exception eHt2) { ZLog.W("t:hudtest fail " + eHt2.GetBaseException().Message); }
                        }
                        else if (which == "viletoast")
                        {
                            // 3.3.75（W4）：卑贱额外回合触发提示——纯函数文本回归 + 实机弹出一次供截图/日志核对
                            try
                            {
                                ZLog.W("t:viletoast one=[" + Visuals.VileExtraTurnToast(1, 2) + "] two=[" + Visuals.VileExtraTurnToast(2, 2)
                                    + "] zero=[" + Visuals.VileExtraTurnToast(0, 2) + "] bad=[" + Visuals.VileExtraTurnToast(3, 2) + "]");
                                Visuals.ShowVileExtraTurn(1, 2);
                            }
                            catch (Exception eVt) { ZLog.W("t:viletoast fail " + eVt.GetBaseException().Message); }
                        }
                        else if (which == "vilehud")
                        {
                            // 3.3.73（W4）：卑贱流 HUD 提示纯函数回归（层数/额外回合已用/上限/触发预告）
                            try
                            {
                                ZLog.W("t:vilehud zero=[" + Visuals.StatVileHint(0, 0) + "] low=[" + Visuals.StatVileHint(4, 0)
                                    + "] ready=[" + Visuals.StatVileHint(12, 1) + "] capped=[" + Visuals.StatVileHint(15, 2)
                                    + "] used0=[" + Visuals.StatVileHint(0, 1) + "]");
                            }
                            catch (Exception eVh) { ZLog.W("t:vilehud fail " + eVh.GetBaseException().Message); }
                        }
                        else if (which == "dodgeinfo")
                        {
                            // 3.3.71：输出统一闪避概率入口的结果（V2 验证 基础/遗物/能力层数与上限）
                            try
                            {
                                var plDi = DebugPlayer();
                                if (plDi == null) ZLog.W("t:dodgeinfo no player");
                                else ZLog.W("t:dodgeinfo chance=" + ZhijiStore.DodgeChance(plDi)
                                    + " base=10 relic=" + ((plDi.Relics != null && plDi.Relics.Any(r => r is ShadowCloak)) ? 5 : 0)
                                    + " power=" + (plDi.Creature != null ? plDi.Creature.GetPowerAmount<DodgeChancePower>() : -1));
                            }
                            catch (Exception eDi) { ZLog.W("t:dodgeinfo fail " + eDi.GetBaseException().Message); }
                        }
                        else if (which == "forktest")
                        {
                            // 3.3.76：残影岔路（闪避事件）纯函数/文案回归——13 个 Loc 键、3 个选项、
                            // 5 张闪避牌池与价格/最大生命代价常量，避免后续改卡名/Loc 键导致事件缺文。
                            try
                            {
                                string[] keysFk = {
                                    "AFTERIMAGE_FORK.title", "AFTERIMAGE_FORK.pages.INITIAL.description",
                                    "AFTERIMAGE_FORK.options.CHASE.title", "AFTERIMAGE_FORK.options.CHASE.description",
                                    "AFTERIMAGE_FORK.options.BUY.title", "AFTERIMAGE_FORK.options.BUY.description",
                                    "AFTERIMAGE_FORK.options.LEAVE.title", "AFTERIMAGE_FORK.options.LEAVE.description",
                                    "AFTERIMAGE_FORK.pages.CHASE.description", "AFTERIMAGE_FORK.pages.BUY.description",
                                    "AFTERIMAGE_FORK.pages.OWNED.description", "AFTERIMAGE_FORK.pages.POOR.description",
                                    "AFTERIMAGE_FORK.pages.LEAVE.description"
                                };
                                int nFk = 0; string titleFk = "?";
                                foreach (var kFk in keysFk)
                                {
                                    if (Loc.TryGet("events", kFk, out string vFk)) { nFk++; if (kFk == "AFTERIMAGE_FORK.title") titleFk = vFk; }
                                }
                                var evFk = MegaCrit.Sts2.Core.Models.ModelDb.Event<MegaCrit.Sts2.Core.Models.Events.ThisOrThat>();
                                var opsFk = AfterimageForkEvent.BuildOptions(evFk);
                                int poolFk = 0;
                                foreach (var cFk in MegaCrit.Sts2.Core.Models.ModelDb.AllCards) if (AfterimageForkEvent.IsDodgeCard(cFk)) poolFk++;
                                ZLog.W("t:forktest title=" + titleFk + " options=" + opsFk.Count + " keys=" + nFk + "/" + keysFk.Length
                                    + " pool=" + poolFk + " price=" + AfterimageForkEvent.ChimePrice + " loss=" + AfterimageForkEvent.MaxHpLossPercent);
                            }
                            catch (Exception eFk) { ZLog.W("t:forktest fail " + eFk.GetBaseException().Message); }
                        }
                        else if (which == "counciltest")
                        {
                            // 3.3.79（第 21 轮）：战备会议（三纹章）纯函数/文案回归——14 个 Loc 键、4 个选项、
                            // 均衡纹章可解析；防止后续改 Loc 键/删选项导致事件缺文或均形态没有确定性纹章来源。
                            try
                            {
                                string[] keysCt = {
                                    "WAR_COUNCIL.title", "WAR_COUNCIL.pages.INITIAL.description",
                                    "WAR_COUNCIL.options.WAR.title", "WAR_COUNCIL.options.WAR.description",
                                    "WAR_COUNCIL.options.GUARD.title", "WAR_COUNCIL.options.GUARD.description",
                                    "WAR_COUNCIL.options.BALANCE.title", "WAR_COUNCIL.options.BALANCE.description",
                                    "WAR_COUNCIL.options.LEAVE.title", "WAR_COUNCIL.options.LEAVE.description",
                                    "WAR_COUNCIL.pages.WAR.description", "WAR_COUNCIL.pages.GUARD.description",
                                    "WAR_COUNCIL.pages.BALANCE.description", "WAR_COUNCIL.pages.LEAVE.description"
                                };
                                int nCt = 0; string titleCt = "?";
                                foreach (var kCt in keysCt)
                                {
                                    if (Loc.TryGet("events", kCt, out string vCt)) { nCt++; if (kCt == "WAR_COUNCIL.title") titleCt = vCt; }
                                }
                                var evCt = MegaCrit.Sts2.Core.Models.ModelDb.Event<MegaCrit.Sts2.Core.Models.Events.RanwidTheElder>();
                                var opsCt = WarCouncilEvent.BuildOptions(evCt);
                                bool sigilCt = false;
                                try { sigilCt = MegaCrit.Sts2.Core.Models.ModelDb.Relic<BalanceSigil>() != null; } catch { }
                                ZLog.W("t:counciltest title=" + titleCt + " options=" + opsCt.Count + " keys=" + nCt + "/" + keysCt.Length
                                    + " balanceSigil=" + sigilCt);
                            }
                            catch (Exception eCt) { ZLog.W("t:counciltest fail " + eCt.GetBaseException().Message); }
                        }
                        else if (which == "redfeast")
                        {
                            // 3.3.80（第 22 轮）：第三层「红神余宴」纯函数/文案回归——11 个 Loc 键、3 个选项、
                            // 常量与纯函数门槛（第三层+红神之心+未完成）；防止后续改 Loc/常量或破坏门槛。
                            try
                            {
                                string[] keysRf = {
                                    "RED_AFTERFEAST.title", "RED_AFTERFEAST.pages.INITIAL.description",
                                    "RED_AFTERFEAST.options.LUGGAGE.title", "RED_AFTERFEAST.options.LUGGAGE.description",
                                    "RED_AFTERFEAST.options.FLESH.title", "RED_AFTERFEAST.options.FLESH.description",
                                    "RED_AFTERFEAST.options.LEAVE.title", "RED_AFTERFEAST.options.LEAVE.description",
                                    "RED_AFTERFEAST.pages.LUGGAGE.description", "RED_AFTERFEAST.pages.FLESH.description",
                                    "RED_AFTERFEAST.pages.LEAVE.description"
                                };
                                int nRf = 0; string titleRf = "?";
                                foreach (var kRf in keysRf)
                                {
                                    if (Loc.TryGet("events", kRf, out string vRf)) { nRf++; if (kRf == "RED_AFTERFEAST.title") titleRf = vRf; }
                                }
                                var evRf = MegaCrit.Sts2.Core.Models.ModelDb.Event<MegaCrit.Sts2.Core.Models.Events.RoundTeaParty>();
                                var opsRf = RedAfterFeastEvent.BuildOptions(evRf);
                                bool gate = RedAfterFeastEvent.Eligible(2, true, false)
                                    && !RedAfterFeastEvent.Eligible(2, true, true)
                                    && !RedAfterFeastEvent.Eligible(2, false, false)
                                    && !RedAfterFeastEvent.Eligible(1, true, false)
                                    && !RedAfterFeastEvent.Eligible(0, true, false);
                                ZLog.W("t:redfeast title=" + titleRf + " options=" + opsRf.Count + " keys=" + nRf + "/" + keysRf.Length
                                    + " gold=" + RedAfterFeastEvent.Gold + " loss=" + RedAfterFeastEvent.MaxHpLossPercent
                                    + " upgrade=" + RedAfterFeastEvent.Upgrades + " heal=" + RedAfterFeastEvent.HealPercent
                                    + " leaveGold=" + RedAfterFeastEvent.LeaveGold + " gate=" + gate);
                            }
                            catch (Exception eRf) { ZLog.W("t:redfeast fail " + eRf.GetBaseException().Message); }
                        }
                        else if (which == "hatchlate" || which == "hatchlate:refuse" || which == "hatchlate:reset")
                        {
                            // 3.3.97（并行内容提案 P0）：「孵化·余温」——Loc 8 键/2 选项/门槛纯函数/当前局 flags/force。
                            // :refuse 模拟「推开合同」之后（HatchSeen+HatchRefused、清 HatchLateDone）；
                            // :reset 清 HatchRefused+HatchLateDone，模拟没有拒绝位的旧档。
                            try
                            {
                                var plHl = DebugPlayer();
                                if (plHl == null) ZLog.W("t:" + which + " no player");
                                else if (which == "hatchlate:refuse")
                                {
                                    ZhijiRun.Set(plHl, ZhijiRun.HatchSeen);
                                    ZhijiRun.Set(plHl, ZhijiRun.HatchRefused);
                                    ZhijiRun.Clear(plHl, ZhijiRun.HatchLateDone);
                                    // 3.3.106（第六波 P2 #6）：清 Done 时必须同时清 Signed，否则留下
                                    // Signed=1+Done=1+无心，下次读档会被迁移误判为“新位损坏档”而重开晚签。
                                    ZhijiRun.Clear(plHl, ZhijiRun.HatchLateSigned);
                                    ZLog.W("t:hatchlate refuse seen=" + ZhijiRun.Has(plHl, ZhijiRun.HatchSeen)
                                        + " refused=" + ZhijiRun.Has(plHl, ZhijiRun.HatchRefused)
                                        + " late=" + ZhijiRun.Has(plHl, ZhijiRun.HatchLateDone)
                                        + " signed=" + ZhijiRun.Has(plHl, ZhijiRun.HatchLateSigned));
                                }
                                else if (which == "hatchlate:reset")
                                {
                                    ZhijiRun.Clear(plHl, ZhijiRun.HatchRefused);
                                    ZhijiRun.Clear(plHl, ZhijiRun.HatchLateDone);
                                    ZhijiRun.Clear(plHl, ZhijiRun.HatchLateSigned);
                                    ZLog.W("t:hatchlate reset seen=" + ZhijiRun.Has(plHl, ZhijiRun.HatchSeen)
                                        + " refused=" + ZhijiRun.Has(plHl, ZhijiRun.HatchRefused)
                                        + " late=" + ZhijiRun.Has(plHl, ZhijiRun.HatchLateDone)
                                        + " signed=" + ZhijiRun.Has(plHl, ZhijiRun.HatchLateSigned));
                                }
                                else
                                {
                                    string[] keysHl = {
                                        "HATCH_LATE.title", "HATCH_LATE.pages.INITIAL.description",
                                        "HATCH_LATE.options.ACCEPT.title", "HATCH_LATE.options.ACCEPT.description",
                                        "HATCH_LATE.options.EXTINGUISH.title", "HATCH_LATE.options.EXTINGUISH.description",
                                        "HATCH_LATE.pages.ACCEPT.description", "HATCH_LATE.pages.EXTINGUISH.description"
                                    };
                                    int nHl = 0; string titleHl = "?";
                                    foreach (var kHl in keysHl)
                                    {
                                        if (Loc.TryGet("events", kHl, out string vHl)) { nHl++; if (kHl == "HATCH_LATE.title") titleHl = vHl; }
                                    }
                                    var evHl = MegaCrit.Sts2.Core.Models.ModelDb.Event<MegaCrit.Sts2.Core.Models.Events.RoundTeaParty>();
                                    var opsHl = HatchLateEvent.BuildOptions(evHl);
                                    bool gateHl = HatchLateEvent.Eligible(0, false, true, true, false)
                                        && !HatchLateEvent.Eligible(0, false, true, false, false)
                                        && !HatchLateEvent.Eligible(0, false, false, true, false)
                                        && !HatchLateEvent.Eligible(0, true, true, true, false)
                                        && !HatchLateEvent.Eligible(1, false, true, true, false)
                                        && !HatchLateEvent.Eligible(0, false, true, true, true);
                                    bool heartHl = false;
                                    if (plHl.Relics != null) foreach (var rHl in plHl.Relics) if (rHl is UnboundHeart) { heartHl = true; break; }
                                    int actHl = -1;
                                    try { actHl = plHl.RunState.CurrentActIndex; } catch { }
                                    bool forceHl = ShouldForceHatchLate(evHl);
                                    ZLog.W("t:hatchlate title=" + titleHl + " options=" + opsHl.Count + " keys=" + nHl + "/" + keysHl.Length
                                        + " loss=" + HatchLateEvent.MaxHpLossPercent + " gold=" + HatchLateEvent.ExtinguishGold + " heal=" + HatchLateEvent.ExtinguishHealPercent
                                        + " gate=" + gateHl + " seen=" + ZhijiRun.Has(plHl, ZhijiRun.HatchSeen)
                                        + " refused=" + ZhijiRun.Has(plHl, ZhijiRun.HatchRefused)
                                        + " late=" + ZhijiRun.Has(plHl, ZhijiRun.HatchLateDone)
                                        + " signed=" + ZhijiRun.Has(plHl, ZhijiRun.HatchLateSigned)
                                        + " act=" + actHl + " heart=" + heartHl + " force=" + forceHl
                                        + " gold=" + plHl.Gold + " hp=" + (plHl.Creature != null ? plHl.Creature.CurrentHp + "/" + plHl.Creature.MaxHp : "?"));
                                }
                            }
                            catch (Exception eHl) { ZLog.W("t:hatchlate fail " + eHl.GetBaseException().Message); }
                        }
                        else if (which == "guide" || which == "guide:off" || which == "guide:on" || which == "guide:reset")
                        {
                            // 3.3.115（并行内容提案 P0）：「第一课」新手提示——5 条 Loc/掩码/开关；:off/:on/:reset 调试。
                            try
                            {
                                if (which == "guide:off") ZhijiSettingsBridge.ApplyGuideOn(false, "debug");
                                else if (which == "guide:on") ZhijiSettingsBridge.ApplyGuideOn(true, "debug");
                                else if (which == "guide:reset") ZhijiGuide.Reset("debug");
                                ZLog.W("t:guide " + ZhijiGuide.StatusLine());
                            }
                            catch (Exception eGd) { ZLog.W("t:guide fail " + eGd.GetBaseException().Message); }
                        }
                        else if (which == "nightstall" || which == "nightstall:reset" || which == "nightstall:fail:cards" || which == "nightstall:fail:cards2" || which == "nightstall:fail:heal")
                        {
                            // 3.3.115（并行内容提案 P1）：夜宵摊——纯函数门控/3 选项/11 条 Loc/force/旗标；:reset 清 1<<9。
                            try
                            {
                                var plNs = DebugPlayer();
                                if (plNs == null) ZLog.W("t:" + which + " no player");
                                else if (which == "nightstall:reset")
                                {
                                    ZhijiRun.Clear(plNs, ZhijiRun.NightStallDone);
                                    ZLog.W("t:nightstall reset night=" + ZhijiRun.Has(plNs, ZhijiRun.NightStallDone));
                                }
                                else if (which == "nightstall:fail:cards")
                                {
                                    NightStallEvent.DebugFailCardStep = 1;
                                    ZLog.W("t:nightstall fail:cards armed step=1");
                                }
                                else if (which == "nightstall:fail:cards2")
                                {
                                    NightStallEvent.DebugFailCardStep = 2;
                                    ZLog.W("t:nightstall fail:cards2 armed step=2");
                                }
                                else if (which == "nightstall:fail:heal")
                                {
                                    NightStallEvent.DebugFailHeal = true;
                                    ZLog.W("t:nightstall fail:heal armed");
                                }
                                else
                                {
                                    string[] keysNs = {
                                        "NIGHT_STALL.title", "NIGHT_STALL.pages.INITIAL.description",
                                        "NIGHT_STALL.options.SPICY.title", "NIGHT_STALL.options.SPICY.description",
                                        "NIGHT_STALL.options.CREDIT.title", "NIGHT_STALL.options.CREDIT.description",
                                        "NIGHT_STALL.options.SOUP.title", "NIGHT_STALL.options.SOUP.description",
                                        "NIGHT_STALL.pages.SPICY.description", "NIGHT_STALL.pages.CREDIT.description", "NIGHT_STALL.pages.SOUP.description"
                                    };
                                    int nNs = 0; string titleNs = "?";
                                    foreach (var kNs in keysNs)
                                        if (Loc.TryGet("events", kNs, out string vNs)) { nNs++; if (kNs == "NIGHT_STALL.title") titleNs = vNs; }
                                    var evNs = MegaCrit.Sts2.Core.Models.ModelDb.Event<MegaCrit.Sts2.Core.Models.Events.RoundTeaParty>();
                                    var opsNs = NightStallEvent.BuildOptions(evNs);
                                    bool gateNs = NightStallEvent.Eligible(1, false, false, false, false)
                                        && !NightStallEvent.Eligible(0, false, false, false, false)
                                        && !NightStallEvent.Eligible(2, false, false, false, false)
                                        && !NightStallEvent.Eligible(1, true, false, false, false)
                                        && !NightStallEvent.Eligible(1, false, true, false, false)
                                        && !NightStallEvent.Eligible(1, false, false, true, false)
                                        && !NightStallEvent.Eligible(1, false, false, false, true);
                                    bool hasUHNs = false, hasRGns = false;
                                    if (plNs.Relics != null)
                                        foreach (var rNs in plNs.Relics)
                                        {
                                            if (rNs is UnboundHeart) hasUHNs = true;
                                            if (rNs is RedGodHeart) hasRGns = true;
                                        }
                                    bool redDoneNs = ZhijiRun.Has(plNs, ZhijiRun.RedHeartDone);
                                    try { var stNs = ZhijiStore.Of(plNs); if (stNs != null && stNs.RedHeartDone) redDoneNs = true; } catch { }
                                    int actNs = -1;
                                    try { actNs = plNs.RunState != null ? plNs.RunState.CurrentActIndex : -1; } catch { }
                                    bool forceNs = ShouldForceNightStall(evNs);
                                    ZLog.W("t:nightstall title=" + titleNs + " options=" + opsNs.Count + " keys=" + nNs + "/" + keysNs.Length
                                        + " gate=" + gateNs + " night=" + ZhijiRun.Has(plNs, ZhijiRun.NightStallDone)
                                        + " act=" + actNs + " heart=" + hasUHNs + " redheart=" + hasRGns + " redDone=" + redDoneNs
                                        + " force=" + forceNs + " hostsExcluded=" + _nightStallExcludedHosts.Length
                                        + " gold=" + plNs.Gold + " hp=" + (plNs.Creature != null ? plNs.Creature.CurrentHp + "/" + plNs.Creature.MaxHp : "?"));
                                }
                            }
                            catch (Exception eNs) { ZLog.W("t:nightstall fail " + eNs.GetBaseException().Message); }
                        }
                        else if (which == "reaptest")
                        {
                            // 3.3.81（第 23 轮）：收割流补强——2 张新卡（穗盾/秋收）与秋收能力的 Loc/原型回归
                            try
                            {
                                string[] keysRp = {
                                    "reap_guard.title", "reap_guard.description",
                                    "autumn_harvest.title", "autumn_harvest.description"
                                };
                                int nRp = 0; string titleRp = "?";
                                foreach (var kRp in keysRp)
                                    if (Loc.TryGet("cards", kRp, out string vRp)) { nRp++; if (kRp == "reap_guard.title") titleRp = vRp; }
                                bool pTitle = false, pDesc = false;
                                try { pTitle = Loc.TryGet("powers", "autumn_harvest_power.title", out _); } catch { }
                                try { pDesc = Loc.TryGet("powers", "autumn_harvest_power.description", out _); } catch { }
                                bool guardOk = false, autumnOk = false;
                                try { guardOk = MegaCrit.Sts2.Core.Models.ModelDb.Card<ReapGuard>() != null; } catch { }
                                try { autumnOk = MegaCrit.Sts2.Core.Models.ModelDb.Card<AutumnHarvest>() != null; } catch { }
                                ZLog.W("t:reaptest title=" + titleRp + " keys=" + nRp + "/" + keysRp.Length
                                    + " powerLoc=" + pTitle + "/" + pDesc + " guard=" + guardOk + " autumn=" + autumnOk);
                            }
                            catch (Exception eRp) { ZLog.W("t:reaptest fail " + eRp.GetBaseException().Message); }
                        }
                        else if (which == "event")
                        {
                            // 3.3.80：打印当前事件房的宿主/标题/选项/结果页状态（V2 验证事件链用）。
                            try
                            {
                                var rmEv3 = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                                var rsEv3 = rmEv3 != null ? rmEv3.DebugOnlyGetState() : null;
                                var roomEv3 = rsEv3 != null ? rsEv3.CurrentRoom : null;
                                MegaCrit.Sts2.Core.Models.EventModel evNow = null;
                                // 优先读 NEventRoom 当前持有的可变事件实例（CurrentOptions 在它身上）；
                                // CanonicalEvent 是模板，CurrentOptions 恒为空。
                                try
                                {
                                    var tNR3 = GameAsm() != null ? GameAsm().GetType("MegaCrit.Sts2.Core.Nodes.Rooms.NEventRoom", false) : null;
                                    var inst3 = tNR3 != null ? tNR3.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) : null;
                                    if (inst3 != null)
                                    {
                                        var fEv3 = inst3.GetType().GetField("_event", BindingFlags.NonPublic | BindingFlags.Instance);
                                        if (fEv3 != null) evNow = fEv3.GetValue(inst3) as MegaCrit.Sts2.Core.Models.EventModel;
                                    }
                                }
                                catch { }
                                if (evNow == null && roomEv3 != null)
                                {
                                    var pe = roomEv3.GetType().GetProperty("CanonicalEvent");
                                    if (pe != null) evNow = pe.GetValue(roomEv3) as MegaCrit.Sts2.Core.Models.EventModel;
                                }
                                if (evNow == null) ZLog.W("t:event none room=" + (roomEv3 != null ? roomEv3.GetType().Name : "null"));
                                else
                                {
                                    string tNow = "?", dNow = "";
                                    try { tNow = evNow.Title.GetFormattedText(); } catch { }
                                    try { dNow = evNow.Description != null ? evNow.Description.GetFormattedText() : ""; } catch { }
                                    dNow = dNow.Replace("\n", " ");
                                    if (dNow.Length > 46) dNow = dNow.Substring(0, 46);
                                    var sbOp = new System.Text.StringBuilder();
                                    int nOp = 0;
                                    try
                                    {
                                        foreach (var op in evNow.CurrentOptions)
                                        {
                                            if (nOp > 0) sbOp.Append("|");
                                            try { sbOp.Append(op.Title.GetFormattedText()); } catch { sbOp.Append("?"); }
                                            nOp++;
                                        }
                                    }
                                    catch { }
                                    ZLog.W("t:event host=" + evNow.GetType().Name + " title=" + tNow + " options=" + nOp
                                        + " [" + sbOp.ToString() + "] finished=" + evNow.IsFinished + " desc=" + dNow);
                                }
                            }
                            catch (Exception eEv3) { ZLog.W("t:event fail " + eEv3.GetBaseException().Message); }
                        }
                        else if (which == "redfeast:reset")
                        {
                            // 仅调试：清除本局「红神余宴已完成」位，便于同一存档重复验证三个分支。
                            try
                            {
                                var plRf2 = CurrentPlayer();
                                if (plRf2 == null) ZLog.W("t:redfeast reset: no player");
                                else
                                {
                                    ZhijiRun.Clear(plRf2, ZhijiRun.RedFeastDone);
                                    ZLog.W("t:redfeast reset done=" + ZhijiRun.Has(plRf2, ZhijiRun.RedFeastDone));
                                }
                            }
                            catch (Exception eRf2) { ZLog.W("t:redfeast reset fail " + eRf2.GetBaseException().Message); }
                        }
                        else if (which == "forcedodge" || which == "forcedodge:on" || which == "forcedodge:off" || which == "forcedodge:never")
                        {
                            // 3.3.72：测试台——强制玩家闪避命中（默认 false）。用于确定性验证残影风铃/
                            // 影返等“闪避成功”触发逻辑；正常游戏不置位。
                            // 3.3.78：新增 :never（强制不闪避）——群攻/格挡承伤 V3 样本需要排除 10~60%
                            // 概率闪避对 HP/格挡账本的干扰；:off 与 :never 都会清掉两个开关。
                            try
                            {
                                if (which.EndsWith(":on")) { ForceDodge = true; ForceNoDodge = false; }
                                else if (which.EndsWith(":never")) { ForceDodge = false; ForceNoDodge = true; }
                                else if (which.EndsWith(":off")) { ForceDodge = false; ForceNoDodge = false; }
                                ZLog.W("t:forcedodge force=" + ForceDodge + " never=" + ForceNoDodge);
                            }
                            catch (Exception eFd) { ZLog.W("t:forcedodge fail " + eFd.GetBaseException().Message); }
                        }
                        else if (which == "chimetest")
                        {
                            // 3.3.72：残影风铃纯函数断言（不依赖 RNG/不改真实回合；测试后恢复 DodgeChimeTurn）
                            try
                            {
                                var stCt = ZhijiStore.Of(plT);
                                int savedCt = stCt.DodgeChimeTurn;
                                stCt.DodgeChimeTurn = -1;
                                bool c1 = ZhijiStore.TryDodgeChime(plT, 11);
                                bool c2 = ZhijiStore.TryDodgeChime(plT, 11);
                                bool c3 = ZhijiStore.TryDodgeChime(plT, 12);
                                stCt.DodgeChimeTurn = savedCt;
                                bool hasCt = plT.Relics != null && plT.Relics.Any(r => r is AfterimageChime);
                                ZLog.W("t:chimetest has=" + hasCt + " turn11=" + c1 + " again=" + c2 + " turn12=" + c3 + " saved=" + savedCt);
                            }
                            catch (Exception eCt) { ZLog.W("t:chimetest fail " + eCt.GetBaseException().Message); }
                        }
                        else if (which.StartsWith("fps"))
                        {
                            try
                            {
                                double fps = Godot.Engine.GetFramesPerSecond();
                                long staticMem = (long)Godot.OS.GetStaticMemoryUsage();
                                string driver = "-";
                                try { driver = Godot.RenderingServer.GetVideoAdapterName(); } catch { }
                                ZLog.W("t:fps fps=" + fps.ToString("0.0") + " staticMemMB=" + (staticMem / 1048576)
                                    + " adapter=" + driver + PerfMemSuffix());
                            }
                            catch (Exception eF) { ZLog.W("t:fps fail " + eF.GetBaseException().Message); }
                        }
                        else if (which == "report")
                        {
                            // 生成本地反馈包：状态 + 遗物 + 牌组 + 敌人 + 最近日志
                            try
                            {
                                var sbR = new System.Text.StringBuilder();
                                var rmR = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                                var rsR = rmR != null ? rmR.DebugOnlyGetState() : null;
                                var plR = rsR != null && rsR.Players != null && rsR.Players.Count > 0 ? rsR.Players[0] : null;
                                sbR.AppendLine("=== zhiji report ===");
                                sbR.AppendLine("time: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                                sbR.AppendLine("build: " + typeof(ZhijiPatcher).Assembly.GetName().Version);
                                if (plR != null)
                                {
                                    var stR = ZhijiStore.Of(plR);
                                    sbR.AppendLine("form=" + stR.Form + " hunger=" + stR.Hunger + " pulse=" + stR.Pulse
                                        + " feast=" + stR.Feast + " stand=" + stR.Stand + " reap=" + stR.Reap
                                        + " shroud=" + stR.GoldShroud);
                                    try
                                    {
                                        sbR.Append("relics:");
                                        if (plR.Relics != null) foreach (var rr in plR.Relics) sbR.Append(" " + rr.Id.Entry);
                                        sbR.AppendLine();
                                    }
                                    catch { }
                                    try
                                    {
                                        sbR.Append("deck:");
                                        var deck = plR.Deck;
                                        if (deck != null && deck.Cards != null) foreach (var cc in deck.Cards) sbR.Append(" " + cc.Id.Entry + (cc.IsUpgraded ? "+" : ""));
                                        sbR.AppendLine();
                                    }
                                    catch { }
                                    try { sbR.AppendLine("hp=" + plR.Creature.CurrentHp + "/" + plR.Creature.MaxHp + " gold=" + plR.Gold); } catch { }
                                }
                                try
                                {
                                    var cmR = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                                    var csR = cmR != null ? cmR.DebugOnlyGetState() : null;
                                    if (csR != null && csR.Enemies != null)
                                    {
                                        sbR.Append("enemies:");
                                        foreach (var eR in csR.Enemies) if (eR != null) sbR.Append(" " + eR.Name + "(" + eR.CurrentHp + "/" + eR.MaxHp + ")");
                                        sbR.AppendLine();
                                    }
                                }
                                catch { }
                                sbR.AppendLine("--- last log ---");
                                try
                                {
                                    var dirR = ZLog.LogDirPublic();
                                    if (dirR != null)
                                    {
                                        var fR = System.IO.Path.Combine(dirR, "zhiji_log.txt");
                                        if (System.IO.File.Exists(fR))
                                        {
                                            var linesR = System.IO.File.ReadAllLines(fR);
                                            int fromR = System.Math.Max(0, linesR.Length - 200);
                                            for (int i = fromR; i < linesR.Length; i++) sbR.AppendLine(linesR[i]);
                                        }
                                    }
                                }
                                catch { }
                                string outDir = ZLog.LogDirPublic() ?? System.IO.Path.GetTempPath();
                                string outPath = System.IO.Path.Combine(outDir, "zhiji_report.txt");
                                System.IO.File.WriteAllText(outPath, sbR.ToString());
                                ZLog.W("report written -> " + outPath);
                                Visuals.Popup("反馈包已生成：zhiji_report.txt", new Godot.Color(0.4f, 1f, 0.5f));
                            }
                            catch (Exception eRep) { ZLog.W("t:report fail " + eRep.GetBaseException().Message); }
                        }
                        else if (which == "perf")
                        {
                            // 3.3.74（O-55）：基准方法学——每项先预热 2 次（不计时），再取 30 次样本，
                            // 输出 avg/max/med/p95（中位数/P95 区分稳态成本与偶发离群值）与每次调用的
                            // 托管分配字节数（GC.GetAllocatedBytesForCurrentThread 差值）；末尾报告本次
                            // 测量期间 Gen0/1/2 GC 次数。uiTop 用来验证零分配遍历改动。
                            // 注：allocB 含计时器 Stopwatch.StartNew() 的 40B/次固定开销；被扫描动作本身为 0 分配。
                            // 输出仍以 "t:perf avg/max" 开头，现有 regress 正则保持匹配。
                            try
                            {
                                const int n = 30;
                                const int warm = 2;
                                System.Func<string, Action, string> timeIt = (name, act) =>
                                {
                                    for (int w = 0; w < warm; w++) { try { act(); } catch { } }
                                    double total = 0, max = 0;
                                    var samples = new System.Collections.Generic.List<double>(n);
                                    long alloc0 = System.GC.GetAllocatedBytesForCurrentThread();
                                    for (int i = 0; i < n; i++)
                                    {
                                        var sw2 = System.Diagnostics.Stopwatch.StartNew();
                                        try { act(); } catch { }
                                        double ms = sw2.Elapsed.TotalMilliseconds;
                                        samples.Add(ms);
                                        total += ms;
                                        if (ms > max) max = ms;
                                    }
                                    long allocPer = (System.GC.GetAllocatedBytesForCurrentThread() - alloc0) / n;
                                    samples.Sort();
                                    double med = samples[n / 2];
                                    double p95 = samples[System.Math.Min(n - 1, (int)System.Math.Ceiling(0.95 * n) - 1)];
                                    return name + "=" + (total / n).ToString("0.00") + "/" + max.ToString("0.####")
                                        + "/" + med.ToString("0.000") + "/" + p95.ToString("0.000") + "@" + allocPer + "B";
                                };
                                int gc0 = System.GC.CollectionCount(0), gc1 = System.GC.CollectionCount(1), gc2 = System.GC.CollectionCount(2);
                                var parts = new System.Collections.Generic.List<string>();
                                parts.Add(timeIt("occlusion", () => Visuals.SyncUiOcclusion()));
                                {   // 原始遍历开销（去掉节流）
                                    long saved = Visuals.OcclusionIntervalMs;
                                    Visuals.OcclusionIntervalMs = 0;
                                parts.Add(timeIt("occlusionRaw", () => Visuals.SyncUiOcclusion()));
                                    Visuals.OcclusionIntervalMs = saved;
                                }
                                parts.Add(timeIt("handRefresh", () => Visuals.RefreshHandValues()));
                                parts.Add(timeIt("overlay", () => Visuals.SyncOverlayForRoom()));
                                // 3.3.64（W5）：一次完整 UI 树遍历的未缓存成本；overlay 本身在同帧已命中缓存。
                                parts.Add(timeIt("uiTop", () => Visuals.ScanUiTopNow()));
                                parts.Add(timeIt("statPanel", () => Visuals.SyncStatPanel()));
                                parts.Add(timeIt("eventArt", () => Visuals.EventArtTickPublic()));
                                parts.Add(timeIt("ostySkin", () => Visuals.UpdateOstySkin()));
                                var plP = DebugPlayer();
                                parts.Add(timeIt("sync", () => { if (plP != null) ZhijiPowers.Sync(plP); }));
                                parts.Add(timeIt("autoPlay", () => ZhijiPatcher.TryConsumeAutoPlay()));
                                ZLog.W("t:perf avg/max/med/p95@allocB(" + n + "x,warm=" + warm + ") " + string.Join(" ", parts)
                                    + " | gc0=" + (System.GC.CollectionCount(0) - gc0)
                                    + " gc1=" + (System.GC.CollectionCount(1) - gc1)
                                    + " gc2=" + (System.GC.CollectionCount(2) - gc2));
                            }
                            catch (Exception eP) { ZLog.W("t:perf fail " + eP.GetBaseException().Message); }
                        }
                        else if (which.StartsWith("bench"))
                        {
                            // t:bench:N —— 纯解码/建纹理成本（不依赖渲染帧率）
                            int nb = 30;
                            int.TryParse(which.Substring(5).TrimStart(':'), out nb);
                            if (nb <= 0) nb = 30;
                            try
                            {
                                var sw = System.Diagnostics.Stopwatch.StartNew();
                                long maxD = 0; int nD = 0;
                                for (int i = 0; i < nb; i++)
                                {
                                    var t1 = System.Diagnostics.Stopwatch.StartNew();
                                    var img = Art.GetImage("transform", i);
                                    if (img != null)
                                    {
                                        var tex = Godot.ImageTexture.CreateFromImage(img);
                                        img.Dispose();
                                        nD++;
                                    }
                                    long d = t1.ElapsedMilliseconds;
                                    if (d > maxD) maxD = d;
                                }
                                ZLog.W("t:bench decode+tex n=" + nD + " totalMs=" + sw.ElapsedMilliseconds
                                    + " avgMs=" + (nD > 0 ? (sw.ElapsedMilliseconds / (double)nD).ToString("0.0") : "-") + " maxMs=" + maxD);
                            }
                            catch (Exception eB) { ZLog.W("t:bench fail " + eB.GetBaseException().Message); }
                        }
                        else if (which == "auto" || which == "auto:pending" || which == "auto:pending:off")
                        {
                            try
                            {
                                var plA = DebugPlayer();
                                if (plA == null) ZLog.W("t:" + which + " no player");
                                else if (which == "auto:pending")
                                {
                                    // 3.3.115 测试台：挂起自动出牌标志（guide 静默，直到 t:auto:pending:off）；
                                    // AutoPlayHeld 使 TryConsumeAutoPlay 不消费该标志（否则引擎下一拍就自动出牌并清 pending）
                                    ZhijiStore.Of(plA).AutoPlayPending = true;
                                    ZhijiStore.Of(plA).AutoPlayHeld = true;
                                    ZLog.W("t:auto pending=True (guide silent)");
                                }
                                else if (which == "auto:pending:off")
                                {
                                    ZhijiStore.Of(plA).AutoPlayPending = false;
                                    ZhijiStore.Of(plA).AutoPlayHeld = false;
                                    ZLog.W("t:auto pending=False");
                                }
                                else
                                {
                                    ZhijiStore.Of(plA).AutoPlayPending = true;
                                    ZhijiStore.Of(plA).AutoPlayHeld = false;
                                    ZhijiPatcher.TryConsumeAutoPlay();
                                    ZLog.W("t:auto done pending=" + ZhijiStore.Of(plA).AutoPlayPending);
                                }
                            }
                            catch (Exception eA) { ZLog.W("t:auto fail " + eA.GetBaseException().Message); }
                        }
                        else if (which == "rbforce" || which.StartsWith("rbforce:"))
                        {
                            // 3.3.99（A-P1 #7）：回归用——强制 12% DOT 兜底命中（t:rbforce / t:rbforce:off）。
                            // 用于确定性验证「缺 DOT 的奖励注入一张 DOT」与「已有稀有则不再注入稀有」。
                            _rbForceDotFallback = !which.EndsWith(":off");
                            ZLog.W("t:rbforce on=" + _rbForceDotFallback);
                        }
                        else if (which.StartsWith("failobtain"))
                        {
                            // 3.3.100（第四波 P1 #2）：测试注入——下一次指定事件遗物 Obtain 失败一次
                            // （t:failobtain:UNBOUND_HEART / t:failobtain:RED_GOD_HEART / t:failobtain:ALL / t:failobtain:off）。
                            // 用于验证 Hatch/HatchLate/RedGodHeart 失败时不置完成位、事件保持打开、可重试。
                            try
                            {
                                string fa = which.Length > 11 && which[10] == ':' ? which.Substring(11).Trim() : "";
                                if (fa.Length == 0 || fa.Equals("off", StringComparison.OrdinalIgnoreCase))
                                {
                                    RelicGrant.DebugFailNext = null;
                                    ZLog.W("t:failobtain off");
                                }
                                else
                                {
                                    RelicGrant.DebugFailNext = fa.ToUpperInvariant();
                                    ZLog.W("t:failobtain key=" + RelicGrant.DebugFailNext);
                                }
                            }
                            catch (Exception eFo) { ZLog.W("t:failobtain fail " + eFo.GetBaseException().Message); }
                        }
                        else if (which == "rare" || which.StartsWith("rare:"))
                        {
                            // t:rare:N —— 统计 N 次三选一里的稀有数量（限 1 是否生效）
                            int nRoll = 200;
                            int.TryParse(which.Substring(4).TrimStart(':'), out nRoll);
                            if (nRoll <= 0) nRoll = 200;
                            var rmR = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                            var rsR = rmR != null ? rmR.DebugOnlyGetState() : null;
                            var plR = rsR != null && rsR.Players != null && rsR.Players.Count > 0 ? rsR.Players[0] : null;
                            if (plR == null) { ZLog.W("t:rare no player"); }
                            else
                            {
                                var poolsR = new System.Collections.Generic.List<MegaCrit.Sts2.Core.Models.CardPoolModel>();
                                try { poolsR.Add(plR.Character.CardPool); } catch { }
                                var optsR = MegaCrit.Sts2.Core.Runs.CardCreationOptions.ForNonCombatWithDefaultOdds(poolsR);
                                bool unboundR = false;
                                try { unboundR = plR.Relics != null && plR.Relics.Any(r => r is UnboundHeart); } catch { }
                                bool dotR = false;
                                try { dotR = plR.Relics != null && plR.Relics.Any(r => r is GoldenShroud); } catch { }
                                ResetRewardBiasStats();
                                int rolls = 0, before2 = 0, after2 = 0, capped = 0, maxRareBefore = 0, maxRareAfter = 0, gated = 0, redgod = 0, dotLists = 0;
                                for (int i = 0; i < nRoll; i++)
                                {
                                    try
                                    {
                                        var res = MegaCrit.Sts2.Core.Factories.CardFactory.CreateForReward(plR, 3, optsR);
                                        var lst = new System.Collections.Generic.List<MegaCrit.Sts2.Core.Entities.Cards.CardCreationResult>(res);
                                        if (lst.Count < 2) continue;
                                        int rb = 0;
                                        foreach (var rr in lst) if (rr.Card != null && rr.Card.Rarity.ToString() == "Rare") rb++;
                                        rolls++; before2 += rb;
                                        if (rb > maxRareBefore) maxRareBefore = rb;
                                        int rep = ApplyRareCap(lst, plR, "t:rare", unboundR);
                                        if (rep > 0) capped++;
                                        int ra = 0;
                                        bool anyDot = false;
                                        foreach (var rr in lst)
                                        {
                                            if (rr.Card == null) continue;
                                            if (rr.Card.Rarity.ToString() == "Rare") ra++;
                                            if (!unboundR && _summonOnlyCards.Contains(rr.Card.Id.Entry)) gated++;
                                            var zr = rr.Card as ZhijiCard;
                                            if (zr != null && zr.RedGod) redgod++;
                                            if (zr != null && zr.DotStyle && !zr.RedGod) anyDot = true;
                                        }
                                        if (anyDot) dotLists++;
                                        after2 += ra;
                                        if (ra > maxRareAfter) maxRareAfter = ra;
                                    }
                                    catch (Exception eR3) { if (i == 0) ZLog.W("t:rare roll fail " + eR3.GetBaseException().Message); }
                                }
                                // 3.3.99（A-P1 #7）：dot / dotEligible / dotFallback 验证非 DOT 玩家的 12% 兜底真的在缺 DOT 时掷骰；
                                // unboundPool/unboundInjected/unboundDistinct/unboundMissing 验证失控定向池已覆盖全部 24 张。
                                int unboundPoolSize = 0;
                                var unboundMissing = new System.Collections.Generic.List<string>();
                                foreach (var c in MegaCrit.Sts2.Core.Models.ModelDb.AllCards)
                                {
                                    if (c != null && _summonOnlyCards.Contains(c.Id.Entry)) unboundPoolSize++;
                                }
                                foreach (var id in _summonOnlyCards)
                                {
                                    if (!_rbUnboundSeenIds.Contains(id)) unboundMissing.Add(id);
                                }
                                ZLog.W("t:rare rolls=" + rolls + " rareBefore=" + before2 + " rareAfter=" + after2
                                    + " cappedRolls=" + capped + " maxBefore=" + maxRareBefore + " maxAfter=" + maxRareAfter
                                    + " unbound=" + unboundR + " gated=" + gated + " redgod=" + redgod
                                    + " dot=" + dotR + " dotLists=" + dotLists + " dotEligible=" + _rbDotEligible
                                    + " dotFallback=" + _rbDotInjected + " rareGuarded=" + _rbRareGuarded
                                    + " generalFallback=" + _rbGeneralInjected
                                    + " unboundPool=" + unboundPoolSize + " unboundInjected=" + _rbUnboundInjected
                                    + " unboundDistinct=" + _rbUnboundSeenIds.Count
                                    + " unboundMissing=[" + string.Join(",", unboundMissing) + "]"
                                    + " asc=" + AscScale.Of(plR) + " inject=" + (!AscScale.NoInject(AscScale.Of(plR))));
                            }
                        }
                        else if (which == "rarecap" || which == "rarecap:unbound")
                        {
                            // 3.3.105（第 47 轮）：ApplyRareCap 的合成输入——自然 t:rare 500 次 cappedRolls 仍为 0
                            // （CreateForReward 未出现 2 张稀有），这里直接构造“2 稀有 + 1 普通”的 3 选 1，
                            // 验证第二张稀有被替换为 Uncommon、替换后仍只有 1 张稀有、且不引入未持有的召唤/失控牌。
                            try
                            {
                                var rmRc = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                                var rsRc = rmRc != null ? rmRc.DebugOnlyGetState() : null;
                                var plRc = rsRc != null && rsRc.Players != null && rsRc.Players.Count > 0 ? rsRc.Players[0] : null;
                                if (plRc == null) ZLog.W("t:rarecap no player");
                                else
                                {
                                    bool unboundRc = which.EndsWith(":unbound");
                                    var raresRc = new System.Collections.Generic.List<MegaCrit.Sts2.Core.Models.CardModel>();
                                    MegaCrit.Sts2.Core.Models.CardModel commonRc = null;
                                    foreach (var cRc in MegaCrit.Sts2.Core.Models.ModelDb.AllCards)
                                    {
                                        if (cRc == null || !(cRc is ZhijiCard)) continue;
                                        if (cRc.Rarity.ToString() == "Rare" && raresRc.Count < 2) raresRc.Add(cRc);
                                        if (commonRc == null && cRc.Rarity.ToString() == "Common") commonRc = cRc;
                                    }
                                    if (raresRc.Count < 2 || commonRc == null)
                                        ZLog.W("t:rarecap pool missing rares=" + raresRc.Count + " common=" + (commonRc != null));
                                    else
                                    {
                                        var listRc = new System.Collections.Generic.List<MegaCrit.Sts2.Core.Entities.Cards.CardCreationResult>
                                        {
                                            new MegaCrit.Sts2.Core.Entities.Cards.CardCreationResult(raresRc[0]),
                                            new MegaCrit.Sts2.Core.Entities.Cards.CardCreationResult(raresRc[1]),
                                            new MegaCrit.Sts2.Core.Entities.Cards.CardCreationResult(commonRc)
                                        };
                                        int beforeRc = 0;
                                        foreach (var rr in listRc) if (rr.Card != null && rr.Card.Rarity.ToString() == "Rare") beforeRc++;
                                        int repRc = ApplyRareCap(listRc, plRc, "t:rarecap", unboundRc);
                                        int afterRc = 0;
                                        bool gatedRc = false;
                                        var idsRc = new System.Collections.Generic.List<string>();
                                        foreach (var rr in listRc)
                                        {
                                            if (rr.Card == null) continue;
                                            if (rr.Card.Rarity.ToString() == "Rare") afterRc++;
                                            if (!unboundRc && _summonOnlyCards.Contains(rr.Card.Id.Entry)) gatedRc = true;
                                            idsRc.Add(rr.Card.Id.Entry);
                                        }
                                        ZLog.W("t:rarecap before=" + beforeRc + " after=" + afterRc + " replaced=" + repRc
                                            + " unbound=" + unboundRc + " gated=" + gatedRc + " ids=[" + string.Join(",", idsRc) + "]");
                                    }
                                }
                            }
                            catch (Exception eRc) { ZLog.W("t:rarecap fail " + eRc.GetBaseException().Message); }
                        }
                        else if (which == "asc" || which.StartsWith("asc:"))
                        {
                            // 3.3.101（第 43 轮，晋升提案 P0）：纯函数探针——不依赖当前局的进阶等级，
                            // 直接看 AscScale 门控与取整结果。用法：t:asc[:<level>]。
                            try
                            {
                                int lv = 0;
                                if (which.StartsWith("asc:")) int.TryParse(which.Substring(4), out lv);
                                ZLog.W("t:asc level=" + lv + " poverty=" + AscScale.Poverty(lv) + " noInject=" + AscScale.NoInject(lv)
                                    + " gold60=" + AscScale.EventGold(lv, 60)
                                    + " gold120=" + AscScale.EventGold(lv, 120)
                                    + " gold75=" + AscScale.EventGold(lv, 75)
                                    + " gold25=" + AscScale.EventGold(lv, 25)
                                    + " gold30=" + AscScale.EventGold(lv, 30)
                                    + " gold50=" + AscScale.EventGold(lv, 50)
                                    + " gold100=" + AscScale.EventGold(lv, 100)
                                    + " diner2=" + AscScale.DinerPoints(lv, 2)
                                    + " diner6=" + AscScale.DinerPoints(lv, 6));
                            }
                            catch (Exception eAsc) { ZLog.W("t:asc fail " + eAsc.GetBaseException().Message); }
                        }
                        else if (which == "evdump")
                        {
                            try
                            {
                                var treeE = Godot.Engine.GetMainLoop() as Godot.SceneTree;
                                Godot.Node roomE = null;
                                var evType = GameAsmType("MegaCrit.Sts2.Core.Nodes.Rooms.NEventRoom");
                                if (evType != null)
                                {
                                    var inst = evType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
                                    roomE = inst as Godot.Node;
                                }
                                if (roomE == null && treeE != null) roomE = Visuals.FindRoomNodePublic(treeE.Root, "NEventRoom", 0);
                                if (roomE == null) { ZLog.W("evdump: no event room"); }
                                else Visuals.DumpNodeTree(roomE, 0, 6);
                            }
                            catch (Exception eD) { ZLog.W("evdump fail " + eD.GetBaseException().Message); }
                        }
                        else if (which == "room")
                        {
                            var roomT = CurrentCombatRoomDebug();
                            ZLog.W("t:room " + (roomT?.GetType().FullName ?? "null"));
                        }
                        else if (which == "lose" && cmT != null)
                        {
                            cmT.LoseCombat();
                            ZLog.W("t:lose returned");
                        }
                        else if (which == "endcombat" && cmT != null)
                        {
                            var miT = typeof(MegaCrit.Sts2.Core.Combat.CombatManager).GetMethod("EndCombatInternal",
                                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic,
                                null, Type.EmptyTypes, null);
                            if (miT == null) { ZLog.W("t: endcombat not found"); }
                            else
                            {
                                var taskT = (System.Threading.Tasks.Task)miT.Invoke(cmT, null);
                                if (taskT != null) _ = taskT.ContinueWith(t => ZLog.W("t:endcombat done=" + t.IsCompleted + " err=" + (t.Exception?.GetBaseException().Message ?? "-")));
                                ZLog.W("t:endcombat fired");
                            }
                        }
                        else ZLog.W("t: unknown " + which);
                    }
                    catch (Exception eT) { ZLog.W("t: fail " + eT.GetBaseException().Message); }
                }
                if (cmd && cmdText == "relic:sated_stomach")
                {
                    try
                    {
                        var plSS = DebugPlayer();
                        if (plSS != null) { _ = MegaCrit.Sts2.Core.Commands.RelicCmd.Obtain<SatedStomach>(plSS); ZLog.W("debug relic sated"); }
                    }
                    catch (Exception eSS) { ZLog.W("debug sated fail " + eSS.Message); }
                }
                if (cmd && cmdText == "ench")
                {
                    try
                    {
                        var plEC = DebugPlayer();
                        if (plEC != null && plEC.Deck != null && plEC.Deck.Cards != null)
                            foreach (var cEC in plEC.Deck.Cards)
                            {
                                if (cEC == null) continue;
                                string en = "none";
                                try { en = cEC.Enchantment != null ? cEC.Enchantment.GetType().Name : "none"; } catch { }
                                ZLog.W("ench " + cEC.Id.Entry + " -> " + en);
                            }
                    }
                    catch (Exception eEC) { ZLog.W("ench fail " + eEC.Message); }
                }
                if (cmd && cmdText == "killminion")
                {
                    try
                    {
                        var plKM = DebugPlayer();
                        // 3.3.63（O-23）：测试命令绕过 Osty 的闪避判定，保证“击杀→首次死亡爆裂→下回合复活”可复现。
                        // 只影响该调试命令，不改正常战斗里的闪避概率。
                        if (plKM != null && plKM.Osty != null)
                        {
                            ZhijiPatcher.BypassOstyDodge = true;
                            try { plKM.Osty.LoseHpInternal(plKM.Osty.CurrentHp + 1); }
                            finally { ZhijiPatcher.BypassOstyDodge = false; }
                            ZLog.W("debug killminion");
                        }
                    }
                    catch (Exception eKM) { ZLog.W("killminion fail " + eKM.Message); }
                }
                if (cmd && cmdText == "enchantall")
                {
                    try
                    {
                        var plEA = DebugPlayer();
                        int nEA = 0;
                        if (plEA != null && plEA.Deck != null && plEA.Deck.Cards != null)
                            foreach (var cEA in plEA.Deck.Cards)
                            {
                                if (cEA == null) continue;
                                try { MegaCrit.Sts2.Core.Commands.CardCmd.Enchant<UnboundRage>(cEA, 1m); nEA++; } catch { }
                            }
                        ZLog.W("debug enchantall n=" + nEA);
                    }
                    catch (Exception eEA) { ZLog.W("enchantall fail " + eEA.Message); }
                }
                if (cmd && cmdText == "capsule")
                {
                    try
                    {
                        var plCap = DebugPlayer();
                        if (plCap != null)
                        {
                            var tCap = MegaCrit.Sts2.Core.Commands.RelicCmd.Obtain<MegaCrit.Sts2.Core.Models.Relics.LargeCapsule>(plCap);
                            _ = tCap.ContinueWith(x => ZLog.W("debug capsule obtain ok=" + (x.Status == System.Threading.Tasks.TaskStatus.RanToCompletion) + " ex=" + x.Exception?.GetBaseException().Message));
                        }
                    }
                    catch (Exception eCap2) { ZLog.W("debug capsule fail " + eCap2.GetBaseException().Message); }
                    return;
                }
                if (cmd && cmdText == "t:capsulecheck")
                {
                    // 3.3.86：直接反射 v0.115 的 LargeCapsule.GetStrikeForCharacter/GetDefendForCharacter，
                    // 验证角色卡池里确实有 Basic + Strike/Defend 标签的自有基础牌（原生路径不再 .First 抛异常）。
                    try
                    {
                        var plCC = DebugPlayer();
                        string sCC = "null", dCC = "null";
                        if (plCC != null && plCC.Character != null)
                        {
                            var tCC = GameAsm() != null ? GameAsm().GetType("MegaCrit.Sts2.Core.Models.Relics.LargeCapsule", false) : null;
                            if (tCC == null) { sCC = dCC = "no-type"; }
                            else
                            {
                                var ms = tCC.GetMethod("GetStrikeForCharacter", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                                var md = tCC.GetMethod("GetDefendForCharacter", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                                try { var rS = ms != null ? ms.Invoke(null, new object[] { plCC.Character }) as MegaCrit.Sts2.Core.Models.CardModel : null; sCC = rS != null ? rS.Id.Entry : "null"; }
                                catch (Exception eS) { sCC = "ERR:" + eS.GetBaseException().Message; }
                                try { var rD = md != null ? md.Invoke(null, new object[] { plCC.Character }) as MegaCrit.Sts2.Core.Models.CardModel : null; dCC = rD != null ? rD.Id.Entry : "null"; }
                                catch (Exception eD) { dCC = "ERR:" + eD.GetBaseException().Message; }
                            }
                        }
                        ZLog.W("t:capsulecheck strike=" + sCC + " defend=" + dCC);
                    }
                    catch (Exception eCC2) { ZLog.W("t:capsulecheck fail " + eCC2.GetBaseException().Message); }
                }
                if (cmd && cmdText == "t:reliccheck")
                {
                    // 3.3.86：初始遗物必须是 Starter（不进 RelicGrabBag 的 Common/Uncommon/Rare 抓取袋，避免被重复抽出）
                    try
                    {
                        var fsRC = MegaCrit.Sts2.Core.Models.ModelDb.Relic<FleshStilts>();
                        var poolRC = MegaCrit.Sts2.Core.Models.ModelDb.RelicPool<ZhijiRelicPool>();
                        int rcC = 0, rcU = 0, rcR = 0, rcS = 0;
                        if (poolRC != null && poolRC.AllRelics != null)
                            foreach (var rRC in poolRC.AllRelics)
                            {
                                if (rRC == null) continue;
                                var rarRC = rRC.Rarity.ToString();
                                if (rarRC == "Common") rcC++;
                                else if (rarRC == "Uncommon") rcU++;
                                else if (rarRC == "Rare") rcR++;
                                else if (rarRC == "Starter") rcS++;
                            }
                        ZLog.W("t:reliccheck flesh=" + (fsRC != null ? fsRC.Rarity.ToString() : "null")
                            + " poolCommon=" + rcC + " poolUncommon=" + rcU + " poolRare=" + rcR + " poolStarter=" + rcS);
                    }
                    catch (Exception eRC2) { ZLog.W("t:reliccheck fail " + eRC2.GetBaseException().Message); }
                }
                if (cmd && cmdText == "t:legacy")
                {
                    // 3.3.89：核对旧档迁移结果（旧基础牌/旧 Brace/非吱咿牌/抓取袋残留 FleshStilts/重复血肉高跷）
                    try
                    {
                        var plL = DebugPlayer();
                        if (plL == null || plL.Deck == null) ZLog.W("t:legacy no player");
                        else
                        {
                            int totalL = 0, oldBasicsL = 0, oldBraceL = 0, nonZhijiL = 0;
                            int zsL = 0, zdL = 0, zbL = 0;
                            foreach (var cL in plL.Deck.Cards)
                            {
                                if (cL == null) continue;
                                totalL++;
                                string eL = cL.Id.Entry;
                                if (eL == "STRIKE_IRONCLAD" || eL == "DEFEND_IRONCLAD") oldBasicsL++;
                                else if (eL == "BRACE" && cL.Id.Category == "CARD") oldBraceL++;
                                if (eL == "ZHIJI_STRIKE") zsL++;
                                if (eL == "ZHIJI_DEFEND") zdL++;
                                if (eL == "ZHIJI_BRACE") zbL++;
                                if (!(cL is ZhijiCard)) nonZhijiL++;
                            }
                            int fleshL = 0;
                            try { foreach (var rL in plL.Relics) if (rL is FleshStilts) fleshL++; } catch { }
                            bool pbL = false, sbL = false;
                            try
                            {
                                var fsL = MegaCrit.Sts2.Core.Models.ModelDb.Relic<FleshStilts>();
                                if (fsL != null && plL.RelicGrabBag != null) pbL = plL.RelicGrabBag.Contains(fsL);
                                var rsL = plL.RunState;
                                if (fsL != null && rsL != null && rsL.SharedRelicGrabBag != null) sbL = rsL.SharedRelicGrabBag.Contains(fsL);
                            }
                            catch { }
                            ZLog.W("t:legacy total=" + totalL + " oldBasics=" + oldBasicsL + " oldBrace=" + oldBraceL
                                + " nonZhiji=" + nonZhijiL + " zhijiStrike=" + zsL + " zhijiDefend=" + zdL + " zhijiBrace=" + zbL
                                + " playerBagFlesh=" + pbL + " sharedBagFlesh=" + sbL + " fleshRelics=" + fleshL);
                        }
                    }
                    catch (Exception eL2) { ZLog.W("t:legacy fail " + eL2.GetBaseException().Message); }
                }
                if (cmd && cmdText == "t:startdeck")
                {
                    // 3.3.86：核对新局初始牌组（新档 3 张自有打击 + 3 张自有防御；旧档仍保留铁甲基础牌）
                    try
                    {
                        var plSD = DebugPlayer();
                        var sd = plSD != null && plSD.Character != null ? plSD.Character.StartingDeck : null;
                        int nSD = 0, sSD = 0, dSD = 0;
                        var sbSD = new System.Text.StringBuilder();
                        if (sd != null)
                            foreach (var c in sd)
                            {
                                if (c == null) continue;
                                nSD++;
                                sbSD.Append(c.Id.Entry).Append(' ');
                                if (c.Id.Entry == "ZHIJI_STRIKE") sSD++;
                                if (c.Id.Entry == "ZHIJI_DEFEND") dSD++;
                            }
                        ZLog.W("t:startdeck n=" + nSD + " strike=" + sSD + " defend=" + dSD + " : " + sbSD.ToString());
                    }
                    catch (Exception eSD2) { ZLog.W("t:startdeck fail " + eSD2.GetBaseException().Message); }
                }
                if (cmd && cmdText == "t:ostyname")
                {
                    // 3.3.86：玩家可见召唤物名牌——普通「血肉」、持红神之心「眷属」（Name/LogName 同一规则）。
                    try
                    {
                        var plON = DebugPlayer();
                        var oON = plON != null ? plON.Osty : null;
                        string nameON = "none", logON = "none"; bool heartON = false, vassalON = false;
                        if (oON != null)
                        {
                            try { nameON = oON.Name; } catch { nameON = "ERR"; }
                            try { logON = oON.LogName; } catch { logON = "ERR"; }
                        }
                        if (plON != null)
                        {
                            try { vassalON = ZhijiStore.Of(plON).Vassal; } catch { }
                            try { heartON = plON.Relics != null && plON.Relics.Any(r => r is RedGodHeart); } catch { }
                        }
                        ZLog.W("t:ostyname name=" + nameON + " log=" + logON + " heart=" + heartON + " vassal=" + vassalON);
                    }
                    catch (Exception eON) { ZLog.W("t:ostyname fail " + eON.GetBaseException().Message); }
                }
                if (cmd && cmdText == "t:ancientopts")
                {
                    // 3.3.86：先古事件开局选项审计——对当前事件分别调用未打补丁的
                    // GenerateInitialOptions（raw）与打过 AncientOptionsPostfix 的包装（wrapped），
                    // 统计 TOY_BOX（巨大扭蛋/玩具箱）在原始池里出现、在最终选项里被剔除。
                    try
                    {
                        MegaCrit.Sts2.Core.Models.EventModel evAO = null;
                        try
                        {
                            var tNR4 = GameAsm() != null ? GameAsm().GetType("MegaCrit.Sts2.Core.Nodes.Rooms.NEventRoom", false) : null;
                            var inst4 = tNR4 != null ? tNR4.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) : null;
                            if (inst4 != null)
                            {
                                var fEv4 = inst4.GetType().GetField("_event", BindingFlags.NonPublic | BindingFlags.Instance);
                                if (fEv4 != null) evAO = fEv4.GetValue(inst4) as MegaCrit.Sts2.Core.Models.EventModel;
                            }
                        }
                        catch { }
                        if (evAO == null) { ZLog.W("t:ancientopts none"); }
                        else
                        {
                            bool ancient = false;
                            for (var bt = evAO.GetType(); bt != null; bt = bt.BaseType)
                                if (bt.Name == "AncientEventModel" || bt.FullName == "MegaCrit.Sts2.Core.Models.AncientEventModel") { ancient = true; break; }
                            if (!ancient) ZLog.W("t:ancientopts not-ancient host=" + evAO.GetType().Name);
                            else
                            {
                                System.Reflection.MethodInfo FindM(Type ty, string nm)
                                {
                                    for (var bt = ty; bt != null; bt = bt.BaseType)
                                    {
                                        var mi = bt.GetMethod(nm, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                                        if (mi != null) return mi;
                                    }
                                    return null;
                                }
                                var mRaw = FindM(evAO.GetType(), "GenerateInitialOptions");
                                var mWrap = FindM(evAO.GetType(), "GenerateInitialOptionsWrapper");
                                int CountToy(object lst)
                                {
                                    int c = 0;
                                    var en = lst as System.Collections.IEnumerable;
                                    if (en == null) return -1;
                                    foreach (var op in en)
                                    {
                                        if (op == null) continue;
                                        try
                                        {
                                            var rel = op.GetType().GetProperty("Relic")?.GetValue(op) as MegaCrit.Sts2.Core.Models.RelicModel;
                                            if (rel != null && rel.Id.Entry == "TOY_BOX") c++;
                                        }
                                        catch { }
                                    }
                                    return c;
                                }
                                int CountOpts(object lst)
                                {
                                    int c = 0;
                                    var en = lst as System.Collections.IEnumerable;
                                    if (en == null) return -1;
                                    foreach (var op in en) if (op != null) c++;
                                    return c;
                                }
                                int rawHits = 0, wrapHits = 0, rawN = 0, wrapN = 0, rawToy = 0, wrapToy = 0, rawReal = 0, wrapReal = 0;
                                for (int i = 0; i < 40; i++)
                                {
                                    try
                                    {
                                        var r = mRaw != null ? mRaw.Invoke(evAO, null) : null;
                                        if (r != null) { rawN++; int c = CountToy(r); if (c > 0) { rawHits++; rawToy += c; } if (CountOpts(r) > 1) rawReal++; }
                                    }
                                    catch { }
                                    try
                                    {
                                        var w = mWrap != null ? mWrap.Invoke(evAO, null) : null;
                                        if (w != null) { wrapN++; int c = CountToy(w); if (c > 0) { wrapHits++; wrapToy += c; } if (CountOpts(w) > 1) wrapReal++; }
                                    }
                                    catch { }
                                }
                                ZLog.W("t:ancientopts host=" + evAO.GetType().Name + " raw=" + rawHits + "/" + rawN
                                    + " rawToy=" + rawToy + " rawReal=" + rawReal + " wrapped=" + wrapHits + "/" + wrapN
                                    + " wrappedToy=" + wrapToy + " wrappedReal=" + wrapReal);
                            }
                        }
                    }
                    catch (Exception eAO2) { ZLog.W("t:ancientopts fail " + eAO2.GetBaseException().Message); }
                }
                if (cmd && cmdText == "redheart")
                {
                    _forceRedHeartCached = true;
                    try { var plRH = DebugPlayer(); if (plRH != null) { var stRH = ZhijiStore.Of(plRH); stRH.RedHeartPending = true; } } catch { }
                    try
                    {
                        var evRH = MegaCrit.Sts2.Core.Models.ModelDb.Event<MegaCrit.Sts2.Core.Models.Events.DenseVegetation>();
                        if (evRH != null)
                        {
                            var tRH = MegaCrit.Sts2.Core.Runs.RunManager.Instance.EnterRoomDebug(MegaCrit.Sts2.Core.Rooms.RoomType.Event, MegaCrit.Sts2.Core.Map.MapPointType.Unassigned, evRH, true);
                            _ = tRH.ContinueWith(x => ZLog.W("red heart room ok=" + (x.Status == System.Threading.Tasks.TaskStatus.RanToCompletion)));
                        }
                    }
                    catch (Exception eRH) { ZLog.W("red heart open fail " + eRH.GetBaseException().Message); }
                    ZLog.W("debug: force red god heart event");
                    return;
                }
                if (cmd && (cmdText == "relic:red_god_heart" || cmdText == "relic:vassal_heart"))
                {
                    try
                    {
                        var plVH = DebugPlayer();
                        if (plVH != null) { _ = MegaCrit.Sts2.Core.Commands.RelicCmd.Obtain<RedGodHeart>(plVH); ZLog.W("debug relic red god heart"); }
                    }
                    catch (Exception eVH) { ZLog.W("debug vassal fail " + eVH.Message); }
                }
                if (cmd && cmdText == "relic:unbound_heart")
                {
                    try
                    {
                        var plUH = DebugPlayer();
                        if (plUH != null) { _ = MegaCrit.Sts2.Core.Commands.RelicCmd.Obtain<UnboundHeart>(plUH); ZLog.W("debug relic unbound heart"); }
                    }
                    catch (Exception eUH) { ZLog.W("debug unbound heart fail " + eUH.Message); }
                }
                if (cmd && cmdText == "relic:old_scythe")
                {
                    try
                    {
                        var plOS = DebugPlayer();
                        if (plOS != null) { _ = MegaCrit.Sts2.Core.Commands.RelicCmd.Obtain<OldScythe>(plOS); ZLog.W("debug relic old scythe"); }
                    }
                    catch (Exception eOS) { ZLog.W("debug old scythe fail " + eOS.Message); }
                }
                if (cmd && cmdText == "relic:reapstone")
                {
                    try
                    {
                        var plRS = DebugPlayer();
                        if (plRS != null) { _ = MegaCrit.Sts2.Core.Commands.RelicCmd.Obtain<Reapstone>(plRS); ZLog.W("debug relic reapstone"); }
                    }
                    catch (Exception eRS) { ZLog.W("debug reapstone fail " + eRS.Message); }
                }
                if (cmd && cmdText == "relic:ration_bag")
                {
                    try
                    {
                        var cmRB = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                        var csRB = cmRB != null ? cmRB.DebugOnlyGetState() : null;
                        var plRB = csRB != null && csRB.Players != null && csRB.Players.Count > 0 ? csRB.Players[0] : null;
                        if (plRB == null)
                        {
                            var rmRB = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                            var rsRB = rmRB != null ? rmRB.DebugOnlyGetState() : null;
                            plRB = rsRB != null && rsRB.Players != null && rsRB.Players.Count > 0 ? rsRB.Players[0] : null;
                        }
                        if (plRB != null) { _ = MegaCrit.Sts2.Core.Commands.RelicCmd.Obtain<RationBag>(plRB); ZLog.W("debug relic ration bag"); }
                    }
                    catch (Exception eRB2) { ZLog.W("debug ration fail " + eRB2.Message); }
                }
                if (cmd && (cmdText == "relic:war_sigil" || cmdText == "relic:guard_sigil" || cmdText == "relic:balance_sigil"))
                {
                    try
                    {
                        var cmS = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                        var csS = cmS != null ? cmS.DebugOnlyGetState() : null;
                        var plS = csS != null && csS.Players != null && csS.Players.Count > 0 ? csS.Players[0] : null;
                        if (plS != null)
                        {
                            if (cmdText == "relic:war_sigil") _ = MegaCrit.Sts2.Core.Commands.RelicCmd.Obtain<WarSigil>(plS);
                            else if (cmdText == "relic:guard_sigil") _ = MegaCrit.Sts2.Core.Commands.RelicCmd.Obtain<GuardSigil>(plS);
                            else _ = MegaCrit.Sts2.Core.Commands.RelicCmd.Obtain<BalanceSigil>(plS);
                            ZLog.W("debug relic " + cmdText);
                        }
                        else ZLog.W("debug relic: no player");
                    }
                    catch (Exception eSg) { ZLog.W("debug sigil fail " + eSg.GetBaseException().Message); }
                }
                if (cmd && cmdText == "evolve")
                {
                    try
                    {
                        var cmEV = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                        var csEV = cmEV != null ? cmEV.DebugOnlyGetState() : null;
                        var plEV = csEV != null && csEV.Players != null && csEV.Players.Count > 0 ? csEV.Players[0] : null;
                        if (plEV != null)
                        {
                            var stEV = ZhijiStore.Of(plEV);
                            stEV.Evolve(plEV);
                            Visuals.ShowOverlay(true);
                            // 3.3.77（O-31 测试台对齐）：与童年终结真实路径一致，由攻防计数决定红神形态。
                            // 此前 evolve 不写 RForm，测试会误用默认均形态池。
                            stEV.RForm = stEV.AtkCount > stEV.DefCount ? RedForm.War
                                       : (stEV.DefCount > stEV.AtkCount ? RedForm.Guard : RedForm.Balance);
                            ZLog.W("debug evolve form=" + stEV.Form + " rform=" + stEV.RForm
                                + " feast=" + stEV.Feast + " atk=" + stEV.AtkCount + " def=" + stEV.DefCount);
                        }
                    }
                    catch (Exception eEV) { ZLog.W("debug evolve fail " + eEV.GetBaseException().Message); }
                }
                if (cmd && cmdText == "normal")
                {
                    try
                    {
                        var cmNG = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                        var csNG = cmNG != null ? cmNG.DebugOnlyGetState() : null;
                        var plNG = csNG != null && csNG.Players != null && csNG.Players.Count > 0 ? csNG.Players[0] : null;
                        if (plNG != null)
                        {
                            ZhijiStore.Of(plNG).Form = ZhijiForm.Normal;
                            Visuals.ShowOverlay(false);
                            ZLog.W("debug normal form=Normal");
                        }
                    }
                    catch (Exception eNG) { ZLog.W("debug normal fail " + eNG.GetBaseException().Message); }
                }
                if (cmd && cmdText == "descallall")
                {
                    try
                    {
                        int nC = 0, bad = 0;
                        var sbA = new System.Text.StringBuilder();
                        foreach (var c in MegaCrit.Sts2.Core.Models.ModelDb.AllCards)
                        {
                            if (!(c is ZhijiCard)) continue;
                            nC++;
                            string d = null;
                            try { d = c.GetDescriptionForPile(MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand, null); } catch (Exception eD) { d = "ERR:" + eD.GetBaseException().Message; }
                            bool issue = string.IsNullOrWhiteSpace(d) || d.Contains("{") || d.Contains("NO TEXT") || d.Contains("Unimplemented") || d.StartsWith("ERR:");
                            if (issue) { bad++; if (bad <= 6) sbA.Append(c.Id.Entry).Append("=>[").Append(d).Append("] "); }
                        }
                        ZLog.W("descallall cards=" + nC + " bad=" + bad + " | " + sbA.ToString());
                    }
                    catch (Exception eDA) { ZLog.W("descallall fail " + eDA.GetBaseException().Message); }
                }
                if (cmd && cmdText == "poolsizes")
                {
                    try
                    {
                        var pool = MegaCrit.Sts2.Core.Models.ModelDb.CardPool<ZhijiCardPool>();
                        int cards = pool != null && pool.AllCards != null ? pool.AllCards.Count() : -1;
                        var rp = MegaCrit.Sts2.Core.Models.ModelDb.RelicPool<ZhijiRelicPool>();
                        int relics = rp != null && rp.AllRelics != null ? rp.AllRelics.Count() : -1;
                        int powers = MegaCrit.Sts2.Core.Models.ModelDb.AllPowers != null ? MegaCrit.Sts2.Core.Models.ModelDb.AllPowers.Count() : -1;
                        ZLog.W("poolsizes cards=" + cards + " relics=" + relics + " powers=" + powers);
                    }
                    catch (Exception ePS) { ZLog.W("poolsizes fail " + ePS.GetBaseException().Message); }
                }
                if (cmd && cmdText.StartsWith("ehp:"))
                {
                    try
                    {
                        int nE = 0; int.TryParse(cmdText.Substring(4), out nE);
                        var cmE = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                        var csE = cmE != null ? cmE.DebugOnlyGetState() : null;
                        if (csE != null && csE.Enemies != null)
                            foreach (var e in csE.Enemies)
                                if (e != null && !e.IsDead) { SetHpWithEvents(e, nE, nE); ZLog.W("debug ehp=" + nE); break; }
                    }
                    catch (Exception eE2) { ZLog.W("debug ehp fail " + eE2.Message); }
                }
                if (cmd && cmdText == "ctxcheck")
                {
                    try
                    {
                        var asmC = GameAsm();
                        foreach (var tn in new[] { "GameActionPlayerChoiceContext", "BlockingPlayerChoiceContext", "HookPlayerChoiceContext", "ThrowingPlayerChoiceContext", "BranchingPlayerChoiceContext" })
                        {
                            var tt = asmC != null ? asmC.GetType("MegaCrit.Sts2.Core.GameActions.Multiplayer." + tn, false) : null;
                            if (tt == null) { ZLog.W("ctx " + tn + " null"); continue; }
                            foreach (var c in tt.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
                            {
                                var ps = "";
                                foreach (var pp in c.GetParameters()) ps += pp.ParameterType.Name + " " + pp.Name + ",";
                                ZLog.W("ctx " + tn + " ctor(" + ps + ")");
                            }
                        }
                    }
                    catch (Exception eCtx) { ZLog.W("ctxcheck fail " + eCtx.Message); }
                }
                if (cmd && cmdText == "rescheck")
                {
                    try
                    {
                        string[] paths = new string[] {
                            "res://images/enchantments/sharp.png",
                            "res://mods/zhiji/art/summon_idle.png",
                            "res://zhiji/art/summon_idle.png",
                            "res://mods/zhiji/zhiji.json"
                        };
                        foreach (var pth in paths)
                        {
                            bool ex = false;
                            try { ex = Godot.ResourceLoader.Exists(pth, ""); } catch (Exception ee) { ZLog.W("rescheck err " + pth + " " + ee.Message); }
                            ZLog.W("rescheck " + pth + " exists=" + ex);
                        }
                        ZLog.W("rescheck exe=" + Godot.OS.GetExecutablePath());
                    }
                    catch (Exception eRC) { ZLog.W("rescheck fail " + eRC.Message); }
                }
                if (cmd && cmdText == "minions")
                {
                    try
                    {
                        var plM = DebugPlayer();
                        if (plM != null)
                        {
                            var stM = ZhijiStore.Of(plM);
                            var ostyM = plM.Osty;
                            ZLog.W("minions -> osty " + (ostyM != null ? (ostyM.CurrentHp + "/" + ostyM.MaxHp + " dead=" + ostyM.IsDead) : "none")
                                + " form=" + stM.Form + " vassal=" + stM.Vassal);
                        }
                    }
                    catch (Exception eM3) { ZLog.W("minions fail " + eM3.Message); }
                }
                if (cmd && cmdText == "animcheck")
                {
                    try
                    {
                        foreach (var pre in new[] { "kid_idle","kid_skill1","kid_defend","kid_hit","kid_dodge","red_idle","red_attack","red_defend","red_hit","red_dodge","unbound_idle","unbound_attack","unbound_defend","unbound_hit","unbound_dodge" })
                            ZLog.W("animframes " + pre + "=" + Visuals.FrameCount(pre));
                    }
                    catch (Exception eAC) { ZLog.W("animcheck fail " + eAC.Message); }
                }
                if (cmd && cmdText == "piles")
                {
                    try
                    {
                        var plP2 = DebugPlayer();
                        if (plP2 != null)
                        {
                            foreach (var pt in new[] { MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand, MegaCrit.Sts2.Core.Entities.Cards.PileType.Draw, MegaCrit.Sts2.Core.Entities.Cards.PileType.Discard, MegaCrit.Sts2.Core.Entities.Cards.PileType.Exhaust })
                            {
                                var pile = MegaCrit.Sts2.Core.Entities.Cards.CardPile.Get(pt, plP2);
                                var sbP = new System.Text.StringBuilder();
                                if (pile != null) foreach (var c in pile.Cards) if (c != null) sbP.Append(c.Id.Entry).Append(',');
                                ZLog.W("pile " + pt + ": " + sbP.ToString());
                            }
                        }
                    }
                    catch (Exception eP2) { ZLog.W("piles fail " + eP2.Message); }
                }
                if (cmd && cmdText == "hand")
                {
                    try
                    {
                        var plH2 = DebugPlayer();
                        var handH = plH2 != null ? MegaCrit.Sts2.Core.Entities.Cards.CardPile.Get(MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand, plH2) : null;
                        var sbH = new System.Text.StringBuilder();
                        if (handH != null) foreach (var c in handH.Cards) if (c != null) sbH.Append(c.Id.Entry).Append(' ');
                        ZLog.W("hand: " + sbH.ToString());
                    }
                    catch (Exception eH2) { ZLog.W("hand fail " + eH2.Message); }
                }
                if (cmd && cmdText == "relics")
                {
                    try
                    {
                        var plR = DebugPlayer();
                        if (plR != null && plR.Relics != null)
                        {
                            var sbR = new System.Text.StringBuilder();
                            foreach (var r in plR.Relics) sbR.Append(r.Id.Entry).Append(' ');
                            ZLog.W("relics: " + sbR.ToString());
                        }
                        else ZLog.W("relics: no player");
                    }
                    catch (Exception eRl) { ZLog.W("relics fail " + eRl.GetBaseException().Message); }
                }
                if (cmd && (cmdText == "inspectrelic" || cmdText.StartsWith("inspectrelic:")))
                {
                    // 3.3.68（O-34 测试台）：打开原版遗物详情页（NInspectRelicScreen），走与顶栏遗物点击相同的 Open 路径，
                    // 用于无头会话截图核对 RelicBigIcon 的本地大图/128 回退。参数可选：遗物 ID 片段（如 RED_GOD_HEART）。
                    try
                    {
                        var plIR = DebugPlayer();
                        if (plIR == null || plIR.Relics == null || plIR.Relics.Count == 0) ZLog.W("inspectrelic: no relics");
                        else
                        {
                            string wantIR = cmdText.StartsWith("inspectrelic:") ? cmdText.Substring(13).Trim().ToUpperInvariant() : "";
                            var listIR = new System.Collections.Generic.List<MegaCrit.Sts2.Core.Models.RelicModel>();
                            foreach (var rIR in plIR.Relics) listIR.Add(rIR);
                            var pickIR = listIR[listIR.Count - 1];
                            if (!string.IsNullOrEmpty(wantIR))
                                foreach (var rIR in listIR)
                                    if (rIR.Id.Entry.ToUpperInvariant().Contains(wantIR)) { pickIR = rIR; break; }
                            var ngIR = MegaCrit.Sts2.Core.Nodes.NGame.Instance;
                            if (ngIR == null) ZLog.W("inspectrelic: no NGame");
                            else
                            {
                                ngIR.GetInspectRelicScreen().Open(listIR, pickIR);
                                ZLog.W("inspectrelic opened " + pickIR.Id.Entry + " rarity=" + pickIR.Rarity + " n=" + listIR.Count);
                            }
                        }
                    }
                    catch (Exception eIR)
                    {
                        string stIR = "";
                        try { var linesIR = (eIR.GetBaseException().StackTrace ?? "").Split('\n'); if (linesIR.Length > 0) stIR = linesIR[0].Trim(); } catch { }
                        ZLog.W("inspectrelic fail " + eIR.GetBaseException().Message + (stIR.Length > 0 ? " @ " + stIR : ""));
                    }
                }
                if (cmd && cmdText == "savequit")
                {
                    // 3.3.68（O-35 测试台）：等价于暂停菜单「保存并退出」——只调用原版 ReturnToMainMenu；
                    // 存档由游戏在上一个检查点写入（战斗结束/进房时），本命令不额外写盘。
                    try
                    {
                        var ngSQ = MegaCrit.Sts2.Core.Nodes.NGame.Instance;
                        if (ngSQ == null) ZLog.W("savequit: no NGame");
                        else
                        {
                            ZLog.W("savequit: ReturnToMainMenu");
                            var tSQ = ngSQ.ReturnToMainMenu();
                            if (tSQ != null) _ = tSQ.ContinueWith(x => ZLog.W("savequit done status=" + x.Status
                                + (x.Exception != null ? (" err=" + x.Exception.GetBaseException().Message) : "")));
                        }
                    }
                    catch (Exception eSQ) { ZLog.W("savequit fail " + eSQ.GetBaseException().Message); }
                }
                if (cmd && cmdText == "t:forcesave")
                {
                    // 3.3.89（测试台）：强制写一次 current_run.save（等价于真实地图节点/事件检查点），
                    // 用于验证旧档迁移/局内标记是否真正落盘（savequit 本身只回主菜单，不保证写盘）。
                    try
                    {
                        var smFS = MegaCrit.Sts2.Core.Saves.SaveManager.Instance;
                        if (smFS == null) ZLog.W("t:forcesave: no SaveManager");
                        else
                        {
                            var tFS = smFS.SaveRun(null);
                            if (tFS == null) ZLog.W("t:forcesave: null task");
                            else _ = tFS.ContinueWith(x => ZLog.W("t:forcesave done status=" + x.Status
                                + (x.Exception != null ? (" err=" + x.Exception.GetBaseException().Message) : "")));
                            ZLog.W("t:forcesave fired");
                        }
                    }
                    catch (Exception eFS) { ZLog.W("t:forcesave fail " + eFS.GetBaseException().Message); }
                }
                if (cmd && cmdText == "enchcheck")
                {
                    try
                    {
                        var eC = MegaCrit.Sts2.Core.Models.ModelDb.Enchantment<UnboundRage>();
                        if (eC == null) ZLog.W("enchcheck: null");
                        else
                        {
                            string tC = "", dC = "";
                            try { tC = eC.Title.GetFormattedText(); } catch (Exception ex1) { tC = "ERR " + ex1.Message; }
                            try { dC = eC.DynamicDescription.GetFormattedText(); } catch (Exception ex2) { dC = "ERR " + ex2.Message; }
                            ZLog.W("enchcheck title=[" + tC + "] desc=[" + dC + "] icon=" + eC.IconPath);
                        }
                    }
                    catch (Exception eC2) { ZLog.W("enchcheck fail " + eC2.GetBaseException().Message); }
                }
                if (cmd && cmdText == "libcheck")
                {
                    try
                    {
                        foreach (var c in MegaCrit.Sts2.Core.Models.ModelDb.AllCards)
                        {
                            if (c == null) continue;
                            if (c is HungerFeast || c is ChildhoodEnd)
                                ZLog.W("libcheck " + c.Id.Entry + " show=" + c.ShouldShowInCardLibrary);
                        }
                    }
                    catch (Exception eLC) { ZLog.W("libcheck fail " + eLC.GetBaseException().Message); }
                }
                if (cmd && cmdText == "dotlist")
                {
                    try
                    {
                        var sbD = new System.Text.StringBuilder();
                        int nD = 0;
                        foreach (var c in MegaCrit.Sts2.Core.Models.ModelDb.AllCards)
                        {
                            var z = c as ZhijiCard;
                            if (z == null || !z.DotStyle) continue;
                            nD++;
                            sbD.Append(c.Id.Entry).Append(' ');
                        }
                        ZLog.W("dotlist count=" + nD + ": " + sbD.ToString());
                    }
                    catch (Exception eDL) { ZLog.W("dotlist fail " + eDL.GetBaseException().Message); }
                }
                if (cmd && cmdText.StartsWith("reap:"))
                {
                    try
                    {
                        int nR = 0;
                        if (int.TryParse(cmdText.Substring(5), out nR))
                        {
                            var plR2 = DebugPlayer();
                            if (plR2 != null) { var stR2 = ZhijiStore.Of(plR2); stR2.Reap = System.Math.Max(0, System.Math.Min(100, nR)); ZLog.W("debug reap=" + stR2.Reap); }
                        }
                    }
                    catch (Exception eR3) { ZLog.W("debug reap fail " + eR3.GetBaseException().Message); }
                }
                if (cmd && cmdText.StartsWith("popup:"))
                {
                    try { Visuals.Popup(cmdText.Substring(6), new Godot.Color(1f, 0.25f, 0.2f)); ZLog.W("debug popup"); } catch { }
                }
                if (cmd && cmdText.StartsWith("hunger:"))
                {
                    try
                    {
                        int nH = 0;
                        if (int.TryParse(cmdText.Substring(7), out nH))
                        {
                            var plH = DebugPlayer();
                            if (plH != null) { var stH = ZhijiStore.Of(plH); stH.Hunger = System.Math.Max(0, System.Math.Min(100, nH)); ZLog.W("debug hunger=" + stH.Hunger); }
                        }
                    }
                    catch (Exception eH2) { ZLog.W("debug hunger fail " + eH2.GetBaseException().Message); }
                }
                if (cmd && cmdText.StartsWith("debt:"))
                {
                    try
                    {
                        int nD = 0;
                        if (int.TryParse(cmdText.Substring(5), out nD))
                        {
                            var plD = DebugPlayer();
                            if (plD != null) { var stD = ZhijiStore.Of(plD); stD.Debt = System.Math.Max(0, nD); ZLog.W("debug debt=" + stD.Debt); }
                        }
                    }
                    catch (Exception eD2) { ZLog.W("debug debt fail " + eD2.GetBaseException().Message); }
                }
                if (cmd && cmdText == "redgod")
                {
                    try
                    {
                        var cmRG = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                        var csRG = cmRG != null ? cmRG.DebugOnlyGetState() : null;
                        var plRG = csRG != null && csRG.Players != null && csRG.Players.Count > 0 ? csRG.Players[0] : null;
                        if (plRG != null)
                        {
                            var stRG = ZhijiStore.Of(plRG);
                            stRG.Form = ZhijiForm.RedGod;
                            Visuals.ShowOverlay(true);
                            ZLog.W("debug redgod form=RedGod feast=" + stRG.Feast);
                        }
                    }
                    catch (Exception eRG) { ZLog.W("debug redgod fail " + eRG.GetBaseException().Message); }
                }
                if (cmd && cmdText.StartsWith("rform:"))
                {
                    // 3.3.59 测试台：指定红神形态（war/guard/balance）并确保处于红神形态，
                    // 用于 R1-03 三形态抽牌池的 V2 验证。
                    try
                    {
                        var plRf = DebugPlayer();
                        if (plRf != null)
                        {
                            var stRf = ZhijiStore.Of(plRf);
                            string wRf = cmdText.Substring(6).Trim();
                            if (wRf == "war") stRf.RForm = RedForm.War;
                            else if (wRf == "guard") stRf.RForm = RedForm.Guard;
                            else stRf.RForm = RedForm.Balance;
                            if (stRf.Form != ZhijiForm.RedGod)
                            {
                                stRf.Form = ZhijiForm.RedGod;
                                Visuals.ShowOverlay(true);
                            }
                            ZLog.W("debug rform=" + stRf.RForm + " form=" + stRf.Form);
                        }
                        else ZLog.W("debug rform: no player");
                    }
                    catch (Exception eRf) { ZLog.W("debug rform fail " + eRf.GetBaseException().Message); }
                }
                if (cmd && cmdText.StartsWith("shrink:"))
                {
                    // 3.3.53：给玩家挂 ShrinkPower，验证「缩小 buff 立绘是否跟随」（W4）
                    try
                    {
                        int nS = 1; int.TryParse(cmdText.Substring(7), out nS);
                        if (nS <= 0) nS = 1;
                        var plS = DebugPlayer();
                        if (plS != null && plS.Creature != null)
                        {
                            _ = MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<MegaCrit.Sts2.Core.Models.Powers.ShrinkPower>(null, plS.Creature, nS, plS.Creature, null, true);
                            float nsS = -1f;
                            try { var ncS = plS.Creature.GetCreatureNode(); if (ncS != null && Godot.GodotObject.IsInstanceValid(ncS)) nsS = ncS.Scale.X; } catch { }
                            ZLog.W("debug shrink +" + nS + " now=" + plS.Creature.GetPowerAmount<MegaCrit.Sts2.Core.Models.Powers.ShrinkPower>() + " nodeScale=" + nsS);
                        }
                    }
                    catch (Exception eSk) { ZLog.W("debug shrink fail " + eSk.GetBaseException().Message); }
                }
                if (cmd && cmdText == "scalecheck")
                {
                    try
                    {
                        var plSC = DebugPlayer();
                        float ns = -1f;
                        try { var nc = plSC != null && plSC.Creature != null ? plSC.Creature.GetCreatureNode() : null; if (nc != null && Godot.GodotObject.IsInstanceValid(nc)) ns = nc.Scale.X; } catch { }
                        ZLog.W("scalecheck creature=" + ns + " overlay=" + Visuals.OverlayScaleDebug());
                    }
                    catch (Exception eSc) { ZLog.W("scalecheck fail " + eSc.GetBaseException().Message); }
                }
                if (cmd && cmdText.StartsWith("t:setscale:"))
                {
                    // 3.3.53：直接改玩家 creature 节点缩放，验证立绘是否跟随（W4）
                    try
                    {
                        float nsS = 1f;
                        float.TryParse(cmdText.Substring(11), System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out nsS);
                        var plSS = DebugPlayer();
                        var ncSS = plSS != null && plSS.Creature != null ? plSS.Creature.GetCreatureNode() : null;
                        if (ncSS != null && Godot.GodotObject.IsInstanceValid(ncSS))
                        {
                            ncSS.Scale = new Godot.Vector2(nsS, nsS);
                            ZLog.W("debug setscale " + nsS);
                        }
                        else ZLog.W("debug setscale: no creature node");
                    }
                    catch (Exception eSS) { ZLog.W("debug setscale fail " + eSS.GetBaseException().Message); }
                }
                if (cmd && cmdText.StartsWith("vile:"))
                {
                    try
                    {
                        int nV = 0;
                        if (int.TryParse(cmdText.Substring(5), out nV) && nV != 0)
                        {
                            var plV2 = DebugPlayer();
                            if (plV2 != null && plV2.Creature != null)
                            {
                                _ = MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<VileThingPower>(null, plV2.Creature, nV, plV2.Creature, null, true);
                                ZLog.W("debug vile +" + nV + " now=" + plV2.Creature.GetPowerAmount<VileThingPower>());
                            }
                        }
                    }
                    catch (Exception eV2) { ZLog.W("debug vile fail " + eV2.GetBaseException().Message); }
                }
                if (cmd && cmdText == "cradle")
                {
                    try
                    {
                        var evT = MegaCrit.Sts2.Core.Models.ModelDb.Event<MegaCrit.Sts2.Core.Models.Events.TabletOfTruth>();
                        if (evT != null)
                        {
                            var rmC = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                            var tC = rmC.EnterRoomDebug(MegaCrit.Sts2.Core.Rooms.RoomType.Event, MegaCrit.Sts2.Core.Map.MapPointType.Unassigned, evT, true);
                            _ = tC.ContinueWith(x => ZLog.W("cradle room ok=" + (x.Status == System.Threading.Tasks.TaskStatus.RanToCompletion)
                                + (x.Exception != null ? (" err=" + x.Exception.GetBaseException().Message) : "")));
                        }
                    }
                    catch (Exception eC) { ZLog.W("cradle open fail " + eC.GetBaseException().Message); }
                }
                if (cmd && cmdText == "restroom")
                {
                    try
                    {
                        var rmR = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                        var tR = rmR.EnterRoomDebug(MegaCrit.Sts2.Core.Rooms.RoomType.RestSite);
                        _ = tR.ContinueWith(x => ZLog.W("restroom ok=" + (x.Status == System.Threading.Tasks.TaskStatus.RanToCompletion)
                            + (x.Exception != null ? (" err=" + x.Exception.GetBaseException().Message) : "")));
                    }
                    catch (Exception eR) { ZLog.W("restroom fail " + eR.GetBaseException().Message); }
                }
                if (cmd && cmdText == "openshopdot")
                {
                    try
                    {
                        var rmD2 = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                        var rsD2 = rmD2 != null ? rmD2.DebugOnlyGetState() : null;
                        var plD2 = rsD2 != null && rsD2.Players != null && rsD2.Players.Count > 0 ? rsD2.Players[0] : null;
                        if (plD2 != null) { RequestDotShop(); OpenDotShop(plD2); }
                    }
                    catch (Exception eD2) { ZLog.W("openshopdot fail " + eD2.Message); }
                }
                if (cmd && cmdText == "openshop")
                {
                    try
                    {
                        var rmOS = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                        var rsOS = rmOS != null ? rmOS.DebugOnlyGetState() : null;
                        var plOS = rsOS != null && rsOS.Players != null && rsOS.Players.Count > 0 ? rsOS.Players[0] : null;
                        if (plOS != null) OpenDotShop(plOS);
                    }
                    catch (Exception eOS) { ZLog.W("openshop fail " + eOS.Message); }
                }
                if (cmd && cmdText == "shoptest")
                {
                    // 走「地图坐标 + RoomType.Shop」正常入口进商店，便于验证玩家真实路径（W4）
                    try
                    {
                        var rmST = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                        var rsST = rmST != null ? rmST.DebugOnlyGetState() : null;
                        if (rsST == null) { ZLog.W("shoptest no run state"); }
                        else
                        {
                            var coordST = rsST.CurrentMapCoord.HasValue ? rsST.CurrentMapCoord.Value : new MegaCrit.Sts2.Core.Map.MapCoord(0, 0);
                            ZLog.W("shoptest coord=" + coordST);
                            var tST = rmST.EnterMapCoordDebug(coordST, MegaCrit.Sts2.Core.Rooms.RoomType.Shop,
                                MegaCrit.Sts2.Core.Map.MapPointType.Shop, (MegaCrit.Sts2.Core.Models.AbstractModel)null, true);
                            _ = tST.ContinueWith(x => ZLog.W("shoptest ok=" + (x.Status == System.Threading.Tasks.TaskStatus.RanToCompletion)
                                + (x.Exception != null ? (" err=" + x.Exception.GetBaseException().Message) : "")));
                        }
                    }
                    catch (Exception eST) { ZLog.W("shoptest fail " + eST.GetBaseException().Message); }
                }
                if (cmd && cmdText == "state")
                {
                    try
                    {
                        var cmS = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                        var csS = cmS != null ? cmS.DebugOnlyGetState() : null;
                        var plS = csS != null && csS.Players != null && csS.Players.Count > 0 ? csS.Players[0] : null;
                        if (plS != null)
                        {
                            var stS = ZhijiStore.Of(plS);
                            int bl = 0; int hp = 0;
                            try { if (csS.Enemies != null) foreach (var e in csS.Enemies) if (e != null && !e.IsDead) { bl = e.GetPowerAmount<BleedPower>(); hp = e.CurrentHp; break; } } catch { }
                            bool relic = false; try { relic = plS.Relics != null && plS.Relics.Any(r => r is GoldenShroud); } catch { }
                            string ostyS = "-";
                            try { if (plS.Osty != null) ostyS = plS.Osty.CurrentHp + "/" + plS.Osty.MaxHp; } catch { }
                            ZLog.W("state form=" + stS.Form + " goldShroud=" + stS.GoldShroud + " relic=" + relic
                                + " hunger=" + stS.Hunger + " pulse=" + stS.Pulse + " feast=" + stS.Feast
                                + " stand=" + stS.Stand + " atk=" + stS.AtkCount + " def=" + stS.DefCount
                                + " php=" + (plS.Creature != null ? (plS.Creature.CurrentHp + "/" + plS.Creature.MaxHp) : "-")
                                + " block=" + (plS.Creature != null ? plS.Creature.Block.ToString() : "-")
                                + " energy=" + (plS.PlayerCombatState != null ? plS.PlayerCombatState.Energy.ToString() : "-")
                                + " debt=" + stS.Debt + " reap=" + stS.Reap
                                + " | enemy bleed=" + bl + " hp=" + hp
                                + " osty=" + ostyS);
                        }
                    }
                    catch (Exception eS) { ZLog.W("state fail " + eS.Message); }
                }
                if (cmd && cmdText == "powers")
                {
                    // 3.3.59 测试台：列出玩家/敌人当前全部 Power 与层数，便于 V2 核对
                    // BloodThirst（Deepen）、VileThing、BleedCap、DodgeChance 等。
                    try
                    {
                        var cmPw = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                        var csPw = cmPw != null ? cmPw.DebugOnlyGetState() : null;
                        if (csPw != null)
                        {
                            var sbPw = new System.Text.StringBuilder();
                            if (csPw.Players != null)
                                foreach (var pPw in csPw.Players)
                                {
                                    if (pPw == null) continue;
                                    var stPw = ZhijiStore.Of(pPw);
                                    sbPw.Append("player[" + (pPw.Character != null ? pPw.Character.Id.Entry : "?") + "]"
                                        + " form=" + stPw.Form + " rform=" + stPw.RForm + " hunger=" + stPw.Hunger
                                        + " pulse=" + stPw.Pulse + " feast=" + stPw.Feast + " reap=" + stPw.Reap
                                        + " satedTurn=" + stPw.SatedTurn + " :");
                                    if (pPw.Creature != null && pPw.Creature.Powers != null)
                                        foreach (var pw in pPw.Creature.Powers)
                                            if (pw != null) sbPw.Append(' ').Append(pw.Id.Entry).Append('=').Append(pw.Amount);
                                    sbPw.Append(" || ");
                                }
                            if (csPw.Enemies != null)
                                foreach (var ePw in csPw.Enemies)
                                {
                                    if (ePw == null || ePw.IsDead) continue;
                                    sbPw.Append("enemy[" + ePw.Name + "] hp=" + ePw.CurrentHp + "/" + ePw.MaxHp + " :");
                                    if (ePw.Powers != null)
                                        foreach (var pw in ePw.Powers)
                                            if (pw != null) sbPw.Append(' ').Append(pw.Id.Entry).Append('=').Append(pw.Amount);
                                    sbPw.Append(" || ");
                                }
                            ZLog.W("powers " + sbPw.ToString());
                        }
                    }
                    catch (Exception ePw) { ZLog.W("powers fail " + ePw.GetBaseException().Message); }
                }
                if (cmd && cmdText.StartsWith("deckadd:"))
                {
                    try
                    {
                        string wantDA = cmdText.Substring(8).Trim().ToUpperInvariant();
                        var rmDA = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                        var rsDA = rmDA != null ? rmDA.DebugOnlyGetState() : null;
                        var plDA = rsDA != null && rsDA.Players != null && rsDA.Players.Count > 0 ? rsDA.Players[0] : null;
                        MegaCrit.Sts2.Core.Models.CardModel protoDA = null;
                        foreach (var c in MegaCrit.Sts2.Core.Models.ModelDb.AllCards) if (c != null && c.Id.Entry == wantDA) { protoDA = c; break; }
                        if (plDA == null || protoDA == null) ZLog.W("deckadd: missing " + wantDA);
                        else
                        {
                            var instDA = rsDA.CreateCard(protoDA, plDA);
                            var tDA = MegaCrit.Sts2.Core.Commands.CardPileCmd.Add(instDA,
                                MegaCrit.Sts2.Core.Entities.Cards.PileType.Deck,
                                MegaCrit.Sts2.Core.Entities.Cards.CardPilePosition.Bottom, null, false);
                            _ = tDA.ContinueWith(x => ZLog.W("deckadd " + wantDA + " ok=" + (x.Status == System.Threading.Tasks.TaskStatus.RanToCompletion) + (x.Exception != null ? (" err=" + x.Exception.GetBaseException().Message) : "")));
                        }
                    }
                    catch (Exception eDA) { ZLog.W("deckadd fail " + eDA.Message); }
                }
                if (cmd && (cmdText == "rewardtest" || cmdText.StartsWith("rewardtest:")))
                {
                    try
                    {
                        var rmRT = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                        var rsRT = rmRT != null ? rmRT.DebugOnlyGetState() : null;
                        var plRT = rsRT != null && rsRT.Players != null && rsRT.Players.Count > 0 ? rsRT.Players[0] : null;
                        if (plRT != null)
                        {
                            var poolsRT = new System.Collections.Generic.List<MegaCrit.Sts2.Core.Models.CardPoolModel>();
                            try { poolsRT.Add(plRT.Character.CardPool); } catch { }
                            var optsRT = MegaCrit.Sts2.Core.Runs.CardCreationOptions.ForNonCombatWithDefaultOdds(poolsRT);
                            int timesRT = 1;
                            if (cmdText.StartsWith("rewardtest:")) int.TryParse(cmdText.Substring(11), out timesRT);
                            if (timesRT < 1) timesRT = 1;
                            if (timesRT > 20) timesRT = 20;
                            for (int itRT = 0; itRT < timesRT; itRT++)
                            {
                                var resRT = MegaCrit.Sts2.Core.Factories.CardFactory.CreateForReward(plRT, 3, optsRT);
                                var sbRT = new System.Text.StringBuilder();
                                foreach (var rRT in resRT) sbRT.Append(rRT.Card.Id.Entry + " ");
                                ZLog.W("rewardtest[" + itRT + "]: " + sbRT.ToString());
                            }
                        }
                    }
                    catch (Exception eRT) { ZLog.W("rewardtest fail " + eRT.GetBaseException().Message); }
                }
                if (cmd && cmdText == "filter")
                {
                    try
                    {
                        var rmF = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                        var rsF = rmF != null ? rmF.DebugOnlyGetState() : null;
                        var usF = rsF != null ? rsF.UnlockState : MegaCrit.Sts2.Core.Unlocks.UnlockState.all;
                        var poolF = MegaCrit.Sts2.Core.Models.ModelDb.CardPool<ZhijiCardPool>();
                        var mF = typeof(ZhijiCardPool).GetMethod("FilterThroughEpochs", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
                        if (mF != null && poolF != null)
                        {
                            var res = mF.Invoke(poolF, new object[] { usF, poolF.AllCards }) as System.Collections.Generic.IEnumerable<MegaCrit.Sts2.Core.Models.CardModel>;
                            var sbF = new System.Text.StringBuilder(); int nF = 0;
                            if (res != null) foreach (var c in res) { nF++; sbF.Append(c.Id.Entry + " "); }
                            ZLog.W("filtered(" + nF + "): " + sbF.ToString());
                        }
                        else ZLog.W("filter: method/pool not found");
                    }
                    catch (Exception eF2) { ZLog.W("filter fail " + eF2.Message); }
                }
                if (cmd && cmdText == "pool")
                {
                    try
                    {
                        var sbP = new System.Text.StringBuilder();
                        int nP = 0;
                        foreach (var c in MegaCrit.Sts2.Core.Models.ModelDb.AllCards)
                        {
                            if (!(c is ZhijiCard)) continue;
                            nP++;
                            sbP.Append(c.Id.Entry + "(" + c.Rarity + "," + c.Type + ") ");
                        }
                        ZLog.W("pool cards=" + nP + ": " + sbP.ToString());
                    }
                    catch (Exception eP) { ZLog.W("pool fail " + eP.Message); }
                }
                if (cmd && cmdText.StartsWith("give:"))
                {
                    try
                    {
                        string wantG = cmdText.Substring(5).Trim().ToUpperInvariant();
                        var cmG = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                        var csG = cmG != null ? cmG.DebugOnlyGetState() : null;
                        if (csG != null && csG.Players != null && csG.Players.Count > 0)
                        {
                            var plG = csG.Players[0];
                            MegaCrit.Sts2.Core.Models.CardModel proto = null;
                            foreach (var c in MegaCrit.Sts2.Core.Models.ModelDb.AllCards) { if (c != null && c.Id.Entry == wantG) { proto = c; break; } }
                            if (proto == null) ZLog.W("debug give: no model " + wantG);
                            else
                            {
                                var instG = csG.CreateCard(proto, plG);
                                var tG = MegaCrit.Sts2.Core.Commands.CardPileCmd.Add(instG, MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand,
                                    MegaCrit.Sts2.Core.Entities.Cards.CardPilePosition.Top, null, false);
                                _ = tG.ContinueWith(x => ZLog.W("debug give " + wantG + " ok=" + (x.Status == System.Threading.Tasks.TaskStatus.RanToCompletion) + (x.Exception != null ? (" err=" + x.Exception.GetBaseException().Message) : "")));
                            }
                        }
                    }
                    catch (Exception eG2) { ZLog.W("debug give fail " + eG2.Message); }
                }
                if (cmd && cmdText.StartsWith("energy:"))
                {
                    // 3.3.60 测试台：设置当前能量（用于单回合连续打多张新卡/升级卡验证）
                    try
                    {
                        int nEn = 0;
                        int.TryParse(cmdText.Substring(7).Trim(), out nEn);
                        var cmEn = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                        var csEn = cmEn != null ? cmEn.DebugOnlyGetState() : null;
                        var plEn = csEn != null && csEn.Players != null && csEn.Players.Count > 0 ? csEn.Players[0] : null;
                        if (plEn != null && plEn.PlayerCombatState != null)
                        {
                            plEn.PlayerCombatState.Energy = System.Math.Max(0, System.Math.Min(99, nEn));
                            ZLog.W("debug energy=" + plEn.PlayerCombatState.Energy);
                        }
                        else ZLog.W("debug energy: no player");
                    }
                    catch (Exception eEn) { ZLog.W("debug energy fail " + eEn.GetBaseException().Message); }
                }
                if (cmd && cmdText.StartsWith("playself:"))
                {
                    // 3.3.60 测试台：把手牌中的牌以"自己"为目标打出（验证双用牌辅助分支/IsSelfPlay/CountUse）
                    try
                    {
                        string wantPS = cmdText.Substring(9).Trim().ToUpperInvariant();
                        var cmPS = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                        var csPS = cmPS != null ? cmPS.DebugOnlyGetState() : null;
                        var plPS = csPS != null && csPS.Players != null && csPS.Players.Count > 0 ? csPS.Players[0] : null;
                        if (plPS == null || plPS.Creature == null) ZLog.W("playself: no player");
                        else
                        {
                            var handPS = MegaCrit.Sts2.Core.Entities.Cards.CardPile.Get(MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand, plPS);
                            MegaCrit.Sts2.Core.Models.CardModel cardPS = null;
                            if (handPS != null && handPS.Cards != null)
                                foreach (var cc in handPS.Cards) { if (cc != null && cc.Id.Entry == wantPS) { cardPS = cc; break; } }
                            if (cardPS == null) ZLog.W("playself: " + wantPS + " not in hand");
                            else
                            {
                                bool okPS = cardPS.TryManualPlay(plPS.Creature);
                                ZLog.W("debug playself " + wantPS + " -> " + okPS);
                            }
                        }
                    }
                    catch (Exception ePS) { ZLog.W("debug playself fail " + ePS.GetBaseException().Message); }
                }
                if (cmd && cmdText.StartsWith("descall:"))
                {
                    try
                    {
                        string wantD = cmdText.Substring(8).Trim().ToUpperInvariant();
                        var cmD = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                        var csD = cmD != null ? cmD.DebugOnlyGetState() : null;
                        var plD = csD != null && csD.Players != null && csD.Players.Count > 0 ? csD.Players[0] : null;
                        var handD = plD != null ? MegaCrit.Sts2.Core.Entities.Cards.CardPile.Get(MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand, plD) : null;
                        MegaCrit.Sts2.Core.Models.CardModel cardD = null;
                        if (handD != null && handD.Cards != null)
                            foreach (var c in handD.Cards) { if (c != null && c.Id.Entry == wantD) { cardD = c; break; } }
                        if (cardD == null) ZLog.W("descall: not in hand");
                        else ZLog.W("descall " + wantD + " => " + cardD.GetDescriptionForPile(MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand, null));
                    }
                    catch (Exception eD2) { ZLog.W("descall fail " + eD2.Message); }
                }
                if (cmd && cmdText.StartsWith("desc:"))
                {
                    try
                    {
                        string wantD = cmdText.Substring(5).Trim().ToUpperInvariant();
                        var cmD = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                        var csD = cmD != null ? cmD.DebugOnlyGetState() : null;
                        if (csD != null && csD.Players != null && csD.Players.Count > 0)
                        {
                            var plD = csD.Players[0];
                            var pilesD = new[] { MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand, MegaCrit.Sts2.Core.Entities.Cards.PileType.Draw, MegaCrit.Sts2.Core.Entities.Cards.PileType.Discard };
                            foreach (var ptD in pilesD)
                            {
                                var pileD = MegaCrit.Sts2.Core.Entities.Cards.CardPile.Get(ptD, plD);
                                if (pileD == null || pileD.Cards == null) continue;
                                foreach (var cD in pileD.Cards)
                                {
                                    if (cD == null || cD.Id.Entry != wantD) continue;
                                    var keysD = string.Join(",", cD.DynamicVars.Keys);
                                    var txtD = "";
                                    try { txtD = cD.GetDescriptionForPile(MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand); } catch (Exception eD) { txtD = "DESC FAIL " + eD.Message; }
                                    ZLog.W("desc " + wantD + " up=" + cD.IsUpgraded + " vars=[" + keysD + "] text=" + txtD.Replace("\n", " / "));
                                    return;
                                }
                            }
                            // 3.3.64（测试台）：三堆都没找到时回退到模型原型，保证 desc:<ID> 在任何牌堆状态下都能审计文案。
                            try
                            {
                                foreach (var pD in MegaCrit.Sts2.Core.Models.ModelDb.AllCards)
                                {
                                    if (pD == null || pD.Id.Entry != wantD) continue;
                                    var keysP = string.Join(",", pD.DynamicVars.Keys);
                                    var txtP = "";
                                    try { txtP = pD.GetDescriptionForPile(MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand); } catch (Exception eDP) { txtP = "DESC FAIL " + eDP.Message; }
                                    ZLog.W("desc " + wantD + " up=" + pD.IsUpgraded + " proto=True vars=[" + keysP + "] text=" + txtP.Replace("\n", " / "));
                                    return;
                                }
                            }
                            catch { }
                            ZLog.W("desc " + wantD + " not found");
                        }
                    }
                    catch (Exception eD2) { ZLog.W("desc fail " + eD2.Message); }
                }
                if (cmd && (cmdText == "tipsall" || cmdText.StartsWith("tips:")))
                {
                    // 3.3.60 测试台：列出卡牌 ExtraHoverTips（R2-06 机制词条悬停窗的数据源）
                    try
                    {
                        string wantT = cmdText.StartsWith("tips:") ? cmdText.Substring(5).Trim().ToUpperInvariant() : null;
                        int nT = 0, withT = 0, entriesT = 0;
                        var sbT = new System.Text.StringBuilder();
                        var piT = typeof(MegaCrit.Sts2.Core.Models.CardModel).GetProperty("ExtraHoverTips",
                            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                        foreach (var mT in MegaCrit.Sts2.Core.Models.ModelDb.AllCards)
                        {
                            if (mT == null || !(mT is ZhijiCard)) continue;
                            if (wantT != null && mT.Id.Entry != wantT) continue;
                            nT++;
                            System.Collections.IEnumerable tipsT = null;
                            try { tipsT = piT != null ? piT.GetValue(mT) as System.Collections.IEnumerable : null; }
                            catch (Exception eTip) { sbT.Append(mT.Id.Entry).Append("=ERR(").Append(eTip.GetBaseException().Message).Append(") "); continue; }
                            int cT = 0;
                            if (tipsT != null)
                                foreach (var tp in tipsT)
                                {
                                    if (tp == null) continue;
                                    cT++;
                                    if (wantT != null)
                                    {
                                        try
                                        {
                                            var tt = tp.GetType();
                                            var titleT = tt.GetProperty("Title")?.GetValue(tp) as string;
                                            var descT = tt.GetProperty("Description")?.GetValue(tp) as string;
                                            sbT.Append("[tip title=").Append((titleT ?? "null").Replace("\n", " / "))
                                                .Append(" text=").Append((descT ?? "null").Replace("\n", " / ")).Append("] ");
                                        }
                                        catch { }
                                    }
                                }
                            if (cT > 0) { withT++; entriesT += cT; }
                            else if (wantT != null) sbT.Append("(no tips)");
                        }
                        ZLog.W("tips " + (wantT ?? "all") + " cards=" + nT + " withTips=" + withT + " entries=" + entriesT + " | " + sbT.ToString());
                    }
                    catch (Exception eTips) { ZLog.W("tips fail " + eTips.GetBaseException().Message); }
                }
                if (cmd && cmdText.StartsWith("upgrade:"))
                {
                    try
                    {
                        string wantU = cmdText.Substring(8).Trim().ToUpperInvariant();
                        var cmU = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                        var csU = cmU != null ? cmU.DebugOnlyGetState() : null;
                        int n = 0;
                        if (csU != null && csU.Players != null && csU.Players.Count > 0)
                        {
                            var plU = csU.Players[0];
                            var allPiles = new[] { MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand, MegaCrit.Sts2.Core.Entities.Cards.PileType.Draw, MegaCrit.Sts2.Core.Entities.Cards.PileType.Discard, MegaCrit.Sts2.Core.Entities.Cards.PileType.Exhaust };
                            foreach (var pt in allPiles)
                            {
                                var pile = MegaCrit.Sts2.Core.Entities.Cards.CardPile.Get(pt, plU);
                                if (pile == null || pile.Cards == null) continue;
                                foreach (var c in pile.Cards)
                                {
                                    if (c == null || c.Id.Entry != wantU || c.IsUpgraded) continue;
                                    c.UpgradeInternal();
                                    try { c.FinalizeUpgradeInternal(); } catch { }
                                    n++;
                                }
                            }
                        }
                        ZLog.W("debug upgrade " + wantU + " -> " + n);
                    }
                    catch (Exception eU) { ZLog.W("debug upgrade fail " + eU.Message); }
                }
                if (cmd && cmdText.StartsWith("play:"))
                {
                    try
                    {
                        string want = cmdText.Substring(5).Trim().ToUpperInvariant();
                        var cmP = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                        var csP = cmP != null ? cmP.DebugOnlyGetState() : null;
                        if (csP != null && csP.Players != null && csP.Players.Count > 0)
                        {
                            var plP = csP.Players[0];
                            var handP = MegaCrit.Sts2.Core.Entities.Cards.CardPile.Get(MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand, plP);
                            MegaCrit.Sts2.Core.Models.CardModel cardP = null;
                            if (handP != null && handP.Cards != null)
                                foreach (var cc in handP.Cards) { if (cc != null && cc.Id.Entry == want) { cardP = cc; break; } }
                            if (cardP == null) ZLog.W("debug play: " + want + " not in hand");
                            else
                            {
                                MegaCrit.Sts2.Core.Entities.Creatures.Creature tp = null;
                                if (cardP.TargetType != MegaCrit.Sts2.Core.Entities.Cards.TargetType.Self
                                    && cardP.TargetType != MegaCrit.Sts2.Core.Entities.Cards.TargetType.AllEnemies
                                    && cardP.TargetType != MegaCrit.Sts2.Core.Entities.Cards.TargetType.AllAllies
                                    && csP.Enemies != null)
                                    foreach (var ee in csP.Enemies) { if (ee != null && !ee.IsDead) { tp = ee; break; } }
                                // 3.3.77（O-31 测试台）：出牌是异步入队（PlayCardAction 可能下一帧才执行），
                                // 仅看到 `-> True` 不代表已结算。这里先武装 TracePlay；吱咿牌在自己的
                                // `Sync(ctx)`（OnPlay 末尾）输出 `cpldone <ID> ...`，V3 脚本以此为准。
                                ZhijiPowers.TracePlay = cardP is ZhijiCard;
                                bool okp = cardP.TryManualPlay(tp);
                                if (!okp)
                                {
                                    // 少数群体牌需要空目标或首个敌人，兜底再试一次
                                    MegaCrit.Sts2.Core.Entities.Creatures.Creature alt = null;
                                    if (tp == null && csP.Enemies != null)
                                        foreach (var ee in csP.Enemies) { if (ee != null && !ee.IsDead) { alt = ee; break; } }
                                    if (alt != null) okp = cardP.TryManualPlay(alt);
                                }
                                if (!okp) ZhijiPowers.TracePlay = false;
                                ZLog.W("debug play " + want + " -> " + okp);
                            }
                        }
                    }
                    catch (Exception eP2) { ZLog.W("debug play fail " + eP2.Message); }
                }
                if (cmd && cmdText.StartsWith("cast"))
                {
                    try
                    {
                        var cmC = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                        var csC = cmC != null ? cmC.DebugOnlyGetState() : null;
                        if (csC != null && csC.Players != null && csC.Players.Count > 0)
                        {
                            var plC = csC.Players[0];
                            var handC = MegaCrit.Sts2.Core.Entities.Cards.CardPile.Get(MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand, plC);
                            MegaCrit.Sts2.Core.Models.CardModel cardC = null;
                            if (handC != null && handC.Cards != null)
                                foreach (var cc in handC.Cards) { if (cc != null && cc.Id.Entry == "HARVEST") { cardC = cc; break; } }
                            MegaCrit.Sts2.Core.Entities.Creatures.Creature foe = null;
                            if (csC.Enemies != null)
                                foreach (var ee in csC.Enemies) { if (ee != null && !ee.IsDead) { foe = ee; break; } }
                            if (cardC == null) ZLog.W("debug cast: no harvest in hand");
                            else if (foe == null) ZLog.W("debug cast: no enemy");
                            else
                            {
                                bool okc = cardC.TryManualPlay(foe);
                                ZLog.W("debug cast harvest -> " + okc);
                            }
                        }
                    }
                    catch (Exception eC) { ZLog.W("debug cast fail " + eC.Message); }
                }
                if (cmd && cmdText == "act")
                {
                    // 危险：直接 EnterNextAct 会在远古事件里触发原生崩溃，已禁用
                    ZLog.W("debug: act command disabled (unsafe)");
                }
                if (cmd && cmdText.StartsWith("t:ev:"))
                {
                    // 进入指定事件宿主（不设置任何 force 标志），用于模拟"自然进入"的事件
                    try
                    {
                        string evName = cmdText.Substring(5).Trim();
                        var asmEv = GameAsm();
                        var evT = FindGameTypeCI(evName);
                        if (evT == null) { ZLog.W("t:ev type not found: " + evName); }
                        else
                        {
                            var rmEv = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                            var rsEv = rmEv != null ? rmEv.DebugOnlyGetState() : null;
                            if (rsEv == null) { ZLog.W("t:ev no run state"); }
                            else
                            {
                                var coordEv = rsEv.CurrentMapCoord.HasValue ? rsEv.CurrentMapCoord.Value : new MegaCrit.Sts2.Core.Map.MapCoord(0, 0);
                                var tEv = rmEv.EnterMapCoordDebug(coordEv, MegaCrit.Sts2.Core.Rooms.RoomType.Event,
                                    MegaCrit.Sts2.Core.Map.MapPointType.Unassigned, (MegaCrit.Sts2.Core.Models.AbstractModel)null, true);
                                ZLog.W("t:ev " + evName + " (no model) fired");
                                _ = tEv;
                            }
                        }
                    }
                    catch (Exception eEv) { ZLog.W("t:ev fail " + eEv.GetBaseException().Message); }
                }
                if (cmd && cmdText.StartsWith("t:evm:"))
                {
                    // t:evm:<EventTypeName> —— 带模型进入事件房（真正的"自然宿主"）
                    try
                    {
                        string evName = cmdText.Substring(6).Trim();
                        var asmEv2 = GameAsm();
                        var evT2 = FindGameTypeCI(evName);
                        if (evT2 == null) { ZLog.W("t:evm type not found: " + evName); }
                        else
                        {
                            var rmEv2 = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                            var rsEv2 = rmEv2 != null ? rmEv2.DebugOnlyGetState() : null;
                            if (rsEv2 == null) { ZLog.W("t:evm no run state"); }
                            else
                            {
                                var modelEv = MegaCrit.Sts2.Core.Models.ModelDb.GetByIdOrNull<MegaCrit.Sts2.Core.Models.EventModel>(
                                    MegaCrit.Sts2.Core.Models.ModelDb.GetId(evT2));
                                if (modelEv == null) { ZLog.W("t:evm model null"); }
                                else
                                {
                                    var coordEv2 = rsEv2.CurrentMapCoord.HasValue ? rsEv2.CurrentMapCoord.Value : new MegaCrit.Sts2.Core.Map.MapCoord(0, 0);
                                    var tEv2 = rmEv2.EnterMapCoordDebug(coordEv2, MegaCrit.Sts2.Core.Rooms.RoomType.Event,
                                        MegaCrit.Sts2.Core.Map.MapPointType.Unassigned, modelEv, true);
                                    _ = tEv2.ContinueWith(x => ZLog.W("t:evm " + evName + " ok=" + (x.Status == System.Threading.Tasks.TaskStatus.RanToCompletion)));
                                }
                            }
                        }
                    }
                    catch (Exception eEv2) { ZLog.W("t:evm fail " + eEv2.GetBaseException().Message); }
                }
                if (cmd && (cmdText == "t:contract" || cmdText.StartsWith("t:contract:")))
                {
                    // 3.3.109（饥约）测试台：t:contract / t:contract:<0-5> / t:contract:unlock:<0-5|reset>。
                    // 只读写 ZhijiPrefs（跨局选择/解锁）；当前局快照在 FleshStilts.ZhijiContract，下局生效。
                    try
                    {
                        ZhijiPrefs.Load();
                        var plC = DebugPlayer();
                        var argC = cmdText == "t:contract" ? "" : cmdText.Substring("t:contract:".Length).Trim().ToLowerInvariant();
                        if (argC.Length == 0) { ZLog.W("t:contract " + ZhijiContract.StateLine(plC)); }
                        else if (argC.StartsWith("apply:"))
                        {
                            // 测试台：在当前局模拟“新局快照”（写 FleshStilts.ZhijiContract + 1 级金币/5 级药水栏），
                            // 让 V2 在既有进行中存档里逐级验证；真实新局路径由 RunSetUpPostfix 执行（V3 鼠标选级复验）。
                            int al = 0; int.TryParse(argC.Substring(6).Trim(), out al);
                            al = ZhijiContract.Clamp(al);
                            if (plC == null) ZLog.W("t:contract apply no player");
                            else
                            {
                                bool relicOkA = ZhijiContract.Snapshot(plC, al);
                                int goldBeforeA = plC.Gold;
                                if (ZhijiContract.ThinMeal(al) && plC.Gold > ZhijiContract.ThinMealGold) plC.Gold = ZhijiContract.ThinMealGold;
                                int potBeforeA = plC.MaxPotionCount;
                                int potTargetA = ZhijiContract.PotionSlotsAfter(al, potBeforeA);
                                if (potTargetA < potBeforeA) plC.SubtractFromMaxPotionCount(potBeforeA - potTargetA);
                                ZLog.W("t:contract applied level=" + al + " relic=" + (relicOkA ? "ok" : "MISSING")
                                    + " gold=" + goldBeforeA + "->" + plC.Gold + " potionSlots=" + potBeforeA + "->" + plC.MaxPotionCount);
                            }
                        }
                        else if (argC.StartsWith("unlock:"))
                        {
                            var uv = argC.Substring(7).Trim();
                            if (uv == "reset")
                            {
                                ZhijiPrefs.ContractUnlocked = ZhijiContract.DefaultUnlocked;
                                if (ZhijiPrefs.ContractLevel > ZhijiPrefs.ContractUnlocked) ZhijiPrefs.ContractLevel = ZhijiPrefs.ContractUnlocked;
                                ZhijiPrefs.Save();
                                ZLog.W("t:contract unlock reset unlocked=" + ZhijiPrefs.ContractUnlocked + " select=" + ZhijiPrefs.ContractLevel);
                            }
                            else
                            {
                                int ul = 0; int.TryParse(uv, out ul);
                                ZhijiPrefs.ContractUnlocked = ul <= 1 ? 1 : (ul >= 5 ? 5 : ul);
                                if (ZhijiPrefs.ContractLevel > ZhijiPrefs.ContractUnlocked) ZhijiPrefs.ContractLevel = ZhijiPrefs.ContractUnlocked;
                                ZhijiPrefs.Save();
                                ZLog.W("t:contract unlock unlocked=" + ZhijiPrefs.ContractUnlocked + " select=" + ZhijiPrefs.ContractLevel);
                            }
                            try { CharPatches.RefreshAnimToggle(); } catch { }
                        }
                        else
                        {
                            int lvC = 0; int.TryParse(argC, out lvC);
                            lvC = ZhijiContract.Clamp(lvC);
                            if (lvC > ZhijiPrefs.ContractUnlocked)
                            {
                                ZLog.W("t:contract select rejected lv=" + lvC + " unlocked=" + ZhijiPrefs.ContractUnlocked);
                            }
                            else
                            {
                                ZhijiPrefs.ContractLevel = lvC;
                                ZhijiPrefs.Save();
                                ZLog.W("t:contract select=" + ZhijiPrefs.ContractLevel + " label=" + ZhijiContract.LabelOf(ZhijiPrefs.ContractLevel));
                                try { CharPatches.RefreshAnimToggle(); } catch { }
                            }
                        }
                        ZLog.W("t:contract " + ZhijiContract.StateLine(plC));
                    }
                    catch (Exception eCt) { ZLog.W("t:contract fail " + eCt.GetBaseException().Message); }
                }
                if (cmd && cmdText.StartsWith("t:anim:"))
                {
                    // 3.3.93：三态 开(1)/2x(2)/关(0)，与设置界面、选人页开关共用同一入口。
                    var arg = cmdText.Substring(7).Trim().ToLowerInvariant();
                    try { ZhijiPrefs.Load(); } catch { }
                    if (arg == "0" || arg == "off" || arg == "关") ZhijiSettingsBridge.ApplyMode(0, "debug");
                    else if (arg == "2" || arg == "2x" || arg == "speed2") ZhijiSettingsBridge.ApplyMode(2, "debug");
                    else if (arg == "1" || arg == "on" || arg == "开" || arg == "speed1") ZhijiSettingsBridge.ApplyMode(1, "debug");
                    else if (arg.Length > 0 && arg != "status" && arg != "state") ZLog.W("t:anim unknown arg=" + arg);
                    ZLog.W("t:anim " + ZhijiSettingsBridge.ModeStateLine() + " " + ZhijiSettingsBridge.StatusLine());
                }
                if (cmd && cmdText.StartsWith("t:motion:"))
                {
                    // 3.3.94：角色动态三态 完整(0)/精简(1)/关闭(2)，与 Jmc 设置、选人页按钮共用同一入口。
                    var argM = cmdText.Substring(9).Trim().ToLowerInvariant();
                    try { ZhijiPrefs.Load(); } catch { }
                    if (argM == "0" || argM == "full" || argM == "完整" || argM == "on") ZhijiSettingsBridge.ApplyMotionMode(0, "debug");
                    else if (argM == "1" || argM == "reduced" || argM == "reduce" || argM == "精简") ZhijiSettingsBridge.ApplyMotionMode(1, "debug");
                    else if (argM == "2" || argM == "off" || argM == "关闭" || argM == "关") ZhijiSettingsBridge.ApplyMotionMode(2, "debug");
                    else if (argM.Length > 0 && argM != "status" && argM != "state") ZLog.W("t:motion unknown arg=" + argM);
                    ZLog.W("t:motion " + ZhijiSettingsBridge.MotionStateLine() + " plan=" + Visuals.MotionPlan(ZhijiPrefs.MotionMode)
                        + " " + ZhijiSettingsBridge.StatusLine());
                }
                if (cmd && cmdText == "t:motion")
                {
                    try { ZhijiPrefs.Load(); } catch { }
                    ZLog.W("t:motion " + ZhijiSettingsBridge.MotionStateLine() + " plan=" + Visuals.MotionPlan(ZhijiPrefs.MotionMode)
                        + " " + ZhijiSettingsBridge.StatusLine());
                }
                if (cmd && cmdText.StartsWith("t:fx:"))
                {
                    // 3.3.94：角色动态行为探针——直接调动作入口，V2 用日志断言各模式真正走的时长/开关。
                    var kind = cmdText.Substring(5).Trim().ToLowerInvariant();
                    try
                    {
                        try { ZhijiPrefs.Load(); } catch { }
                        if (kind == "attack") Visuals.Attack();
                        else if (kind == "defend") Visuals.Defend();
                        else if (kind == "dodge") Visuals.Dodge();
                        else if (kind == "hit") Visuals.Hit();
                        else if (kind == "popup") Visuals.Popup("角色动态探针", new Godot.Color(1f, 0.85f, 0.3f));
                        else ZLog.W("t:fx unknown kind=" + kind);
                        ZLog.W("t:fx " + kind + " done");
                    }
                    catch (Exception eFx) { ZLog.W("t:fx fail " + eFx.GetBaseException().Message); }
                }
                if (cmd && cmdText == "t:sumbuff")
                {
                    var plSB = CurrentPlayer();
                    if (plSB == null) ZLog.W("t:sumbuff no player");
                    else RewardSummonBuff(plSB);
                }
                if (cmd && cmdText == "t:giveheart")
                {
                    try
                    {
                        var plG3 = CurrentPlayer();
                        if (plG3 == null) ZLog.W("t:giveheart no player");
                        else { _ = MegaCrit.Sts2.Core.Commands.RelicCmd.Obtain<RedGodHeart>(plG3); ZLog.W("t:giveheart granted"); }
                    }
                    catch (Exception eG3) { ZLog.W("t:giveheart fail " + eG3.GetBaseException().Message); }
                }
                if (cmd && cmdText == "t:famine")
                {
                    // 直接跑一次"幼年形态饥饿自损"（不需要等敌人回合），用于验证致死逻辑
                    try
                    {
                        var plF2 = CurrentPlayer();
                        if (plF2 == null || plF2.Creature == null) ZLog.W("t:famine no player");
                        else
                        {
                            var stF2 = ZhijiStore.Of(plF2);
                            int maxHp2 = (int)plF2.Creature.MaxHp;
                            // 3.3.109：与真实结算共用 SelfK（饥约 2 级 7%）。
                            bool pet2 = plF2.Osty != null && !plF2.Osty.IsDead && plF2.Osty.CurrentHp > 0;
                            double k2 = ZhijiContract.SelfK(ZhijiContract.LevelOf(plF2), pet2);
                            int loss2 = (int)System.Math.Ceiling(maxHp2 * (stF2.Hunger / 100.0) * k2);
                            int cap2 = (int)System.Math.Ceiling(maxHp2 * 0.08);
                            if (loss2 > cap2) loss2 = cap2;
                            decimal hpB = plF2.Creature.CurrentHp;
                            if (loss2 > 0)
                            {
                                ZhijiPatcher.BypassStand = true;
                                plF2.Creature.LoseHpInternal(loss2);
                                ZhijiPatcher.BypassStand = false;
                                if (loss2 >= hpB && !plF2.Creature.IsDead && (int)plF2.Creature.CurrentHp > 0)
                                {
                                    plF2.Creature.SetCurrentHpInternal(0);
                                    ZLog.W("t:famine LETHAL hunger=" + stF2.Hunger + " loss=" + loss2 + " hp " + hpB + " -> 0");
                                    ZhijiPatcher.EnsureDeathSettled(plF2, "famine-debug");
                                }
                                else ZLog.W("t:famine hunger=" + stF2.Hunger + " loss=" + loss2 + " hp=" + plF2.Creature.CurrentHp);
                            }
                            else ZLog.W("t:famine loss=0 hunger=" + stF2.Hunger);
                        }
                    }
                    catch (Exception eF2) { ZLog.W("t:famine fail " + eF2.GetBaseException().Message); }
                }
                if (cmd && cmdText.StartsWith("t:hurt:"))
                {
                    try
                    {
                        int nH; int.TryParse(cmdText.Substring(7).Trim(), out nH);
                        var plH = CurrentPlayer();
                        if (plH == null || plH.Creature == null) ZLog.W("t:hurt no player");
                        else
                        {
                            ZhijiPatcher.BypassStand = true;
                            plH.Creature.LoseHpInternal(nH);
                            ZhijiPatcher.BypassStand = false;
                            ZLog.W("t:hurt " + nH + " -> hp=" + plH.Creature.CurrentHp + "/" + plH.Creature.MaxHp + " dead=" + plH.Creature.IsDead);
                        }
                    }
                    catch (Exception eHt) { ZLog.W("t:hurt fail " + eHt.GetBaseException().Message); }
                }
                if (cmd && cmdText.StartsWith("t:enemydmg:"))
                {
                    try
                    {
                        int nD; int.TryParse(cmdText.Substring(11).Trim(), out nD);
                        var csD = MegaCrit.Sts2.Core.Combat.CombatManager.Instance != null ? MegaCrit.Sts2.Core.Combat.CombatManager.Instance.DebugOnlyGetState() : null;
                        int kD = 0;
                        if (csD != null && csD.Enemies != null)
                            foreach (var e in csD.Enemies)
                            {
                                if (e == null || e.IsDead) continue;
                                decimal before = e.CurrentHp;
                                e.LoseHpInternal(nD);
                                ZLog.W("t:enemydmg " + nD + " -> " + before + " => " + e.CurrentHp);
                                kD++;
                            }
                        if (kD == 0) ZLog.W("t:enemydmg no enemy");
                    }
                    catch (Exception eD) { ZLog.W("t:enemydmg fail " + eD.GetBaseException().Message); }
                }
                if (cmd && cmdText.StartsWith("t:bleed:"))
                {
                    try
                    {
                        int nB; int.TryParse(cmdText.Substring(8).Trim(), out nB);
                        var csB = MegaCrit.Sts2.Core.Combat.CombatManager.Instance != null ? MegaCrit.Sts2.Core.Combat.CombatManager.Instance.DebugOnlyGetState() : null;
                        int kB = 0;
                        if (csB != null && csB.Enemies != null)
                            foreach (var e in csB.Enemies)
                            {
                                if (e == null || e.IsDead) continue;
                                try { MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<BleedPower>(null, e, nB, e, null, false); kB++; } catch (Exception eB) { ZLog.W("t:bleed apply fail " + eB.Message); }
                            }
                        ZLog.W("t:bleed " + nB + " -> " + kB + " enemies");
                    }
                    catch (Exception eB2) { ZLog.W("t:bleed fail " + eB2.GetBaseException().Message); }
                }
                if (cmd && cmdText.StartsWith("t:enemyheal:"))
                {
                    try
                    {
                        int nEH; int.TryParse(cmdText.Substring(12).Trim(), out nEH);
                        var csEH = MegaCrit.Sts2.Core.Combat.CombatManager.Instance != null ? MegaCrit.Sts2.Core.Combat.CombatManager.Instance.DebugOnlyGetState() : null;
                        if (csEH == null) ZLog.W("t:enemyheal no combat");
                        else
                        {
                            int k = 0;
                            foreach (var e in csEH.Enemies)
                            {
                                if (e == null || e.IsDead) continue;
                                decimal before = e.CurrentHp;
                                e.HealInternal(nEH);
                                ZLog.W("t:enemyheal " + nEH + " -> " + before + " => " + e.CurrentHp + " (" + e.GetType().Name + ")");
                                k++;
                            }
                            if (k == 0) ZLog.W("t:enemyheal no enemy");
                        }
                    }
                    catch (Exception eEH) { ZLog.W("t:enemyheal fail " + eEH.GetBaseException().Message); }
                }
                if (cmd && cmdText.StartsWith("t:play:"))
                {
                    try
                    {
                        string wantP = cmdText.Substring(7).Trim().ToUpperInvariant();
                        var plP = CurrentPlayer();
                        var handP = plP != null ? MegaCrit.Sts2.Core.Entities.Cards.CardPile.Get(MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand, plP) : null;
                        if (handP == null) ZLog.W("t:play no hand");
                        else
                        {
                            MegaCrit.Sts2.Core.Entities.Creatures.Creature tgtP = null;
                            try
                            {
                                var csP = MegaCrit.Sts2.Core.Combat.CombatManager.Instance != null ? MegaCrit.Sts2.Core.Combat.CombatManager.Instance.DebugOnlyGetState() : null;
                                if (csP != null && csP.Enemies != null) foreach (var e in csP.Enemies) if (e != null && !e.IsDead) { tgtP = e; break; }
                            }
                            catch { }
                            bool played = false;
                            foreach (var cP in handP.Cards)
                            {
                                if (cP == null || cP.Id.Entry != wantP) continue;
                                played = cP.TryManualPlay(tgtP);
                                ZLog.W("t:play " + wantP + " ok=" + played);
                                break;
                            }
                            if (!played) ZLog.W("t:play not found/blocked " + wantP);
                        }
                    }
                    catch (Exception eP2) { ZLog.W("t:play fail " + eP2.GetBaseException().Message); }
                }
                if (cmd && cmdText == "t:kw")
                {
                    try
                    {
                        var plK = CurrentPlayer();
                        var handK = plK != null ? MegaCrit.Sts2.Core.Entities.Cards.CardPile.Get(MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand, plK) : null;
                        if (handK == null) ZLog.W("t:kw no hand");
                        else foreach (var ck in handK.Cards)
                        {
                            if (ck == null) continue;
                            var kws = new System.Text.StringBuilder();
                            try { if (ck.Keywords != null) foreach (var k in ck.Keywords) kws.Append(k).Append(' '); } catch { kws.Append("?"); }
                            ZLog.W("t:kw " + ck.Id.Entry + " kw=[" + kws.ToString().Trim() + "]");
                        }
                    }
                    catch (Exception eK) { ZLog.W("t:kw fail " + eK.GetBaseException().Message); }
                }
                if (cmd && cmdText == "t:dumpdeck")
                {
                    try
                    {
                        // 3.3.53：不要 new Zhiji()（AbstractModel 重复注册会报 ModelDb 冲突），走 ModelDb 实例
                        MegaCrit.Sts2.Core.Models.CharacterModel charD = null;
                        foreach (var chD in MegaCrit.Sts2.Core.Models.ModelDb.AllCharacters) if (chD is Zhiji) { charD = chD; break; }
                        if (charD == null) ZLog.W("dumpdeck: no character model");
                        else
                        {
                            var sd = charD.StartingDeck;
                            var sb2 = new System.Text.StringBuilder();
                            int n2 = 0;
                            foreach (var c in sd) { if (c == null) continue; sb2.Append(c.Id.Entry).Append(' '); n2++; }
                            ZLog.W("dumpdeck MODEL deck n=" + n2 + " [" + sb2.ToString().Trim() + "]");
                        }
                    }
                    catch (Exception eM2) { ZLog.W("dumpdeck model fail " + eM2.GetBaseException().Message); }
                    try
                    {
                        var pld = CurrentPlayer();
                        if (pld == null)
                        {
                            try
                            {
                                var rmd = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                                var rsd = rmd != null ? rmd.DebugOnlyGetState() : null;
                                if (rsd != null && rsd.Players != null && rsd.Players.Count > 0) pld = rsd.Players[0];
                                ZLog.W("dumpdeck fallback player=" + (pld != null));
                            }
                            catch (Exception eF) { ZLog.W("dumpdeck fallback fail " + eF.Message); }
                        }
                        if (pld == null || pld.Deck == null) ZLog.W("t:dumpdeck no deck");
                        else
                        {
                            var sb = new System.Text.StringBuilder();
                            int n = 0;
                            foreach (var c in pld.Deck.Cards) { if (c == null) continue; sb.Append(c.Id.Entry).Append(' '); n++; }
                            ZLog.W("t:dumpdeck n=" + n + " [" + sb.ToString().Trim() + "]");
                        }
                    }
                    catch (Exception eD2) { ZLog.W("t:dumpdeck fail " + eD2.GetBaseException().Message); }
                }
                if (cmd && cmdText == "t:hand")
                {
                    try
                    {
                        var plH = CurrentPlayer();
                        var hand = plH != null ? MegaCrit.Sts2.Core.Entities.Cards.CardPile.Get(MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand, plH) : null;
                        if (hand == null) ZLog.W("t:hand no hand");
                        else
                        {
                            var sb = new System.Text.StringBuilder();
                            foreach (var c in hand.Cards) sb.Append(c.Id.Entry).Append('(').Append(c.EnergyCost != null ? c.EnergyCost.GetResolved().ToString() : "?").Append(") ");
                            ZLog.W("t:hand " + sb.ToString().Trim());
                        }
                    }
                    catch (Exception eH) { ZLog.W("t:hand fail " + eH.Message); }
                }
                if (cmd && cmdText == "t:winrun")
                {
                    var okW = ShowVictoryScreen("debug");
                    ZLog.W("t:winrun ok=" + okW);
                }
                // 3.3.104（第五波 P2 #2/#3）：事件 Obtain / 旧档迁移的测试探针。
                // 输出原始 run flags、两位新位（HatchLateSigned/RedHeartAccepted）、关键遗物与 hp/gold，
                // 以及正常流程下红心/晚签是否可再触发（旧档无新位应为不可重领）。
                if (cmd && cmdText == "t:runflags")
                {
                    try
                    {
                        var plF = DebugPlayer();
                        if (plF == null) ZLog.W("t:runflags no player");
                        else
                        {
                            int rawF = -1;
                            try { if (plF.Relics != null) foreach (var rF in plF.Relics) if (rF is FleshStilts sF) { rawF = sF.ZhijiRunFlags; break; } } catch { }
                            bool hasUF = false, hasRGF = false;
                            try { if (plF.Relics != null) foreach (var rF in plF.Relics) { if (rF is UnboundHeart) hasUF = true; if (rF is RedGodHeart) hasRGF = true; } } catch { }
                            bool stDoneF = false;
                            try { var stF = ZhijiStore.Of(plF); stDoneF = stF != null && stF.RedHeartDone; } catch { }
                            int actF = -1;
                            try { actF = plF.RunState.CurrentActIndex; } catch { }
                            bool lateEligibleF = HatchLateEvent.Eligible(actF, hasUF,
                                ZhijiRun.Has(plF, ZhijiRun.HatchSeen), ZhijiRun.Has(plF, ZhijiRun.HatchRefused), ZhijiRun.Has(plF, ZhijiRun.HatchLateDone));
                            bool redEligibleF = hasUF && !hasRGF && actF == 1
                                && ZhijiRun.Has(plF, ZhijiRun.HatchSeen) && !stDoneF && !ZhijiRun.Has(plF, ZhijiRun.RedHeartDone);
                            bool redDoneF = ZhijiRun.Has(plF, ZhijiRun.RedHeartDone) || stDoneF;
                            bool nightEligibleF = NightStallEvent.Eligible(actF, hasUF, hasRGF, redDoneF, ZhijiRun.Has(plF, ZhijiRun.NightStallDone));
                            ZLog.W("t:runflags raw=" + rawF
                                + " seen=" + ZhijiRun.Has(plF, ZhijiRun.HatchSeen)
                                + " redheart=" + ZhijiRun.Has(plF, ZhijiRun.RedHeartDone)
                                + " vassal=" + ZhijiRun.Has(plF, ZhijiRun.VassalGrown)
                                + " diner=" + ZhijiRun.Has(plF, ZhijiRun.DinerSeen)
                                + " redfeast=" + ZhijiRun.Has(plF, ZhijiRun.RedFeastDone)
                                + " refused=" + ZhijiRun.Has(plF, ZhijiRun.HatchRefused)
                                + " late=" + ZhijiRun.Has(plF, ZhijiRun.HatchLateDone)
                                + " lateSigned=" + ZhijiRun.Has(plF, ZhijiRun.HatchLateSigned)
                                + " redAccepted=" + ZhijiRun.Has(plF, ZhijiRun.RedHeartAccepted)
                                + " nightstall=" + ZhijiRun.Has(plF, ZhijiRun.NightStallDone) + " nightEligible=" + nightEligibleF
                                + " hasUnboundHeart=" + hasUF + " hasRedGodHeart=" + hasRGF
                                        + " lateEligible=" + lateEligibleF + " redHeartEligible=" + redEligibleF
                                        + " gold=" + plF.Gold + " hp=" + (plF.Creature != null ? plF.Creature.CurrentHp + "/" + plF.Creature.MaxHp : "?")
                                        + " act=" + actF + " goldShroud=" + ZhijiStore.Of(plF).GoldShroud);
                        }
                    }
                    catch (Exception eF) { ZLog.W("t:runflags fail " + eF.GetBaseException().Message); }
                }
                // 3.3.106（第六波 P2 #3）：事件反射签名探针——SetEventFinished/SetEventState 必须各自
                // 精确命中唯一 1 个候选；供 V2 确认“精确签名缓存”生效。
                if (cmd && cmdText == "t:evsig")
                {
                    try { ZLog.W("t:evsig " + EvGuard.SigInfo()); }
                    catch (Exception eSg) { ZLog.W("t:evsig fail " + eSg.GetBaseException().Message); }
                }
                // 3.3.106（第六波 P2 #5 测试台）：下一次 RestoreOptions 注入失败，用于验证
                // RestoreOrFinish 的 ForceFinish 回退（不软锁）。
                if (cmd && cmdText == "t:failrestore")
                {
                    try { EvGuard.DebugFailRestore = true; ZLog.W("t:failrestore armed"); }
                    catch (Exception eFr) { ZLog.W("t:failrestore fail " + eFr.GetBaseException().Message); }
                }
                // 3.3.110（B2 测试台）：下一次 SetMaxHpInternal 抛错，验证红心/血之馈赠-WEAR 的
                // 局部 catch（获物已成功→仍置 Consume/状态、不重复扣最大生命、正常 Finish）。
                if (cmd && (cmdText == "t:failmaxhp" || cmdText == "t:failmaxhp:off"))
                {
                    try
                    {
                        EvGuard.DebugFailMaxHp = cmdText != "t:failmaxhp:off";
                        ZLog.W("t:failmaxhp " + (EvGuard.DebugFailMaxHp ? "armed" : "off"));
                    }
                    catch (Exception eFm) { ZLog.W("t:failmaxhp fail " + eFm.GetBaseException().Message); }
                }
                // 3.3.115（P1 复核）：下一次 SetMaxHpInternal 已生效后抛错（验证 ApplyMaxHpLoss 的 max/current 回滚）。
                if (cmd && (cmdText == "t:failmaxhpafter" || cmdText == "t:failmaxhpafter:off"))
                {
                    try
                    {
                        EvGuard.DebugFailMaxHpAfter = cmdText != "t:failmaxhpafter:off";
                        ZLog.W("t:failmaxhpafter " + (EvGuard.DebugFailMaxHpAfter ? "armed" : "off"));
                    }
                    catch (Exception eFm2) { ZLog.W("t:failmaxhpafter fail " + eFm2.GetBaseException().Message); }
                }
                if (cmd && cmdText == "t:evallowed")
                {
                    // 列出当前 act 下允许出现的事件（含我们的宿主 DenseVegetation/SunkenTreasury 是否在内）
                    try
                    {
                        var rmEA = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                        var rsEA = rmEA != null ? rmEA.DebugOnlyGetState() : null;
                        if (rsEA == null) { ZLog.W("t:evallowed no run state"); }
                        else
                        {
                            var allowed = new System.Text.StringBuilder();
                            int n = 0, total = 0;
                            foreach (var m in MegaCrit.Sts2.Core.Models.ModelDb.All)
                            {
                                var ev = m as MegaCrit.Sts2.Core.Models.EventModel;
                                if (ev == null) continue;
                                total++;
                                bool ok = false;
                                try
                                {
                                    var mi = ev.GetType().GetMethod("IsAllowed", BindingFlags.Public | BindingFlags.Instance);
                                    if (mi != null) ok = (bool)mi.Invoke(ev, new object[] { rsEA });
                                }
                                catch { }
                                if (!ok) continue;
                                n++;
                                if (n <= 24) allowed.Append(ev.GetType().Name).Append(' ');
                            }
                            ZLog.W("t:evallowed act=" + rsEA.CurrentActIndex + " allowed=" + n + "/" + total + " [" + allowed.ToString().Trim() + "]");
                        }
                    }
                    catch (Exception eEA) { ZLog.W("t:evallowed fail " + eEA.GetBaseException().Message); }
                }
                if (cmd && cmdText.StartsWith("t:act:"))
                {
                    // 只改 RunState.CurrentActIndex（不触发远古事件/房间重建），用于测试第二层事件
                    try
                    {
                        int wantAct = 0;
                        int.TryParse(cmdText.Substring(6), out wantAct);
                        var rmAct = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                        var rsAct = rmAct != null ? rmAct.DebugOnlyGetState() : null;
                        if (rsAct == null) { ZLog.W("t:act no run state"); }
                        else
                        {
                            int before = rsAct.CurrentActIndex;
                            rsAct.CurrentActIndex = wantAct;
                            ZLog.W("t:act " + before + " -> " + rsAct.CurrentActIndex);
                        }
                    }
                    catch (Exception eAct) { ZLog.W("t:act fail " + eAct.GetBaseException().Message); }
                }
                if (cmd && cmdText.StartsWith("setph:"))
                {
                    try
                    {
                        int wantHp = int.Parse(cmdText.Substring(6).Trim());
                        var cmH = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                        var csH = cmH != null ? cmH.DebugOnlyGetState() : null;
                        var plH = csH != null && csH.Players != null && csH.Players.Count > 0 ? csH.Players[0] : null;
                        if (plH != null && plH.Creature != null) { plH.Creature.SetCurrentHpInternal(wantHp); ZLog.W("debug setph -> " + wantHp); }
                    }
                    catch (Exception eHp) { ZLog.W("debug setph fail " + eHp.Message); }
                }
                if (cmd && (cmdText == "heal" || cmdText == "hp"))
                {
                    try
                    {
                        var cmH = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                        var csH = cmH != null ? cmH.DebugOnlyGetState() : null;
                        var plH = csH != null && csH.Players != null && csH.Players.Count > 0 ? csH.Players[0] : null;
                        if (plH != null && plH.Creature != null)
                        {
                            plH.Creature.SetCurrentHpInternal(plH.Creature.MaxHp);
                            ZLog.W("debug: healed to " + plH.Creature.CurrentHp + "/" + plH.Creature.MaxHp);
                        }
                    }
                    catch (Exception eH) { ZLog.W("debug heal fail " + eH.Message); }
                }
                if (cmd && cmdText == "win")
                {
                    try
                    {
                        var cmW = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                        var csW = cmW != null ? cmW.DebugOnlyGetState() : null;
                        int nw = 0;
                        if (csW != null && csW.Enemies != null)
                            foreach (var ew in csW.Enemies)
                            {
                                if (ew == null || ew.IsDead) continue;
                                ew.LoseHpInternal(999999);
                                nw++;
                            }
                        ZLog.W("debug: win -> killed " + nw);
                    }
                    catch (Exception eW) { ZLog.W("debug win fail " + eW.Message); }
                }
                if (cmd && cmdText == "kill")
                {
                    var cmK = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                    var csK = cmK != null ? cmK.DebugOnlyGetState() : null;
                    if (csK != null && csK.Enemies != null)
                    {
                        int nk = 0;
                        foreach (var ek in csK.Enemies) { if (ek != null && !ek.IsDead) { ek.SetCurrentHpInternal(1); nk++; } }
                        ZLog.W("debug: enemies set to 1 hp (" + nk + ")");
                    }
                }
                if (cmd && (cmdText == "harvest" || cmdText == "h"))
                {
                    var cm2 = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                    var cs3 = cm2 != null ? cm2.DebugOnlyGetState() : null;
                    var pl3 = cs3 != null && cs3.Players != null && cs3.Players.Count > 0 ? cs3.Players[0] : null;
                    if (pl3 != null)
                    {
                        var st3 = ZhijiStore.Of(pl3);
                        st3.Reap = 100;
                        var hm = SafeCard<Harvest>(null);
                        if (hm != null)
                        {
                            var hi = cs3.CreateCard(hm, pl3);
                            if (hi != null) _ = MegaCrit.Sts2.Core.Commands.CardPileCmd.Add(hi,
                                MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand,
                                MegaCrit.Sts2.Core.Entities.Cards.CardPilePosition.Top, null, false);
                            ZLog.W("debug: granted HARVEST reap=100");
                        }
                    }
                }
                if (cmd && (cmdText == "guard" || cmdText == "war" || cmdText == "balance"))
                {
                    var cmF = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                    var csF = cmF != null ? cmF.DebugOnlyGetState() : null;
                    var plF = csF != null && csF.Players != null && csF.Players.Count > 0 ? csF.Players[0] : null;
                    if (plF != null)
                    {
                        var stF = ZhijiStore.Of(plF);
                        if (cmdText == "guard") { stF.AtkCount = 0; stF.DefCount = 3; }
                        else if (cmdText == "war") { stF.AtkCount = 3; stF.DefCount = 0; }
                        else { stF.AtkCount = 1; stF.DefCount = 1; }
                        stF.Hunger = 100;
                        if (stF.Form == ZhijiForm.Normal)
                        {
                            var modelF = SafeCard<ChildhoodEnd>(null);
                            if (modelF != null)
                            {
                                var instF = csF.CreateCard(modelF, plF);
                                if (instF != null) _ = MegaCrit.Sts2.Core.Commands.CardPileCmd.Add(instF,
                                    MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand,
                                    MegaCrit.Sts2.Core.Entities.Cards.CardPilePosition.Top, null, false);
                                ZLog.W("debug: form preset " + cmdText + " granted CHILDHOOD_END");
                            }
                        }
                    }
                }
                bool down = Godot.Input.IsKeyPressed(Godot.Key.F10) || (cmd && cmdText == "grant");
                if (down && !_f10Down)
                {
                    var cm = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                    var cs = cm != null ? cm.DebugOnlyGetState() : null;
                    var pl = cs != null && cs.Players != null && cs.Players.Count > 0 ? cs.Players[0] : null;
                    if (pl != null)
                    {
                        var st = ZhijiStore.Of(pl);
                        st.Hunger = 100;
                        if (st.Form == ZhijiForm.Normal)
                        {
                            var model = SafeCard<ChildhoodEnd>(null);
                            if (model != null)
                            {
                                var inst = cs.CreateCard(model, pl);
                                if (inst != null) _ = MegaCrit.Sts2.Core.Commands.CardPileCmd.Add(inst,
                                    MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand,
                                    MegaCrit.Sts2.Core.Entities.Cards.CardPilePosition.Top, null, false);
                                ZLog.W("debug: granted CHILDHOOD_END");
                            }
                        }
                    }
                }
                _f10Down = down;
            }
            catch (Exception e) { ZLog.W("debug hotkey fail " + e.Message); }
        }

        static void AutoTestTick()
        {
            // 自动测试已停用：不再探测标志文件 / 启动 AutoSlayer（会自行退出游戏）
            return;
#pragma warning disable CS0162
            try
            {
                DebugHotkeyTick();
                if (_autoStarted) return;
                bool flag = false;
                string[] flagPaths = {
                    Godot.ProjectSettings.GlobalizePath("user://zhiji_autotest"),
                    "/storage/emulated/0/Android/data/com.megacrit.sts2re/files/zhiji_autotest",
                    "/sdcard/Download/zhiji_autotest"
                };
                foreach (var fp in flagPaths)
                {
                    try
                    {
                        bool ex = Godot.FileAccess.FileExists(fp);
                        if (ex) { flag = true; ZLog.W("autotest flag found: " + fp); break; }
                    }
                    catch (Exception ee) { ZLog.W("autotest probe fail " + fp + " " + ee.Message); }
                }
                if (!flag) return;
                // AutoSlayer 失败时会直接退出游戏（闪退），因此不再自动启动；
                // 仅在发现标志文件时记录，避免误触发。
                ZLog.W("autotest: flag detected, AutoSlayer disabled in this build");
            }
            catch (Exception e)
            {
                var ie = e;
                while (ie.InnerException != null) ie = ie.InnerException;
                ZLog.W("autotest tick fail " + ie.GetType().Name + " " + ie.Message + " | " + ie.StackTrace);
            }
        }

        // 自动测试期间：只允许选吱咿（其它角色视为锁定，AutoSlayer 会过滤掉）
        // 3.3.32：吱咿的历史战绩为 0 -> MaxAscension=0 -> 选人页难度面板被禁用。
        // 对她的数据至少放行到 1（其余角色不受影响，仍按各自解锁进度）。
        // 3.3.36（W3）：空放（无目标出牌）容易误触 —— 必须有意识：按住 Shift 才算"对自己打出"。
        public static bool BypassEmptyGate;

        public static bool ManualPlayPrefix(MegaCrit.Sts2.Core.Models.CardModel __instance, MegaCrit.Sts2.Core.Entities.Creatures.Creature target)
        {
            try
            {
                if (target != null) return true;                      // 打到敌人：正常
                if (!(__instance is ZhijiCard)) return true;          // 只管我们自己的卡
                if (BypassEmptyGate) return true;                     // 自动出牌/内部调用放行
                bool shift = false;
                try { shift = Godot.Input.IsKeyPressed(Godot.Key.Shift); } catch { }
                if (shift) return true;                               // 按住 Shift = 对自己打出（防守计数）
                // 3.3.38：不再提示、不拦截——空放就是对"自己打出"，改由卡牌本身给格挡+搏动收益
                return true;
            }
            catch { return true; }
        }

        // 3.3.40：run 创建瞬间打印牌组，判断旧 15 张牌组是"创建时就有"还是"之后被改写"
        // ===== 3.3.109（饥约）=====
        // 开战在场敌人最大生命 +4%/级：只在“开战前”的 CreateCreature 上生效（CombatManager 无 state 时）。
        // 引擎依据：CombatRoom.StartCombat 在 CombatManager.SetUpCombat 之前逐个创建遭遇敌人（_turnState 仍为 null）；
        // 3.3.110 前语义更正（agent-53 引擎复核）：CombatRoom.FromSerializable 用 new CombatRoom(encounter, runState)，
        // ShouldCreateCombat 默认 true（仅 EventCombatSynchronizer 置 false）→ **读档进战斗会重新 CreateCreature**，
        // 从 base 各再 +ceil(base×4%×lv) 一次：HP 与读档前相同、非叠加；`contract enemy hp` 日志会再出现一组；
        // 快照/金币/药水栏不重算。战中召唤/转阶段（CreatureCmd/PlayerCmd/SurprisePower 等）在 _turnState 非空后创建 → 按规则不加。
        public static void CombatCreateCreaturePostfix(
            MegaCrit.Sts2.Core.Combat.CombatState __instance,
            MegaCrit.Sts2.Core.Combat.CombatSide side,
            MegaCrit.Sts2.Core.Models.MonsterModel monster,
            string slot,
            MegaCrit.Sts2.Core.Entities.Creatures.Creature __result)
        {
            try
            {
                if (side != MegaCrit.Sts2.Core.Combat.CombatSide.Enemy || __result == null) return;
                var cm = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                if (cm != null && cm.DebugOnlyGetState() != null) return;      // 战中召唤/转阶段：不加
                var rs = __instance != null ? __instance.RunState : null;
                if (rs == null || rs.Players == null || rs.Players.Count == 0) return;
                var pl = rs.Players[0];
                if (pl == null || pl.Character == null || pl.Character.Id.Entry != "ZHIJI") return;
                int lv = ZhijiContract.LevelOf(pl);
                if (lv <= 0) return;
                int baseHp = (int)__result.MaxHp;
                int newHp = ZhijiContract.EnemyMaxHp(lv, baseHp);
                if (newHp <= baseHp) return;
                __result.SetMaxHpInternal(newHp);
                __result.SetCurrentHpInternal(newHp);
                ZLog.W("contract enemy hp base=" + baseHp + " -> " + newHp + " (lv=" + lv
                    + " id=" + (monster != null ? monster.Id.Entry : "?") + ")");
            }
            catch (Exception e) { ZLog.W("contract enemy hp fail " + e.Message); }
        }

        // 通关解锁：通关 N 级 → 解锁 N+1（1 级默认开放，最高 5）。RunManager.OnEnded 是引擎唯一结算收口；
        // 用 runLv == unlocked 保证只顺序解锁一次（OnEnded 重复调用 / postfix 再次进入都不会连跳）。
        public static void ContractRunEndedPostfix(MegaCrit.Sts2.Core.Runs.RunManager __instance, bool isVictory)
        {
            try
            {
                if (__instance == null) return;
                var rs = __instance.DebugOnlyGetState();
                if (rs == null || rs.Players == null || rs.Players.Count == 0) return;
                var pl = rs.Players[0];
                if (pl == null || pl.Character == null || pl.Character.Id.Entry != "ZHIJI") return;
                int runLv = ZhijiContract.LevelOf(pl);
                ZhijiPrefs.Load();
                int unlocked = ZhijiPrefs.ContractUnlocked;
                if (unlocked < 1) unlocked = 1;
                if (unlocked > ZhijiContract.MaxLevel) unlocked = ZhijiContract.MaxLevel;
                if (isVictory && runLv == unlocked && unlocked < ZhijiContract.MaxLevel)
                {
                    ZhijiPrefs.ContractUnlocked = unlocked + 1;
                    ZhijiPrefs.Save();
                    ZLog.W("contract unlocked=" + ZhijiPrefs.ContractUnlocked + " (cleared level=" + runLv + " asc=" + rs.AscensionLevel + ")");
                }
                else
                {
                    ZLog.W("contract run ended: win=" + isVictory + " run=" + runLv + " unlocked=" + unlocked + " (no change)");
                }
            }
            catch (Exception e) { ZLog.W("contract unlock fail " + e.Message); }
        }

        public static void RunSetUpPostfix(MegaCrit.Sts2.Core.Runs.RunState state)
        {
            // 3.3.41：开局后隐藏选人页的「变身演出」按钮（它挂在 Root 上，否则会一直留在画面里）
            try { CharPatches.HideAnimToggle(); } catch { }
            try
            {
                if (state == null || state.Players == null || state.Players.Count == 0) { ZLog.W("run setup: no players"); return; }
                var pl = state.Players[0];
                if (pl == null || pl.Deck == null) { ZLog.W("run setup: no deck"); return; }
                var sb = new System.Text.StringBuilder();
                int n = 0;
                foreach (var c in pl.Deck.Cards) { if (c == null) continue; sb.Append(c.Id.Entry).Append(' '); n++; }
                ZLog.W("run setup deck n=" + n + " [" + sb.ToString().Trim() + "] asc=" + state.AscensionLevel);
            }
            catch (Exception e) { ZLog.W("run setup postfix fail " + e.Message); }
            // 3.3.109（饥约）：新局快照到 FleshStilts.ZhijiContract + 1 级薄餐（金币 99→75）/ 5 级无归（药水栏 −1）。
            // 只在 SetUpNewSingleplayer（新局）执行；读档走 SetUpSavedSingleplayer，不会重复扣。
            try
            {
                if (state == null || state.Players == null || state.Players.Count == 0) return;
                var plC = state.Players[0];
                if (plC == null || plC.Character == null || plC.Character.Id.Entry != "ZHIJI") return;
                ZhijiPrefs.Load();
                int unlocked = ZhijiPrefs.ContractUnlocked;
                if (unlocked < 1) unlocked = 1;
                if (unlocked > ZhijiContract.MaxLevel) unlocked = ZhijiContract.MaxLevel;
                int lv = ZhijiContract.Clamp(System.Math.Min(ZhijiPrefs.ContractLevel, unlocked));
                bool relicOk = ZhijiContract.Snapshot(plC, lv);
                int goldBefore = plC.Gold;
                if (ZhijiContract.ThinMeal(lv) && plC.Gold > ZhijiContract.ThinMealGold) plC.Gold = ZhijiContract.ThinMealGold;
                int potBefore = plC.MaxPotionCount;
                int potTarget = ZhijiContract.PotionSlotsAfter(lv, potBefore);
                if (potTarget < potBefore) plC.SubtractFromMaxPotionCount(potBefore - potTarget);
                ZLog.W("contract snapshot level=" + lv + " select=" + ZhijiPrefs.ContractLevel + " unlocked=" + unlocked
                    + " relic=" + (relicOk ? "ok" : "MISSING") + " gold=" + goldBefore + "->" + plC.Gold
                    + " potionSlots=" + potBefore + "->" + plC.MaxPotionCount
                    + " enemyHpPerLevel=+" + (ZhijiContract.EnemyHpPerLevel * 100m).ToString("0") + "%");
            }
            catch (Exception eC) { ZLog.W("contract snapshot fail " + eC.Message); }
        }

        // 3.3.89：旧档迁移（新局与读档都会触发 RunStarted；新局没有旧 ID，全部为 0 操作）。
        // ① 旧档牌组：3.3.86 前的铁甲基础牌 → 自有 ZHIJI_STRIKE/ZHIJI_DEFEND；
        //    3.3.61 更名前的 CARD.BRACE（当时吱咿的 Brace 也用这个 ID）→ ZHIJI_BRACE。
        //    3.3.114（O-80）：v0.115 起 CARD.BRACE 也是原版卡，只有同一牌组快照仍含旧铁甲基础牌
        //    （旧吱咿档指纹）时才迁移；否则保留原版 Brace，避免误改奖励/商店拿到的原版卡。
        //    通过 SerializableCard 重新构造，保留升级等级、附魔与 FloorAddedToDeck；不迁移其它旧铁甲牌
        //    （旧档已拥有的那 22 张牌仍可使用，避免无依据地换牌）。
        // ② 抓取袋：3.3.86 前 FleshStilts 是 Rare，会留在播放器/共享 RelicGrabBag 中被再次抽出；清掉。
        // ③ 旧档若已重复持有 FleshStilts：只保留一件，把各副本的 ZhijiRunFlags 合并，避免局内标记丢失。
        static void MigrateLegacyRun(MegaCrit.Sts2.Core.Runs.RunState state)
        {
            if (state == null || state.Players == null) return;
            int nCards = 0, nBags = 0, nDup = 0, nBackfill = 0, nLateRepair = 0, nHeartRepair = 0;
            FleshStilts flesh = null;
            try { flesh = MegaCrit.Sts2.Core.Models.ModelDb.Relic<FleshStilts>(); } catch { }
            foreach (var pl in state.Players)
            {
                if (pl == null) continue;
                // 3.3.92（红队 P0）：迁移只属于吱咿角色。v0.115 保留原版 5 个可选角色，且
                // CARD.BRACE 是原版卡；对任意角色迁移会把铁甲等原版存档的基础牌/原生 Brace
                // 不可逆地改成 ZHIJI_*。非吱咿角色整段跳过（牌组/抓取袋/重复遗物都不动）。
                string chId = "?";
                try { chId = pl.Character != null ? pl.Character.Id.Entry : "?"; } catch { }
                if (chId != "ZHIJI")
                {
                    ZLog.W("legacy migrate skip non-zhiji character=" + chId);
                    continue;
                }
                try
                {
                    if (pl.Deck != null)
                    {
                        var snap = new System.Collections.Generic.List<CardModel>();
                        bool hasLegacyStrike = false, hasLegacyDefend = false;
                        foreach (var c in pl.Deck.Cards)
                        {
                            if (c == null) continue;
                            snap.Add(c);
                            try
                            {
                                if (c.Id != null && c.Id.Category == "CARD" && LegacyDeckRules.IsLegacyBasic(c.Id.Entry))
                                {
                                    if (c.Id.Entry == LegacyDeckRules.IroncladStrike) hasLegacyStrike = true;
                                    else hasLegacyDefend = true;
                                }
                            }
                            catch { }
                        }
                        bool legacyFingerprint = LegacyDeckRules.HasLegacyFingerprint(hasLegacyStrike, hasLegacyDefend);
                        foreach (var old in snap)
                        {
                            if (old == null) continue;
                            string target = LegacyCardTarget(old.Id, legacyFingerprint);
                            if (target == null)
                            {
                                if (old.Id != null && old.Id.Category == "CARD" && old.Id.Entry == LegacyDeckRules.LegacyBrace
                                    && !legacyFingerprint)
                                    ZLog.W("legacy migrate: kept CARD.BRACE as vanilla (no legacy basic fingerprint)");
                                continue;
                            }
                            int at = -1;
                            var cards = pl.Deck.Cards;
                            for (int i = 0; i < cards.Count; i++) if (object.ReferenceEquals(cards[i], old)) { at = i; break; }
                            if (at < 0) continue;
                            CardModel neu = null;
                            try
                            {
                                var sc = old.ToSerializable();
                                sc.Id = new ModelId("CARD", target);
                                neu = CardModel.FromSerializable(sc);
                            }
                            catch (Exception e1) { ZLog.W("legacy migrate card build fail " + old.Id.Entry + " -> " + target + " : " + e1.GetBaseException().Message); }
                            if (neu == null) continue;
                            try
                            {
                                state.AddCard(neu, pl);
                                pl.Deck.AddInternal(neu, at, true);
                                pl.Deck.RemoveInternal(old, true);
                                state.RemoveCard(old);
                                nCards++;
                                ZLog.W("legacy migrate: " + old.Id.Entry + " -> " + neu.Id.Entry + " up=" + neu.CurrentUpgradeLevel
                                    + (neu.Enchantment != null ? " ench=" + neu.Enchantment.Id.Entry : ""));
                            }
                            catch (Exception e2) { ZLog.W("legacy migrate card swap fail " + old.Id.Entry + " : " + e2.GetBaseException().Message); }
                        }
                    }
                }
                catch (Exception eD) { ZLog.W("legacy migrate deck fail " + eD.GetBaseException().Message); }
                try
                {
                    if (flesh != null && pl.RelicGrabBag != null && pl.RelicGrabBag.Contains(flesh))
                    {
                        pl.RelicGrabBag.Remove(flesh);
                        nBags++;
                        ZLog.W("legacy migrate: removed FLESH_STILTS from player relic grab bag");
                    }
                }
                catch (Exception eB1) { ZLog.W("legacy migrate player bag fail " + eB1.GetBaseException().Message); }
                try
                {
                    if (flesh != null && state.SharedRelicGrabBag != null && state.SharedRelicGrabBag.Contains(flesh))
                    {
                        state.SharedRelicGrabBag.Remove(flesh);
                        nBags++;
                        ZLog.W("legacy migrate: removed FLESH_STILTS from shared relic grab bag");
                    }
                }
                catch (Exception eB2) { ZLog.W("legacy migrate shared bag fail " + eB2.GetBaseException().Message); }
                try
                {
                    var copies = new System.Collections.Generic.List<FleshStilts>();
                    if (pl.Relics != null) foreach (var r in pl.Relics) if (r is FleshStilts fs) copies.Add(fs);
                    if (copies.Count > 1)
                    {
                        int merged = 0;
                        foreach (var c in copies) merged |= c.ZhijiRunFlags;
                        FleshStilts keep = copies[0];
                        foreach (var c in copies) if (c.ZhijiRunFlags != 0) { keep = c; break; }
                        keep.ZhijiRunFlags = merged;
                        int removed = 0;
                        foreach (var c in copies)
                        {
                            if (object.ReferenceEquals(c, keep)) continue;
                            try { pl.RemoveRelicInternal(c, true); removed++; nDup++; }
                            catch (Exception eR) { ZLog.W("legacy migrate dup relic remove fail " + eR.GetBaseException().Message); }
                        }
                        ZLog.W("legacy migrate: duplicate FLESH_STILTS removed=" + removed + " keptFlags=" + merged);
                    }
                }
                catch (Exception eDup) { ZLog.W("legacy migrate dup relic fail " + eDup.GetBaseException().Message); }
                // 3.3.104（第五波 P2 #3 安全版）：只修“新位=1 但遗物缺失”的损坏档。
                // 旧档没有 HatchLateSigned / RedHeartAccepted，不自动清位重领（HatchLateDone 也由
                // 熄火置位、RedHeartDone 也由剖胸/关门置位，直接清位会重开当年主动放弃的分支）。
                try
                {
                    bool hasHeart = false;
                    if (pl.Relics != null) foreach (var r in pl.Relics) if (r is UnboundHeart) { hasHeart = true; break; }
                    if (!hasHeart && ZhijiRun.Has(pl, ZhijiRun.HatchLateSigned) && ZhijiRun.Has(pl, ZhijiRun.HatchLateDone))
                    {
                        ZhijiRun.Clear(pl, ZhijiRun.HatchLateDone);
                        ZhijiRun.Clear(pl, ZhijiRun.HatchLateSigned);
                        nLateRepair++;
                        ZLog.W("legacy migrate: repaired damaged HatchLate (signed=True heart=False) -> late/signed cleared");
                    }
                }
                catch (Exception eLr) { ZLog.W("legacy migrate late repair fail " + eLr.GetBaseException().Message); }
                try
                {
                    bool hasRG = false;
                    if (pl.Relics != null) foreach (var r in pl.Relics) if (r is RedGodHeart) { hasRG = true; break; }
                    if (!hasRG && ZhijiRun.Has(pl, ZhijiRun.RedHeartAccepted) && ZhijiRun.Has(pl, ZhijiRun.RedHeartDone))
                    {
                        ZhijiRun.Clear(pl, ZhijiRun.RedHeartDone);
                        ZhijiRun.Clear(pl, ZhijiRun.RedHeartAccepted);
                        try { var stR = ZhijiStore.Of(pl); if (stR != null) stR.RedHeartDone = false; } catch { }
                        nHeartRepair++;
                        ZLog.W("legacy migrate: repaired damaged RedHeart (accepted=True hasRG=False) -> RedHeartDone/Accepted cleared");
                    }
                }
                catch (Exception eHr) { ZLog.W("legacy migrate heart repair fail " + eHr.GetBaseException().Message); }
                // 3.3.100（第四波 P2 #3）：3.3.97 之前的旧档没有 HatchRefused 位。已见过孵化、
                // 但没有失控之心、也没有完成晚签的旧档，补上 HatchRefused，让本幕下一个事件仍能
                // 出现「孵化·余温」补救（否则 24 张召唤/失控牌与后续红神事件在旧档上永久不可达）。
                // 已经进入第二幕及以后的旧档仍受「晚签限首幕」限制（不跨幕补签，记录在旧档兼容边界）。
                try
                {
                    bool seen = ZhijiRun.Has(pl, ZhijiRun.HatchSeen);
                    bool refused = ZhijiRun.Has(pl, ZhijiRun.HatchRefused);
                    bool late = ZhijiRun.Has(pl, ZhijiRun.HatchLateDone);
                    bool hasHeart = false;
                    if (pl.Relics != null) foreach (var r in pl.Relics) if (r is UnboundHeart) { hasHeart = true; break; }
                    if (seen && !hasHeart && !late && !refused)
                    {
                        ZhijiRun.Set(pl, ZhijiRun.HatchRefused);
                        nBackfill++;
                        ZLog.W("legacy migrate: backfilled HatchRefused (seen=True heart=False late=False refused=False)");
                    }
                }
                catch (Exception eBf) { ZLog.W("legacy migrate backfill fail " + eBf.GetBaseException().Message); }
            }
            ZLog.W("legacy migrate done cards=" + nCards + " bags=" + nBags + " dupRelics=" + nDup + " backfill=" + nBackfill
                + " lateRepair=" + nLateRepair + " heartRepair=" + nHeartRepair);
        }

        static string LegacyCardTarget(ModelId id, bool legacyFingerprint)
        {
            if (id == null || id.Category != "CARD") return null;
            return LegacyDeckRules.TargetOf(id.Entry, legacyFingerprint);
        }

        public static void CharMaxAscensionPostfix(object __instance, ref int __result)
        {
            try
            {
                if (__result > 0 || __instance == null) return;
                var idp = __instance.GetType().GetProperty("Id");
                var id = idp != null ? idp.GetValue(__instance) : null;
                string entry = "?";
                try { var ep = id != null ? id.GetType().GetProperty("Entry") : null; entry = ep != null ? System.Convert.ToString(ep.GetValue(id)) : "?"; } catch { }
                if (entry != "ZHIJI") return;
                __result = 1;
                ZLog.W("char stats: ZHIJI maxAscension 0 -> 1 (解锁难度选择)");
            }
            catch { }
        }

        public static void CharLockPostfix(MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect.NCharacterSelectButton __instance, ref bool __result)
        {
            try
            {
                var t = GameAsm() != null ? GameAsm().GetType("MegaCrit.Sts2.Core.AutoSlay.AutoSlayer", false) : null;
                var pi = t != null ? t.GetProperty("IsActive") : null;
                bool active = pi != null && (bool)pi.GetValue(null);
                if (!active) return;
                var ch = __instance != null ? __instance.Character : null;
                if (ch == null) return;
                __result = ch.Id.Entry != "ZHIJI";
            }
            catch { }
        }


        /// 红神形态的抽牌实现：作为 DrawInternal 的返回值交给引擎 await
        /// 因此所有换堆操作都发生在引擎的回合流程内部，不会和 UI 抢时序
        public static async System.Threading.Tasks.Task<System.Collections.Generic.IEnumerable<MegaCrit.Sts2.Core.Models.CardModel>> RedDrawAsync(
            MegaCrit.Sts2.Core.Entities.Players.Player pl, int count)
        {
            var result = new System.Collections.Generic.List<MegaCrit.Sts2.Core.Models.CardModel>();
            try
            {
                if (pl == null) return result;
                if (_redDrawing) { ZLog.W("reddraw skipped (busy)"); return result; }
                _redDrawing = true;
                var hand = MegaCrit.Sts2.Core.Entities.Cards.CardPile.Get(
                    MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand, pl);
                int before = hand != null ? hand.Cards.Count : -1;
                if (hand != null)
                {
                    foreach (var c in hand.Cards.ToList())
                    {
                        if (c == null) continue;
                        var z = c as ZhijiCard;
                        var target = (z != null && z.RedGod)
                            ? MegaCrit.Sts2.Core.Entities.Cards.PileType.Exhaust
                            : MegaCrit.Sts2.Core.Entities.Cards.PileType.Discard;
                        try
                        {
                            await MegaCrit.Sts2.Core.Commands.CardPileCmd.Add(c, target,
                                MegaCrit.Sts2.Core.Entities.Cards.CardPilePosition.Bottom, null, false);
                        }
                        catch (Exception e2) { ZLog.W("reddraw clear fail " + e2.Message); }
                    }
                }
                var st = pl.Creature != null ? pl.Creature.CombatState : null;
                for (int i = 0; i < count && st != null; i++)
                {
                    var model = RedFor(pl);
                    if (model == null) continue;
                    var inst = st.CreateCard(model, pl);
                    if (inst == null) continue;
                    var res = await MegaCrit.Sts2.Core.Commands.CardPileCmd.Add(inst,
                        MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand,
                        MegaCrit.Sts2.Core.Entities.Cards.CardPilePosition.Top, null, false);
                    if (res.success)
                    {
                        result.Add(inst);
                        try
                        {
                            MegaCrit.Sts2.Core.Entities.Cards.UnplayableReason why;
                            MegaCrit.Sts2.Core.Models.AbstractModel blocker;
                            bool can = inst.CanPlay(out why, out blocker);
                            int energy = pl.PlayerCombatState != null ? (int)pl.PlayerCombatState.Energy : -1;
                            int maxE = pl.PlayerCombatState != null ? pl.PlayerCombatState.MaxEnergy : -1;
                            ZLog.W("reddraw card " + inst.Id.Entry + " cost=" + (inst.EnergyCost != null ? inst.EnergyCost.GetAmountToSpend().ToString() : "?")
                                + " canplay=" + can + " why=" + why + " energy=" + energy + "/" + maxE
                                + " pile=" + (inst.Pile != null ? inst.Pile.Type.ToString() : "null"));
                        }
                        catch (Exception e3) { ZLog.W("canplay probe fail " + e3.Message); }
                    }
                    else ZLog.W("reddraw add failed " + model.Id.Entry);
                }
                Visuals.RefreshHandLayout();
                ZLog.W("reddraw done: before=" + before + " -> " + result.Count);
            }
            catch (Exception e) { ZLog.W("reddraw fail " + e.Message); }
            finally { _redDrawing = false; }
            return result;
        }

        public static bool PowerIconPrefix(object __instance, ref Godot.Texture2D __result)
            => CharPatches.PowerIcon(__instance, ref __result);

        public static bool RelicIconPrefix(MegaCrit.Sts2.Core.Models.RelicModel __instance, ref Godot.Texture2D __result)
            => CharPatches.RelicIcon(__instance, ref __result);

        public static bool RelicPoolPrefix(MegaCrit.Sts2.Core.Models.RelicModel __instance, ref MegaCrit.Sts2.Core.Models.RelicPoolModel __result)
            => CharPatches.RelicPool(__instance, ref __result);

        // 把会造成卡死的 ToyBox（巨大扭蛋）从先古事件选项里剔除
        public static void AncientOptionsPostfix(ref System.Collections.Generic.IReadOnlyList<MegaCrit.Sts2.Core.Events.EventOption> __result)
        {
            try
            {
                if (__result == null || __result.Count == 0) return;
                var keep = new System.Collections.Generic.List<MegaCrit.Sts2.Core.Events.EventOption>();
                bool removed = false;
                foreach (var opt in __result)
                {
                    if (opt != null && opt.Relic != null && opt.Relic.Id.Entry == "TOY_BOX") { removed = true; continue; }
                    keep.Add(opt);
                }
                if (!removed) return;
                if (keep.Count == 0) return;
                __result = keep;
                ZLog.W("ancient options: toybox removed, left=" + keep.Count);
            }
            catch (Exception e) { ZLog.W("ancient options patch fail " + e.Message); }
        }

        // 空放（无目标）时：允许我们的三张牌直接以"防御模式"打出
        public static bool TryPlayCardPrefix(MegaCrit.Sts2.Core.Nodes.Combat.NCardPlay __instance,
            MegaCrit.Sts2.Core.Entities.Creatures.Creature target)
        {
            try
            {
                var pi = typeof(MegaCrit.Sts2.Core.Nodes.Combat.NCardPlay).GetProperty("Card",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                var card = pi != null ? pi.GetValue(__instance) as MegaCrit.Sts2.Core.Models.CardModel : null;
                if (card == null || !(card is ZhijiCard)) return true;
                var e = card.Id.Entry;
                if (e != "DRIVE" && e != "ESCAPE" && e != "PULSE_AID") return true;
                if (target != null) return true;      // 有敌人目标 → 原流程
                bool ok = card.TryManualPlay(null);
                ZLog.W("empty-drop play ok=" + ok + " (" + e + ")");
                return false;                          // 跳过原方法的 CancelPlayCard
            }
            catch (Exception e2) { ZLog.W("tryplay patch fail " + e2.Message); return true; }
        }

        public static bool IsValidTargetPrefix(MegaCrit.Sts2.Core.Models.CardModel __instance,
            MegaCrit.Sts2.Core.Entities.Creatures.Creature target, ref bool __result)
        {
            try
            {
                if (__instance == null) return true;
                if (!(__instance is ZhijiCard)) return true;
                var e = __instance.Id.Entry;
                if (e != "DRIVE" && e != "ESCAPE" && e != "PULSE_AID") return true;
                if (target == null) { __result = true; return false; }   // 空放合法
                if (!target.IsDead) { __result = true; return false; }   // 敌人也放行
            }
            catch { }
            return true;
        }

        public static bool RelicBigIconPrefix(MegaCrit.Sts2.Core.Models.RelicModel __instance, ref Godot.Texture2D __result)
            => CharPatches.RelicBigIcon(__instance, ref __result);

        public static bool RelicDynamicDescPrefix(MegaCrit.Sts2.Core.Models.RelicModel __instance, ref MegaCrit.Sts2.Core.Localization.LocString __result)
            => CharPatches.RelicDynamicDesc(__instance, ref __result);

        static Player DebugPlayer()
        {
            try
            {
                var cm = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                var cs = cm != null ? cm.DebugOnlyGetState() : null;
                if (cs != null && cs.Players != null && cs.Players.Count > 0)
                {
                    var p0 = cs.Players[0];
                    if (p0 != null && p0.Character != null && p0.Character.Id.Entry == "ZHIJI") return p0;
                }
            }
            catch { }
            try
            {
                var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                var rs = rm != null ? rm.DebugOnlyGetState() : null;
                if (rs != null && rs.Players != null && rs.Players.Count > 0)
                {
                    var p0 = rs.Players[0];
                    if (p0 != null && p0.Character != null && p0.Character.Id.Entry == "ZHIJI") return p0;
                }
            }
            catch { }
            return null;
        }

        public static Player DebugPlayerPublic() => DebugPlayer();

        static bool IsOurPlayer(MegaCrit.Sts2.Core.Entities.Creatures.Creature c)
        {
            try
            {
                if (c == null || c.CombatState == null) return false;
                if (c.CombatState.Players == null) return false;
                foreach (var p in c.CombatState.Players)
                    if (p != null && p.Creature == c && p.Character != null && p.Character.Id.Entry == "ZHIJI") return true;
            }
            catch { }
            return false;
        }

        // 打开商人房间（引擎原生流程），卡片商品由 MerchantInventory 补丁替换成流血基础卡
        [System.ThreadStatic] static bool _merchantCtx;
        // 只有饭馆事件打开的商店才卖 DOT 卡；地图上的普通商人保持原版随机卡池
        public static bool DotShopRequested;

        public static void RequestDotShop() { DotShopRequested = true; }
        public static bool MerchantCtxPrefix(MegaCrit.Sts2.Core.Entities.Players.Player player)
        {
            try
            {
                _merchantCtx = DotShopRequested && player != null && player.Relics != null && player.Relics.Any(r => r is GoldenShroud);
                ZLog.W("merchant ctx shroud=" + _merchantCtx);
            }
            catch { _merchantCtx = false; }
            return true;
        }

        // 吱咿卡面是正方形，引擎按原版比例会留黑边：改成"等比铺满裁切"，让卡面填满卡框
        // 吱咿卡牌左上角的能量图标：换成专属图标（原版按 EnergyColorName 取铁甲图标）
        // 吱咿能量球：tint 成红金色（场景资源是原版共用，无法直接换场景）
        public static void EnergyOrbPostfix(object __result, object player)
        {
            try
            {
                if (__result == null || player == null) return;
                var pl = (MegaCrit.Sts2.Core.Entities.Players.Player)player;
                if (pl.Character == null || pl.Character.Id.Entry != "ZHIJI") return;
                var node = __result as Godot.Node;
                if (node == null) return;
                if (node is Godot.CanvasItem ci) ci.Modulate = new Godot.Color(1f, 0.72f, 0.55f, 1f);
                ZLog.W("energy orb tinted for zhiji");
            }
            catch (Exception e) { ZLog.W("energy orb tint fail " + e.Message); }
        }

        public static void CardEnergyIconPostfix(object __instance, ref Godot.Texture2D __result)
        {
            try
            {
                if (!(__instance is ZhijiCard)) return;
                var t = Art.Get("icon_energy");
                if (t != null) __result = t;
            }
            catch { }
        }

        public static void NCardPortraitPostfix(object __instance)
        {
            try
            {
                if (__instance == null) return;
                var t = __instance.GetType();
                var modelP = t.GetProperty("Model", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var model = modelP != null ? modelP.GetValue(__instance) : null;
                if (!(model is ZhijiCard)) return;
                var f = t.GetField("_portrait", BindingFlags.Instance | BindingFlags.NonPublic);
                var rect = f != null ? f.GetValue(__instance) as Godot.TextureRect : null;
                if (rect == null) return;
                rect.StretchMode = Godot.TextureRect.StretchModeEnum.KeepAspectCovered;
            }
            catch (Exception eP) { ZLog.W("card portrait fill fail " + eP.GetBaseException().Message); }
        }

        public static void NRelicCreatePostfix(MegaCrit.Sts2.Core.Models.RelicModel relic, ref object __result)
        {
            try
            {
                if (relic == null || __result == null) return;
                string key = CharPatches.RelicIconKey(relic);
                if (key == null) return;
                var tex = Art.Get(key);
                if (tex == null) return;
                var t = __result.GetType();
                var iconNode = t.GetProperty("Icon")?.GetValue(__result) as Godot.TextureRect;
                var outlineNode = t.GetProperty("Outline")?.GetValue(__result) as Godot.TextureRect;
                if (iconNode != null) iconNode.Texture = tex;
                if (outlineNode != null) outlineNode.Texture = tex;
                ZLog.W("relic node texture -> " + key + " (" + relic.GetType().Name + ")");
            }
            catch (Exception e) { ZLog.W("relic node texture fail " + e.GetBaseException().Message); }
        }

        static string VanillaSpriteFor(string typeName)
        {
            switch (typeName)
            {
                case "GoldenShroud": case "FleshStilts": return "burning_blood";
                case "CrimsonStage": case "BloodGoblet": return "blood_vial";
                case "CarvingKnife": return "book_repair_knife";
                case "EndlessPlate": return "gold_plated_cables";
                case "BleedBoard": return "blood_soaked_rose";
                case "DinnerBell": return "calling_bell";
                case "CrimsonCradle": return "burning_blood";
                case "BloodNail": return "blood_soaked_rose";
                case "Stigmata": return "blood_vial";
                case "BloodFunnel": return "blood_soaked_rose";
                case "VilePurse": return "calling_bell";
                case "HungerBell": return "calling_bell";
                case "VileCrown": return "burning_blood";
                case "VileWatch": return "calling_bell";
                case "BlackNapkin": return "blood_soaked_rose";
                case "CrimsonVisor": return "burning_blood";
                case "WarSigil": return "burning_blood";
                case "RationBag": return "gold_plated_cables";
                case "OldScythe": return "book_repair_knife";
                case "Reapstone": return "book_repair_knife";
                case "UnboundHeart": return "burning_blood";
                case "SatedStomach": return "gold_plated_cables";
                case "ShadowCloak": return "burning_blood";
                case "RedGodHeart": return "burning_blood";
                case "GuardSigil": return "gold_plated_cables";
                case "BloodHourglass": return "blood_soaked_rose";
                default: return null;
            }
        }

        public static bool RelicPackedPathPrefix(MegaCrit.Sts2.Core.Models.RelicModel __instance, ref string __result)
        {
            try
            {
                if (__instance == null) return true;
                var name = VanillaSpriteFor(__instance.GetType().Name);
                if (name == null) return true;
                __result = "res://images/atlases/relic_atlas.sprites/" + name + ".tres";
                ZLog.W("relic packed path -> " + name + " (" + __instance.GetType().Name + ")");
                return false;
            }
            catch { return true; }
        }

        public static bool RelicPackedOutlinePrefix(MegaCrit.Sts2.Core.Models.RelicModel __instance, ref string __result)
        {
            return RelicPackedPathPrefix(__instance, ref __result);
        }

        static int PressProceedButtons(Godot.Node node)
        {
            int n = 0;
            try
            {
                if (node == null) return 0;
                var tn = node.GetType().Name;
                if (tn == "NProceedButton")
                {
                    try
                    {
                        var m = node.GetType().GetMethod("OnRelease", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, System.Type.EmptyTypes, null);
                        if (m != null) { m.Invoke(node, null); n++; ZLog.W("proceed pressed " + node.Name); }
                        else
                        {
                            var em = node.GetType().GetMethod("EmitSignal", new[] { typeof(string) });
                            if (em != null) { em.Invoke(node, new object[] { "pressed" }); n++; ZLog.W("proceed emitted " + node.Name); }
                        }
                    }
                    catch (Exception e1) { ZLog.W("proceed invoke fail " + e1.GetBaseException().Message); }
                }
                foreach (var c in node.GetChildren())
                    n += PressProceedButtons(c);
            }
            catch { }
            return n;
        }

        public static void MerchantCtxPostfix()
        {
            _merchantCtx = false;
            DotShopRequested = false;
        }

        public static bool PoolMerchantPrefix(MegaCrit.Sts2.Core.Models.CardPoolModel __instance,
            ref System.Collections.Generic.IEnumerable<MegaCrit.Sts2.Core.Models.CardModel> __result)
        {
            try
            {
                if (!_merchantCtx) return true;
                if (!(__instance is ZhijiCardPool)) return true;
                var list = new System.Collections.Generic.List<MegaCrit.Sts2.Core.Models.CardModel>();
                foreach (var c in MegaCrit.Sts2.Core.Models.ModelDb.AllCards)
                {
                    var z = c as ZhijiCard;
                    if (z == null || !z.DotStyle) continue;
                    list.Add(c);   // 商人可能要求不同稀有度，全部 DOT 卡都放进池子
                }
                // 3.3.88（O-69）：补了自有 Common DOT Power「渗血」后，DOT 牌池已覆盖 Attack/Skill/Power
                // 全部类型与 Common/Uncommon/Rare 稀有度；不再从 ModelDb.AllCards 混入原版 Power 兜底。
                if (list.Count == 0) return true;
                __result = list;
                ZLog.W("merchant pool -> DOT cards n=" + list.Count);
                return false;
            }
            catch { return true; }
        }

        public static void OpenDotShop(MegaCrit.Sts2.Core.Entities.Players.Player pl)
        {
            try
            {
                var roomT = GameAsm() != null ? GameAsm().GetType("MegaCrit.Sts2.Core.Rooms.MerchantRoom", false) : null;
                if (roomT == null) { ZLog.W("openshop: no room type"); return; }
                var room = System.Activator.CreateInstance(roomT) as MegaCrit.Sts2.Core.Rooms.AbstractRoom;
                if (room == null) { ZLog.W("openshop: room create fail"); return; }
                var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                _ = rm.EnterRoom(room).ContinueWith(x => ZLog.W("openshop ok=" + (x.Status == System.Threading.Tasks.TaskStatus.RanToCompletion)
                    + (x.Exception != null ? (" err=" + x.Exception.GetBaseException().Message) : "")));
            }
            catch (Exception e) { ZLog.W("openshop fail " + e.GetBaseException().Message); }
        }

        // 奖励偏向：DOT 流玩家更容易刷到 DOT 卡；普通玩家更容易刷到咿幼年卡
        static readonly System.Random _rewardRng = new System.Random();
        // 3.3.99（A-P1 #7）奖励偏向观测值：只供 t:rare 统计（正常游戏仅自增 int / 写 set；不改变逻辑）
        static int _rbDotEligible, _rbDotInjected, _rbRareGuarded, _rbGeneralInjected, _rbUnboundInjected;
        static readonly System.Collections.Generic.HashSet<string> _rbUnboundSeenIds = new System.Collections.Generic.HashSet<string>();
        static bool _rbForceDotFallback;   // 仅 t:rbforce 回归用：强制 12% DOT 兜底命中
        static void ResetRewardBiasStats()
        {
            _rbDotEligible = 0; _rbDotInjected = 0; _rbRareGuarded = 0; _rbGeneralInjected = 0;
            _rbUnboundInjected = 0;
            _rbUnboundSeenIds.Clear();
        }
        // 奖励卡池守卫：强制只用角色卡池（3.3.86 起全是吱咿自有牌，不再混入铁甲牌）
        public static void RewardPoolPrefix(MegaCrit.Sts2.Core.Entities.Players.Player player,
            ref MegaCrit.Sts2.Core.Runs.CardCreationOptions options)
        {
            try
            {
                if (player == null || options == null) return;
                if (player.Character == null || player.Character.Id.Entry != "ZHIJI") return;
                var pool = player.Character.CardPool;
                if (pool != null) options = options.WithCardPools(new[] { pool });
            }
            catch (Exception e) { ZLog.W("reward pool guard fail " + e.Message); }
        }

        // 稀有卡限 1（3.3.5）：三选一里最多保留一张稀有，其余降为罕见。
        // 旧实现嵌在「失控模式」分支里，常态/黄金寿衣路线根本没生效。
        // 3.3.92（红队 P1）：候选池剔除非失控玩家的召唤/失控牌与红神牌（以及不可奖励的
        // 童年的终结/饥饿盛宴/Basic），否则 3 选 1 出现 2 张稀有牌时，稀有替换可能把
        // 未被门控的召唤牌塞进奖励。unboundMode=false 时 gated 卡不再进入替换池。
        static int ApplyRareCap(System.Collections.Generic.List<MegaCrit.Sts2.Core.Entities.Cards.CardCreationResult> list,
            MegaCrit.Sts2.Core.Entities.Players.Player player, string tag, bool unboundMode = false)
        {
            int replaced = 0;
            try
            {
                if (list == null || list.Count < 2) return 0;
                int rareCount = 0;
                foreach (var rr in list) { try { if (rr.Card != null && rr.Card.Rarity.ToString() == "Rare") rareCount++; } catch { } }
                if (rareCount <= 1) return 0;
                var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                var rs = rm != null ? rm.DebugOnlyGetState() : null;
                if (rs == null) return 0;
                var pool = new System.Collections.Generic.List<MegaCrit.Sts2.Core.Models.CardModel>();
                foreach (var cc in MegaCrit.Sts2.Core.Models.ModelDb.AllCards)
                {
                    var zc = cc as ZhijiCard;
                    if (zc == null || cc.Rarity.ToString() != "Uncommon") continue;
                    if (zc.RedGod) continue;
                    if (!unboundMode && _summonOnlyCards.Contains(cc.Id.Entry)) continue;
                    if (cc is ChildhoodEnd || cc is HungerFeast) continue;
                    if (cc.Rarity == MegaCrit.Sts2.Core.Entities.Cards.CardRarity.Basic) continue;
                    pool.Add(cc);
                }
                if (pool.Count == 0)
                foreach (var cc in MegaCrit.Sts2.Core.Models.ModelDb.AllCards)
                        if (cc != null && cc.Rarity.ToString() == "Uncommon" && !(cc is ZhijiCard)) pool.Add(cc);
                if (pool.Count == 0) { ZLog.W(tag + " rare cap: no uncommon pool"); return 0; }
                bool kept = false;
                for (int i = 0; i < list.Count && rareCount > 1; i++)
                {
                    try
                    {
                        if (list[i].Card == null || list[i].Card.Rarity.ToString() != "Rare") continue;
                        if (!kept) { kept = true; continue; }
                        var pick = pool[_rewardRng.Next(pool.Count)];
                        var inst = rs.CreateCard(pick, player);
                        if (inst == null) continue;
                        list[i].ModifyCard(inst);
                        rareCount--; replaced++;
                        ZLog.W(tag + " rare cap -> " + inst.Id.Entry);
                    }
                    catch { }
                }
            }
            catch (Exception e) { ZLog.W(tag + " rare cap fail " + e.Message); }
            return replaced;
        }

        public static void RewardBiasPostfix(MegaCrit.Sts2.Core.Entities.Players.Player player,
            ref System.Collections.Generic.IEnumerable<MegaCrit.Sts2.Core.Entities.Cards.CardCreationResult> __result)
        {
            try
            {
                if (player == null || __result == null) return;
                if (player.Character == null || player.Character.Id.Entry != "ZHIJI") return;
                var list = new System.Collections.Generic.List<MegaCrit.Sts2.Core.Entities.Cards.CardCreationResult>(__result);
                if (list.Count == 0) return;
                bool dot = false;
                try { dot = player.Relics != null && player.Relics.Any(r => r is GoldenShroud); } catch { }
                bool unboundMode = false;
                try { unboundMode = player.Relics != null && player.Relics.Any(r => r is UnboundHeart); } catch { }
                // 3.3.101（第 43 轮，晋升提案 P0）：第 7 级「稀缺」起关闭三处奖励注入，只保留卡池过滤
                // （RewardPoolPrefix / 失控门控 scrub）、≥2 张自有牌保底与稀有上限 1。奖励不再被
                // 失控定向槽、12% 流血兜底或 20%/35% 流派兜底改写，让原生稀有率下降真正生效。
                int ascBias = AscScale.Of(player);
                bool noInject = AscScale.NoInject(ascBias);
                ZLog.W("reward hook: cards=" + list.Count + " dotMode=" + dot + " asc=" + ascBias + " inject=" + (!noInject));
                // 未持有失控之心：奖励里不允许出现召唤/失控牌
                if (!unboundMode)
                {
                    try
                    {
                        var rmN = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                        var rsN = rmN != null ? rmN.DebugOnlyGetState() : null;
                        if (rsN != null)
                        {
                            var normalPool = new System.Collections.Generic.List<MegaCrit.Sts2.Core.Models.CardModel>();
                            foreach (var c in MegaCrit.Sts2.Core.Models.ModelDb.AllCards)
                            {
                                var zn = c as ZhijiCard;
                                if (zn == null || zn.RedGod) continue;
                                if (_summonOnlyCards.Contains(c.Id.Entry)) continue;
                                if (c is ChildhoodEnd || c is HungerFeast) continue;
                                if (c.Rarity == MegaCrit.Sts2.Core.Entities.Cards.CardRarity.Basic) continue;
                                normalPool.Add(c);
                            }
                            if (normalPool.Count > 0)
                                for (int i = 0; i < list.Count; i++)
                                {
                                    var cur = list[i].Card;
                                    if (cur == null || !_summonOnlyCards.Contains(cur.Id.Entry)) continue;
                                    var repl = normalPool[_rewardRng.Next(normalPool.Count)];
                                    var instN = rsN.CreateCard(repl, player);
                                    if (instN != null) { list[i].ModifyCard(instN); ZLog.W("reward scrub summon -> " + instN.Id.Entry); }
                                }
                        }
                    }
                    catch (Exception eScrub) { ZLog.W("reward scrub fail " + eScrub.Message); }
                }
                if (unboundMode && !noInject)
                {
                    try
                    {
                        var rmU = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                        var rsU = rmU != null ? rmU.DebugOnlyGetState() : null;
                        if (rsU != null)
                        {
                            // 3.3.99（A-P1 #7）：失控玩家定向池与 _summonOnlyCards 单一来源（24 张），
                            // 旧实现手抄 12 张，漏掉 BLOOD_CLAW/COMMAND_GUEST/DISMEMBER/GRAND_BANQUET 等。
                            var unPool = new System.Collections.Generic.List<MegaCrit.Sts2.Core.Models.CardModel>();
                            foreach (var c in MegaCrit.Sts2.Core.Models.ModelDb.AllCards)
                                if (c != null && _summonOnlyCards.Contains(c.Id.Entry)) unPool.Add(c);
                            if (unPool.Count > 0 && list.Count > 0)
                            {
                                // 只替换 1 个槽位为召唤/失控牌，其余保持原奖励池，避免"永远三四张同卡"
                                var usedU = new System.Collections.Generic.HashSet<string>();
                                foreach (var rr in list) { try { if (rr.Card != null) usedU.Add(rr.Card.Id.Entry); } catch { } }
                                int idx = _rewardRng.Next(list.Count);
                                MegaCrit.Sts2.Core.Models.CardModel pickU = null;
                                for (int t = 0; t < 20; t++)
                                {
                                    var cand = unPool[_rewardRng.Next(unPool.Count)];
                                    if (cand != null && !usedU.Contains(cand.Id.Entry)) { pickU = cand; break; }
                                }
                                if (pickU != null)
                                {
                                    var instU = rsU.CreateCard(pickU, player);
                                    if (instU != null)
                                    {
                                        list[idx].ModifyCard(instU);
                                        _rbUnboundInjected++;
                                        _rbUnboundSeenIds.Add(instU.Id.Entry);
                                        ZLog.W("unbound reward bias: 1 slot -> " + instU.Id.Entry);
                                    }
                                }
                                ZLog.W("unbound reward mixed: " + list.Count + " cards");
                            }
                        }
                    }
                    catch (Exception eUR) { ZLog.W("unbound reward pool fail " + eUR.Message); }
                }
                // 全模式稀有卡限 1（3.3.5；3.3.92 带上失控门控，替换池不再漏召唤牌）
                try { ApplyRareCap(list, player, "reward", unboundMode); } catch { }
                // 保底：3 选 1 中至少 2 张是吱咿专属卡（用原版牌占位则替换）
                try
                {
                    int own = 0;
                    foreach (var r in list) if (r.Card is ZhijiCard) own++;
                    if (own < 2 && list.Count >= 2)
                    {
                        var rmG = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                        var rsG = rmG != null ? rmG.DebugOnlyGetState() : null;
                        if (rsG != null)
                        {
                            var ownPool = new System.Collections.Generic.List<MegaCrit.Sts2.Core.Models.CardModel>();
                            foreach (var c in MegaCrit.Sts2.Core.Models.ModelDb.AllCards)
                            {
                                var z = c as ZhijiCard;
                                if (z == null || z.RedGod) continue;
                                if (!unboundMode && _summonOnlyCards.Contains(c.Id.Entry)) continue;
                                if (c is ChildhoodEnd || c is HungerFeast) continue;
                                if (c.Rarity == MegaCrit.Sts2.Core.Entities.Cards.CardRarity.Basic) continue;
                                ownPool.Add(c);
                            }
                            var used = new System.Collections.Generic.HashSet<string>();
                            foreach (var r in list) { try { if (r.Card != null) used.Add(r.Card.Id.Entry); } catch { } }
                            for (int i = 0; i < list.Count && own < 2; i++)
                            {
                                if (list[i].Card is ZhijiCard) continue;
                                MegaCrit.Sts2.Core.Models.CardModel pickG = null;
                                for (int tryN = 0; tryN < 12; tryN++)
                                {
                                    var cand = ownPool[_rewardRng.Next(ownPool.Count)];
                                    if (cand == null || used.Contains(cand.Id.Entry)) continue;
                                    pickG = cand; break;
                                }
                                if (pickG == null) continue;
                                var instG = rsG.CreateCard(pickG, player);
                                if (instG == null) continue;
                                list[i].ModifyCard(instG);
                                used.Add(instG.Id.Entry);
                                own++;
                                ZLog.W("reward guarantee: slot " + i + " -> " + instG.Id.Entry);
                            }
                        }
                    }
                }
                catch (Exception eG) { ZLog.W("reward guarantee fail " + eG.Message); }
                // 3.3.99（A-P1 #7）：拆 hasDot / hasTarget。
                // 旧实现只维护 hasTarget，而 !dot 的 hasTarget 会在奖励里出现任意一张非 DOT 吱咿牌时
                // 立刻 return（保证机制至少给 2 张吱咿牌，所以几乎必然成立）：真正缺 DOT 的奖励反而
                // 永远掷不到 12% DOT 兜底；只有「全是 DOT/原版牌」的奖励才进入该分支，且注入成功就
                // return 吞掉 20% 兜底。现在：12% 兜底在 !dot && !hasDot 时先独立掷骰、只替换一个槽位，
                // 之后再按 hasTarget 决定是否进入 20%/35% 兜底。
                bool hasDot = false, hasTarget = false;
                foreach (var r in list)
                {
                    var z = r.Card as ZhijiCard;
                    if (z == null || z.RedGod) continue;
                    if (z.DotStyle) hasDot = true;
                    if (dot ? z.DotStyle : !z.DotStyle) hasTarget = true;
                }
                // 3.3.99（B-P2 #4）：12% DOT 与 20%/35% 兜底注入都在 ApplyRareCap 之后执行；
                // 旧代码可能把一张稀有 DOT 塞进已有一张稀有的奖励里，制造第二张稀有（t:rare 200 次
                // 没撞上只是概率低）。按注入前是否已有稀有过热过滤候选池，保住「最多 1 张稀有」。
                bool hasRareNow = false;
                foreach (var r in list) { try { if (r.Card != null && r.Card.Rarity.ToString() == "Rare") hasRareNow = true; } catch { } }
                // 没选饭馆事件的玩家也能玩流血：奖励缺 DOT 时 12% 概率直接把一张 DOT 卡塞进奖励
                if (!dot && !hasDot && !noInject)
                {
                    _rbDotEligible++;
                    if (_rbForceDotFallback || _rewardRng.NextDouble() < 0.12)
                    {
                        var dotPool = new System.Collections.Generic.List<MegaCrit.Sts2.Core.Models.CardModel>();
                        foreach (var c in MegaCrit.Sts2.Core.Models.ModelDb.AllCards)
                        {
                            var z = c as ZhijiCard;
                            if (z == null || !z.DotStyle || z.RedGod) continue;
                            if (!unboundMode && _summonOnlyCards.Contains(c.Id.Entry)) continue;
                            if (c is ChildhoodEnd || c is HungerFeast) continue;
                            if (c.Rarity == MegaCrit.Sts2.Core.Entities.Cards.CardRarity.Basic) continue;
                            if (hasRareNow && c.Rarity == MegaCrit.Sts2.Core.Entities.Cards.CardRarity.Rare) { _rbRareGuarded++; continue; }
                            dotPool.Add(c);
                        }
                        if (dotPool.Count > 0)
                        {
                            var rmD = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                            var rsD = rmD != null ? rmD.DebugOnlyGetState() : null;
                            if (rsD != null)
                            {
                                var instD = rsD.CreateCard(dotPool[_rewardRng.Next(dotPool.Count)], player);
                                if (instD != null)
                                {
                                    list[_rewardRng.Next(list.Count)].ModifyCard(instD);
                                    __result = list;
                                    _rbDotInjected++;
                                    ZLog.W("reward bias injected: " + instD.Id.Entry + " (dot=True, no-dot fallback)");
                                }
                            }
                        }
                    }
                }
                if (hasTarget) return;
                // 3.3.101（晋升 P0）：进阶 7+ 连 20%/35% 兜底注入也关闭（dotEligible/dotFallback 均为 0）。
                if (noInject) return;
                if (_rewardRng.NextDouble() > (dot ? 0.35 : 0.2)) return;
                var pool = new System.Collections.Generic.List<MegaCrit.Sts2.Core.Models.CardModel>();
                foreach (var c in MegaCrit.Sts2.Core.Models.ModelDb.AllCards)
                {
                    var z = c as ZhijiCard;
                    if (z == null || z.RedGod) continue;
                    // 3.3.92（红队 P1）：兜底注入同样必须遵守失控门控，否则 20%/35% 概率把
                    // 未持有的召唤/失控牌直接塞进奖励（t:rare 实测 gated=1）。
                    if (!unboundMode && _summonOnlyCards.Contains(c.Id.Entry)) continue;
                    if (c is ChildhoodEnd || c is HungerFeast) continue;
                    if (c.Rarity == MegaCrit.Sts2.Core.Entities.Cards.CardRarity.Basic) continue;
                    if (hasRareNow && c.Rarity == MegaCrit.Sts2.Core.Entities.Cards.CardRarity.Rare) { _rbRareGuarded++; continue; }
                    if (dot && z.DotStyle) pool.Add(c);
                    if (!dot && !z.DotStyle) pool.Add(c);
                }
                if (pool.Count == 0) return;
                int pick = _rewardRng.Next(pool.Count);
                int slot = _rewardRng.Next(list.Count);
                var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                var rs = rm != null ? rm.DebugOnlyGetState() : null;
                if (rs == null) return;
                var inst = rs.CreateCard(pool[pick], player);
                if (inst == null) return;
                list[slot].ModifyCard(inst);
                __result = list;
                _rbGeneralInjected++;
                ZLog.W("reward bias injected: " + inst.Id.Entry + " (dot=" + dot + ")");
            }
            catch (Exception e) { ZLog.W("reward bias fail " + e.Message); }
        }

        // 跑局期间是否吱咿（缓存兜底）
        // 事件在"房间切换中"生成选项时，RunManager.DebugOnlyGetState() 偶尔拿不到玩家，
        // 旧实现直接 return false，导致事件劫持被跳过、显示成原版事件（玩家看到的就是"事件出 bug"）。
        static volatile bool _zhijiRunCached;

        static bool IsZhijiRun()
        {
            try
            {
                var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                var rs = rm != null ? rm.DebugOnlyGetState() : null;
                if (rs == null || rs.Players == null || rs.Players.Count == 0) return _zhijiRunCached;
                var p = rs.Players[0];
                bool ok = p != null && p.Character != null && p.Character.Id.Entry == "ZHIJI";
                _zhijiRunCached = ok;      // 拿到状态就以它为准（非吱咿会立刻清掉缓存）
                return ok;
            }
            catch { return _zhijiRunCached; }
        }

        static bool _forceHatchCached;

        public static bool ForceHatchCached => _forceHatchCached;
        static bool _forceRedHeartCached;
        static bool _redHeartArtActive;
        static bool _settingPortrait;
        public static bool ForceRedHeartCached => _forceRedHeartCached;
        public static System.Type GameAsmType(string name)
        {
            try { var a = GameAsm(); return a != null ? a.GetType(name, false) : null; } catch { return null; }
        }
        public static bool RedHeartArtActive => _redHeartArtActive;

        // 命令文本被统一转小写，按名字找类型时必须忽略大小写
        static Type FindGameTypeCI(string shortName)
        {
            try
            {
                var asm = GameAsm();
                if (asm == null) return null;
                foreach (var t in asm.GetTypes())
                {
                    if (t == null) continue;
                    if (string.Equals(t.Name, shortName, StringComparison.OrdinalIgnoreCase)) return t;
                }
            }
            catch { }
            return null;
        }

        public static bool ShouldForceRedGodHeart(MegaCrit.Sts2.Core.Models.EventModel ev)
        {
            try
            {
                if (!IsZhijiRun()) return false;
                if (ev != null)
                {
                    // 3.3.17：原来只在 DenseVegetation/SunkenTreasury 两个宿主上劫持，
                    // 但第二层事件是 50+ 个里随机抽，实测两局长跑（共 8 个事件房）一次都没抽到，
                    // 等于玩家几乎遇不到红神之心。改为：非远古/开局祝福类事件都可以劫持
                    //（与第一层「孵化」的策略一致）。
                    var host = ev.GetType().FullName ?? "";
                    if (host.Contains("Ancient") || host.Contains("Neow") || host.Contains("Deprecated")) return false;
                    if (host.Contains("MockEventModel")) return false;
                }
                var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                var rs = rm != null ? rm.DebugOnlyGetState() : null;
                var pl = rs != null && rs.Players != null && rs.Players.Count > 0 ? rs.Players[0] : null;
                if (pl == null) return false;
                bool hasHeart = false, hasRG = false;
                if (pl.Relics != null) foreach (var r in pl.Relics) { if (r is UnboundHeart) hasHeart = true; if (r is RedGodHeart) hasRG = true; }
                ZLog.W("red heart check hasHeart=" + hasHeart + " hasRG=" + hasRG + " cached=" + _forceRedHeartCached);
                if (!hasHeart || (hasRG && !_forceRedHeartCached)) return false;
                var st = ZhijiStore.Of(pl);
                if (st == null) return false;
                _redHeartArtActive = true;
                if (_forceRedHeartCached) return true;
                if (!ZhijiRun.Has(pl, ZhijiRun.HatchSeen)) { _redHeartArtActive = false; return false; }
                int act = 1;
                try { act = pl.RunState.CurrentActIndex; } catch { }
                return act == 1 && !st.RedHeartDone && !ZhijiRun.Has(pl, ZhijiRun.RedHeartDone);
            }
            catch { }
            return false;
        }

        // 3.3.80（第 22 轮）：第三层「红神余宴」——持有红神之心且本局未完成时，
        // 第三层任意非远古事件都被劫持为余宴；完成一次后恢复宿主原事件。
        public static bool ShouldForceRedFeast(MegaCrit.Sts2.Core.Models.EventModel ev)
        {
            try
            {
                if (!IsZhijiRun()) return false;
                if (ev != null)
                {
                    var host = ev.GetType().FullName ?? "";
                    if (host.Contains("Ancient") || host.Contains("Neow") || host.Contains("Deprecated")) return false;
                    if (host.Contains("MockEventModel")) return false;
                }
                var rmF = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                var rsF = rmF != null ? rmF.DebugOnlyGetState() : null;
                var plF = rsF != null && rsF.Players != null && rsF.Players.Count > 0 ? rsF.Players[0] : null;
                if (plF == null) return false;
                bool hasRG = false;
                if (plF.Relics != null) foreach (var r in plF.Relics) if (r is RedGodHeart) { hasRG = true; break; }
                int act = -1;
                try { act = plF.RunState.CurrentActIndex; } catch { }
                bool done = ZhijiRun.Has(plF, ZhijiRun.RedFeastDone);
                bool ok = RedAfterFeastEvent.Eligible(act, hasRG, done);
                if (ok) _redHeartArtActive = true;
                return ok;
            }
            catch { }
            return false;
        }

        static void RefreshForceHatchCache()
        {
            try
            {
                var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                var rs = rm != null ? rm.DebugOnlyGetState() : null;
                var pl = rs != null && rs.Players != null && rs.Players.Count > 0 ? rs.Players[0] : null;
                if (pl == null) return;
                bool hasRelic = false;
                if (pl.Relics != null) foreach (var r in pl.Relics) if (r is UnboundHeart) { hasRelic = true; break; }
                _forceHatchCached = !hasRelic && !ZhijiRun.Has(pl, ZhijiRun.HatchSeen);
            }
            catch { }
        }

        public static void PowerExhaustPostfix(MegaCrit.Sts2.Core.Models.CardModel __instance,
            ref MegaCrit.Sts2.Core.Entities.Cards.CardLocation __result)
        {
            try
            {
                if (__instance == null) return;
                if (!(__instance is ZhijiCard)) return;
                if (__instance.Type != MegaCrit.Sts2.Core.Entities.Cards.CardType.Power) return;
                __result = new MegaCrit.Sts2.Core.Entities.Cards.CardLocation(__instance.Owner,
                    MegaCrit.Sts2.Core.Entities.Cards.PileType.Exhaust,
                    MegaCrit.Sts2.Core.Entities.Cards.CardPilePosition.Bottom);
            }
            catch { }
        }

        static readonly Dictionary<string, string> PowerArtMap = new Dictionary<string, string>
        {
            {"PulsePower","pulse_aid"}, {"HungerPower","hunger_feast"}, {"FeastPower","blood_feast"},
            {"StandPower","escape"}, {"FaminePower","hunger_echo"}, {"BloodThirstPower","blood_let"},
            {"ResonancePower","blood_resonance"}, {"LeftoverPower","leftover_use"},
            {"CommandPower","command_guest"}, {"DodgeChancePower","dodge_instinct"}, {"BloodTidePower","blood_tide"},
            {"DodgeRetortPower","dodge_instinct"}, {"ForetellPower","dodge_instinct"},
            {"BleedInstinctPower","bleed_instinct"}, {"HungerRhythmPower","hunger_rhythm"},
            {"VileResonancePower","vile_resonance"}, {"HungerPactPower","hunger_pact"},
            {"GluttonInstinctPower","glutton_instinct"}, {"BleedCapPower","blood_vessel"},
            {"BloodEchoPower","blood_echo"}, {"BleedSeepPower","bleed_seep"},
            {"VileLoopPower","vile_loop"}, {"VileThingPower","vile_resonance"},
            {"CravingPower","feast_call"}, {"ReapPower","harvest"}, {"BleedPower","blood_let"},
        };

        public static void PowerNodeIconPostfix(object __instance)
        {
            try
            {
                if (__instance == null) return;
                var t = __instance.GetType();
                var modelProp = t.GetProperty("Model");
                var model = modelProp != null ? modelProp.GetValue(__instance) : null;
                if (model == null) return;
                string tn = model.GetType().Name;
                // 优先使用专门生成的 buff 图标（icon_buff_<snake>）
                string tnNo = tn.EndsWith("Power") ? tn.Substring(0, tn.Length - 5) : tn;
                string snake = System.Text.RegularExpressions.Regex.Replace(tnNo, "(?<!^)([A-Z])", "_$1").ToLowerInvariant();
                string key = "icon_buff_" + snake;
                var iconTex = Art.Get(key);
                if (iconTex == null && !PowerArtMap.TryGetValue(tn, out key)) return;
                var tex = iconTex != null ? iconTex : Art.Get(key);
                if (tex == null) return;
                var iconProp = t.GetField("_icon", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                var icon = iconProp != null ? iconProp.GetValue(__instance) as Godot.TextureRect : null;
                if (icon == null)
                {
                    var node = __instance as Godot.Node;
                    if (node != null) icon = node.GetNodeOrNull<Godot.TextureRect>("%Icon");
                }
                if (icon != null) icon.Texture = tex;
            }
            catch { }
        }

        public static void PowerIconPostfix(object __instance, ref string __result)
        {
            try
            {
                if (__instance == null) return;
                var tn = __instance.GetType().FullName ?? "";
                if (!tn.StartsWith("Zhiji.")) return;
                // 我们的能力牌使用原版图标，避免缺图导致 HUD 不显示
                __result = MegaCrit.Sts2.Core.Helpers.ImageHelper.GetImagePath("powers/strength.png");
            }
            catch { }
        }

        // 3.3.90（第 33 轮）：自有药水图标走本地 art（pkg/zhiji/art/potion_*.png）。
        // 原版药水仍走 PotionModel 原路径（pck 图集）；找不到本地图时退回原逻辑并记一次日志。
        public static bool PotionImagePrefix(MegaCrit.Sts2.Core.Models.PotionModel __instance, ref Godot.Texture2D __result)
        {
            try
            {
                var zp = __instance as ZhijiPotion;
                if (zp == null) return true;
                var tex = Art.Get(zp.IconName);
                if (tex == null)
                {
                    if (!_potionIconWarned.Contains(zp.IconName))
                    {
                        _potionIconWarned.Add(zp.IconName);
                        ZLog.W("potion icon missing " + zp.IconName + " (fallback)");
                    }
                    return true;
                }
                __result = tex;
                return false;
            }
            catch { return true; }
        }
        static readonly HashSet<string> _potionIconWarned = new HashSet<string>();

        // 3.3.100（第 42 轮）：药水池描边——原版 PotionModel.Outline 读 potion_outline_atlas，自建药水无该资源。
        // get_Outline 前缀返回 art/potion_<id>_outline.png（128px 白色剪影，PotionLab 会用池色染色）。
        public static bool PotionOutlinePrefix(MegaCrit.Sts2.Core.Models.PotionModel __instance, ref Godot.Texture2D __result)
        {
            try
            {
                var zp = __instance as ZhijiPotion;
                if (zp == null) return true;
                var tex = Art.Get(zp.IconName + "_outline");
                if (tex == null)
                {
                    if (!_potionOutlineWarned.Contains(zp.IconName))
                    {
                        _potionOutlineWarned.Add(zp.IconName);
                        ZLog.W("potion outline missing " + zp.IconName + "_outline (fallback null)");
                    }
                    return true;
                }
                __result = tex;
                return false;
            }
            catch { return true; }
        }
        static readonly HashSet<string> _potionOutlineWarned = new HashSet<string>();

        static long _lastRunTick;
        public static void NRunProcessPostfix()
        {
            try
            {
                long now = System.Environment.TickCount64;
                if (now - _lastRunTick < 500) return;
                _lastRunTick = now;
                Visuals.EventArtTickPublic();
            }
            catch { }
        }

        public static void EventRoomReadyPostfix(MegaCrit.Sts2.Core.Nodes.Rooms.NEventRoom __instance)
        {
            try
            {
                if (__instance == null) return;
                var f = __instance.GetType().GetField("_event", BindingFlags.NonPublic | BindingFlags.Instance);
                var model = f != null ? f.GetValue(__instance) as MegaCrit.Sts2.Core.Models.EventModel : null;
                bool force = model != null && (ShouldForceRedGodHeart(model) || ShouldForceRedFeast(model) || ShouldForceHatchLate(model) || ShouldForceNightStall(model));
                // 3.3.80：红神之心/余宴的事件底图只在事件被劫持时显示，离开后不再污染后续事件房间
                //（此前 _redHeartArtActive 置 true 后从不复位，红神之心之后的任意事件都会沿用红心底图）。
                _redHeartArtActive = force;
                ZLog.W("event room ready host=" + (model != null ? model.GetType().Name : "null") + " force=" + force);
                if (!force) return;
                var tree = Godot.Engine.GetMainLoop() as Godot.SceneTree;
                if (tree == null) return;
                var t = new Godot.Timer(); t.WaitTime = 0.25; t.OneShot = true;
                t.Timeout += () =>
                {
                    try
                    {
                        if (__instance == null || !Godot.GodotObject.IsInstanceValid(__instance)) { ZLog.W("event art timer skipped (room freed)"); return; }
                        ApplyEventArt(__instance);
                    }
                    catch { }
                };
                tree.Root.CallDeferred(Godot.Node.MethodName.AddChild, t);
            }
            catch (Exception e) { ZLog.W("event ready fail " + e.Message); }
        }

        static void ApplyEventArt(MegaCrit.Sts2.Core.Nodes.Rooms.NEventRoom room)
        {
            try
            {
                // 关键：本方法会由 0.25s 定时器回调（房间可能已释放），未校验就访问会原生崩溃
                if (room == null || !Godot.GodotObject.IsInstanceValid(room)) { ZLog.W("event art skipped (room freed)"); return; }
                var tex = Art.Get("event_red_heart");
                if (tex == null) { ZLog.W("event art missing"); return; }
                try { if (room.VfxContainer != null) room.VfxContainer.Visible = false; } catch { }
                int applied = 0, seen = 0;
                var stack = new Stack<Godot.Node>();
                stack.Push(room);
                while (stack.Count > 0)
                {
                    var n = stack.Pop();
                    if (n == null || !Godot.GodotObject.IsInstanceValid(n)) continue;
                    foreach (var ch in n.GetChildren()) if (ch is Godot.Node cn) stack.Push(cn);
                    if (n is Godot.TextureRect tr && tr.Texture != null && tr.Size.X > 200)
                    {
                        seen++;
                        ZLog.W("event tex " + tr.Name + " size=" + tr.Size + " parent=" + tr.GetParent()?.Name);
                        tr.Texture = tex; applied++;
                        // 隐藏同一布局下原版事件的其他大图层（尖刺/背景特效）
                        try
                        {
                            var par = tr.GetParent();
                            if (par != null)
                                foreach (var sib in par.GetChildren())
                                {
                                    if (sib is Godot.CanvasItem ci && ci != tr)
                                    {
                                        var nm = ci.Name.ToString().ToLower();
                                        bool big = ci is Godot.Control cc && (cc.Size.X > 500 || cc.Size.Y > 400);
                                        if (big || nm.Contains("vfx") || nm.Contains("fx") || nm.Contains("bg") || nm.Contains("spike") || nm.Contains("particle"))
                                        {
                                            ci.Visible = false;
                                            ZLog.W("event art hide sibling " + ci.Name);
                                        }
                                    }
                                }
                        }
                        catch { }
                    }
                }
                // 隐藏原版场景的前景剪影 / 特效层（与 Visuals 周期路径共用同一实现）
                int hid = Visuals.HideVanillaEventDecor(room, true);
                ZLog.W("event art applied=" + applied + " candidates=" + seen + " hiddenScene=" + hid);
            }
            catch (Exception e) { ZLog.W("event art apply fail " + e.Message); }
        }

        public static bool EventPortraitPrefix(MegaCrit.Sts2.Core.Nodes.Rooms.NEventRoom __instance)
        {
            try
            {
                if (__instance == null || _settingPortrait) return true;
                if (!_redHeartArtActive)
                {
                    try
                    {
                        var f = __instance.GetType().GetField("_event", BindingFlags.NonPublic | BindingFlags.Instance);
                        var model = f != null ? f.GetValue(__instance) as MegaCrit.Sts2.Core.Models.EventModel : null;
                        if (model != null && (ShouldForceRedGodHeart(model) || ShouldForceRedFeast(model) || ShouldForceHatchLate(model) || ShouldForceNightStall(model))) _redHeartArtActive = true;
                    }
                    catch { }
                }
                if (!_redHeartArtActive) return true;
                var tex = Art.Get("event_red_heart");
                if (tex == null) return true;
                _settingPortrait = true;
                try { __instance.SetPortrait(tex); } finally { _settingPortrait = false; }
                ZLog.W("red heart event portrait applied");
                return false;
            }
            catch (Exception e) { ZLog.W("event portrait fail " + e.Message); return true; }
        }

        public static void PowerDescPostfix(MegaCrit.Sts2.Core.Models.PowerModel __instance, ref MegaCrit.Sts2.Core.Localization.LocString __result)
        {
            try
            {
                if (__instance == null) return;
                if (__instance.GetType().Name != "DieForYouPower") return;
                __result = new MegaCrit.Sts2.Core.Localization.LocString("powers", "die_for_you.description");
            }
            catch { }
        }

        // 3.3.86：召唤物公开名——普通「血肉」、持有红神之心后「眷属」。
        // 旧实现只判断 __instance.Player（宠物 Osty 的 Player 为 null，应查 PetOwner），
        // 导致战斗名牌/日志仍显示原版怪物名「Osty」。引擎内部 Id 不改。
        static string ZhijiOstyName(MegaCrit.Sts2.Core.Entities.Creatures.Creature c, out bool matched)
        {
            matched = false;
            try
            {
                if (c == null || c.Monster == null) return null;
                if (c.Monster.GetType().Name != "Osty") return null;
                var pl = c.Player ?? c.PetOwner;
                if (pl == null || pl.Character == null || pl.Character.Id.Entry != "ZHIJI") return null;
                matched = true;
                bool heart = false;
                try { heart = pl.Relics != null && pl.Relics.Any(r => r is RedGodHeart); } catch { }
                return heart ? "眷属" : "血肉";
            }
            catch { return null; }
        }

        public static void CreatureNamePostfix(MegaCrit.Sts2.Core.Entities.Creatures.Creature __instance, ref string __result)
        {
            try
            {
                bool matched;
                var nm = ZhijiOstyName(__instance, out matched);
                if (matched && nm != null) __result = nm;
            }
            catch { }
        }

        public static void CreatureLogNamePostfix(MegaCrit.Sts2.Core.Entities.Creatures.Creature __instance, ref string __result)
        {
            try
            {
                bool matched;
                var nm = ZhijiOstyName(__instance, out matched);
                if (matched && nm != null) __result = nm;
            }
            catch { }
        }

        public static void EnchantIconPostfix(object __instance, ref string __result)
        {
            try
            {
                if (__instance is UnboundRage)
                    __result = MegaCrit.Sts2.Core.Helpers.ImageHelper.GetImagePath("enchantments/sharp.png");
            }
            catch { }
        }

        // 3.3.115（P1）：第二幕「夜宵摊」强制。纯函数资格见 NightStallEvent.Eligible：
        // act==1 && !UnboundHeart && !RedGodHeart && !RedHeartDone(flag 或状态) && !NightStallDone。
        // 只对 vanilla 非远古事件强制；13 个 mod 专属宿主（Diner=WoodCarvings、TabletOfTruth/DollRoom/…/Hatch 三宿主）
        // 显式让位，不抢已有 mod 事件（保证性弱于原提案，但不抢内容）；远古/涅奥/废弃/Mock 不触发。
        static readonly string[] _nightStallExcludedHosts =
        {
            DinerEvent.Hijacked, RedCradleEvent.Hijacked, RedChurchEvent.Hijacked, CrimsonAltarEvent.Hijacked,
            VileMarketEvent.Hijacked, AfterimageForkEvent.Hijacked, BloodGiftEvent.Hijacked, HungerTheaterEvent.Hijacked,
            WarCouncilEvent.Hijacked, HarvestFestivalEvent.Hijacked,
            HatchEvent.Hijacked, HatchEvent.HijackedB, HatchEvent.HijackedC
        };

        public static bool ShouldForceNightStall(MegaCrit.Sts2.Core.Models.EventModel ev)
        {
            try
            {
                if (!IsZhijiRun()) return false;
                if (ev != null)
                {
                    var host = ev.GetType().FullName ?? "";
                    if (host.IndexOf("Ancient", StringComparison.OrdinalIgnoreCase) >= 0
                        || host.IndexOf("Neow", StringComparison.OrdinalIgnoreCase) >= 0
                        || host.IndexOf("Deprecated", StringComparison.OrdinalIgnoreCase) >= 0
                        || host.IndexOf("MockEventModel", StringComparison.OrdinalIgnoreCase) >= 0) return false;
                    foreach (var ex in _nightStallExcludedHosts)
                        if (host == ex) return false;
                }
                var rmN = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                var rsN = rmN != null ? rmN.DebugOnlyGetState() : null;
                var plN = rsN != null && rsN.Players != null && rsN.Players.Count > 0 ? rsN.Players[0] : null;
                if (plN == null) return false;
                bool hasUH = false, hasRG = false;
                if (plN.Relics != null)
                    foreach (var rN in plN.Relics)
                    {
                        if (rN is UnboundHeart) hasUH = true;
                        if (rN is RedGodHeart) hasRG = true;
                    }
                int act = -1;
                try { act = plN.RunState != null ? plN.RunState.CurrentActIndex : -1; } catch { }
                bool redDone = ZhijiRun.Has(plN, ZhijiRun.RedHeartDone);
                try { var stN = ZhijiStore.Of(plN); if (stN != null && stN.RedHeartDone) redDone = true; } catch { }
                bool ok = NightStallEvent.Eligible(act, hasUH, hasRG, redDone, ZhijiRun.Has(plN, ZhijiRun.NightStallDone));
                if (ok) _redHeartArtActive = true;
                return ok;
            }
            catch { }
            return false;
        }

        public static bool ShouldForceHatch(MegaCrit.Sts2.Core.Models.EventModel ev)
        {
            try
            {
                if (!IsZhijiRun()) return false;
                if (ev != null)
                {
                    var tn = ev.GetType().FullName ?? "";
                    if (tn.Contains("Ancient") || tn.Contains("Neow")) return false;   // 不抢开局祝福事件
                }
                var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                var rs = rm != null ? rm.DebugOnlyGetState() : null;
                var pl = rs != null && rs.Players != null && rs.Players.Count > 0 ? rs.Players[0] : null;
                if (pl == null) return false;
                if (pl.Relics != null) foreach (var r in pl.Relics) if (r is UnboundHeart) return false;
                if (ZhijiRun.Has(pl, ZhijiRun.HatchSeen)) return false;
                // 用缓存前先刷新，避免开局缓存为 true 后一直把之后的事件标题盖成「孵化完成」
                try { RefreshForceHatchCache(); } catch { }
                if (_forceHatchCached) return true;
                int actH = 0;
                try { actH = pl.RunState.CurrentActIndex; } catch { }
                return actH == 0;   // 红神的摇篮只在第一层出现一次
            }
            catch { }
            return false;
        }

        // 3.3.97（并行内容提案 P0）：拒绝「孵化完成」后，本幕下一个非远古/Neow 事件 →「孵化·余温」。
        // 晚签=失控之心+全牌组附魔+1 张召唤牌、失去 10% 最大生命；熄火=+25 金+回复 8% 最大生命。
        public static bool ShouldForceHatchLate(MegaCrit.Sts2.Core.Models.EventModel ev)
        {
            try
            {
                if (!IsZhijiRun()) return false;
                if (ev != null)
                {
                    var tn = ev.GetType().FullName ?? "";
                    if (tn.Contains("Ancient") || tn.Contains("Neow") || tn.Contains("Deprecated")) return false;
                    if (tn.Contains("MockEventModel")) return false;
                }
                var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                var rs = rm != null ? rm.DebugOnlyGetState() : null;
                var pl = rs != null && rs.Players != null && rs.Players.Count > 0 ? rs.Players[0] : null;
                if (pl == null) return false;
                bool hasHeart = false;
                if (pl.Relics != null) foreach (var r in pl.Relics) if (r is UnboundHeart) { hasHeart = true; break; }
                int act = -1;
                try { act = pl.RunState.CurrentActIndex; } catch { }
                bool ok = HatchLateEvent.Eligible(act, hasHeart,
                    ZhijiRun.Has(pl, ZhijiRun.HatchSeen), ZhijiRun.Has(pl, ZhijiRun.HatchRefused), ZhijiRun.Has(pl, ZhijiRun.HatchLateDone));
                if (ok) _redHeartArtActive = true;
                return ok;
            }
            catch { }
            return false;
        }

        public static bool HatchForceOptionsPrefix(MegaCrit.Sts2.Core.Models.EventModel __instance,
            ref System.Collections.Generic.IReadOnlyList<MegaCrit.Sts2.Core.Events.EventOption> __result)
        {
            try
            {
                // 3.3.82：三连事件（余宴 → 红神之心 → 孵化）只从本包装层统一替换选项。
                // 3.3.80 修复前红神之心只挂在 3 个孵化宿主的具体方法上，第二层真实事件池
                // （Hive + 共享事件）不含这三个宿主 → 正常流程永远拿不到红神之心。
                if (__instance != null && ShouldForceRedFeast(__instance))
                {
                    __result = RedAfterFeastEvent.BuildOptions(__instance);
                    return false;
                }
                if (__instance != null && ShouldForceRedGodHeart(__instance))
                {
                    __result = RedGodHeartEvent.BuildOptions(__instance);
                    return false;
                }
                // 3.3.115（P1）：夜宵摊——第二幕、非红神线（无失控之心/红神之心/未完成红心）、未做过；放红心后。
                if (__instance != null && ShouldForceNightStall(__instance))
                {
                    __result = NightStallEvent.BuildOptions(__instance);
                    return false;
                }
                if (__instance != null && ShouldForceHatch(__instance))
                {
                    __result = HatchEvent.BuildOptions(__instance);
                    return false;
                }
                if (__instance != null && ShouldForceHatchLate(__instance))
                {
                    __result = HatchLateEvent.BuildOptions(__instance);
                    return false;
                }
            }
            catch (Exception e) { ZLog.W("hatch force fail " + e.Message); }
            return true;
        }

        public static bool DinerTitlePrefix(MegaCrit.Sts2.Core.Models.EventModel __instance, ref MegaCrit.Sts2.Core.Localization.LocString __result)
        {
            try
            {
                if (__instance != null)
                {
                    var fn = __instance.GetType().FullName;
                    if (!IsZhijiRun()) return true;
                    if (ShouldForceRedGodHeart(__instance)) { __result = RedGodHeartEvent.Title(); return false; }
                    if (ShouldForceNightStall(__instance)) { __result = NightStallEvent.Title(); return false; }
                    if (ShouldForceHatch(__instance)) { __result = HatchEvent.Title(); return false; }
                    if (ShouldForceHatchLate(__instance)) { __result = HatchLateEvent.Title(); return false; }
                    if (ShouldForceRedFeast(__instance)) { __result = RedAfterFeastEvent.Title(); return false; }
                    if (fn == DinerEvent.Hijacked) { __result = DinerEvent.Title(); return false; }
                    if (fn == RedCradleEvent.Hijacked) { __result = RedCradleEvent.Title(); return false; }
                    if (fn == RedChurchEvent.Hijacked) { __result = RedChurchEvent.Title(); return false; }
                    if (fn == CrimsonAltarEvent.Hijacked) { __result = CrimsonAltarEvent.Title(); return false; }
                    if (fn == VileMarketEvent.Hijacked) { __result = VileMarketEvent.Title(); return false; }
                    if (fn == AfterimageForkEvent.Hijacked) { __result = AfterimageForkEvent.Title(); return false; }
                    if (fn == BloodGiftEvent.Hijacked) { __result = BloodGiftEvent.Title(); return false; }
                    if (fn == HungerTheaterEvent.Hijacked) { __result = HungerTheaterEvent.Title(); return false; }
                    if (fn == WarCouncilEvent.Hijacked) { __result = WarCouncilEvent.Title(); return false; }
                    if (fn == HarvestFestivalEvent.Hijacked) { __result = HarvestFestivalEvent.Title(); return false; }
                }
            }
            catch { }
            return true;
        }

        public static bool DinerDescPrefix(MegaCrit.Sts2.Core.Models.EventModel __instance, ref MegaCrit.Sts2.Core.Localization.LocString __result)
        {
            try
            {
                if (__instance != null)
                {
                    var fn = __instance.GetType().FullName;
                    if (!IsZhijiRun()) return true;
                    if (ShouldForceRedGodHeart(__instance)) { __result = RedGodHeartEvent.InitialDescription(); return false; }
                    if (ShouldForceNightStall(__instance)) { __result = NightStallEvent.InitialDescription(); return false; }
                    if (ShouldForceHatch(__instance)) { __result = HatchEvent.InitialDescription(); return false; }
                    if (ShouldForceHatchLate(__instance)) { __result = HatchLateEvent.InitialDescription(); return false; }
                    if (ShouldForceRedFeast(__instance)) { __result = RedAfterFeastEvent.InitialDescription(); return false; }
                    if (fn == DinerEvent.Hijacked) { __result = DinerEvent.InitialDescription(); return false; }
                    if (fn == RedCradleEvent.Hijacked) { __result = RedCradleEvent.InitialDescription(); return false; }
                    if (fn == RedChurchEvent.Hijacked) { __result = RedChurchEvent.InitialDescription(); return false; }
                    if (fn == CrimsonAltarEvent.Hijacked) { __result = CrimsonAltarEvent.InitialDescription(); return false; }
                    if (fn == VileMarketEvent.Hijacked) { __result = VileMarketEvent.InitialDescription(); return false; }
                    if (fn == AfterimageForkEvent.Hijacked) { __result = AfterimageForkEvent.InitialDescription(); return false; }
                    if (fn == BloodGiftEvent.Hijacked) { __result = BloodGiftEvent.InitialDescription(); return false; }
                    if (fn == HungerTheaterEvent.Hijacked) { __result = HungerTheaterEvent.InitialDescription(); return false; }
                    if (fn == WarCouncilEvent.Hijacked) { __result = WarCouncilEvent.InitialDescription(); return false; }
                    if (fn == HarvestFestivalEvent.Hijacked) { __result = HarvestFestivalEvent.InitialDescription(); return false; }
                }
            }
            catch { }
            return true;
        }

        public static bool HatchOptionsPrefix(MegaCrit.Sts2.Core.Models.EventModel __instance, ref System.Collections.Generic.IReadOnlyList<MegaCrit.Sts2.Core.Events.EventOption> __result)
        {
            try
            {
                if (!IsZhijiRun()) return true;
                // 3.3.82：余宴/红神之心的分支已由包装层 GenerateInitialOptionsWrapper 统一处理，
                // 这里只保留 3 个孵化宿主上的兜底（若某天包装层补丁失效，孵化仍不会退回原版选项）。
                // 必须连同 ShouldForceHatch 一起判断：只看宿主类型会导致拿过失控之心后反复出现「孵化完成」。
                if (ShouldForceHatch(__instance))
                {
                    __result = HatchEvent.BuildOptions(__instance);
                    return false;
                }
            }
            catch (Exception e) { ZLog.W("hatch options fail " + e.Message); }
            return true;
        }

        public static bool FestivalOptionsPrefix(MegaCrit.Sts2.Core.Models.EventModel __instance, ref System.Collections.Generic.IReadOnlyList<MegaCrit.Sts2.Core.Events.EventOption> __result)
        {
            try
            {
                if (!IsZhijiRun()) return true;
                if (__instance != null && __instance.GetType().FullName == HarvestFestivalEvent.Hijacked)
                {
                    __result = HarvestFestivalEvent.BuildOptions(__instance);
                    return false;
                }
            }
            catch (Exception e) { ZLog.W("festival options fail " + e.Message); }
            return true;
        }

        public static bool CouncilOptionsPrefix(MegaCrit.Sts2.Core.Models.EventModel __instance, ref System.Collections.Generic.IReadOnlyList<MegaCrit.Sts2.Core.Events.EventOption> __result)
        {
            try
            {
                if (!IsZhijiRun()) return true;
                if (__instance != null && __instance.GetType().FullName == WarCouncilEvent.Hijacked)
                {
                    __result = WarCouncilEvent.BuildOptions(__instance);
                    return false;
                }
            }
            catch (Exception e) { ZLog.W("council options fail " + e.Message); }
            return true;
        }

        public static bool TheaterOptionsPrefix(MegaCrit.Sts2.Core.Models.EventModel __instance, ref System.Collections.Generic.IReadOnlyList<MegaCrit.Sts2.Core.Events.EventOption> __result)
        {
            try
            {
                if (!IsZhijiRun()) return true;
                if (__instance != null && __instance.GetType().FullName == HungerTheaterEvent.Hijacked)
                {
                    __result = HungerTheaterEvent.BuildOptions(__instance);
                    return false;
                }
            }
            catch (Exception e) { ZLog.W("theater options fail " + e.Message); }
            return true;
        }

        public static bool GiftOptionsPrefix(MegaCrit.Sts2.Core.Models.EventModel __instance, ref System.Collections.Generic.IReadOnlyList<MegaCrit.Sts2.Core.Events.EventOption> __result)
        {
            try
            {
                if (!IsZhijiRun()) return true;
                if (__instance != null && __instance.GetType().FullName == BloodGiftEvent.Hijacked)
                {
                    __result = BloodGiftEvent.BuildOptions(__instance);
                    return false;
                }
            }
            catch (Exception e) { ZLog.W("gift options fail " + e.Message); }
            return true;
        }

        public static bool MarketOptionsPrefix(MegaCrit.Sts2.Core.Models.EventModel __instance, ref System.Collections.Generic.IReadOnlyList<MegaCrit.Sts2.Core.Events.EventOption> __result)
        {
            try
            {
                if (!IsZhijiRun()) return true;
                if (__instance != null && __instance.GetType().FullName == VileMarketEvent.Hijacked)
                {
                    __result = VileMarketEvent.BuildOptions(__instance);
                    return false;
                }
            }
            catch (Exception e) { ZLog.W("market options fail " + e.Message); }
            return true;
        }

        public static bool ForkOptionsPrefix(MegaCrit.Sts2.Core.Models.EventModel __instance, ref System.Collections.Generic.IReadOnlyList<MegaCrit.Sts2.Core.Events.EventOption> __result)
        {
            try
            {
                if (!IsZhijiRun()) return true;
                if (__instance != null && __instance.GetType().FullName == AfterimageForkEvent.Hijacked)
                {
                    __result = AfterimageForkEvent.BuildOptions(__instance);
                    return false;
                }
            }
            catch (Exception e) { ZLog.W("afterimage fork options fail " + e.Message); }
            return true;
        }

        public static bool AltarOptionsPrefix(MegaCrit.Sts2.Core.Models.EventModel __instance, ref System.Collections.Generic.IReadOnlyList<MegaCrit.Sts2.Core.Events.EventOption> __result)
        {
            try
            {
                if (!IsZhijiRun()) return true;
                if (__instance != null && __instance.GetType().FullName == CrimsonAltarEvent.Hijacked)
                {
                    __result = CrimsonAltarEvent.BuildOptions(__instance);
                    return false;
                }
            }
            catch (Exception e) { ZLog.W("altar options fail " + e.Message); }
            return true;
        }

        public static bool ChurchOptionsPrefix(MegaCrit.Sts2.Core.Models.EventModel __instance, ref System.Collections.Generic.IReadOnlyList<MegaCrit.Sts2.Core.Events.EventOption> __result)
        {
            try
            {
                if (!IsZhijiRun()) return true;
                if (__instance != null && __instance.GetType().FullName == RedChurchEvent.Hijacked)
                {
                    __result = RedChurchEvent.BuildOptions(__instance);
                    return false;
                }
            }
            catch (Exception e) { ZLog.W("church options fail " + e.Message); }
            return true;
        }

        public static bool CradleOptionsPrefix(MegaCrit.Sts2.Core.Models.EventModel __instance, ref System.Collections.Generic.IReadOnlyList<MegaCrit.Sts2.Core.Events.EventOption> __result)
        {
            try
            {
                if (!IsZhijiRun()) return true;
                if (__instance != null && __instance.GetType().FullName == RedCradleEvent.Hijacked)
                {
                    __result = RedCradleEvent.BuildOptions(__instance);
                    return false;
                }
            }
            catch (Exception e) { ZLog.W("cradle options fail " + e.Message); }
            return true;
        }

        public static bool DinerOptionsPrefix(MegaCrit.Sts2.Core.Models.EventModel __instance, ref System.Collections.Generic.IReadOnlyList<MegaCrit.Sts2.Core.Events.EventOption> __result)
        {
            try
            {
                try
                {
                    ZLog.W("diner options probe inst=" + (__instance != null ? __instance.GetType().FullName : "null")
                        + " zhijiRun=" + IsZhijiRun() + " opts=" + (__result != null ? __result.Count : -1));
                }
                catch { }
                if (!IsZhijiRun()) return true;
                if (__instance != null && __instance.GetType().FullName == DinerEvent.Hijacked)
                {
                    __result = DinerEvent.BuildOptions(__instance);
                    return false;
                }
            }
            catch (Exception e) { ZLog.W("diner options fail " + e.Message); }
            return true;
        }

        public static void CardDescPostfix(MegaCrit.Sts2.Core.Models.CardModel __instance, ref string __result)
        {
            try
            {
                if (!(__instance is ZhijiCard) || string.IsNullOrEmpty(__result)) return;
                __result = System.Text.RegularExpressions.Regex.Replace(__result, @"\{([A-Za-z_][A-Za-z0-9_]*)\}",
                    new System.Text.RegularExpressions.MatchEvaluator(m =>
                    {
                        try
                        {
                            var name = m.Groups[1].Value;
                            var v = __instance.DynamicVars[name];
                            var dv = v.BaseValue;
                            return (dv == System.Math.Floor(dv)) ? ((int)dv).ToString() : dv.ToString("0.#");
                        }
                        catch { return m.Value; }
                    }));
                // 3.3.87（O-70）：DOT 牌卡面不再追加「流血：每回合开始…」的定义行——定义统一在悬停词条「流血」里。
                // 3.3.33（W2）：占位符没被替换掉时清理，避免卡面出现 {Damage} 这类残留
                if (!string.IsNullOrEmpty(__result) && __result.IndexOf('{') >= 0)
                {
                    var left = System.Text.RegularExpressions.Regex.Matches(__result, @"\{([A-Za-z_][A-Za-z0-9_]*)\}");
                    if (left.Count > 0)
                    {
                        var sb = new System.Text.StringBuilder();
                        foreach (System.Text.RegularExpressions.Match m in left) sb.Append(m.Groups[1].Value).Append(' ');
                        if (_descLeftover.Add(__instance != null ? __instance.Id.Entry : "?"))
                            ZLog.W("desc leftover " + (__instance != null ? __instance.Id.Entry : "?") + ": " + sb.ToString().Trim());
                        __result = System.Text.RegularExpressions.Regex.Replace(__result, @"\{([A-Za-z_][A-Za-z0-9_]*)\}", "");
                    }
                }
            }
            catch { }
        }

        static readonly System.Collections.Generic.HashSet<string> _descLeftover = new System.Collections.Generic.HashSet<string>();

        public static void CardPlayPrefix(MegaCrit.Sts2.Core.Models.CardModel __instance)
        {
            try
            {
                if (__instance != null && __instance.Owner != null && __instance.Owner.Character != null
                    && __instance.Owner.Character.Id.Entry == "ZHIJI") Visuals.Attack();
            }
            catch { }
        }

        public static void GainBlockPrefix(MegaCrit.Sts2.Core.Entities.Creatures.Creature creature)
        {
            try { if (IsOurPlayer(creature)) Visuals.Defend(); } catch { }
        }

        // 3.3.71：【影返】闪避成功后的反击。由玩家受击闪避分支调用（LoseHpPrefix 已排除 dryRun/自伤），
        // 随机挑一个存活敌人直接失去等同层数的生命；不触发攻击牌/骰点/吸血等“攻击”附带效果。
        static void TriggerDodgeRetort(MegaCrit.Sts2.Core.Entities.Players.Player p)
        {
            try
            {
                if (p == null || p.Creature == null) return;
                int amt = p.Creature.GetPowerAmount<DodgeRetortPower>();
                if (amt <= 0) return;
                var csR = p.Creature.CombatState;
                if (csR == null || csR.Enemies == null) return;
                var alive = new System.Collections.Generic.List<MegaCrit.Sts2.Core.Entities.Creatures.Creature>();
                foreach (var eR in csR.Enemies) if (eR != null && !eR.IsDead) alive.Add(eR);
                if (alive.Count == 0) return;
                var targetR = alive[_autoRng.Next(alive.Count)];
                targetR.LoseHpInternal(amt);
                ZLog.W("dodge retort " + amt + " -> " + targetR.Name);
            }
            catch (Exception eR) { ZLog.W("dodge retort fail " + eR.Message); }
        }

        public static void LoseHpPrefix(MegaCrit.Sts2.Core.Entities.Creatures.Creature __instance, ref decimal amount, bool dryRun)
        {
            // v0.115.0 起 LoseHpInternal 会被伤害预览以 dryRun=true 调用；预览不得改状态或吸伤害
            if (dryRun) return;
            // 3.3.98（A-P1 #3）：饱食之胃改为按「实际失去的生命」在 Postfix 结算（闪避/替身/格挡后）。
            try
            {
                if (amount > 0 && IsOurPlayer(__instance))
                {
                    var pS0 = PlayerOf(__instance);
                    if (pS0 != null) ZhijiStore.Of(pS0).LastHpBefore = (int)__instance.CurrentHp;
                }
            }
            catch { }
            // 3.3.31：观察 S7 —— 血肉（Osty）受到伤害时记录来源未知的伤害，用于判断 AoE 是否会打到召唤物
            try
            {
                if (__instance != null && amount > 0)
                {
                    var rmO2 = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                    var rsO2 = rmO2 != null ? rmO2.DebugOnlyGetState() : null;
                    if (rsO2 != null && rsO2.Players != null)
                        foreach (var plO2 in rsO2.Players)
                        {
                            if (plO2 == null || plO2.Osty == null || plO2.Osty != __instance) continue;
                            ZLog.W("osty took dmg=" + amount + " hp=" + __instance.CurrentHp + "/" + __instance.MaxHp);
                        }
                }
            }
            catch { }
            try
            {
                // 血肉/眷属也能闪避：判定在它掉血之前
                try
                {
                    var rmD2 = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                    var rsD2 = rmD2 != null ? rmD2.DebugOnlyGetState() : null;
                    if (rsD2 != null && rsD2.Players != null)
                    {
                        foreach (var plD2 in rsD2.Players)
                        {
                            if (plD2 == null || plD2.Osty == null || plD2.Osty != __instance) continue;
                            if (amount <= 0) continue;
                            int chanceD2 = ZhijiStore.DodgeChance(plD2);
                            if (!BypassOstyDodge && !ForceNoDodge && _autoRng.Next(100) < chanceD2)
                            {
                                amount = 0;
                                Visuals.Dodge();
                                ZLog.W("vassal dodge! chance=" + chanceD2);
                                return;
                            }
                        }
                    }
                }
                catch { }
                // 血肉死亡爆裂（3.3.67/O-44）：仅持【红神之心】的眷属死亡时触发，每场战斗一次
                try
                {
                    var rmE = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                    var rsE = rmE != null ? rmE.DebugOnlyGetState() : null;
                    if (rsE != null && rsE.Players != null)
                    {
                        foreach (var plE in rsE.Players)
                        {
                            if (plE == null || plE.Osty == null || plE.Osty != __instance) continue;
                            if (amount >= __instance.CurrentHp && __instance.CurrentHp > 0)
                            {
                                var stE = ZhijiStore.Of(plE);
                                // 残渣利用（3.3.67/O-38）：血肉每次死亡都触发，按层数结算。
                                // 旧实现放在“每战一次”的爆裂块内，失控之心复活后的后续死亡不再回血/给自助餐。
                                try
                                {
                                    int lo = plE.Creature != null ? plE.Creature.GetPowerAmount<LeftoverPower>() : 0;
                                    if (lo > 0)
                                    {
                                        int loHeal = 6 * lo;
                                        int loFeast = 3 * lo;
                                        plE.Creature.HealInternal(loHeal);
                                        stE.AddFeast(loFeast);
                                        ZLog.W("leftover use x" + lo + " heal " + loHeal + " feast+" + loFeast);
                                    }
                                }
                                catch { }
                                // 3.3.67（O-44）：死亡爆裂是【红神之心】眷属的效果，只有持有红神之心才触发。
                                // 旧实现不判断红神之心，任何血肉死亡都白送一次（每战一次）未在卡面/遗物说明中的 AoE。
                                if (ZhijiStore.HasRedGodHeart(plE) && !stE.MinionDeathExploded)
                                {
                                    stE.MinionDeathExploded = true;
                                    int boom = System.Math.Max(4, (int)__instance.MaxHp / 2);
                                    var csE2 = plE.Creature != null ? plE.Creature.CombatState : null;
                                    if (csE2 != null && csE2.Enemies != null)
                                        foreach (var en2 in csE2.Enemies)
                                            if (en2 != null && !en2.IsDead) en2.LoseHpInternal(boom);
                                    ZLog.W("vassal death explosion=" + boom);
                                }
                            }
                        }
                    }
                }
                catch { }
                if (BypassStand)
                {
                    // 自伤（自燃/饥饿/反噬/大招代价）不直接致死：至少留 1 点血
                    try
                    {
                        if (IsOurPlayer(__instance) && amount > 0 && amount >= __instance.CurrentHp)
                        {
                            amount = System.Math.Max(0, (int)__instance.CurrentHp - 1);
                            ZLog.W("self dmg clamped to " + amount);
                        }
                    }
                    catch { }
                    return;          // 自流血/大招代价：不吃替身与格挡
                }
                if (!IsOurPlayer(__instance)) return;
                // 概率闪避：完全免除这次伤害（红神形态概率更高）
                // 3.3.84：「预判」（ForetellPower）先把下一次受伤变为确定的闪避成功并消耗 1 层；
                // 它和随机闪避走同一个成功分支（影返/残影风铃都会触发），自伤/预览在 BypassStand/dryRun 已提前返回。
                try
                {
                    if (amount > 0)
                    {
                        var pD = PlayerOf(__instance);
                        int chance = ZhijiStore.DodgeChance(pD);
                        bool foretold = false;
                        try
                        {
                            if (pD != null && pD.Creature != null && pD.Creature.GetPowerAmount<ForetellPower>() > 0)
                            {
                                foretold = true;
                                _ = MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<ForetellPower>(null, pD.Creature, -1m, pD.Creature, null, true);
                            }
                        }
                        catch (Exception eFt) { ZLog.W("foretell check fail " + eFt.Message); }
                        if (ForceDodge || foretold || (!ForceNoDodge && _autoRng.Next(100) < chance))
                        {
                            amount = 0;
                            Visuals.Dodge();
                            ZLog.W((foretold ? "foretell dodge! chance=" : "dodge! chance=") + chance);
                            // 3.3.71：【影返】——闪避成功时反击随机敌人（只结算一次，不递归玩家闪避）
                            try { TriggerDodgeRetort(pD); } catch { }
                            // 3.3.72：残影风铃——每回合第一次闪避成功时抽 1 张牌（按回合计，逐战斗重置）
                            try
                            {
                                if (ZhijiStore.TryDodgeChime(pD))
                                {
                                    ZLog.W("afterimage chime draw");
                                    var trChime = MegaCrit.Sts2.Core.Commands.CardPileCmd.Draw(
                                        new MegaCrit.Sts2.Core.GameActions.Multiplayer.BlockingPlayerChoiceContext(), 1m, pD);
                                    if (trChime != null)
                                        _ = trChime.ContinueWith(t => ZLog.W("afterimage chime draw done=" + (t.Status == System.Threading.Tasks.TaskStatus.RanToCompletion)));
                                }
                            }
                            catch (Exception eCh) { ZLog.W("afterimage chime fail " + eCh.Message); }
                            return;
                        }
                    }
                }
                catch { }
                Visuals.Hit();
                var p = PlayerOf(__instance);
                if (p == null) return;
                var st = ZhijiStore.Of(p);
                // 3.3.61（O-14）：血肉的替伤完全交给引擎 DieForYouPower（引擎将强化攻击转到 Osty），
                // 这里不再维护旧 MinionHp 的「每次最多 8/12 点」第二套承伤。
                if (st.Stand <= 0) return;
                int dmg = (int)System.Math.Ceiling(amount);
                // 替身削弱：每次最多吸收伤害的一半（原来 1:1 全挡）
                int cap = (int)System.Math.Ceiling(dmg * 0.5);
                int use = System.Math.Min(st.Stand, cap);
                if (use <= 0) return;
                st.Stand -= use;
                amount -= use;
                int gain = use / 5;
                // 3.3.98（A-P0 #2）：返还的搏动不再累积替身；否则每耗 5 层返 10 搏动 → +5 替身，
                // 替身循环永不减少（20 层替身可无限吞掉全额伤害的一半）。
                if (gain > 0) { st.AddPulseNoStand(10 * gain); st.AddHunger(1 * gain); }
                // 3.3.98（A-P0 #2）：吸收后的 +10 饥饿每回合仅一次；吸收当场结算，去掉静态字段串扰。
                int turnSt = -1;
                try { turnSt = p.PlayerCombatState != null ? p.PlayerCombatState.TurnNumber : -1; } catch { }
                if (st.StandHungerTurn != turnSt)
                {
                    st.StandHungerTurn = turnSt;
                    st.AddHunger(10);
                    ZLog.W("stand absorb hunger +10 (first this turn)");
                }
                ZLog.W("stand absorbed=" + use + " left=" + st.Stand);
                ZhijiPowers.Sync(p);
            }
            catch { }
        }

        public static void LoseHpPostfix(MegaCrit.Sts2.Core.Entities.Creatures.Creature __instance, bool dryRun)
        {
            if (dryRun) return;
            try
            {
                if (!IsOurPlayer(__instance)) return;
                var p = PlayerOf(__instance);
                if (p == null) return;
                var st = ZhijiStore.Of(p);
                // 3.3.98（A-P1 #3）：饱食之胃按实际掉血（闪避/替身/格挡之后）结算；死亡不回血。
                int hpBefore = st.LastHpBefore;
                st.LastHpBefore = -1;
                try
                {
                    if (hpBefore >= 0)
                    {
                        int hpAfter = (int)__instance.CurrentHp;
                        int lost = hpBefore - hpAfter;
                        if (lost > 0 && hpAfter > 0 && p.Relics != null && p.Relics.Any(r => r is SatedStomach))
                        {
                            int turnS = -1;
                            try { turnS = p.PlayerCombatState != null ? p.PlayerCombatState.TurnNumber : -1; } catch { }
                            int key = turnS >= 0 ? turnS : -2;
                            if (st.SatedTurn != key)
                            {
                                st.SatedTurn = key;
                                int healS = (int)System.Math.Ceiling(lost * 0.5m);
                                if (healS > 0) { __instance.HealInternal(healS); ZLog.W("sated stomach heal " + healS + " lost=" + lost); }
                            }
                        }
                    }
                }
                catch { }
                st.AddPulse(3);
                ZhijiPowers.Sync(p);

            }
            catch { }
        }

        // ===== 黄金寿衣（3.3.3）：流血中的敌人无法回复生命 =====
        // 背景：流血已取消层数上限后，寿衣只剩「施加流血 ×1.5」，作为稀有遗物价值偏低；
        // 而 DOT 流最怕遇到会回血的敌人。寿衣改为：身上有流血的敌人，回复被完全阻止。

        // 找到带黄金寿衣的吱咿玩家（单人：通常只有一位）
        static Player ShroudOwnerOf(MegaCrit.Sts2.Core.Entities.Creatures.Creature c)
        {
            try
            {
                var cs = c != null ? c.CombatState : null;
                if (cs == null || cs.Players == null) return null;
                foreach (var p in cs.Players)
                {
                    if (p == null || p.Character == null || p.Character.Id.Entry != "ZHIJI") continue;
                    bool on = false;
                    try { on = ZhijiStore.Of(p).GoldShroud; } catch { }
                    if (!on)
                    {
                        try { on = p.Relics != null && p.Relics.Any(r => r is GoldenShroud); } catch { }
                    }
                    if (on) return p;
                }
            }
            catch { }
            return null;
        }

        public static void HealInternalPrefix(MegaCrit.Sts2.Core.Entities.Creatures.Creature __instance, ref decimal amount)
        {
            try
            {
                if (amount <= 0) return;
                if (__instance == null || __instance.IsDead) return;
                if (__instance.IsPlayer) return;          // 玩家自身回复不受限
                if (__instance.PetOwner != null) return;  // 自己的血肉/眷属不受限
                if (ShroudOwnerOf(__instance) == null) return;
                int bleed = 0;
                try { bleed = __instance.GetPowerAmount<BleedPower>(); } catch { }
                if (bleed <= 0) return;                   // 没流血的敌人正常回血
                ZLog.W("shroud blocks heal " + amount + " bleed=" + bleed);
                amount = 0;
            }
            catch { }
        }

        static Random _redRng = new Random();   // 3.3.111 A/B：t:seed 可重设（测试台）

        // ===== 形态切换：3.3.64 起只保留 DrawInternal + RedDrawAsync 手牌重建；旧的原位 Transform 队列已删除 =====
        static bool _winResolved;
        static bool _enemyBuffed;   // 本场战斗是否已强化敌人
        // 卡片"数值签名"：费用 + 所有动态数值 + 是否已升级
        static string CardSig(MegaCrit.Sts2.Core.Models.CardModel c)
        {
            var sb = new System.Text.StringBuilder();
            try { sb.Append("c=").Append(c.EnergyCost != null ? c.EnergyCost.GetResolved() : -1); } catch { }
            try { foreach (var kv in c.DynamicVars) sb.Append('|').Append(kv.Key).Append('=').Append(kv.Value.BaseValue); } catch { }
            // 3.3.69（O-46）：签名不再包含 IsUpgraded——旧签名在升级后必然多出 "|up=True"，
            // 任何“静默无效升级”（0 费无变量、又只有写死的 Up 分支）都会被误报为有效。现在只比较
            // 实际费用与变量值（与 V1 tools/audit 的 upNoop 同一口径）。
            return sb.ToString();
        }

        static object _autoslayer;
        // 3.3.115（P0）：AutoSlay 静默口径——t:autoslay 置 _autoslayer（会话级、t:asstop 前一直为真）；
        // 自动期间 guide 不弹、不置位（不消耗位）。V2 以 t:guide 的 autoslay 字段与 0 toast/mask=0 实证。
        public static bool GuideSilent()
        {
            try { return _autoslayer != null; } catch { return false; }
        }

        public static int EnemyBaseHpCount() { try { return _enemyBaseHp.Count; } catch { return -1; } }

        static readonly System.Collections.Generic.Dictionary<object, int> _enemyBaseHp
            = new System.Collections.Generic.Dictionary<object, int>();
        static bool _rebuilding;    // 正在重建红神手牌（期间禁止再替换）
        static int _redHandPending;
        static readonly System.Collections.Generic.HashSet<MegaCrit.Sts2.Core.Models.CardModel> _exhausting = new System.Collections.Generic.HashSet<MegaCrit.Sts2.Core.Models.CardModel>();  // 已排队的重建次数（防重复）   // 本场战斗是否已主动结算过胜利
        // 安全取模型：取不到就退回到暴食，绝不让异常冒到引擎
        static MegaCrit.Sts2.Core.Models.CardModel SafeCard<T>(MegaCrit.Sts2.Core.Models.CardModel fallback) where T : MegaCrit.Sts2.Core.Models.CardModel
        {
            try { var c = MegaCrit.Sts2.Core.Models.ModelDb.Card<T>(); if (c != null) return c; } catch { }
            return fallback;
        }

        static MegaCrit.Sts2.Core.Models.CardModel RedFor(MegaCrit.Sts2.Core.Entities.Players.Player pl)
        {
            var st = pl != null ? ZhijiStore.Of(pl) : null;
            int r = _redRng.Next(100);
            // 3.3.65（W3 红神三形态深化）：每个形态新增一张 1 费成长牌，并把池子重新配比：
            // 战=贪食/血肉撕裂/血怒（45/30/25），守=存在的缺失/血肉壁障/血矛（45/30/25），
            // 均=贪食/存在的缺失/均衡之刃/均势（30/20/30/20）。新增牌是各形态的第二成长轴，
            // 但抽牌池同时被稀释，避免单形态只靠旧两张牌滚到底。
            if (st != null && st.RForm == RedForm.War)
            {
                if (r < 45) return SafeCard<Gluttony>(null);
                if (r < 75) return SafeCard<FleshRend>(SafeCard<Gluttony>(null));
                return SafeCard<BloodRage>(SafeCard<FleshRend>(SafeCard<Gluttony>(null)));
            }
            if (st != null && st.RForm == RedForm.Guard)
            {
                if (r < 45) return SafeCard<TheMissing>(SafeCard<Gluttony>(null));
                if (r < 75) return SafeCard<FleshWall>(SafeCard<Gluttony>(null));
                return SafeCard<BloodLance>(SafeCard<FleshWall>(SafeCard<Gluttony>(null)));
            }
            // 均形态：四张混合
            if (r < 30) return SafeCard<Gluttony>(null);
            if (r < 50) return SafeCard<TheMissing>(SafeCard<Gluttony>(null));
            if (r < 80) return SafeCard<BalanceBlade>(SafeCard<Gluttony>(null));
            return SafeCard<Poise>(SafeCard<BalanceBlade>(SafeCard<Gluttony>(null)));
        }

        /// 红神形态：只往手牌追加红神牌（不删除、不重建，避免 UI 幽灵/卡死）
        public static void AddRedCards(MegaCrit.Sts2.Core.Entities.Players.Player pl, int count)
        {
            try
            {
                if (pl == null) return;
                var st = pl.Creature != null ? pl.Creature.CombatState as MegaCrit.Sts2.Core.Combat.CombatState : null;
                if (st == null) return;
                for (int k = 0; k < count; k++)
                {
                    var m = RedFor(pl);
                    if (m == null) continue;
                    var inst = st.CreateCard(m, pl);
                    if (inst == null) continue;
                    _ = MegaCrit.Sts2.Core.Commands.CardPileCmd.Add(inst,
                        MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand,
                        MegaCrit.Sts2.Core.Entities.Cards.CardPilePosition.Top, null, false);
                }
                ZLog.W("red cards added: " + count);
            }
            catch (Exception e) { ZLog.W("add red fail " + e.Message); }
        }

        /// 延后重建红神手牌：等引擎抽牌与 UI 同步完成后再执行，避免手牌卡住
        static int _lastRebuildTurn = -1;
        static bool _forceRedHand;
        static bool _redDrawing;

        /// 变身瞬间：强制重建红神手牌（跳过"本回合已重建"的去重）
        public static void ForceRedHand(MegaCrit.Sts2.Core.Entities.Players.Player pl, int count)
        {
            _forceRedHand = true;
            ScheduleRedHand(pl, count);
        }

        public static void ScheduleRedHand(MegaCrit.Sts2.Core.Entities.Players.Player pl, int count)
        {
            try
            {
                if (pl == null || _redHandPending > 0) return;
                int turn = -1;
                try { turn = pl.PlayerCombatState != null ? pl.PlayerCombatState.TurnNumber : -1; } catch { }
                if (turn >= 0 && turn == _lastRebuildTurn && !_forceRedHand)
                { ZLog.W("red hand already rebuilt turn " + turn); return; }
                _forceRedHand = false;
                _lastRebuildTurn = turn;
                _redHandPending++;
                var tree = Godot.Engine.GetMainLoop() as Godot.SceneTree;
                if (tree == null) { RebuildRedHand(pl, count); _redHandPending--; return; }
                var t = tree.CreateTimer(0.25);
                t.Timeout += () =>
                {
                    try
                    {
                        if (ZhijiStore.Of(pl).Form == ZhijiForm.RedGod) _ = RedDrawAsync(pl, count);
                    }
                    catch (Exception e) { ZLog.W("sched red hand fail " + e.Message); }
                    finally { _redHandPending--; }
                };
                ZLog.W("schedule red hand in 0.2s");
            }
            catch (Exception e) { ZLog.W("schedule fail " + e.Message); _redHandPending = 0; }
        }

        /// 红神手牌重建（async 版本）：弃掉幼年牌 → 补红神牌，全部 await，保证节点正确回收
        public static async System.Threading.Tasks.Task RebuildRedHandAsync(MegaCrit.Sts2.Core.Entities.Players.Player pl, int count)
        {
            if (pl == null) return;
            if (_rebuilding) { ZLog.W("rebuild skipped (busy)"); return; }
            try
            {
                if (MegaCrit.Sts2.Core.Combat.CombatManager.Instance == null
                    || MegaCrit.Sts2.Core.Combat.CombatManager.Instance.IsOverOrEnding)
                { ZLog.W("rebuild skipped (combat idle/ending)"); return; }
            }
            catch { }
            _rebuilding = true;
            try
            {
                var hand = MegaCrit.Sts2.Core.Entities.Cards.CardPile.Get(
                    MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand, pl);
                int before = hand != null ? hand.Cards.Count : -1;

                if (hand != null)
                {
            foreach (var c in hand.Cards.ToList())
                    {
                        if (c == null) continue;
                        var z = c as ZhijiCard;
                        if (z != null && z.RedGod)
                            await MegaCrit.Sts2.Core.Commands.CardPileCmd.Add(c,
                                MegaCrit.Sts2.Core.Entities.Cards.PileType.Exhaust,
                                MegaCrit.Sts2.Core.Entities.Cards.CardPilePosition.Bottom, null, false);
                        else
                            await MegaCrit.Sts2.Core.Commands.CardPileCmd.Add(c,
                                MegaCrit.Sts2.Core.Entities.Cards.PileType.Discard,
                                MegaCrit.Sts2.Core.Entities.Cards.CardPilePosition.Bottom, null, false);
                    }
                }

                var st = pl.Creature != null ? pl.Creature.CombatState as MegaCrit.Sts2.Core.Combat.CombatState : null;
                if (st != null)
                {
                    for (int k = 0; k < count; k++)
                    {
                        var m = RedFor(pl);
                        if (m == null) continue;
                        var inst = st.CreateCard(m, pl);
                        if (inst != null)
                        {
                            var res = await MegaCrit.Sts2.Core.Commands.CardPileCmd.Add(inst,
                                MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand,
                                MegaCrit.Sts2.Core.Entities.Cards.CardPilePosition.Top, null, false);
                            if (!res.success) ZLog.W("add red failed: " + m.Id.Entry);
                        }
                    }
                }
                var h2 = MegaCrit.Sts2.Core.Entities.Cards.CardPile.Get(
                    MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand, pl);
                string entries = "";
                if (h2 != null) foreach (var c2 in h2.Cards) if (c2 != null) entries += c2.Id.Entry + ",";
                ZLog.W("rebuild red hand: before=" + before + " -> " + count + " hand=[" + entries + "]");
                Visuals.RefreshHandLayout();
            }
            catch (Exception e) { ZLog.W("rebuild async fail " + e.Message); }
            finally { _rebuilding = false; }
        }

        public static void RebuildRedHand(MegaCrit.Sts2.Core.Entities.Players.Player pl, int count)
        {
            _ = RebuildRedHandAsync(pl, count);
        }

        static object _hpInitRun;   // 记录已经做过"开局 72 血"的这次 run，避免每场战斗都重置

        static MegaCrit.Sts2.Core.Entities.Players.Player PlayerOf(MegaCrit.Sts2.Core.Entities.Creatures.Creature c)
        {
            try
            {
                if (c == null || c.CombatState == null || c.CombatState.Players == null) return null;
                foreach (var p in c.CombatState.Players) if (p != null && p.Creature == c) return p;
            }
            catch { }
            return null;
        }

        // 驱力进入手牌时，同步把一张「驱力·援护」也加入手牌
        public static void PileAddPostfix(MegaCrit.Sts2.Core.Entities.Cards.CardPile __instance, MegaCrit.Sts2.Core.Models.CardModel card)
        {
            try
            {
                if (__instance == null || card == null) return;
                // 红神临时牌永不进弃牌堆：落到弃牌堆就移出战斗
                // 只在"进入弃牌堆"时处理；已经进消耗堆的就不再处理（否则无限递归）
                if (__instance.Type == MegaCrit.Sts2.Core.Entities.Cards.PileType.Exhaust) return;
                if (__instance.Type == MegaCrit.Sts2.Core.Entities.Cards.PileType.Discard)
                {
                    var zrD = card as ZhijiCard;
                    if (zrD != null && zrD.RedGod && !_exhausting.Contains(card))
                    {
                        _exhausting.Add(card);
                        _ = MegaCrit.Sts2.Core.Commands.CardPileCmd.Add(card,
                                MegaCrit.Sts2.Core.Entities.Cards.PileType.Exhaust,
                                MegaCrit.Sts2.Core.Entities.Cards.CardPilePosition.Bottom, null, false)
                            .ContinueWith(t => { _exhausting.Remove(card); });
                        ZLog.W("red card exhausted: " + card.Id.Entry);
                    }
                    return;
                }
                // 手牌入口不再做逐张替换：红神手牌统一由回合开始的 DrawInternal/RedDrawAsync 重建。
            }
            catch (Exception e) { ZLog.W("pair hook fail " + e.Message); }
        }

        // 引擎级"一牌两用"（3.3.60）：记录当前进入目标选择的牌，让双用牌可以指向自己。
        // v0.115.0 的目标选择入口：NMouseCardPlay.TargetSelection / NControllerCardPlay.SingleCreatureTargeting，
        // 合法性判定：NTargetManager.AllowedToTargetNode（AnyEnemy 默认只允许敌人）。
        static MegaCrit.Sts2.Core.Models.CardModel _targetingCard;

        static bool IsDualUseEntry(string entry)
        {
            return entry == "DRIVE" || entry == "ESCAPE" || entry == "PULSE_AID";
        }

        public static void TargetSelectPrefix(MegaCrit.Sts2.Core.Nodes.Combat.NCardPlay __instance)
        {
            try
            {
                _targetingCard = null;
                if (__instance == null) return;
                var pi = typeof(MegaCrit.Sts2.Core.Nodes.Combat.NCardPlay).GetProperty("Card",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var card = pi != null ? pi.GetValue(__instance) as MegaCrit.Sts2.Core.Models.CardModel : null;
                if (card != null && card is ZhijiCard && IsDualUseEntry(card.Id.Entry)) _targetingCard = card;
            }
            catch { _targetingCard = null; }
        }

        public static bool AllowedTargetNodePrefix(MegaCrit.Sts2.Core.Nodes.Combat.NTargetManager __instance,
            Godot.Node node, ref bool __result)
        {
            try
            {
                var card = _targetingCard;
                if (card == null || node == null) return true;
                if (!IsDualUseEntry(card.Id.Entry)) return true;
                var owner = card.Owner;
                if (owner == null || owner.Creature == null) return true;
                MegaCrit.Sts2.Core.Entities.Creatures.Creature cr = null;
                var creatureNode = node as MegaCrit.Sts2.Core.Nodes.Combat.NCreature;
                if (creatureNode != null) cr = creatureNode.Entity;
                else
                {
                    var mp = node as MegaCrit.Sts2.Core.Nodes.Multiplayer.NMultiplayerPlayerState;
                    if (mp != null && mp.Player != null) cr = mp.Player.Creature;
                }
                if (cr != null && ReferenceEquals(cr, owner.Creature))
                {
                    __result = true;
                    ZLog.W("target self allow " + card.Id.Entry);
                    return false;
                }
            }
            catch { }
            return true;
        }

        public static void TargetingFinishedPostfix(MegaCrit.Sts2.Core.Nodes.Combat.NTargetManager __instance)
        {
            _targetingCard = null;
        }

        // 松手时的第二道校验：让我们的双用牌可以把自己当目标
        public static bool ProgressEpochSkipPrefix(MegaCrit.Sts2.Core.Entities.Players.Player localPlayer)
        {
            try
            {
                if (localPlayer != null && localPlayer.Character != null && localPlayer.Character.Id.Entry == "ZHIJI")
                {
                    ZLog.W("skip vanilla epoch check for ZHIJI");
                    return false;
                }
            }
            catch { }
            return true;
        }

        public static bool ProgressCombatWonPrefix(MegaCrit.Sts2.Core.Entities.Players.Player localPlayer)
        {
            try
            {
                if (localPlayer != null && localPlayer.Character != null && localPlayer.Character.Id.Entry == "ZHIJI")
                {
                    ZLog.W("skip ProgressSaveManager.UpdateAfterCombatWon for ZHIJI");
                    return false;
                }
            }
            catch { }
            return true;
        }

        public static void ExhaustPrefix(MegaCrit.Sts2.Core.Models.CardModel card)
        {
            try
            {
                if (card == null || card.Owner == null) return;
                if (card.Owner.Character == null || card.Owner.Character.Id.Entry != "ZHIJI") return;
                var z = card as ZhijiCard;
                if (z != null && z.RedGod) return;
                ZhijiStore.Of(card.Owner).AddHunger(2);
                ZhijiPowers.Sync(card.Owner);
            }
            catch { }
        }

        static void TryPatchPrefixEx(Harmony harmony, string typeName, string methodName, string hookName)
        {
            try
            {
                var asm = GameAsm();
                var t = asm != null ? asm.GetType(typeName, false) : null;
                if (t == null) { ZLog.W("no type " + typeName); HookFail(typeName, methodName, hookName, "no type"); return; }
                var m = t.GetMethod(methodName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (m == null) { ZLog.W("no method " + methodName); HookFail(typeName, methodName, hookName, "no method"); return; }
                var pre = typeof(ZhijiPatcher).GetMethod(hookName, BindingFlags.Public | BindingFlags.Static);
                var post = typeof(ZhijiPatcher).GetMethod("LoseHpPostfix", BindingFlags.Public | BindingFlags.Static);
                harmony.Patch(m, prefix: new HarmonyMethod(pre), postfix: new HarmonyMethod(post));
                ZLog.W("patched-ex " + typeName + "." + methodName);
                HookOk();
            }
            catch (Exception e) { ZLog.W("patch ex fail " + e.Message); HookFail(typeName, methodName, hookName, e.Message); }
        }

        static bool _eventsHooked;

        static bool _roomsHooked;
        public static void HookRoomEvents()
        {
            if (_roomsHooked) return;
            try
            {
                var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                if (rm == null) return;
                rm.RoomEntered += () =>
                {
                    try
                    {
                        var rsR = rm.DebugOnlyGetState();
                        var cur = rsR != null ? rsR.CurrentRoom : null;
                        ZLog.W("room entered: " + (cur != null ? cur.GetType().Name : "null"));
                        // 3.3.80：离开事件房即撤销红神之心/余宴底图，避免污染后续事件。
                        try { if (cur == null || cur.GetType().Name != "EventRoom") _redHeartArtActive = false; } catch { }
                        try { if (cur != null && cur.GetType().Name == "EventRoom") RefreshForceHatchCache(); } catch { }
                        try
                        {
                            if (cur != null && cur.GetType().Name == "MapRoom")
                            {
                                var plR2 = rsR != null && rsR.Players != null && rsR.Players.Count > 0 ? rsR.Players[0] : null;
                                bool uh2 = false;
                                if (plR2 != null && plR2.Relics != null) foreach (var rr in plR2.Relics) if (rr is UnboundHeart) { uh2 = true; break; }
                                if (uh2) Visuals.ShowThought();
                            }
                        }
                        catch { }
                        try { Visuals.ForceSceneRefresh(); } catch { }
                    }
                    catch { }
                };
                _roomsHooked = true;
                ZLog.W("room events hooked");
            }
            catch (Exception e) { ZLog.W("hook rooms fail " + e.Message); }
        }

        static void HookCombatEvents()
        {
            if (_eventsHooked) return;
            try
            {
                var cm = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                if (cm == null) return;
                cm.CombatWon += _ => { try { Visuals.SuppressOverlay("combat won"); ZLog.W("combat won -> hide"); } catch { } };
                cm.CombatEnded += _ => { try { Visuals.SuppressOverlay("combat ended"); ZLog.W("combat ended -> hide"); } catch { } };
                _eventsHooked = true;
                ZLog.W("combat events hooked");
                CopyEngineLog("start");
            }
            catch (Exception e) { ZLog.W("hook combat events fail " + e.Message); }
        }

        public static void TransformCutscene()
        {
            try
            {
                try { MegaCrit.Sts2.Core.Nodes.NGame.Instance?.ScreenShake(0, 0, 90f); } catch { }
                ZLog.W("transform cutscene");
            }
            catch (Exception e) { ZLog.W("cutscene fail " + e.Message); }
        }

        static bool _logTimerStarted;

        // 每 5 秒把引擎日志同步到外部存储，卡死时也能拿到最后一段
        public static void TryPatchMapMarker()
        {
            try
            {
                var asm = GameAsm();
                var t = asm != null ? asm.GetType("MegaCrit.Sts2.Core.Nodes.Screens.Map.NMapMarker", false) : null;
                if (t == null) { ZLog.W("map marker: no type"); HookFail("MegaCrit.Sts2.Core.Nodes.Screens.Map.NMapMarker", "Initialize", "MapMarkerAfter", "no type"); return; }
                var m = t.GetMethod("Initialize", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (m == null) { ZLog.W("map marker: no method"); HookFail("MegaCrit.Sts2.Core.Nodes.Screens.Map.NMapMarker", "Initialize", "MapMarkerAfter", "no method"); return; }
                var hook = typeof(CharPatches).GetMethod("MapMarkerAfter", BindingFlags.Public | BindingFlags.Static);
                if (hook == null) { ZLog.W("map marker: no hook"); HookFail("MegaCrit.Sts2.Core.Nodes.Screens.Map.NMapMarker", "Initialize", "MapMarkerAfter", "no hook method"); return; }
                var h = new Harmony("zhiji.mapmarker");
                // 3.3.98（第三批 B-P1 #1）：真实生效的补丁也必须走 PatchCounted，计入启动 hooks。
                if (PatchCounted(h, "NMapMarker.Initialize", m, postfix: hook)) ZLog.W("map marker patched");
            }
            catch (Exception e) { HookFail("MegaCrit.Sts2.Core.Nodes.Screens.Map.NMapMarker", "Initialize", "MapMarkerAfter", e.Message); ZLog.W("map marker patch fail " + e.Message); }
        }

        public static void TryEnableMenuDebugPatch()
        {
            try
            {
                // 始终启用：避免"无存档+已解锁纪元"时单人模式被时间线按钮顶掉（原版逻辑）
                var asm = GameAsm();
                var t = asm != null ? asm.GetType("MegaCrit.Sts2.Core.Nodes.Screens.MainMenu.NMainMenu", false) : null;
                if (t == null) { ZLog.W("menu patch: no type"); HookFail("MegaCrit.Sts2.Core.Nodes.Screens.MainMenu.NMainMenu", "UpdateTimelineButtonBehavior", "MainMenuAfter", "no type"); return; }
                var m = t.GetMethod("UpdateTimelineButtonBehavior", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (m == null) { ZLog.W("menu patch: no method"); HookFail("MegaCrit.Sts2.Core.Nodes.Screens.MainMenu.NMainMenu", "UpdateTimelineButtonBehavior", "MainMenuAfter", "no method"); return; }
                var hook = typeof(ZhijiPatcher).GetMethod(nameof(MainMenuAfter), BindingFlags.Public | BindingFlags.Static);
                if (hook == null) { ZLog.W("menu patch: no hook"); HookFail("MegaCrit.Sts2.Core.Nodes.Screens.MainMenu.NMainMenu", "UpdateTimelineButtonBehavior", "MainMenuAfter", "no hook method"); return; }
                var h = new Harmony("zhiji.menudebug");
                if (PatchCounted(h, "NMainMenu.UpdateTimelineButtonBehavior", m, postfix: hook)) ZLog.W("menu patch: installed");
            }
            catch (Exception e) { HookFail("MegaCrit.Sts2.Core.Nodes.Screens.MainMenu.NMainMenu", "UpdateTimelineButtonBehavior", "MainMenuAfter", e.Message); ZLog.W("menu patch fail " + e.Message); }
        }

        // 调试：主菜单在"无存档且已解锁纪元"时会禁用单人模式，测试时强制打开
        public static void MainMenuAfter(object __instance)
        {
            try
            {
                var t = __instance != null ? __instance.GetType() : null;
                if (t == null) return;
                foreach (var name in new[] { "_singleplayerButton", "_multiplayerButton", "_compendiumButton" })
                {
                    var f = t.GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                    var btn = f != null ? f.GetValue(__instance) : null;
                    if (btn == null) continue;
                    var m = btn.GetType().GetMethod("Enable", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                    if (m != null) { m.Invoke(btn, null); ZLog.W("debug: menu enable " + name); }
                }
            }
            catch (Exception e) { ZLog.W("menu enable fail " + e.Message); }
        }

        /// 按秒等待（用 SceneTreeTimer，跨低帧率也准确）
        public static System.Threading.Tasks.Task WaitSec(float sec)
        {
            try
            {
                // 演出跳过：按住空格/Esc 时直接略过等待
                try
                {
                    if (Godot.Input.IsKeyPressed(Godot.Key.Space) || Godot.Input.IsKeyPressed(Godot.Key.Escape))
                        return System.Threading.Tasks.Task.CompletedTask;
                }
                catch { }
                var tree = Godot.Engine.GetMainLoop() as Godot.SceneTree;
                if (tree == null) return System.Threading.Tasks.Task.CompletedTask;
                var timer = tree.CreateTimer(sec);
                var tcs = new System.Threading.Tasks.TaskCompletionSource<bool>();
                timer.Timeout += () => { try { tcs.TrySetResult(true); } catch { } };
                return tcs.Task;
            }
            catch { return System.Threading.Tasks.Task.CompletedTask; }
        }

        static bool SpecialCard(MegaCrit.Sts2.Core.Models.CardModel c)
            => c != null && (c is Harvest);

        // 童年的终结：只要离开手牌（进弃牌/消耗），就从这一局里移除，不再被摸到
        static void VanishEndCard(MegaCrit.Sts2.Core.Models.CardModel card)
        {
            try
            {
                var tree = Godot.Engine.GetMainLoop() as Godot.SceneTree;
                if (tree == null) { _ = MegaCrit.Sts2.Core.Commands.CardPileCmd.RemoveFromCombat(card, true); return; }
                var timer = tree.CreateTimer(0.05);
                timer.Timeout += () =>
                {
                    try
                    {
                        _ = MegaCrit.Sts2.Core.Commands.CardPileCmd.RemoveFromCombat(card, true);
                        HideCardVisuals(card);
                        ZLog.W("childhood end left hand -> removed from run");
                    }
                    catch (Exception e2) { ZLog.W("remove end card fail " + e2.Message); }
                };
            }
            catch (Exception e) { ZLog.W("vanish end card fail " + e.Message); }
        }

        // 卡被移出战斗后，把残留的 NCard 视觉节点隐藏/回收，避免卡牌卡在屏幕上
        public static void HideCardVisuals(MegaCrit.Sts2.Core.Models.CardModel card)
        {
            try
            {
                if (card == null) return;
                var tree = Godot.Engine.GetMainLoop() as Godot.SceneTree;
                if (tree == null) return;
                var room = MegaCrit.Sts2.Core.Nodes.Rooms.NCombatRoom.Instance;
                if (room == null || !Godot.GodotObject.IsInstanceValid(room)) return;
                int hidden = 0;
                var stack = new System.Collections.Generic.Stack<Godot.Node>();
                stack.Push(room);
                while (stack.Count > 0)
                {
                    var n = stack.Pop();
                    if (n == null) continue;
                    if (n.GetType().Name == "NCard")
                    {
                        try
                        {
                            var c = n.GetType().GetProperty("Card")?.GetValue(n);
                            if (ReferenceEquals(c, card))
                            {
                                var ci = n as Godot.CanvasItem;
                                if (ci != null) ci.Visible = false;
                                n.QueueFree();
                                hidden++;
                            }
                        }
                        catch { }
                    }
                    foreach (var ch in n.GetChildren()) stack.Push(ch);
                }
                ZLog.W("hid card visuals=" + hidden);
            }
            catch (Exception e) { ZLog.W("hide card visuals fail " + e.GetBaseException().Message); }
        }

        // 引擎真正的入堆原语：入堆后把特殊牌挪去消耗堆（延迟一帧，避免改到正在遍历的列表）
        public static void PileAddInternalPostfix(MegaCrit.Sts2.Core.Entities.Cards.CardPile __instance, MegaCrit.Sts2.Core.Models.CardModel card)
        {
            try
            {
                if (__instance == null || card == null) return;
                var t = __instance.Type;
                if (card is ChildhoodEnd)
                {
                    if (t == MegaCrit.Sts2.Core.Entities.Cards.PileType.Discard || t == MegaCrit.Sts2.Core.Entities.Cards.PileType.Exhaust)
                    {
                        ZLog.W("special card CHILDHOOD_END landed in " + t + " -> removed from run");
                        VanishEndCard(card);
                    }
                    return;
                }
                if (!SpecialCard(card)) return;
                if (t != MegaCrit.Sts2.Core.Entities.Cards.PileType.Discard
                    && t != MegaCrit.Sts2.Core.Entities.Cards.PileType.Draw
                    && t != MegaCrit.Sts2.Core.Entities.Cards.PileType.Deck) return;
                ZLog.W("special card " + card.Id.Entry + " landed in " + t + " -> moving to Exhaust");
                var tree = Godot.Engine.GetMainLoop() as Godot.SceneTree;
                if (tree == null) return;
                var timer = tree.CreateTimer(0.05);
                timer.Timeout += () =>
                {
                    try
                    {
                        _ = MegaCrit.Sts2.Core.Commands.CardPileCmd.Add(card,
                            MegaCrit.Sts2.Core.Entities.Cards.PileType.Exhaust,
                            MegaCrit.Sts2.Core.Entities.Cards.CardPilePosition.Top, null, true);
                    }
                    catch (Exception e2) { ZLog.W("move to exhaust fail " + e2.Message); }
                };
            }
            catch (Exception e) { ZLog.W("pile postfix fail " + e.Message); }
        }

        // 特殊牌（童年的终结 / 收获）：永远不进弃牌堆/抽牌堆，避免被反复摸到
        public static void PileAddPrefix(MegaCrit.Sts2.Core.Models.CardModel card, ref MegaCrit.Sts2.Core.Entities.Cards.PileType newPileType)
        {
            try
            {
                if (card == null) return;
                if (!(card is ChildhoodEnd) && !(card is Harvest)) return;
                if (newPileType == MegaCrit.Sts2.Core.Entities.Cards.PileType.Discard
                    || newPileType == MegaCrit.Sts2.Core.Entities.Cards.PileType.Draw
                    || newPileType == MegaCrit.Sts2.Core.Entities.Cards.PileType.Deck)
                {
                    var from = newPileType;
                    newPileType = MegaCrit.Sts2.Core.Entities.Cards.PileType.Exhaust;
                    ZLog.W("special card " + card.Id.Entry + " redirected " + from + " -> Exhaust");
                }
            }
            catch { }
        }

        static void TryPatchVoidPrefix(Harmony harmony, string typeName, string methodName, string hookName)
        {
            try
            {
                var asm = GameAsm();
                var t = asm != null ? asm.GetType(typeName, false) : null;
                if (t == null) { ZLog.W("vp no type " + typeName); HookFail(typeName, methodName, hookName, "no type"); return; }
                var m = t.GetMethod(methodName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (m == null) { ZLog.W("vp no method " + methodName); HookFail(typeName, methodName, hookName, "no method"); return; }
                var pre = typeof(ZhijiPatcher).GetMethod(hookName, BindingFlags.Public | BindingFlags.Static);
                harmony.Patch(m, prefix: new HarmonyMethod(pre));
                ZLog.W("patched-vp " + typeName + "." + methodName);
                HookOk();
            }
            catch (Exception e) { ZLog.W("vp fail " + e.Message); HookFail(typeName, methodName, hookName, e.Message); }
        }

        static object ArchDialogue(object inst)
        {
            var t = inst.GetType();
            var dp = t.GetProperty("Dialogue", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            return dp != null ? dp.GetValue(inst) : null;
        }

        static void SetArchDialogue(object inst, object val)
        {
            var t = inst.GetType();
            var dp = t.GetProperty("Dialogue", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            var sp = dp != null ? dp.GetSetMethod(true) : null;
            if (sp != null) sp.Invoke(inst, new[] { val });
        }

        static object AnyDialogue(object inst)
        {
            try
            {
                var t = inst.GetType();
                var dsp = t.GetProperty("DialogueSet", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var set = dsp != null ? dsp.GetValue(inst) : null;
                if (set == null) return null;
                var m = set.GetType().GetMethod("GetAllDialogues", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var all = m != null ? m.Invoke(set, null) as System.Collections.IEnumerable : null;
                if (all == null) return null;
                foreach (var d in all) { if (d != null) return d; }
            }
            catch (Exception e) { ZLog.W("any dialogue fail " + e.Message); }
            return null;
        }

        public static void ArchitectDialoguePostfix(object __instance)
        {
            try
            {
                if (__instance == null) return;
                if (ArchDialogue(__instance) != null) return;
                var d = AnyDialogue(__instance);
                if (d == null) { ZLog.W("architect: no fallback dialogue"); return; }
                SetArchDialogue(__instance, d);
                ZLog.W("architect: fallback dialogue applied");
            }
            catch (Exception e) { ZLog.W("architect dialogue fail " + e.Message); }
        }

        static bool _victoryShown;

        // 3.3.19：WinRun 是返回 Task 的 async 方法。旧实现兜底分支 return false 跳过原方法，
        // 会让该方法返回 null Task -> 调用方 await null 抛 NRE -> 第三层通关结算卡死。
        // 现在：兜底时给一个已完成的 Task，并手动走与战败对称的胜利结算链路。
        public static bool ArchitectWinRunPrefix(object __instance, ref System.Threading.Tasks.Task __result)
        {
            try
            {
                if (__instance == null) return true;
                if (ArchDialogue(__instance) != null) { ZLog.W("architect winrun: dialogue ok"); return true; }
                var d = AnyDialogue(__instance);
                if (d != null)
                {
                    SetArchDialogue(__instance, d);
                    ZLog.W("architect winrun: dialogue fixed from set");
                    return true;
                }
                ZLog.W("architect winrun: no dialogue -> force victory settle");
                __result = System.Threading.Tasks.Task.CompletedTask;   // 绝不能返回 null Task
                ShowVictoryScreen("architect");
                return false;
            }
            catch (Exception e) { ZLog.W("architect winrun fail " + e.GetBaseException().Message); }
            return true;
        }

        // 胜利结算：与 ShowDefeatScreen 对称（OnEnded(true) -> NGameOverScreen -> OverlayStack.Push）
        // 3.3.19：给召唤物加成 -> 累计次数，并给手牌里的「万灵盛宴」减 1 费（最低 1）
        public static void RewardSummonBuff(Player pl)
        {
            try
            {
                if (pl == null) return;
                var st = ZhijiStore.Of(pl);
                st.SummonBuff++;
                var hand = MegaCrit.Sts2.Core.Entities.Cards.CardPile.Get(MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand, pl);
                int n = 0;
                if (hand != null && hand.Cards != null)
                {
                    foreach (var c in hand.Cards)
                    {
                        if (!(c is FeastFinale)) continue;
                        var ec = c.EnergyCost;
                        if (ec == null) continue;
                        int before = ec.GetResolved();
                        if (before <= 1) continue;
                        ec.UpgradeBy(-1);
                        try { ec.FinalizeUpgrade(); } catch { }
                        if (ec.GetResolved() < before) n++;
                    }
                }
                ZLog.W("summon buff #" + st.SummonBuff + " -> feast finale -" + n + " cost");
            }
            catch (Exception e) { ZLog.W("summon buff fail " + e.Message); }
        }

        public static bool ShowVictoryScreen(string tag)
        {
            if (_victoryShown) { ZLog.W("victory: already shown"); return true; }
            try
            {
                var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                var rs = rm != null ? rm.DebugOnlyGetState() : null;
                if (rm == null || rs == null) { ZLog.W("victory: no run state"); return false; }
                var serialized = rm.OnEnded(true);
                ZLog.W("victory(" + tag + "): OnEnded(true) -> " + (serialized.success ? "ok" : "failed") + " gameOver=" + rm.IsGameOver);
                var screen = MegaCrit.Sts2.Core.Nodes.Screens.GameOverScreen.NGameOverScreen.Create(rs, serialized);
                var stack = MegaCrit.Sts2.Core.Nodes.Screens.Overlays.NOverlayStack.Instance;
                if (screen == null || stack == null) { ZLog.W("victory: screen/stack null"); return false; }
                stack.Push(screen);
                _victoryShown = true;
                ZLog.W("victory: screen pushed");
                return true;
            }
            catch (Exception e) { ZLog.W("victory: push fail " + e.GetBaseException().Message); return false; }
        }

        public static void StartEngineLogTimer()
        {
            if (_logTimerStarted) return;
            _logTimerStarted = true;
            try
            {
                var tree = Godot.Engine.GetMainLoop() as Godot.SceneTree;
                if (tree == null) { ZLog.W("no tree for log timer"); return; }
                var t = new Godot.Timer();
                t.WaitTime = 60.0;
                t.Autostart = true;
                t.Timeout += () =>
                {
                    bool dbgLog = false;
                    try { dbgLog = Godot.FileAccess.FileExists(Godot.ProjectSettings.GlobalizePath("user://zhiji_debug")); } catch { }
                    if (!dbgLog) return;
                    CopyEngineLog("live");
                    try
                    {
                        var p1 = Godot.ProjectSettings.GlobalizePath("user://autoslay.log");
                        if (System.IO.File.Exists(p1))
                        {
                            try { System.IO.File.Copy(p1, "/storage/emulated/0/Android/data/com.megacrit.sts2re/files/autoslay.log", true); } catch { }
                            try { System.IO.File.Copy(p1, "/storage/emulated/0/Download/autoslay.log", true); } catch { }
                        }
                    }
                    catch { }
                };
                // 启动阶段场景树正在构建子节点，直接 AddChild 会失败（Parent node is busy setting up children）
                tree.Root.CallDeferred(Godot.Node.MethodName.AddChild, t);
                ZLog.W("engine log timer started (deferred)");
            }
            catch (Exception e) { ZLog.W("log timer fail " + e.Message); }
        }

        // 复制游戏引擎日志到外部存储（排查卡死用）
        public static void CopyEngineLog(string tag)
        {
            try
            {
                string[] cands = {
                    Godot.ProjectSettings.GlobalizePath("user://logs/sts2.log"),
                    "/data/data/com.megacrit.sts2re/files/logs/sts2.log",
                    "/data/user/0/com.megacrit.sts2re/files/logs/sts2.log"
                };
                foreach (var src in cands)
                {
                    if (!System.IO.File.Exists(src)) continue;
                    var dst = "/storage/emulated/0/Download/engine_" + tag + ".log";
                    System.IO.File.Copy(src, dst, true);
                    ZLog.W("engine log copied -> " + dst);
                    return;
                }
                ZLog.W("engine log not found");
            }
            catch (Exception e) { ZLog.W("copy engine log fail " + e.Message); }
        }

        // ===== 死亡结算（3.3.2 重做）=====
        // 旧实现的问题：三处（回合开始 / tick / 视觉 tick）各自 `_ = HandlePlayerDeath(...)`，
        // 紧接着又用反射去乱调 LoseCombat，async 竞态 + 早于 pending-loss 登记，
        // 结果 HP=0 时仍停在战斗界面（待办 #1）。
        // 新实现：统一入口 → await HandlePlayerDeath（带超时兜底）→ 下一帧在主线程调 LoseCombat()。
        static bool _deathLosePending;
        static double _deathLoseDueMsec;
        static bool _defeatScreenShown;
        static string _deathTag = "death";

        // 当前战斗房间（PendingLoss 需要）
        static MegaCrit.Sts2.Core.Rooms.CombatRoom CurrentCombatRoomDebug()
        {
            try
            {
                var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                var rs = rm != null ? rm.DebugOnlyGetState() : null;
                if (rs == null) return null;
                return rs.CurrentRoom as MegaCrit.Sts2.Core.Rooms.CombatRoom;
            }
            catch { return null; }
        }

        // 等价引擎的死亡登记：把「本场要输」记到 CombatTurnState.PendingLoss
        // 注意：CombatManager.LiveTurnStateFor / PendingLossState 都是 internal，只能反射。
        static object LiveTurnState(object cm)
        {
            try
            {
                var mi = cm.GetType().GetMethod("LiveTurnStateFor",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                if (mi == null) return null;
                var idProp = cm.GetType().GetProperty("CurrentCombatId",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                var id = idProp != null ? idProp.GetValue(cm) : null;
                return mi.Invoke(cm, new object[] { id });
            }
            catch (Exception e) { ZLog.W("turn state fail " + e.GetBaseException().Message); return null; }
        }

        static bool MarkPendingLoss(object cm, object turnState)
        {
            try
            {
                if (cm == null || turnState == null) return false;
                var prop = turnState.GetType().GetProperty("PendingLoss",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                if (prop == null) { ZLog.W("pending: no PendingLoss prop"); return false; }
                if (prop.GetValue(turnState) != null) return true;   // 已登记
                var room = CurrentCombatRoomDebug();
                if (room == null) { ZLog.W("pending: no combat room"); return false; }
                var inst = Activator.CreateInstance(prop.PropertyType, new object[] { room });
                prop.SetValue(turnState, inst);
                return true;
            }
            catch (Exception e) { ZLog.W("pending fail " + e.GetBaseException().Message); return false; }
        }

        static bool ProcessPendingLoss(object cm, object turnState)
        {
            try
            {
                var mi = cm.GetType().GetMethod("ProcessPendingLoss",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                if (mi == null) { ZLog.W("process: method not found"); return false; }
                mi.Invoke(cm, new object[] { turnState });
                return true;
            }
            catch (Exception e) { ZLog.W("process fail " + e.GetBaseException().Message); return false; }
        }

        // 兜底入口：tick 里发现玩家已死但引擎没结算时调用（幂等）
        public static void EnsureDeathSettled(Player player, string tag)
        {
            try
            {
                if (player == null || player.Creature == null) return;
                if (!player.Creature.IsDead && player.Creature.CurrentHp > 0) return;
                var st = ZhijiStore.Of(player);
                if (st.DeathHandled) return;
                st.DeathHandled = true;
                st.AutoPlayPending = false;
                var cm = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                if (cm == null || !cm.IsInProgress)
                {
                    ZLog.W(tag + ": death, no live combat (settle skipped)");
                    return;
                }
                ZLog.W(tag + ": death settle start hp=" + player.Creature.CurrentHp
                    + " aboutToLose=" + cm.IsAboutToLose + " ending=" + cm.IsEnding);
                // 死亡表现：收起立绘、藏掉原版角色、改显示「肉堆」死亡贴图
                try
                {
                    bool red = st.Form == ZhijiForm.RedGod;
                    Visuals.HideOverlay();
                    Visuals.HidePlayerCreature(player);
                    Visuals.ShowDeathSprite(red);
                }
                catch (Exception ev) { ZLog.W(tag + ": death visuals fail " + ev.Message); }
                _deathTag = tag;
                _ = SettleDeathAsync(cm, cm.CurrentCombatId, player, tag);
            }
            catch (Exception e) { ZLog.W(tag + ": death settle fail " + e.Message); }
        }

        static async System.Threading.Tasks.Task SettleDeathAsync(
            MegaCrit.Sts2.Core.Combat.CombatManager cm,
            MegaCrit.Sts2.Core.Combat.CombatId? id,
            Player player, string tag)
        {
            bool done = false;
            try
            {
                var death = cm.HandlePlayerDeath(id, player);
                // HandlePlayerDeath 会等回合循环，循环停摆时可能永不完成：超时后照样继续收尾
                var timeout = System.Threading.Tasks.Task.Delay(2000);
                done = await System.Threading.Tasks.Task.WhenAny(death, timeout) == death;
                if (done) { try { await death; } catch (Exception ed) { ZLog.W(tag + ": HandlePlayerDeath threw " + ed.GetBaseException().Message); } }
            }
            catch (Exception e) { ZLog.W(tag + ": settle async fail " + e.GetBaseException().Message); }
            try
            {
                ZLog.W(tag + ": HandlePlayerDeath done=" + done + " aboutToLose=" + cm.IsAboutToLose
                    + " inProgress=" + cm.IsInProgress + " ending=" + cm.IsEnding);
            }
            catch { }
            // 交给主线程下一帧执行：先给引擎 0.25s 自己处理 pending loss，避免重复结算
            _deathLoseDueMsec = Godot.Time.GetTicksMsec() + 50;
            _deathLosePending = true;
        }

        // 由 _Process 在主线程调用（每帧）
        public static void FlushDeathLose()
        {
            if (!_deathLosePending) return;
            try
            {
                if (Godot.Time.GetTicksMsec() < _deathLoseDueMsec) return;
                var cm = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                string tag = _deathTag ?? "death";
                if (cm == null) { _deathLosePending = false; ZLog.W(tag + ": flush lose skipped (no manager)"); return; }
                if (!cm.IsInProgress) { _deathLosePending = false; ZLog.W(tag + ": flush lose skipped (combat ended)"); return; }
                if (cm.IsEnding) { _deathLosePending = false; ZLog.W(tag + ": flush lose skipped (engine already ending)"); return; }
                _deathLosePending = false;
                // 引擎链路：PendingLoss 登记后由 ProcessPendingLoss 结束战斗
                var ts = LiveTurnState(cm);
                if (ts != null && MarkPendingLoss(cm, ts))
                {
                    bool ok = ProcessPendingLoss(cm, ts);
                    ZLog.W(tag + ": flush ProcessPendingLoss ok=" + ok + " inProgress=" + cm.IsInProgress);
                }
                // 战斗界面已收尾，再弹战败结算
                ShowDefeatScreen();
            }
            catch (Exception e)
            {
                _deathLosePending = false;
                ZLog.W((_deathTag ?? "death") + ": flush lose fail " + e.GetBaseException().Message);
            }
        }

        // 战败界面：RunManager.OnEnded(false) -> NGameOverScreen.Create -> NOverlayStack.Push
        static bool ShowDefeatScreen()
        {
            if (_defeatScreenShown) return true;
            try
            {
                var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                var rs = rm != null ? rm.DebugOnlyGetState() : null;
                if (rm == null || rs == null) { ZLog.W("defeat: no run state"); return false; }
                var serialized = rm.OnEnded(false);
                ZLog.W("defeat: OnEnded(false) -> " + (serialized.success ? "ok" : "failed") + " gameOver=" + rm.IsGameOver);
                var screen = MegaCrit.Sts2.Core.Nodes.Screens.GameOverScreen.NGameOverScreen.Create(rs, serialized);
                var stack = MegaCrit.Sts2.Core.Nodes.Screens.Overlays.NOverlayStack.Instance;
                if (screen == null || stack == null) { ZLog.W("defeat: screen/stack null"); return false; }
                stack.Push(screen);
                _defeatScreenShown = true;
                ZLog.W("defeat: game over screen pushed");
                return true;
            }
            catch (Exception e) { ZLog.W("defeat: push fail " + e.GetBaseException().Message); return false; }
        }

        // tick 兜底：扫描玩家血量为 0 但引擎还没结算的情况
        public static void TickDeathSettle()
        {
            try
            {
                FlushDeathLose();
                var cm = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                if (cm == null || !cm.IsInProgress) return;
                var cs = cm.DebugOnlyGetState();
                if (cs == null || cs.Players == null) return;
                foreach (var pl in cs.Players)
                {
                    if (pl == null || pl.Creature == null) continue;
                    if (!pl.Creature.IsDead && pl.Creature.CurrentHp > 0) continue;
                    EnsureDeathSettled(pl, "tick");
                }
            }
            catch (Exception e) { ZLog.W("tick death settle fail " + e.Message); }
        }

        public static void CombatEndPrefix()
        {
            try
            {
                Visuals.HideOverlay();
                if (PlayerDeathHandled())
                {
                    // 死亡结算：保持原版角色隐藏，死亡贴图留在屏幕上（战败界面背景）
                    var plD = CurrentPlayer();
                    if (plD != null)
                    {
                        try { Visuals.HidePlayerCreature(plD); } catch { }
                        try { Visuals.ShowDeathSprite(ZhijiStore.Of(plD).Form == ZhijiForm.RedGod); } catch { }
                    }
                    ZLog.W("combat end: keep death sprite");
                }
                else
                {
                    Visuals.RestorePlayerCreature();
                }
            }
            catch (Exception e) { ZLog.W("combat end hide fail " + e.Message); }
        }

        // 结算/战败界面被推入时回调
        public static void OverlayPushPostfix(MegaCrit.Sts2.Core.Nodes.Screens.Overlays.IOverlayScreen screen)
        {
            try
            {
                if (screen == null) return;
                string n = screen.GetType().Name;
                if (!n.Contains("GameOver")) return;
                ZLog.W("game over screen pushed -> hide self-drawn");
                Visuals.HideAllSelfDrawn("game over");
            }
            catch (Exception e) { ZLog.W("overlay push postfix fail " + e.Message); }
        }

        // 当前玩家
        static Player CurrentPlayer()
        {
            try
            {
                var cm = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                var cs = cm != null ? cm.DebugOnlyGetState() : null;
                if (cs != null && cs.Players != null && cs.Players.Count > 0) return cs.Players[0];
            }
            catch { }
            try
            {
                var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                var rs = rm != null ? rm.DebugOnlyGetState() : null;
                if (rs != null && rs.Players != null && rs.Players.Count > 0) return rs.Players[0];
            }
            catch { }
            return null;
        }

        // 玩家是否已走死亡结算（用于视觉分支）
        static bool PlayerDeathHandled()
        {
            try
            {
                var pl = CurrentPlayer();
                if (pl == null) return false;
                return ZhijiStore.Of(pl).DeathHandled;
            }
            catch { return false; }
        }

        public static void CombatUiExitPostfix(object __instance)
        {
            try { Visuals.HideOverlay(); Visuals.RestorePlayerCreature(); Visuals.HideDeathSprite("ui exit"); } catch (Exception e) { ZLog.W("ui exit fail " + e.Message); }
        }

        public static void CreateVisualsPostfix(object __instance, object __result)
        {
            try { CharPatches.AfterCreateVisuals(__instance, __result); }
            catch (Exception e) { ZLog.W("visuals postfix fail " + e.Message); }
        }

        public static bool LocTextPrefix(MegaCrit.Sts2.Core.Localization.LocString __instance, ref string __result)
        {
            try
            {
                // 3.3.90（第 33 轮）：药水描述带 DynamicVars 占位符（{Pulse}/{Bleed}/...）。本前缀直接把
                // Loc 原文当结果返回，会绕过游戏 SmartFormat，导致药水 tooltip 显示字面量 {Pulse}
                // （r34b 实测）。potions 表交还游戏原生格式化：先确保表已合并，再放行原 GetFormattedText。
                try
                {
                    if (__instance != null && __instance.LocTable == "potions")
                    {
                        try
                        {
                            var lmP = MegaCrit.Sts2.Core.Localization.LocManager.Instance;
                            if (lmP != null)
                            {
                                var ltP = lmP.GetTable("potions");
                                if (ltP != null) Loc.Ensure("potions", ltP);
                            }
                        }
                        catch { }
                        return true;
                    }
                }
                catch { }
                string v;
                if (__instance != null && Loc.TryGet(__instance.LocTable, __instance.LocEntryKey, out v))
                {
                    __result = v;
                    return false;
                }
                // 惰性补齐：引擎按需加载的表（如 enchantments）第一次查不到时，主动拉表并合并
                try
                {
                    if (__instance != null && !string.IsNullOrEmpty(__instance.LocTable))
                    {
                        var lm = MegaCrit.Sts2.Core.Localization.LocManager.Instance;
                        if (lm != null)
                        {
                            var lt = lm.GetTable(__instance.LocTable);
                            if (lt != null)
                            {
                                Loc.Ensure(__instance.LocTable, lt);
                                if (Loc.TryGet(__instance.LocTable, __instance.LocEntryKey, out v)) { __result = v; return false; }
                            }
                        }
                    }
                }
                catch { }
            }
            catch { }
            return true;
        }

        public static bool LocRawPrefix(MegaCrit.Sts2.Core.Localization.LocString __instance, ref string __result)
            => LocTextPrefix(__instance, ref __result);

        public static void SelectFinalizer(Exception __exception)
        {
            if (__exception != null) ZLog.W("EX in select: " + __exception.GetType().Name + ": " + __exception.Message + "\n" + __exception.StackTrace);
        }

        static void TryAddFinalizer(Harmony harmony, string typeName, string methodName, string hookName)
        {
            try
            {
                var asm = GameAsm();
                var t = asm != null ? asm.GetType(typeName, false) : null;
                if (t == null) { ZLog.W("no type " + typeName); HookFail(typeName, methodName, hookName, "no type"); return; }
                var m = t.GetMethod(methodName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
                if (m == null) { ZLog.W("no method " + methodName); HookFail(typeName, methodName, hookName, "no method"); return; }
                var hook = typeof(ZhijiPatcher).GetMethod(hookName, BindingFlags.Public | BindingFlags.Static);
                harmony.Patch(m, finalizer: new HarmonyMethod(hook));
                ZLog.W("patched-fin " + typeName + "." + methodName);
                HookOk();
            }
            catch (Exception e) { ZLog.W("finalizer fail " + typeName + "." + methodName + " " + e.Message); HookFail(typeName, methodName, hookName, e.Message); }
        }

        static void TryPatch(Harmony harmony, string typeName, string methodName, string hookName)
        {
            try
            {
                var asm = GameAsm();
                if (asm == null) { ZLog.W("no sts2 asm"); HookFail(typeName, methodName, hookName, "no asm"); return; }
                var t = asm.GetType(typeName, false);
                if (t == null) { ZLog.W("no type " + typeName); HookFail(typeName, methodName, hookName, "no type"); return; }
                var m = t.GetMethod(methodName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
                if (m == null) { ZLog.W("no method " + methodName); HookFail(typeName, methodName, hookName, "no method"); return; }
                var hook = typeof(ZhijiPatcher).GetMethod(hookName, BindingFlags.Public | BindingFlags.Static);
                harmony.Patch(m, postfix: new HarmonyMethod(hook));
                ZLog.W("patched " + typeName + "." + methodName);
                HookOk();
            }
            catch (Exception e) { ZLog.W("patch fail " + typeName + "." + methodName + " " + e.Message); HookFail(typeName, methodName, hookName, e.Message); }
        }

        static Type[] _mine;

        public static Type[] Mine()
        {
            if (_mine != null) return _mine;
            var list = new List<Type>();
            foreach (var t in typeof(Zhiji).Assembly.GetTypes())
            {
                if (t.IsAbstract || t.IsInterface) continue;
                if (typeof(AbstractModel).IsAssignableFrom(t)) list.Add(t);
            }
            _mine = list.ToArray();
            ZLog.W("mine types=" + _mine.Length);
            return _mine;
        }

        public static void BeforeInit()
        {
            try
            {
                var f = typeof(ModelDb).GetField("_allAbstractModelSubtypes", BindingFlags.NonPublic | BindingFlags.Static);
                if (f != null) f.SetValue(null, null);
                ZLog.W("init prefix, cache cleared");
            }
            catch (Exception e) { ZLog.W("init prefix fail " + e.Message); }
        }

        public static void BeforeGetSubtypes()
        {
            // no-op, kept for symmetry
        }

        static CharacterModel PickZhiji()
        {
            return ModelDb.GetByIdOrNull<CharacterModel>(ModelDb.GetId(typeof(Zhiji)));
        }

        // 用吱咿原位顶替「故障机器人」的插槽：走原版按钮的完整路径，输入/高亮/启程全部正常
        static List<CharacterModel> Substitute(IEnumerable<CharacterModel> src)
        {
            var list = new List<CharacterModel>(src ?? new CharacterModel[0]);
            var mine = PickZhiji();
            if (mine == null) return list;
            if (!list.Contains(mine)) list.Add(mine);   // 追加为第6个，保留原版5人
            return list;
        }

        public static void AfterUnlockCharacters(ref IEnumerable<CharacterModel> __result)
        {
            try { __result = Substitute(__result); }
            catch (Exception e) { ZLog.W("unlock chars fail " + e.Message); }
        }

        // 3.3.68（O-34 验证时新发现）：红神之心/失控之心是事件遗物，不在任何 RelicPool 的 AllRelics 里，
        // 因而也不在 UnlockState.Relics 中；原版遗物详情页（NInspectRelicScreen）对“不在解锁集合”的遗物
        // 一律显示 Locked，即使玩家已经持有。把两件事件遗物并入解锁集合（它们本来就没有时间线解锁门槛；
        // 是否已见仍由 DiscoveredRelics 决定，未见过会显示 Undiscovered 而不是 Locked）。
        public static void AfterUnlockRelics(ref IEnumerable<RelicModel> __result)
        {
            try
            {
                var list = __result != null ? new List<RelicModel>(__result) : new List<RelicModel>();
                bool changed = false;
                foreach (var r in new RelicModel[] { ModelDb.Relic<RedGodHeart>(), ModelDb.Relic<UnboundHeart>() })
                {
                    if (r == null) continue;
                    if (!list.Any(x => x != null && x.Id == r.Id)) { list.Add(r); changed = true; }
                }
                if (changed) __result = list;
            }
            catch (Exception e) { ZLog.W("unlock relics fail " + e.Message); }
        }

        static bool _loggedChars;

        public static void AfterAllCharacters(ref IEnumerable<CharacterModel> __result)
        {
            try
            {
                var list = Substitute(__result);
                __result = list;
                if (!_loggedChars) { _loggedChars = true; ZLog.W("AllCharacters -> " + list.Count + " (append zhiji)"); }
            }
            catch (Exception e) { ZLog.W("allchars fail " + e.Message); }
        }

        public static void AfterGetSubtypes(ref Type[] __result)
        {
            try
            {
                var mine = Mine();
                var list = new List<Type>(__result ?? new Type[0]);
                bool changed = false;
                foreach (var t in mine) if (!list.Contains(t)) { list.Add(t); changed = true; }
                if (changed) __result = list.ToArray();
            }
            catch (Exception e) { ZLog.W("subtypes fail " + e.Message); }
        }

        static bool _injected;

        public static void AfterModelDbInit()
        {
            try
            {
                if (!_injected)
                {
                    _injected = true;
                    int n = 0;
                    foreach (var t in typeof(Zhiji).Assembly.GetTypes())
                    {
                        if (t.IsAbstract || t.IsInterface) continue;
                        if (!typeof(AbstractModel).IsAssignableFrom(t)) continue;
                        try { ModelDb.Inject(t); n++; }
                        catch (Exception e) { ZLog.W("inject fail " + t.Name + " " + e.Message); }
                    }
                    // InitIds 在启动早期会失败（缓存未初始化），这里不需要，跳过
                    try
                    {
                        var sf = typeof(ModelDb).GetField("_allAbstractModelSubtypes", BindingFlags.NonPublic | BindingFlags.Static);
                        if (sf != null) sf.SetValue(null, null);
                        ZLog.W("subtype cache left null (getter patch appends)");
                    }
                    catch (Exception e) { ZLog.W("subtype reset fail " + e.Message); }
                    int cleared = 0;
                    foreach (var f in typeof(ModelDb).GetFields(BindingFlags.Static | BindingFlags.NonPublic))
                    {
                        try
                        {
                            if (f.FieldType.IsGenericType && f.FieldType.GetGenericTypeDefinition() == typeof(Nullable<>)) continue;
                            if (!f.Name.StartsWith("_all") && f.Name != "_acts" && f.Name != "_actsByIndex" && f.Name != "_badges" && f.Name != "_achievements") continue;
                            f.SetValue(null, null); cleared++;
                        }
                        catch { }
                    }
                    ZLog.W("injected models=" + n + " caches cleared=" + cleared);
                }
                var did = ModelDb.GetId(typeof(Drive));
                var cid = ModelDb.GetId(typeof(Zhiji));
                var rid = ModelDb.GetId(typeof(FleshStilts));
                var pid = ModelDb.GetId(typeof(BleedPower));
                ZLog.W("db all=" + ModelDb.All.Count() + " cards=" + ModelDb.AllCards.Count() + " chars=" + ModelDb.AllCharacters.Count() + " relics=" + ModelDb.AllRelics.Count());
                ZLog.W("ids drive=[" + did.Category + "/" + did.Entry + "] char=[" + cid.Category + "/" + cid.Entry + "]");
                ZLog.W("lookup drive=" + (ModelDb.GetByIdOrNull<CardModel>(did) != null)
                    + " char=" + (ModelDb.GetByIdOrNull<CharacterModel>(cid) != null)
                    + " relic=" + (ModelDb.GetByIdOrNull<RelicModel>(rid) != null)
                    + " power=" + (ModelDb.GetByIdOrNull<PowerModel>(pid) != null));
                // 3.3.95（红队 P1 #9）：卡池/遗物池硬校验——启动即核对期望模型、稀有度、Basic 标签与空值。
                try { ZLog.W("pool validate cards: " + ZhijiCardPool.ValidateRuntime()); }
                catch (Exception ePVC) { ZLog.W("pool validate cards fail " + ePVC.GetBaseException().Message); }
                try { ZLog.W("pool validate relics: " + ZhijiRelicPool.ValidateRuntime()); }
                catch (Exception ePVR) { ZLog.W("pool validate relics fail " + ePVR.GetBaseException().Message); }
            }
            catch (Exception e) { ZLog.W("dbcheck fail " + e.Message); }
        }

        public static void AfterGetTable(object __result, string name)
        {
            try { Loc.Ensure(name, __result as LocTable); } catch (Exception e) { ZLog.W("loc hook fail " + e.Message); }
        }

        public static bool BypassStand;
        // 3.3.63（O-23）：调试命令 killminion 临时绕过 Osty 闪避；正常战斗始终为 false。
        public static bool BypassOstyDodge;
        // 3.3.72：调试命令 t:forcedodge 临时让玩家闪避必定命中；正常战斗始终为 false。
        public static bool ForceDodge;
        // 3.3.78：调试命令 t:forcedodge:never 临时让玩家/血肉不触发闪避；正常战斗始终为 false。
        public static bool ForceNoDodge;
        static bool _overflowBusy;

        // 手牌超过 10 张时，让玩家自选弃牌（弃到 10 张）
        public static async void FixHandOverflow(MegaCrit.Sts2.Core.Entities.Players.Player p)
        {
            if (_overflowBusy || p == null) return;
            try
            {
                var pile = MegaCrit.Sts2.Core.Entities.Cards.CardPile.Get(
                    MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand, p);
                if (pile == null) return;
                int over = pile.Cards.Count - 10;
                if (over <= 0) return;
                _overflowBusy = true;
                var prefs = new MegaCrit.Sts2.Core.CardSelection.CardSelectorPrefs(
                    MegaCrit.Sts2.Core.CardSelection.CardSelectorPrefs.DiscardSelectionPrompt, over);
                var ctx = new MegaCrit.Sts2.Core.GameActions.Multiplayer.BlockingPlayerChoiceContext();
                var sel = await MegaCrit.Sts2.Core.Commands.CardSelectCmd.FromCombatPile(ctx, pile, p, prefs);
                int n = 0;
                foreach (var c in sel)
                {
                    await MegaCrit.Sts2.Core.Commands.CardCmd.Discard(ctx, c);
                    n++;
                }
                ZLog.W("overflow: discarded " + n + " (was over by " + over + ")");
            }
            catch (Exception e) { ZLog.W("overflow fix fail " + e.Message); }
            finally { _overflowBusy = false; }
        }

        // SetUpCombat 之前也尝试强化一次（若此时敌人已存在，UI 构建时会用上强化后的血量）
        public static void BeforeSetUpCombat()
        {
            try
            {
                var cm = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                var cs = cm != null ? cm.DebugOnlyGetState() : null;
                if (cs == null || cs.Enemies == null || cs.Enemies.Count == 0) return;
                int n = ApplyBuffToEnemies(cs.Enemies);
                if (n > 0) { ZLog.W("buff enemies(pre) count=" + n); Visuals.RefreshEnemyHpBars(); }
            }
            catch (Exception e) { ZLog.W("buff pre fail " + e.Message); }
        }


        // 通过反射调用 set_MaxHp / set_CurrentHp（公开 setter，会触发血量变更事件 → 血条刷新）
        static void SetHpWithEvents(MegaCrit.Sts2.Core.Entities.Creatures.Creature c, int max, int cur)
        {
            try
            {
                var t = typeof(MegaCrit.Sts2.Core.Entities.Creatures.Creature);
                var pm = t.GetProperty("MaxHp", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                var pc = t.GetProperty("CurrentHp", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (pm != null) pm.SetValue(c, max);
                if (pc != null) pc.SetValue(c, cur);
                else c.SetCurrentHpInternal(cur);
            }
            catch (Exception e) { ZLog.W("set hp fail " + e.Message); }
        }

        // 统一的强化实现（按基础血量 × 倍率，重复调用不会叠加）
        static int ApplyBuffToEnemies(System.Collections.Generic.IEnumerable<MegaCrit.Sts2.Core.Entities.Creatures.Creature> enemies)
        {
            int n = 0;
            if (enemies == null || Visuals.BuffMode == 0) return 0;
            int act = 1;
            try
            {
                var cm2 = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                var cs2 = cm2 != null ? cm2.DebugOnlyGetState() : null;
                var rs = cs2 != null && cs2.Players != null && cs2.Players.Count > 0 ? cs2.Players[0].RunState : null;
                if (rs != null) act = rs.CurrentActIndex + 1;
            }
            catch { }
            int mult = Visuals.BuffMode == 2 ? 4000 : (act <= 1 ? 5 : (act == 2 ? 10 : 20));
            foreach (var e in enemies)
            {
                if (e == null) continue;
                object key = e;
                if (!_enemyBaseHp.ContainsKey(key)) _enemyBaseHp[key] = (int)e.MaxHp;
                int baseHp = _enemyBaseHp[key];
                int beforeHp = e.MaxHp;
                SetHpWithEvents(e, baseHp * mult, baseHp * mult);
                ZLog.W("buff enemy: base=" + baseHp + " before=" + beforeHp + " after=" + e.MaxHp + "/" + e.CurrentHp + " x" + mult);
                n++;
            }
            return n;
        }

        public static void AfterSetUpCombat()
        {
            try
            {
                // 只对吱咿生效：否则会改掉原版角色的立绘/数值
                try
                {
                    var cmG = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                    var csG = cmG != null ? cmG.DebugOnlyGetState() : null;
                    var plG = csG != null && csG.Players != null && csG.Players.Count > 0 ? csG.Players[0] : null;
                    // 每场战斗刷新"是否吱咿"缓存，避免上一局的缓存影响这一局
                    try { _zhijiRunCached = plG != null && plG.Character != null && plG.Character.Id.Entry == "ZHIJI"; } catch { }
                    if (plG == null || plG.Character == null || plG.Character.Id.Entry != "ZHIJI") return;
                }
                catch { return; }
                // 敌人基础血量缓存按场次存活：不清会一直持有旧战斗的 Creature（内存泄漏）
                try { _enemyBaseHp.Clear(); } catch { }
                _winResolved = false;
                // 每场战斗重置死亡收尾状态，否则第二次死亡不会弹结算界面
                _defeatScreenShown = false;
                _deathLosePending = false;
                _enemyBuffed = false;
                _redHandPending = 0;
                _lastRebuildTurn = -1;
                _forceRedHand = false;
                _rebuilding = false;
                _exhausting.Clear();
                try
                {
                    var cmR = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                    var csR = cmR != null ? cmR.DebugOnlyGetState() : null;
                    var zp = csR != null && csR.Players != null && csR.Players.Count > 0 ? csR.Players[0] : null;
                    var z0 = ZhijiStore.Of(zp);
                    bool unboundHeart = false;
                    try { unboundHeart = zp != null && zp.Relics != null && zp.Relics.Any(r => r is UnboundHeart); } catch { }
                    z0.Form = unboundHeart ? ZhijiForm.RedGod : ZhijiForm.Normal;
                    if (unboundHeart)
                    {
                        Visuals.ShowOverlay(true);
                        // 把牌组里未附魔的攻击/技能牌补上「失控」
                        try
                        {
                            int enchN = 0;
                            if (zp.Deck != null && zp.Deck.Cards != null)
                                foreach (var c in zp.Deck.Cards)
                                {
                                    if (c == null || c.Enchantment != null) continue;
                                    if (c.Type != MegaCrit.Sts2.Core.Entities.Cards.CardType.Attack && c.Type != MegaCrit.Sts2.Core.Entities.Cards.CardType.Skill) continue;
                                    try { MegaCrit.Sts2.Core.Commands.CardCmd.Enchant<UnboundRage>(c, 1m); enchN++; } catch { }
                                }
                            if (enchN > 0) ZLog.W("unbound heart enchanted " + enchN + " deck cards");
                        }
                        catch { }
                    }
                    z0.RForm = RedForm.Balance;
                    z0.Pulse = 0; z0.Hunger = 0; z0.Feast = 0; z0.Stand = 0;
                    z0.Craving = 0; z0.Reap = 0; z0.Debt = 0; z0.LastBleed = 0;
                    z0.AtkCount = 0; z0.DefCount = 0;
                    // 3.3.115（P0 复核）：新战斗重置「本回合已可操作」标记（避免上一场 GuideReadyTurn=1 让第二场 setup
                    // 在能量重置前被误判为可操作而提前触发 ①②③）。
                    z0.GuideReadyTurn = -1;
                    z0.GuideSawEmptyPlay = false;
                    z0.PendingRevert = false; z0.GotEndCard = false; z0.Restoring = false; z0.EndCardAllowed = true;
                    z0.BleedTicks = 0;      // 千刀成长按场重置
                    z0.MinionDeathExploded = false;   // 每场战斗允许爆裂一次
                    z0.VassalFreeRevive = false;      // 每场战斗第一次复活免费
                    z0.DeathHandled = false;
                    z0.StandHungerTurn = -2;
                    // 3.3.98（A-P0 #1）：事件给的下一场战斗资源在清零之后注入，且只生效一场。
                    ZhijiStore.ApplyEventCarry(zp);
                    // 3.3.98（C10/复核）：收获的永久自助餐成长每场战斗继承。
                    ZhijiStore.ApplyFeastGrowth(zp);
                    ZLog.W("combat state reset (hp kept) guideReady=" + z0.GuideReadyTurn + " sawEmpty=" + z0.GuideSawEmptyPlay);
                }
                catch (Exception e0) { ZLog.W("combat state reset fail " + e0.Message); }
                // 3.3.55：必须在状态清零之后执行。
                // 旧顺序（OnCombatSetUp 在清零之前）会把猩红摇篮的 +3 搏动当场清掉，
                // 卑贱王冠则变成「首战 +4、之后每战 +2」。
                ZhijiHooks.OnCombatSetUp();

                // 调试模式：敌人血量 ×N（默认 400），方便一场战斗内跑完整套流程
                try
                {
                    var cmR2 = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                    var csR = cmR2 != null ? cmR2.DebugOnlyGetState() : null;
                    bool dbg2 = Godot.FileAccess.FileExists(Godot.ProjectSettings.GlobalizePath("user://zhiji_debug"));
                    if (dbg2 && csR != null && csR.Enemies != null)
                    {
                        int mult = 400;
                        try
                        {
                            var mp = Godot.ProjectSettings.GlobalizePath("user://zhiji_hpmult");
                            if (System.IO.File.Exists(mp))
                            {
                                int v;
                                if (int.TryParse(System.IO.File.ReadAllText(mp).Trim(), out v) && v > 0) mult = v;
                            }
                        }
                        catch { }
                        var seen = new System.Collections.Generic.HashSet<object>();
                        foreach (var en in csR.Enemies)
                        {
                            if (en == null) continue;
                            if (!seen.Add(en)) continue;
                            int baseHp = (int)en.MaxHp;
                            en.SetMaxHpInternal(baseHp * mult);
                            if (!en.IsDead) en.SetCurrentHpInternal(en.MaxHp);
                            ZLog.W("debug hp x" + mult + ": " + baseHp + " -> " + en.MaxHp);
                        }
                        Visuals.RefreshEnemyHpBars();
                    }
                }
                catch (Exception e9) { ZLog.W("debug hp buff fail " + e9.Message); }
                {
                    // 3.3.46：恢复无条件显示（3.3.36 的房间门控会让战斗中立绘消失）
                    Visuals.ShowOverlay(ZhijiStore.CurrentForm() == ZhijiForm.RedGod);
                }
                HookCombatEvents();
                var cm = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                var st = cm != null ? cm.DebugOnlyGetState() : null;
                try { var pl0 = st != null && st.Players != null && st.Players.Count > 0 ? st.Players[0] : null; if (pl0 != null) { ZhijiStore.ResetCombat(pl0); Visuals.HidePlayerCreature(pl0); } } catch { }
                try { Visuals.Warmup(); } catch { }
                // 兜底：某些入口（调试跳房）不会触发 SetupPlayerTurn，这里延迟补一次回合初始化
                try
                {
                    var plB = st != null && st.Players != null && st.Players.Count > 0 ? st.Players[0] : null;
                    var treeB = Godot.Engine.GetMainLoop() as Godot.SceneTree;
                    if (plB != null && treeB != null)
                    {
                        var tmrB = treeB.CreateTimer(0.8);
                        tmrB.Timeout += () => { try { ZhijiHooks.OnPlayerTurnStart(plB); } catch (Exception eB2) { ZLog.W("turn init fallback fail " + eB2.Message); } };
                    }
                }
                catch (Exception eFB) { ZLog.W("turn init fallback schedule fail " + eFB.Message); }
                if (st != null && st.Players != null && st.Players.Count > 0)
                {
                    var p0 = st.Players[0];
                    var pz = ZhijiStore.Of(p0);
                    bool newRun = !object.ReferenceEquals(_hpInitRun, p0.RunState);
                    bool fullHp = p0.Creature != null && p0.Creature.CurrentHp >= p0.Creature.MaxHp;
                    if (newRun && p0.Creature != null)
                    {
                        _hpInitRun = p0.RunState;   // 无论是否改血，都标记这次 run 已处理
                    }
                    if (newRun && fullHp && p0.Creature != null)
                    {
                        try
                        {
                            // 旧的测试用"开局压到 72 血"逻辑已移除，保留日志
                            ZLog.W("initial hp " + p0.Creature.CurrentHp + "/" + p0.Creature.MaxHp);
                        }
                        catch (Exception e2) { ZLog.W("init hp fail " + e2.Message); }
                    }
                    var ch = p0.Character != null ? p0.Character.Id.Entry : "?";
                    var deck = MegaCrit.Sts2.Core.Entities.Cards.CardPile.Get(MegaCrit.Sts2.Core.Entities.Cards.PileType.Draw, p0);
                    ZLog.W("RUN character=" + ch + " drawPile=" + (deck != null ? deck.Cards.Count : -1));
                    if (deck != null && deck.Cards.Count > 0)
                    {
                        var names = "";
                        for (int i = 0; i < Math.Min(6, deck.Cards.Count); i++) names += deck.Cards[i].Id.Entry + ",";
                        ZLog.W("deck sample: " + names);
                    }
                    try
                    {
                        var rl = "";
                        if (p0.Relics != null) foreach (var r in p0.Relics) rl += r.Id.Entry + ",";
                        ZLog.W("relics: " + rl);
                    }
                    catch { }
                if (Visuals.BuffMode != 0 && st != null && st.Enemies != null)
                {
                    try
                    {
                        int act = 1;
                        try { var rs = p0.RunState; if (rs != null) act = rs.CurrentActIndex + 1; } catch { }
                        int mult = Visuals.BuffMode == 2
                            ? 4000                                            // 测试模式：4000 倍血
                            : (act <= 1 ? 5 : (act == 2 ? 10 : 20));           // 正常：5/10/20 倍
                        int n = 0;
                        foreach (var e in st.Enemies)
                        {
                            if (e == null || e.IsDead) continue;
                            int baseHp = (int)e.MaxHp;
                            SetHpWithEvents(e, baseHp * mult, baseHp * mult);
                            n++;
                        }
                        string hp = "";
                        foreach (var e in st.Enemies) if (e != null) hp += e.MaxHp + "/" + e.CurrentHp + " ";
                        ZLog.W("buff enemies: act=" + act + " x" + mult + " count=" + n + " hp=" + hp);
                        Visuals.RefreshEnemyHpBars();
                    }
                    catch (Exception e3) { ZLog.W("buff enemies fail " + e3.Message); }
                }
                    ZhijiPowers.Sync(p0);
            StartDebugPump();

                }
                ZLog.W("combat setup");
            }
            catch (Exception e) { ZLog.W("setup fail " + e.Message); }
        }

        // 血色舞台：变身后回合结束失去4生命
        public static void BeforeEndTurnCleanup(object __instance)
        {
            try
            {
                var pcs = __instance as PlayerCombatState;
                if (pcs == null) return;
                var f = typeof(PlayerCombatState).GetField("_player", BindingFlags.Instance | BindingFlags.NonPublic);
                var pl = f != null ? f.GetValue(pcs) as Player : null;
                if (pl == null) return;
                var st = ZhijiStore.Of(pl);
                // 3.3.106（第六波 P1）：引擎每回合调用 EndOfTurnCleanup 两次（玩家回合末
                // FlushPlayerHand 与敌方回合末 EndEnemyTurnInternal，CombatManager.cs:2026/3384）。
                // 本钩子内的回合末效果（透支、猩红摇篮 +5 搏动、PendingRevert 回落、血色舞台自损 4）
                // 统一按 PlayerCombatState.TurnNumber 守卫，每回合只生效一次（不改数值/文案）。
                int guardTurn = -1;
                try { guardTurn = pcs.TurnNumber; } catch { }
                // 3.3.110（B1）：实测污浊额外回合 TurnNumber 会 +1（额外回合开始有 red god regen/
                // relic heal，随后 skip=2）；为防未来/其它路径出现“同 TurnNumber 的玩家侧再次清理”，
                // 仍按 CurrentSide 判定：EndOfTurnCleanup 的两次调用分别是玩家回合末 FlushPlayerHand
                // （CurrentSide=Player）与敌方回合末 EndEnemyTurnInternal（CurrentSide=Enemy），
                // 只有非玩家侧的同回合重入才跳过。
                bool playerEnd = false; // 读不到 CurrentSide 时退回 3.3.106 的保守语义（跳过同回合重入）
                try
                {
                    var csSide = pl.Creature != null ? pl.Creature.CombatState : null;
                    if (csSide != null) playerEnd = csSide.CurrentSide == MegaCrit.Sts2.Core.Combat.CombatSide.Player;
                }
                catch { }
                if (guardTurn >= 0 && st.EndTurnGuardTurn == guardTurn && !playerEnd)
                {
                    ZLog.W("endturn cleanup skipped duplicate turn=" + guardTurn);
                    return;
                }
                if (guardTurn >= 0) st.EndTurnGuardTurn = guardTurn;
                if (st.Debt > 0)
                {
                    int d = st.Debt; st.Debt = 0;
                    // 3.3.98（A-P1 #5）：自助餐透支是自伤，走 BypassStand（不被闪避/替身吸收）。
                    ZhijiPatcher.BypassStand = true;
                    try { pl.Creature.LoseHpInternal(d); }
                    finally { ZhijiPatcher.BypassStand = false; }
                    ZLog.W("feast debt paid hp=" + d);
                }
                // 猩红摇篮：回合结束敌人流血≥10 → +5 搏动（3.3.56：补回遗物判断；
                // 旧实现无条件给所有玩家 +5 搏动，且遗物文案未写此效果）
                try
                {
                    var cstate = pl.Creature != null ? pl.Creature.CombatState : null;
                    bool hasCradle = pl.Relics != null && pl.Relics.Any(r => r is CrimsonCradle);
                    if (hasCradle && cstate != null && cstate.Enemies != null)
                    {
                        int total = 0;
                        foreach (var e in cstate.Enemies) if (e != null && !e.IsDead) total += e.GetPowerAmount<BleedPower>();
                        if (total >= 10) { st.AddPulse(5); ZhijiPowers.Sync(pl); ZLog.W("crimson cradle end-turn bleed total=" + total + " pulse+5"); }
                    }
                }
                catch { }
                try { Visuals.CleanupDeadEnemies(); } catch { }
                if (st.Form != ZhijiForm.RedGod) return;
                // 大招结束后：点击结束回合 → 回落幼年，造成一段伤害 + 回血
                bool unboundNow = false;
                try { unboundNow = pl.Relics != null && pl.Relics.Any(r => r is UnboundHeart); } catch { }
                if (st.PendingRevert && unboundNow) { st.PendingRevert = false; ZLog.W("unbound heart: revert skipped"); }
                if (st.PendingRevert)
                {
                    st.PendingRevert = false;
                    try
                    {
                        // 回落：恢复缺失生命的一半，并对全体敌人造成等量伤害
                        // 3.3.109 饥约：4 级「血祭」/4；5 级「无归」不回血（全体伤害仍保底 15）。
                        int missing = (int)(pl.Creature.MaxHp - pl.Creature.CurrentHp);
                        int revertLv = ZhijiContract.LevelOf(pl);
                        int healAmt = ZhijiContract.RevertHeal(revertLv, missing);
                        if (healAmt > 0) pl.Creature.HealInternal(healAmt);
                        int dmg = System.Math.Max(15, healAmt);   // 至少 15 点保底
                        var cs = pl.Creature != null ? pl.Creature.CombatState : null;
                        if (cs != null && cs.Enemies != null)
                        {
                            foreach (var e in cs.Enemies)
                            {
                                if (e == null || e.IsDead) continue;
                                e.LoseHpInternal(dmg);
                            }
                        }
                        ZLog.W("revert: heal=" + healAmt + " aoe=" + dmg + " missing=" + missing + " lv=" + revertLv);
                        // 回落：红神牌会在弃牌时被移出战斗，无需还原
                        // 先切回幼年形态并加锁，避免归还的手牌被"红神转化"逻辑吃掉
                        st.Restoring = true;
                        st.Form = ZhijiForm.Normal;
                        // 先清空当前手牌（红神牌），避免带回幼年期
                        try
                        {
                            var hp0 = MegaCrit.Sts2.Core.Entities.Cards.CardPile.Get(
                                MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand, pl);
                            if (hp0 != null)
                            {
                                foreach (var c0 in hp0.Cards.ToList())
                                {
                                    if (c0 == null) continue;
                                    _ = MegaCrit.Sts2.Core.Commands.CardPileCmd.RemoveFromCombat(c0, false);  // skipVisuals=false：UI 同步移除，避免残影
                                    HideCardVisuals(c0);   // 再兜一层，防止残留卡面
                                }
                                ZLog.W("cleared red hand before restore");
                            }
                        }
                        catch (Exception e5) { ZLog.W("clear hand fail " + e5.Message); }

                        // 不再从 SavedHand 还牌（Transform 已还原原件）
                        st.Restoring = false;
                        st.Feast = 0;
                        st.Reap = 0;
                        st.Hunger = 0;          // 清空饥饿，重新累计
                        st.Craving = 0;
                        st.GotEndCard = false;  // 允许再次获得「童年的终结」
                        st.EndCardAllowed = true;   // 新的饥饿周期开始，重新攒满 100 可再拿
                        Visuals.SetOverlayForm(false);
                        Visuals.PlayTransform("transform_back");
                        try { MegaCrit.Sts2.Core.Nodes.NGame.Instance?.ScreenShake(0, 0, 90f); } catch { }
                        ZhijiPowers.Sync(pl);
                        ZLog.W("reverted to kid: heal=" + healAmt + " aoe=" + dmg + " missing=" + missing + " lv=" + revertLv + ", hunger reset, hand restored");
                    }
                    catch (Exception e2) { ZLog.W("revert fail " + e2.Message); }
                    return;
                }
                if (pl.Relics == null || !pl.Relics.Any(r => r is CrimsonStage)) return;
                // 3.3.98（A-P1 #5）：血色舞台自损同样走 BypassStand。
                ZhijiPatcher.BypassStand = true;
                try { pl.Creature.LoseHpInternal(4m); }
                finally { ZhijiPatcher.BypassStand = false; }
                ZhijiPowers.Sync(pl);
            }
            catch (Exception e) { ZLog.W("endturn fail " + e.Message); }
        }

        public static void ButtonInitPostfix(object __instance, MegaCrit.Sts2.Core.Models.CharacterModel character)
            => CharPatches.AfterButtonInit(__instance, character);

        public static void ButtonSelectPostfix(object __instance) => CharPatches.AfterSelect(__instance);

        // 3.3.92：v0.115.0 的 SelectCharacter 只有 (NCharacterSelectButton charSelectButton) 一个参数。
        // 旧钩子第二个参数名 characterModel 匹配不到 → Harmony 报 patch fail，整个后置钩子从未执行。
        // 改用 Harmony 的 __args 注入拿到按钮（不依赖参数名），角色模型在 AfterScreenSelect 里从
        // charSelectButton.Character 读取，后续游戏再改参数名也不会再静默失效。
        public static void ScreenSelectPostfix(object __instance, object[] __args)
        {
            object btn = __args != null && __args.Length > 0 ? __args[0] : null;
            CharPatches.AfterScreenSelect(__instance, btn, null);
        }

        public static void SelectScreenClosedPostfix() => CharPatches.HideAnimToggle();

        public static bool CardPortraitPrefix(MegaCrit.Sts2.Core.Models.CardModel __instance, ref Godot.Texture2D __result)
            => CharPatches.CardPortrait(__instance, ref __result);

        public static bool IconTexturePrefix(MegaCrit.Sts2.Core.Models.CharacterModel __instance, ref Godot.Texture2D __result)
            => CharPatches.IconTexture(__instance, ref __result);

        public static bool VisualsPathPrefix(MegaCrit.Sts2.Core.Models.CharacterModel __instance, ref string __result)
            => CharPatches.VisualsPath(__instance, ref __result);
        public static bool IconPathPrefix(MegaCrit.Sts2.Core.Models.CharacterModel __instance, ref string __result)
            => CharPatches.IconPath(__instance, ref __result);
        public static bool SelectIconPrefix(MegaCrit.Sts2.Core.Models.CharacterModel __instance, ref string __result)
            => CharPatches.SelectIcon(__instance, ref __result);
        public static bool SelectLockedPrefix(MegaCrit.Sts2.Core.Models.CharacterModel __instance, ref string __result)
            => CharPatches.SelectLockedIcon(__instance, ref __result);
        public static bool SelectBgPrefix(MegaCrit.Sts2.Core.Models.CharacterModel __instance, ref string __result)
            => CharPatches.SelectBg(__instance, ref __result);
        public static bool EnergyCounterPrefix(MegaCrit.Sts2.Core.Models.CharacterModel __instance, ref string __result)
            => CharPatches.EnergyCounter(__instance, ref __result);
        public static bool RestSitePrefix(MegaCrit.Sts2.Core.Models.CharacterModel __instance, ref string __result)
            => CharPatches.RestSite(__instance, ref __result);
        public static bool MerchantPrefix(MegaCrit.Sts2.Core.Models.CharacterModel __instance, ref string __result)
            => CharPatches.Merchant(__instance, ref __result);
        public static bool TransitionPrefix(MegaCrit.Sts2.Core.Models.CharacterModel __instance, ref string __result)
            => CharPatches.Transition(__instance, ref __result);
        public static bool MapMarkerPrefix(MegaCrit.Sts2.Core.Models.CharacterModel __instance, ref string __result)
            => CharPatches.MapMarker(__instance, ref __result);
        public static bool TrailPrefix(MegaCrit.Sts2.Core.Models.CharacterModel __instance, ref string __result)
            => CharPatches.Trail(__instance, ref __result);
        public static bool TopIconPrefix(MegaCrit.Sts2.Core.Models.CharacterModel __instance, ref string __result)
            => CharPatches.TopIconTexture(__instance, ref __result);
        public static bool TopIconOutlinePrefix(MegaCrit.Sts2.Core.Models.CharacterModel __instance, ref string __result)
            => CharPatches.TopIconOutline(__instance, ref __result);

        public static void AfterSetupPlayerTurn(MegaCrit.Sts2.Core.Entities.Players.Player player)
        {
            try
            {
                if (player == null) return;
                var tree = Godot.Engine.GetMainLoop() as Godot.SceneTree;
                if (tree == null) { ZhijiHooks.OnPlayerTurnStart(player); return; }
                var t = tree.CreateTimer(0.25);
                t.Timeout += () =>
                {
                    try { ZhijiHooks.OnPlayerTurnStart(player); }
                    catch (Exception e) { ZLog.W("turn start hook fail " + e.Message); }
                };
            }
            catch (Exception e) { ZLog.W("after setup turn fail " + e.GetBaseException().Message); }
        }

        public static void AfterResetEnergy(object __instance)
        {
            try
            {
                var pcs = __instance as PlayerCombatState;
                if (pcs == null) return;
                var f = typeof(PlayerCombatState).GetField("_player", BindingFlags.Instance | BindingFlags.NonPublic);
                var pl = f != null ? f.GetValue(pcs) as Player : null;
                if (pl != null)
                {
                    // 非吱咿角色：不跑任何吱咿回合逻辑
                    try { if (pl.Character == null || pl.Character.Id.Entry != "ZHIJI") return; } catch { return; }
                    if (!_enemyBuffed) { _enemyBuffed = true; ApplyEnemyBuff(pl); }
                    Visuals.CleanupDeadEnemies();
                    var st = ZhijiStore.Of(pl);
                    if (st.Form == ZhijiForm.RedGod)
                    {
                        // 红神形态的额外收益已拆到能力牌（暴食本能）与遗物（猩红圣痕），本体不再白给
                        // （旧的弃牌堆还原/手牌转换逻辑已删除，统一由 DrawInternal + RedDrawAsync 处理）
                        // 迫切饥饿增伤已并入 FeastBonus
                    }
                    // 流血增长 → 搏动
                    try
                    {
                        var cstate = pl.Creature != null ? pl.Creature.CombatState : null;
                        if (cstate != null && cstate.Enemies != null)
                        {
                            int total = 0;
                            foreach (var e in cstate.Enemies) if (e != null && !e.IsDead) total += e.GetPowerAmount<BleedPower>();
                            if (total > st.LastBleed) st.AddPulse(System.Math.Min(10, total - st.LastBleed));
                            st.LastBleed = total;
                        }
                    }
                    catch { }
                    ZhijiPowers.Sync(pl);
                    FixHandOverflow(pl);
                }
            }
            catch (Exception e) { ZLog.W("turnstart fail " + e.Message); }
        }
    }

    public static class Loc
    {
        static readonly Dictionary<string, List<MechanicTip>> _tipsByCard = new Dictionary<string, List<MechanicTip>>();
        static readonly Dictionary<string, List<MechanicTip>> _tipsByPotion = new Dictionary<string, List<MechanicTip>>();
        static Dictionary<string, string> _all;
        static readonly HashSet<string> Done = new HashSet<string>();

        static Dictionary<string, string> All()
        {
            if (_all != null) return _all;
            _all = new Dictionary<string, string>();
            foreach (var t in new[] { "cards", "characters", "relics", "powers", "events", "enchantments", "potions", "guide" })
            {
                var d = Build(t);
                if (d == null) continue;
                foreach (var kv in d)
                {
                    _all[t + "|" + kv.Key.ToUpperInvariant()] = kv.Value;
                }
            }
            ZLog.W("loc dict entries=" + _all.Count);
            return _all;
        }

        public static bool TryGet(string table, string key, out string val)
        {
            val = null;
            if (string.IsNullOrEmpty(table) || string.IsNullOrEmpty(key)) return false;
            return All().TryGetValue(table.ToLowerInvariant() + "|" + key.ToUpperInvariant(), out val);
        }

        // 3.3.115（P1 复核）：动态 Loc 注入（夜宵摊结果页写实际数值）——把一条 key/value 合并进游戏当前 LocTable。
        // 仅运行期使用（不写入源码 Loc 表/不改变 events=170/orphanloc）；表未建立时返回 false，调用方退回静态 pages.* 页。
        public static bool Inject(string table, string key, string value)
        {
            try
            {
                if (string.IsNullOrEmpty(table) || string.IsNullOrEmpty(key) || value == null) return false;
                var lm = MegaCrit.Sts2.Core.Localization.LocManager.Instance;
                var lt = lm != null ? lm.GetTable(table) : null;
                if (lt == null) { ZLog.W("loc inject: no table " + table); return false; }
                var d = new Dictionary<string, string>();
                d[key] = value;
                string up = key.ToUpperInvariant();
                if (!d.ContainsKey(up)) d[up] = value;
                try { All()[table.ToLowerInvariant() + "|" + up] = value; } catch { }
                lt.MergeWith(d);
                return true;
            }
            catch (Exception e) { ZLog.W("loc inject fail " + e.GetBaseException().Message); return false; }
        }

        public static void Ensure(string table, LocTable t)
        {
            if (t == null || table == null || Done.Contains(table)) return;
            var d = Build(table);
            if (d == null) return;
            if (table == "cards")
            {
                try
                {
                    // 3.3.87（O-70）：每张卡的机制提示现在由 ZhijiCard.ExtraHoverTips 按关键词逐条读取
                    // （Loc.MechanicTipsForCard）；这里只统计覆盖率并写日志，日志前缀保留给回归等待使用。
                    int noteCount = 0, tipCount = 0;
                    foreach (var k in new List<string>(d.Keys))
                    {
                        if (!k.EndsWith(".description", StringComparison.OrdinalIgnoreCase)) continue;
                        var tips = MechanicTipsForCard(k.Substring(0, k.Length - ".description".Length));
                        if (tips.Count == 0) continue;
                        noteCount++;
                        tipCount += tips.Count;
                    }
                    ZLog.W("loc cards mechanic notes=" + noteCount + " tips=" + tipCount);
                }
                catch { }
            }
            try
            {
                var upper = new Dictionary<string, string>();
                foreach (var kv in d)
                {
                    var k = kv.Key.ToUpperInvariant();
                    if (!upper.ContainsKey(k)) upper[k] = kv.Value;
                }
                foreach (var kv in upper) if (!d.ContainsKey(kv.Key)) d[kv.Key] = kv.Value;
                // 3.3.90（第 33 轮）：游戏按「大写 Id.Entry + 小写后缀」查表（如 PULSE_DEW.description）。
                // 上面只补了全小写与全大写；这里再补一份「大写前缀 + 原后缀」，让药水等走原生
                // SmartFormat 的路径能直接命中（r34d 实测 potions 表缺 PULSE_DEW.description 而 KeyNotFound）。
                var mixedCase = new List<KeyValuePair<string, string>>();
                foreach (var kv in d)
                {
                    int dot = kv.Key.IndexOf('.');
                    if (dot <= 0) continue;
                    var mk = kv.Key.Substring(0, dot).ToUpperInvariant() + kv.Key.Substring(dot);
                    if (!d.ContainsKey(mk)) mixedCase.Add(new KeyValuePair<string, string>(mk, kv.Value));
                }
                foreach (var kv in mixedCase) d[kv.Key] = kv.Value;
                t.MergeWith(d);
                Done.Add(table);
                ZLog.W("loc " + table + " +" + d.Count);
            }
            catch (Exception e) { ZLog.W("loc fail " + table + " " + e.Message); }
        }

        public sealed class MechanicTip
        {
            public readonly string Term;
            public readonly string TitleKey;
            public readonly string Text;
            public readonly string Icon;
            public MechanicTip(string term, string titleKey, string text, string icon)
            {
                Term = term;
                TitleKey = titleKey;
                Text = text;
                Icon = icon;
            }
        }

        // 3.3.87（O-70）：每个关键词一条独立 HoverTip。TitleKey 指向 cards 表里的标题键；
        // Icon 为本地 art 目录下的图标名（可为 null）。卡面不再写定义，定义只在这里维护。
        // 原生状态（易伤/虚弱/力量）不放进这张表，由 ZhijiCard 直接调用游戏的 HoverTipFactory.FromPower。
        public static readonly MechanicTip[] MechanicTips = new MechanicTip[]
        {
            new MechanicTip("空放", "mechanic_empty.title", "未选择敌方目标（拖到空白处/打给自己，或自身、友方目标牌）：计为防守。吱咿专属牌空放时在牌面效果之外额外获得 1+费用 点格挡；费用>0 时再额外 +1 搏动，0 费只给 1 点格挡；基础牌【打击】【防御】只计攻防，不获得此奖励", null),
            new MechanicTip("搏动", "mechanic_pulse.title", "每 4 点转化为 1 点饥饿（自然余数 0~3）；使骰点最多 +3。获得搏动时同时累积替身：每 2 点 +1（至少 +1，上限 20）", "icon_pulse"),
            new MechanicTip("饥饿", "mechanic_hunger.title", "达到 100 获得【童年的终结】；回合开始按饥饿比例失去生命（红神/黄金寿衣/回落中不触发）；≥75 时回合开始 +2 搏动并失去 3 点生命", "icon_hunger"),
            new MechanicTip("自助餐", "mechanic_buffet.title", "红神牌按点消耗以增伤：自助餐加成 = 消耗点数 ×（1 + 血色舞台 1 + 迫切饥饿/4）；无血色舞台单次至多消耗 8 点，不足时每张透支 3 点，回合结束按透支值失去生命", "icon_feast"),
            new MechanicTip("攻防计数", "mechanic_count.title", "幼年时打出攻击牌（敌方目标/全体敌方）攻 +1，防守牌或空放守 +1（含基础牌【打击】【防御】）；变身时 攻>守→红神·战，攻<守→红神·守，相等→红神·均（红神牌不计）", "icon_balance"),
            new MechanicTip("流血", "mechanic_bleed.title", "回合开始受到等同层数的伤害，然后层数 -1；无层数上限。\n施加时加成：红神形态×1.5；黄金寿衣再×1.5（向上取整）；越割越深每层再+50%（向上取整）；血肉砧板 +2；血之本能 +层；血契之钉每场首次 +2；血之容器 +层；血之漏斗每回合首次 +1。\n红神伤害牌对流血目标每 15 层再 +25%（【收获】守/均形态除外）。\n卡面数值为基础值；经卡牌施加时按上述顺序加成。【蚀血瓶】、漆黑餐巾、血之沙漏、渗血等直接施加的来源不吃这些加成", "icon_bleed"),
            new MechanicTip("替身", "mechanic_stand.title", "每层挡 1 点，每次最多挡该次伤害的一半；每消耗 5 层获得 10 搏动与 1 饥饿（返搏动不增加替身）；每回合首次吸收伤害额外 +10 饥饿；上限 20", "icon_stand"),
            new MechanicTip("失控", "mechanic_unbound.title", "附魔牌伤害 +50%，打出后反伤（伤害的一半，最多 10）；持失控之心时每回合自燃 2，15% 概率自动出牌", "icon_unboundheart"),
            new MechanicTip("血肉", "mechanic_guest.title", "召唤物：替本体承受攻击伤害（直到生命耗尽）；每回合开始咬敌人 3 点（开饭铃 +4）并 +1 搏动、-1 饥饿。最大生命上限 60（红神之心的眷属 80）；血肉不在场时，召唤牌先失去 2 点生命（不可被替身/闪避）再召唤；已在场时改为叠加最大生命并回复等量，不付代价", "icon_buff_diner_guest"),
            new MechanicTip("眷属", "mechanic_vassal.title", "持红神之心的血肉：首次进化/召唤时最大生命 +10（仅一次）；召唤时生命 +50%（上限 60），成长上限 80；每回合开始对首个敌人造成最大生命 1/3（至少 4）的伤害并自损 2；死亡时对全体敌人造成最大生命一半的伤害", "icon_redheart"),
            new MechanicTip("收割", "mechanic_reap.title", "幼年与红神都能累积到 100；每打出 1 张红神牌（【收获】除外）获得 15 点收割；红神满 100 自动获得【收获】，也可用收割之镰等兑现", "icon_buff_reap"),
            new MechanicTip("残渣", "mechanic_leftover.title", "【残渣利用】：血肉每次死亡时，每层回复 6 生命并获得 3 自助餐", "icon_buff_leftover"),
            new MechanicTip("卑贱之物", "mechanic_vile.title", "叠满 10 层消耗 10 层获得一次额外回合（每场最多 2 次）；【卑贱清算】消耗全部层数，每层造成 3 点伤害（升级 4；至少 1）", "icon_buff_vile_thing"),
            new MechanicTip("闪避", "mechanic_dodge.title", "基础 10%（残影斗篷 +5%，闪避能力每层 +1%，上限 60%）：受击时按概率完全免除该次伤害；玩家与血肉共用同一概率", "icon_buff_dodge_chance"),
            new MechanicTip("预判", "mechanic_foretell.title", "每层让下一次受到的伤害视为闪避成功并消耗 1 层（自伤/反噬/预览不触发）；【预兆】也会消耗 1 层来追加伤害并抽牌", "icon_buff_foretell"),
            new MechanicTip("骰点", "mechanic_dice.title", "1d12 + 搏动（最多 +3）：1 点=12%，12 点=150%；≥10 爆击，5~9 命中，≤4 压制", null)
        };

        // 3.3.103（C11 词条挂载盲区）：不再只靠卡名/描述文本命中——
        //   红神牌（9 张）→ 强制「收割」（【收获】除外，每张红神牌 +15 收割）；
        //   其余非【童年的终结】的牌 → 强制「攻防计数」（都会调用 CountUse）；
        //   自身/友方目标牌（会吃到通用空放奖励的牌）→ 强制「空放」。
        static readonly HashSet<string> RedGodTipIds = new HashSet<string>
        {
            "GLUTTONY", "THE_MISSING", "HARVEST", "FLESH_REND", "FLESH_WALL",
            "BALANCE_BLADE", "BLOOD_RAGE", "BLOOD_LANCE", "POISE"
        };
        static readonly HashSet<string> SelfTargetTipIds = new HashSet<string>
        {
            "ZHIJI_DEFEND", "DRIVE_GUARD", "ESCAPE_COVER", "PREPARE", "SUTURE", "BLOOD_BANK", "GLUTTON_RITE",
            "REAP_RITE", "NOURISH", "ZHIJI_BRACE", "STRENGTH_OFFERING", "GREEDY_SEARCH", "VILE_WHISPER",
            "VILE_BULWARK", "VILE_OFFERING", "VILE_END", "HUNGER_ECHO", "FEAST_EVE", "BLOOD_TIDE",
            "DODGE_INSTINCT", "DODGE_STEP", "DODGE_WHIRL", "DODGE_RETORT", "FORETELL", "BLEED_INSTINCT",
            "HUNGER_RHYTHM", "VILE_RESONANCE", "HUNGER_PACT", "GLUTTON_INSTINCT", "BLOOD_ECHO",
            "BLOOD_VESSEL", "BLEED_SEEP", "REAP_GUARD", "AUTUMN_HARVEST", "VILE_LOOP", "FEAST_CALL",
            "FEED_GUEST", "BLOOD_RESONANCE", "GIANT_GROWTH", "LEFTOVER_USE", "DISMEMBER", "COMMAND_GUEST",
            "MULTIPLY_GUEST", "PROTECT_GUEST", "DEVOUR_GUEST", "LULLABY_GUEST", "UNBOUND_FEAST",
            "SUMMON_GUEST", "SECOND_HELPING", "GRAND_BANQUET", "DEEPEN", "ECHO_OF_BLOOD", "CLEANUP"
        };

        // 按卡牌/药水 ID 缓存其卡名+描述里出现的关键词（顺序与 MechanicTips 一致）。
        static List<MechanicTip> MechanicTipsFor(string table, string id, Dictionary<string, List<MechanicTip>> cache)
        {
            var key = (id ?? "").ToUpperInvariant();
            List<MechanicTip> list;
            if (cache.TryGetValue(key, out list)) return list;
            list = new List<MechanicTip>();
            try
            {
                // 3.3.87：同时扫描卡名与描述——如「失控·撕咬」的机制词只出现在卡名里，
                // 也要能悬停看到「失控」定义；「血肉撕裂/血肉壁障」同理。
                string desc, title;
                TryGet(table, key + ".TITLE", out title);
                TryGet(table, key + ".DESCRIPTION", out desc);
                var text = ((title ?? "") + "\n" + (desc ?? "")).Trim();
                var wanted = new HashSet<string>();
                if (!string.IsNullOrEmpty(text))
                    foreach (var mt in MechanicTips)
                        if (!string.IsNullOrEmpty(mt.Term) && text.Contains(mt.Term)) wanted.Add(mt.Term);
                // 3.3.103（C11）：按类型/标签强制挂词条，补齐「基础牌无攻防计数 / 自打牌无空放 / 红神牌无收割」盲区。
                if (table == "cards" && !string.IsNullOrEmpty(key) && key != "CHILDHOOD_END")
                {
                    if (RedGodTipIds.Contains(key))
                    {
                        wanted.Add("收割");
                    }
                    else
                    {
                        wanted.Add("攻防计数");
                        if (SelfTargetTipIds.Contains(key)) wanted.Add("空放");
                    }
                }
                foreach (var mt in MechanicTips)
                    if (wanted.Contains(mt.Term)) list.Add(mt);
            }
            catch { }
            cache[key] = list;
            return list;
        }

        public static List<MechanicTip> MechanicTipsForCard(string cardId)
            => MechanicTipsFor("cards", cardId, _tipsByCard);

        // 3.3.90：药水（potions 表）同样按名字+描述匹配机制词条，供悬停窗显示。
        public static List<MechanicTip> MechanicTipsForPotion(string potionId)
            => MechanicTipsFor("potions", potionId, _tipsByPotion);

        static Dictionary<string, string> Build(string table)
        {
            switch (table)
            {
                // 3.3.90（第 33 轮）：自有药水（potions 表）。键为小写 Id.Entry + .title/.description，
                // 与游戏 PotionModel（Id.Entry + ".title"/".description"）一致；Ensure 会合并并补大写副本。
                case "potions": return new Dictionary<string, string>
                {
                    {"pulse_dew.title", "悸动滴露"},
                    {"pulse_dew.description", "获得 {Pulse} 点【搏动】。"},
                    {"bleed_flask.title", "蚀血瓶"},
                    {"bleed_flask.description", "对一名敌人施加 {Bleed} 层【流血】。"},
                    {"vile_brew.title", "卑贱血酿"},
                    {"vile_brew.description", "获得 {Vile} 层【卑贱之物】。"},
                    {"crimson_feast.title", "猩红圣餐"},
                    {"crimson_feast.description", "获得 {Strength} 层【力量】；若你处于红神形态，再获得 {Feast} 点【自助餐】。"},
                    {"reap_oil.title", "回镰油"},
                    {"reap_oil.description", "幼年形态：获得 {Reap} 点【收割】；红神形态：改为获得 {Feast} 点【自助餐】。"},
                    {"foretell_dew.title", "预判露"},
                    {"foretell_dew.description", "获得 {Amt} 层【预判】。"},
                };
                case "events": return new Dictionary<string, string>
                {
                    {"RED_AFTERFEAST.title", "红神余宴"},
                    {"RED_AFTERFEAST.pages.INITIAL.description", "第三层的餐厅还没有打烊。长桌从门口一直铺到红神脚下，桌面上只剩冷掉的烛泪和一只空盘。\n红神坐在主位，胸口的心跳和你的重合在一起。它把空盘推向你，盘底压着一张菜单：\n「[gold]留下一样东西，再上楼。[/gold]」"},
                    {"RED_AFTERFEAST.options.LUGGAGE.title", "留下旧牌"},
                    {"RED_AFTERFEAST.options.LUGGAGE.description", "随机移除牌组中 1 张基础牌（[gold]打击[/gold]或[gold]防御[/gold]），并获得 60 金币（进阶 3 起 45；饥约 1 级薄餐再 ×0.75）。"},
                    {"RED_AFTERFEAST.options.FLESH.title", "留下血肉"},
                    {"RED_AFTERFEAST.options.FLESH.description", "失去 8% 最大生命；随机升级牌组中 2 张未升级的牌。"},
                    {"RED_AFTERFEAST.options.LEAVE.title", "什么也不留"},
                    {"RED_AFTERFEAST.options.LEAVE.description", "回复 15% 最大生命，获得 30 金币（进阶 3 起 22；饥约 1 级薄餐再 ×0.75）。"},
                    {"RED_AFTERFEAST.pages.LUGGAGE.description", "你把一张旧牌放进空盘。红神没有咀嚼，只是把它收进袖口，又推来一小袋金币。牌组轻了一点。"},
                    {"RED_AFTERFEAST.pages.FLESH.description", "你割下一块血肉。红神嚼得很慢，像在替你数牌。两张旧牌在盘沿翻了个面，字迹忽然变得锋利。"},
                    {"RED_AFTERFEAST.pages.LEAVE.description", "你绕过长桌。红神没有抬头，只把空盘转了半圈。走廊尽头，楼梯还在。"},
                    {"RED_HEART.title", "红神之心"},
                    {"RED_HEART.pages.INITIAL.description", "第二层的教堂倒悬在天花板上。祭坛中央，一颗巨大的心脏还在跳动——频率和你胸腔里的那颗一模一样。\n「[gold]失控[/gold]之心只是门。」一个没有脸的声音说，「把它带回去，或者把你的心留下。」"},
                    {"RED_HEART.options.ACCEPT.title", "接过心脏"},
                    {"RED_HEART.options.ACCEPT.description", "获得【红神之心】：[gold]血肉[/gold]进化为红神[gold]眷属[/gold]。失去 10% 最大生命。"},
                    {"RED_HEART.options.OPEN.title", "剖开胸腔"},
                    {"RED_HEART.options.OPEN.description", "把心脏按进[gold]血肉[/gold]：血肉在场时最大生命 +10 并回复 10；自己失去 8 生命。没有血肉则随机获得 2 张吱咿牌（含召唤/失控牌）。"},
                    {"RED_HEART.options.LEAVE.title", "关上门"},
                    {"RED_HEART.options.LEAVE.description", "回复 20% 最大生命，离开这里。"},
                    {"RED_HEART.pages.ACCEPT.description", "心脏沉进你的胸腔。[gold]血肉[/gold]在脚边抬头，第一次用你的眼睛看你。"},
                    {"RED_HEART.pages.OPEN.description", "你把心脏按进[gold]血肉[/gold]的胸腔。它学会了你的心跳。"},
                    {"RED_HEART.pages.LEAVE.description", "门在你身后合上。心跳声慢慢远去。"},
                    {"HATCH.title", "孵化完成"},
                    {"HATCH.pages.INITIAL.description", "展厅里那台摇篮彻底打开了。\n经理把一份合同推过来：「KPI 达标。签了字，你就是产品本身。」\n吱咿看着合同上自己的名字，饿得几乎握不住笔。"},
                    {"HATCH.options.ACCEPT.title", "签下名字"},
                    {"HATCH.options.ACCEPT.description", "获得遗物【[gold]失控[/gold]之心】：永久红神，本局不再回落幼年；当前牌组中的攻击/技能牌附魔【[gold]失控[/gold]】；获得【[gold]开席[/gold]】【[gold]增殖[/gold]】【[gold]献祭[/gold]】各 1 张。\n每场战斗仍用你的构筑牌组正常抽牌（不替换为红神牌）。"},
                    {"HATCH.options.REFUSE.title", "推开合同"},
                    {"HATCH.options.REFUSE.description", "获得 75 金币（进阶 3 起 56；饥约 1 级薄餐再 ×0.75），回复 10% 最大生命。\n拒绝后，本幕的下一个非远古/Neow 事件会出现【孵化·余温】：还能补签（只给 1 张召唤牌，失去 10% 最大生命），或彻底熄火（25 金，进阶 3 起 18，饥约 1 级薄餐再 ×0.75，回复 8% 最大生命）。彻底熄火后，本局的奖励与商店不再出现召唤/失控牌，也不会再遇到后续红神事件。"},
                    {"HATCH.pages.ACCEPT.description", "笔尖落下的瞬间，[gold]饥饿[/gold]从胃里烧到眼睛。\n经理鼓掌：「上线成功。」"},
                    {"HATCH.pages.REFUSE.description", "你把合同推回去。经理叹了口气，把一袋金币放在桌上，像给离职员工的遣散费。"},
                    {"HATCH_LATE.title", "孵化·余温"},
                    {"HATCH_LATE.pages.INITIAL.description", "展厅的灯已经熄了，那台摇篮还温着。\n你走出门时，经理没有拦你，只把合同翻到最后一页，压在发烫的底座上。\n「[gold]反悔期。[/gold]」他说，「签不签，都随你。」"},
                    {"HATCH_LATE.options.ACCEPT.title", "把手按回去"},
                    {"HATCH_LATE.options.ACCEPT.description", "获得遗物【[gold]失控[/gold]之心】：永久红神，本局不再回落幼年；当前牌组中的攻击/技能牌附魔【[gold]失控[/gold]】；随机获得 1 张召唤牌（开席/增殖/献祭）。\n失去 10% 最大生命；之后的红神之心与余宴照常出现。每场战斗仍用你的构筑牌组正常抽牌。"},
                    {"HATCH_LATE.options.EXTINGUISH.title", "把余温也熄了"},
                    {"HATCH_LATE.options.EXTINGUISH.description", "获得 25 金币（进阶 3 起 18；饥约 1 级薄餐再 ×0.75），回复 8% 最大生命。\n本局不再遇到红神事件；奖励与商店不会出现召唤/失控牌。"},
                    {"HATCH_LATE.pages.ACCEPT.description", "你把手按回底座。余温顺着指尖爬回胃里，饥饿重新烧起来。\n经理把合同收好：「补签生效。这回赠品只剩一份了。」"},
                    {"HATCH_LATE.pages.EXTINGUISH.description", "你把最后一盏灯也关了。经理把一小袋金币和一卷绷带推过来。\n展厅彻底暗下去，只剩远处红神的心跳，慢慢听不见了。"},
                    {"HARVEST_FEST.title", "丰收祭"},
                    {"HARVEST_FEST.pages.INITIAL.description", "田埂上摆着去年的镰刀和今年的账本。\n戴草帽的会计抬头：「收成可以换钱，也可以换把新镰刀。」"},
                    {"HARVEST_FEST.options.SELL.title", "上交收成"},
                    {"HARVEST_FEST.options.SELL.description", "清空[gold]收割[/gold]值，每 2 点换 1 金币（进阶 3 起金币 ×0.75，饥约 1 级薄餐再 ×0.75；均向下取整）。"},
                    {"HARVEST_FEST.options.SCYTHE.title", "领一把镰刀"},
                    {"HARVEST_FEST.options.SCYTHE.description", "获得卡牌【[gold]收割[/gold]之镰】。"},
                    {"HARVEST_FEST.options.LEAVE.title", "离开"},
                    {"HARVEST_FEST.options.LEAVE.description", "回复 10% 最大生命。"},
                    {"HARVEST_FEST.pages.SELL.description", "会计数了又数，把一小袋金币推过来。[gold]收割[/gold]值清零。"},
                    {"HARVEST_FEST.pages.SCYTHE.description", "新镰刀比旧的轻，刃口却更冷。你把[gold]收割[/gold]值留在了刀柄里。"},
                    {"HARVEST_FEST.pages.LEAVE.description", "你绕过田埂。会计还在算，算盘声像一场没完的[gold]收割[/gold]。"},
                    {"WAR_COUNCIL.title", "战备会议"},
                    {"WAR_COUNCIL.pages.INITIAL.description", "三张红木桌拼成长案，三位红西装中层各坐一头。\n「战、守、均，还是回去？签个字，我们好做绩效。」"},
                    {"WAR_COUNCIL.options.WAR.title", "签战纹章"},
                    {"WAR_COUNCIL.options.WAR.description", "失去 5% 最大生命；获得遗物【战纹章】。"},
                    {"WAR_COUNCIL.options.GUARD.title", "签守纹章"},
                    {"WAR_COUNCIL.options.GUARD.description", "失去 5% 最大生命；获得遗物【守纹章】。"},
                    {"WAR_COUNCIL.options.BALANCE.title", "签均纹章"},
                    {"WAR_COUNCIL.options.BALANCE.description", "失去 5% 最大生命；获得遗物【均衡纹章】。"},
                    {"WAR_COUNCIL.options.LEAVE.title", "不签"},
                    {"WAR_COUNCIL.options.LEAVE.description", "回复 10% 最大生命。"},
                    {"WAR_COUNCIL.pages.WAR.description", "战字那一栏盖了章。你听见远处有人在磨刀，也有人在鼓掌。"},
                    {"WAR_COUNCIL.pages.GUARD.description", "守字那一栏盖了章。红木桌下伸出一只手，把一面小盾推进你口袋。"},
                    {"WAR_COUNCIL.pages.BALANCE.description", "均字那一栏盖了章。天平两头各落下一粒砝码，谁也没比谁重。"},
                    {"WAR_COUNCIL.pages.LEAVE.description", "你推门出去。三位中层同时低头写字，像什么都没发生。"},
                    {"HUNGER_THEATER.title", "饥饿剧场"},
                    {"HUNGER_THEATER.pages.INITIAL.description", "一间由胃壁改成的剧场，观众席上坐满了戴红鼻子的影子。\n舞台中央悬着一只巨大的、还在跳动的聚光灯。\n主持人说：「上台表演，或者坐下面看——票钱都一样。」"},
                    {"HUNGER_THEATER.options.ACT.title", "上台表演"},
                    {"HUNGER_THEATER.options.ACT.description", "获得 1 张随机能力牌；下一场战斗开始时 [gold]饥饿[/gold] +15。"},
                    {"HUNGER_THEATER.options.WATCH.title", "坐着当观众"},
                    {"HUNGER_THEATER.options.WATCH.description", "获得 60 金币（进阶 3 起 45；饥约 1 级薄餐再 ×0.75）；失去 5% 最大生命。"},
                    {"HUNGER_THEATER.options.LEAVE.title", "离开"},
                    {"HUNGER_THEATER.options.LEAVE.description", "回复 10% 最大生命。"},
                    {"HUNGER_THEATER.pages.ACT.description", "你在聚光灯下演了一段[gold]饥饿[/gold]。影子们鼓掌，塞给你一张还带着体温的牌。"},
                    {"HUNGER_THEATER.pages.WATCH.description", "演出很长。你数着影子们的红鼻子，直到有人往你手里塞了票钱。"},
                    {"HUNGER_THEATER.pages.LEAVE.description", "你走出剧场。身后的掌声像一场没有尽头的消化。"},
                    {"BLOOD_GIFT.title", "血之馈赠"},
                    {"BLOOD_GIFT.pages.INITIAL.description", "沉没的雕像只剩半截手臂露在水面，掌心托着一只仍在[gold]搏动[/gold]的血囊。\n水面下有声音说：「割开我，或者被我割开。」"},
                    {"BLOOD_GIFT.options.SAMPLE.title", "抽取血样"},
                    {"BLOOD_GIFT.options.SAMPLE.description", "获得遗物【[gold]血肉[/gold]砧板】。"},
                    {"BLOOD_GIFT.options.WEAR.title", "披上寿衣"},
                    {"BLOOD_GIFT.options.WEAR.description", "失去 15% 最大生命；获得遗物【黄金寿衣】（不换牌）。"},
                    {"BLOOD_GIFT.options.LEAVE.title", "离开"},
                    {"BLOOD_GIFT.options.LEAVE.description", "回复 10% 最大生命。"},
                    {"BLOOD_GIFT.pages.SAMPLE.description", "你把血样滴在随身带的砧板上。它吸饱了，开始发烫。"},
                    {"BLOOD_GIFT.pages.WEAR.description", "金线寿衣顺着水面爬上你的身体。它不换走任何一张牌——只是把你缝进了另一种活着的方式。"},
                    {"BLOOD_GIFT.pages.LEAVE.description", "你退开。血囊还在[gold]搏动[/gold]，耐心得像一个不会挂断的电话。"},
                    {"VILE_MARKET.title", "卑贱交易所"},
                    {"VILE_MARKET.pages.INITIAL.description", "一间用旧合同糊墙的铺子，柜台后坐着个戴纸袋的商人。\n「[gold]卑贱之物[/gold]？有。按斤卖，也按斤收。」\n他推来一只信封，里面漏出几缕灰白色的低语。"},
                    {"VILE_MARKET.options.BUY.title", "买一包卑贱样本"},
                    {"VILE_MARKET.options.BUY.description", "支付 60 金币，获得 2 张随机卑贱卡。"},
                    {"VILE_MARKET.options.PLEDGE.title", "用血换王冠"},
                    {"VILE_MARKET.options.PLEDGE.description", "失去 10% 最大生命，获得遗物【卑贱王冠】。"},
                    {"VILE_MARKET.options.LEAVE.title", "离开"},
                    {"VILE_MARKET.options.LEAVE.description", "回复 10% 最大生命。"},
                    {"VILE_MARKET.pages.BUY.description", "信封里是几张写着字的皮肤。商人说：「用的时候别念出声。」"},
                    {"VILE_MARKET.pages.PLEDGE.description", "纸袋商人量了量你的血，点点头：「成色不错。」一顶轻飘飘的冠扣在你头上。"},
                    {"VILE_MARKET.pages.LEAVE.description", "你退出铺子。身后传来翻合同的声音，像有人在数你的工龄。"},
                    {"AFTERIMAGE_FORK.title", "残影岔路"},
                    {"AFTERIMAGE_FORK.pages.INITIAL.description", "展厅尽头分成两条一模一样的岔路，连墙上的裂纹都对称。\n你的影子先一步走了出去，在路口裂成两半：一半往左，一半往右。\n左边的影子回头朝你招手；右边的影子脚边，躺着一只还在轻轻响的铃。\n「选吧，」它们同时说，「反正哪一个都不是你。」"},
                    {"AFTERIMAGE_FORK.options.CHASE.title", "追进左边的岔路"},
                    {"AFTERIMAGE_FORK.options.CHASE.description", "失去 8% 最大生命；获得 2 张随机【[gold]闪避[/gold]】牌。"},
                    {"AFTERIMAGE_FORK.options.BUY.title", "买下右影的铃"},
                    {"AFTERIMAGE_FORK.options.BUY.description", "支付 45 金币；获得遗物【残影风铃】。若已拥有，改为获得 1 张随机【[gold]闪避[/gold]】牌。"},
                    {"AFTERIMAGE_FORK.options.LEAVE.title", "留在原地"},
                    {"AFTERIMAGE_FORK.options.LEAVE.description", "回复 10% 最大生命。"},
                    {"AFTERIMAGE_FORK.pages.CHASE.description", "你跟着左边的影子跑进窄道。它总比你快半步，正好够你把两张写着闪避口诀的牌从它口袋里抽出来。\n影子回过头，笑了：「现在你欠我一次追不上。」"},
                    {"AFTERIMAGE_FORK.pages.BUY.description", "你把金币放进右边影子的手心，凉得像放进水里。它把铃递给你，铃舌在无人触碰时自己响了一声，像是替谁数过一次心跳。"},
                    {"AFTERIMAGE_FORK.pages.OWNED.description", "你晃了晃已经挂在身上的铃。右边的影子耸耸肩，从怀里摸出一张牌抵账：「那就拿这个吧，反正影子用不上牌。」"},
                    {"AFTERIMAGE_FORK.pages.POOR.description", "你把钱袋翻了个底朝天，硬币不够。右边的影子摊开手，把铃重新揣回怀里：「那就当没听见它响过。」"},
                    {"AFTERIMAGE_FORK.pages.LEAVE.description", "你在岔路口站了一会儿。两道影子等得不耐烦，先并回你的脚下。走廊深处传来一声很轻的铃响，像谁在笑。"},
                    {"CRIMSON_ALTAR.title", "猩红祭坛"},
                    {"CRIMSON_ALTAR.pages.INITIAL.description", "一座由[gold]血肉[/gold]与金线垒成的祭坛立在走廊尽头。\n坛上摆着半碗还温着的红汤，汤面倒映出一个更红、更[gold]饥饿[/gold]的自己。\n旁边的牌位写着：「献给未来的品牌人格。」"},
                    {"CRIMSON_ALTAR.options.FEED.title", "饮下红汤"},
                    {"CRIMSON_ALTAR.options.FEED.description", "下一场战斗开始时获得 8 点[gold]自助餐[/gold]。"},
                    {"CRIMSON_ALTAR.options.FIRE.title", "偷走火种"},
                    {"CRIMSON_ALTAR.options.FIRE.description", "获得 2 张随机流血牌；下一场战斗开始时 [gold]饥饿[/gold] +20。"},
                    {"CRIMSON_ALTAR.options.LEAVE.title", "离开"},
                    {"CRIMSON_ALTAR.options.LEAVE.description", "回复 10% 最大生命。"},
                    {"CRIMSON_ALTAR.pages.FEED.description", "红汤入喉，像吞下一小段自己。你听见远处有人盖章：「续约成功。」"},
                    {"CRIMSON_ALTAR.pages.FIRE.description", "火种烫手。它在你怀里跳，像一颗还没决定要不要长大的心脏。"},
                    {"CRIMSON_ALTAR.pages.LEAVE.description", "你退出走廊。祭坛上的红汤还在冒热气，仿佛永远等得到下一个人。"},
                    {"RED_CHURCH.title", "红神教会"},
                    {"RED_CHURCH.pages.INITIAL.description", "废弃的展厅深处，一群穿红袍的人围着一尊没有脸的红神像低声祷告。\n祭坛上摆着合同、血样和一只空摇篮。\n领祷者抬起头：「新来的？红神只认喂养，不认虔诚。」"},
                    {"RED_CHURCH.options.OFFER.title", "献上鲜血"},
                    {"RED_CHURCH.options.OFFER.description", "失去 10% 最大生命。\n获得遗物【猩红圣痕】：红神形态每回合开始 +1 [gold]自助餐[/gold]。"},
                    {"RED_CHURCH.options.LISTEN.title", "聆听布道"},
                    {"RED_CHURCH.options.LISTEN.description", "获得 2 张随机流血牌。"},
                    {"RED_CHURCH.options.SMASH.title", "砸碎神像"},
                    {"RED_CHURCH.options.SMASH.description", "获得 100 金币（进阶 3 起 75；饥约 1 级薄餐再 ×0.75）+ 1 张随机稀有卡。"},
                    {"RED_CHURCH.options.LEAVE.title", "离开"},
                    {"RED_CHURCH.options.LEAVE.description", "回复 10% 最大生命。"},
                    {"RED_CHURCH.pages.OFFER.description", "你的血渗进祭坛的裂缝。红袍们齐声念诵：「转化率 +1。」"},
                    {"RED_CHURCH.pages.LISTEN.description", "布道很长，你只记住了两句：「[gold]流血[/gold]要趁热」「疼痛是留存率」。"},
                    {"RED_CHURCH.pages.SMASH.description", "神像碎成红金色的渣。红袍们没有阻拦，只是记下了你的工号。"},
                    {"RED_CHURCH.pages.LEAVE.description", "你退出展厅。身后祷告声没停，像一台不肯休眠的服务器。"},
                    {"RED_CRADLE.title", "红神的摇篮"},
                    {"RED_CRADLE.pages.INITIAL.description", "红色射灯下，一间被布置成展厅的房间。中央摆着一张由[gold]血肉[/gold]、金线和合同纸编成的摇篮，正在缓慢[gold]搏动[/gold]。\n穿红西装的经理递来名片：\n「红色品牌经理。我们不做神，我们做神的摇篮。」\n他说红神不是天生的，是「喂养出来的品牌人格」。摇篮会替她记住[gold]饥饿[/gold]、放大搏动，把每一次疼痛转成增长数据。\n吱咿盯着摇篮，像看见一个更舒服、也更危险的自己。"},
                    {"RED_CRADLE.options.LIE.title", "躺进摇篮"},
                    {"RED_CRADLE.options.LIE.description", "「别担心，第一次孵化都有 KPI。」\n获得遗物【猩红摇篮】；下一场战斗开始时 [gold]饥饿[/gold] +30。"},
                    {"RED_CRADLE.options.TEAR.title", "拆掉摇篮"},
                    {"RED_CRADLE.options.TEAR.description", "「拆得好，材料费从你账上扣。」\n获得 120 金币（进阶 3 起 90；饥约 1 级薄餐再 ×0.75）+ 2 张随机流血基础牌（割喉/放血/血债）。"},
                    {"RED_CRADLE.options.CONTRACT.title", "问经理要合同"},
                    {"RED_CRADLE.options.CONTRACT.description", "「你终于像个渠道商了。」\n获得 2 张随机幼年卡 + 75 金币（进阶 3 起 56；饥约 1 级薄餐再 ×0.75）。"},
                    {"RED_CRADLE.options.LEAVE.title", "盖上白布离开"},
                    {"RED_CRADLE.options.LEAVE.description", "「样品不带走吗？」\n回复 15% 最大生命 + 50 金币（进阶 3 起 37；饥约 1 级薄餐再 ×0.75）。"},
                    {"RED_CRADLE.pages.LIE.description", "摇篮记住了你的心跳。下一次[gold]饥饿[/gold]满时，它会轻轻推你一把。\n经理在背后记下：「孵化率 +1，疼痛转化正常。」"},
                    {"RED_CRADLE.pages.TEAR.description", "你扯断金线，合同纸碎了一地。经理微笑：「拆得好，材料费从你账上扣。」"},
                    {"RED_CRADLE.pages.CONTRACT.description", "经理把试用装塞进你牌组，像塞三张传单。"},
                    {"RED_CRADLE.pages.LEAVE.description", "你听见摇篮在身后轻轻哭了一声，也可能是射灯电流。"},
                    {"DARK_DINER.title", "阴暗饭馆"},
                    {"DARK_DINER.pages.INITIAL.description", "门帘后飘出油与铁锈的味道。\n老板不抬头：「饿了吧？坐下吃。吃饱了，就不饿了。」"},
                    {"DARK_DINER.pages.LEAVE.description", "你掀帘离开。[gold]饥饿[/gold]还在。"},
                    {"DARK_DINER.options.EAT.title", "坐下吃饭"},
                    {"DARK_DINER.options.EAT.description", "获得【黄金寿衣】：永久保持幼年形态（不会受到[gold]饥饿[/gold]自伤，变身时会被强制回转）；[gold]流血[/gold]无层数上限，每次施加 +50%，流血的敌人无法回复生命。\n红神牌移出本局；每张非流血幼年牌换 35 金币（进阶 3 起按总数 ×0.75，饥约 1 级薄餐再 ×0.75；均向下取整）；流血牌与原版牌保留。"},
                    {"DARK_DINER.options.LEAVE.title", "离开"},
                    {"DARK_DINER.options.LEAVE.description", "什么也不做。"},
                    {"DARK_DINER.options.OPEN_SHOP.title", "打开商店"},
                    {"DARK_DINER.options.OPEN_SHOP.description", "用金币挑选[gold]流血[/gold]卡、遗物和药水。"},
                    {"DARK_DINER.pages.SHOP_FINISH.description", "你付了账，肥商人掀开帘子，把货摊推到你面前。"},
                    {"DARK_DINER.pages.SHOP.description", "柜台上的菜牌只写着价格：「一道菜，三十金币。」"},
                    // 3.3.115（P1）：第二幕「夜宵摊」事件（11 条；Loc events 159→170，无 orphan/dup）。
                    {"NIGHT_STALL.title", "夜宵摊"},
                    {"NIGHT_STALL.pages.INITIAL.description", "第二幕的巷口支着一盏红灯笼，摊主正把最后一把辣子撒进锅里。\n「流派这东西，饿着可学不会。」他头也不抬，「加辣、赊账，还是只喝口汤？」"},
                    {"NIGHT_STALL.options.SPICY.title", "加辣"},
                    {"NIGHT_STALL.options.SPICY.description", "失去 8% 最大生命；从割喉/卑贱烙印/回旋/拾穗中随机获得 2 张不同的牌。"},
                    {"NIGHT_STALL.options.CREDIT.title", "赊账"},
                    {"NIGHT_STALL.options.CREDIT.description", "失去 10% 最大生命；从 4 件未拥有的遗物（旧镰刀/残影风铃/卑贱钱袋/血契之钉）中随机获得 1 件；全部已拥有时改为获得 75 金币（进阶 3 起 56；饥约 1 级薄餐再 ×0.75）。"},
                    {"NIGHT_STALL.options.SOUP.title", "只喝汤"},
                    {"NIGHT_STALL.options.SOUP.description", "回复 12% 最大生命；获得 20 金币（进阶 3 起 15；饥约 1 级薄餐再 ×0.75）。"},
                    {"NIGHT_STALL.pages.SPICY.description", "最大生命按上限 8% 扣除（向上取整，至少留 1 点生命）；从割喉/卑贱烙印/回旋/拾穗中随机获得 2 张不同的牌。\n辣子下锅，呛得你眼泪直流。摊主往你手里塞了两张还沾着油星的牌：「辣到位，手就快。」"},
                    {"NIGHT_STALL.pages.CREDIT.description", "最大生命按上限 10% 扣除（向上取整，至少留 1 点生命）；获得 4 件未拥有遗物（旧镰刀/残影风铃/卑贱钱袋/血契之钉）中随机 1 件；全部已拥有时改为 75 金币（进阶 3 起 56；饥约 1 级薄餐再 ×0.75）。\n你在账本上按了个手印。摊主翻了翻灶台底下，把东西推过来：「先拿去用，回头饭钱一起算。」"},
                    {"NIGHT_STALL.pages.SOUP.description", "回复最大生命 12%（向上取整）；获得 20 金币（进阶 3 起 15；饥约 1 级薄餐再 ×0.75）。\n汤很烫，盐放得刚好。你喝完最后一口，摊主收了碗，顺手把几枚硬币推到你面前。"},
                };
                case "cards": return new Dictionary<string, string>
                {
                    // 3.3.87（O-70）：每个机制关键词的悬停标题（定义文本在 Loc.MechanicTips，卡面不再写定义）
                    {"mechanic_empty.title", "空放"},
                    {"mechanic_pulse.title", "搏动"},
                    {"mechanic_hunger.title", "饥饿"},
                    {"mechanic_buffet.title", "自助餐"},
                    {"mechanic_count.title", "攻防计数"},
                    {"mechanic_bleed.title", "流血"},
                    {"mechanic_stand.title", "替身"},
                    {"mechanic_unbound.title", "失控"},
                    {"mechanic_guest.title", "血肉"},
                    {"mechanic_vassal.title", "眷属"},
                    {"mechanic_reap.title", "收割"},
                    {"mechanic_leftover.title", "残渣"},
                    {"mechanic_vile.title", "卑贱之物"},
                    {"mechanic_dodge.title", "闪避"},
                    {"mechanic_foretell.title", "预判"},
                    {"mechanic_dice.title", "骰点"},
                    // 3.3.86：吱咿自有基础牌（Basic + Strike/Defend 标签）
                    {"zhiji_strike.title", "打击"},
                    {"zhiji_strike.description", "造成 {Damage} 点伤害。"},
                    {"zhiji_defend.title", "防御"},
                    {"zhiji_defend.description", "获得 {Block} 点格挡。"},
                    {"chew.title", "咀嚼"},
                    {"chew.description", "造成{Damage}×骰点倍率 点伤害，获得{Pulse}点[gold]搏动[/gold]。"},
                    {"tangled_tongue.title", "缠舌"},
                    {"tangled_tongue.description", "施加{Weak}层虚弱并抽{Draw}张牌。"},
                    {"cleanup.title", "收拾残局"},
                    {"cleanup.description", "获得{Block}点格挡与{Pulse}点[gold]搏动[/gold]。"},
                    {"echo_of_blood.title", "血之回响"},
                    {"echo_of_blood.description", "抽1张牌；本场每触发4次[gold]流血[/gold]额外抽1张（最多+{Extra}）。"},
                    {"snarl.title", "龇牙"},
                    {"snarl.description", "施加{Weak}层虚弱与{Vuln}层易伤，获得{Pulse}点[gold]搏动[/gold]。"},
                    {"tear.title", "撕扯"},
                    {"tear.description", "造成{Damage}×骰点倍率 点伤害；若目标有[gold]易伤[/gold]，施加{Bleed}层[gold]流血[/gold]并抽1张牌。"},
                    {"blood_feast.title", "血宴"},
                    {"blood_feast.description", "按目标[gold]流血[/gold]层数回复生命（{Base} + 层数/3，最多{Max}）。"},
                    {"hunger_echo.title", "饥饿共鸣"},
                    {"hunger_echo.description", "获得{Pulse}点[gold]搏动[/gold]。"},
                    {"feast_eve.title", "暴食前夕"},
                    {"feast_eve.description", "[gold]饥饿[/gold]+{Hunger}。"},
                    {"vile_brand.title", "卑贱烙印"},
                    {"vile_brand.description", "造成{Damage}×骰点倍率 点伤害，获得{Vile}层【[gold]卑贱之物[/gold]】。"},
                    {"vile_whisper.title", "卑贱低语"},
                    {"vile_whisper.description", "获得{Block}点格挡，获得{Vile}层【[gold]卑贱之物[/gold]】。"},
                    {"vile_bulwark.title", "卑贱壁垒"},
                    {"vile_bulwark.description", "获得{Block}点格挡；每{Per}层【[gold]卑贱之物[/gold]】额外获得 1 点格挡（至多 +{Cap}）。"},
                    {"vile_offering.title", "卑贱献祭"},
                    {"vile_offering.description", "失去{Hp}点生命，获得{Vile}层【[gold]卑贱之物[/gold]】。"},
                    {"vile_loop.title", "卑贱循环"},
                    {"vile_loop.description", "获得 {Amt} 层【卑贱循环】：每回合开始获得等同于层数的[gold]卑贱之物[/gold]。"},
                    {"vile_reckoning.title", "卑贱清算"},
                    {"vile_reckoning.description", "消耗全部【[gold]卑贱之物[/gold]】，每层造成{Per}点伤害。"},
                    {"vile_end.title", "卑贱终末"},
                    {"vile_end.description", "获得{Vile}层【[gold]卑贱之物[/gold]】，抽1张牌。"},
                    {"hunger_pact.title", "饥饿契约"},
                    {"hunger_pact.description", "获得 {Hunger} 层【[gold]饥饿[/gold]契约】：每回合开始额外获得等同于层数的[gold]饥饿[/gold]。"},
                    {"glutton_instinct.title", "暴食本能"},
                    {"glutton_instinct.description", "获得 {Feast} 层【暴食本能】：红神形态每回合开始获得等同于层数的[gold]自助餐[/gold]。"},
                    {"bleed_instinct.title", "血之本能"},
                    {"bleed_instinct.description", "获得 1 层【血之本能】：每层让你施加的[gold]流血[/gold]额外 +1（升级 2 层）。"},
                    {"hunger_rhythm.title", "饥饿律动"},
                    {"hunger_rhythm.description", "获得 {Pulse} 层【[gold]饥饿[/gold]律动】：每回合开始获得等同于层数的[gold]搏动[/gold]。"},
                    {"vile_resonance.title", "卑贱共鸣"},
                    {"vile_resonance.description", "获得 {Amt} 层【卑贱共鸣】：每张施加【[gold]卑贱之物[/gold]】的牌额外 +{Amt} 层。"},
                    {"feast_fork.title", "血叉"},
                    {"feast_fork.description", "造成{Damage}×骰点倍率 点伤害，施加{Bleed}层[gold]流血[/gold]；\n回复 3 点生命，另有等同于流血层数的治疗。"},
                    {"glean.title", "拾穗"},
                    {"glean.description", "造成{Damage}点伤害。\n获得{Reap}点[gold]收割[/gold]。"},
                    {"reap_scythe.title", "收割之镰"},
                    {"reap_scythe.description", "消耗全部[gold]收割[/gold]值，造成其 3/4 的伤害（至少 6，最多 75）。升级：费用 -1 且伤害 +35%。"},
                    {"reap_guard.title", "穗盾"},
                    {"reap_guard.description", "获得{Block}点格挡。\n获得{Reap}点[gold]收割[/gold]。"},
                    {"autumn_harvest.title", "秋收"},
                    {"autumn_harvest.description", "幼年形态下，每回合开始时获得{Reap}点[gold]收割[/gold]。"},
                    {"blood_rain.title", "血雨"},
                    {"blood_rain.description", "对所有敌人施加{Bleed}层[gold]流血[/gold]。\n抽 1 张牌。"},
                    {"blood_vessel.title", "血之容器"},
                    {"blood_vessel.description", "获得 {Add} 层【血之容器】：每层让你每次施加[gold]流血[/gold]时额外 +1 层。"},
                    {"bleed_seep.title", "渗血"},
                    {"bleed_seep.description", "每回合开始时，对随机一名敌人施加 {Bleed} 层[gold]流血[/gold]。"},
                    {"blood_echo.title", "余响"},
                    {"blood_echo.description", "获得 1 层【余响】：每回合第一次施加[gold]流血[/gold]时，抽 1 张牌。\n升级：费用 -1。"},
                    {"feast_finale.title", "万灵盛宴"},
                    {"feast_finale.description", "对所有敌人造成 {Damage} 点伤害（+[gold]自助餐[/gold]/2 + 每次召唤加成×2）。\n每用【开席】【喂食】【巨化】【增殖】强化一次[gold]血肉[/gold]，若本牌在手牌中，则费用 -1（最低 1）。"},
                    {"feast_call.title", "开席"},
                    {"feast_call.description", "撕下一块[gold]血肉[/gold]：若不在场，失去 2 点生命并召唤【血肉】；已在场则改为叠加最大生命（不付代价）。生命 = {Base} + [gold]自助餐[/gold]/2（上限 50）；压 8 点[gold]饥饿[/gold]，手牌中的【万灵盛宴】费用 -1。"},
                    {"feed_guest.title", "喂食"},
                    {"feed_guest.description", "【[gold]血肉[/gold]】获得 {Hp} 点最大生命与等量生命；你获得 2 点[gold]自助餐[/gold]并压 6 点[gold]饥饿[/gold]；手牌中的【万灵盛宴】费用 -1。"},
                    {"dine_together.title", "共餐"},
                    {"dine_together.description", "【[gold]血肉[/gold]】发动一次攻击（伤害 = 其当前生命的 {Pct}%）；你回复伤害的一半。"},
                    {"dodge_instinct.title", "疾影"},
                    {"dodge_instinct.description", "获得 {Pct}% 闪避概率（本场战斗）。"},
                    {"blood_resonance.title", "血神共鸣"},
                    {"blood_resonance.description", "获得 1 层【血神共鸣】：每回合开始，[gold]血肉[/gold]对所有敌人造成其最大生命 1/5 的伤害（每层一次）。\n升级：费用 -1。"},
                    {"giant_growth.title", "巨化"},
                    {"giant_growth.description", "[gold]血肉[/gold]最大生命 +{MaxHp}，并回复 {Heal} 点生命；若不在场则召唤它。\n手牌中的【万灵盛宴】费用 -1。"},
                    {"leftover_use.title", "残渣利用"},
                    {"leftover_use.description", "获得 {Stacks} 层【[gold]残渣[/gold]利用】。"},
                    {"dismember.title", "断肢"},
                    {"dismember.description", "[gold]血肉[/gold]若在场，失去至多 4 点生命（至少保留 1 点）；抽 {Draw} 张牌。"},
                    {"flesh_pounce.title", "扑击"},
                    {"flesh_pounce.description", "[gold]血肉[/gold]失去至多 {Cap} 点生命，对目标造成失去量 2 倍的伤害。"},
                    {"relentless_bite.title", "连咬"},
                    {"relentless_bite.description", "造成 {Hits} 次伤害，每次为[gold]血肉[/gold]最大生命的 1/5（至少 3）。"},
                    {"blood_claw.title", "血爪"},
                    {"blood_claw.description", "造成 {Damage} 点伤害，附加[gold]流血[/gold]，数值为[gold]血肉[/gold]最大生命的 {Pct}%。"},
                    {"command_guest.title", "号令"},
                    {"command_guest.description", "获得 {Stacks} 层【号令】：每回合开始，[gold]血肉[/gold]自动攻击（每层一次，每次造成其最大生命 1/4 的伤害）。"},
                    {"dodge_step.title", "侧步"},
                    {"dodge_step.description", "本场战斗获得 {Pct}% 闪避概率；抽 1 张牌。"},
                    {"dodge_whirl.title", "回旋"},
                    {"dodge_whirl.description", "获得 {Block} 点格挡。\n本场战斗闪避概率 +{Pct}%。"},
                    {"shadow_strike.title", "影袭"},
                    {"shadow_strike.description", "造成 {Damage} 点伤害。\n若你本场闪避概率至少 20%，额外造成 {Damage} 点伤害。"},
                    {"dodge_retort.title", "影返"},
                    {"dodge_retort.description", "获得 1 层【影返】：每当你闪避成功，对随机敌人造成 {Amt} 点伤害。"},
                    {"foretell.title", "预判"},
                    {"foretell.description", "获得 {Amt} 层【[gold]预判[/gold]】。"},
                    {"omen.title", "预兆"},
                    {"omen.description", "造成 {Damage} 点伤害。\n若目标仍存活且你有【[gold]预判[/gold]】，消耗 1 层，再造成 {Damage} 点伤害并抽 1 张牌。"},
                    {"blood_tide.title", "血潮"},
                    {"blood_tide.description", "每当你造成攻击伤害时，对目标施加等量[gold]流血[/gold]（每层+100%）。"},
                    {"unbound_bite.title", "失控·撕咬"},
                    {"unbound_bite.description", "造成 {Damage} 点伤害，失去 3 点生命。"},
                    {"unbound_gluttony.title", "失控·贪食"},
                    {"unbound_gluttony.description", "造成 {Damage} 点伤害，失去 2 点生命；击杀时回复 8 点生命。"},
                    {"unbound_feast.title", "失控·盛宴"},
                    {"unbound_feast.description", "回复 12 点生命，失去 3 点生命。\n升级：费用 -1。"},
                    {"unbound_roar.title", "失控·咆哮"},
                    {"unbound_roar.description", "对全体敌人造成 {Damage} 点伤害；你获得 2 层[gold]卑贱之物[/gold]；失去 3 点生命。"},
                    {"multiply_guest.title", "增殖"},
                    {"multiply_guest.description", "若【[gold]血肉[/gold]】在场：其最大生命翻倍（不超过上限），并回复增加的生命（至少 10 点）；你获得 3 点[gold]自助餐[/gold]。\n否则撕下一块血肉（失去 2 点生命）召唤它：生命 = 12 + [gold]自助餐[/gold]/2（上限 50）。\n手牌中的【万灵盛宴】费用 -1。\n升级：费用 -1。"},
                    {"protect_guest.title", "护食"},
                    {"protect_guest.description", "获得 {Block} 点格挡；【[gold]血肉[/gold]】回复 3 点生命。"},
                    {"devour_guest.title", "暴食"},
                    {"devour_guest.description", "吃掉【[gold]血肉[/gold]】：获得其生命值的[gold]自助餐[/gold]（至少 4），失去 3 点生命。\n升级：费用 -1。"},
                    {"lullaby_guest.title", "哄睡"},
                    {"lullaby_guest.description", "【[gold]血肉[/gold]】回复至满血；抽 1 张牌。\n升级：费用 -1。"},
                    {"sacrifice_guest.title", "献祭"},
                    {"sacrifice_guest.description", "令【[gold]血肉[/gold]】失去其当前生命的 {Pct}%（若在场），对全体敌人造成等同其失去生命值的伤害（至少 10），回复 6 点生命。"},
                    {"blood_repay.title", "血偿壁垒"},
                    {"blood_repay.description", "获得等同于目标[gold]流血[/gold]层数的格挡（至少3，最多{Max}）。"},
                    {"blood_spike.title", "血刺"},
                    {"blood_spike.description", "造成{Damage}×骰点倍率 点伤害；若目标有[gold]流血[/gold]，额外+{Bonus}伤害并施加{Vuln}层[gold]易伤[/gold]。"},
                    {"coagulate.title", "凝血"},
                    {"coagulate.description", "获得{Block}点格挡；若目标有[gold]流血[/gold]，额外+{Bonus}格挡。"},
                    {"blood_pact.title", "血契"},
                    {"blood_pact.description", "失去{Hp}点生命，对目标施加{Bleed}层[gold]流血[/gold]。"},
                    {"blood_surge.title", "血涌"},
                    {"blood_surge.description", "造成目标[gold]流血[/gold]层数×{Mult}的伤害（不消耗层数）。"},
                    {"blood_mist.title", "血雾"},
                    {"blood_mist.description", "对所有敌人施加{Bleed}层[gold]流血[/gold]。"},
                    {"deepen.title", "越割越深"},
                    {"deepen.description", "本场战斗施加的[gold]流血[/gold]额外+{Percent}%（可叠加，最多 6 层）。"},
                    {"summon_guest.title", "唤醒血肉"},
                    {"summon_guest.description", "召唤【[gold]血肉[/gold]】：生命 {Hp}（不在场时先失去 2 点生命），已有则叠加；持有[gold]红神之心[/gold]时改为【[gold]眷属[/gold]】。"},
                    {"second_helping.title", "加餐"},
                    {"second_helping.description", "【[gold]血肉[/gold]】获得 {Add} 点最大生命与等量治疗；若尚未召唤则直接召唤。"},
                    {"grand_banquet.title", "群宴"},
                    {"grand_banquet.description", "召唤【[gold]血肉[/gold]】：生命 {Hp}（不在场时先失去 2 点生命）；已有则叠加。"},
                    {"thousand_blades.title", "千刀"},
                    {"thousand_blades.description", "造成{Damage}×骰点倍率 点伤害；本场每触发过一次[gold]流血[/gold]，额外+1（最多+{Max}）。"},
                    {"detonate.title", "引爆"},
                    {"detonate.description", "消耗目标全部[gold]流血[/gold]层数，造成层数×{Mult}的伤害。"},
                    {"slit_throat.title", "割喉"},
                    {"slit_throat.description", "造成{Damage}×骰点倍率 点伤害，施加{Bleed}层[gold]流血[/gold]。"},
                    {"blood_let.title", "放血"},
                    {"blood_let.description", "使目标[gold]流血[/gold]层数翻倍（最多+{Max}）。"},
                    {"blood_debt.title", "血债"},
                    {"blood_debt.description", "造成{Damage}×骰点倍率 点伤害，目标每{Per}层[gold]流血[/gold]额外+{Bonus}伤害。"},
                    {"suture.title", "缝合"},
                    {"suture.description", "回复{Heal}点生命，获得{Pulse}点[gold]搏动[/gold]。"},
                    {"siphon.title", "啜饮"},
                    {"siphon.description", "造成{Damage}×骰点倍率 点伤害，回复所造成伤害的一半生命。\n获得{Block}点格挡与{Pulse}点[gold]搏动[/gold]。"},
                    {"drive.title", "驱力"},
                    {"forage.title", "抄掠"},
                    {"forage.description", "造成{Damage}×骰点倍率 点伤害。\n若目标有易伤：抽1张牌，获得4点[gold]搏动[/gold]；否则获得2点搏动。"},
                    {"zhiji_brace.title", "蓄势"},
                    {"zhiji_brace.description", "获得{Block}点格挡，每点[gold]搏动[/gold]额外+2格挡（最多+6）。"},
                    {"strength_offering.title", "力量献祭"},
                    {"strength_offering.description", "消耗至多3点力量：每点换6[gold]搏动[/gold]与2[gold]自助餐[/gold]，并获得{Block}点格挡。\n没有力量时获得3点[gold]搏动[/gold]（另计通用空放 +1 格挡）。"},
                    {"greedy_search.title", "贪婪翻找"},
                    {"greedy_search.description", "抽 2 张牌；获得 2 点[gold]搏动[/gold]，每抽到 1 张再获得 2 点[gold]搏动[/gold]；获得 {Block} 点格挡。"},
                    {"drive.description", "造成{Damage}×骰点倍率 点伤害，获得{Pulse}点[gold]搏动[/gold]（骰点≥10 爆击时额外 +2）；击杀回复 2 点生命（升级 3 点）。\n[gold]空放[/gold]：获得{Block}点格挡与{PulseSupport}点搏动（另计通用空放：额外 +2 格挡、+1 搏动）。"},
                    {"drive_guard.title", "驱力·援护"},
                    {"drive_guard.description", "获得{Block}点格挡，抽1张牌，获得{Pulse}点[gold]搏动[/gold]。"},
                    {"nourish.title", "滋养"},
                    {"nourish.description", "回复{Heal}点生命，获得{Pulse}点[gold]搏动[/gold]。"},
                    {"sanguine_debt.title", "血偿"},
                    {"sanguine_debt.description", "造成{Damage}×骰点倍率 点伤害，回复所造成伤害的一半。"},
                    {"blood_bank.title", "蓄血"},
                    {"blood_bank.description", "获得{Pulse}点[gold]搏动[/gold]。\n永久提升{MaxHp}点最大生命并回复等量生命。"},
                    {"glutton_rite.title", "饱食仪典"},
                    {"glutton_rite.description", "本场战斗【[gold]自助餐[/gold]】+{Feast}。\n获得{Pulse}点[gold]搏动[/gold]。"},
                    {"reap_rite.title", "丰收仪典"},
                    {"reap_rite.description", "获得{Reap}点[gold]收割[/gold]。\n抽{Draw}张牌。"},
                    {"thorn_bloom.title", "荆棘绽放"},
                    {"thorn_bloom.description", "造成{Damage}×骰点倍率 点伤害，施加{Bleed}层[gold]流血[/gold]，获得{Block}点格挡。"},
                    {"hunger_feast.title", "饕餮（作弊卡）"},
                    {"hunger_feast.description", "获得100点[gold]饥饿[/gold]。"},
                    {"pulse_strike.title", "搏动打击"},
                    {"pulse_strike.description", "造成{Damage}×骰点倍率 点伤害。若你的[gold]搏动[/gold]至少3点，消耗3点搏动，每点额外造成{Per}点伤害。"},
                    {"escape_cover.title", "逃离·掩护"},
                    {"escape_cover.description", "获得{Block}点格挡。若你的[gold]搏动[/gold]至少2点，额外获得{Bonus}点格挡。"},
                    {"escape.title", "逃离"},
                    {"escape.description", "造成{Damage}×骰点倍率 点伤害，获得4点[gold]搏动[/gold]；骰点≥9 时施加{Bleed}层[gold]流血[/gold]与1层[gold]易伤[/gold]。\n[gold]空放[/gold]：获得{Block}点格挡与{Pulse}点搏动（另计通用空放：额外 +1 格挡）。"},
                    {"pulse_aid.title", "搏动"},
                    {"pulse_aid.description", "造成{Damage}×骰点倍率 点伤害；消耗最多3点[gold]搏动[/gold]，每点额外+{Extra}伤害。\n[gold]空放[/gold]：获得{Block}点格挡与{Pulse}点搏动（另计通用空放：额外 +2 格挡、+1 搏动）。"},
                    {"prepare.title", "预备"},
                    {"prepare.description", "获得{Pulse}点[gold]搏动[/gold]，抽{Draw}张牌。"},
                    {"childhood_end.title", "童年的终结"},
                    {"childhood_end.description", "0费。[gold]饥饿[/gold]满100时自动获得一张，饥饿满即可使用。\n变身【红神】：[gold]搏动[/gold]与[gold]替身[/gold]转为[gold]自助餐[/gold]。\n变身形态由攻防计数决定。\n使用后能量补满，手牌替换为红神牌。"},
                    {"gluttony.title", "贪食"},
                    {"gluttony.description", "造成 {Damage}×骰点倍率 + 自助餐加成 点伤害（加成见【自助餐】；目标每 15 层流血再 +25%）。\n骰点≥9 时：施加 8 层[gold]流血[/gold]并回复 6 点生命。\n击杀：额外获得 7 点[gold]自助餐[/gold]。"},
                    {"the_missing.title", "存在的缺失"},
                    {"the_missing.description", "对所有敌人造成 {Damage} + 自助餐加成 点伤害（加成见【自助餐】；目标每 15 层流血再 +25%）。\n命中：6 层[gold]流血[/gold]，获得 3 点力量；每击杀一个敌人获得 2 点[gold]自助餐[/gold]。"},
                    {"flesh_rend.title", "血肉撕裂"},
                    {"flesh_rend.description", "造成 {Damage} + 自助餐加成 点伤害（两段，加成两段均计入；加成见【自助餐】；目标每 15 层流血再 +25%），每段回复 2 点生命。\n击杀：获得 2 点[gold]自助餐[/gold]。"},
                    {"flesh_wall.title", "血肉壁障"},
                    {"flesh_wall.description", "获得{Block}点格挡，回复{Heal}点生命，给予全体敌人{Bleed}层[gold]流血[/gold]。"},
                    {"balance_blade.title", "均衡之刃"},
                    {"balance_blade.description", "造成 {Damage} + 自助餐加成 + 攻防计数之和 点伤害（加成见【自助餐】；目标每 15 层流血再 +25%）。\n击杀：获得 2 点[gold]自助餐[/gold]。\n每打出一次，攻防计数各 +1。"},
                    {"blood_rage.title", "血怒"},
                    {"blood_rage.description", "获得{Str}点[gold]力量[/gold]，失去 2 点生命。"},
                    {"blood_lance.title", "血矛"},
                    {"blood_lance.description", "造成（{Damage} + 力量×{Per}）×骰点倍率 点伤害（目标每 15 层流血再 +25%）。"},
                    {"poise.title", "均势"},
                    {"poise.description", "获得{Block}点格挡，抽 1 张牌。\n攻防计数各 +{Grow}。"},
                    {"harvest.title", "收获"},
                    {"harvest.description", "【大招】[gold]收割[/gold]值满100才可打出；打出时失去当前生命的一半。\n战：5段，每段 {Damage}×骰点 + 自助餐加成 + 本次失去生命/3（上限 7；目标每15层流血再+25%）。\n守：获得格挡（本次失去生命 + 自助餐加成 + {Damage}×骰点），对全体造成其一半的伤害并回复5生命。\n均：全体4轮，每段 2/3×{Damage}×骰点 + 自助餐加成/2 + 本次失去生命/4 + 攻防计数之和，回复4生命。\n每次打出额外获得2点[gold]自助餐[/gold]（永久累积，之后每场战斗开始时继承）；每击杀一个敌人额外获得7点。自助餐加成见【自助餐】。\n结束回合会回落幼年：回复已损失生命的一半，对全体造成等量伤害（至少15）；持【失控之心】时不会回落。"},
                };
                case "characters": return new Dictionary<string, string>
                {
                    {"zhiji.title", "吱咿"},
                    {"zhiji.description", "[gold]饥饿[/gold]的戏服演员。\n常态积攒[gold]搏动[/gold]与饥饿，满足后觉醒为红神；\n也可披上寿衣，以[gold]流血[/gold]为主轴。"},
                    {"zhiji.titleObject", "吱咿"},
                    {"zhiji.pronounObject", "她"},
                    {"zhiji.pronounSubject", "她"},
                    {"zhiji.pronounPossessive", "她的"},
                    {"zhiji.possessiveAdjective", "她的"},
                    {"zhiji.cardsModifierTitle", "无休止饥饿"},
                    {"zhiji.cardsModifierDescription", "在常态与红神之间觉醒的饥饿戏服。"},
                    {"zhiji.bestiaryQuote", "……饿。"},
                    {"zhiji.eventDeathPrevention", "戏服还没演完。"}
                };
                case "relics": return new Dictionary<string, string>
                {
                    {"vile_purse.title", "卑贱钱袋"},
                    {"vile_purse.description", "战斗第一回合开始时，获得 1 层【[gold]卑贱之物[/gold]】。"},
                    {"hunger_bell.title", "饿钟"},
                    {"hunger_bell.description", "每回合开始时，[gold]饥饿[/gold] +1。"},
                    {"vile_crown.title", "卑贱王冠"},
                    {"vile_crown.description", "每场战斗开始时，获得 2 层【[gold]卑贱之物[/gold]】。"},
                    {"vile_watch.title", "卑贱怀表"},
                    {"vile_watch.description", "每回合第一张施加【[gold]卑贱之物[/gold]】的牌，额外 +1 层。"},
                    {"blood_funnel.title", "血之漏斗"},
                    {"blood_funnel.description", "每回合第一张施加[gold]流血[/gold]的牌，额外 +1 层。"},
                    {"black_napkin.title", "漆黑餐巾"},
                    {"black_napkin.description", "战斗第一回合开始时，对所有敌人施加 2 层[gold]流血[/gold]。"},
                    {"stigmata.title", "猩红圣痕"},
                    {"stigmata.description", "红神形态：每回合开始获得 1 点[gold]自助餐[/gold]。"},
                    {"sated_stomach.title", "饱食之胃"},
                    {"sated_stomach.description", "每回合第一次实际失去生命时（闪避/格挡/替身结算后），回复该次实际失去生命的一半（向上取整）；该次未掉血或因此死亡则不触发。"},
                    {"unbound_heart.title", "失控之心"},
                    {"unbound_heart.description", "永久红神形态，本局不再回落。\n牌组中的攻击/技能牌附魔【[gold]失控[/gold]】：伤害+50%，打出后反伤（最多 10）。\n每回合开始失去 2 点生命；每回合有 15% 概率自动打出一张牌；每回合开始若【[gold]血肉[/gold]】不在场则自动复活（持有红神之心时：每场首次免费，之后每次消耗 2 [gold]自助餐[/gold]）；已在场且最大生命低于 40 时，其最大生命 +1 并回复 1。\n每场战斗用你的构筑牌组正常抽牌（不替换为红神牌）；用攻击击杀敌人时回复 8 点生命。"},
                    {"old_scythe.title", "旧镰刀"},
                    {"old_scythe.description", "每场战斗第一次回合开始时，获得 15 点[gold]收割[/gold]值。"},
                    {"reapstone.title", "回刃石"},
                    {"reapstone.description", "每场战斗第一次回合开始时，获得 10 点[gold]收割[/gold]值。\n打出【收割之镰】后，保留其结算时收割值的 1/3（向下取整），而不是清空。"},
                    {"ration_bag.title", "干粮袋"},
                    {"ration_bag.description", "战斗开始时：[gold]饥饿[/gold] -20，回复 4 点生命。"},
                    {"war_sigil.title", "战纹章"},
                    {"war_sigil.description", "红神形态：每回合开始获得 2 点[gold]自助餐[/gold]。"},
                    {"guard_sigil.title", "守纹章"},
                    {"guard_sigil.description", "红神形态：每回合开始获得 3 点格挡。"},
                    {"balance_sigil.title", "均衡纹章"},
                    {"balance_sigil.description", "红神·均形态：每回合开始时，攻防计数各 +1，并获得 2 点格挡。"},
                    {"crimson_visor.title", "猩红面甲"},
                    {"crimson_visor.description", "变身时额外获得 10 点[gold]自助餐[/gold]。"},
                    {"blood_hourglass.title", "血之沙漏"},
                    {"blood_hourglass.description", "战斗第一回合开始时，对当前生命最高的敌人施加 4 层[gold]流血[/gold]。"},
                    {"blood_nail.title", "血契之钉"},
                    {"blood_nail.description", "每场战斗第一次施加[gold]流血[/gold]时，额外 +2 层。"},
                    {"crimson_cradle.title", "猩红摇篮"},
                    {"crimson_cradle.description", "每场战斗开始获得 3 点[gold]搏动[/gold]；红神形态每回合开始获得 2 点格挡。\n回合结束时若敌人[gold]流血[/gold]总层数 ≥10，获得 5 点[gold]搏动[/gold]。"},
                    {"dinner_bell.title", "开饭铃"},
                    {"dinner_bell.description", "召唤【[gold]血肉[/gold]】时，其生命上限额外 +10；血肉每回合的基础咬击额外 +4 伤害。"},
                    {"bleed_board.title", "血肉砧板"},
                    {"bleed_board.description", "每次施加[gold]流血[/gold]额外 +2；【引爆】伤害提高 50%。"},
                    {"golden_shroud.title", "黄金寿衣"},
                    {"golden_shroud.description", "永久保持幼年形态：不会受到[gold]饥饿[/gold]自伤，变身时会被强制回转。\n[gold]流血[/gold]无层数上限，且每次施加量提高 50%。\n身上有[gold]流血[/gold]的敌人无法回复生命。"},
                    {"red_god_heart.title", "红神之心"},
                    {"red_god_heart.description", "【[gold]血肉[/gold]】进化为红神【眷属】：最大生命 +10（每次召唤额外 +50%，上限 60，成长上限提高到 80）；每回合自动攻击（最大生命 1/3）；死亡时对全体敌人造成其最大生命一半的伤害。"},
                    {"shadow_cloak.title", "残影斗篷"},
                    {"shadow_cloak.description", "闪避概率 +5%。"},
                    {"afterimage_chime.title", "残影风铃"},
                    {"afterimage_chime.description", "每回合第一次闪避成功时，抽 1 张牌。"},
                    {"foresee_charm.title", "先见之匣"},
                    {"foresee_charm.description", "战斗开始时，获得 1 层【[gold]预判[/gold]】：下一次你受到伤害时，视为闪避成功，并消耗 1 层。"},
                    {"flesh_stilts.title", "血肉高跷"},
                    {"flesh_stilts.description", "每回合开始获得1点[gold]搏动[/gold]。\n变身时额外获得8点[gold]自助餐[/gold]。"},
                    {"flesh_stilts.flavor", "踩着别人的骨头，才能看得更远。"},
                    {"blood_goblet.title", "血玉酒杯"},
                    {"blood_goblet.description", "敌人身上有[gold]流血[/gold]时，每回合开始回复 2 点生命。"},
                    {"carving_knife.title", "餐刀"},
                    {"carving_knife.description", "每回合开始回复 1 点生命。"},
                    {"endless_plate.title", "无尽餐盘"},
                    {"endless_plate.description", "变身时额外获得 6 点[gold]自助餐[/gold]，并保留至多 10 点[gold]替身[/gold]（不转化也不清零）。"},
                    {"crimson_stage.title", "血色舞台"},
                    {"crimson_stage.description", "[gold]自助餐[/gold]增伤+1且无消耗上限。\n变身后每回合结束失去4点生命。"},
                    {"crimson_stage.flavor", "幕布落下之前，没有人可以退场。"},
                    // 3.3.68（O-34 验证时新发现）：原版 NInspectRelicScreen 会读取当前牌堆/收藏中每件遗物的
                    // {id}.flavor；此前 29 件遗物只有 2 条 flavor，其余打开详情页会抛 KeyNotFound 并中断渲染。
                    // 补齐 27 条自有文案（纯文本，不动美术）。
                    {"blood_goblet.flavor", "杯子从不空着——只要对面还在流血。"},
                    {"carving_knife.flavor", "切得薄一点，疼得久一点。"},
                    {"endless_plate.flavor", "盘子是空的，胃口不是。"},
                    {"golden_shroud.flavor", "金线缝住的东西，比皮肤更难脱下。"},
                    {"bleed_board.flavor", "每一刀都要过秤。"},
                    {"crimson_cradle.flavor", "它不哄孩子，它哄饿。"},
                    {"blood_nail.flavor", "第一滴血，总得钉在墙上。"},
                    {"crimson_visor.flavor", "戴上它，你就成了品牌的一部分。"},
                    {"blood_hourglass.flavor", "沙漏漏下的不是沙，是别人的血。"},
                    {"war_sigil.flavor", "战报上只写两个字：吃掉。"},
                    {"guard_sigil.flavor", "守住这张嘴，才能守住下一顿。"},
                    {"balance_sigil.flavor", "两边一样重，才压得住秤。"},
                    {"ration_bag.flavor", "出远门前，先把自己喂饱。"},
                    {"old_scythe.flavor", "上一季的收成，还挂在墙上。"},
                    {"reapstone.flavor", "割过的，总会留下一点根。"},
                    {"stigmata.flavor", "疼是留存率，血是转化率。"},
                    {"blood_funnel.flavor", "第一口，要趁热。"},
                    {"black_napkin.flavor", "把嘴擦干净，没人知道你吃过什么。"},
                    {"vile_crown.flavor", "戴上它，你就欠了所有人一个合同。"},
                    {"vile_watch.flavor", "每一秒，都有人在替你签字。"},
                    {"vile_purse.flavor", "钱袋里装的不是钱，是别人的名字。"},
                    {"hunger_bell.flavor", "钟一响，饥饿就准时上班。"},
                    {"sated_stomach.flavor", "吃饱了，才有力气继续饿。"},
                    {"shadow_cloak.flavor", "影子比你先一步躲开。"},
                    {"afterimage_chime.flavor", "铃响一声，影子就替你翻到下一页。"},
                    {"foresee_charm.flavor", "匣子里只有一张纸条：「你会在第三回合看见这行字。」"},
                    {"dinner_bell.flavor", "开饭了——至于谁吃谁，另说。"},
                    {"red_god_heart.flavor", "它跳一下，就有人多饿一分。"},
                    {"unbound_heart.flavor", "合同撕了，渴望还在。"}
                };
                case "zhiji_powers": return new Dictionary<string, string>
                {
                    {"die_for_you.description", "[gold]血肉[/gold]会吸收所有未被格挡的攻击伤害。"}
                };
                case "enchantments": return new Dictionary<string, string>
                {
                    {"unbound_rage.title", "失控"},
                    {"unbound_rage.description", "这张牌造成的伤害提高 50%；打出后失去等同其伤害一半的生命（最多10）。"},
                    {"unbound_rage.extraCardText", "失控：伤害+50%，打出后反伤"}
                };
                case "powers": return new Dictionary<string, string>
                {
                    {"die_for_you.description", "[gold]血肉[/gold]会吸收所有未被格挡的攻击伤害。"},
                    {"die_for_you.title", "为你而死"},
                    {"blood_thirst_power.title", "越割越深"},
                    {"blood_thirst_power.description", "每层使施加的[gold]流血[/gold]额外 +50%（由【越割越深】叠加，最多 6 层）。"},
                    {"resonance_power.title", "血神共鸣"},
                    {"resonance_power.description", "每回合开始时，对所有敌人造成【[gold]血肉[/gold]】最大生命 1/5 的伤害（每层一次）。"},
                    {"leftover_power.title", "残渣利用"},
                    {"leftover_power.description", "【[gold]血肉[/gold]】每次死亡时，每层回复 6 点生命并获得 3 点[gold]自助餐[/gold]。"},
                    {"command_power.title", "号令"},
                    {"command_power.description", "每回合开始时，【[gold]血肉[/gold]】自动攻击一次（每层一次，每次最大生命 1/4）。"},
                    {"dodge_chance_power.title", "闪避"},
                    {"dodge_chance_power.description", "受到的伤害有等同于层数的概率被完全闪避（上限 60%）。"},
                    {"dodge_retort_power.title", "影返"},
                    {"dodge_retort_power.description", "每当你闪避成功，对随机敌人造成等同于层数的伤害。"},
                    {"foretell_power.title", "预判"},
                    {"foretell_power.description", "下一次你受到伤害时，视为闪避成功，并消耗 1 层。"},
                    {"blood_tide_power.title", "血潮"},
                    {"blood_tide_power.description", "每层使你的攻击额外对目标施加等同于伤害的[gold]流血[/gold]（每层 +100%）。"},
                    {"bleed_cap_power.title", "血之容器"},
                    {"bleed_cap_power.description", "每层使你的每次[gold]流血[/gold]施加额外 +层数 层（可叠加）。"},
                    {"blood_echo_power.title", "余响"},
                    {"blood_echo_power.description", "每回合第一次施加[gold]流血[/gold]时，抽 1 张牌。"},
                    {"bleed_seep_power.title", "渗血"},
                    {"bleed_seep_power.description", "每回合开始时，对随机一名敌人施加等同于层数的[gold]流血[/gold]。"},
                    {"hunger_pact_power.title", "饥饿契约"},
                    {"hunger_pact_power.description", "每回合开始时，额外获得等同于层数的[gold]饥饿[/gold]。"},
                    {"glutton_instinct_power.title", "暴食本能"},
                    {"glutton_instinct_power.description", "红神形态下，每回合开始时获得等同于层数的[gold]自助餐[/gold]。"},
                    {"bleed_instinct_power.title", "血之本能"},
                    {"bleed_instinct_power.description", "每层使你施加的[gold]流血[/gold]额外 +1 层。"},
                    {"hunger_rhythm_power.title", "饥饿律动"},
                    {"hunger_rhythm_power.description", "每回合开始时，获得等同于层数的[gold]搏动[/gold]。"},
                    {"vile_loop_power.title", "卑贱循环"},
                    {"vile_loop_power.description", "每回合开始时，获得等同于层数的[gold]卑贱之物[/gold]。"},
                    {"vile_resonance_power.title", "卑贱共鸣"},
                    {"vile_resonance_power.description", "每张施加【[gold]卑贱之物[/gold]】的牌，额外 +层数 层。"},
                    {"reap_power.title", "收割"},
                    {"reap_power.description", "[gold]收割[/gold]值：用于终结技等结算的储备资源。"},
                    {"autumn_harvest_power.title", "秋收"},
                    {"autumn_harvest_power.description", "幼年形态下，每回合开始时获得等同于层数的[gold]收割[/gold]。"},
                    {"vile_thing_power.title", "卑贱之物"},
                    {"vile_thing_power.description", "叠满 10 层时消耗 10 层，自动获得一个额外回合（每场战斗最多 2 次）。\n（连动：这回合结束后仍是你的回合，敌人不会行动）"},
                    {"bleed_power.title", "流血"},
                    {"bleed_power.description", "回合开始时受到等同层数的伤害，然后层数 -1。"},
                    {"pulse_power.title", "搏动"},
                    {"pulse_power.description", "每4点[gold]搏动[/gold]转化为1点无休止[gold]饥饿[/gold]（自然余数0~3）。搏动使骰点最多+3（1d12，伤害12%~150%）。"},
                    {"hunger_power.title", "无休止饥饿"},
                    {"hunger_power.description", "达到100点解锁【童年的终结】。"},
                    {"feast_power.title", "自助餐"},
                    {"feast_power.description", "红神形态的资源。攻击时消耗换取伤害。"},
                    {"famine_power.title", "饥馑反噬"},
                    {"famine_power.description", "下回合开始时，因无休止[gold]饥饿[/gold]失去等同此数值的生命。"},
                    {"FAMINE_POWER.title", "饥馑反噬"},
                    {"FAMINE_POWER.description", "下回合开始时，因无休止[gold]饥饿[/gold]失去等同此数值的生命。"},
                    {"stand_power.title", "戏服替身"},
                    {"stand_power.description", "受到伤害时优先由戏服[gold]替身[/gold]承受；每层抵挡1点，但每次最多只挡该次伤害的50%。\n替身随[gold]搏动[/gold]增长，但只有搏动量的一半。"},
                    {"craving_power.title", "迫切饥饿"},
                    {"craving_power.description", "红神形态下每 4 层使[gold]自助餐[/gold]增伤 +1。"},
                    // 引擎按 Id 大写查找，补一份大写键
                    {"BLEED_POWER.title", "流血"},
                    {"BLEED_POWER.description", "回合开始时受到等同层数的伤害，然后层数 -1。"},
                    {"PULSE_POWER.title", "搏动"},
                    {"PULSE_POWER.description", "每4点[gold]搏动[/gold]转化为1点无休止[gold]饥饿[/gold]（自然余数0~3）。搏动使骰点最多+3（1d12，伤害12%~150%）。"},
                    {"HUNGER_POWER.title", "无休止饥饿"},
                    {"HUNGER_POWER.description", "达到100点解锁【童年的终结】。"},
                    {"FEAST_POWER.title", "自助餐"},
                    {"FEAST_POWER.description", "红神形态的资源。攻击时消耗换取伤害。"},
                    {"STAND_POWER.title", "戏服替身"},
                    {"STAND_POWER.description", "受到伤害时优先由戏服[gold]替身[/gold]承受；每层抵挡1点，但每次最多只挡该次伤害的50%。\n替身随[gold]搏动[/gold]增长，但只有搏动量的一半。"},
                    {"CRAVING_POWER.title", "迫切饥饿"},
                    {"CRAVING_POWER.description", "红神形态下每 4 层使[gold]自助餐[/gold]增伤 +1。"},
                    {"REAP_POWER.title", "收割"},
                    {"REAP_POWER.description", "红神形态的[gold]收割[/gold]计数，满值时获得【收获】。"}
                };
                // 3.3.115（P0）：「第一课」5 条一次性引导文案（不注入游戏表；Guidance 通过 Loc.TryGet("guide") 读取）。
                case "guide": return new Dictionary<string, string>
                {
                    {"GUIDE.turn", "拖到空白/自己=空放：基础牌仍计防守，但没有空放额外奖励"},
                    {"GUIDE.hunger", "4 点搏动=1 点饥饿；饥饿满 100 获得【童年的终结】，打出后变身红神"},
                    {"GUIDE.famine", "饥饿>0 时每回合开始按最大生命比例自伤（红神/寿衣/回落中免此项）；幼年≥75 仍 +2 搏动、-3 生命"},
                    {"GUIDE.evolve", "红神牌（【收获】除外）每张 +15 收割；收割满 100 自动获得【收获】"},
                    {"GUIDE.reward", "奖励/选牌时悬停卡牌与关键词可看机制说明"}
                };
            }
            return null;
        }

    }
}
