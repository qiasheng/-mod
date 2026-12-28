using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;

namespace Zhiji
{
    /// <summary>
    /// 3.3.19：玩家偏好（user://zhiji_prefs.json）。目前只有变身演出。
    /// 3.3.93：改为三态「开 / 2x / 关」（AnimMode 0/1/2），可由 JmcModLib 模组设置
    /// （ZhijiSettingsBridge）、选人页开关（CharPatches）与 t:anim 调试命令共同读写。
    /// AnimOn/AnimSpeed 保留为兼容字段：旧档只有 animOn/animSpeed 时仍能正确还原。
    /// 3.3.94：新增「角色动态」（MotionMode 0=完整/1=精简/2=关闭），同一偏好文件与同一设置桥；
    /// 老档没有 motionMode 时默认 0（完整），行为与 3.3.93 完全一致。
    /// </summary>
    public static class ZhijiPrefs
    {
        const string Path = "user://zhiji_prefs.json";
        public static bool AnimOn = true;     // 变身动画是否播放（由 AnimMode 派生，保留兼容）
        public static int AnimSpeed = 1;      // 1 = 正常，2 = 两倍速（由 AnimMode 派生，保留兼容）
        public static int MotionMode = 0;     // 3.3.94：角色动态 0=完整（默认）/1=精简/2=关闭
        // 3.3.109：饥约（吱咿专属难度契约，0=关；1–5 级，见 docs/优化/饥约-实现设计.md）。
        // 1 级默认开放；通关 N 级解锁 N+1（RunManager.OnEnded postfix）。旧 prefs 缺键按 0 / 1。
        public static int ContractLevel = 0;     // 上次选择 0..min(5, ContractUnlocked)
        public static int ContractUnlocked = 1;  // 已解锁最高等级 1..5
        // 3.3.115（并行内容提案 P0）：「第一课」新手提示（profile 级一次性引导，5 条）。
        // guide 掩码位：1=首战 T1、2=首次空放/首次饥饿、4=饥饿≥50、8=首次 Evolve、16=首次奖励屏。
        // 旧 prefs 缺键默认 GuideOn=true、GuideMask=0（仍会首次触发）；关闭/AutoSlay 时不消耗位。
        public static bool GuideOn = true;
        public static int GuideMask = 0;
        static bool _loaded;

        // 3.3.110（QA a53w10）：从多余字段/空白/负号中读取有符号整数；旧实现只攒 '0'..'9'
        // 会跳过 '-'，把 "contractLevel":-3 误读成 3。缺键/非数字仍返回 false（保持旧默认）。
        static bool TryReadSignedInt(string txt, string key, out int val)
        {
            val = 0;
            try
            {
                int idx = txt.IndexOf(key);
                if (idx < 0) return false;
                int colon = txt.IndexOf(':', idx);
                if (colon < 0) return false;
                int i = colon + 1;
                while (i < txt.Length && (txt[i] == ' ' || txt[i] == '\t' || txt[i] == '\n' || txt[i] == '\r')) i++;
                int sign = 1;
                if (i < txt.Length && txt[i] == '-') { sign = -1; i++; }
                else if (i < txt.Length && txt[i] == '+') { i++; }
                var sb = new System.Text.StringBuilder();
                for (; i < txt.Length; i++)
                {
                    char ch = txt[i];
                    if (ch >= '0' && ch <= '9') sb.Append(ch);
                    else break;
                }
                int v;
                if (sb.Length == 0 || !int.TryParse(sb.ToString(), out v)) return false;
                val = sign * v;
                return true;
            }
            catch { return false; }
        }

        /// <summary>三态：0=关（完全跳过），1=开（原速），2=2x（两倍速）。</summary>
        public static int AnimMode
        {
            get { return !AnimOn ? 0 : (AnimSpeed >= 2 ? 2 : 1); }
            set
            {
                int m = value <= 0 ? 0 : (value >= 2 ? 2 : 1);
                AnimOn = m != 0;
                AnimSpeed = m >= 2 ? 2 : 1;
            }
        }

        public static void Load()
        {
            if (_loaded) return;
            _loaded = true;
            try
            {
                var gp = Godot.ProjectSettings.GlobalizePath(Path);
                if (!System.IO.File.Exists(gp)) return;
                var txt = System.IO.File.ReadAllText(gp);
                // 3.3.93：优先读 animMode（0/1/2）；老档只有 animOn/animSpeed 时走旧解析。
                int mode = -1;
                int iMode = txt.IndexOf("animMode");
                if (iMode >= 0)
                {
                    int colon = txt.IndexOf(':', iMode);
                    if (colon > 0)
                    {
                        var sbM = new System.Text.StringBuilder();
                        for (int i = colon + 1; i < txt.Length; i++)
                        {
                            char ch = txt[i];
                            if (ch >= '0' && ch <= '9') sbM.Append(ch);
                            else if (sbM.Length > 0) break;
                        }
                        int vm;
                        if (int.TryParse(sbM.ToString(), out vm)) mode = vm;
                    }
                }
                if (mode >= 0)
                {
                    AnimMode = mode;
                }
                else
                {
                    int iOn = txt.IndexOf("animOn");
                    if (iOn >= 0) AnimOn = txt.IndexOf("false", iOn) != iOn + 8 && !txt.Substring(iOn, System.Math.Min(24, txt.Length - iOn)).Contains("false");
                    int iSp = txt.IndexOf("animSpeed");
                    if (iSp >= 0)
                    {
                        int colon = txt.IndexOf(':', iSp);
                        if (colon > 0)
                        {
                            var sb = new System.Text.StringBuilder();
                            for (int i = colon + 1; i < txt.Length; i++)
                            {
                                char ch = txt[i];
                                if (ch >= '0' && ch <= '9') sb.Append(ch);
                                else if (sb.Length > 0) break;
                            }
                            int v;
                            if (int.TryParse(sb.ToString(), out v)) AnimSpeed = v >= 2 ? 2 : 1;
                        }
                    }
                }
                // 3.3.94：角色动态（0=完整 / 1=精简 / 2=关闭）；老档缺省 0。
                int iMot = txt.IndexOf("motionMode");
                if (iMot >= 0)
                {
                    int colonM = txt.IndexOf(':', iMot);
                    if (colonM > 0)
                    {
                        var sbMot = new System.Text.StringBuilder();
                        for (int i = colonM + 1; i < txt.Length; i++)
                        {
                            char ch = txt[i];
                            if (ch >= '0' && ch <= '9') sbMot.Append(ch);
                            else if (sbMot.Length > 0) break;
                        }
                        int vm2;
                        if (int.TryParse(sbMot.ToString(), out vm2)) MotionMode = vm2 <= 0 ? 0 : (vm2 >= 2 ? 2 : 1);
                    }
                }
                // 3.3.109：饥约选择/解锁（缺省 0 / 1；越界一律钳制，不崩）。
                int vCL;
                if (TryReadSignedInt(txt, "contractLevel", out vCL)) ContractLevel = vCL;
                int vCU;
                if (TryReadSignedInt(txt, "contractUnlocked", out vCU)) ContractUnlocked = vCU;
                if (ContractUnlocked < 1) ContractUnlocked = 1;
                if (ContractUnlocked > 5) ContractUnlocked = 5;
                if (ContractLevel < 0) ContractLevel = 0;
                if (ContractLevel > ContractUnlocked) ContractLevel = ContractUnlocked;
                // 3.3.115：新手提示开关/掩码（旧 prefs 缺省 true / 0；损坏/越界钳制，不崩）。
                int iGO = txt.IndexOf("guideOn");
                if (iGO >= 0)
                {
                    int colonGO = txt.IndexOf(':', iGO);
                    if (colonGO > 0)
                    {
                        string restGO = txt.Substring(colonGO + 1, System.Math.Min(16, txt.Length - colonGO - 1)).TrimStart();
                        if (restGO.StartsWith("false", StringComparison.OrdinalIgnoreCase)) GuideOn = false;
                        else if (restGO.StartsWith("true", StringComparison.OrdinalIgnoreCase)) GuideOn = true;
                    }
                }
                int vGM;
                if (TryReadSignedInt(txt, "\"guide\"", out vGM)) GuideMask = vGM;
                if (GuideMask < 0) GuideMask = 0;
                if (GuideMask > 0x1F) GuideMask = 0x1F;
                ZLog.W("prefs loaded mode=" + AnimMode + " animOn=" + AnimOn + " speed=" + AnimSpeed + " motion=" + MotionMode
                    + " contract=" + ContractLevel + "/" + ContractUnlocked
                    + " guide=" + (GuideOn ? "on" : "off") + " guideMask=" + GuideMask);
            }
            catch (Exception e) { ZLog.W("prefs load fail " + e.Message); }
        }

        public static void Save()
        {
            try
            {
                var gp = Godot.ProjectSettings.GlobalizePath(Path);
                var json = "{\"animMode\":" + AnimMode + ",\"animOn\":" + (AnimOn ? "true" : "false") + ",\"animSpeed\":" + AnimSpeed + ",\"motionMode\":" + MotionMode
                    + ",\"contractLevel\":" + ContractLevel + ",\"contractUnlocked\":" + ContractUnlocked
                    + ",\"guide\":" + GuideMask + ",\"guideOn\":" + (GuideOn ? "true" : "false") + "}";
                System.IO.File.WriteAllText(gp, json);
                ZLog.W("prefs saved " + json);
            }
            catch (Exception e) { ZLog.W("prefs save fail " + e.Message); }
        }
    }

    public enum ZhijiForm { Normal = 0, RedGod = 1 }

    // 红神三形态：由幼年期"进攻/防守"操作次数决定
    public enum RedForm { War = 0, Guard = 1, Balance = 2 }

    /// 战斗内资源状态（按玩家分离）
    public class ZhijiState
    {
        public ZhijiForm Form = ZhijiForm.Normal;
        public int Pulse;        // 搏动
        public int Hunger;       // 无休止饥饿 0..100
        public int Feast;        // 自助餐
        public int Stand;        // 戏服替身 0..20
        public int Craving;      // 迫切饥饿
        public int Debt;         // 自助餐透支债务（回合结束扣血）
        public System.Collections.Generic.List<string> SavedHand = new System.Collections.Generic.List<string>();
        public int Reap;         // 收割值 0~100，红神形态累积
        public bool PendingRevert;
        public bool AutoPlayPending; // 大招结束后待回落
        public int LastBleed;    // 上回合敌人流血总量（用于"流血增长给搏动"）
        public bool GotEndCard;  // 本场战斗是否已发放「童年的终结」
        public bool GuideSawEmptyPlay; // 3.3.115（P0）：本局是否已出现「空放/对自己打出」（CountUse 守卫；仅引导用）
        public int GuideReadyTurn = -1; // 3.3.115（P0 复核）：本场已确认「玩家可操作」的回合号（能量>0 后置；①②③ 触发门槛）
        public bool AutoPlayHeld; // 3.3.115 测试台：t:auto:pending 挂起 AutoPlayPending 不被 TryConsumeAutoPlay 消费（仅调试）
        public bool EndCardAllowed = true;
        public bool GoldShroud;
        public int BleedTicks;
        public int FunnelTurn = -1;
        public int VileWatchTurn = -1;
        public bool VileCrownApplied;
        public int BleedEchoTurn = -1;
        public int LastInitTurn = -1;
        public bool MinionDeathExploded;
        public bool OstySummonPending; // 3.3.63：失控自动复活的引擎召唤是异步的，完成前不要把陈旧的 1 血占位 Osty 当真
        public bool Vassal;
        public bool RedHeartPending;   // 第二层「红神之心」事件待出现
        public bool RedHeartDone;      // 本局是否已完成红神之心事件
        public bool VassalFreeRevive;
        public bool DeathHandled;
        public bool DinerSeen;     // 本局是否已经把阴暗饭馆塞进第一层事件位
        public bool Restoring;   // 回落幼年、正在归还手牌（此期间禁止红神牌转化）
        public bool HpInit;      // 开局 72/132：第一次进战斗时把当前血量压到 72
        public int AtkCount;      // 对敌人出牌次数
        public int SummonBuff;    // 3.3.19：给召唤物加成的次数（用于「万灵盛宴」减费）
        public const int StandCap = 20; // 3.3.83：戏服替身上限（HUD 与 AddPulse 共用同一常量）
        public int VileExtraTurns; // 3.3.56：本场战斗已通过卑贱之物获得的额外回合数（上限 2）
        public int SatedTurn = -1; // 3.3.59：饱食之胃本战斗最近一次触发回复的回合号（-1 未触发；逐战斗重置）
        public int LastHpBefore = -1; // 3.3.98：本次受伤前生命（饱食之胃按实际掉血结算；逐次重置）
        public int DodgeChimeTurn = -1; // 3.3.72：残影风铃本战斗最近一次触发抽牌的回合号（-1 未触发；逐战斗重置）
        public int StandHungerTurn = -2; // 3.3.98：替身吸收额外 +10 饥饿每回合仅一次（-2=未触发；逐战斗重置）
        public int EndTurnGuardTurn = -1; // 3.3.106（第六波 P1）：EndOfTurnCleanup 每回合被引擎调用两次（FlushPlayerHand + EndEnemyTurnInternal），记录已处理的回合号，整段回合末效果只生效一次；逐战斗重置
        public int CarryHunger;   // 3.3.98：事件奖励的待结转饥饿（开战清零后注入下一场战斗）
        public int CarryFeast;    // 3.3.98：事件奖励的待结转自助餐（开战清零后注入下一场战斗）
        public int FeastGrowth;   // 3.3.98：收获的永久自助餐成长（每场战斗开始继承）
        public int DefCount;      // 对自己/空放出牌次数
        public RedForm RForm = RedForm.Balance;   // 当前红神形态（变身时按 Atk/Def 决定）

        public void AddPulse(int n)
        {
            Pulse += n;
            if (n > 0) Stand = Math.Min(StandCap, Stand + System.Math.Max(1, n / 2));   // 替身积累减速：随搏动半速增长（消耗搏动时不再增长）
            int gained = Pulse / 4;   // 每 4 点搏动转 1 点饥饿
            if (gained > 0)
            {
                Pulse -= gained * 4;
                AddHunger(gained);
            }
        }

        // 3.3.98（A-P0 #2）：替身消耗返还的搏动只走饥饿转化，不再反过来累积替身。
        // 旧实现用 AddPulse 返还 10 搏动 → +5 替身，5 层消耗后原样补回，替身永不减少。
        public void AddPulseNoStand(int n)
        {
            Pulse += n;
            int gained = Pulse / 4;
            if (gained > 0)
            {
                Pulse -= gained * 4;
                AddHunger(gained);
            }
        }

        public void AddHunger(int n)
        {
            Hunger = Math.Min(100, Math.Max(0, Hunger + n));
            int c = Hunger / 10;
            if (c > Craving) Craving = c;
        }

        public void AddFeast(int n) { Feast += n; }

        // 3.3.81：收割值统一钳制在 0~100（秋收能力每回合的被动增长走这里；红神满 100 发大招仍由卡牌 GainReap 处理）
        public void AddReap(int n) { Reap = Math.Min(100, Math.Max(0, Reap + n)); }

        public void Evolve(Player p = null)
        {
            Form = ZhijiForm.RedGod;
            // 3.3.103（P2 #9）：无尽餐盘重做——变身时保留至多 10 点替身（不转化也不清零），另 +6 自助餐。
            // 旧版只有 +6，被同池同稀有度猩红面甲 +10 严格支配；保留替身走独立防御轴，不再可比。
            bool plate = false;
            try { plate = p != null && p.Relics != null && p.Relics.Any(r => r is EndlessPlate); } catch { }
            int keepStand = plate ? System.Math.Min(10, Stand) : 0;
            // 3.3.109 饥约 2 级「饥肠」：转化 /2→/4、/4→/8，遗物赠餐 8/6/10→4/3/5（0–1 级与旧值完全一致）。
            int contractLv = ZhijiContract.LevelOf(p);
            // 变身强度拆分：只转化一半搏动与四分之一替身，其余强度靠遗物/事件补
            Feast += ZhijiContract.FeastsFromConvert(contractLv, Pulse, Stand - keepStand);
            // 遗物：变身赠餐（统一在这里结算，卡牌与调试路径一致）
            try
            {
                if (p != null && p.Relics != null)
                {
                    if (p.Relics.Any(r => r is FleshStilts)) { int gS = ZhijiContract.RelicGift(contractLv, 8); Feast += gS; ZLog.W("evolve relic stilts +" + gS); }
                    if (plate) { int gP = ZhijiContract.RelicGift(contractLv, 6); Feast += gP; ZLog.W("evolve relic plate +" + gP + " keepStand=" + keepStand); }
                    if (p.Relics.Any(r => r is CrimsonVisor)) { int gV = ZhijiContract.RelicGift(contractLv, 10); Feast += gV; ZLog.W("evolve relic visor +" + gV); }
                }
            }
            catch { }
            Pulse = 0;
            Stand = keepStand;
            // 3.3.115（P0）：首次 Evolve → 引导 ④（真实卡牌与 t:evolve 调试路径都会触发并消耗位，文档注明）。
            try { ZhijiGuide.OnEvolve(p); } catch { }
        }
    }

    public static class ZhijiStore
    {
        // 弱引用关联：旧 Player 对象不再被静态字典长期持有
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Player, ZhijiState> Map
            = new System.Runtime.CompilerServices.ConditionalWeakTable<Player, ZhijiState>();

        public static ZhijiState Of(Player p)
        {
            if (p == null) return new ZhijiState();
            return Map.GetValue(p, _ => new ZhijiState());
        }

        // 3.3.98（A-P0 #1）：事件奖励的「下一场战斗开始时」饥饿/自助餐。
        // 事件房在战斗外，AfterSetUpCombat 开战清零；这里先记到状态并同步到初始遗物
        // FleshStilts 的 SavedProperty，确保事件后保存退出再读档也不会丢失。
        static FleshStilts CarryCarrier(Player p)
        {
            try
            {
                if (p == null || p.Relics == null) return null;
                foreach (var r in p.Relics) if (r is FleshStilts s) return s;
            }
            catch { }
            return null;
        }

        static void SyncCarryFromRelic(Player p, ZhijiState st)
        {
            var c = CarryCarrier(p);
            if (c == null || st == null) return;
            if (c.ZhijiCarryHunger > st.CarryHunger) st.CarryHunger = c.ZhijiCarryHunger;
            if (c.ZhijiCarryFeast > st.CarryFeast) st.CarryFeast = c.ZhijiCarryFeast;
        }

        public static void QueueEventHunger(Player p, int n)
        {
            if (p == null || n <= 0) return;
            var st = Of(p);
            SyncCarryFromRelic(p, st);
            st.CarryHunger += n;
            var c = CarryCarrier(p);
            if (c != null) c.ZhijiCarryHunger = st.CarryHunger;
            ZLog.W("event carry queued hunger=+" + n + " total=" + st.CarryHunger + " saved=" + (c != null));
        }

        public static void QueueEventFeast(Player p, int n)
        {
            if (p == null || n <= 0) return;
            var st = Of(p);
            SyncCarryFromRelic(p, st);
            st.CarryFeast += n;
            var c = CarryCarrier(p);
            if (c != null) c.ZhijiCarryFeast = st.CarryFeast;
            ZLog.W("event carry queued feast=+" + n + " total=" + st.CarryFeast + " saved=" + (c != null));
        }

        // 开战清零后调用：把上一事件积累的待结转资源注入本场战斗，并一次性清空（含遗物上的存档镜像）。
        public static void ApplyEventCarry(Player p)
        {
            if (p == null) return;
            var st = Of(p);
            SyncCarryFromRelic(p, st);
            int h = st.CarryHunger, f = st.CarryFeast;
            if (h <= 0 && f <= 0) return;
            st.CarryHunger = 0;
            st.CarryFeast = 0;
            var c = CarryCarrier(p);
            if (c != null) { c.ZhijiCarryHunger = 0; c.ZhijiCarryFeast = 0; }
            if (h > 0) st.AddHunger(h);
            if (f > 0) st.AddFeast(f);
            ZLog.W("event carry applied hunger=+" + h + " feast=+" + f + " -> hunger=" + st.Hunger + " feast=" + st.Feast);
        }

        // 3.3.98：收获（Harvest）每次打出永久 +2 自助餐——写入 run 级成长并镜像到初始遗物。
        public static void AddFeastGrowth(Player p, int n)
        {
            if (p == null || n <= 0) return;
            var st = Of(p);
            var c = CarryCarrier(p);
            int cur = st.FeastGrowth;
            if (c != null && c.ZhijiFeastGrowth > cur) cur = c.ZhijiFeastGrowth;
            st.FeastGrowth = cur + n;
            if (c != null) c.ZhijiFeastGrowth = st.FeastGrowth;
            ZLog.W("feast growth +" + n + " total=" + st.FeastGrowth + " saved=" + (c != null));
        }

        // 每场战斗开始：继承永久自助餐成长（不清零，区别于事件的一次性 CarryFeast）。
        public static void ApplyFeastGrowth(Player p)
        {
            if (p == null) return;
            var st = Of(p);
            var c = CarryCarrier(p);
            int g = st.FeastGrowth;
            if (c != null && c.ZhijiFeastGrowth > g) g = c.ZhijiFeastGrowth;
            if (g <= 0) return;
            st.FeastGrowth = g;
            st.AddFeast(g);
            ZLog.W("feast growth applied +" + g + " -> feast=" + st.Feast);
        }

        // 3.3.61：开饭铃对召唤生命的加成（当前血肉统一为 Osty；卡牌召唤与失控自动召唤共用）
        public static int DinnerBellBonus(Player p)
        {
            try
            {
                if (p != null && p.Relics != null && p.Relics.Any(r => r is DinnerBell)) return 10;
            }
            catch { }
            return 0;
        }

        // 3.3.67（O-39）：血肉最大生命上限——普通 60，持有红神之心的眷属 80。
        // 上限只约束之后的成长/召唤；旧档里已经超过上限的血肉保持原值，不回溯削减，
        // 避免读档时把 CurrentHp 截到更低上限造成异常。所有成长入口都走 GrowOstyMaxHp。
        public static bool HasRedGodHeart(Player p)
        {
            try { return p != null && p.Relics != null && p.Relics.Any(r => r is RedGodHeart); }
            catch { return false; }
        }

        public static int OstyMaxHpCap(Player p) => HasRedGodHeart(p) ? 80 : 60;

        // 3.3.71：闪避概率统一入口（基础 10% + 残影斗篷 5% + 闪避能力层数，上限 60%）。
        // 玩家受击、血肉替伤闪避、“影袭”的 20% 条件都读这里，避免三处公式各自漂移。
        public static int DodgeChance(Player p)
        {
            int chance = 10;
            try
            {
                if (p != null)
                {
                    if (p.Relics != null) foreach (var r in p.Relics) if (r is ShadowCloak) { chance += 5; break; }
                    if (p.Creature != null) chance += p.Creature.GetPowerAmount<DodgeChancePower>();
                }
            }
            catch { }
            return chance > 60 ? 60 : chance;
        }

        // 3.3.72：残影风铃——每回合第一次闪避成功时抽 1 张牌。
        // 返回 true 表示本次闪避应触发（并记录回合），false 表示没带遗物/本回合已触发/回合号无效。
        // 抽牌动作由调用方（LoseHpPrefix 的玩家闪避成功分支）执行；这里只负责条件与去重，
        // 方便 t:chimetest 用固定回合号做不依赖 RNG 的纯函数断言。
        public static bool TryDodgeChime(Player p, int turn)
        {
            try
            {
                if (p == null || turn < 0) return false;
                bool has = false;
                if (p.Relics != null) foreach (var r in p.Relics) if (r is AfterimageChime) { has = true; break; }
                if (!has) return false;
                var st = Of(p);
                if (st.DodgeChimeTurn == turn) return false;
                st.DodgeChimeTurn = turn;
                return true;
            }
            catch { return false; }
        }

        public static bool TryDodgeChime(Player p)
        {
            int turn = -1;
            try { turn = p != null && p.PlayerCombatState != null ? p.PlayerCombatState.TurnNumber : -1; } catch { }
            return TryDodgeChime(p, turn);
        }

        // 直接成长入口：add 受上限钳制；heal 总是按调用方给的数值结算（可为 0）。
        // 返回实际增加的最大生命（0 表示已在上限或血肉不在场）。
        public static int GrowOstyMaxHp(Player p, int add, int heal)
        {
            try
            {
                if (p == null || p.Osty == null || p.Osty.IsDead) return 0;
                int cap = OstyMaxHpCap(p);
                int cur = (int)p.Osty.MaxHp;
                int grow = System.Math.Max(0, System.Math.Min(add, cap - cur));
                if (grow > 0) p.Osty.SetMaxHpInternal(p.Osty.MaxHp + grow);
                if (heal > 0) p.Osty.HealInternal(heal);
                return grow;
            }
            catch { return 0; }
        }

        public static void ResetAll() { /* CWT 无法整体清空，随玩家对象回收自动释放 */ }

        // 每场战斗开始的临时标记清理
        public static void ResetCombat(Player p)
        {
            try
            {
                if (p == null) return;
                var st = Of(p);
                st.MinionDeathExploded = false;
                st.OstySummonPending = false;
                st.GotEndCard = false;
                st.EndCardAllowed = true;
                st.DeathHandled = false;
                st.AutoPlayPending = false;
                st.LastInitTurn = -1;
                st.FunnelTurn = -1;
                st.VileWatchTurn = -1;
                st.BleedEchoTurn = -1;
                st.VileExtraTurns = 0;
                st.SatedTurn = -1;
                st.LastHpBefore = -1;
                st.DodgeChimeTurn = -1;
                st.StandHungerTurn = -2;
                st.EndTurnGuardTurn = -1;
                // 每场战斗重置「每次战斗一次」的遗物标记
                try
                {
                    var pfx = p.GetHashCode() + "|";
                    foreach (var key in new[] { "old_scythe", "reapstone", "ration_bag", "vile_purse", "blood_hourglass", "black_napkin", "blood_nail" })
                        OnceFlags.Remove(pfx + key);
                }
                catch { }
            }
            catch { }
        }

        // 整局只生效一次的标记（按 Player 实例，新开一局自然重置）
        static readonly HashSet<object> OnceFlags = new HashSet<object>();
        public static bool HasOnce(object player, string key)
        {
            if (player == null) return true;
            return OnceFlags.Contains(player.GetHashCode() + "|" + key);
        }

        public static bool Once(object player, string key)
        {
            if (player == null) return true;
            var k = player.GetHashCode() + "|" + key;
            if (OnceFlags.Contains(k)) return true;
            OnceFlags.Add(k);
            return false;
        }

        public static void ClearOnce(object player, string key)
        {
            if (player == null) return;
            OnceFlags.Remove(player.GetHashCode() + "|" + key);
        }

        public static ZhijiForm CurrentForm()
        {
            try
            {
                var cm = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                var st = cm != null ? cm.DebugOnlyGetState() : null;
                if (st != null && st.Players != null && st.Players.Count > 0)
                    return Of(st.Players[0]).Form;
            }
            catch { }
            return ZhijiForm.Normal;
        }
    }

    /// <summary>
    /// 3.3.56：随存档持久化的局内标记。处理器是初始遗物「血肉高跷」上的
    /// [SavedProperty] 字段 ZhijiRunFlags（见 Relics.cs），玩家实例内存里的 OnceFlags
    /// 只作同会话兜底。这样保存退出/重开后，孵化事件不会重复触发领奖，眷属不会重复 +10 生命。
    /// </summary>
    public static class ZhijiRun
    {
        public const int HatchSeen = 1 << 0;      // 第一层「孵化完成」已做选择
        public const int RedHeartDone = 1 << 1;   // 第二层「红神之心」已完成
        public const int VassalGrown = 1 << 2;    // 红神之心带来的眷属 +10 最大生命已结算
        public const int DinerSeen = 1 << 3;      // 阴暗饭馆已被安排过（预留）
        public const int RedFeastDone = 1 << 4;   // 第三层「红神余宴」已完成（3.3.80）
        public const int HatchRefused = 1 << 5;   // 第一层「孵化完成」被拒绝（3.3.97：允许本幕晚签「孵化·余温」）
        public const int HatchLateDone = 1 << 6;  // 「孵化·余温」已完成（晚签或熄火，3.3.97）
        // 3.3.104（第五波 P2 #3）：区分“成功发放遗物”与“主动放弃”分支，供旧档安全迁移使用。
        // 旧档没有这两位，迁移不会据此清位（避免重开当年已选的熄火/剖胸/关门）；只有“新位=1 且
        // 遗物缺失”的损坏档才清位重领。仅在成功拿到 UnboundHeart / RedGodHeart 的分支置位。
        public const int HatchLateSigned = 1 << 7;   // 「孵化·余温」成功晚签并发放 UnboundHeart
        public const int RedHeartAccepted = 1 << 8;  // 「红神之心」成功领受并发放 RedGodHeart
        // 3.3.115（并行内容提案 P1）：第二幕「夜宵摊」已完成（3 选项任一结算成功才置位；失败/退出不置位）。
        // 注意：提案写 1<<7 已过期（1<<7/1<<8 已用于晚签/红心），这里用下一个空闲位 1<<9。
        public const int NightStallDone = 1 << 9;    // 「夜宵摊」已完成（3.3.115）

        static string KeyOf(int flag) => "runflag_" + flag;

        static FleshStilts StiltsOf(Player p)
        {
            try
            {
                if (p == null || p.Relics == null) return null;
                foreach (var r in p.Relics) if (r is FleshStilts s) return s;
            }
            catch { }
            return null;
        }

        public static bool Has(Player p, int flag)
        {
            try
            {
                if (p == null) return false;
                var s = StiltsOf(p);
                if (s != null && (s.ZhijiRunFlags & flag) != 0) return true;
                return ZhijiStore.HasOnce(p, KeyOf(flag));
            }
            catch { return false; }
        }

        public static void Set(Player p, int flag)
        {
            try
            {
                if (p == null) return;
                int n = 0;
                if (p.Relics != null)
                    foreach (var r in p.Relics)
                        if (r is FleshStilts s && (s.ZhijiRunFlags & flag) == 0)
                        {
                            s.ZhijiRunFlags |= flag;
                            n++;
                        }
                // 会话内兜底（遗物被替换/尚未挂在玩家身上时仍不重复）
                ZhijiStore.Once(p, KeyOf(flag));
                ZLog.W("runflag set " + flag + " on relics=" + n);
            }
            catch (Exception e) { ZLog.W("runflag set fail " + e.Message); }
        }

        // 仅供调试命令清除单一位（t:redfeast:reset / 测试事件多分支复用同一存档）。
        public static void Clear(Player p, int flag)
        {
            try
            {
                if (p == null) return;
                int n = 0;
                if (p.Relics != null)
                    foreach (var r in p.Relics)
                        if (r is FleshStilts s && (s.ZhijiRunFlags & flag) != 0)
                        {
                            s.ZhijiRunFlags &= ~flag;
                            n++;
                        }
                ZhijiStore.ClearOnce(p, KeyOf(flag));
                ZLog.W("runflag clear " + flag + " on relics=" + n);
            }
            catch (Exception e) { ZLog.W("runflag clear fail " + e.Message); }
        }
    }

    /// <summary>
    /// 3.3.101（第 43 轮，晋升提案 P0）：把游戏原生 Ascension 接入吱咿自有内容。
    /// 原生 1–10 级由引擎结算（敌人/精英、开局生命、药水格、诅咒、删牌涨价、稀有率、幕末双 Boss 等），
    /// 这里只补两处原生管不到的吱咿规则：
    ///   ① 第 7 级「稀缺」起关闭三处奖励注入（失控 1 槽定向、12% 流血兜底、20%/35% 流派兜底），
    ///      保留卡池过滤（只用吱咿卡池、未失控时剔除召唤/失控牌）、≥2 张自有牌保底与稀有上限 1；
    ///   ② 第 3 级「贫困」起，自建事件的固定金币与阴暗饭馆换牌金币 ×0.75（向下取整，与引擎
    ///      EncounterModel / OneOffSynchronizer 的 decimal*0.75 再 (int) 截断一致）。
    /// 不新增存档字段：等级直接读 RunState.AscensionLevel（旧档缺省 0，行为与 3.3.100 完全一致）。
    /// </summary>
    public static class AscScale
    {
        public const int PovertyLevel = 3;
        public const int ScarcityLevel = 7;
        public const decimal PovertyMult = 0.75m;

        /// 当前存档的进阶等级；非吱咿/无 RunState 时返回 0。
        public static int Of(Player pl)
        {
            try
            {
                if (pl == null || pl.RunState == null) return 0;
                return pl.RunState.AscensionLevel;
            }
            catch { return 0; }
        }

        public static bool Poverty(int asc) => asc >= PovertyLevel;
        public static bool NoInject(int asc) => asc >= ScarcityLevel;

        /// 自建事件固定金币：进阶 3 起 ×0.75，向下取整（0 或负数原样返回）。
        public static int EventGold(int asc, int baseGold)
        {
            if (baseGold <= 0) return baseGold;
            return Poverty(asc) ? (int)(baseGold * PovertyMult) : baseGold;
        }

        /// 阴暗饭馆换牌：每张非 DOT 幼年牌 35 金（整笔 ×张数后再 ×0.75）。
        public static int DinerPoints(int asc, int cards)
        {
            if (cards <= 0) return 0;
            int baseGold = cards * 35;
            return Poverty(asc) ? (int)(baseGold * PovertyMult) : baseGold;
        }

        // ===== 3.3.109 饥约 1 级「薄餐」：在晋升结果上再 ×0.75（逐次向下取整）=====
        // 逐次取整示例：base=60 → 进阶 3 得 45 → 饥约 1 得 33；base=25 → 18 → 13（不是 25×0.5625→14）。
        /// 自建事件固定金币（含饥约）：等价 EventGold(Of(pl), LevelOf(pl), baseGold)。
        public static int EventGold(Player pl, int baseGold)
            => EventGold(Of(pl), ZhijiContract.LevelOf(pl), baseGold);

        public static int EventGold(int asc, int contract, int baseGold)
        {
            int v = EventGold(asc, baseGold);
            if (v > 0 && ZhijiContract.ThinMeal(contract)) v = (int)(v * ZhijiContract.ThinMealMult);
            return v;
        }

        /// 阴暗饭馆换牌（含饥约）。
        public static int DinerPoints(Player pl, int cards)
            => DinerPoints(Of(pl), ZhijiContract.LevelOf(pl), cards);

        public static int DinerPoints(int asc, int contract, int cards)
        {
            int v = DinerPoints(asc, cards);
            if (v > 0 && ZhijiContract.ThinMeal(contract)) v = (int)(v * ZhijiContract.ThinMealMult);
            return v;
        }
    }

    /// 骰子伤害系统：1D6 + 搏动层数
    /// 5+ 爆击 ×1.5 / 3-4 正常 / 1-2 压制 ×0.5
    public static class Dice
    {
        static Random Rng = new Random();   // 3.3.111 A/B：Seed() 可重设（测试台）

        public static void Seed(int seed) { Rng = new Random(seed); }

        // 1d12：骰面 1~12，搏动最多 +3（AddPulse 每满 4 转 1 饥饿，余数 0..3），点数上限 12
        // 伤害倍率从 12%（1 点）线性到 150%（12 点）
        public static float Roll(int pulseBonus, out int value, out string label)
        {
            int die = Rng.Next(1, 13);
            int bonus = System.Math.Min(3, System.Math.Max(0, pulseBonus));
            value = System.Math.Min(12, die + bonus);
            float mult = 0.12f + (value - 1) * (1.38f / 11f);
            int pct = (int)System.Math.Round(mult * 100f);
            if (value >= 10) label = "爆击 " + pct + "%";
            else if (value >= 5) label = "命中 " + pct + "%";
            else label = "压制 " + pct + "%";
            ZLog.W("骰点 " + value + "(" + die + "+" + bonus + ") " + label + " x" + mult.ToString("0.00"));
            Visuals.ShowDice(value, label);
            return mult;
        }
    }

}
