using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Characters;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Models.PotionPools;
using MegaCrit.Sts2.Core.Models.RelicPools;

namespace Zhiji
{
    public sealed class ZhijiCardPool : CardPoolModel
    {
        public override string Title => "zhiji";
        public override string EnergyColorName => "ironclad";
        public override string CardFrameMaterialPath => "card_frame_red";
        public override Color DeckEntryCardColor => new Color("B01818");
        public override Color EnergyOutlineColor => new Color("7A1010");
        public override bool IsColorless => false;

        // 3.3.95（红队 P1 #9）：卡池硬校验。C<T>() 失败不再静默返回 null 混入池子：
        // 记录到 _missingModels、GenerateAllCards 过滤 null 并输出 generated x/y；
        // 启动与 t:poolcount 调 ValidateRuntime() 断言期望模型/三稀有度/Basic+Strike+Defend/无 vanilla。
        static readonly List<string> _missingModels = new List<string>();
        static int _expectedCardModels = -1;
        public static IReadOnlyList<string> MissingModels => _missingModels;
        public static int ExpectedCardModels => _expectedCardModels;

        static void RecordMissing(string name)
        {
            try { lock (_missingModels) { if (!_missingModels.Contains(name)) _missingModels.Add(name); } } catch { }
        }

        protected override System.Collections.Generic.IEnumerable<CardModel> FilterThroughEpochs(
            MegaCrit.Sts2.Core.Unlocks.UnlockState unlockState, System.Collections.Generic.IEnumerable<CardModel> cards)
        {
            // 红神卡（贪食/存在的缺失/收获）只通过变身获得，不进卡池奖励
            // 3.3.95（红队 P1 #9）：null 过滤并计数；三稀有度缺失只报错，不再从原列表兜底回填
            // （旧兜底只看 RedGod，会把 ChildhoodEnd / HungerFeast 重新塞回奖励池，且掩盖模型缺失）。
            var list = new System.Collections.Generic.List<CardModel>();
            int skippedNull = 0, skippedRed = 0, skippedSpecial = 0;
            var rarSeen = new HashSet<CardRarity>();
            foreach (var c in cards)
            {
                if (c == null) { skippedNull++; continue; }
                var z = c as ZhijiCard;
                if (z != null && z.RedGod) { skippedRed++; continue; }   // 红神卡只通过变身获得
                if (c is ChildhoodEnd) { skippedSpecial++; continue; }    // 饥饿满100自动发放
                if (c is HungerFeast) { skippedSpecial++; continue; }     // 作弊卡只在初始牌组，不进奖励
                list.Add(c);
                rarSeen.Add(c.Rarity);
            }
            var missingRarities = new List<string>();
            foreach (var rar in new[] { CardRarity.Common, CardRarity.Uncommon, CardRarity.Rare })
                if (!rarSeen.Contains(rar)) missingRarities.Add(rar.ToString());
            ZLog.W("pool reward filter in=" + (cards != null ? cards.Count() : -1) + " out=" + list.Count
                + " skippedNull=" + skippedNull + " redGod=" + skippedRed + " special=" + skippedSpecial
                + " rarities=" + (missingRarities.Count == 0 ? "ok" : "missing[" + string.Join(",", missingRarities) + "]"));
            return list;
        }

        // 取模型容错：取不到记录缺失并返回 null（由 GenerateAllCards 过滤；ValidateRuntime 会报错）
        static CardModel C<T>() where T : CardModel
        {
            try
            {
                var m = ModelDb.Card<T>();
                if (m == null) { RecordMissing(typeof(T).Name); ZLog.W("pool card missing " + typeof(T).Name); }
                return m;
            }
            catch (Exception e)
            {
                RecordMissing(typeof(T).Name);
                ZLog.W("pool card missing " + typeof(T).Name + ": " + e.GetBaseException().Message);
                return null;
            }
        }

        protected override CardModel[] GenerateAllCards()
        {
            var raw = new CardModel[]
            {
                // 3.3.86：自有 Basic 打击/防御（Strike/Defend 标签）——LargeCapsule 等原版逻辑会按标签找它们
                C<ZhijiStrike>(),
                C<ZhijiDefend>(),
                C<Drive>(),
                C<DriveGuard>(),
                C<Escape>(),
                C<EscapeCover>(),
                C<PulseAid>(),
                C<PulseStrike>(),
                C<ChildhoodEnd>(),
                C<Prepare>(),
                C<Suture>(),
                C<Siphon>(),
                C<Gluttony>(),
                C<TheMissing>(),
                C<Harvest>(),
                C<FleshRend>(),
                C<FleshWall>(),
                C<BalanceBlade>(),
                C<BloodRage>(),
                C<BloodLance>(),
                C<Poise>(),
                C<HungerFeast>(),
                C<BloodBank>(),
                C<GluttonRite>(),
                C<ReapRite>(),
                C<Glean>(),
                C<ThornBloom>(),
                C<Nourish>(),
                C<SanguineDebt>(),
                C<FeastFork>(),
                C<Forage>(),
                C<ZhijiBrace>(),
                C<StrengthOffering>(),
                C<GreedySearch>(),
                C<SlitThroat>(),
                C<BloodLet>(),
                C<BloodDebt>(),
                C<ThousandBlades>(),
                C<Detonate>(),
                C<BloodFeast>(),
                C<BloodMist>(),
                C<Deepen>(),
                C<Snarl>(),
                C<Tear>(),
                C<EchoOfBlood>(),
                C<Chew>(),
                C<TangledTongue>(),
                C<Cleanup>(),
                C<BloodPact>(),
                C<BloodSurge>(),
                C<BloodSpike>(),
                C<Coagulate>(),
                C<BloodRain>(),
                C<BloodRepay>(),
                C<BleedInstinct>(),
                C<HungerRhythm>(),
                C<VileResonance>(),
                C<HungerPact>(),
                C<GluttonInstinct>(),
                C<BloodEcho>(),
                C<BloodVessel>(),
                C<BleedSeep>(),
                C<ReapScythe>(),
                // 3.3.81：收割流补强（防御件 + 每回合引擎）
                C<ReapGuard>(),
                C<AutumnHarvest>(),
                C<VileLoop>(),
                C<FeastCall>(),
                C<FeedGuest>(),
                C<DineTogether>(),
                C<SacrificeGuest>(),
                C<MultiplyGuest>(),
                C<FeastFinale>(),
                C<SummonGuest>(),
                C<SecondHelping>(),
                C<GrandBanquet>(),   // 3.3.20：召唤流终结技（5 费，随召唤加成减费）
                C<ProtectGuest>(),
                C<DevourGuest>(),
                C<LullabyGuest>(),
                C<BloodTide>(),
                C<DodgeInstinct>(),
                C<DodgeStep>(),
                C<FleshPounce>(),
                C<RelentlessBite>(),
                C<BloodClaw>(),
                C<CommandGuest>(),
                C<Dismember>(),
                C<BloodResonance>(),
                C<GiantGrowth>(),
                C<LeftoverUse>(),
                C<UnboundBite>(),
                C<UnboundGluttony>(),
                C<UnboundFeast>(),
                C<UnboundRoar>(),
                C<VileBrand>(),
                C<VileWhisper>(),
                C<VileBulwark>(),
                C<VileOffering>(),
                C<VileEnd>(),
                C<VileReckoning>(),
                C<HungerEcho>(),
                C<FeastEve>(),
                // 3.3.71：闪避流补全（回旋/影袭/影返）
                C<DodgeWhirl>(),
                C<ShadowStrike>(),
                C<DodgeRetort>(),
                // 3.3.84：闪避流第三轮——「预判」（下一次受伤必定闪避）
                C<Foretell>(),
                // 3.3.85：闪避流第四轮——「预兆」（消耗 1 层预判换第二段伤害 + 抽 1）
                C<Omen>()
            };
            _expectedCardModels = raw.Length;
            var list = new List<CardModel>(raw.Length);
            foreach (var x in raw) if (x != null) list.Add(x);
            ZLog.W("pool generated cards=" + list.Count + "/" + raw.Length
                + " missing=[" + string.Join(",", _missingModels) + "]");
            return list.ToArray();
        }

        /// <summary>3.3.95（红队 P1 #9）：运行期硬校验——期望模型全部生成、无 null/非吱咿、三稀有度、
        /// Basic+Strike / Basic+Defend 标签齐全。返回单行摘要；ok=False 时 problems 列出失败项。</summary>
        public static string ValidateRuntime()
        {
            try
            {
                var pool = ModelDb.CardPool<ZhijiCardPool>();
                if (pool == null) return "ok=False problems=[pool-null]";
                var cards = pool.AllCards != null ? pool.AllCards.ToList() : new List<CardModel>();
                int total = cards.Count;
                int nulls = cards.Count(c => c == null);
                var nonNull = cards.Where(c => c != null).ToList();
                int vanilla = nonNull.Count(c => !(c is ZhijiCard));
                int common = 0, uncommon = 0, rare = 0, basic = 0;
                bool hasStrike = false, hasDefend = false;
                foreach (var c in nonNull)
                {
                    if (c.Rarity == CardRarity.Common) common++;
                    else if (c.Rarity == CardRarity.Uncommon) uncommon++;
                    else if (c.Rarity == CardRarity.Rare) rare++;
                    else if (c.Rarity == CardRarity.Basic) basic++;
                    if (c.Rarity == CardRarity.Basic)
                    {
                        try
                        {
                            var tags = c.Tags;
                            if (tags != null)
                            {
                                if (tags.Contains(CardTag.Strike)) hasStrike = true;
                                if (tags.Contains(CardTag.Defend)) hasDefend = true;
                            }
                        }
                        catch { }
                    }
                }
                int typeCount = typeof(ZhijiCard).Assembly.GetTypes()
                    .Count(t => !t.IsAbstract && typeof(ZhijiCard).IsAssignableFrom(t));
                var problems = new List<string>();
                if (total != typeCount) problems.Add("total!=types(" + total + "/" + typeCount + ")");
                if (_expectedCardModels >= 0 && total != _expectedCardModels) problems.Add("total!=expected(" + total + "/" + _expectedCardModels + ")");
                if (nulls != 0) problems.Add("null=" + nulls);
                if (vanilla != 0) problems.Add("vanilla=" + vanilla);
                if (common <= 0) problems.Add("no-common");
                if (uncommon <= 0) problems.Add("no-uncommon");
                if (rare <= 0) problems.Add("no-rare");
                if (!hasStrike) problems.Add("no-basic-strike");
                if (!hasDefend) problems.Add("no-basic-defend");
                if (_missingModels.Count > 0) problems.Add("missing=" + string.Join("/", _missingModels));
                return "cards=" + total + " expected=" + (_expectedCardModels >= 0 ? _expectedCardModels.ToString() : "?")
                    + " types=" + typeCount + " null=" + nulls + " vanilla=" + vanilla
                    + " common=" + common + " uncommon=" + uncommon + " rare=" + rare + " basic=" + basic
                    + " strike=" + (hasStrike ? 1 : 0) + " defend=" + (hasDefend ? 1 : 0)
                    + " ok=" + (problems.Count == 0)
                    + (problems.Count > 0 ? " problems=[" + string.Join(",", problems) + "]" : "");
            }
            catch (Exception e) { return "ok=False problems=[exception:" + e.GetBaseException().Message + "]"; }
        }
    }

    public sealed class ZhijiRelicPool : RelicPoolModel
    {
        public override string EnergyColorName => "ironclad";
        public override Color LabOutlineColor => new Color("A01818");

        // 3.3.95（红队 P1 #9）：遗物池空值兜底 + 硬校验。R<T>() 失败记录缺失并返回 null，
        // GenerateAllRelics 过滤 null；ValidateRuntime() 核对期望数量/稀有度/初始遗物/无 null。
        static readonly List<string> _missingRelics = new List<string>();
        static int _expectedRelicModels = -1;
        public static IReadOnlyList<string> MissingModels => _missingRelics;
        public static int ExpectedRelicModels => _expectedRelicModels;

        static void RecordMissing(string name)
        {
            try { lock (_missingRelics) { if (!_missingRelics.Contains(name)) _missingRelics.Add(name); } } catch { }
        }

        static RelicModel R<T>() where T : RelicModel
        {
            try
            {
                var m = ModelDb.Relic<T>();
                if (m == null) { RecordMissing(typeof(T).Name); ZLog.W("pool relic missing " + typeof(T).Name); }
                return m;
            }
            catch (Exception e)
            {
                RecordMissing(typeof(T).Name);
                ZLog.W("pool relic missing " + typeof(T).Name + ": " + e.GetBaseException().Message);
                return null;
            }
        }

        protected override IEnumerable<RelicModel> GenerateAllRelics()
        {
            var raw = new RelicModel[]
            {
                R<FleshStilts>(),
                R<CrimsonStage>(),
                R<BloodGoblet>(),
                R<CarvingKnife>(),
                R<EndlessPlate>(),
                R<GoldenShroud>(),   // 也可作为稀有遗物随机获得（多渠道）
                R<BleedBoard>(),
                R<CrimsonCradle>(),
                R<BloodNail>(),
                R<CrimsonVisor>(),
                R<BloodHourglass>(),
                R<WarSigil>(),
                R<GuardSigil>(),
                R<BalanceSigil>(),
                R<RationBag>(),
                R<OldScythe>(),
                R<Reapstone>(),
                R<Stigmata>(),
                R<BloodFunnel>(),
                R<BlackNapkin>(),
                R<VileCrown>(),
                R<VileWatch>(),
                R<VilePurse>(),
                R<HungerBell>(),
                // 3.3.59（O-03 决策）：两件定义已久但从未入池的遗物现在可正常获得；
                // 饱食之胃的逐回合标记已改为 ZhijiState.SatedTurn（随战斗重置），见 ModEntry SatedStomach 钩子。
                R<SatedStomach>(),
                R<ShadowCloak>(),
                // 3.3.72：闪避流遗物——每回合第一次闪避成功抽 1 张牌（Uncommon，普通遗物池可获）
                R<AfterimageChime>(),
                // 3.3.85：闪避流遗物——战斗开始 1 层预判（Uncommon，普通遗物池可获）
                R<ForeseeCharm>(),
                // 3.3.61（O-14/O-03）：召唤流统一到 Osty 后，开饭铃以正常召唤遗物回归（+10 生命 / 基础咬击 +4）
                R<DinnerBell>()
            };
            _expectedRelicModels = raw.Length;
            var list = new List<RelicModel>(raw.Length);
            foreach (var x in raw) if (x != null) list.Add(x);
            ZLog.W("pool generated relics=" + list.Count + "/" + raw.Length
                + " missing=[" + string.Join(",", _missingRelics) + "]");
            return list;
        }

        /// <summary>3.3.95（红队 P1 #9）：遗物池运行期硬校验——期望模型全部生成、无 null/非吱咿、
        /// 初始（Starter）遗物 1 件、普通/罕见/稀有均有、三纹章齐全。</summary>
        public static string ValidateRuntime()
        {
            try
            {
                var pool = ModelDb.RelicPool<ZhijiRelicPool>();
                if (pool == null) return "ok=False problems=[pool-null]";
                var relics = pool.AllRelics != null ? pool.AllRelics.ToList() : new List<RelicModel>();
                int total = relics.Count;
                int nulls = relics.Count(r => r == null);
                var nonNull = relics.Where(r => r != null).ToList();
                int nonZhiji = 0, common = 0, uncommon = 0, rare = 0, starter = 0, other = 0;
                bool war = false, guard = false, balance = false;
                foreach (var r in nonNull)
                {
                    if (r.GetType().Namespace != "Zhiji") nonZhiji++;
                    switch (r.Rarity)
                    {
                        case RelicRarity.Common: common++; break;
                        case RelicRarity.Uncommon: uncommon++; break;
                        case RelicRarity.Rare: rare++; break;
                        case RelicRarity.Starter: starter++; break;
                        default: other++; break;
                    }
                    var n = r.GetType().Name;
                    if (n == "WarSigil") war = true;
                    else if (n == "GuardSigil") guard = true;
                    else if (n == "BalanceSigil") balance = true;
                }
                int typeCount = typeof(ZhijiRelicPool).Assembly.GetTypes()
                    .Count(t => !t.IsAbstract && typeof(RelicModel).IsAssignableFrom(t) && t.Namespace == "Zhiji");
                var problems = new List<string>();
                if (_expectedRelicModels >= 0 && total != _expectedRelicModels) problems.Add("total!=expected(" + total + "/" + _expectedRelicModels + ")");
                // 事件遗物 2 件（RedGodHeart/UnboundHeart）不进普通池：池内数量应 = 类型总数 - 2
                if (typeCount - 2 != total) problems.Add("total!=types-2(" + total + "/" + (typeCount - 2) + ")");
                if (nulls != 0) problems.Add("null=" + nulls);
                if (nonZhiji != 0) problems.Add("nonzhiji=" + nonZhiji);
                if (starter != 1) problems.Add("starter=" + starter);
                if (common <= 0) problems.Add("no-common");
                if (uncommon <= 0) problems.Add("no-uncommon");
                if (rare <= 0) problems.Add("no-rare");
                if (!war || !guard || !balance) problems.Add("sigils-missing");
                if (_missingRelics.Count > 0) problems.Add("missing=" + string.Join("/", _missingRelics));
                return "relics=" + total + " expected=" + (_expectedRelicModels >= 0 ? _expectedRelicModels.ToString() : "?")
                    + " types=" + typeCount + " null=" + nulls + " common=" + common + " uncommon=" + uncommon
                    + " rare=" + rare + " starter=" + starter + " other=" + other
                    + " sigils=" + (war ? 1 : 0) + (guard ? 1 : 0) + (balance ? 1 : 0)
                    + " ok=" + (problems.Count == 0)
                    + (problems.Count > 0 ? " problems=[" + string.Join(",", problems) + "]" : "");
            }
            catch (Exception e) { return "ok=False problems=[exception:" + e.GetBaseException().Message + "]"; }
        }
    }

    public sealed class Zhiji : CharacterModel
    {
        public override Color NameColor => new Color("B01818");
        public override CharacterGender Gender => CharacterGender.Feminine;
        protected override CharacterModel UnlocksAfterRunAs => null;
        public override int StartingHp => 132;   // 最大生命 132（开局满血）
        public override int StartingGold => 99;
        public override int MaxEnergy => 3;

        public override CardPoolModel CardPool => ModelDb.CardPool<ZhijiCardPool>();
        // 3.3.90（第 33 轮）：自有药水池（4 瓶），不再复用铁甲药水池（身份泄露 R34-07 / O-72）。
        // 旧档药水格里的原版药水 ID 不变，读档后仍可使用/丢弃；新掉落改走本池 + SharedPotionPool。
        public override PotionPoolModel PotionPool => ModelDb.PotionPool<ZhijiPotionPool>();
        public override RelicPoolModel RelicPool => ModelDb.RelicPool<ZhijiRelicPool>();

        public override IEnumerable<CardModel> StartingDeck
        {
            get
            {
                var arr = StarterCards();
                try { ZLog.W("StartingDeck called -> n=" + arr.Count); } catch { }
                return arr;
            }
        }

        static readonly System.Collections.Generic.List<CardModel> _starter = new System.Collections.Generic.List<CardModel>();
        static System.Collections.Generic.List<CardModel> StarterCards()
        {
            _starter.Clear();
            var list = new CardModel[]
        {
            // 常规起点：3 打击 + 3 防御 + 2 张专属（构筑空间留给奖励/商店/事件）
            // 3.3.86：改用自有 Basic 打击/防御（Basic + Strike/Defend 标签，进 ZhijiCardPool）；
            // 旧档牌组里的 STRIKE_IRONCLAD/DEFEND_IRONCLAD 仍可正常使用（原版卡未删除）。
            ModelDb.Card<ZhijiStrike>(),
            ModelDb.Card<ZhijiStrike>(),
            ModelDb.Card<ZhijiStrike>(),
            ModelDb.Card<ZhijiDefend>(),
            ModelDb.Card<ZhijiDefend>(),
            ModelDb.Card<ZhijiDefend>(),
            ModelDb.Card<Drive>(),
            ModelDb.Card<PulseAid>(),
            // 3.3.33（W1）：初始牌组 8 -> 12 张：小牌组里"3打3防转起来"太稳，抽到单张强牌概率也过高
            ModelDb.Card<Drive>(),
            ModelDb.Card<PulseAid>(),
            ModelDb.Card<ZhijiBrace>(),
            ModelDb.Card<FeedGuest>()
            };
            foreach (var c in list) if (c != null) _starter.Add(c);
            return _starter;
        }

        public override IReadOnlyList<RelicModel> StartingRelics => new[] { ModelDb.Relic<FleshStilts>() };

        public override string CharacterSelectSfx => "event:/sfx/characters/ironclad/ironclad_select";
        public override string CharacterTransitionSfx => "event:/sfx/ui/wipe_ironclad";

        public override float AttackAnimDelay => 0.15f;
        public override float CastAnimDelay => 0.25f;
        public override List<string> GetArchitectAttackVfx() => new List<string> { "vfx/vfx_attack_slash" };
    }
}
