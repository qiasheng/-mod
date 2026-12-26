using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;

namespace Zhiji
{
    public sealed class PulsePower : PowerModel
    {
        public override PowerType Type => PowerType.Buff;
        public override PowerStackType StackType => PowerStackType.Counter;
    }

    public sealed class HungerPower : PowerModel
    {
        public override PowerType Type => PowerType.Buff;
        public override PowerStackType StackType => PowerStackType.Counter;
    }

    public sealed class FeastPower : PowerModel
    {
        public override PowerType Type => PowerType.Buff;
        public override PowerStackType StackType => PowerStackType.Counter;
    }

    public sealed class StandPower : PowerModel
    {
        public override PowerType Type => PowerType.Buff;
        public override PowerStackType StackType => PowerStackType.Counter;
    }

    /// 饥馑反噬：显示"下回合开始会因无休止饥饿失去多少生命"（数值 = 当前层数）
    public sealed class FaminePower : PowerModel
    {
        public override PowerType Type => PowerType.Debuff;
        public override PowerStackType StackType => PowerStackType.Counter;
    }

    /// 越割越深：每层让施加的流血额外 +50%
    public sealed class BloodThirstPower : PowerModel
    {
        public override PowerType Type => PowerType.Buff;
        public override PowerStackType StackType => PowerStackType.Counter;
    }

    /// 血神共鸣（3.3.67）：每层每回合对全体敌人造成血肉最大生命 1/5 的伤害（O-37 叠层生效）
    public sealed class ResonancePower : PowerModel
    {
        public override PowerType Type => PowerType.Buff;
        public override PowerStackType StackType => PowerStackType.Counter;
    }

    /// 残渣利用（3.3.67）：血肉每次死亡时每层 +6 生命、+3 自助餐（每次死亡都触发，不再只每战一次）
    public sealed class LeftoverPower : PowerModel
    {
        public override PowerType Type => PowerType.Buff;
        public override PowerStackType StackType => PowerStackType.Counter;
    }

    /// 号令（3.3.67）：每层每回合让血肉自动攻击一次（每次最大生命 1/4）
    public sealed class CommandPower : PowerModel
    {
        public override PowerType Type => PowerType.Buff;
        public override PowerStackType StackType => PowerStackType.Counter;
    }

    public sealed class DodgeChancePower : PowerModel
    {
        public override PowerType Type => PowerType.Buff;
        public override PowerStackType StackType => PowerStackType.Counter;
    }

    /// 影返（3.3.71）：每当你闪避成功，对随机敌人造成等同于层数的伤害
    public sealed class DodgeRetortPower : PowerModel
    {
        public override PowerType Type => PowerType.Buff;
        public override PowerStackType StackType => PowerStackType.Counter;
    }

    /// 预判（3.3.84）：下一次受到伤害时视为闪避成功，并消耗 1 层。
    /// 由 LoseHpPrefix 的玩家受击路径消费（先于随机闪避判定；自伤/预览不会走到这里）。
    public sealed class ForetellPower : PowerModel
    {
        public override PowerType Type => PowerType.Buff;
        public override PowerStackType StackType => PowerStackType.Counter;
    }

    public sealed class BloodTidePower : PowerModel
    {
        public override PowerType Type => PowerType.Buff;
        public override PowerStackType StackType => PowerStackType.Counter;
    }

    public sealed class BleedInstinctPower : PowerModel
    {
        public override PowerType Type => PowerType.Buff;
        public override PowerStackType StackType => PowerStackType.Counter;
    }

    /// 饥饿律动：每回合开始获得 3 点搏动/层
    public sealed class HungerRhythmPower : PowerModel
    {
        public override PowerType Type => PowerType.Buff;
        public override PowerStackType StackType => PowerStackType.Counter;
    }

    /// 卑贱共鸣：每张卑贱卡额外 +1 层/层
    public sealed class VileResonancePower : PowerModel
    {
        public override PowerType Type => PowerType.Buff;
        public override PowerStackType StackType => PowerStackType.Counter;
    }

    /// 饥饿契约：每回合开始额外获得饥饿
    public sealed class HungerPactPower : PowerModel
    {
        public override PowerType Type => PowerType.Buff;
        public override PowerStackType StackType => PowerStackType.Counter;
    }

    /// 暴食本能：红神形态每回合开始额外获得自助餐
    public sealed class GluttonInstinctPower : PowerModel
    {
        public override PowerType Type => PowerType.Buff;
        public override PowerStackType StackType => PowerStackType.Counter;
    }

    /// 血之容器：流血上限 +X
    public sealed class BleedCapPower : PowerModel
    {
        public override PowerType Type => PowerType.Buff;
        public override PowerStackType StackType => PowerStackType.Counter;
    }

    /// 血之回响：每回合第一次施加流血时抽 1 张牌
    public sealed class BloodEchoPower : PowerModel
    {
        public override PowerType Type => PowerType.Buff;
        public override PowerStackType StackType => PowerStackType.Counter;
    }

    /// 渗血（3.3.88，O-69）：每回合开始对随机一名敌人施加等同于层数的流血
    public sealed class BleedSeepPower : PowerModel
    {
        public override PowerType Type => PowerType.Buff;
        public override PowerStackType StackType => PowerStackType.Counter;
    }

    /// 卑贱循环：每回合开始获得卑贱之物
    public sealed class VileLoopPower : PowerModel
    {
        public override PowerType Type => PowerType.Buff;
        public override PowerStackType StackType => PowerStackType.Counter;
    }

    /// 卑贱之物：叠满 10 层后自动获得一个额外回合（连动）
    public sealed class VileThingPower : PowerModel
    {
        public override PowerType Type => PowerType.Buff;
        public override PowerStackType StackType => PowerStackType.Counter;
        public const int ExtraTurnCapPerCombat = 2;   // 3.3.56：避免 VileLoop+VileResonance 无限连动

        public override bool ShouldTakeExtraTurn(Player player)
        {
            try
            {
                if (Amount >= 10)
                {
                    var st = ZhijiStore.Of(player);
                    if (st != null && st.VileExtraTurns >= ExtraTurnCapPerCombat)
                    {
                        ZLog.W("vile thing: extra turn capped (" + st.VileExtraTurns + "/" + ExtraTurnCapPerCombat + ") left=" + Amount);
                        return false;
                    }
                    SetAmount(Amount - 10);
                    if (st != null) st.VileExtraTurns++;
                    ZLog.W("vile thing: extra turn triggered (" + (st != null ? st.VileExtraTurns : -1) + "/" + ExtraTurnCapPerCombat + "), left=" + Amount);
                    // 3.3.75：真实触发时给屏幕反馈（独立 CanvasLayer 提示，4.5s 自动隐藏）；达上限分支不提示。
                    Visuals.ShowVileExtraTurn(st != null ? st.VileExtraTurns : 0, ExtraTurnCapPerCombat);
                    return true;
                }
            }
            catch (Exception e) { ZLog.W("vile thing extra fail " + e.Message); }
            return false;
        }
    }

    public sealed class CravingPower : PowerModel
    {
        public override PowerType Type => PowerType.Buff;
        public override PowerStackType StackType => PowerStackType.Counter;
    }

    /// 收割值：红神形态下打牌累积，满 100 解锁大招「收获」
    public sealed class ReapPower : PowerModel
    {
        public override PowerType Type => PowerType.Buff;
        public override PowerStackType StackType => PowerStackType.Counter;
    }

    /// 秋收（3.3.81）：幼年形态下每回合开始获得等同于层数的收割
    public sealed class AutumnHarvestPower : PowerModel
    {
        public override PowerType Type => PowerType.Buff;
        public override PowerStackType StackType => PowerStackType.Counter;
    }

    public static class ZhijiPowers
    {
        // 3.3.77（O-31 测试台）：debug `play:` 武装后，下一张吱咿牌在 Sync(ctx) 输出 cpldone 完成标记。
        public static bool TracePlay;

        public static void Sync(Player p, PlayerChoiceContext ctx = null)
        {
            if (p == null || p.Creature == null) return;
            var st = ZhijiStore.Of(p);
            ctx = ctx ?? new BlockingPlayerChoiceContext();
            Set<PulsePower>(p, ctx, st.Pulse);
            Set<HungerPower>(p, ctx, st.Hunger);
            Set<FeastPower>(p, ctx, st.Feast);
            Set<StandPower>(p, ctx, st.Stand);
            Set<CravingPower>(p, ctx, st.Craving);
            Set<ReapPower>(p, ctx, st.Reap);
            // 黄金寿衣：永久封印变身与饥饿
            try
            {
                bool shroud = false;
                try { shroud = p.Relics != null && p.Relics.Any(r => r is GoldenShroud); } catch { }
                // 3.3.61（O-14）：开饭铃改为正常的召唤遗物（+10 生命 / 基础咬击 +4），
                // 删除旧版未写入描述、也不随存档持久化的「最大生命 -25%」隐藏代价。
                if (shroud)
                {
                    if (!st.GoldShroud)
                    {
                        ZLog.W("golden shroud detected -> seal transform");
                        st.GoldShroud = true;
                        st.Form = ZhijiForm.Normal;
                        st.Hunger = 0; st.Craving = 0;
                        try { Visuals.SetOverlayForm(false); ZLog.W("shroud: refresh gold overlay"); } catch { }
                    }
                    else if (st.Form != ZhijiForm.Normal || st.PendingRevert)
                    {
                        st.Form = ZhijiForm.Normal;
                        st.PendingRevert = false;
                        try { Visuals.SetOverlayForm(false); ZLog.W("shroud enforce normal form"); } catch { }
                    }
                }
                else if (st.GoldShroud)
                {
                    st.GoldShroud = false;
                    try { Visuals.SetOverlayForm(false); } catch { }
                }
            }
            catch { }
            // 饥馑反噬：幼年形态下，按当前饥饿预告下回合开始会掉的血
            try
            {
                int loss = 0;
                if (!st.GoldShroud && st.Form == ZhijiForm.Normal && st.Hunger > 0 && p.Creature != null)
                {
                    // 3.3.55：与 ZhijiHooks.OnPlayerTurnStart 的实际结算保持一致（系数 0.06 / 有召唤物减半 / 封顶 8%）
                    // 3.3.109：饥约 2 级 7%，共用 ZhijiContract.SelfK。
                    int maxHp = (int)p.Creature.MaxHp;
                    bool hasPet = p.Osty != null && !p.Osty.IsDead && p.Osty.CurrentHp > 0;
                    double selfK = ZhijiContract.SelfK(ZhijiContract.LevelOf(p), hasPet);
                    loss = (int)System.Math.Ceiling(maxHp * (st.Hunger / 100.0) * selfK);
                    int capLoss = (int)System.Math.Ceiling(maxHp * 0.08);
                    if (loss > capLoss) loss = capLoss;
                }
                SetOrClear<FaminePower>(p, ctx, loss);
                if (loss > 0) ZLog.W("famine preview loss=" + loss);
            }
            catch (Exception eF) { ZLog.W("famine sync fail " + eF.Message); }
            try
            {
                ZLog.W("sync pulse=" + p.Creature.GetPowerAmount<PulsePower>()
                    + " hunger=" + p.Creature.GetPowerAmount<HungerPower>()
                    + " feast=" + p.Creature.GetPowerAmount<FeastPower>()
                    + " stand=" + p.Creature.GetPowerAmount<StandPower>());
            }
            catch (Exception e) { ZLog.W("sync log fail " + e.Message); }
            TryGrantEndCard(p, st);
            // 不再在 Sync 里扫描/移除牌堆（会造成残影与结算死锁）
        }

        // 饥饿满 100 时，本场战斗发放一张「童年的终结」（每场一次）
        static void TryGrantEndCard(Player p, ZhijiState st)
        {
            try
            {
                if (st.GoldShroud || st.Hunger < 100 || !st.EndCardAllowed) return;
                if (st.Form != ZhijiForm.Normal) return;      // 红神形态不发（避免红神手里出现幼年卡）
                // 任何牌堆里还有就不发（离开手牌会被移出这一局，所以这里通常查不到）
                // 手牌满 10 时不发，等有空位再发，避免"发出来就被挤掉"
                try
                {
                    int handCount = 0;
                    try { var hH = MegaCrit.Sts2.Core.Entities.Cards.CardPile.Get(MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand, p); handCount = hH != null ? hH.Cards.Count : 0; } catch { }
                    if (handCount >= 10) { ZLog.W("hunger 100 but hand full -> wait"); return; }
                    var piles = new[] { MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand, MegaCrit.Sts2.Core.Entities.Cards.PileType.Draw, MegaCrit.Sts2.Core.Entities.Cards.PileType.Discard, MegaCrit.Sts2.Core.Entities.Cards.PileType.Exhaust };
                    foreach (var pt in piles)
                    {
                        var pl = MegaCrit.Sts2.Core.Entities.Cards.CardPile.Get(pt, p);
                        if (pl == null || pl.Cards == null) continue;
                        foreach (var c in pl.Cards)
                            if (c is ChildhoodEnd)
                            {
                                if (pt == MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand) { st.GotEndCard = true; return; }
                                // 上一次变身消耗后残留的卡：直接拿回手牌，而不是再发一张
                                _ = MegaCrit.Sts2.Core.Commands.CardPileCmd.Add(c,
                                    MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand,
                                    MegaCrit.Sts2.Core.Entities.Cards.CardPilePosition.Top, null, false);
                                st.GotEndCard = true;
                                ZLog.W("childhood end re-granted from " + pt);
                                return;
                            }
                    }
                }
                catch { }
                // 每场战斗一次
                st.GotEndCard = true;
                st.EndCardAllowed = false;   // 本次饥饿周期已用掉，必须回落并重新攒满才会再给
                var state = p.Creature != null ? p.Creature.CombatState as MegaCrit.Sts2.Core.Combat.CombatState : null;
                if (state == null) return;
                var inst = state.CreateCard(MegaCrit.Sts2.Core.Models.ModelDb.Card<ChildhoodEnd>(), p);
                var t = MegaCrit.Sts2.Core.Commands.CardPileCmd.Add(inst, MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand,
                    MegaCrit.Sts2.Core.Entities.Cards.CardPilePosition.Top, null, false);
                _ = t.ContinueWith(x => ZLog.W("childhood end granted ok=" + (x.Status == System.Threading.Tasks.TaskStatus.RanToCompletion)));
                ZLog.W("hunger 100 -> granted 童年的终结 (once per combat)");
            }
            catch (Exception e) { ZLog.W("grant end card fail " + e.Message); }
        }

        static void SetOrClear<T>(Player p, PlayerChoiceContext ctx, int value) where T : PowerModel
        {
            try
            {
                var cur = p.Creature.GetPower<T>();
                if (value > 0) { Set<T>(p, ctx, value); return; }
                if (cur != null) _ = PowerCmd.Remove<T>(p.Creature);
            }
            catch (Exception e) { ZLog.W("power clear fail " + typeof(T).Name + " " + e.Message); }
        }

        static void Set<T>(Player p, PlayerChoiceContext ctx, int value) where T : PowerModel
        {
            try
            {
                var cur = p.Creature.GetPower<T>();
                if (cur == null)
                {
                    if (value <= 0) return;
                    _ = PowerCmd.Apply<T>(ctx, p.Creature, (decimal)value, p.Creature, null, true);
                }
                else if (value > 0)
                {
                    var m = typeof(PowerModel).GetMethod("SetAmount", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                    if (m != null)
                    {
                        if (m.GetParameters().Length == 2) m.Invoke(cur, new object[] { value, true });
                        else m.Invoke(cur, new object[] { value });
                    }
                    else ZLog.W("SetAmount not found");
                }
                else if (cur != null)
                {
                    // 3.3.81：镜像力量（搏动/饥饿/自助餐/替身/迫切/收割）在状态归零时需要移除。
                    // 旧实现只在 value>0 时写 SetAmount，资源被消耗/转化为 0 后力量栏仍显示旧层数
                    // （V2 实测：state pulse=0 而 PULSE_POWER=3；HUD 读状态是对的，力量图标是错的）。
                    _ = PowerCmd.Remove<T>(p.Creature);
                }
                try { Visuals.RefreshHandValues(); } catch { }
            }
            catch (Exception e) { ZLog.W("power sync fail " + typeof(T).Name + " " + e.Message); }
        }
    }
}

namespace Zhiji
{
    /// 流血：回合开始失去等同层数的生命
    public sealed class BleedPower : PowerModel
    {
        public override PowerType Type => PowerType.Debuff;
        public override PowerStackType StackType => PowerStackType.Counter;
    }
}
