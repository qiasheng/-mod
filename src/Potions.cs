using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;

namespace Zhiji
{
    /// <summary>
    /// 3.3.90（第 33 轮）：吱咿自有药水池。
    /// 此前角色一直复用 IroncladPotionPool（身份泄露 R34-07 / O-72），
    /// 本轮补 4 瓶自有药水（Common×2 / Uncommon×1 / Rare×1）并把角色出口切到本池。
    /// 3.3.105（第 46 轮）：补全收割/预判两条构筑线——回镰油（Common）与预判露（Uncommon），
    /// 池 4→6（Common×3 / Uncommon×2 / Rare×1）。
    /// 只替换角色专属池；原版 SharedPotionPool（无色药水）仍按游戏原逻辑参与掉落
    /// （PotionFactory.GetPotionOptions = 角色池 + SharedPotionPool）。
    /// </summary>
    public sealed class ZhijiPotionPool : PotionPoolModel
    {
        // 药水描述不使用能量图标；颜色名只影响 EnergyIconHelper 的前缀查找。
        public override string EnergyColorName => "zhiji";
        public override Color LabOutlineColor => new Color("B01818");

        protected override IEnumerable<PotionModel> GenerateAllPotions()
        {
            return new PotionModel[]
            {
                ModelDb.Potion<PulseDew>(),
                ModelDb.Potion<BleedFlask>(),
                ModelDb.Potion<VileBrew>(),
                ModelDb.Potion<CrimsonFeast>(),
                ModelDb.Potion<ReapOil>(),
                ModelDb.Potion<ForetellDew>()
            };
        }
    }

    /// <summary>吱咿药水公共基类：图标来自本地 art（PotionImagePrefix 重定向），悬停词条沿用卡牌机制词条。</summary>
    public abstract class ZhijiPotion : PotionModel
    {
        public abstract string IconName { get; }

        protected override IEnumerable<DynamicVar> CanonicalVars => Array.Empty<DynamicVar>();

        protected int Var(string name, int fallback)
        {
            try
            {
                var v = DynamicVars[name];
                if (v != null) return (int)v.BaseValue;
            }
            catch { }
            return fallback;
        }

        // 目标玩家：单人时就是自己；联机时若把药水丢给队友，资源类效果应落在目标玩家身上。
        protected Player TargetPlayer(Creature target)
        {
            try
            {
                if (target != null && target.Player != null) return target.Player;
            }
            catch { }
            return Owner;
        }

        public override IEnumerable<IHoverTip> ExtraHoverTips
        {
            get
            {
                var list = new List<IHoverTip>();
                try
                {
                    string raw;
                    if (Loc.TryGet("potions", Id.Entry + ".description", out raw) && !string.IsNullOrEmpty(raw))
                    {
                        foreach (var mt in Loc.MechanicTipsForPotion(Id.Entry))
                        {
                            try
                            {
                                var title = new LocString("cards", mt.TitleKey);
                                list.Add(new HoverTip(title, mt.Text, Art.Get(mt.Icon)));
                            }
                            catch (Exception e) { ZLog.W("potion hover tip fail " + mt.Term + " " + e.Message); }
                        }
                        try
                        {
                            // 原生状态直接借用游戏 HoverTipFactory（与卡牌同口径），不重复定义。
                            if (raw.Contains("力量")) list.Add(HoverTipFactory.FromPower<StrengthPower>());
                        }
                        catch { }
                    }
                }
                catch { }
                return list;
            }
        }
    }

    /// <summary>悸动滴露（Common）：获得 7 点搏动（按正常规则每 4 点转 1 饥饿，并累积替身）。</summary>
    public sealed class PulseDew : ZhijiPotion
    {
        public override string IconName => "potion_pulse_dew";
        public override PotionRarity Rarity => PotionRarity.Common;
        public override PotionUsage Usage => PotionUsage.CombatOnly;
        public override TargetType TargetType => TargetType.AnyPlayer;

        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Pulse", 7m) };

        protected override Task OnUse(PlayerChoiceContext choiceContext, Creature target)
        {
            int amt = Var("Pulse", 7);
            var pl = TargetPlayer(target);
            var st = ZhijiStore.Of(pl);
            int p0 = st.Pulse, h0 = st.Hunger, s0 = st.Stand;
            st.AddPulse(amt);
            try { ZhijiPowers.Sync(pl, choiceContext); } catch (Exception e) { ZLog.W("potion pulse sync fail " + e.Message); }
            ZLog.W("potion pulse +" + amt + " pulse " + p0 + "->" + st.Pulse + " hunger " + h0 + "->" + st.Hunger
                + " stand " + s0 + "->" + st.Stand);
            return Task.CompletedTask;
        }
    }

    /// <summary>蚀血瓶（Common）：对一名敌人施加 6 层流血（直接施加，不经过卡牌流的增伤/加倍）。</summary>
    public sealed class BleedFlask : ZhijiPotion
    {
        public override string IconName => "potion_bleed_flask";
        public override PotionRarity Rarity => PotionRarity.Common;
        public override PotionUsage Usage => PotionUsage.CombatOnly;
        public override TargetType TargetType => TargetType.AnyEnemy;

        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Bleed", 6m) };

        protected override async Task OnUse(PlayerChoiceContext choiceContext, Creature target)
        {
            int amt = Var("Bleed", 6);
            if (target == null) { ZLog.W("potion bleed no target"); return; }
            await PowerCmd.Apply<BleedPower>(choiceContext, target, amt, Owner.Creature, null, false);
            int now = 0;
            try { now = target.GetPowerAmount<BleedPower>(); } catch { }
            ZLog.W("potion bleed +" + amt + " target=" + target.Name + " now=" + now);
        }
    }

    /// <summary>卑贱血酿（Uncommon）：获得 4 层卑贱之物（10 层换取一次额外回合，每场至多 2 次）。</summary>
    public sealed class VileBrew : ZhijiPotion
    {
        public override string IconName => "potion_vile_brew";
        public override PotionRarity Rarity => PotionRarity.Uncommon;
        public override PotionUsage Usage => PotionUsage.CombatOnly;
        public override TargetType TargetType => TargetType.AnyPlayer;

        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Vile", 4m) };

        protected override async Task OnUse(PlayerChoiceContext choiceContext, Creature target)
        {
            int amt = Var("Vile", 4);
            var pl = TargetPlayer(target);
            if (pl == null || pl.Creature == null) { ZLog.W("potion vile no player"); return; }
            await PowerCmd.Apply<VileThingPower>(choiceContext, pl.Creature, amt, pl.Creature, null, false);
            int now = 0;
            try { now = pl.Creature.GetPowerAmount<VileThingPower>(); } catch { }
            ZLog.W("potion vile +" + amt + " now=" + now);
        }
    }

    /// <summary>猩红圣餐（Rare）：获得 3 层力量；若处于红神形态，再获得 8 点自助餐。</summary>
    public sealed class CrimsonFeast : ZhijiPotion
    {
        public override string IconName => "potion_crimson_feast";
        public override PotionRarity Rarity => PotionRarity.Rare;
        public override PotionUsage Usage => PotionUsage.CombatOnly;
        public override TargetType TargetType => TargetType.AnyPlayer;

        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
        {
            new DynamicVar("Strength", 3m),
            new DynamicVar("Feast", 8m)
        };

        protected override async Task OnUse(PlayerChoiceContext choiceContext, Creature target)
        {
            int str = Var("Strength", 3);
            int feast = Var("Feast", 8);
            var pl = TargetPlayer(target);
            if (pl == null || pl.Creature == null) { ZLog.W("potion crimson no player"); return; }
            var st = ZhijiStore.Of(pl);
            bool red = st.Form == ZhijiForm.RedGod;
            await PowerCmd.Apply<StrengthPower>(choiceContext, pl.Creature, str, pl.Creature, null, false);
            int f0 = st.Feast;
            if (red) st.AddFeast(feast);
            try { ZhijiPowers.Sync(pl, choiceContext); } catch (Exception e) { ZLog.W("potion crimson sync fail " + e.Message); }
            int nowStr = 0;
            try { nowStr = pl.Creature.GetPowerAmount<StrengthPower>(); } catch { }
            ZLog.W("potion crimson str +" + str + " now=" + nowStr + " red=" + red + " feast " + f0 + "->" + st.Feast);
        }
    }

    /// <summary>回镰油（Common，3.3.105）：幼年形态获得 25 点收割；红神形态改为获得 5 点自助餐（不触发收获发放）。</summary>
    public sealed class ReapOil : ZhijiPotion
    {
        public override string IconName => "potion_reap_oil";
        public override PotionRarity Rarity => PotionRarity.Common;
        public override PotionUsage Usage => PotionUsage.CombatOnly;
        public override TargetType TargetType => TargetType.AnyPlayer;

        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
        {
            new DynamicVar("Reap", 25m),
            new DynamicVar("Feast", 5m)
        };

        protected override Task OnUse(PlayerChoiceContext choiceContext, Creature target)
        {
            int reap = Var("Reap", 25);
            int feast = Var("Feast", 5);
            var pl = TargetPlayer(target);
            if (pl == null) { ZLog.W("potion reap no player"); return Task.CompletedTask; }
            var st = ZhijiStore.Of(pl);
            bool red = st.Form == ZhijiForm.RedGod;
            int r0 = st.Reap, f0 = st.Feast;
            if (red) st.AddFeast(feast);
            else st.AddReap(reap);
            try { ZhijiPowers.Sync(pl, choiceContext); } catch (Exception e) { ZLog.W("potion reap sync fail " + e.Message); }
            ZLog.W("potion reap red=" + red + " reap " + r0 + "->" + st.Reap + " feast " + f0 + "->" + st.Feast);
            return Task.CompletedTask;
        }
    }

    /// <summary>预判露（Uncommon，3.3.105）：获得 2 层【预判】（下一次受伤视为闪避成功并消耗 1 层）。</summary>
    public sealed class ForetellDew : ZhijiPotion
    {
        public override string IconName => "potion_foretell_dew";
        public override PotionRarity Rarity => PotionRarity.Uncommon;
        public override PotionUsage Usage => PotionUsage.CombatOnly;
        public override TargetType TargetType => TargetType.AnyPlayer;

        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Amt", 2m) };

        protected override async Task OnUse(PlayerChoiceContext choiceContext, Creature target)
        {
            int amt = Var("Amt", 2);
            var pl = TargetPlayer(target);
            if (pl == null || pl.Creature == null) { ZLog.W("potion foretell no player"); return; }
            await PowerCmd.Apply<ForetellPower>(choiceContext, pl.Creature, amt, pl.Creature, null, false);
            int now = 0;
            try { now = pl.Creature.GetPowerAmount<ForetellPower>(); } catch { }
            ZLog.W("potion foretell +" + amt + " now=" + now);
        }
    }
}
