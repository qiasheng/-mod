using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Saves.Runs;
using MegaCrit.Sts2.Core.ValueProps;

namespace Zhiji
{
    /// 血肉高跷：每回合开始+4搏动；变身额外+25自助餐
    public sealed class FleshStilts : RelicModel
    {
        // 3.3.86：初始遗物应为 Starter（与原版 BurningBlood 等一致）。旧实现是 Rare，会留在
        // RelicGrabBag 里被 LargeCapsule/遗物奖励重复抽出（初始遗物复制、ZhijiRunFlags 不同步）。
        // Starter 不进抓取袋/奖励/商店；新一局由 StartingRelics 正常发放；旧档已持有的遗物不受影响。
        public override RelicRarity Rarity => RelicRarity.Starter;

        // 3.3.56：局内一次性标记随存档持久化（孵化已见/红神之心已完成/眷属已成长）。
        // FleshStilts 是初始遗物、每局必然存在，SavedProperty 会随 SerializableRelic.Props 写入
        // current_run.save 并在读档时自动回填；不用额外文件，也不依赖玩家实例内存。
        [SavedProperty(SerializationCondition.SaveIfNotTypeDefault)]
        public int ZhijiRunFlags { get; set; }

        // 3.3.98（并行审计第三批 A-P0 #1）：事件给的「下一场战斗开始时」资源也要跨存档。
        // 事件发生在战斗外，AfterSetUpCombat 会把 Hunger/Feast 清零；把待结转值挂在必然存在的
        // 初始遗物上，读档后开战前再注入。0 值按默认省略，旧档没有这两个字段时自动为 0。
        [SavedProperty(SerializationCondition.SaveIfNotTypeDefault)]
        public int ZhijiCarryHunger { get; set; }
        [SavedProperty(SerializationCondition.SaveIfNotTypeDefault)]
        public int ZhijiCarryFeast { get; set; }
        // 3.3.98：收获（Harvest）每次打出永久 +2 自助餐；run 级成长，逐场战斗开始注入。
        [SavedProperty(SerializationCondition.SaveIfNotTypeDefault)]
        public int ZhijiFeastGrowth { get; set; }
        // 3.3.109：饥约等级快照（0=关；1–5 级，见 docs/优化/饥约-实现设计.md）。
        // 新局由 RunSetUpPostfix 写入；读档随遗物恢复；旧档没有该字段 → 0（饥约关闭）。
        [SavedProperty(SerializationCondition.SaveIfNotTypeDefault)]
        public int ZhijiContract { get; set; }
    }

    /// 血色舞台：自助餐增伤+1且无上限；变身后每回合结束失去4生命
    public sealed class CrimsonStage : RelicModel
    {
        public override RelicRarity Rarity => RelicRarity.Rare;
    }

    /// 血玉酒杯：每回合开始时，若敌人身上有流血，回复 3 点生命
    public sealed class BloodGoblet : RelicModel
    {
        public override RelicRarity Rarity => RelicRarity.Uncommon;
    }

    /// 餐刀：每回合开始时回复 2 点生命（稳定续航）
    public sealed class CarvingKnife : RelicModel
    {
        public override RelicRarity Rarity => RelicRarity.Common;
    }

    /// 无尽餐盘：每次变身时自助餐 +6，并保留至多 10 点替身（3.3.103 P2 #9 重做：旧版 +6 被同池同稀有度
    /// 猩红面甲 +10 严格支配；现在改走“保留替身”这条独立轴，见 State.Evolve）
    public sealed class EndlessPlate : RelicModel
    {
        public override RelicRarity Rarity => RelicRarity.Rare;
    }

    /// 黄金寿衣：永久保持幼年形态，封印无休止饥饿与变身；流血无上限、每回合只掉 1 层
    public sealed class GoldenShroud : RelicModel
    {
        public override RelicRarity Rarity => RelicRarity.Rare;
    }

    /// 血肉砧板（DOT 流）：每次施加流血额外 +2，流血上限提高到 120；引爆伤害 +50%
    public sealed class BleedBoard : RelicModel
    {
        public override RelicRarity Rarity => RelicRarity.Uncommon;
    }

    /// 失控之心：永久红神，牌组获得「失控」附魔（仅孵化事件获得，3.3.69 起稀有度为 Event）
    public sealed class UnboundHeart : RelicModel
    {
        // 3.3.69（O-47）：与红神之心一致，事件专属遗物统一显示 Event；不影响掉落池（本就不在任何 RelicPool）。
        public override RelicRarity Rarity => RelicRarity.Event;
    }

    /// 饱食之胃：每回合第一次失去生命时，回复其一半（3.3.59 起入池，去重改用 ZhijiState.SatedTurn）
    public sealed class SatedStomach : RelicModel
    {
        public override RelicRarity Rarity => RelicRarity.Uncommon;
    }

    /// 红神之心：血肉进化为红神眷属（第二层事件奖励）
    public sealed class RedGodHeart : RelicModel
    {
        public override RelicRarity Rarity => RelicRarity.Event;
    }

    /// 残影斗篷：闪避概率 +5%
    public sealed class ShadowCloak : RelicModel
    {
        public override RelicRarity Rarity => RelicRarity.Common;
    }

    /// 残影风铃（闪避流，3.3.72）：每回合第一次闪避成功时，抽 1 张牌。
    /// 触发在 ModEntry.LoseHpPrefix 的玩家闪避成功分支（dryRun/自伤 BypassStand 不触发；
    /// 血肉自身闪避不触发，卡面写“你”）；每回合去重走 ZhijiState.DodgeChimeTurn（逐战斗重置）。
    public sealed class AfterimageChime : RelicModel
    {
        public override RelicRarity Rarity => RelicRarity.Uncommon;
    }

    /// 旧镰刀：每场战斗开始获得 10 点收割
    public sealed class OldScythe : RelicModel
    {
        public override RelicRarity Rarity => RelicRarity.Common;
    }

    /// 回刃石（收割流）：每场战斗第一次回合开始 +10 收割；收割之镰结算后保留 1/3 收割值（向下取整）
    public sealed class Reapstone : RelicModel
    {
        public override RelicRarity Rarity => RelicRarity.Rare;
    }

    /// 干粮袋：战斗开始饥饿 -20，回复 4 生命（稳一手，不急着变身）
    public sealed class RationBag : RelicModel
    {
        public override RelicRarity Rarity => RelicRarity.Common;
    }

    /// 卑贱钱袋：战斗第一回合开始获得 1 层卑贱之物
    public sealed class VilePurse : RelicModel
    {
        public override RelicRarity Rarity => RelicRarity.Common;
    }

    /// 饿钟：每回合开始饥饿 +1
    public sealed class HungerBell : RelicModel
    {
        public override RelicRarity Rarity => RelicRarity.Uncommon;
    }

    /// 卑贱王冠：每场战斗开始获得 2 层卑贱之物
    public sealed class VileCrown : RelicModel
    {
        public override RelicRarity Rarity => RelicRarity.Uncommon;
    }

    /// 卑贱怀表：每回合第一张卑贱卡额外 +1 层
    public sealed class VileWatch : RelicModel
    {
        public override RelicRarity Rarity => RelicRarity.Rare;
    }

    /// 血之漏斗：每回合第一张施加流血的牌额外 +1
    public sealed class BloodFunnel : RelicModel
    {
        public override RelicRarity Rarity => RelicRarity.Uncommon;
    }

    /// 漆黑餐巾：战斗第一回合对所有敌人施加 2 层流血
    public sealed class BlackNapkin : RelicModel
    {
        public override RelicRarity Rarity => RelicRarity.Common;
    }

    /// 猩红圣痕：红神形态每回合开始 +1 自助餐（3.3.103 P2 #9：Rare→Uncommon，与 Rare 的战纹章 +2 分层，
    /// 不再同池同稀有度被严格支配；事件来源照旧）
    public sealed class Stigmata : RelicModel
    {
        public override RelicRarity Rarity => RelicRarity.Uncommon;
    }

    /// 血契之钉：每场战斗第一次施加流血额外 +2
    public sealed class BloodNail : RelicModel
    {
        public override RelicRarity Rarity => RelicRarity.Common;
    }

    /// 战纹章：红神形态每回合 +2 自助餐
    public sealed class WarSigil : RelicModel
    {
        public override RelicRarity Rarity => RelicRarity.Rare;
    }

    /// 守纹章：红神形态每回合 +3 格挡
    public sealed class GuardSigil : RelicModel
    {
        public override RelicRarity Rarity => RelicRarity.Uncommon;
    }

    /// 均衡纹章（3.3.65）：红神·均形态每回合开始攻防计数各 +1，并获得 2 点格挡。
    /// 补齐战/守/均三形态各自的纹章；均形态以攻防计数成长，所以纹章也沿这条轴设计。
    public sealed class BalanceSigil : RelicModel
    {
        public override RelicRarity Rarity => RelicRarity.Uncommon;
    }

    /// 猩红面甲：变身时额外获得 10 点自助餐
    public sealed class CrimsonVisor : RelicModel
    {
        public override RelicRarity Rarity => RelicRarity.Rare;
    }

    /// 血之沙漏：战斗第一回合对当前生命最高的敌人施加 4 层流血（3.3.59 O-10：与漆黑餐巾区分）
    public sealed class BloodHourglass : RelicModel
    {
        public override RelicRarity Rarity => RelicRarity.Common;
    }

    /// 猩红摇篮：每场战斗开始 +3 搏动；红神形态每回合开始 +2 格挡；回合结束场上流血总层数 ≥10 时 +5 搏动
    public sealed class CrimsonCradle : RelicModel
    {
        public override RelicRarity Rarity => RelicRarity.Rare;
    }

    /// 开饭铃（召唤流）：召唤血肉时生命上限额外 +10；血肉每回合的基础咬击 +4（3.3.61 起重回遗物池）
    public sealed class DinnerBell : RelicModel
    {
        public override RelicRarity Rarity => RelicRarity.Uncommon;
    }

    /// 先见之匣（3.3.85，闪避流 · 预判回收件）：战斗开始时获得 1 层【预判】。
    /// 由 OnCombatSetUp 统一发放（与猩红摇篮/卑贱王冠同一入口）；之后由 LoseHpPrefix 受击或【预兆】消耗。
    public sealed class ForeseeCharm : RelicModel
    {
        public override RelicRarity Rarity => RelicRarity.Uncommon;
    }
}
