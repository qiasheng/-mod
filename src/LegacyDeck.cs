namespace Zhiji
{
    /// <summary>
    /// 3.3.114（O-80）：旧档牌组 ID 迁移的纯决策规则（无游戏依赖，供 V1 审计直接调用）。
    ///
    /// v0.115.0 起原版新增 `CARD.BRACE`，与 3.3.61 之前的吱咿「蓄势」同 ID。读档时模型已无法区分
    /// 两者；3.3.86 之前吱咿初始牌组固定含 `STRIKE_IRONCLAD`/`DEFEND_IRONCLAD`，而 v0.115 后从
    /// 奖励/商店拿到的原版 Brace 所在牌组不会再含旧铁甲基础牌。因此：
    ///   - 同一牌组快照里存在旧铁甲基础牌（legacy fingerprint）时，才把 `BRACE` 视为旧吱咿蓄势迁移；
    ///   - 否则保留为原版 Brace（不误改玩家拿到的原版卡）。
    /// 旧档若已用掉全部旧基础牌又保留了 `CARD.BRACE`，会落到“保留原版”的安全侧（记录在 O-80）。
    /// </summary>
    public static class LegacyDeckRules
    {
        public const string IroncladStrike = "STRIKE_IRONCLAD";
        public const string IroncladDefend = "DEFEND_IRONCLAD";
        public const string LegacyBrace = "BRACE";

        public static bool IsLegacyBasic(string entry)
            => entry == IroncladStrike || entry == IroncladDefend;

        /// <summary>旧吱咿存档指纹：牌组里至少有一张旧铁甲基础牌。</summary>
        public static bool HasLegacyFingerprint(bool hasIroncladStrike, bool hasIroncladDefend)
            => hasIroncladStrike || hasIroncladDefend;

        /// <summary>
        /// 返回 `entry` 的迁移目标；不可迁移或不应迁移时返回 null。
        /// `BRACE` 仅在旧档指纹成立时迁移，避免把 v0.115 原版 Brace 改成吱咿蓄势。
        /// </summary>
        public static string TargetOf(string entry, bool legacyFingerprint)
        {
            switch (entry)
            {
                case IroncladStrike: return "ZHIJI_STRIKE";
                case IroncladDefend: return "ZHIJI_DEFEND";
                case LegacyBrace: return legacyFingerprint ? "ZHIJI_BRACE" : null;
                default: return null;
            }
        }
    }
}
