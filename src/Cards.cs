using System;
using System.Reflection;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;

namespace Zhiji
{
    public abstract class ZhijiCard : CardModel
    {
        protected ZhijiCard(int cost, CardType type, CardRarity rarity, TargetType target, bool showInLibrary = true)
            : base(cost, type, rarity, target, showInLibrary) { }

        public virtual bool RedGod => false;
        public virtual bool DotStyle => false;   // DOT 流卡牌（饭馆换牌后保留）

        // 升级状态：优先读引擎的 Upgraded 属性，取不到再用本地标记
        bool _up;
        protected bool Up
        {
            get
            {
                try
                {
                    var pi = typeof(CardModel).GetProperty("Upgraded",
                        System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                    if (pi != null && pi.PropertyType == typeof(bool)) return (bool)pi.GetValue(this);
                }
                catch { }
                return _up;
            }
        }
        protected override System.Collections.Generic.IEnumerable<MegaCrit.Sts2.Core.HoverTips.IHoverTip> ExtraHoverTips
        {
            get
            {
                var list = new System.Collections.Generic.List<MegaCrit.Sts2.Core.HoverTips.IHoverTip>();
                try { var b = base.ExtraHoverTips; if (b != null) foreach (var x in b) list.Add(x); } catch { }
                try
                {
                    // 3.3.87（O-70）：机制定义不再以一条「机制说明」把整张卡的关键词堆在一起；
                    // 卡面只留规则与数值，每个关键词各自生成一条独立 HoverTip（标题=关键词）。
                    // 定义数据仍由 Loc.MechanicTips 统一维护；原生状态（易伤/虚弱/力量）直接借用
                    // 游戏的 HoverTipFactory.FromPower，不在 mod 里重复定义。
                    string raw;
                    if (Loc.TryGet("cards", Id.Entry + ".description", out raw) && !string.IsNullOrEmpty(raw))
                    {
                        foreach (var mt in Loc.MechanicTipsForCard(Id.Entry))
                        {
                            try
                            {
                                var title = new MegaCrit.Sts2.Core.Localization.LocString("cards", mt.TitleKey);
                                list.Add(new MegaCrit.Sts2.Core.HoverTips.HoverTip(title, mt.Text, Art.Get(mt.Icon)));
                            }
                            catch (Exception e) { ZLog.W("hover tip fail " + mt.Term + " " + e.Message); }
                        }
                        try
                        {
                            if (raw.Contains("易伤")) list.Add(MegaCrit.Sts2.Core.HoverTips.HoverTipFactory.FromPower<MegaCrit.Sts2.Core.Models.Powers.VulnerablePower>());
                            if (raw.Contains("虚弱")) list.Add(MegaCrit.Sts2.Core.HoverTips.HoverTipFactory.FromPower<MegaCrit.Sts2.Core.Models.Powers.WeakPower>());
                            if (raw.Contains("力量")) list.Add(MegaCrit.Sts2.Core.HoverTips.HoverTipFactory.FromPower<MegaCrit.Sts2.Core.Models.Powers.StrengthPower>());
                        }
                        catch (Exception eP) { ZLog.W("hover tip native fail " + Id.Entry + " " + eP.Message); }
                    }
                }
                catch { }
                return list;
            }
        }

        protected override void OnUpgrade()
        {
            _up = true;
            bool bumped = false;
            try
            {
                foreach (var v in DynamicVars.Values)
                {
                    if (v is DamageVar) { v.UpgradeValueBy(BonusFor(v.BaseValue, 0.35m)); bumped = true; }
                    else if (v is BlockVar) { v.UpgradeValueBy(BonusFor(v.BaseValue, 0.30m)); bumped = true; }
                }
            }
            catch (Exception e) { ZLog.W("upgrade bump fail " + e.Message); }
            // 3.3.55：自定义数值只由 OnCustomUpgrade 调整一次。
            // 旧实现对每个非伤害/格挡变量先用 +25% 自动加一次，再执行 OnCustomUpgrade，
            // 导致升级收益翻倍（例：割喉流血 4→7，设计与文档为 4→6；引爆倍率 1.5→3.0；
            // 越割越深 +50%→+113%；血债每5层加成还顺带把 Per 从5升到6）。
            // 现在只统计 OnCustomUpgrade 是否真的改了某个数值；没改且无伤害/格挡成长才降费。
            bool customChanged = false;
            try
            {
                var before = new Dictionary<string, decimal>();
                foreach (var key in DynamicVars.Keys)
                {
                    try { before[key] = DynamicVars[key].BaseValue; } catch { }
                }
                OnCustomUpgrade();
                foreach (var key in DynamicVars.Keys)
                {
                    try
                    {
                        decimal old;
                        if (!before.TryGetValue(key, out old) || old != DynamicVars[key].BaseValue) { customChanged = true; break; }
                    }
                    catch { }
                }
            }
            catch (Exception e2) { ZLog.W("custom upgrade fail " + e2.Message); }
            // 没有任何数值可加：降 1 费（最低 0）
            // 旧实现靠反射找 BaseValue/SetBaseValue，两个都不存在时静默失败（done=False，升级等于没升）。
            // CardEnergyCost 提供了正规入口：UpgradeBy(减量) + FinalizeUpgrade()。
            if (!bumped && !customChanged)
            {
                var ec = EnergyCost;
                bool done = false;
                if (ec != null)
                {
                    try
                    {
                        int before = ec.GetResolved();
                        if (before > 0)
                        {
                            ec.UpgradeBy(-1);
                            try { ec.FinalizeUpgrade(); } catch { }
                            done = ec.GetResolved() < before;
                        }
                        else { done = true; }   // 0 费卡：无需降费
                    }
                    catch (Exception e3) { ZLog.W("upgrade cost api fail " + Id.Entry + " " + e3.Message); }
                }
                if (!done)
                {
                    // 兜底：老的反射路径（某些自定义费用模型可能只暴露 BaseValue）
                    try
                    {
                        var tEc = ec != null ? ec.GetType() : null;
                        var piBase = tEc != null ? tEc.GetProperty("BaseValue", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) : null;
                        if (piBase != null && piBase.CanWrite)
                        {
                            int cur = Convert.ToInt32(piBase.GetValue(ec));
                            piBase.SetValue(ec, Math.Max(0, cur - 1));
                            done = true;
                        }
                    }
                    catch { }
                }
                ZLog.W("upgrade fallback cost reduce done=" + done + " card=" + Id.Entry + " cost=" + (ec != null ? ec.GetResolved().ToString() : "-"));
            }
        }

        // 子类可在这里调整自定义数值（流血层数、上限等），保证描述里的数字也跟着变
        protected virtual void OnCustomUpgrade() { }

        static decimal BonusFor(decimal baseValue, decimal ratio)
        {
            var raw = System.Math.Round(baseValue * ratio, System.MidpointRounding.AwayFromZero);
            if (raw < 1m) raw = 1m;
            return raw;
        }

        /// 读动态变量（升级后会变），取不到用兜底值
        protected int DV(string name, int fallback)
        {
            try
            {
                var v = DynamicVars[name];
                if (v != null) return (int)v.BaseValue;
            }
            catch { }
            return fallback;
        }

        protected ZhijiState St => ZhijiStore.Of(Owner);

        // “空放/对自己打出”：无目标，或目标就是自己（拖到空白处或自己身上）。
        // 3.3.55：此前只有 play.Target == null 算空放，拖到自己身上会进入攻击分支。
        protected bool IsSelfPlay(CardPlay play)
        {
            try
            {
                if (play == null || play.Target == null) return true;
                return Owner != null && Owner.Creature != null && ReferenceEquals(play.Target, Owner.Creature);
            }
            catch { return play == null || play.Target == null; }
        }

        /// 形态计数：有目标=进攻，无目标（空放/自身）=防守
        // 流血层数上限统一入口：无遗物 10 / 黄金寿衣 70 / 血肉砧板 90
        // 流血不再限制层数（用户建议：限制回复而不是限制流血）
        protected static int BleedCapValue(bool shroud, bool board) => 999;

        // 3.3.95（红队 P1 #5）：基础牌【打击】【防御】只计攻防、不发空放奖励（emptyPlayReward=false）。
        // 旧实现完全不调用 CountUse，导致「打出攻击牌攻+1 / 防守牌守+1」的词条对 3+3 张基础牌不成立。
        protected void CountUse(CardPlay play, bool emptyPlayReward = true)
        {
            try
            {
                if (play == null) return;
                // 3.3.42 诊断：确认 Self 类卡的 play.Target 是否为空（W3 判定条件依赖这一点）
                try { ZLog.W("countuse id=" + Id.Entry + " target=" + (play.Target != null ? play.Target.Name : "null")); } catch { }
                if (RedGod) return;                       // 红神牌不计形态计数
                // 3.3.50（W3）：用 TargetType 区分攻/守——群体攻击(AllEnemies)的 play.Target 也是 null。
                // 3.3.55：但双用牌（AnyEnemy）空放/拖到自己时也是自己打出，必须算防守；
                // 规则：Self/AnyPlayer/AllAllies 恒为守；其余只有“空放/自己”且不是 AllEnemies 才算守。
                bool isDef = false;
                try
                {
                    var tt = TargetType;
                    isDef = tt == MegaCrit.Sts2.Core.Entities.Cards.TargetType.Self
                         || tt == MegaCrit.Sts2.Core.Entities.Cards.TargetType.AnyPlayer
                         || tt == MegaCrit.Sts2.Core.Entities.Cards.TargetType.AllAllies
                         || (IsSelfPlay(play) && tt != MegaCrit.Sts2.Core.Entities.Cards.TargetType.AllEnemies);
                }
                catch { isDef = play.Target == null; }
                if (isDef)
                {
                    St.DefCount++;
                    if (emptyPlayReward)
                    {
                        // 3.3.115（P0）：首次空放/对自己打出（emptyPlayReward=true 的牌）→ 引导 ② 触发标记。
                        // 基础牌（emptyPlayReward=false）仍计防守（DefCount++），但不触发 ②（只无空放额外奖励）。
                        try { St.GuideSawEmptyPlay = true; } catch { }
                        // 3.3.98（A-P1 #4 / 复核）：空放奖励改为 1+费用 格挡；仅费用>0 时 +1 搏动，
                        // 0 费只给 1 格挡。旧 3+2×费用 挡 + 固定 1 搏动 与自打牌叠加后让 0/1 费牌超模。
                        try
                        {
                            int cost = 0;
                            try { cost = EnergyCost != null ? EnergyCost.GetResolved() : 0; } catch { }
                            int blk = 1 + cost;
                            if (Owner != null && Owner.Creature != null)
                            {
                                _ = MegaCrit.Sts2.Core.Commands.CreatureCmd.GainBlock(Owner.Creature, blk,
                                    MegaCrit.Sts2.Core.ValueProps.ValueProp.Move, play, false);
                                if (cost > 0) St.AddPulse(1);
                                ZLog.W("self play: " + Id.Entry + " cost=" + cost + " block+" + blk + " pulse+" + (cost > 0 ? 1 : 0));
                            }
                        }
                        catch (Exception eSP) { ZLog.W("self play bonus fail " + eSP.Message); }
                    }
                    else
                    {
                        ZLog.W("count only: " + Id.Entry + " def+1 (no empty-play reward)");
                    }
                }
                else St.AtkCount++;
            }
            catch { }
        }

        protected float RollDice(out int value)
        {
            string label;
            return Dice.Roll(St.Pulse, out value, out label);
        }

        protected async Task Hit(PlayerChoiceContext ctx, CardPlay play, Creature target, int dmg, string fx)
        {
            await DamageCmd.Attack(dmg).FromCard(this, play).Targeting(target).WithHitFx(fx).Execute(ctx);
            // 血潮（能力）：每次攻击附加等同伤害的流血
            try
            {
                int tide = Owner != null && Owner.Creature != null ? Owner.Creature.GetPowerAmount<BloodTidePower>() : 0;
                if (tide > 0 && target != null && !target.IsDead)
                {
                    await ApplyBleed(ctx, target, dmg * tide);
                    ZLog.W("blood tide +" + (dmg * tide) + " bleed");
                }
            }
            catch { }
            // 失控形态：击杀敌人回复 8 点生命（血线蹦迪）
            try
            {
                if (target != null && target.IsDead && Owner != null && Owner.Relics != null)
                {
                    bool unbound = false;
                    foreach (var r in Owner.Relics) if (r is UnboundHeart) { unbound = true; break; }
                    if (unbound)
                    {
                        await CreatureCmd.Heal(Owner.Creature, 8, true);
                        ZLog.W("unbound kill heal +8");
                    }
                }
            }
            catch { }
        }

        protected void GainReap(int n)
        {
            int before = St.Reap;
            St.Reap = System.Math.Min(100, System.Math.Max(0, St.Reap + n));
            ZLog.W("reap=" + St.Reap);
            // 3.3.55：幼年卡「丰收仪典」也应累积收割值（供收割之镰/丰收祭使用）；
            // 只有红神形态下满 100 才发放大招「收获」。
            if (St.Form == ZhijiForm.RedGod && St.Reap >= 100)
            {
                bool hasHarvest = false;
                try
                {
                    var hp = CardPile.Get(PileType.Hand, Owner);
                    if (hp != null)
                        foreach (var c in hp.Cards)
                            if (c != null && c.Id.Entry == "HARVEST") { hasHarvest = true; break; }
                }
                catch { }
                if (hasHarvest)
                {
                    ZLog.W("harvest already in hand");
                }
                else
                {
                    // 收割满了：把大招「收获」加入手牌
                    try
                    {
                        var state = Owner.Creature != null ? Owner.Creature.CombatState as MegaCrit.Sts2.Core.Combat.CombatState : null;
                        if (state != null)
                        {
                            var inst = state.CreateCard(ModelDb.Card<Harvest>(), Owner);
                            _ = CardPileCmd.Add(inst, PileType.Hand, CardPilePosition.Top, null, false);
                            ZLog.W("reap full -> harvest added to hand");
                        }
                    }
                    catch (Exception e) { ZLog.W("grant harvest fail " + e.Message); }
                }
            }
            Sync(null);
        }

        // 每 1 点自助餐 = 1 伤害（无血色舞台时单次最多烧 8 点；有血色舞台无上限且每点 +1），迫切饥饿每 4 层 +1；支持透支 3 点
        protected int FeastBonus()
        {
            if (!RedGod) return 0;
            int per = 1;                       // 基础倍率大砍：3 -> 1
            bool stage = Owner != null && Owner.Relics != null && Owner.Relics.Any(r => r is CrimsonStage);
            if (stage) per += 1;
            per += St.Craving / 4;             // 平衡：迫切饥饿每 4 层 +1
            int spend = System.Math.Min(St.Feast, stage ? int.MaxValue : 8);   // 血色舞台：自助餐消耗无上限
            if (spend > 0) St.Feast -= spend;
            else St.Feast = 0;
            if (spend <= 0)
            {
                spend = 3;                  // 透支 3 点
                St.Debt += 3;
                ZLog.W("feast overdraft 3 -> debt=" + St.Debt);
            }
            int bonus = spend * per;
            ZLog.W("feast bonus=" + bonus + " (spend=" + spend + " per=" + per + " craving=" + St.Craving + ")");
            return bonus;
        }

        // 伤害修正：迫切饥饿 + 血肉溃烂（每15层流血 +25%）
        protected int ScaleDamage(int dmg, Creature target)
        {
            int d = dmg;
            if (!RedGod) return d;
            if (target != null)
            {
                int bleed = target.GetPowerAmount<BleedPower>();
                int stacks = bleed / 15;
                if (stacks > 0) d = (int)(d * (1f + 0.25f * stacks));
            }
            return d;
        }

        // 施加流血：红神 +50%；黄金寿衣（DOT 流）再 +50% 且上限提高到 99；否则上限 10
        protected async Task ApplyBleed(PlayerChoiceContext ctx, Creature target, int amount)
        {
            int amt = amount;
            if (RedGod) amt = (int)(amt * 1.5f);
            bool shroud = St.GoldShroud;
            bool board = false;
            try
            {
                if (Owner != null && Owner.Relics != null)
                {
                    if (!shroud) shroud = Owner.Relics.Any(r => r is GoldenShroud);
                    board = Owner.Relics.Any(r => r is BleedBoard);
                }
            }
            catch { }
            if (shroud) amt = (int)System.Math.Ceiling(amt * 1.5f);
            int thirst = 0;
            try { thirst = Owner != null ? Owner.Creature.GetPowerAmount<BloodThirstPower>() : 0; } catch { }
            if (thirst > 0) amt = (int)System.Math.Ceiling(amt * (1f + 0.5f * thirst));
            if (board) amt += 2;
            int cur = 0;
            try { cur = target.GetPowerAmount<BleedPower>(); } catch { }
            // 血之回响（能力牌）：每回合首次施加流血抽 1
            try
            {
                if (Owner != null && Owner.Creature != null && Owner.Creature.GetPowerAmount<BloodEchoPower>() > 0)
                {
                    int turnE = -1;
                    try { turnE = Owner.PlayerCombatState != null ? Owner.PlayerCombatState.TurnNumber : -1; } catch { }
                    var stE = ZhijiStore.Of(Owner);
                    if (stE.BleedEchoTurn != turnE)
                    {
                        stE.BleedEchoTurn = turnE;
                        _ = CardPileCmd.Draw(ctx, 1m, Owner);
                        ZLog.W("blood echo draw 1 (turn " + turnE + ")");
                    }
                }
            }
            catch { }
            // 血之本能（能力牌）：按层数提高施加量
            try
            {
                int inst = Owner != null && Owner.Creature != null ? Owner.Creature.GetPowerAmount<BleedInstinctPower>() : 0;
                if (inst > 0) amt += inst;
            }
            catch { }
            // 血之漏斗：每回合第一张施加流血的牌额外 +1
            try
            {
                if (Owner != null && Owner.Relics != null && Owner.Relics.Any(r => r is BloodFunnel))
                {
                    int turn = -1;
                    try { turn = Owner.PlayerCombatState != null ? Owner.PlayerCombatState.TurnNumber : -1; } catch { }
                    var stF = ZhijiStore.Of(Owner);
                    if (stF.FunnelTurn != turn) { stF.FunnelTurn = turn; amt += 1; ZLog.W("blood funnel +1 (turn " + turn + ")"); }
                }
            }
            catch { }
            // 血契之钉：每场战斗第一次施加流血额外 +2
            try
            {
                if (Owner != null && Owner.Relics != null && Owner.Relics.Any(r => r is BloodNail) && !ZhijiStore.Once(Owner, "blood_nail"))
                {
                    amt += 2;
                    ZLog.W("blood nail +2 first bleed");
                }
            }
            catch { }
            // 3.3.56：血之容器改为「每次施加流血额外 +X 层」（BleedCapPower 层数 = 追加层数）。
            // 流血仍无实际上限（上限 999 仅作溢出保护），与用户「不限制流血、限制回复」的决定一致。
            try
            {
                int vesselAdd = Owner != null && Owner.Creature != null ? Owner.Creature.GetPowerAmount<BleedCapPower>() : 0;
                if (vesselAdd > 0) amt += vesselAdd;
            }
            catch { }
            int cap = BleedCapValue(shroud, board);
            if (cur > cap)
            {
                // 外部来源（调试/其它效果）超过上限时，先削回上限
                try { _ = PowerCmd.Apply<BleedPower>(ctx, target, -(cur - cap), Owner.Creature, this, true); } catch { }
                cur = cap;
                ZLog.W("bleed trimmed to " + cap);
            }
            int add = System.Math.Min(amt, System.Math.Max(0, cap - cur));
            if (add <= 0) { ZLog.W("bleed capped at " + cur); return; }
            await PowerCmd.Apply<BleedPower>(ctx, target, add, Owner.Creature, this, false);
            try { ZLog.W("bleed applied +" + add + " target=" + (target != null ? target.Name : "null") + " now=" + (target != null ? target.GetPowerAmount<BleedPower>() : -1)); } catch { }
        }

        // 3.3.67（O-39）：血肉最大生命成长上限（普通 60 / 眷属 80）。
        // 直接成长牌（喂食/巨化/加餐/增殖）走这里，避免绕过上限；治疗按传入值照常结算。
        protected int GrowOstyMaxHp(int add, int heal) => ZhijiStore.GrowOstyMaxHp(Owner, add, heal);

        // 用原版召唤系统召唤 Osty（抄骨妹），返回召唤后的血量
        // 3.3.67：血肉存活时的“召唤”仍然叠加最大生命，但受 OstyMaxHpCap 钳制；
        // 已到上限则不再召唤/成长，也不收 2 点生命代价（避免空放掉血）。
        protected async Task<int> SummonOsty(PlayerChoiceContext ctx, int hp)
        {
            try
            {
                // 3.3.25：统一为单一召唤物「血肉」；拿到红神之心后升级成「眷属」
                bool asc = ZhijiStore.HasRedGodHeart(Owner);
                // 3.3.61：开饭铃回到遗物池，召唤时生命上限额外 +10（与描述一致）；先加再套眷属 60 上限，保持卡面口径
                int bellBonus = ZhijiStore.DinnerBellBonus(Owner);
                if (bellBonus > 0) hp += bellBonus;
                if (asc) { hp = System.Math.Min(60, hp + hp / 2); }
                // 3.3.63（R9-02）：红神之心的首次进化 +10 也是一次性成长。
                // 旧实现只在回合开始给“已存在的 Osty”+10，异步召唤（引擎召唤）时 Osty 尚未落地会丢掉这 +10。
                // 现在把尚未领取的 +10 直接并入召唤生命，并在此后标记已领取。
                bool growVassal = asc && !ZhijiRun.Has(Owner, ZhijiRun.VassalGrown);
                if (growVassal) hp += 10;
                var hadOsty = OstyAlive;
                if (hadOsty)
                {
                    // 3.3.67（O-39）：存活时召唤 = 最大生命成长；超过上限的部分无效，已满则不扣血。
                    int cap = ZhijiStore.OstyMaxHpCap(Owner);
                    int room = System.Math.Max(0, cap - (int)Owner.Osty.MaxHp);
                    int grow = System.Math.Min(hp, room);
                    if (grow <= 0)
                    {
                        ZLog.W("osty at cap " + Owner.Osty.MaxHp + "/" + cap + ", summon growth blocked");
                        return (int)Owner.Osty.CurrentHp;
                    }
                    await MegaCrit.Sts2.Core.Commands.OstyCmd.Summon(ctx, Owner, grow, this);
                    if (asc) ZLog.W("osty ascended (眷属) grow=" + grow);
                    if (growVassal && grow >= hp)
                    {
                        ZhijiRun.Set(Owner, ZhijiRun.VassalGrown);
                        ZLog.W("vassal grow +10 baked into summon");
                    }
                    int curG = Owner.Osty != null ? (int)Owner.Osty.CurrentHp : -1;
                    ZLog.W("osty grow hp=" + grow + " (requested " + hp + ", cap " + cap + ") -> " + curG);
                    // 3.3.103（C13 一致性）：血肉已在场时只是叠加最大生命，不再重复收 2 点召唤代价
                    // （与喂食/巨化/加餐等直接成长路径一致）；代价只在真正召唤（不在场）时收取。
                    return curG;
                }
                await MegaCrit.Sts2.Core.Commands.OstyCmd.Summon(ctx, Owner, hp, this);
                if (asc) ZLog.W("osty ascended (眷属) hp=" + hp);
                if (growVassal)
                {
                    ZhijiRun.Set(Owner, ZhijiRun.VassalGrown);
                    ZLog.W("vassal grow +10 baked into summon");
                }
                int cur = Owner.Osty != null ? (int)Owner.Osty.CurrentHp : -1;
                ZLog.W("osty summon hp=" + hp + " -> " + cur);
                ChargeOstySummonCost();
                return cur;
            }
            catch (Exception e) { ZLog.W("osty summon fail " + e.GetBaseException().Message); }
            return -1;
        }

        // 3.3.67：抽出召唤的 2 点生命代价（BypassStand，不被替身/闪避吸收）。
        void ChargeOstySummonCost()
        {
            try
            {
                // 3.3.61（O-14）：召唤代价 2 点生命不可被戏服替身闪避/吸收（与旧 SummonMinion 一致）
                try
                {
                    ZhijiPatcher.BypassStand = true;
                    Owner.Creature.LoseHpInternal(2);
                }
                finally { ZhijiPatcher.BypassStand = false; }
                ZLog.W("tear flesh -2 (osty)");
            }
            catch { }
        }

        protected bool OstyAlive => Owner != null && Owner.Osty != null && !Owner.Osty.IsDead && Owner.Osty.CurrentHp > 0;

        // 卑贱之物叠层：受「卑贱怀表」影响，每回合第一张额外 +1
        protected async Task ApplyVile(PlayerChoiceContext ctx, int amt)
        {
            try
            {
                if (Owner != null && Owner.Relics != null && Owner.Relics.Any(r => r is VileWatch))
                {
                    int turn = -1;
                    try { turn = Owner.PlayerCombatState != null ? Owner.PlayerCombatState.TurnNumber : -1; } catch { }
                    var stV = ZhijiStore.Of(Owner);
                    if (stV.VileWatchTurn != turn) { stV.VileWatchTurn = turn; amt += 1; ZLog.W("vile watch +1 (turn " + turn + ")"); }
                }
            }
            catch { }
            // 卑贱共鸣（能力牌）：每张卑贱卡额外叠层
            try
            {
                int res = Owner != null && Owner.Creature != null ? Owner.Creature.GetPowerAmount<VileResonancePower>() : 0;
                if (res > 0) amt += res;
            }
            catch { }
            // 卑贱王冠兜底：本场第一次叠层 +2（不依赖回合开始钩子）
            try
            {
                if (Owner != null && Owner.Relics != null && Owner.Relics.Any(r => r is VileCrown))
                {
                    var stC = ZhijiStore.Of(Owner);
                    if (!stC.VileCrownApplied) { stC.VileCrownApplied = true; amt += 2; ZLog.W("vile crown +2 (first stack)"); }
                }
            }
            catch { }
            await MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<VileThingPower>(ctx, Owner.Creature, amt, Owner.Creature, this, false);
        }

        // 击杀结算：红神形态保留 5 点自助餐
        protected void OnKillBonus(Creature target)
        {
            if (target == null || target.CurrentHp > 0) return;
            if (RedGod) { St.Feast += 2; ZLog.W("kill bonus +2 feast"); }
        }

        protected void Sync(PlayerChoiceContext ctx)
        {
            // 3.3.77（O-31 测试台）：debug `play:` 武装 TracePlay 后，在本张牌 OnPlay 末尾的
            // Sync(ctx)（ctx 非空）落一行 cpldone；GainReap 的 Sync(null) 与钩子直调不触发。
            if (ctx != null && ZhijiPowers.TracePlay)
            {
                ZhijiPowers.TracePlay = false;
                try
                {
                    ZLog.W("cpldone " + Id.Entry + " pulse=" + St.Pulse + " hunger=" + St.Hunger
                        + " feast=" + St.Feast + " stand=" + St.Stand + " reap=" + St.Reap
                        + " debt=" + St.Debt + " atk=" + St.AtkCount + " def=" + St.DefCount
                        + " block=" + (Owner != null && Owner.Creature != null ? Owner.Creature.Block.ToString() : "-"));
                }
                catch (Exception eCp) { ZLog.W("cpldone fail " + eCp.Message); }
            }
            ZhijiPowers.Sync(Owner, ctx);
        }
    }

    /// <summary>
    /// 吱咿自有基础打击（3.3.86）：Basic 稀有度 + Strike 标签，进 ZhijiCardPool 与初始牌组。
    /// 原因：v0.115.0 的 LargeCapsule.GetStrikeForCharacter 会在角色卡池里
    /// `AllCards.First(c => c.Rarity == CardRarity.Basic && c.Tags.Contains(CardTag.Strike))`；
    /// 旧实现初始牌组用铁甲 Strike/Defend 且它们不在本卡池，绕过 mod 前缀的路径会抛
    /// "Sequence contains no matching element"，让先古事件/巨大扭蛋的 await 永不完成。
    /// 数值与铁甲基础牌一致（1 费 6 伤，升级 +3）。
    /// 3.3.95（红队 P1 #5）：调用 CountUse(play, false) 只计攻防，不发空放奖励；
    /// 与「攻防计数」词条（含基础牌）一致，同时不引入空放格挡/搏动收益。
    /// </summary>
    public sealed class ZhijiStrike : ZhijiCard
    {
        public ZhijiStrike() : base(1, CardType.Attack, CardRarity.Basic, TargetType.AnyEnemy) { }
        protected override HashSet<CardTag> CanonicalTags => new HashSet<CardTag> { CardTag.Strike };
        protected override IEnumerable<DynamicVar> CanonicalVars => new[] { new DamageVar(6m, ValueProp.Move) };
        protected override void OnUpgrade()
        {
            try { if (DynamicVars.ContainsKey("Damage")) DynamicVars["Damage"].UpgradeValueBy(3m); } catch { }
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play, false);
            await Hit(ctx, play, play.Target, DV("Damage", 6), "vfx/vfx_attack_slash");
            Sync(ctx);
        }
    }

    /// <summary>
    /// 吱咿自有基础防御（3.3.86）：Basic 稀有度 + Defend 标签，进 ZhijiCardPool 与初始牌组。
    /// 与 ZhijiStrike 同一原因（LargeCapsule.GetDefendForCharacter 的 .First 假设）；1 费 5 格挡，升级 +3。
    /// 3.3.95（红队 P1 #5）：调用 CountUse(play, false) 只计防守，不发空放格挡/搏动奖励。
    /// </summary>
    public sealed class ZhijiDefend : ZhijiCard
    {
        public ZhijiDefend() : base(1, CardType.Skill, CardRarity.Basic, TargetType.Self) { }
        public override bool GainsBlock => true;
        protected override HashSet<CardTag> CanonicalTags => new HashSet<CardTag> { CardTag.Defend };
        protected override IEnumerable<DynamicVar> CanonicalVars => new[] { new BlockVar(5m, ValueProp.Move) };
        protected override void OnUpgrade()
        {
            try { if (DynamicVars.ContainsKey("Block")) DynamicVars["Block"].UpgradeValueBy(3m); } catch { }
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play, false);
            await CreatureCmd.GainBlock(Owner.Creature, DV("Block", 5), ValueProp.Move, play, false);
            Sync(ctx);
        }
    }

    public sealed class Drive : ZhijiCard
    {
        public Drive() : base(1, CardType.Attack, CardRarity.Basic, TargetType.AnyEnemy) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
        {
            new DamageVar(8m, ValueProp.Move),
            new BlockVar(6m, ValueProp.Move),
            new DynamicVar("Pulse", 5m),
            new DynamicVar("PulseSupport", 6m)
        };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Pulse")) DynamicVars["Pulse"].UpgradeValueBy(2m);
            if (DynamicVars.ContainsKey("PulseSupport")) DynamicVars["PulseSupport"].UpgradeValueBy(2m);
        }

        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int baseDmg = DV("Damage", 8);
            int blockAmt = DV("Block", 6);
            if (IsSelfPlay(play)) { await CreatureCmd.GainBlock(Owner.Creature, blockAmt, ValueProp.Move, play, false); St.AddPulse(DV("PulseSupport", Up ? 8 : 6)); ZLog.W("drive -> support up=" + Up); }
            else
            {
                int v; float m = RollDice(out v);
                await Hit(ctx, play, play.Target, ScaleDamage((int)(baseDmg * m), play.Target), "vfx/vfx_attack_slash");
                OnKillBonus(play.Target);
                if (play.Target != null && play.Target.IsDead)
                {
                    try { await CreatureCmd.Heal(Owner.Creature, Up ? 3m : 2m, true); } catch { }
                }
                St.AddPulse(DV("Pulse", Up ? 7 : 5) + (v >= 10 ? 2 : 0));   // 驱力 = 搏动主源；爆击（骰点≥10）+2
                ZLog.W("drive -> attack");
            }
            Sync(ctx);
        }
    }

    /// 驱力·援护（3.3.60 重做：原成对衍生系统未接线，改为可获得的独立支援牌）
    public sealed class DriveGuard : ZhijiCard
    {
        public DriveGuard() : base(1, CardType.Skill, CardRarity.Common, TargetType.Self) { }
        public override IEnumerable<CardKeyword> CanonicalKeywords => new[] { CardKeyword.Exhaust };
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
        {
            new BlockVar(4m, ValueProp.Move),
            new DynamicVar("Pulse", 3m)
        };

        protected override void OnCustomUpgrade()
        {
            // 基础升级已按 +30% 提升格挡；这里再补 2 点格挡与 2 点搏动，避免升级只涨 1 点
            if (DynamicVars.ContainsKey("Block")) DynamicVars["Block"].UpgradeValueBy(2m);
            if (DynamicVars.ContainsKey("Pulse")) DynamicVars["Pulse"].UpgradeValueBy(2m);
        }

        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            await CreatureCmd.GainBlock(Owner.Creature, DV("Block", 4), ValueProp.Move, play, false);
            await CardPileCmd.Draw(ctx, 1m, Owner);
            St.AddPulse(DV("Pulse", 3));
            ZLog.W("drive guard: block+draw+pulse up=" + Up);
            Sync(ctx);
        }
    }

    /// 搏动打击（3.3.60 重做：原成对衍生）——消耗搏动换取爆发伤害的稀有攻击
    public sealed class PulseStrike : ZhijiCard
    {
        public PulseStrike() : base(2, CardType.Attack, CardRarity.Rare, TargetType.AnyEnemy) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
        {
            new DamageVar(12m, ValueProp.Move),
            new DynamicVar("Per", 4m)
        };

        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Per")) DynamicVars["Per"].UpgradeValueBy(1m);
        }

        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int dmg = DV("Damage", 12);
            int per = DV("Per", 4);
            // 先掷骰（吃到当前搏动的骰点加成）再消耗搏动，顺序与 PulseAid 一致
            int v; float m = RollDice(out v);
            int use = 0;
            if (St.Pulse >= 3) { use = Math.Min(3, St.Pulse); St.AddPulse(-use); }
            int total = dmg + use * per;
            await Hit(ctx, play, play.Target, ScaleDamage((int)(total * m), play.Target), "vfx/vfx_attack_blunt");
            OnKillBonus(play.Target);
            ZLog.W("pulse strike: use=" + use + " per=" + per + " dmg=" + total + " roll=" + v);
            Sync(ctx);
        }
    }

    /// 逃离·掩护（3.3.60 重做：原成对衍生）——搏动达标时获得额外格挡的消耗技能
    public sealed class EscapeCover : ZhijiCard
    {
        public EscapeCover() : base(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self) { }
        public override IEnumerable<CardKeyword> CanonicalKeywords => new[] { CardKeyword.Exhaust };
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
        {
            new BlockVar(7m, ValueProp.Move),
            new DynamicVar("Bonus", 4m)
        };

        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Bonus")) DynamicVars["Bonus"].UpgradeValueBy(2m);
        }

        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            await CreatureCmd.GainBlock(Owner.Creature, DV("Block", 7), ValueProp.Move, play, false);
            if (St.Pulse >= 2)
            {
                await CreatureCmd.GainBlock(Owner.Creature, DV("Bonus", 4), ValueProp.Move, play, false);
                ZLog.W("escape cover: bonus block (pulse=" + St.Pulse + ")");
            }
            else ZLog.W("escape cover: base block (pulse=" + St.Pulse + ")");
            Sync(ctx);
        }
    }

    public sealed class Escape : ZhijiCard
    {
        public override bool DotStyle => true;
        public Escape() : base(0, CardType.Attack, CardRarity.Common, TargetType.AnyEnemy) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
        {
            new DamageVar(4m, ValueProp.Move),
            new BlockVar(3m, ValueProp.Move),
            new DynamicVar("Bleed", 3m),
            new DynamicVar("Pulse", 3m)
        };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Bleed")) DynamicVars["Bleed"].UpgradeValueBy(2m);
            if (DynamicVars.ContainsKey("Pulse")) DynamicVars["Pulse"].UpgradeValueBy(1m);
        }

        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int dmg = DV("Damage", 4);
            int blk = DV("Block", 3);
            if (IsSelfPlay(play)) { await CreatureCmd.GainBlock(Owner.Creature, blk, ValueProp.Move, play, false); St.AddPulse(DV("Pulse", 3)); ZLog.W("escape -> support"); }
            else
            {
                int v; float m = RollDice(out v);
                await Hit(ctx, play, play.Target, ScaleDamage((int)(dmg * m), play.Target), "vfx/vfx_attack_slash");
                OnKillBonus(play.Target);
                St.AddPulse(4);
                if (v >= 9)
                {
                    await ApplyBleed(ctx, play.Target, DV("Bleed", 3));
                    await PowerCmd.Apply<VulnerablePower>(ctx, play.Target, 1m, Owner.Creature, this, false);
                }
                ZLog.W("escape -> attack");
            }
            Sync(ctx);
        }
    }

    public sealed class PulseAid : ZhijiCard
    {
        public PulseAid() : base(1, CardType.Attack, CardRarity.Basic, TargetType.AnyEnemy) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
        {
            new DamageVar(7m, ValueProp.Move),
            new BlockVar(7m, ValueProp.Move),
            new DynamicVar("Pulse", 6m),
            new DynamicVar("Extra", 2m)
        };
        protected override void OnCustomUpgrade()
        {
            // 基础 7/7：伤害与格挡各按通用 +35%/+30% 后又 +1 → 10/10（保持 3.3.54 实际数值）
            if (DynamicVars.ContainsKey("Damage")) DynamicVars["Damage"].UpgradeValueBy(1m);
            if (DynamicVars.ContainsKey("Block")) DynamicVars["Block"].UpgradeValueBy(1m);
            if (DynamicVars.ContainsKey("Pulse")) DynamicVars["Pulse"].UpgradeValueBy(2m);
            if (DynamicVars.ContainsKey("Extra")) DynamicVars["Extra"].UpgradeValueBy(1m);
        }

        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int dmgBase = DV("Damage", 7);
            int blk = DV("Block", 7);
            int pulse = DV("Pulse", 6);
            int per = DV("Extra", 2);
            if (IsSelfPlay(play)) { await CreatureCmd.GainBlock(Owner.Creature, blk, ValueProp.Move, play, false); St.AddPulse(pulse); ZLog.W("pulse aid -> support up=" + Up); }
            else
            {
                int v; float m = RollDice(out v);
                int extra = 0;
                if (St.Pulse >= 3) { int use = Math.Min(3, St.Pulse); St.AddPulse(-use); extra = use * per; }   // 每点搏动 +2/3 伤害（搏动自然上限 3）
                await Hit(ctx, play, play.Target, ScaleDamage((int)((dmgBase + extra) * m), play.Target), "vfx/vfx_attack_blunt");
                OnKillBonus(play.Target);
                ZLog.W("pulse aid -> attack extra=" + extra + " pulse=" + St.Pulse);
            }
            Sync(ctx);
        }
    }

    public sealed class Prepare : ZhijiCard
    {
        public Prepare() : base(0, CardType.Skill, CardRarity.Uncommon, TargetType.Self) { }

                // 3.3.34（W6）：0 费抽 2 在小牌组里会变成永动燃料（同「愤怒」），加消耗限一场一次
        public override IEnumerable<CardKeyword> CanonicalKeywords => new[] { CardKeyword.Exhaust };
        // 3.3.57：升级 3/2 → 4/3 此前只在代码里生效，描述与卡面不显示；改为 DynamicVar 让升级可见（O-13）
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
        {
            new DynamicVar("Pulse", 3m),
            new DynamicVar("Draw", 2m)
        };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Pulse")) DynamicVars["Pulse"].UpgradeValueBy(1m);
            if (DynamicVars.ContainsKey("Draw")) DynamicVars["Draw"].UpgradeValueBy(1m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            St.AddPulse(DV("Pulse", 3));
            await CardPileCmd.Draw(ctx, DV("Draw", 2), Owner);
            Sync(ctx);
        }
    }

    public sealed class ChildhoodEnd : ZhijiCard
    {
        public ChildhoodEnd() : base(0, CardType.Skill, CardRarity.Rare, TargetType.Self) { }
        // 3.3.69（O-46）：只在战斗中由饥饿满 100 发放、打出即移出本局，永远不会出现在牌组/营地升级界面；
        // 原实现升级为空操作（0 费无法再降费且无变量），`t:upaudit` 会把它算作静默无效升级。声明为不可升级。
        public override int MaxUpgradeLevel => 0;
        // 保留：回合结束不会进弃牌堆（唯一作用是变身，进弃牌堆就会变成"摸到也用不了"的死牌）
        public override IEnumerable<CardKeyword> CanonicalKeywords => new[] { CardKeyword.Retain };
        protected override bool IsPlayable
        {
            get
            {
                // 只要求饥饿攒满：节奏由积累速度决定，不做回合硬限制
                return St.Hunger >= 100;
            }
        }

        protected override Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            if (St.Hunger < 100) { ZLog.W("childhood end: hunger=" + St.Hunger + " <100, refused"); return Task.CompletedTask; }
            St.Evolve(Owner);
            // 3.3.109 饥约 4 级「血祭」：每次「童年的终结」变身失去当前生命 10%（向上取整、至少留 1；
            // 不触发闪避/替身/预判/受击 +3 搏动/饱食之胃；孵化签约不经此牌，不触发）。
            ZhijiContract.ApplyBloodRite(Owner);

            var state = (CombatState)Owner.Creature.CombatState;
            var hand = CardPile.Get(PileType.Hand, Owner).Cards.ToList();
            // 不清空手牌：直接原地转换成红神牌（记录原件，回落时再还原）
            // 形态判定必须先做：能量上限取决于形态
            St.RForm = St.AtkCount > St.DefCount ? RedForm.War
                     : (St.DefCount > St.AtkCount ? RedForm.Guard : RedForm.Balance);
            ZhijiPatcher.ForceRedHand(Owner, 5);   // 变身演出后（0.25s）换成红神牌，避开出牌结算
            Owner.PlayerCombatState.ResetEnergy();   // 变身瞬间能量补满（按新形态的上限）
            try
            {
                int cap = Owner.PlayerCombatState.MaxEnergy;
                if (Owner.PlayerCombatState.Energy > cap) Owner.PlayerCombatState.Energy = cap;
            }
            catch { }
            ZLog.W("form=" + St.RForm + " atk=" + St.AtkCount + " def=" + St.DefCount);
            Visuals.SetOverlayForm(true);
            ZhijiPatcher.TransformCutscene();
            // 打出即离手：等出牌演出（放大/收牌）走完再移除，避免卡面预览卡在屏幕上
            try
            {
                var trR = Engine.GetMainLoop() as SceneTree;
                if (trR != null)
                {
                    var tmrR = trR.CreateTimer(0.9);
                    tmrR.Timeout += () =>
                    {
                        try
                        {
                            _ = MegaCrit.Sts2.Core.Commands.CardPileCmd.RemoveFromCombat(this, true);
                            ZhijiPatcher.HideCardVisuals(this);
                            ZLog.W("childhood end consumed -> removed from run (delayed)");
                        }
                        catch (Exception eR) { ZLog.W("remove self fail " + eR.Message); }
                    };
                }
                else
                {
                    _ = MegaCrit.Sts2.Core.Commands.CardPileCmd.RemoveFromCombat(this, true);
                    ZLog.W("childhood end consumed -> removed from run");
                }
            }
            catch (Exception eR) { ZLog.W("remove self schedule fail " + eR.Message); }
            if (MegaCrit.Sts2.Core.Models.ModelDb.Card<Gluttony>() == null)
                ZLog.W("childhood: gluttony model NULL");
            Visuals.PlayTransform();
            try
            {
                var tr = Engine.GetMainLoop() as SceneTree;
                if (tr != null)
                {
                    var tmr = tr.CreateTimer(12.0);   // 兜底超时（新动画 7.2s）
                    tmr.Timeout += () => Visuals.StopTransform();
                }
            }
            catch { }
            Sync(ctx);
            ZLog.W("evolved: feast=" + St.Feast + " craving=" + St.Craving);
            return Task.CompletedTask;
        }
    }


    /// 缝合：回复生命并积攒搏动（常态续航）
    public sealed class Suture : ZhijiCard
    {
        public Suture() : base(1, CardType.Skill, CardRarity.Common, TargetType.Self) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new[]
        {
            new DynamicVar("Heal", 6m),
            new DynamicVar("Pulse", 3m)
        };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Heal")) DynamicVars["Heal"].UpgradeValueBy(3m);
            if (DynamicVars.ContainsKey("Pulse")) DynamicVars["Pulse"].UpgradeValueBy(1m);
        }

        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            await CreatureCmd.Heal(Owner.Creature, DV("Heal", Up ? 9 : 6), true);
            St.AddPulse(DV("Pulse", Up ? 4 : 3));
            ZLog.W("suture: heal up=" + Up);
            Sync(ctx);
        }
    }

    /// 啜饮：攻击并吸血（伤害的一半转为治疗）
    public sealed class Siphon : ZhijiCard
    {
        public Siphon() : base(2, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new[]
        {
            new DamageVar(8m, ValueProp.Move),
            new BlockVar(6m, ValueProp.Move),
            new DynamicVar("Pulse", 2m)
        };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Pulse")) DynamicVars["Pulse"].UpgradeValueBy(1m);
        }

        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int v; float m = RollDice(out v);
            int dmg = (int)(DV("Damage", 8) * m);
            int before = play.Target != null ? play.Target.CurrentHp : 0;
            await Hit(ctx, play, play.Target, dmg, "vfx/vfx_attack_slash");
            OnKillBonus(play.Target);
            int dealt = play.Target != null ? System.Math.Max(0, before - play.Target.CurrentHp) : dmg;
            int heal = System.Math.Max(1, dealt / 2);
            await CreatureCmd.Heal(Owner.Creature, heal, true);
            // 3.3.65（W3 弱卡整理）：2 费吸血牌原本只值 6 伤 + 回血 + 2 搏动，被 1 费血偿压制；
            // 补 6 点格挡，让它成为攻防一体的 2 费选择，而不是血偿的下位替代。
            await CreatureCmd.GainBlock(Owner.Creature, DV("Block", 6), ValueProp.Move, play, false);
            St.AddPulse(DV("Pulse", 2));
            ZLog.W("siphon: dealt=" + dealt + " heal=" + heal + " block=" + DV("Block", 6));
            Sync(ctx);
        }
    }

    /// 饕餮（测试用作弊卡）：直接获得 100 点无休止饥饿
    public sealed class HungerFeast : ZhijiCard
    {
        public HungerFeast() : base(0, CardType.Skill, CardRarity.Common, TargetType.Self, false) { }
        // 3.3.69（O-46）：隐藏作弊/调试卡，不在任何奖励或牌组路径；升级同样是空操作，声明为不可升级。
        public override int MaxUpgradeLevel => 0;
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            St.AddHunger(100);
            ZLog.W("cheat card: hunger=" + St.Hunger);
            Sync(ctx);
            // 消耗：一场战斗只会起效一次（打出后进消耗堆）
            try { await MegaCrit.Sts2.Core.Commands.CardCmd.Exhaust(ctx, this, false, false); } catch (Exception ex) { ZLog.W("cheat exhaust fail " + ex.Message); }
        }
    }

    public sealed class Gluttony : ZhijiCard
    {
        public Gluttony() : base(1, CardType.Attack, CardRarity.Basic, TargetType.AnyEnemy) { }
        public override bool RedGod => true;
        protected override IEnumerable<DynamicVar> CanonicalVars => new[] { new DamageVar(12m, ValueProp.Move) };

        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            int v; float m = RollDice(out v);
            CountUse(play);
            int bonus = FeastBonus();
            GainReap(15);
            int gb = DV("Damage", 12);
            await Hit(ctx, play, play.Target, ScaleDamage((int)(gb * m) + bonus, play.Target), "vfx/vfx_attack_slash");
            if (v >= 9)
            {
                await ApplyBleed(ctx, play.Target, 8);
                await CreatureCmd.Heal(Owner.Creature, 6m, true);
            }
            // 3.3.57：卡面写“击杀：额外获得 7 点自助餐”，此前只在骰点≥9 分支结算；改为任何击杀都结算（O-17）
            if (play.Target != null && (play.Target.IsDead || play.Target.CurrentHp <= 0)) { St.Feast += 5; OnKillBonus(play.Target); }
            Sync(ctx);
        }
    }

    public sealed class TheMissing : ZhijiCard
    {
        public TheMissing() : base(2, CardType.Attack, CardRarity.Basic, TargetType.AllEnemies) { }
        public override bool RedGod => true;
        protected override IEnumerable<DynamicVar> CanonicalVars => new[] { new DamageVar(9m, ValueProp.Move) };

        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            var enemies = Owner.Creature.CombatState.Enemies.ToList();
            int bonus = FeastBonus();
            GainReap(15);
            foreach (var e in enemies)
            {
                if (e == null || e.IsDead || e.CurrentHp <= 0) continue;   // 跳过尸体，防止对已死目标排队卡住
                await DamageCmd.Attack(ScaleDamage(DV("Damage", 9) + bonus, e)).FromCard(this, play).Targeting(e).WithHitFx("vfx/vfx_attack_blunt").Execute(ctx);
            }
            foreach (var e in enemies)
            {
                if (e == null) continue;
                // 3.3.57：被这张 AoE 打死的敌人此前在 ApplyBleed 前被 continue 跳过，
                // 通用红神击杀 +2 永远漏结算；击杀奖励与是否继续施加流血分开处理（O-17）
                if (e.IsDead || e.CurrentHp <= 0) { OnKillBonus(e); continue; }
                await ApplyBleed(ctx, e, 6);
                OnKillBonus(e);
            }
            await PowerCmd.Apply<StrengthPower>(ctx, Owner.Creature, 3m, Owner.Creature, this, false);
            Sync(ctx);
        }
    }

    public sealed class Harvest : ZhijiCard
    {
        public Harvest() : base(0, CardType.Attack, CardRarity.Basic, TargetType.AnyEnemy) { }
        protected override bool IsPlayable => St.Reap >= 100;
        public override bool RedGod => true;
        protected override IEnumerable<DynamicVar> CanonicalVars => new[] { new DamageVar(12m, ValueProp.Move) };

        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            int v; float m = RollDice(out v);
            int bonus = FeastBonus();
            // 大招代价：消耗当前生命的一半，这笔血量加成到每一段伤害（配合回落的回血+等量伤害形成续航）
            int hpCost = (int)(Owner.Creature.CurrentHp / 2);
            if (hpCost > 0)
            {
                ZhijiPatcher.BypassStand = true;
                try { Owner.Creature.LoseHpInternal(hpCost); }
                finally { ZhijiPatcher.BypassStand = false; }
            }
            int dmg = ScaleDamage((int)(DV("Damage", 12) * m) + bonus + Math.Min(hpCost / 3, 7), play.Target);   // 3.3.116：战 Harvest hpCost 项上限 7（卡面同步“上限 7”）
            ZLog.W("harvest hp cost=" + hpCost);
            St.Reap = 0;
            St.PendingRevert = true;
            // 3.3.98：成长：每次开大永久 +2 自助餐（run 级 FeastGrowth，之后每场战斗开始继承）
            St.Feast += 2;
            ZhijiStore.AddFeastGrowth(Owner, 2);
            ZLog.W("harvest growth: feast=" + St.Feast);
            var formU = St.RForm;
            ZLog.W("harvest form=" + formU + " dmg=" + dmg);
            // ===== 多形态大招：战=单体多段，守=格挡转全体伤害，均=全体多段 =====
            if (formU == RedForm.Guard)
            {
                int blockAmt = hpCost + bonus + (int)(DV("Damage", 12) * m);
                try { Visuals.HarvestStart(play.Target); } catch { }
                await ZhijiPatcher.WaitSec(0.35f);
                await CreatureCmd.GainBlock(Owner.Creature, blockAmt, ValueProp.Move, play, false);
                ZLog.W("harvest guard block=" + blockAmt);
                var foes = Owner.Creature.CombatState.Enemies.ToList();
                int aoe = blockAmt / 2;
                int gi = 0;
                foreach (var e in foes)
                {
                    if (e == null || e.IsDead || e.CurrentHp <= 0) continue;
                    try { Visuals.HarvestHit(gi++, e); } catch { }
                    await DamageCmd.Attack(aoe).FromCard(this, play).Targeting(e).WithHitFx("vfx/vfx_attack_blunt").Execute(ctx);
                    await ZhijiPatcher.WaitSec(0.08f);
                    // 3.3.57：守/均形态无单体目标，AoE 击杀也按每个敌人结算击杀奖励（O-17）
                    if (e.IsDead || e.CurrentHp <= 0) { St.Feast += 5; OnKillBonus(e); }
                }
                await CreatureCmd.Heal(Owner.Creature, 5m, true);
                try { Visuals.HarvestEnd(); } catch { }
                await ZhijiPatcher.WaitSec(0.30f);
            }
            else if (formU == RedForm.Balance)
            {
                var foes = Owner.Creature.CombatState.Enemies.ToList();
                int balBase = Math.Max(1, (DV("Damage", 12) * 2) / 3);
                // 3.3.99（A-P1 #8）：均形态收获此前 3 轮每段 `8×骰点 + 加成/2 + 已付生命/4`，不吃
                // 攻防计数、显著弱于战形态（同资源下单目标约 2.6 倍差距），与“均=按计数成长的 AoE”
                // 身份不符。改为每段 +（AtkCount+DefCount），并把轮数 3→4（仍打全体、仍不吃流血增伤）。
                int grow = St.AtkCount + St.DefCount;
                int perBase = (int)(balBase * m);
                int perBonus = bonus / 2;
                int perHp = hpCost / 4;
                int per = Math.Max(1, perBase + perBonus + perHp + grow);
                ZLog.W("harvest balance per=" + per + " base=" + balBase + " perBase=" + perBase
                    + " perBonus=" + perBonus + " perHp=" + perHp + " grow=" + grow
                    + " atk=" + St.AtkCount + " def=" + St.DefCount + " rounds=4");
                try { Visuals.HarvestStart(play.Target); } catch { }
                await ZhijiPatcher.WaitSec(0.35f);
                int bi = 0;
                for (int r = 0; r < 4; r++)
                {
                    foreach (var e in foes)
                    {
                        if (e == null || e.IsDead || e.CurrentHp <= 0) continue;
                        try { Visuals.HarvestHit(bi++, e); } catch { }
                        await DamageCmd.Attack(per).FromCard(this, play).Targeting(e).WithHitFx("vfx/vfx_attack_slash").Execute(ctx);
                        // 3.3.57：均形态 AoE 击杀也结算；每个敌人只结算一次（后续轮次跳过尸体）（O-17）
                        if (e.IsDead || e.CurrentHp <= 0) { St.Feast += 5; OnKillBonus(e); }
                    }
                    await ZhijiPatcher.WaitSec(0.10f);
                }
                await CreatureCmd.Heal(Owner.Creature, 4m, true);
                try { Visuals.HarvestEnd(); } catch { }
                await ZhijiPatcher.WaitSec(0.30f);
            }
            else
            {
            ZLog.W("harvest ult: dmg=" + dmg + " cinematic");
            // 镜头瞄准目标 → 五段斩击（每段对应一次伤害）→ 收镜
            try { Visuals.HarvestStart(play.Target); } catch (Exception e0) { ZLog.W("cine start fail " + e0.Message); }
            await ZhijiPatcher.WaitSec(0.45f);
            int hitIdx = 0;
            for (int i = 0; i < 5; i++)
            {
                // 目标已死就停下，避免对尸体继续排队造成卡死
                if (play.Target == null || play.Target.IsDead || play.Target.CurrentHp <= 0) break;
                try { Visuals.HarvestHit(hitIdx, play.Target); } catch { }
                await DamageCmd.Attack(dmg).FromCard(this, play).Targeting(play.Target).WithHitFx("vfx/vfx_attack_slash").Execute(ctx);
                await ZhijiPatcher.WaitSec(0.10f);
                hitIdx++;
            }
            try { Visuals.HarvestEnd(); } catch { }
            await ZhijiPatcher.WaitSec(0.35f);
            }
            // 3.3.100（第四波 P1 #1）：守/均形态的 AoE 循环已经对每个死亡敌人（含主目标）结算过
            // +5 自助餐与 OnKillBonus；这里再按 play.Target 结算一次会让主目标击杀奖励翻倍
            // （实机守/均形态的 play.Target 并不为 null，r52new balance 日志有 targeting Bygone Effigy）。
            // 只有战形态的单体五段没有 AoE 循环，需要在这里结算。
            if (formU == RedForm.War && play.Target != null && play.Target.CurrentHp <= 0) { St.Feast += 5; OnKillBonus(play.Target); }
            try { await MegaCrit.Sts2.Core.Commands.CardCmd.Exhaust(ctx, this, false, false); ZLog.W("harvest exhausted"); } catch (Exception ex) { ZLog.W("harvest exhaust fail " + ex.Message); }
            Sync(ctx);
        }
    }

    // ===== 成长卡（不进初始牌组，战斗/商店/事件中获取）=====

    /// 蓄血：获得搏动，并永久提升最大生命
    public sealed class BloodBank : ZhijiCard
    {
        public BloodBank() : base(1, CardType.Skill, CardRarity.Common, TargetType.Self) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
        {
            new DynamicVar("Pulse", 5m),
            new DynamicVar("MaxHp", 2m)
        };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Pulse")) DynamicVars["Pulse"].UpgradeValueBy(2m);
            if (DynamicVars.ContainsKey("MaxHp")) DynamicVars["MaxHp"].UpgradeValueBy(2m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int pulse = DV("Pulse", 5);
            int maxHp = DV("MaxHp", 2);
            St.AddPulse(pulse);
            try
            {
                var c = Owner.Creature;
                c.SetMaxHpInternal(c.MaxHp + maxHp);
                await CreatureCmd.Heal(c, maxHp, true);
                ZLog.W("blood bank: pulse+" + pulse + " maxhp+" + maxHp);
            }
            catch (Exception e) { ZLog.W("bloodbank maxhp fail " + e.Message); }
            Sync(ctx);
            await Task.CompletedTask;
        }
    }

    /// 饱食：本场战斗提升盛宴（越打越强）
    public sealed class GluttonRite : ZhijiCard
    {
        public GluttonRite() : base(2, CardType.Skill, CardRarity.Uncommon, TargetType.Self) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
        {
            new DynamicVar("Feast", 4m),
            new DynamicVar("Pulse", 2m)
        };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Feast")) DynamicVars["Feast"].UpgradeValueBy(3m);
            if (DynamicVars.ContainsKey("Pulse")) DynamicVars["Pulse"].UpgradeValueBy(1m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            St.Feast += DV("Feast", 4);
            St.AddPulse(DV("Pulse", 2));
            ZLog.W("glutton rite: feast=" + St.Feast);
            Sync(ctx);
            await Task.CompletedTask;
        }
    }

    /// 丰收仪典：大量收割值，抽一张
    public sealed class ReapRite : ZhijiCard
    {
        public ReapRite() : base(2, CardType.Skill, CardRarity.Rare, TargetType.Self) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
        {
            new DynamicVar("Reap", 30m),
            new DynamicVar("Draw", 1m)
        };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Reap")) DynamicVars["Reap"].UpgradeValueBy(10m);
            if (DynamicVars.ContainsKey("Draw")) DynamicVars["Draw"].UpgradeValueBy(1m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            GainReap(DV("Reap", 25));
            await CardPileCmd.Draw(ctx, DV("Draw", 1), Owner);
            Sync(ctx);
        }
    }

    /// 荆棘绽放：伤害 + 流血
    public sealed class ThornBloom : ZhijiCard
    {
        public override bool DotStyle => true;
        public ThornBloom() : base(1, CardType.Attack, CardRarity.Common, TargetType.AnyEnemy) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
        {
            new DamageVar(3m, ValueProp.Move),
            new BlockVar(4m, ValueProp.Move),
            new DynamicVar("Bleed", 4m)
        };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Bleed")) DynamicVars["Bleed"].UpgradeValueBy(2m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int v; float m = RollDice(out v);
            // 3.3.65（W3 重叠卡整理）：旧版 1 费 9 伤 + 6 流血严格压过同费同稀有度的割喉（5+4）。
            // 现在荆棘绽放是“带防御的流血”：3 伤 + 4 流血 + 4 格挡（割喉保留 5 伤 + 4 流血），
            // 用 2 点即时伤害换 4 点格挡，两者分别服务进攻/防守回合。
            await Hit(ctx, play, play.Target, ScaleDamage((int)(DV("Damage", 3) * m), play.Target), "vfx/vfx_attack_slash");
            await ApplyBleed(ctx, play.Target, DV("Bleed", 4));
            await CreatureCmd.GainBlock(Owner.Creature, DV("Block", 4), ValueProp.Move, play, false);
            ZLog.W("thorn bloom: dmg=" + DV("Damage", 3) + " bleed=" + DV("Bleed", 4) + " block=" + DV("Block", 4));
            Sync(ctx);
        }
    }

    /// 滋养：直接回复生命 + 搏动
    public sealed class Nourish : ZhijiCard
    {
        public Nourish() : base(1, CardType.Skill, CardRarity.Common, TargetType.Self) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new[]
        {
            new DynamicVar("Heal", 7m),
            new DynamicVar("Pulse", 2m)
        };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Heal")) DynamicVars["Heal"].UpgradeValueBy(4m);
            if (DynamicVars.ContainsKey("Pulse")) DynamicVars["Pulse"].UpgradeValueBy(1m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            await CreatureCmd.Heal(Owner.Creature, DV("Heal", Up ? 11 : 7), true);
            St.AddPulse(DV("Pulse", Up ? 3 : 2));
            ZLog.W("nourish heal 7");
            Sync(ctx);
        }
    }

    /// 血偿：造成伤害并回复其一半
    public sealed class SanguineDebt : ZhijiCard
    {
        public SanguineDebt() : base(1, CardType.Attack, CardRarity.Common, TargetType.AnyEnemy) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new[] { new DamageVar(8m, ValueProp.Move) };
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            int v; float m = RollDice(out v);
            CountUse(play);
            int before = play.Target != null ? play.Target.CurrentHp : 0;
            await Hit(ctx, play, play.Target, ScaleDamage((int)(DV("Damage", 8) * m), play.Target), "vfx/vfx_attack_slash");
            int dealt = play.Target != null ? Math.Max(0, before - play.Target.CurrentHp) : 8;
            int heal = Math.Max(2, dealt / 2);
            await CreatureCmd.Heal(Owner.Creature, heal, true);
            ZLog.W("sanguine debt heal=" + heal);
            Sync(ctx);
        }
    }

    /// 盛宴刀叉：高伤 + 流血，按目标流血层数回血
    public sealed class FeastFork : ZhijiCard
    {
        public override bool DotStyle => true;
        public FeastFork() : base(2, CardType.Attack, CardRarity.Rare, TargetType.AnyEnemy) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new[]
        {
            new DamageVar(12m, ValueProp.Move),
            new DynamicVar("Bleed", 6m)
        };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Bleed")) DynamicVars["Bleed"].UpgradeValueBy(3m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            int v; float m = RollDice(out v);
            CountUse(play);
            await Hit(ctx, play, play.Target, ScaleDamage((int)(DV("Damage", 12) * m), play.Target), "vfx/vfx_attack_slash");
            await ApplyBleed(ctx, play.Target, DV("Bleed", Up ? 9 : 6));
            int bleed = play.Target != null ? play.Target.GetPowerAmount<BleedPower>() : 0;
            int heal = 3 + bleed;
            await CreatureCmd.Heal(Owner.Creature, heal, true);
            ZLog.W("feast fork heal=" + heal + " bleed=" + bleed);
            Sync(ctx);
        }
    }

    // ===== 红神三形态专属牌 =====

    /// 啖食（战形态）：两段吸血
    public sealed class FleshRend : ZhijiCard
    {
        public FleshRend() : base(1, CardType.Attack, CardRarity.Basic, TargetType.AnyEnemy) { }
        public override bool RedGod => true;
        protected override IEnumerable<DynamicVar> CanonicalVars => new[] { new DamageVar(8m, ValueProp.Move) };
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            GainReap(15);
            int bonus = FeastBonus();
            for (int i = 0; i < 2; i++)
            {
                if (play.Target == null || play.Target.IsDead || play.Target.CurrentHp <= 0) break;
                await Hit(ctx, play, play.Target, ScaleDamage(DV("Damage", 8) + bonus, play.Target), "vfx/vfx_attack_slash");
                await CreatureCmd.Heal(Owner.Creature, 2m, true);
            }
            // 3.3.57：补通用红神击杀奖励（+2 自助餐），多段只结算一次（O-17）
            if (play.Target != null && (play.Target.IsDead || play.Target.CurrentHp <= 0)) OnKillBonus(play.Target);
            Sync(ctx);
        }
    }

    /// 血肉壁障（守形态）：格挡 + 回血 + 出血反制
    public sealed class FleshWall : ZhijiCard
    {
        public FleshWall() : base(1, CardType.Skill, CardRarity.Basic, TargetType.Self) { }
        public override bool RedGod => true;
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
        {
            new BlockVar(14m, ValueProp.Move),
            new DynamicVar("Heal", 3m),
            new DynamicVar("Bleed", 4m)
        };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Heal")) DynamicVars["Heal"].UpgradeValueBy(1m);
            if (DynamicVars.ContainsKey("Bleed")) DynamicVars["Bleed"].UpgradeValueBy(1m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            GainReap(15);
            await CreatureCmd.GainBlock(Owner.Creature, DV("Block", 14), ValueProp.Move, play, false);
            await CreatureCmd.Heal(Owner.Creature, DV("Heal", 3), true);
            try
            {
                var cs = Owner.Creature.CombatState;
                if (cs != null && cs.Enemies != null)
                    foreach (var e in cs.Enemies)
                        if (e != null && !e.IsDead) await ApplyBleed(ctx, e, DV("Bleed", 4));
            }
            catch { }
            Sync(ctx);
        }
    }

    /// 均衡之刃（均形态）：伤害随攻/守计数成长
    public sealed class BalanceBlade : ZhijiCard
    {
        public BalanceBlade() : base(1, CardType.Attack, CardRarity.Basic, TargetType.AnyEnemy) { }
        public override bool RedGod => true;
        protected override IEnumerable<DynamicVar> CanonicalVars => new[] { new DamageVar(10m, ValueProp.Move) };
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            GainReap(15);
            int grow = St.AtkCount + St.DefCount;
            int dmg = DV("Damage", 10) + FeastBonus() + grow;
            await Hit(ctx, play, play.Target, ScaleDamage(dmg, play.Target), "vfx/vfx_attack_slash");
            // 3.3.57：补通用红神击杀奖励（+2 自助餐）（O-17）
            OnKillBonus(play.Target);
            // 3.3.65（W3 红神三形态）：均形态的标志是“攻防计数保持平衡地成长”。
            // 每次打出均衡之刃，攻防计数各 +1（伤害取打出前的计数），后续均衡之刃与
            // 均衡纹章/均势共享这套成长；因为两边同时 +1，均势不会被自己打破。
            St.AtkCount += 1;
            St.DefCount += 1;
            ZLog.W("balance blade dmg=" + dmg + " grow=" + grow + " -> atk=" + St.AtkCount + " def=" + St.DefCount);
            Sync(ctx);
        }
    }

    /// 血怒（红神·战）：以生命为代价堆叠力量，补战形态的成长轴
    public sealed class BloodRage : ZhijiCard
    {
        public BloodRage() : base(1, CardType.Skill, CardRarity.Basic, TargetType.Self) { }
        public override bool RedGod => true;
        protected override IEnumerable<DynamicVar> CanonicalVars => new[] { new DynamicVar("Str", 2m) };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Str")) DynamicVars["Str"].UpgradeValueBy(1m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int str = DV("Str", 2);
            GainReap(15);
            await PowerCmd.Apply<StrengthPower>(ctx, Owner.Creature, str, Owner.Creature, this, false);
            ZhijiPatcher.BypassStand = true;
            try { Owner.Creature.LoseHpInternal(2); }
            finally { ZhijiPatcher.BypassStand = false; }
            ZLog.W("blood rage: str+" + str + " hp=" + Owner.Creature.CurrentHp);
            Sync(ctx);
        }
    }

    /// 血矛（红神·守）：把守形态积累的力量转成单体伤害，补守形态的清场缺口
    public sealed class BloodLance : ZhijiCard
    {
        public BloodLance() : base(1, CardType.Attack, CardRarity.Basic, TargetType.AnyEnemy) { }
        public override bool RedGod => true;
        protected override IEnumerable<DynamicVar> CanonicalVars => new[]
        {
            new DamageVar(5m, ValueProp.Move),
            new DynamicVar("Per", 2m)
        };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Per")) DynamicVars["Per"].UpgradeValueBy(1m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int v; float m = RollDice(out v);
            int str = 0;
            try { str = Owner.Creature.GetPowerAmount<StrengthPower>(); } catch { }
            if (str < 0) str = 0;
            int per = DV("Per", 2);
            int dmg = DV("Damage", 5) + str * per;
            GainReap(15);
            await Hit(ctx, play, play.Target, ScaleDamage((int)(dmg * m), play.Target), "vfx/vfx_attack_slash");
            OnKillBonus(play.Target);
            ZLog.W("blood lance str=" + str + " per=" + per + " base=" + dmg + " roll=" + v);
            Sync(ctx);
        }
    }

    /// 均势（红神·均）：均形态的防守与成长引擎（格挡 + 过牌 + 攻防计数）
    public sealed class Poise : ZhijiCard
    {
        public Poise() : base(1, CardType.Skill, CardRarity.Basic, TargetType.Self) { }
        public override bool RedGod => true;
        protected override IEnumerable<DynamicVar> CanonicalVars => new[]
        {
            new BlockVar(6m, ValueProp.Move),
            new DynamicVar("Grow", 1m)
        };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Grow")) DynamicVars["Grow"].UpgradeValueBy(1m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int block = DV("Block", 6);
            int grow = DV("Grow", 1);
            await CreatureCmd.GainBlock(Owner.Creature, block, ValueProp.Move, play, false);
            GainReap(15);
            // 均形态的“平衡成长”：左右各加同样多，均势不破。
            St.AtkCount += grow;
            St.DefCount += grow;
            try { await CardPileCmd.Draw(ctx, 1m, Owner); } catch { }
            ZLog.W("poise: block=" + block + " grow=" + grow + " atk=" + St.AtkCount + " def=" + St.DefCount);
            Sync(ctx);
        }
    }

    // ===== 构筑成长卡（与原版机制联动，不进初始牌组）=====

    /// 抄掠：攻击易伤目标时抽牌并积攒搏动
    public sealed class Forage : ZhijiCard
    {
        public Forage() : base(1, CardType.Attack, CardRarity.Common, TargetType.AnyEnemy) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new[] { new DamageVar(8m, ValueProp.Move) };

        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int dmg = DV("Damage", 8);
            int v; float m = RollDice(out v);
            await Hit(ctx, play, play.Target, ScaleDamage((int)(dmg * m), play.Target), "vfx/vfx_attack_slash");
            OnKillBonus(play.Target);
            bool vuln = false;
            try { vuln = play.Target != null && play.Target.GetPowerAmount<VulnerablePower>() > 0; } catch { }
            if (vuln)
            {
                await CardPileCmd.Draw(ctx, 1m, Owner);
                St.AddPulse(4);
                ZLog.W("forage -> vulnerable bonus");
            }
            else St.AddPulse(2);
            Sync(ctx);
        }
    }

    /// 蓄势：按当前搏动获得格挡（搏动越多越硬）
    // v0.115.0 游戏新增了原版卡 Brace（CardModel 的 CARD.BRACE），同名会 DuplicateModelException；
    // 类名决定 ModelId 的 Entry，因此改名 ZhijiBrace（显示名仍为“蓄势”），避免与官方内容冲突。
    public sealed class ZhijiBrace : ZhijiCard
    {
        public ZhijiBrace() : base(1, CardType.Skill, CardRarity.Common, TargetType.Self) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new[] { new BlockVar(5m, ValueProp.Move) };

        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int baseBlock = DV("Block", 5);
            int pulseBonus = Math.Min(6, St.Pulse * 2);   // 搏动自然上限 3（每满 4 转 1 饥饿），故最多 +6
            await CreatureCmd.GainBlock(Owner.Creature, baseBlock + pulseBonus, ValueProp.Move, play, false);
            ZLog.W("brace block=" + (baseBlock + pulseBonus) + " pulse=" + St.Pulse);
            Sync(ctx);
        }
    }

    /// 力量献祭：消耗力量换搏动与自助餐（和原版力量流互相配合/取舍）
    public sealed class StrengthOffering : ZhijiCard
    {
        public StrengthOffering() : base(0, CardType.Skill, CardRarity.Rare, TargetType.Self) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new[] { new BlockVar(6m, ValueProp.Move) };

        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int str = 0;
            try { str = Owner.Creature.GetPowerAmount<StrengthPower>(); } catch { }
            int used = Math.Min(3, str);
            if (used > 0)
            {
                await PowerCmd.Apply<StrengthPower>(ctx, Owner.Creature, -used, Owner.Creature, this, false);
                St.AddPulse(used * 6);
                St.Feast += used * 2;
                await CreatureCmd.GainBlock(Owner.Creature, DV("Block", 6), ValueProp.Move, play, false);
                ZLog.W("strength offering used=" + used + " pulse=" + St.Pulse + " feast=" + St.Feast);
            }
            else
            {
                St.AddPulse(DV("Pulse", 3));
                ZLog.W("strength offering -> no strength, tiny pulse");
            }
            Sync(ctx);
        }
    }

    /// 贪食翻找：抽牌并随抽到的牌数积攒搏动
    public sealed class GreedySearch : ZhijiCard
    {
        public GreedySearch() : base(0, CardType.Skill, CardRarity.Uncommon, TargetType.Self) { }
                // 3.3.34（W6）：0 费抽 2 在小牌组里会变成永动燃料（同「愤怒」），加消耗限一场一次
        public override IEnumerable<CardKeyword> CanonicalKeywords => new[] { CardKeyword.Exhaust };
protected override IEnumerable<DynamicVar> CanonicalVars => new[] { new BlockVar(4m, ValueProp.Move) };

        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int before = 0;
            try { var hp = CardPile.Get(PileType.Hand, Owner); before = hp != null ? hp.Cards.Count : 0; } catch { }
            await CardPileCmd.Draw(ctx, 2m, Owner);
            int after = before;
            try { var hp2 = CardPile.Get(PileType.Hand, Owner); after = hp2 != null ? hp2.Cards.Count : before; } catch { }
            int drawn = Math.Max(0, after - before);
            St.AddPulse(2 + drawn * 2);
            await CreatureCmd.GainBlock(Owner.Creature, DV("Block", 4), ValueProp.Move, play, false);
            ZLog.W("greedy search drawn=" + drawn + " pulse=" + St.Pulse);
            Sync(ctx);
        }
    }

    // ===== 流血 DOT 流卡牌（黄金寿衣/阴暗饭馆事件体系）=====

    /// 割喉：轻伤害 + 稳定叠流血
    public sealed class SlitThroat : ZhijiCard
    {
        public override bool DotStyle => true;
        public SlitThroat() : base(1, CardType.Attack, CardRarity.Common, TargetType.AnyEnemy) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
        {
            new DamageVar(5m, ValueProp.Move),
            new DynamicVar("Bleed", 4m)
        };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Bleed")) DynamicVars["Bleed"].UpgradeValueBy(2m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int v; float m = RollDice(out v);
            int dmg = DV("Damage", 5);
            await Hit(ctx, play, play.Target, ScaleDamage((int)(dmg * m), play.Target), "vfx/vfx_attack_slash");
            OnKillBonus(play.Target);
            int bleed = Up ? System.Math.Max(6, DV("Bleed", 6)) : DV("Bleed", 4);
            await ApplyBleed(ctx, play.Target, bleed);
            Sync(ctx);
        }
    }

    /// 放血：让目标现有流血层数翻倍（最多 +8，受上限约束）
    public sealed class BloodLet : ZhijiCard
    {
        public override bool DotStyle => true;
        public BloodLet() : base(1, CardType.Skill, CardRarity.Common, TargetType.AnyEnemy) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Max", 8m) };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Max")) DynamicVars["Max"].UpgradeValueBy(4m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int cur = 0;
            try { cur = play.Target != null ? play.Target.GetPowerAmount<BleedPower>() : 0; } catch { }
            // 放血=精确翻倍（不再吃寿衣/越割越深的加成倍率），仍受层数上限约束
            bool shroud = St.GoldShroud;
            bool board = false;
            try
            {
                if (Owner != null && Owner.Relics != null)
                {
                    if (!shroud) shroud = Owner.Relics.Any(r => r is GoldenShroud);
                    board = Owner.Relics.Any(r => r is BleedBoard);
                }
            }
            catch { }
            int cap = BleedCapValue(shroud, board);
            int want = System.Math.Min(Up ? System.Math.Max(12, DV("Max", 12)) : DV("Max", 8), System.Math.Max(1, cur));
            int add = System.Math.Max(0, System.Math.Min(want, cap - cur));
            if (add > 0 && play.Target != null)
                try { await PowerCmd.Apply<BleedPower>(ctx, play.Target, add, Owner.Creature, this, false); } catch { }
            ZLog.W("blood let cur=" + cur + " add=" + add + " cap=" + cap);
            Sync(ctx);
        }
    }

    /// 血债：伤害随目标流血层数成长（每 5 层 +2）
    public sealed class BloodDebt : ZhijiCard
    {
        public override bool DotStyle => true;
        public BloodDebt() : base(1, CardType.Attack, CardRarity.Common, TargetType.AnyEnemy) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
        {
            new DamageVar(4m, ValueProp.Move),
            new DynamicVar("Per", 5m),
            new DynamicVar("Bonus", 2m)
        };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Bonus")) DynamicVars["Bonus"].UpgradeValueBy(1m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int v; float m = RollDice(out v);
            int baseDmg = DV("Damage", 4);
            int bleed = 0;
            try { bleed = play.Target != null ? play.Target.GetPowerAmount<BleedPower>() : 0; } catch { }
            int per = System.Math.Max(1, DV("Per", 5));
            int bonus = (bleed / per) * DV("Bonus", 2);
            await Hit(ctx, play, play.Target, ScaleDamage((int)((baseDmg + bonus) * m), play.Target), "vfx/vfx_attack_slash");
            OnKillBonus(play.Target);
            ZLog.W("blood debt bleed=" + bleed + " bonus=" + bonus);
            Sync(ctx);
        }
    }

    /// 千刀：本场每触发过一次流血，此牌伤害 +1（上限 +20）
    public sealed class ThousandBlades : ZhijiCard
    {
        public override bool DotStyle => true;
        public ThousandBlades() : base(1, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
        {
            new DamageVar(5m, ValueProp.Move),
            new DynamicVar("Max", 15m)
        };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Max")) DynamicVars["Max"].UpgradeValueBy(10m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int v; float m = RollDice(out v);
            int bonus = System.Math.Min(DV("Max", 15), St.BleedTicks);
            int dmg = DV("Damage", 5) + bonus;
            await Hit(ctx, play, play.Target, ScaleDamage((int)(dmg * m), play.Target), "vfx/vfx_attack_slash");
            OnKillBonus(play.Target);
            ZLog.W("thousand blades ticks=" + St.BleedTicks + " dmg=" + dmg);
            Sync(ctx);
        }
    }

    /// 引爆：消耗目标全部流血层数，造成层数×2 的伤害
    public sealed class Detonate : ZhijiCard
    {
        public override bool DotStyle => true;
        public Detonate() : base(1, CardType.Skill, CardRarity.Uncommon, TargetType.AnyEnemy) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Mult", 1.5m) };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Mult")) DynamicVars["Mult"].UpgradeValueBy(0.5m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int bleed = 0;
            try { bleed = play.Target != null ? play.Target.GetPowerAmount<BleedPower>() : 0; } catch { }
            if (bleed <= 0) { ZLog.W("detonate: no bleed"); Sync(ctx); return; }
            try { _ = PowerCmd.Apply<BleedPower>(ctx, play.Target, -bleed, Owner.Creature, this, true); } catch { }
            decimal mult = 1.5m;
            try { mult = DynamicVars["Mult"].BaseValue; } catch { }
            int dmg = (int)System.Math.Floor(bleed * mult);
            bool board = false;
            try { board = Owner != null && Owner.Relics != null && Owner.Relics.Any(r => r is BleedBoard); } catch { }
            if (board) dmg = (int)(dmg * 1.5f);
            await Hit(ctx, play, play.Target, ScaleDamage(dmg, play.Target), "vfx/vfx_attack_blunt");
            ZLog.W("detonate bleed=" + bleed + " dmg=" + dmg);
            Sync(ctx);
        }
    }


    /// 血契：失去生命，换取大量流血
    public sealed class BloodPact : ZhijiCard
    {
        public override bool DotStyle => true;
        public BloodPact() : base(0, CardType.Skill, CardRarity.Common, TargetType.AnyEnemy) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
        {
            new DynamicVar("Bleed", 5m),
            new DynamicVar("Hp", 6m)
        };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Bleed")) DynamicVars["Bleed"].UpgradeValueBy(2m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            ZhijiPatcher.BypassStand = true;
            try { Owner.Creature.LoseHpInternal(DV("Hp", 4)); } catch { }
            ZhijiPatcher.BypassStand = false;
            await ApplyBleed(ctx, play.Target, DV("Bleed", 5));
            Sync(ctx);
        }
    }

    /// 血潮：按目标流血层数直接造成伤害（不消耗层数）
    public sealed class BloodSurge : ZhijiCard
    {
        public override bool DotStyle => true;
        public BloodSurge() : base(1, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Mult", 1.5m) };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Mult")) DynamicVars["Mult"].UpgradeValueBy(0.5m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int bleed = 0;
            try { bleed = play.Target != null ? play.Target.GetPowerAmount<BleedPower>() : 0; } catch { }
            // 3.3.98（A-P1 #6）：Mult 是 decimal（1.5/2.0），旧 DV 取整会把 1.5 截成 1。
            decimal mult = 1.5m;
            try { mult = DynamicVars["Mult"].BaseValue; } catch { }
            int dmg = System.Math.Max(1, (int)System.Math.Floor(bleed * mult));
            await Hit(ctx, play, play.Target, ScaleDamage(dmg, play.Target), "vfx/vfx_attack_slash");
            OnKillBonus(play.Target);
            ZLog.W("blood surge bleed=" + bleed + " dmg=" + dmg);
            Sync(ctx);
        }
    }


    /// 血刺：轻攻击；若目标有流血则追加伤害并施加易伤（3.3.66：流血→易伤的过渡桥）
    public sealed class BloodSpike : ZhijiCard
    {
        public override bool DotStyle => true;
        public BloodSpike() : base(1, CardType.Attack, CardRarity.Common, TargetType.AnyEnemy) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
        {
            new DamageVar(5m, ValueProp.Move),
            new DynamicVar("Bonus", 3m),
            new DynamicVar("Vuln", 2m)
        };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Bonus")) DynamicVars["Bonus"].UpgradeValueBy(2m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int v; float m = RollDice(out v);
            int dmg = DV("Damage", 5);
            int bleed = 0;
            try { bleed = play.Target != null ? play.Target.GetPowerAmount<BleedPower>() : 0; } catch { }
            if (bleed > 0) dmg += DV("Bonus", 3);
            ZLog.W("blood spike bleed=" + bleed + " dmg=" + dmg + " vuln=" + (bleed > 0 ? DV("Vuln", 2) : 0));
            await Hit(ctx, play, play.Target, ScaleDamage((int)(dmg * m), play.Target), "vfx/vfx_attack_slash");
            if (bleed > 0 && play.Target != null && !play.Target.IsDead)
            {
                try { await PowerCmd.Apply<VulnerablePower>(ctx, play.Target, DV("Vuln", 2), Owner.Creature, this, false); } catch { }
            }
            OnKillBonus(play.Target);
            Sync(ctx);
        }
    }

    /// 凝血：获得格挡；若目标有流血则额外格挡
    public sealed class Coagulate : ZhijiCard
    {
        public override bool DotStyle => true;
        public Coagulate() : base(1, CardType.Skill, CardRarity.Common, TargetType.AnyEnemy) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
        {
            new BlockVar(6m, ValueProp.Move),
            new DynamicVar("Bonus", 3m)
        };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Bonus")) DynamicVars["Bonus"].UpgradeValueBy(2m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int block = DV("Block", 6);
            int bleed = 0;
            try { bleed = play.Target != null ? play.Target.GetPowerAmount<BleedPower>() : 0; } catch { }
            if (bleed > 0) block += DV("Bonus", 3);
            ZLog.W("coagulate bleed=" + bleed + " block=" + block);
            await CreatureCmd.GainBlock(Owner.Creature, block, ValueProp.Move, play, false);
            Sync(ctx);
        }
    }


    // ===== 卑贱之物流派（独立于 DOT/召唤/红神）=====

    /// 卑贱烙印：低伤害，叠 2 层卑贱之物
    public sealed class VileBrand : ZhijiCard
    {
        public VileBrand() : base(1, CardType.Attack, CardRarity.Common, TargetType.AnyEnemy) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
        {
            new DamageVar(3m, ValueProp.Move),
            new DynamicVar("Vile", 2m)
        };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Vile")) DynamicVars["Vile"].UpgradeValueBy(1m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int v; float m = RollDice(out v);
            await Hit(ctx, play, play.Target, ScaleDamage((int)(DV("Damage", 3) * m), play.Target), "vfx/vfx_attack_slash");
            await ApplyVile(ctx, DV("Vile", 2));
            ZLog.W("vile brand +" + DV("Vile", 2) + " now=" + Owner.Creature.GetPowerAmount<VileThingPower>());
            Sync(ctx);
        }
    }

    /// 卑贱低语：0 费，低格挡，叠 1 层
    public sealed class VileWhisper : ZhijiCard
    {
        public VileWhisper() : base(0, CardType.Skill, CardRarity.Common, TargetType.Self) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
        {
            new BlockVar(2m, ValueProp.Move),
            new DynamicVar("Vile", 1m)
        };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Vile")) DynamicVars["Vile"].UpgradeValueBy(1m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            await CreatureCmd.GainBlock(Owner.Creature, DV("Block", 2), ValueProp.Move, play, false);
            await ApplyVile(ctx, DV("Vile", 1));
            ZLog.W("vile whisper +" + DV("Vile", 1) + " now=" + Owner.Creature.GetPowerAmount<VileThingPower>());
            Sync(ctx);
        }
    }

    /// 卑贱壁垒（3.3.73）：1 费 Uncommon 防御牌，按当前卑贱层数把资源转成格挡（不消耗层数）。
    /// 卑贱流此前唯一的防御是 0 费 2 格挡的卑贱低语；每场 2 次额外回合用尽后，长战缺少站场手段。
    public sealed class VileBulwark : ZhijiCard
    {
        public VileBulwark() : base(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
        {
            new BlockVar(5m, ValueProp.Move),
            new DynamicVar("Per", 2m),
            new DynamicVar("Cap", 10m)
        };
        protected override void OnCustomUpgrade()
        {
            // 格挡 5→7 由基类按 BlockVar +30% 自动成长；升级额外把层数加成上限 10→14。
            if (DynamicVars.ContainsKey("Cap")) DynamicVars["Cap"].UpgradeValueBy(4m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int stacks = 0;
            try { stacks = Owner.Creature.GetPowerAmount<VileThingPower>(); } catch { }
            int per = System.Math.Max(1, DV("Per", 2));
            int bonus = System.Math.Min(DV("Cap", 10), stacks / per);
            int block = DV("Block", 5) + bonus;
            await CreatureCmd.GainBlock(Owner.Creature, block, ValueProp.Move, play, false);
            ZLog.W("vile bulwark stacks=" + stacks + " bonus=" + bonus + " block=" + block);
            Sync(ctx);
        }
    }

    /// 卑贱献祭：自伤换 3 层
    public sealed class VileOffering : ZhijiCard
    {
        public VileOffering() : base(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
        {
            new DynamicVar("Hp", 2m),
            new DynamicVar("Vile", 3m)
        };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Vile")) DynamicVars["Vile"].UpgradeValueBy(1m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            ZhijiPatcher.BypassStand = true;
            try { Owner.Creature.LoseHpInternal(DV("Hp", 2)); } catch { }
            ZhijiPatcher.BypassStand = false;
            await ApplyVile(ctx, DV("Vile", 3));
            ZLog.W("vile offering +" + DV("Vile", 3) + " now=" + Owner.Creature.GetPowerAmount<VileThingPower>());
            Sync(ctx);
        }
    }

    /// 卑贱终末：2 费，叠 4 层并抽 1
    public sealed class VileEnd : ZhijiCard
    {
        public VileEnd() : base(2, CardType.Skill, CardRarity.Uncommon, TargetType.Self) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Vile", 4m) };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Vile")) DynamicVars["Vile"].UpgradeValueBy(2m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            await ApplyVile(ctx, DV("Vile", 4));
            await CardPileCmd.Draw(ctx, 1m, Owner);
            ZLog.W("vile end +" + DV("Vile", 4));
            Sync(ctx);
        }
    }


    /// 饥饿共鸣：红神流铺垫卡，大量搏动
    public sealed class HungerEcho : ZhijiCard
    {
        public HungerEcho() : base(1, CardType.Skill, CardRarity.Common, TargetType.Self) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Pulse", 8m) };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Pulse")) DynamicVars["Pulse"].UpgradeValueBy(4m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            St.AddPulse(DV("Pulse", 8));
            ZLog.W("hunger echo pulse +" + DV("Pulse", 8));
            Sync(ctx);
            await Task.CompletedTask;
        }
    }

    /// 暴食前夕：红神流铺垫卡，直接堆饥饿（3.3.61 平衡：0 费 15/25 饥饿相对 4:1 转化过强 -> 1 费 12/20）
    public sealed class FeastEve : ZhijiCard
    {
        public FeastEve() : base(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Hunger", 12m) };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Hunger")) DynamicVars["Hunger"].UpgradeValueBy(8m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            St.AddHunger(DV("Hunger", 12));
            ZLog.W("feast eve hunger +" + DV("Hunger", 12));
            Sync(ctx);
            await Task.CompletedTask;
        }
    }


    /// 卑贱清算：消耗全部卑贱之物，每层造成伤害（额外回合与爆发的抉择）
    public sealed class VileReckoning : ZhijiCard
    {
        public VileReckoning() : base(2, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Per", 3m) };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Per")) DynamicVars["Per"].UpgradeValueBy(1m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int stacks = 0;
            try { stacks = Owner.Creature.GetPowerAmount<VileThingPower>(); } catch { }
            if (stacks > 0)
            {
                try { _ = MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<VileThingPower>(ctx, Owner.Creature, -stacks, Owner.Creature, this, true); } catch { }
            }
            int dmg = System.Math.Max(1, stacks * DV("Per", 3));
            await Hit(ctx, play, play.Target, ScaleDamage(dmg, play.Target), "vfx/vfx_attack_blunt");
            OnKillBonus(play.Target);
            ZLog.W("vile reckoning stacks=" + stacks + " dmg=" + dmg);
            Sync(ctx);
        }
    }


    /// 血雨：对全体敌人施加少量流血
    public sealed class BloodRain : ZhijiCard
    {
        public override bool DotStyle => true;
        public BloodRain() : base(1, CardType.Skill, CardRarity.Common, TargetType.AllEnemies) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Bleed", 2m) };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Bleed")) DynamicVars["Bleed"].UpgradeValueBy(2m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            var cs = Owner.Creature != null ? Owner.Creature.CombatState : null;
            if (cs != null && cs.Enemies != null)
                foreach (var e in cs.Enemies)
                    if (e != null && !e.IsDead) await ApplyBleed(ctx, e, DV("Bleed", 2));
            // 3.3.65（W3 重叠卡整理）：血雨与血雾同为 1 费普通 AoE 3 流血、升级 5，完全重复。
            // 血雾保留高流血（3/5）；血雨改为低流血 + 过牌（2/4 流血并抽 1 张）。
            try { await CardPileCmd.Draw(ctx, 1m, Owner); } catch { }
            ZLog.W("blood rain +" + DV("Bleed", 2) + " all, draw 1");
            Sync(ctx);
        }
    }

    /// 血偿：按目标流血层数获得格挡
    public sealed class BloodRepay : ZhijiCard
    {
        public override bool DotStyle => true;
        public BloodRepay() : base(1, CardType.Skill, CardRarity.Common, TargetType.AnyEnemy) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Max", 20m) };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Max")) DynamicVars["Max"].UpgradeValueBy(10m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int bleed = 0;
            try { bleed = play.Target != null ? play.Target.GetPowerAmount<BleedPower>() : 0; } catch { }
            int block = System.Math.Max(3, System.Math.Min(DV("Max", 20), bleed));
            await CreatureCmd.GainBlock(Owner.Creature, block, ValueProp.Move, play, false);
            ZLog.W("blood repay bleed=" + bleed + " block=" + block);
            Sync(ctx);
        }
    }



    /// 血潮（能力）：每次攻击附加等同伤害的流血
    public sealed class BloodTide : ZhijiCard
    {
        public override bool DotStyle => true;
        public BloodTide() : base(1, CardType.Power, CardRarity.Rare, TargetType.Self) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Amt", 1m) };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Amt")) DynamicVars["Amt"].UpgradeValueBy(1m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            await MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<BloodTidePower>(ctx, Owner.Creature, DV("Amt", 1), Owner.Creature, this, false);
            ZLog.W("blood tide applied");
            Sync(ctx);
        }
    }


    /// 疾影（能力）：本场战斗闪避概率提高
    public sealed class DodgeInstinct : ZhijiCard
    {
        public DodgeInstinct() : base(1, CardType.Power, CardRarity.Uncommon, TargetType.Self) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Pct", 10m) };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Pct")) DynamicVars["Pct"].UpgradeValueBy(5m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            await MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<DodgeChancePower>(ctx, Owner.Creature, DV("Pct", 10), Owner.Creature, this, false);
            ZLog.W("dodge instinct +" + DV("Pct", 10) + "%");
            Sync(ctx);
        }
    }

    /// 侧步（技能）：本场闪避 +5%，抽一张
    public sealed class DodgeStep : ZhijiCard
    {
        public DodgeStep() : base(0, CardType.Skill, CardRarity.Common, TargetType.Self) { }
        // 3.3.57：此前升级没有任何效果（0 费无变量且 OnPlay 未读 Up）；升级后闪避 5%→8%（O-13）
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Pct", 5m) };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Pct")) DynamicVars["Pct"].UpgradeValueBy(3m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            await MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<DodgeChancePower>(ctx, Owner.Creature, DV("Pct", 5), Owner.Creature, this, false);
            try { await MegaCrit.Sts2.Core.Commands.CardPileCmd.Draw(ctx, 1, Owner); } catch { }
            ZLog.W("sidestep +" + DV("Pct", 5) + "% dodge");
            Sync(ctx);
        }
    }

    // ===== 3.3.71：闪避流补全（回旋 / 影袭 / 影返）=====
    // 此前闪避只有疾影（+10%/15%）、侧步（0 费 +5%/8% 抽 1）与残影斗篷（+5%）三处来源，
    // 没有任何“把闪避变成收益”的牌，堆到上限也只是更耐打。三张新牌分别补：
    // 回旋 = 防守 + 叠概率；影袭 = 用概率门槛换双段伤害；影返 = 把闪避成功变成反击。

    /// 回旋（技能，3.3.71）：格挡 + 本场闪避概率
    public sealed class DodgeWhirl : ZhijiCard
    {
        public DodgeWhirl() : base(1, CardType.Skill, CardRarity.Common, TargetType.Self) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
        {
            new BlockVar(5m, ValueProp.Move),
            new DynamicVar("Pct", 4m)
        };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Pct")) DynamicVars["Pct"].UpgradeValueBy(2m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            await MegaCrit.Sts2.Core.Commands.CreatureCmd.GainBlock(Owner.Creature, DV("Block", 5), ValueProp.Move, play, false);
            await MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<DodgeChancePower>(ctx, Owner.Creature, DV("Pct", 4), Owner.Creature, this, false);
            ZLog.W("whirl +" + DV("Pct", 4) + "% dodge (block " + DV("Block", 5) + ")");
            Sync(ctx);
        }
    }

    /// 影袭（攻击，3.3.71）：本场闪避概率 ≥20% 时额外再打一次
    public sealed class ShadowStrike : ZhijiCard
    {
        public ShadowStrike() : base(1, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DamageVar(6m, ValueProp.Move) };
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            if (IsSelfPlay(play) || play.Target == null) { Sync(ctx); return; }
            int dodge = ZhijiStore.DodgeChance(Owner);
            int dmg = DV("Damage", 6);
            await Hit(ctx, play, play.Target, dmg, "vfx/vfx_attack_slash");
            bool second = dodge >= 20 && !play.Target.IsDead && play.Target.CurrentHp > 0;
            if (second)
                await Hit(ctx, play, play.Target, dmg, "vfx/vfx_attack_slash");
            if (play.Target.IsDead || play.Target.CurrentHp <= 0) OnKillBonus(play.Target);
            ZLog.W("shadow strike dodge=" + dodge + " dmg=" + dmg + " second=" + second);
            Sync(ctx);
        }
    }

    /// 影返（能力，3.3.71）：每次闪避成功对随机敌人造成伤害
    public sealed class DodgeRetort : ZhijiCard
    {
        public DodgeRetort() : base(1, CardType.Power, CardRarity.Rare, TargetType.Self) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Amt", 3m) };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Amt")) DynamicVars["Amt"].UpgradeValueBy(1m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            await MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<DodgeRetortPower>(ctx, Owner.Creature, DV("Amt", 3), Owner.Creature, this, false);
            ZLog.W("dodge retort applied amt=" + DV("Amt", 3) + " dodge=" + ZhijiStore.DodgeChance(Owner));
            Sync(ctx);
        }
    }

    /// 预判（3.3.84，闪避流第三轮）：把下一次受到的伤害变成一次确定的闪避成功。
    // 与随机闪避（ZhijiStore.DodgeChance）不同，预判是可规划的“挡下一次攻击”：
    // 消耗 1 层，触发点与真实闪避成功相同（【影返】随机反击、【残影风铃】每回合首抽）。
    // 自伤/预览（BypassStand / dryRun）不会走到闪避判定，因此不会消耗预判。
    public sealed class Foretell : ZhijiCard
    {
        public Foretell() : base(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Amt", 1m) };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Amt")) DynamicVars["Amt"].UpgradeValueBy(1m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            await MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<ForetellPower>(ctx, Owner.Creature, DV("Amt", 1), Owner.Creature, this, false);
            ZLog.W("foretell applied amt=" + DV("Amt", 1) + " dodge=" + ZhijiStore.DodgeChance(Owner));
            Sync(ctx);
        }
    }

    /// 预兆（3.3.85，闪避流第四轮 · 预判回收件）：把存着的【预判】兑现成第二段伤害与 1 张牌。
    // 没有【预判】时只是 1 费 {Damage} 点的普通攻击（低于同费攻击曲线）；有【预判】时第一段命中后
    // 若目标仍存活，消耗 1 层再打一段并抽 1 张——玩家要在“留着挡下一次攻击”与“现在换伤害+过牌”之间取舍。
    // 只消耗 1 层（升级后的 2 层预判仍会剩 1 层）；这里的消耗不是闪避成功，不触发影返/残影风铃。
    // 第一段就击杀目标时不消耗预判、不抽牌（避免越杀越亏），与卡面“若目标仍存活且你有【预判】”一致。
    public sealed class Omen : ZhijiCard
    {
        public Omen() : base(1, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DamageVar(6m, ValueProp.Move) };
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            if (IsSelfPlay(play) || play.Target == null) { Sync(ctx); return; }
            int dmg = DV("Damage", 6);
            await Hit(ctx, play, play.Target, dmg, "vfx/vfx_attack_slash");
            bool spent = false;
            if (!play.Target.IsDead && play.Target.CurrentHp > 0)
            {
                try
                {
                    if (Owner != null && Owner.Creature != null && Owner.Creature.GetPowerAmount<ForetellPower>() > 0)
                    {
                        await MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<ForetellPower>(ctx, Owner.Creature, -1m, Owner.Creature, this, false);
                        spent = true;
                    }
                }
                catch (Exception e) { ZLog.W("omen foretell check fail " + e.Message); }
                if (spent)
                {
                    await Hit(ctx, play, play.Target, dmg, "vfx/vfx_attack_slash");
                    try { await MegaCrit.Sts2.Core.Commands.CardPileCmd.Draw(ctx, 1m, Owner); } catch { }
                }
            }
            if (play.Target.IsDead || play.Target.CurrentHp <= 0) OnKillBonus(play.Target);
            ZLog.W("omen dmg=" + dmg + " foretell_spent=" + spent);
            Sync(ctx);
        }
    }

    // ===== 能力牌（Power）：把机制从被动拆到卡牌 =====

    /// 血之本能（能力）：每层使施加的流血 +1
    public sealed class BleedInstinct : ZhijiCard
    {
        public override bool DotStyle => true;
        public BleedInstinct() : base(1, CardType.Power, CardRarity.Rare, TargetType.Self) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Amt", 1m) };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Amt")) DynamicVars["Amt"].UpgradeValueBy(1m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            await MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<BleedInstinctPower>(ctx, Owner.Creature, DV("Amt", 1), Owner.Creature, this, false);
            ZLog.W("bleed instinct applied");
            Sync(ctx);
        }
    }

    /// 饥饿律动（能力）：每回合开始获得搏动
    public sealed class HungerRhythm : ZhijiCard
    {
        public HungerRhythm() : base(1, CardType.Power, CardRarity.Uncommon, TargetType.Self) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Pulse", 3m) };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Pulse")) DynamicVars["Pulse"].UpgradeValueBy(1m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            await MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<HungerRhythmPower>(ctx, Owner.Creature, DV("Pulse", 3), Owner.Creature, this, false);
            ZLog.W("hunger rhythm applied");
            Sync(ctx);
        }
    }

    /// 卑贱共鸣（能力）：每张卑贱卡额外叠层
    public sealed class VileResonance : ZhijiCard
    {
        public VileResonance() : base(2, CardType.Power, CardRarity.Rare, TargetType.Self) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Amt", 1m) };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Amt")) DynamicVars["Amt"].UpgradeValueBy(1m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            await MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<VileResonancePower>(ctx, Owner.Creature, DV("Amt", 1), Owner.Creature, this, false);
            ZLog.W("vile resonance applied");
            Sync(ctx);
        }
    }


    /// 饥饿契约（能力）：每回合开始额外获得饥饿，加快变身
    public sealed class HungerPact : ZhijiCard
    {
        public HungerPact() : base(2, CardType.Power, CardRarity.Rare, TargetType.Self) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Hunger", 3m) };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Hunger")) DynamicVars["Hunger"].UpgradeValueBy(2m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            await MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<HungerPactPower>(ctx, Owner.Creature, DV("Hunger", 3), Owner.Creature, this, false);
            ZLog.W("hunger pact applied");
            Sync(ctx);
        }
    }

    /// 暴食本能（能力）：红神形态每回合开始获得自助餐
    public sealed class GluttonInstinct : ZhijiCard
    {
        public GluttonInstinct() : base(2, CardType.Power, CardRarity.Uncommon, TargetType.Self) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Feast", 2m) };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Feast")) DynamicVars["Feast"].UpgradeValueBy(1m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            await MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<GluttonInstinctPower>(ctx, Owner.Creature, DV("Feast", 2), Owner.Creature, this, false);
            ZLog.W("glutton instinct applied");
            Sync(ctx);
        }
    }


    /// 血之回响（能力）：每回合第一次施加流血时抽 1 张牌
    public sealed class BloodEcho : ZhijiCard
    {
        public override bool DotStyle => true;
        public BloodEcho() : base(1, CardType.Power, CardRarity.Uncommon, TargetType.Self) { }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            await MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<BloodEchoPower>(ctx, Owner.Creature, 1, Owner.Creature, this, false);
            ZLog.W("blood echo applied");
            Sync(ctx);
        }
    }


    /// 血之容器（能力）：每次施加流血额外 +X 层（3.3.56 重做；旧「上限 +10」在流血无上限后是死效果）
    public sealed class BloodVessel : ZhijiCard
    {
        public override bool DotStyle => true;
        public BloodVessel() : base(1, CardType.Power, CardRarity.Rare, TargetType.Self) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Add", 2m) };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Add")) DynamicVars["Add"].UpgradeValueBy(1m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            await MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<BleedCapPower>(ctx, Owner.Creature, DV("Add", 2), Owner.Creature, this, false);
            ZLog.W("blood vessel applied +" + DV("Add", 2) + " bleed per application");
            Sync(ctx);
        }
    }


    /// 渗血（能力，3.3.88，O-69）：DOT 流的 Common 每回合引擎——回合开始对随机一名敌人施加流血
    // 此前 DOT 能力牌只有 Uncommon/Rare 且没有每回合自动施加流血的持续来源；补一张 Common Power
    // 既让 DOT 牌池的稀有度完整，也让 Diner DOT 商店不再需要混入 3 张原版 Power 兜底。
    // 触发在 OnPlayerTurnStart 中、流血结算之前（补的层数当回合立刻跳一次伤害并 -1 层）。
    public sealed class BleedSeep : ZhijiCard
    {
        public override bool DotStyle => true;
        public BleedSeep() : base(1, CardType.Power, CardRarity.Common, TargetType.Self) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Bleed", 2m) };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Bleed")) DynamicVars["Bleed"].UpgradeValueBy(1m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            await MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<BleedSeepPower>(ctx, Owner.Creature, DV("Bleed", 2), Owner.Creature, this, false);
            ZLog.W("bleed seep applied bleed=" + DV("Bleed", 2));
            Sync(ctx);
        }
    }


    /// 拾穗（收割流入口）：小额伤害 + 稳定收割
    // 3.3.62（第 4 轮）：幼年收割原本只有稀有「丰收仪典」与遗物「旧镰刀」两个来源，
    // 每次战斗重置后很难把收割攒到可兑现的数值；补一张普通攻击作为可重复的入口。
    public sealed class Glean : ZhijiCard
    {
        public Glean() : base(1, CardType.Attack, CardRarity.Common, TargetType.AnyEnemy) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
        {
            new DamageVar(6m, ValueProp.Move),
            new DynamicVar("Reap", 10m)
        };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Reap")) DynamicVars["Reap"].UpgradeValueBy(5m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            await Hit(ctx, play, play.Target, ScaleDamage(DV("Damage", 6), play.Target), "vfx/vfx_attack_slash");
            OnKillBonus(play.Target);
            GainReap(DV("Reap", 10));
            ZLog.W("glean dmg=" + DV("Damage", 6) + " reap=" + St.Reap);
            Sync(ctx);
        }
    }


    /// 收割之镰：消耗全部收割值，换取伤害
    public sealed class ReapScythe : ZhijiCard
    {
        public ReapScythe() : base(2, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy) { }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int reap = St.Reap;
            // 3.3.63（第 5 轮）：回刃石让收割之镰结算后保留 1/3 收割值（向下取整），
            // 使“攒满一次”之后还能续接下一张镰刀。没有回刃石时仍按原逻辑清空。
            bool reapstone = false;
            try
            {
                if (Owner != null && Owner.Relics != null)
                    foreach (var r in Owner.Relics) if (r is Reapstone) { reapstone = true; break; }
            }
            catch { }
            int keep = reapstone ? reap / 3 : 0;
            St.Reap = keep;
            // 3.3.62：兑现系数由 1/2（上限 60）提高到 3/4（上限 75），下限 4→6。
            // 配合新入口「拾穗」后，幼年收割 1 点收割≈0.75 伤害，满 100 时 2 费 75（升级 1 费 101）。
            int dmg = System.Math.Max(6, System.Math.Min(75, reap * 3 / 4));
            bool mask = Up;
            if (mask) dmg = (int)(dmg * 1.35f);
            await Hit(ctx, play, play.Target, ScaleDamage(dmg, play.Target), "vfx/vfx_attack_slash");
            OnKillBonus(play.Target);
            ZLog.W("reap scythe reap=" + reap + " dmg=" + dmg + (reapstone ? " keep=" + keep : ""));
            Sync(ctx);
        }
    }

    /// 穗盾（收割流防御件，3.3.81）：补幼年收割流牌组内唯一的格挡牌，同时继续积攒收割
    public sealed class ReapGuard : ZhijiCard
    {
        public ReapGuard() : base(1, CardType.Skill, CardRarity.Common, TargetType.Self) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
        {
            new BlockVar(5m, ValueProp.Move),
            new DynamicVar("Reap", 6m)
        };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Reap")) DynamicVars["Reap"].UpgradeValueBy(3m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            await CreatureCmd.GainBlock(Owner.Creature, DV("Block", 5), ValueProp.Move, play, false);
            GainReap(DV("Reap", 6));
            ZLog.W("reap guard block=" + DV("Block", 5) + " reap=" + St.Reap);
            Sync(ctx);
        }
    }

    /// 秋收（收割流引擎，3.3.81）：幼年形态下每回合开始获得收割，降低对拾穗/丰收仪典上手率的依赖
    public sealed class AutumnHarvest : ZhijiCard
    {
        public AutumnHarvest() : base(1, CardType.Power, CardRarity.Uncommon, TargetType.Self) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Reap", 4m) };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Reap")) DynamicVars["Reap"].UpgradeValueBy(2m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            await MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<AutumnHarvestPower>(ctx, Owner.Creature, DV("Reap", 4), Owner.Creature, this, false);
            ZLog.W("autumn harvest applied: reap/turn=" + DV("Reap", 4));
            Sync(ctx);
        }
    }


    /// 卑贱循环（能力）：每回合开始自动叠卑贱之物
    public sealed class VileLoop : ZhijiCard
    {
        public VileLoop() : base(2, CardType.Power, CardRarity.Uncommon, TargetType.Self) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Amt", 2m) };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Amt")) DynamicVars["Amt"].UpgradeValueBy(1m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            await MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<VileLoopPower>(ctx, Owner.Creature, DV("Amt", 2), Owner.Creature, this, false);
            ZLog.W("vile loop applied");
            Sync(ctx);
        }
    }


    // ===== 附魔：失控（给卡牌加伤害 + 反伤）=====
    public sealed class UnboundRage : MegaCrit.Sts2.Core.Models.EnchantmentModel
    {
        public override bool CanEnchantCardType(MegaCrit.Sts2.Core.Entities.Cards.CardType cardType)
            => cardType == MegaCrit.Sts2.Core.Entities.Cards.CardType.Attack
            || cardType == MegaCrit.Sts2.Core.Entities.Cards.CardType.Skill;

        public override decimal EnchantDamageMultiplicative(decimal originalDamage, MegaCrit.Sts2.Core.ValueProps.ValueProp props)
            => 1.5m;   // 引擎按"倍率因子"使用，返回 1.5 = 伤害 ×1.5

        public override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay play)
        {
            try
            {
                var card = Card;
                var owner = card != null ? card.Owner : null;
                if (owner == null || owner.Creature == null) return;
                int dmg = 0;
                try { if (card.DynamicVars.ContainsKey("Damage")) dmg = (int)(card.DynamicVars["Damage"].BaseValue * 1.5m); } catch { }
                int recoil = dmg > 0 ? System.Math.Max(1, dmg / 2) : 0;
                if (recoil > 10) recoil = 10;
                if (recoil > 0)
                {
                    ZhijiPatcher.BypassStand = true;
                    owner.Creature.LoseHpInternal(recoil);
                    ZhijiPatcher.BypassStand = false;
                    try { Visuals.Popup("失控！伤害 ×1.5，反噬 " + recoil, new Godot.Color(1f, 0.25f, 0.2f)); } catch { }
                    ZLog.W("unbound rage recoil " + recoil + " (dmg=" + dmg + ")");
                }
            }
            catch (Exception e) { ZLog.W("unbound rage onplay fail " + e.Message); }
            await Task.CompletedTask;
        }
    }


    // ===== 失控红神：召唤流卡牌 =====

    /// 开席：召唤肉块（血量随自助餐成长）
    public sealed class FeastCall : ZhijiCard
    {
        public FeastCall() : base(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Base", 10m) };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Base")) DynamicVars["Base"].UpgradeValueBy(2m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int hp = System.Math.Min(50, DV("Base", 10) + St.Feast / 2);
            await SummonOsty(ctx, hp);
            ZhijiPatcher.RewardSummonBuff(Owner);
            St.AddHunger(-8);   // 3.3.20：喂血肉能压饥饿——召唤流成为"管理自损"的正解
            Sync(ctx);
        }
    }

    /// 喂食：强化肉块，自己获得自助餐
    public sealed class FeedGuest : ZhijiCard
    {
        public FeedGuest() : base(1, CardType.Skill, CardRarity.Common, TargetType.Self) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Hp", 4m) };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Hp")) DynamicVars["Hp"].UpgradeValueBy(2m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int add = DV("Hp", 4);
            if (OstyAlive)
            {
                int grew = GrowOstyMaxHp(add, 0);
                if (grew > 0) Owner.Osty.HealInternal(grew);   // 与最大生命同量治疗；到上限后不再成长
            }
            else await SummonOsty(ctx, add);
            St.AddFeast(2);
            ZhijiPatcher.RewardSummonBuff(Owner);
            St.AddHunger(-6);
            ZLog.W("feed guest +" + add + " feast+2");
            Sync(ctx);
            await Task.CompletedTask;
        }
    }

    /// 共餐：肉块替你咬一口，你回血
    public sealed class DineTogether : ZhijiCard
    {
        public DineTogether() : base(2, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy) { }
        // 3.3.68（O-41）：升级改为伤害/回复比例 50%→60%（原为降 1 费）
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Pct", 50m) };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Pct")) DynamicVars["Pct"].UpgradeValueBy(10m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int hp = OstyAlive ? (int)Owner.Osty.CurrentHp : 0;
            int pct = DV("Pct", 50);
            int dmg = System.Math.Max(4, hp * pct / 100);
            await Hit(ctx, play, play.Target, ScaleDamage(dmg, play.Target), "vfx/vfx_attack_slash");
            int heal = System.Math.Max(1, dmg / 2);
            await CreatureCmd.Heal(Owner.Creature, heal, true);
            ZLog.W("dine together hp=" + hp + " pct=" + pct + " dmg=" + dmg + " heal=" + heal);
            Sync(ctx);
        }
    }


    /// 扑击：血肉自损换爆发伤害
    public sealed class FleshPounce : ZhijiCard
    {
        public FleshPounce() : base(1, CardType.Attack, CardRarity.Common, TargetType.AnyEnemy) { }
        // 3.3.68（O-41）：升级改为失去上限 8→12（原为降 1 费）
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Cap", 8m) };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Cap")) DynamicVars["Cap"].UpgradeValueBy(4m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int cur = OstyAlive ? (int)Owner.Osty.CurrentHp : 0;
            int cap = DV("Cap", 8);
            int spend = System.Math.Min(cap, System.Math.Max(0, cur - 1));
            if (spend > 0) { try { Owner.Osty.LoseHpInternal(spend); } catch { } }
            int dmg = System.Math.Max(4, spend * 2);
            await Hit(ctx, play, play.Target, ScaleDamage(dmg, play.Target), "vfx/vfx_attack_slash");
            ZLog.W("pounce spend=" + spend + " cap=" + cap + " dmg=" + dmg);
            Sync(ctx);
        }
    }

    /// 连咬：多次基于最大生命的攻击
    public sealed class RelentlessBite : ZhijiCard
    {
        public RelentlessBite() : base(1, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy) { }
        // 3.3.68（O-41）：升级改为 +1 次咬击（2→3 次，原为降 1 费）
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Hits", 2m) };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Hits")) DynamicVars["Hits"].UpgradeValueBy(1m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int maxHp = OstyAlive ? (int)Owner.Osty.MaxHp : 0;
            int dmg = System.Math.Max(3, maxHp / 5);
            int hits = System.Math.Max(1, System.Math.Min(5, DV("Hits", 2)));
            for (int i = 0; i < hits; i++)
                await Hit(ctx, play, play.Target, ScaleDamage(dmg, play.Target), "vfx/vfx_attack_slash");
            ZLog.W("relentless bite maxHp=" + maxHp + " dmg=" + dmg + " hits=" + hits);
            Sync(ctx);
        }
    }

    /// 血爪：攻击并附加流血
    public sealed class BloodClaw : ZhijiCard
    {
        public BloodClaw() : base(2, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy) { }
        // 3.3.68（O-41）：升级改为伤害 5→7（DamageVar 自动 +35%）且流血比例 25%→35%（原为降 1 费）
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
        {
            new DamageVar(5m, ValueProp.Move),
            new DynamicVar("Pct", 25m)
        };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Pct")) DynamicVars["Pct"].UpgradeValueBy(10m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int dmg = DV("Damage", 5);
            await Hit(ctx, play, play.Target, ScaleDamage(dmg, play.Target), "vfx/vfx_attack_slash");
            int maxHp = OstyAlive ? (int)Owner.Osty.MaxHp : 0;
            int pct = DV("Pct", 25);
            int bleed = System.Math.Max(2, maxHp * pct / 100);
            await ApplyBleed(ctx, play.Target, bleed);
            ZLog.W("blood claw maxHp=" + maxHp + " dmg=" + dmg + " pct=" + pct + " bleed=" + bleed);
            Sync(ctx);
        }
    }

    /// 血神共鸣（能力，3.3.67）：每层每回合对全体敌人造成血肉最大生命 1/5 的伤害（Rare 定位=群体）
    public sealed class BloodResonance : ZhijiCard
    {
        public BloodResonance() : base(2, CardType.Power, CardRarity.Rare, TargetType.Self) { }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            await MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<ResonancePower>(ctx, Owner.Creature, 1, Owner.Creature, this, false);
            ZLog.W("blood resonance applied");
            Sync(ctx);
        }
    }

    /// 巨化：血肉最大生命 +12 并回复 6；若不在场则召唤（3.3.66：1 费，升级加成长值）
    public sealed class GiantGrowth : ZhijiCard
    {
        public GiantGrowth() : base(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
        {
            new DynamicVar("MaxHp", 12m),
            new DynamicVar("Heal", 6m)
        };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("MaxHp")) DynamicVars["MaxHp"].UpgradeValueBy(4m);
            if (DynamicVars.ContainsKey("Heal")) DynamicVars["Heal"].UpgradeValueBy(3m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int add = DV("MaxHp", 12);
            int heal = DV("Heal", 6);
            bool hadOsty = OstyAlive;
            if (hadOsty) GrowOstyMaxHp(add, heal);
            else await SummonOsty(ctx, add);
            ZhijiPatcher.RewardSummonBuff(Owner);
            ZLog.W("giant growth +" + add + " max heal " + heal + " hadOsty=" + hadOsty);
            Sync(ctx);
        }
    }

    /// 残渣利用（能力）：血肉死亡时回血与自助餐
    public sealed class LeftoverUse : ZhijiCard
    {
        public LeftoverUse() : base(1, CardType.Power, CardRarity.Uncommon, TargetType.Self) { }
        // 3.3.67（O-37）：叠层生效——每层血肉死亡时 +6 生命/ +3 自助餐；升级 +1 层（不再只降费）
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Stacks", 1m) };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Stacks")) DynamicVars["Stacks"].UpgradeValueBy(1m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int stacks = DV("Stacks", 1);
            await MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<LeftoverPower>(ctx, Owner.Creature, stacks, Owner.Creature, this, false);
            ZLog.W("leftover use applied x" + stacks);
            Sync(ctx);
        }
    }

    /// 断肢：血肉自损抽牌
    /// 3.3.103（P2 #10）：`min(4, 生命-1)` 恒留 1 点生命，旧实现“若因此死亡则额外抽 1”永远不可达（IsDead 恒假）；
    /// 删掉该死句与对应实现（允许死亡会联动残渣/爆裂/失控复活，需 Exhaust 或每战一次，另批再议）。
    public sealed class Dismember : ZhijiCard
    {
        public Dismember() : base(0, CardType.Skill, CardRarity.Common, TargetType.Self) { }
        // 3.3.57：此前 0 费无变量、升级完全不生效；升级抽牌 2→3
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Draw", 2m) };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Draw")) DynamicVars["Draw"].UpgradeValueBy(1m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int draw = DV("Draw", 2);
            if (OstyAlive)
            {
                int cost = System.Math.Min(4, System.Math.Max(0, (int)Owner.Osty.CurrentHp - 1));
                if (cost > 0) { try { Owner.Osty.LoseHpInternal(cost); } catch { } }
            }
            try { await MegaCrit.Sts2.Core.Commands.CardPileCmd.Draw(ctx, draw, Owner); } catch { }
            ZLog.W("dismember draw=" + draw);
            Sync(ctx);
        }
    }

    /// 号令（能力）：每回合血肉自动攻击
    public sealed class CommandGuest : ZhijiCard
    {
        public CommandGuest() : base(1, CardType.Power, CardRarity.Uncommon, TargetType.Self) { }
        // 3.3.67（O-37）：每层每回合多打一次；升级 +1 层（不再只降费）
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Stacks", 1m) };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Stacks")) DynamicVars["Stacks"].UpgradeValueBy(1m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int stacks = DV("Stacks", 1);
            await MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<CommandPower>(ctx, Owner.Creature, stacks, Owner.Creature, this, false);
            ZLog.W("command guest applied x" + stacks);
            Sync(ctx);
        }
    }

    /// 献祭：让血肉失去当前生命的一部分，对全体造成等量伤害并回血
    public sealed class SacrificeGuest : ZhijiCard
    {
        public SacrificeGuest() : base(1, CardType.Skill, CardRarity.Common, TargetType.AllEnemies) { }
        // 3.3.68（O-41）：升级改为失去/伤害比例 50%→60%（原为降 1 费）
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Pct", 50m) };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Pct")) DynamicVars["Pct"].UpgradeValueBy(10m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int pct = DV("Pct", 50);
            int lost = 0;
            if (OstyAlive)
            {
                lost = System.Math.Max(0, (int)Owner.Osty.CurrentHp * pct / 100);
                try { Owner.Osty.LoseHpInternal(lost); } catch { }
            }
            int aoe = System.Math.Max(10, lost);
            var cs = Owner.Creature != null ? Owner.Creature.CombatState : null;
            if (cs != null && cs.Enemies != null)
                foreach (var e in cs.Enemies)
                    if (e != null && !e.IsDead) e.LoseHpInternal(aoe);
            await CreatureCmd.Heal(Owner.Creature, 6, true);
            ZLog.W("sacrifice guest: pct=" + pct + " lost=" + lost + " aoe=" + aoe + " heal 6");
            Sync(ctx);
        }
    }


    /// 增殖（3.3.67，O-40）：Rare 级成长引擎——血肉在场时最大生命翻倍（受上限约束）并回复增加的生命；
    /// 不在场则按自助餐召唤。保留万灵盛宴 -1 与 +3 自助餐。
    public sealed class MultiplyGuest : ZhijiCard
    {
        public MultiplyGuest() : base(2, CardType.Skill, CardRarity.Rare, TargetType.Self) { }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            if (OstyAlive)
            {
                int before = (int)Owner.Osty.MaxHp;
                int grew = GrowOstyMaxHp(before, 0);
                int heal = System.Math.Max(10, grew);
                Owner.Osty.HealInternal(heal);
                St.AddFeast(3);
                ZLog.W("multiply: osty max " + before + " -> " + Owner.Osty.MaxHp + " grew=" + grew + " heal=" + heal + " feast+3");
            }
            else
            {
                int hp = System.Math.Max(12, 12 + St.Feast / 2);
                await SummonOsty(ctx, hp);
                ZLog.W("multiply: summon hp=" + hp);
            }
            ZhijiPatcher.RewardSummonBuff(Owner);
            Sync(ctx);
        }
    }

    /// 护食：挡伤害，顺手喂肉块
    public sealed class ProtectGuest : ZhijiCard
    {
        public ProtectGuest() : base(1, CardType.Skill, CardRarity.Common, TargetType.Self) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new BlockVar(6m, ValueProp.Move) };
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            await CreatureCmd.GainBlock(Owner.Creature, DV("Block", 6), ValueProp.Move, play, false);
            if (OstyAlive) Owner.Osty.HealInternal(3);
            ZLog.W("protect guest block=6");
            Sync(ctx);
        }
    }

    /// 暴食：吃掉肉块换自助餐
    public sealed class DevourGuest : ZhijiCard
    {
        public DevourGuest() : base(2, CardType.Skill, CardRarity.Uncommon, TargetType.Self) { }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int gained = 0;
            if (OstyAlive) { gained = System.Math.Max(4, (int)Owner.Osty.CurrentHp); try { Owner.Osty.LoseHpInternal(Owner.Osty.CurrentHp); } catch { } }
            St.AddFeast(gained);
            ZhijiPatcher.BypassStand = true;
            Owner.Creature.LoseHpInternal(3);
            ZhijiPatcher.BypassStand = false;
            ZLog.W("devour guest: feast+" + gained + " selfloss=3");
            Sync(ctx);
            await Task.CompletedTask;
        }
    }

    /// 哄睡：肉块满血，抽一张
    public sealed class LullabyGuest : ZhijiCard
    {
        public LullabyGuest() : base(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self) { }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            if (OstyAlive) Owner.Osty.HealInternal(Owner.Osty.MaxHp);
            try { await MegaCrit.Sts2.Core.Commands.CardPileCmd.Draw(ctx, 1, Owner); } catch { }
            ZLog.W("lullaby guest: heal full, draw 1");
            Sync(ctx);
        }
    }


    // ===== 失控红神专属牌（伤害高、自损）=====

    /// 失控·撕咬
    public sealed class UnboundBite : ZhijiCard
    {
        public UnboundBite() : base(1, CardType.Attack, CardRarity.Common, TargetType.AnyEnemy) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DamageVar(10m, ValueProp.Move) };
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            await Hit(ctx, play, play.Target, ScaleDamage(DV("Damage", 10), play.Target), "vfx/vfx_attack_slash");
            ZhijiPatcher.BypassStand = true;
            Owner.Creature.LoseHpInternal(3);
            ZhijiPatcher.BypassStand = false;
            ZLog.W("unbound bite dmg=" + DV("Damage", 10) + " selfloss=3");
            Sync(ctx);
        }
    }

    /// 失控·贪食（击杀回血）
    public sealed class UnboundGluttony : ZhijiCard
    {
        public UnboundGluttony() : base(2, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DamageVar(12m, ValueProp.Move) };
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            await Hit(ctx, play, play.Target, ScaleDamage(DV("Damage", 12), play.Target), "vfx/vfx_attack_slash");
            ZhijiPatcher.BypassStand = true;
            Owner.Creature.LoseHpInternal(2);
            ZhijiPatcher.BypassStand = false;
            if (play.Target != null && play.Target.IsDead) await CreatureCmd.Heal(Owner.Creature, 8, true);
            ZLog.W("unbound gluttony dmg=12 selfloss=2 killheal=" + (play.Target != null && play.Target.IsDead));
            Sync(ctx);
        }
    }

    /// 失控·盛宴（回血后自损）
    public sealed class UnboundFeast : ZhijiCard
    {
        public UnboundFeast() : base(1, CardType.Skill, CardRarity.Common, TargetType.Self) { }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int heal = 12;
            await CreatureCmd.Heal(Owner.Creature, heal, true);
            ZhijiPatcher.BypassStand = true;
            Owner.Creature.LoseHpInternal(3);
            ZhijiPatcher.BypassStand = false;
            ZLog.W("unbound feast heal=12 selfloss=3");
            Sync(ctx);
            await Task.CompletedTask;
        }
    }

    /// 失控·咆哮（全体 + 流血）
    public sealed class UnboundRoar : ZhijiCard
    {
        public UnboundRoar() : base(2, CardType.Attack, CardRarity.Rare, TargetType.AllEnemies) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DamageVar(6m, ValueProp.Move) };
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int dmg = DV("Damage", 6);
            var cs = Owner.Creature != null ? Owner.Creature.CombatState : null;
            if (cs != null && cs.Enemies != null)
                foreach (var e in cs.Enemies)
                    if (e != null && !e.IsDead)
                    {
                        e.LoseHpInternal(ScaleDamage(dmg, e));
                    }
            try { await ApplyVile(ctx, 2); } catch { }
            ZhijiPatcher.BypassStand = true;
            Owner.Creature.LoseHpInternal(3);
            ZhijiPatcher.BypassStand = false;
            ZLog.W("unbound roar aoe=" + dmg + " selfloss=3");
            Sync(ctx);
            await Task.CompletedTask;
        }
    }

    /// 万灵盛宴（3.3.19）：召唤流终结技。5 费，每给血肉加成一次永久 -1 费（最低 1）。
    public sealed class FeastFinale : ZhijiCard
    {
        public FeastFinale() : base(5, CardType.Attack, CardRarity.Rare, TargetType.AllEnemies) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DamageVar(10m, ValueProp.Move) };
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int bonus = St.Feast / 2 + St.SummonBuff * 2;
            int dmg = ScaleDamage(DV("Damage", 10) + bonus, play.Target);
            var foes = Owner.Creature.CombatState.Enemies.ToList();
            foreach (var e in foes)
            {
                if (e == null || e.IsDead || e.CurrentHp <= 0) continue;
                await DamageCmd.Attack(dmg).FromCard(this, play).Targeting(e).WithHitFx("vfx/vfx_attack_slash").Execute(ctx);
            }
            ZLog.W("feast finale dmg=" + dmg + " feast=" + St.Feast + " buffs=" + St.SummonBuff);
            Sync(ctx);
        }
    }

    // ===== 召唤流卡牌 =====

    /// 唤醒血肉：召唤血肉（生命 12，升级 18）；血肉在场时改为叠加最大生命并回复等量（上限见 State.OstyMaxHpCap）
    public sealed class SummonGuest : ZhijiCard
    {
        public SummonGuest() : base(1, CardType.Skill, CardRarity.Common, TargetType.Self) { }
        public override bool DotStyle => false;
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Hp", 12m) };
        // 3.3.66：升级只加生命（12→18），不再同时“费用 -1”——双份升级压过了巨化/加餐的定位。
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Hp")) DynamicVars["Hp"].UpgradeValueBy(6m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            await SummonOsty(ctx, DV("Hp", 12));
            ZLog.W("summon guest -> osty hp=" + DV("Hp", 12));
            Sync(ctx);
            await Task.CompletedTask;
        }
    }

    /// 加餐（3.3.67）：给血肉 +6 最大生命与等量治疗（升级 +4 → 10）；不在场则直接召唤
    /// 3.3.69（O-46）：6→10 原由 `Up` 硬分支与写死文案表达，升级后卡面无变量可见；改为 `Add` 变量。
    public sealed class SecondHelping : ZhijiCard
    {
        public SecondHelping() : base(0, CardType.Skill, CardRarity.Uncommon, TargetType.Self) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Add", 6m) };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Add")) DynamicVars["Add"].UpgradeValueBy(4m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int add = DV("Add", 6);
            if (OstyAlive)
            {
                int grew = GrowOstyMaxHp(add, 0);
                if (grew > 0) Owner.Osty.HealInternal(grew);
            }
            else await SummonOsty(ctx, add);
            ZLog.W("second helping add=" + add + " -> osty");
            Sync(ctx);
            await Task.CompletedTask;
        }
    }

    /// 群宴：召唤血肉（生命 24，升级 34）；血肉在场时改为叠加最大生命并回复等量
    public sealed class GrandBanquet : ZhijiCard
    {
        public GrandBanquet() : base(2, CardType.Skill, CardRarity.Uncommon, TargetType.Self) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Hp", 24m) };
        // 3.3.66：升级只加生命（24→34），不再叠加“费用 -1”；与 SummonGuest 的升级口径统一。
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Hp")) DynamicVars["Hp"].UpgradeValueBy(10m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            await SummonOsty(ctx, DV("Hp", 24));
            ZLog.W("grand banquet -> osty hp=" + DV("Hp", 24));
            Sync(ctx);
            await Task.CompletedTask;
        }
    }

    /// 血宴：按目标流血层数回复生命
    public sealed class BloodFeast : ZhijiCard
    {
        public override bool DotStyle => true;
        public BloodFeast() : base(1, CardType.Skill, CardRarity.Uncommon, TargetType.AnyEnemy) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
        {
            new DynamicVar("Base", 2m),
            new DynamicVar("Max", 15m)
        };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Base")) DynamicVars["Base"].UpgradeValueBy(1m);
            if (DynamicVars.ContainsKey("Max")) DynamicVars["Max"].UpgradeValueBy(5m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int bleed = 0;
            try { bleed = play.Target != null ? play.Target.GetPowerAmount<BleedPower>() : 0; } catch { }
            int heal = System.Math.Min(DV("Max", Up ? 20 : 15), DV("Base", 2) + bleed / 3);
            await CreatureCmd.Heal(Owner.Creature, heal, true);
            ZLog.W("blood feast bleed=" + bleed + " heal=" + heal);
            Sync(ctx);
        }
    }

    /// 血雾：对全体敌人施加流血
    public sealed class BloodMist : ZhijiCard
    {
        public override bool DotStyle => true;
        public BloodMist() : base(1, CardType.Skill, CardRarity.Common, TargetType.AllEnemies) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Bleed", 3m) };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Bleed")) DynamicVars["Bleed"].UpgradeValueBy(2m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            var cs = Owner.Creature != null ? Owner.Creature.CombatState : null;
            if (cs != null && cs.Enemies != null)
            {
                foreach (var e in cs.Enemies)
                {
                    if (e == null || e.IsDead) continue;
                    await ApplyBleed(ctx, e, DV("Bleed", Up ? 5 : 3));
                }
            }
            ZLog.W("blood mist applied");
            Sync(ctx);
        }
    }

    /// 越割越深：本场战斗施加的流血额外 +50%（可叠加）
    public sealed class Deepen : ZhijiCard
    {
        public override bool DotStyle => true;
        public const int MaxStacks = 6;   // 3.3.56：无上限 +50%/层 会滚出不可控伤害，最多 6 层（+300%）
        public Deepen() : base(1, CardType.Skill, CardRarity.Rare, TargetType.Self) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[] { new DynamicVar("Percent", 50m) };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Percent")) DynamicVars["Percent"].UpgradeValueBy(50m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int cur = Owner.Creature.GetPowerAmount<BloodThirstPower>();
            int add = System.Math.Min(Up ? 2 : 1, System.Math.Max(0, MaxStacks - cur));
            if (add > 0) await PowerCmd.Apply<BloodThirstPower>(ctx, Owner.Creature, add, Owner.Creature, this, false);
            else ZLog.W("deepen capped at " + MaxStacks);
            ZLog.W("deepen thirst=" + Owner.Creature.GetPowerAmount<BloodThirstPower>() + " added=" + add);
            Sync(ctx);
        }
    }

    // ===== 幼年卡池扩充（⑥：多吃原版机制）=====

    /// 龇牙：施加虚弱与易伤，并积攒搏动
    public sealed class Snarl : ZhijiCard
    {
        public Snarl() : base(1, CardType.Skill, CardRarity.Common, TargetType.AnyEnemy) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
        {
            new DynamicVar("Weak", 2m),
            new DynamicVar("Vuln", 2m),
            new DynamicVar("Pulse", 3m)
        };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Weak")) DynamicVars["Weak"].UpgradeValueBy(1m);
            if (DynamicVars.ContainsKey("Vuln")) DynamicVars["Vuln"].UpgradeValueBy(1m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            if (play.Target != null)
            {
                await PowerCmd.Apply<WeakPower>(ctx, play.Target, DV("Weak", Up ? 3 : 2), Owner.Creature, this, false);
                await PowerCmd.Apply<VulnerablePower>(ctx, play.Target, DV("Vuln", Up ? 3 : 2), Owner.Creature, this, false);
            }
            St.AddPulse(3);
            ZLog.W("snarl weak/vuln applied");
            Sync(ctx);
        }
    }

    /// 撕扯：伤害 + 若目标有易伤则额外流血并抽 1（3.3.66：配合血刺/龇牙的易伤收益牌）
    public sealed class Tear : ZhijiCard
    {
        public override bool DotStyle => true;
        public Tear() : base(1, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
        {
            new DamageVar(7m, ValueProp.Move),
            new DynamicVar("Bleed", 3m)
        };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Bleed")) DynamicVars["Bleed"].UpgradeValueBy(2m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int v; float m = RollDice(out v);
            await Hit(ctx, play, play.Target, ScaleDamage((int)(DV("Damage", 7) * m), play.Target), "vfx/vfx_attack_slash");
            OnKillBonus(play.Target);
            bool vuln = false;
            try { vuln = play.Target != null && !play.Target.IsDead && play.Target.GetPowerAmount<VulnerablePower>() > 0; } catch { }
            if (vuln)
            {
                await ApplyBleed(ctx, play.Target, DV("Bleed", 3));
                try { await MegaCrit.Sts2.Core.Commands.CardPileCmd.Draw(ctx, 1, Owner); } catch { }
            }
            ZLog.W("tear vuln=" + vuln + " bleed=" + (vuln ? DV("Bleed", 3) : 0) + " draw=" + (vuln ? 1 : 0));
            Sync(ctx);
        }
    }

    /// 血之回响：抽牌，并按本场流血触发次数额外抽（每4次+1，最多+2）
    public sealed class EchoOfBlood : ZhijiCard
    {
        public override bool DotStyle => true;
        public EchoOfBlood() : base(1, CardType.Skill, CardRarity.Rare, TargetType.Self) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
        {
            new DynamicVar("Extra", 2m)
        };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Extra")) DynamicVars["Extra"].UpgradeValueBy(1m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int extra = System.Math.Min(DV("Extra", Up ? 3 : 2), St.BleedTicks / 4);
            await CardPileCmd.Draw(ctx, 1m + extra, Owner);
            ZLog.W("echo of blood ticks=" + St.BleedTicks + " draw=" + (1 + extra));
            Sync(ctx);
        }
    }

    /// 咀嚼：0 费轻攻击并积攒搏动
    /// 3.3.103（P2 #10）：由 1 费 6 伤改为 0 费 4 伤 + 3 搏动——旧版同费同稀有度被初始牌驱力
    /// （1 费 8 伤 + 5 搏动，爆击 +2、击杀回 2/3 血）严格支配；0 费后与收拾残局（0 费 5 挡 + 3 搏动）对称。
    public sealed class Chew : ZhijiCard
    {
        public Chew() : base(0, CardType.Attack, CardRarity.Common, TargetType.AnyEnemy) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new[]
        {
            new DamageVar(4m, ValueProp.Move),
            new DynamicVar("Pulse", 3m)
        };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Pulse")) DynamicVars["Pulse"].UpgradeValueBy(1m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            int v; float m = RollDice(out v);
            await Hit(ctx, play, play.Target, ScaleDamage((int)(DV("Damage", 4) * m), play.Target), "vfx/vfx_attack_slash");
            OnKillBonus(play.Target);
            St.AddPulse(DV("Pulse", Up ? 4 : 3));
            Sync(ctx);
        }
    }

    /// 缠舌：施加虚弱并抽牌
    public sealed class TangledTongue : ZhijiCard
    {
        public TangledTongue() : base(1, CardType.Skill, CardRarity.Uncommon, TargetType.AnyEnemy) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new DynamicVar[]
        {
            new DynamicVar("Weak", 2m),
            new DynamicVar("Draw", 1m)
        };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Weak")) DynamicVars["Weak"].UpgradeValueBy(1m);
            if (DynamicVars.ContainsKey("Draw")) DynamicVars["Draw"].UpgradeValueBy(1m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            if (play.Target != null)
                await PowerCmd.Apply<WeakPower>(ctx, play.Target, DV("Weak", Up ? 3 : 2), Owner.Creature, this, false);
            await CardPileCmd.Draw(ctx, DV("Draw", Up ? 2 : 1), Owner);
            ZLog.W("tangled tongue drawn");
            Sync(ctx);
        }
    }

    /// 收拾残局：获得格挡与搏动（低费防守填充）
    public sealed class Cleanup : ZhijiCard
    {
        public Cleanup() : base(0, CardType.Skill, CardRarity.Common, TargetType.Self) { }
        protected override IEnumerable<DynamicVar> CanonicalVars => new[]
        {
            new BlockVar(5m, ValueProp.Move),
            new DynamicVar("Pulse", 3m)
        };
        protected override void OnCustomUpgrade()
        {
            if (DynamicVars.ContainsKey("Pulse")) DynamicVars["Pulse"].UpgradeValueBy(1m);
        }
        protected override async Task OnPlay(PlayerChoiceContext ctx, CardPlay play)
        {
            CountUse(play);
            await CreatureCmd.GainBlock(Owner.Creature, DV("Block", 5), ValueProp.Move, play, false);
            St.AddPulse(DV("Pulse", Up ? 4 : 3));
            Sync(ctx);
        }
    }
}
