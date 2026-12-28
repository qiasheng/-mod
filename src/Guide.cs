using System;
using MegaCrit.Sts2.Core.Entities.Players;

namespace Zhiji
{
    /// <summary>
    /// 3.3.115（并行内容提案 P0）：「第一课」首局机制引导——5 条一次性 toast。
    /// 只改文案/提示，不改任何数值/机制/卡池/事件。
    /// 掩码存 zhiji_prefs.json 的 guide（profile 级；旧 prefs 缺键默认 GuideOn=true、mask=0）。
    /// 触发点：
    ///   ① 首战 T1：战斗内首次**可操作**时（TurnNumber>=1 且回合能量已可用>0；由 debug pump Tick 检查）——
    ///      不在 combat setup/开场动画期间触发；②③ 也共用「本回合可操作」门槛（ZhijiState.GuideReadyTurn 记录，
    ///      能量花完后的同回合仍可触发），保证玩家回合可操作后 toast 仍有完整 4.5s（复核：曾 setup 即计时）。
    ///   ② 首次空放/首次饥饿：ZhijiState.GuideSawEmptyPlay（仅 Cards.CountUse 的 emptyPlayReward=true 空放路径置位；
    ///      基础牌仍计防守但不触发 ②）或 Hunger>0；
    ///   ③ 饥饿首次 ≥50：Hunger >= 50；
    ///   ④ 首次 Evolve：ZhijiState.Evolve(Player) 末尾直接调 OnEvolve（真实卡牌与 t:evolve 调试都会触发并消耗位，文档注明）；
    ///   ⑤ 首次奖励屏：Visuals.RewardScreenVisible()（Tick；t:rare 采样不打开奖励屏，不触发）。
    /// AutoSlay 静默口径（3.3.115 复核统一）：ZhijiPatcher.GuideSilent()（t:autoslay 置 _autoslayer，t:asstop 清除）
    /// 或玩家 ZhijiState.AutoPlayPending（真实失控自动出牌 / t:auto / 测试台 t:auto:pending）→ Guide.Fire/OnEvolve/Tick 全部静默；
    /// 静默期间不弹、不置位（不消耗 guide 位）。
    /// </summary>
    public static class ZhijiGuide
    {
        public const int Turn1 = 1 << 0;
        public const int Hunger = 1 << 1;
        public const int Famine = 1 << 2;
        public const int EvolveBit = 1 << 3;
        public const int Reward = 1 << 4;
        public const int MaxMask = 0x1F;
        public const int FamineThreshold = 50;
        public const string Table = "guide";

        public static readonly string[] Keys =
        {
            "GUIDE.turn", "GUIDE.hunger", "GUIDE.famine", "GUIDE.evolve", "GUIDE.reward"
        };
        public static readonly int[] Bits = { Turn1, Hunger, Famine, EvolveBit, Reward };

        // 文案兜底（Loc 表缺失时也不空白）；与 Loc.Build("guide") 逐字一致，V1 会核对。
        // 事实口径（3.3.115 核对 战斗设计/现机制）：① 基础牌仍计防守、只无空放额外奖励；
        // ③ 饥饿>0 即每回合按最大生命比例自伤（红神/黄金寿衣/回落中**免此项**）；幼年（Normal）≥75 的
        //    +2 搏动/-3 生命是另一段，**黄金寿衣不豁免**（ModEntry surge 只判 Form==Normal && Hunger>=75）；
        //    不存在通用“变身停止”；④ 红神牌（【收获】除外）+15 收割，满 100 自动得【收获】。
        public static readonly string[] Fallback =
        {
            "拖到空白/自己=空放：基础牌仍计防守，但没有空放额外奖励",
            "4 点搏动=1 点饥饿；饥饿满 100 获得【童年的终结】，打出后变身红神",
            "饥饿>0 时每回合开始按最大生命比例自伤（红神/寿衣/回落中免此项）；幼年≥75 仍 +2 搏动、-3 生命",
            "红神牌（【收获】除外）每张 +15 收割；收割满 100 自动获得【收获】",
            "奖励/选牌时悬停卡牌与关键词可看机制说明"
        };

        public static string TextOf(int index)
        {
            try
            {
                if (index >= 0 && index < Keys.Length && Loc.TryGet(Table, Keys[index], out string v) && !string.IsNullOrEmpty(v)) return v;
            }
            catch { }
            return index >= 0 && index < Fallback.Length ? Fallback[index] : "";
        }

        static string TextOfBit(int bit)
        {
            for (int i = 0; i < Bits.Length; i++) if (Bits[i] == bit) return TextOf(i);
            return "";
        }

        static int IndexOfBit(int bit)
        {
            for (int i = 0; i < Bits.Length; i++) if (Bits[i] == bit) return i;
            return -1;
        }

        /// <summary>统一静默判断：t:autoslay 会话标志（t:asstop 清除）+ 该玩家 AutoPlayPending（t:auto 自动出牌）。</summary>
        public static bool Silent(Player p = null)
        {
            try { if (ZhijiPatcher.GuideSilent()) return true; } catch { }
            try
            {
                if (p != null)
                {
                    var st = ZhijiStore.Of(p);
                    if (st != null && st.AutoPlayPending) return true;
                }
            }
            catch { }
            return false;
        }

        /// <summary>一次性触发：已开/未静默/位未置 → 置位+存盘+入队 toast+日志。</summary>
        public static bool Fire(int bit, string trigger, Player p = null)
        {
            try
            {
                if (!ZhijiPrefs.GuideOn) return false;
                if (Silent(p)) return false;
                if ((ZhijiPrefs.GuideMask & bit) != 0) return false;
                ZhijiPrefs.GuideMask |= bit;
                ZhijiPrefs.Save();
                string txt = TextOfBit(bit);
                int idx = IndexOfBit(bit);
                Visuals.ShowGuideToast(idx + 1, bit);
                ZLog.W("guide fired bit=" + bit + " mask=" + ZhijiPrefs.GuideMask + " trigger=" + trigger + " text=" + txt);
                return true;
            }
            catch (Exception e)
            {
                ZLog.W("guide fire fail " + e.GetBaseException().Message);
                return false;
            }
        }

        /// <summary>④ 首次 Evolve（由 ZhijiState.Evolve 调用；非吱咿/静默/已置位直接忽略）。</summary>
        public static void OnEvolve(Player p)
        {
            try
            {
                if (p == null || p.Character == null || p.Character.Id.Entry != "ZHIJI") return;
                if (p.Creature != null && p.Creature.IsDead) return;
                Fire(EvolveBit, "evolve", p);
            }
            catch (Exception e) { ZLog.W("guide evolve fail " + e.GetBaseException().Message); }
        }

        /// <summary>debug pump 0.25s Tick：① 首战 T1、② 空放/饥饿、③ 饥饿≥50、⑤ 奖励屏。</summary>
        public static void Tick()
        {
            try
            {
                if (!ZhijiPrefs.GuideOn) return;
                if (Silent()) return;
                int mask = ZhijiPrefs.GuideMask;
                if (mask == MaxMask) return;
                var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                var rs = rm != null ? rm.DebugOnlyGetState() : null;
                if (rs == null || rs.Players == null || rs.Players.Count == 0) return;
                var pl = rs.Players[0];
                if (pl == null || pl.Character == null || pl.Character.Id.Entry != "ZHIJI") return;
                if (Silent(pl)) return;   // t:autoslay 会话 或 该玩家 AutoPlayPending（t:auto / 失控自动出牌）
                var st = ZhijiStore.Of(pl);
                if (st == null) return;
                var cm = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                var cs = cm != null ? cm.DebugOnlyGetState() : null;
                bool inCombat = cs != null;
                if (inCombat)
                {
                    int turn = -1;
                    decimal energy = 0m;
                    try
                    {
                        if (pl.PlayerCombatState != null)
                        {
                            turn = pl.PlayerCombatState.TurnNumber;
                            energy = pl.PlayerCombatState.Energy;
                        }
                    }
                    catch { }
                    // 3.3.115 复核：①②③ 统一在「玩家回合可操作」（能量已重置/可用>0）后才触发并开始 4.5s 计时；
                    // 不在 combat setup/开场动画期间触发（否则首回合可操作时 toast 已消失）。
                    // GuideReadyTurn 记录本回合已可操作：能量花完后同回合仍可触发（如出牌产生饥饿）。
                    if (turn >= 1 && energy > 0m) st.GuideReadyTurn = turn;
                    bool operable = turn >= 1 && (energy > 0m || st.GuideReadyTurn == turn);
                    if (operable)
                    {
                        if ((mask & Turn1) == 0) { Fire(Turn1, "turn1"); mask = ZhijiPrefs.GuideMask; }
                        if ((mask & Hunger) == 0 && (st.GuideSawEmptyPlay || st.Hunger > 0)) { Fire(Hunger, st.GuideSawEmptyPlay ? "empty-play" : "hunger>0"); mask = ZhijiPrefs.GuideMask; }
                        if ((mask & Famine) == 0 && st.Hunger >= FamineThreshold) { Fire(Famine, "hunger>=50"); mask = ZhijiPrefs.GuideMask; }
                    }
                }
                if ((mask & Reward) == 0 && Visuals.RewardScreenVisible()) Fire(Reward, "reward-screen");
            }
            catch (Exception e) { ZLog.W("guide tick fail " + e.GetBaseException().Message); }
        }

        /// <summary>t:guide:reset：清空掩码与队列（仅调试；不改变 GuideOn）。</summary>
        public static void Reset(string source)
        {
            try
            {
                int old = ZhijiPrefs.GuideMask;
                ZhijiPrefs.GuideMask = 0;
                ZhijiPrefs.Save();
                try { Visuals.ClearGuideQueue(); } catch { }
                ZLog.W("guide reset oldMask=" + old + " mask=0 source=" + source);
            }
            catch (Exception e) { ZLog.W("guide reset fail " + e.GetBaseException().Message); }
        }

        public static string BitsString()
        {
            try
            {
                var sb = new System.Text.StringBuilder();
                foreach (var b in Bits) sb.Append((ZhijiPrefs.GuideMask & b) != 0 ? '1' : '0');
                return sb.ToString();
            }
            catch { return "?????"; }
        }

        /// <summary>t:guide 状态行（V2 断言/日志用）。</summary>
        public static string StatusLine()
        {
            try { ZhijiPrefs.Load(); } catch { }
            int keys = 0;
            foreach (var k in Keys) { try { if (Loc.TryGet(Table, k, out string v) && !string.IsNullOrEmpty(v)) keys++; } catch { } }
            int queue = 0;
            try { queue = Visuals.GuideQueueCount(); } catch { }
            return "on=" + (ZhijiPrefs.GuideOn ? "True" : "False")
                + " mask=" + ZhijiPrefs.GuideMask + " bits=" + BitsString() + " keys=" + keys + "/" + Keys.Length
                + " autoslay=" + Silent() + " queue=" + queue;
        }
    }
}
