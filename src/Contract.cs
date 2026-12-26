using System;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;

namespace Zhiji
{
    /// <summary>
    /// 3.3.109（P1）：吱咿专属难度契约「饥约」0–5 级。叠在原生晋升（0–10 级）之上，0 级=现状。
    /// 规则/公式/测试见 docs/优化/饥约-实现设计.md（实现记录 §13）。
    /// 局内唯一事实来源 = 初始遗物 FleshStilts.ZhijiContract（新局由 RunSetUpPostfix 快照，读档随遗物恢复）；
    /// 跨局选择/解锁存 user://zhiji_prefs.json 的 contractLevel / contractUnlocked。
    /// </summary>
    public static class ZhijiContract
    {
        public const int MaxLevel = 5;
        public const int DefaultUnlocked = 1;

        // 公共：每级开战在场敌人最大生命 +4%（5 级 +20%，向上取整，一次计算）
        public const decimal EnemyHpPerLevel = 0.04m;

        // 1 级「薄餐」：起始金币 99→75；自建事件与饭馆换牌金币在晋升之后逐次再 ×0.75（向下取整）
        public const int ThinMealGold = 75;
        public const decimal ThinMealMult = 0.75m;

        // 2 级「饥肠」：幼年饥饿自伤 6%→7%（有血肉仍减半）；变身转化与遗物赠餐减半
        public const double BaseSelfK = 0.06;
        public const double HungryGutSelfK = 0.07;
        public const int BasePulseDiv = 2;
        public const int HungryGutPulseDiv = 4;
        public const int BaseStandDiv = 4;
        public const int HungryGutStandDiv = 8;

        // 3 级「慢宴」：红神形态每回合抽牌 5→4（额外抽牌与变身手牌不变）
        public const int BaseRedHandSize = 5;
        public const int SlowBanquetRedHandSize = 4;

        // 4 级「血祭」：每次「童年的终结」变身失去当前生命 10%（向上取整、至少留 1）；回落治疗 1/2→1/4
        public const decimal BloodRiteHpPct = 0.10m;

        // 5 级「无归」：药水栏 −1（最低 1，与晋升 4 级叠加）；红神回落不再回血（全体伤害仍保底 15）
        public const int NoReturnMinPotion = 1;

        /// 玩家可见标签（选人页开关 / Jmc 设置选项 / 日志）。
        public static readonly string[] Names =
        {
            "关", "1 级 薄餐", "2 级 饥肠", "3 级 慢宴", "4 级 血祭", "5 级 无归"
        };

        static int _warnedNoRelic;

        public static int Clamp(int lv) => lv <= 0 ? 0 : (lv >= MaxLevel ? MaxLevel : lv);
        public static bool ThinMeal(int lv) => Clamp(lv) >= 1;
        public static bool HungryGut(int lv) => Clamp(lv) >= 2;
        public static bool SlowBanquet(int lv) => Clamp(lv) >= 3;
        public static bool BloodRite(int lv) => Clamp(lv) >= 4;
        public static bool NoReturn(int lv) => Clamp(lv) >= 5;
        public static string LabelOf(int lv) => Names[Clamp(lv)];

        /// 开战在场敌人最大生命：baseMaxHp + ceil(baseMaxHp × 0.04 × lv)（5 级 +20%）；0 级或非正数原样返回。
        public static int EnemyMaxHp(int lv, int baseMaxHp)
        {
            if (lv <= 0 || baseMaxHp <= 0) return baseMaxHp;
            return baseMaxHp + (int)System.Math.Ceiling(baseMaxHp * EnemyHpPerLevel * Clamp(lv));
        }

        /// 幼年饥饿自伤系数：6%→7%（2 级起），有血肉在场再 ×0.5；封顶 8% 由调用方处理。
        public static double SelfK(int lv, bool hasPet)
            => (HungryGut(lv) ? HungryGutSelfK : BaseSelfK) * (hasPet ? 0.5 : 1.0);

        /// 红神每回合抽牌数：3 级起 4，否则 5。
        public static int RedHandDraw(int lv) => SlowBanquet(lv) ? SlowBanquetRedHandSize : BaseRedHandSize;

        /// 遗物变身赠餐：8/6/10 → 4/3/5（2 级起一律减半）。
        public static int RelicGift(int lv, int baseGift) => HungryGut(lv) ? baseGift / 2 : baseGift;

        /// 变身转化：搏动/2 + 替身/4 → 2 级起 搏动/4 + 替身/8（各自整数除法）。
        public static int FeastsFromConvert(int lv, int pulse, int standConverted)
        {
            int p = pulse / (HungryGut(lv) ? HungryGutPulseDiv : BasePulseDiv);
            int s = standConverted / (HungryGut(lv) ? HungryGutStandDiv : BaseStandDiv);
            return p + s;
        }

        /// 血祭扣血：ceil(hp × 10%)，至少 1，且至少留 1 点生命；hp ≤ 1 或未到 4 级返回 0。
        public static int BloodRiteCost(int lv, int hp)
        {
            if (!BloodRite(lv) || hp <= 1) return 0;
            int cost = (int)System.Math.Ceiling(hp * BloodRiteHpPct);
            if (cost < 1) cost = 1;
            if (cost > hp - 1) cost = hp - 1;
            return cost;
        }

        /// 红神回落治疗：0–3 级 missing/2；4 级 missing/4；5 级 0（全体伤害保底 15 由调用方处理）。
        public static int RevertHeal(int lv, int missing)
        {
            if (missing <= 0) return 0;
            int c = Clamp(lv);
            if (c >= 5) return 0;
            if (c >= 4) return missing / 4;
            return missing / 2;
        }

        /// 药水栏：5 级起 −1，最低 1。
        public static int PotionSlotsAfter(int lv, int current)
            => (NoReturn(lv) && current > NoReturnMinPotion) ? current - 1 : current;

        static FleshStilts FindRelic(Player p)
        {
            try
            {
                if (p != null && p.Relics != null)
                    foreach (var r in p.Relics) if (r is FleshStilts s) return s;
            }
            catch { }
            return null;
        }

        /// 当前局冻结的饥约等级（读 FleshStilts.ZhijiContract）；旧档/无遗物 → 0。
        public static int LevelOf(Player p)
        {
            try
            {
                var s = FindRelic(p);
                if (s == null)
                {
                    if (p != null && System.Threading.Interlocked.Exchange(ref _warnedNoRelic, 1) == 0)
                        ZLog.W("contract: no FleshStilts -> level 0");
                    return 0;
                }
                return Clamp(s.ZhijiContract);
            }
            catch { return 0; }
        }

        /// 新局快照：写到 FleshStilts.ZhijiContract；成功返回 true。只在 RunSetUpPostfix（新局）调用。
        public static bool Snapshot(Player p, int lv)
        {
            try
            {
                var s = FindRelic(p);
                if (s == null) return false;
                s.ZhijiContract = Clamp(lv);
                return true;
            }
            catch { return false; }
        }

        /// 血祭（4 级）：失去当前生命 10%（向上取整、至少留 1）。直接 SetCurrentHpInternal，
        /// 不走 LoseHpInternal：不触发闪避/替身/预判/受击+3 搏动/饱食之胃，也不会致死。
        public static int ApplyBloodRite(Player p)
        {
            try
            {
                if (p == null || p.Creature == null) return 0;
                int lv = LevelOf(p);
                if (!BloodRite(lv)) return 0;
                int hp = (int)p.Creature.CurrentHp;
                int cost = BloodRiteCost(lv, hp);
                if (cost <= 0)
                {
                    ZLog.W("contract blood rite cost=0 hp=" + hp + " (lv=" + lv + ")");
                    return 0;
                }
                p.Creature.SetCurrentHpInternal(hp - cost);
                ZLog.W("contract blood rite cost=" + cost + " hp=" + hp + " -> " + (int)p.Creature.CurrentHp + " (lv=" + lv + ")");
                return cost;
            }
            catch (Exception e) { ZLog.W("contract blood rite fail " + e.Message); return 0; }
        }

        /// 供 t:contract / 启动日志使用的一行文本（有玩家时带 run 快照）。
        public static string StateLine(Player p)
        {
            try
            {
                ZhijiPrefs.Load();
                int sel = Clamp(ZhijiPrefs.ContractLevel);
                int unlocked = ZhijiPrefs.ContractUnlocked;
                if (unlocked < 1) unlocked = 1;
                if (unlocked > MaxLevel) unlocked = MaxLevel;
                string s = "level=" + sel + " unlocked=" + unlocked + " select=" + sel + " label=" + LabelOf(sel);
                if (p != null)
                {
                    int run = LevelOf(p);
                    s += " run=" + run + " runLabel=" + LabelOf(run);
                }
                return s;
            }
            catch (Exception e) { return "state fail " + e.Message; }
        }
    }
}
