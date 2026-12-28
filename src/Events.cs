using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;

namespace Zhiji
{

    // 事件选项兜底（3.3.11）：自建事件的选项回调是 fire-and-forget 的 async，
    // 一旦抛异常就不会调用 SetEventFinished → 玩家卡在选项页。
    // 规则：只有"抛异常"才强制结算；正常返回但没结算（商店/翻页）保持原样，只记日志。
    public static class EvGuard
    {
        // 3.3.106（第六波 P2 #3）：SetEventFinished 也按精确签名缓存唯一 1 参 LocString 重载。
        // 引擎未来新增重载时 GetMethod 会 AmbiguousMatchException；所有事件 Finish/ForceFinish
        // 共用这里（各事件类的 Finish 只剩一行委托），失败日志 evguard finish fail。
        static MethodInfo _setEventFinishedMi;
        // 3.3.110（B4）：把“精确签名选择”抽成可对任意类型探测的纯函数；
        // 真实 EventModel 走同一入口，t:evsig 的 overload 探针用带额外重载的合成类型验证
        // “多一个重载不会误选/不失配”（旧 GetMethod("SetEventFinished") 会 AmbiguousMatchException）。
        public static MethodInfo ResolveSetEventFinished(Type t)
        {
            try
            {
                if (t == null) return null;
                foreach (var m in t.GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
                {
                    if (m.Name != "SetEventFinished") continue;
                    var ps = m.GetParameters();
                    if (ps.Length == 1 && ps[0].ParameterType == typeof(LocString)) return m;
                }
            }
            catch { }
            return null;
        }

        static MethodInfo SetEventFinishedMethod()
        {
            if (_setEventFinishedMi != null) return _setEventFinishedMi;
            _setEventFinishedMi = ResolveSetEventFinished(typeof(MegaCrit.Sts2.Core.Models.EventModel));
            return _setEventFinishedMi;
        }

        sealed class OverloadProbeMulti
        {
            public void SetEventFinished(LocString a) { }
            public void SetEventFinished(LocString a, int extra) { }
        }
        sealed class OverloadProbeIntOnly { public void SetEventFinished(int a) { } }
        sealed class OverloadProbeStringOnly { public void SetEventFinished(string a) { } }

        public static string OverloadProbe()
        {
            bool ok = ResolveSetEventFinished(typeof(OverloadProbeMulti)) != null
                && ResolveSetEventFinished(typeof(OverloadProbeIntOnly)) == null
                && ResolveSetEventFinished(typeof(OverloadProbeStringOnly)) == null;
            // 反证：同一合成类型上旧的 GetMethod("SetEventFinished") 会因重载抛
            // AmbiguousMatchException；只有精确签名选择能同时处理“多一个重载”与误配。
            bool legacyThrows = false;
            try { typeof(OverloadProbeMulti).GetMethod("SetEventFinished"); }
            catch (AmbiguousMatchException) { legacyThrows = true; }
            return ok && legacyThrows ? "ok" : "bad";
        }

        public static void Finish(MegaCrit.Sts2.Core.Models.EventModel ev, string key)
        {
            try
            {
                if (ev == null) return;
                var m = SetEventFinishedMethod();
                if (m == null) { ZLog.W("evguard: SetEventFinished(1-arg) not found"); return; }
                m.Invoke(ev, new object[] { new LocString("events", key) });
            }
            catch (Exception e) { ZLog.W("evguard finish fail " + e.GetBaseException().Message); }
        }

        public static void ForceFinish(MegaCrit.Sts2.Core.Models.EventModel ev, string key)
        {
            Finish(ev, key);
        }

        // 3.3.106（第六波 P2 #3/#5）：测试探针，报告精确反射命中与候选数（应均为 1）。
        public static string SigInfo()
        {
            int nf = 0, ns = 0;
            try
            {
                foreach (var m in typeof(EventModel).GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
                {
                    var ps = m.GetParameters();
                    if (m.Name == "SetEventFinished" && ps.Length == 1 && ps[0].ParameterType == typeof(LocString)) nf++;
                    else if (m.Name == "SetEventState" && ps.Length == 2 && ps[0].ParameterType == typeof(LocString)
                        && ps[1].ParameterType == typeof(System.Collections.Generic.IEnumerable<EventOption>)) ns++;
                }
            }
            catch { }
            return "finish=" + (SetEventFinishedMethod() != null ? "SetEventFinished/1" : "-")
                + " finishMatches=" + nf
                + " state=" + (SetEventStateMethod() != null ? "SetEventState/2" : "-")
                + " stateMatches=" + ns
                + " overload=" + OverloadProbe();
        }

        public static Func<Task> Wrap(MegaCrit.Sts2.Core.Models.EventModel ev, string fallbackKey, string tag, Func<Task> body)
        {
            return async () =>
            {
                bool failed = false;
                try { await body(); }
                catch (Exception e)
                {
                    failed = true;
                    ZLog.W(tag + " option fail " + e.GetBaseException().Message);
                }
                finally
                {
                    try
                    {
                        if (failed && !ev.IsFinished)
                        {
                            ZLog.W(tag + " option failed -> force finish");
                            ForceFinish(ev, fallbackKey);
                        }
                        else if (!failed && !ev.IsFinished)
                        {
                            ZLog.W(tag + " option returned without finish (kept open)");
                        }
                    }
                    catch (Exception e2) { ZLog.W(tag + " force finish fail " + e2.Message); }
                }
            };
        }

        // 3.3.100（第四波 P1 #2）：事件选项点击后，引擎的 NEventRoom 会先 ClearOptions；
        // 若回调因遗物发放失败而不结算，页面上就没有按钮了（等于软锁，不能靠“玩家再点一次”）。
        // 失败路径用 SetEventState 把初始描述与新鲜选项放回去：StateChanged → NEventRoom.RefreshEventState
        // → 重新生成选项按钮，玩家可重试。
        // 3.3.104（第五波 P2 #5）：GetMethod("SetEventState") 在引擎未来新增重载时会抛
        // AmbiguousMatchException，且 Invoke 失败时上层无法知道“选项没有恢复”（软锁）。
        // 这里按精确签名缓存 MethodInfo（LocString + IEnumerable<EventOption>），并返回 bool。
        static MethodInfo _setEventStateMi;
        static MethodInfo SetEventStateMethod()
        {
            if (_setEventStateMi != null) return _setEventStateMi;
            try
            {
                foreach (var m in typeof(EventModel).GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
                {
                    if (m.Name != "SetEventState") continue;
                    var ps = m.GetParameters();
                    if (ps.Length != 2) continue;
                    if (ps[0].ParameterType != typeof(LocString)) continue;
                    if (ps[1].ParameterType != typeof(System.Collections.Generic.IEnumerable<EventOption>)) continue;
                    _setEventStateMi = m;
                    break;
                }
            }
            catch { }
            return _setEventStateMi;
        }

        public static bool RestoreOptions(MegaCrit.Sts2.Core.Models.EventModel ev, LocString desc, IReadOnlyList<EventOption> options)
        {
            try
            {
                if (ev == null) return false;
                if (DebugFailRestore)
                {
                    DebugFailRestore = false;
                    ZLog.W("restore options injected fail");
                    return false;
                }
                var m = SetEventStateMethod();
                if (m == null) { ZLog.W("restore options: SetEventState(2-arg) not found"); return false; }
                m.Invoke(ev, new object[] { desc, options });
                return true;
            }
            catch (Exception e) { ZLog.W("restore options fail " + e.GetBaseException().Message); return false; }
        }

        // 3.3.106（第六波 P2 #5 测试台）：注入一次 RestoreOptions 失败，验证 RestoreOrFinish 会回退
        // ForceFinish（不留下无按钮的软锁页）。仅 t:failrestore 使用。
        public static bool DebugFailRestore;

        // 3.3.110（B2 测试台）：注入一次 SetMaxHpInternal 抛错，验证红心/寿衣的局部 catch
        // 不会让外层 catch 跳过 Consume/置状态，也不会重复扣最大生命。仅 t:failmaxhp 使用。
        public static bool DebugFailMaxHp;
        // 3.3.115（P1 复核）：改后异常注入（SetMaxHpInternal 已生效后抛）——验证夜宵摊 ApplyMaxHpLoss 的 max/current 回滚。
        public static bool DebugFailMaxHpAfter;

        public static void InjectMaxHpFail()
        {
            if (!DebugFailMaxHp) return;
            DebugFailMaxHp = false;
            throw new InvalidOperationException("injected maxhp fail");
        }

        public static void InjectMaxHpFailAfter()
        {
            if (!DebugFailMaxHpAfter) return;
            DebugFailMaxHpAfter = false;
            throw new InvalidOperationException("injected maxhp after fail");
        }

        // 失败路径统一入口：恢复初始页+新鲜选项供重试；若连选项都恢复不了（反射失配/引擎异常），
        // 直接 ForceFinish，避免事件无按钮软锁。reward 未发放，Finish 文案用初始页（无奖励结算）。
        public static void RestoreOrFinish(MegaCrit.Sts2.Core.Models.EventModel ev, string fallbackKey, LocString desc, IReadOnlyList<EventOption> options)
        {
            if (RestoreOptions(ev, desc, options)) return;
            ZLog.W("restore options failed -> force finish key=" + fallbackKey);
            ForceFinish(ev, fallbackKey);
        }
    }

    // 3.3.100（第四波 P1 #2）：事件遗物发放统一 await + 校验 + 可重试。
    // 旧实现在 Hatch / HatchLate / RedGodHeart 里 fire-and-forget 调用 RelicCmd.Obtain 后立刻置完成位
    // 并结算；一旦 Obtain 抛异常或没有真正入包，玩家会永久失去失控之心/红神之心：24 张召唤/失控牌、
    // 第二层红神之心、第三层红神余宴都不可达。现在只有确认遗物已在 pl.Relics 里，才置位/结算；
    // 失败时事件保持打开（EvGuard 记 option returned without finish），玩家可再点一次重试。
    // DebugFailNext 仅测试注入用：t:failobtain:<ID> / t:failobtain off。
    public static class RelicGrant
    {
        public static string DebugFailNext;

        public static bool Has<T>(Player pl) where T : RelicModel
        {
            try
            {
                if (pl != null && pl.Relics != null)
                    foreach (var r in pl.Relics) if (r is T) return true;
            }
            catch { }
            return false;
        }

        static bool InjectedFailure(string key)
        {
            try
            {
                if (string.IsNullOrEmpty(DebugFailNext)) return false;
                if (DebugFailNext != "ALL" && !string.Equals(DebugFailNext, key, StringComparison.OrdinalIgnoreCase)) return false;
                DebugFailNext = null;
                return true;
            }
            catch { return false; }
        }

        // 3.3.104（第五波 P2 #2）：事件里原本是 fire-and-forget 的 9 处 Obtain 统一走这里。
        // 旧行为对 CrimsonCradle/Stigmata/VileCrown/AfterimageChime/BleedBoard/GoldenShroud/三纹章
        // 允许重复获取（如初始档已带两枚 CRIMSON_CRADLE），因此新增 allowDuplicate：未置位时
        // Has<T> 早退，置位时用 before/after 计数判断是否真的入包，不改变旧的可重复语义。
        public static int Count<T>(Player pl) where T : RelicModel
        {
            int n = 0;
            try
            {
                if (pl != null && pl.Relics != null)
                    foreach (var r in pl.Relics) if (r is T) n++;
            }
            catch { }
            return n;
        }

        public static async Task<bool> Obtain<T>(Player pl, string tag, string failKey, bool allowDuplicate = false) where T : RelicModel
        {
            int before = Count<T>(pl);
            try
            {
                if (pl == null) return false;
                if (!allowDuplicate && before > 0) { ZLog.W(tag + " obtain already has " + typeof(T).Name); return true; }
                if (InjectedFailure(failKey)) { ZLog.W(tag + " obtain injected fail key=" + failKey); return false; }
                await MegaCrit.Sts2.Core.Commands.RelicCmd.Obtain<T>(pl);
                int after = Count<T>(pl);
                bool ok = allowDuplicate ? after > before : after > 0;
                ZLog.W(tag + " obtain ok=" + ok + (allowDuplicate ? " count=" + after : ""));
                return ok;
            }
            catch (Exception e)
            {
                int after = Count<T>(pl);
                bool has = allowDuplicate ? after > before : after > 0;
                ZLog.W(tag + " obtain fail " + e.GetBaseException().Message + " has=" + has + (allowDuplicate ? " count=" + after : ""));
                return has;
            }
        }
    }

    /// 阴暗饭馆：借用第一层一个原生事件的外观/场景，替换标题、描述与选项。
    public static class DinerEvent
    {
        public const string Hijacked = "MegaCrit.Sts2.Core.Models.Events.WoodCarvings";

        static LocString L(string key) => new LocString("events", key);

        public static LocString Title() => L("DARK_DINER.title");
        public static LocString InitialDescription() => L("DARK_DINER.pages.INITIAL.description");

        public static IReadOnlyList<EventOption> BuildOptions(EventModel ev)
        {
            var eat = new EventOption(ev, EvGuard.Wrap(ev, "DARK_DINER.pages.INITIAL.description", "diner", () => Eat(ev)), L("DARK_DINER.options.EAT.title"), L("DARK_DINER.options.EAT.description"), "EAT", System.Array.Empty<IHoverTip>());
            var leave = new EventOption(ev, EvGuard.Wrap(ev, "DARK_DINER.pages.INITIAL.description", "diner", () => Leave(ev)), L("DARK_DINER.options.LEAVE.title"), L("DARK_DINER.options.LEAVE.description"), "LEAVE", System.Array.Empty<IHoverTip>());
            return new List<EventOption> { eat, leave };
        }

        static void Finish(EventModel ev, string key)
        {
            EvGuard.Finish(ev, key);
        }

        public static void ShowShop(EventModel ev)
        {
            try
            {
                var opts = new List<EventOption>();
                // 只保留「打开商店」和「离开」两个按钮：买卡交给引擎商人界面
                opts.Add(new EventOption(ev, async () =>
                {
                    try
                    {
                        var rmO = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                        var rsO = rmO != null ? rmO.DebugOnlyGetState() : null;
                        var plO = rsO != null && rsO.Players != null && rsO.Players.Count > 0 ? rsO.Players[0] : null;
                        Finish(ev, "DARK_DINER.pages.SHOP_FINISH.description");
                        ZhijiPatcher.RequestDotShop();     // 只让这一家店卖 DOT 卡
                        if (plO != null) ZhijiPatcher.OpenDotShop(plO);
                        await Task.CompletedTask;
                    }
                    catch (Exception eO) { ZLog.W("diner open shop fail " + eO.Message); }
                }, L("DARK_DINER.options.OPEN_SHOP.title"), L("DARK_DINER.options.OPEN_SHOP.description"), "OPEN_SHOP", System.Array.Empty<IHoverTip>()));
                opts.Add(new EventOption(ev, EvGuard.Wrap(ev, "DARK_DINER.pages.INITIAL.description", "diner", () => Leave(ev)), L("DARK_DINER.options.LEAVE.title"), L("DARK_DINER.options.LEAVE.description"), "LEAVE", System.Array.Empty<IHoverTip>()));

                // 3.3.106（第六波 P2 #2）：改用 EvGuard 的精确 2 参 SetEventState 缓存，失败回退
                // ForceFinish（不软锁；饭馆已发完遗物/换牌，只丢商店页）。
                if (EvGuard.RestoreOptions(ev, L("DARK_DINER.pages.SHOP.description"), opts))
                    ZLog.W("diner shop page options=" + opts.Count);
                else
                {
                    ZLog.W("diner: shop page restore failed -> force finish");
                    EvGuard.ForceFinish(ev, "DARK_DINER.pages.SHOP_FINISH.description");
                }
            }
            catch (Exception e) { ZLog.W("diner shop fail " + e.Message); }
        }

        static async Task Eat(EventModel ev)
        {
            try
            {
                var pl = ev.Owner;
                if (pl != null)
                {
                    // 3.3.106（第六波 P2 #2）：饭馆吃饭也会发黄金寿衣；失败时不换牌/不加金/不置状态、
                    // 不 Finish，恢复初始页可重试（旧实现 catch 后继续换牌并 ShowShop，玩家永久少遗物）。
                    bool gotShroud = await RelicGrant.Obtain<GoldenShroud>(pl, "diner", "GOLDEN_SHROUD", true);
                    if (!gotShroud)
                    {
                        ZLog.W("diner eat aborted: golden shroud obtain failed, restoring options for retry");
                        EvGuard.RestoreOrFinish(ev, "DARK_DINER.pages.INITIAL.description", InitialDescription(), BuildOptions(ev));
                        return;
                    }
                    ZLog.W("diner: golden shroud obtained");
                    // 换牌：红神卡移出本局；幼年体系卡（喂饥饿的那批）每张换 30 点数；DOT 卡保留
                    int converted = 0;
                    try
                    {
                        var deck = pl.Deck;
                        if (deck != null && deck.Cards != null)
                        {
                            var outCards = new List<CardModel>();
                            foreach (var c in deck.Cards)
                            {
                                var z = c as ZhijiCard;
                                if (z == null) continue;                 // 原版卡（打击/防御等）保留
                                if (z.RedGod) { outCards.Add(c); continue; }
                                if (z.DotStyle) continue;
                                outCards.Add(c); converted++;
                            }
                            if (outCards.Count > 0)
                            {
                                await CardPileCmd.RemoveFromDeck(outCards, false);
                                ZLog.W("diner: removed " + outCards.Count + " cards (kid converted=" + converted + ")");
                            }
                        }
                    }
                    catch (Exception e) { ZLog.W("diner remove fail " + e.Message); }
                    try
                    {
                        int ascD = AscScale.Of(pl);
                        int basePts = converted * 35;
                        int pts = AscScale.DinerPoints(pl, converted);   // 3.3.109 饥约 1 级：晋升后再 ×0.75
                        pl.Gold += pts;
                        ZLog.W("diner: points +" + pts + " (base=" + basePts + " asc=" + ascD + " gold=" + pl.Gold + ")");
                    }
                    catch (Exception e) { ZLog.W("diner points fail " + e.Message); }
                    try
                    {
                        var st = ZhijiStore.Of(pl);
                        st.GoldShroud = true; st.Form = ZhijiForm.Normal; st.Hunger = 0; st.Craving = 0;
                    }
                    catch { }
                }
            }
            catch (Exception e) { ZLog.W("diner eat fail " + e.Message); }
            ShowShop(ev);
            await Task.CompletedTask;
        }

        static async Task Leave(EventModel ev)
        {
            // 饭馆自己的"离开"用的是 DARK_DINER 的结算页
            // （3.3.10 曾误把这里改成 RED_HEART 的 key，导致饭馆显示红神之心文案）
            Finish(ev, "DARK_DINER.pages.LEAVE.description");
            await Task.CompletedTask;
        }
    }

    // ===== 红神的摇篮（用户设计稿）=====
    public static class RedCradleEvent
    {
        public const string Hijacked = "MegaCrit.Sts2.Core.Models.Events.TabletOfTruth";

        static LocString L(string key) => new LocString("events", key);
        public static LocString Title() => L("RED_CRADLE.title");
        public static LocString InitialDescription() => L("RED_CRADLE.pages.INITIAL.description");

        public static IReadOnlyList<EventOption> BuildOptions(EventModel ev)
        {
            var lie = new EventOption(ev, EvGuard.Wrap(ev, "RED_CRADLE.pages.INITIAL.description", "redcradle", () => Lie(ev)), L("RED_CRADLE.options.LIE.title"), L("RED_CRADLE.options.LIE.description"), "LIE", System.Array.Empty<IHoverTip>());
            var tear = new EventOption(ev, EvGuard.Wrap(ev, "RED_CRADLE.pages.INITIAL.description", "redcradle", () => Tear(ev)), L("RED_CRADLE.options.TEAR.title"), L("RED_CRADLE.options.TEAR.description"), "TEAR", System.Array.Empty<IHoverTip>());
            var contract = new EventOption(ev, EvGuard.Wrap(ev, "RED_CRADLE.pages.INITIAL.description", "redcradle", () => Contract(ev)), L("RED_CRADLE.options.CONTRACT.title"), L("RED_CRADLE.options.CONTRACT.description"), "CONTRACT", System.Array.Empty<IHoverTip>());
            var leave = new EventOption(ev, EvGuard.Wrap(ev, "RED_CRADLE.pages.INITIAL.description", "redcradle", () => Leave(ev)), L("RED_CRADLE.options.LEAVE.title"), L("RED_CRADLE.options.LEAVE.description"), "LEAVE", System.Array.Empty<IHoverTip>());
            return new List<EventOption> { lie, tear, contract, leave };
        }

        static void Finish(EventModel ev, string key)
        {
            EvGuard.Finish(ev, key);
        }

        public static Player PlayerOfPublic(EventModel ev) => PlayerOf(ev);
        public static void AddCardsPublic(Player pl, Func<CardModel, bool> filter, int count, bool allowSummon = false) => AddRandomToDeck(pl, filter, count, allowSummon);

        static Player PlayerOf(EventModel ev)
        {
            try
            {
                var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                var rs = rm != null ? rm.DebugOnlyGetState() : null;
                return rs != null && rs.Players != null && rs.Players.Count > 0 ? rs.Players[0] : null;
            }
            catch { return null; }
        }

        static void AddRandomToDeck(Player pl, Func<CardModel, bool> filter, int count, bool allowSummon = false)
        {
            try
            {
                var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                var rs = rm != null ? rm.DebugOnlyGetState() : null;
                if (rs == null || pl == null) return;
                bool summonAllowed = allowSummon || ZhijiPatcher.PlayerHasUnbound(pl);
                var pool = new List<CardModel>();
                foreach (var c in MegaCrit.Sts2.Core.Models.ModelDb.AllCards)
                {
                    if (c == null) continue;
                    var z = c as ZhijiCard;
                    if (z != null && z.RedGod) continue;
                    if (c is ChildhoodEnd || c is HungerFeast) continue;
                    // 3.3.56：事件也不越过「未持有失控之心不见召唤/失控牌」的规则。
                    // 点名发放（孵化完成的三张起手召唤牌）由 allowSummon 显式放行。
                    if (!summonAllowed && ZhijiPatcher.IsSummonOnlyCard(c)) continue;
                    if (!filter(c)) continue;
                    pool.Add(c);
                }
                var rng = new System.Random();
                for (int i = 0; i < count && pool.Count > 0; i++)
                {
                    var proto = pool[rng.Next(pool.Count)];
                    var inst = rs.CreateCard(proto, pl);
                    if (inst == null) continue;
                    _ = MegaCrit.Sts2.Core.Commands.CardPileCmd.Add(inst,
                        MegaCrit.Sts2.Core.Entities.Cards.PileType.Deck,
                        MegaCrit.Sts2.Core.Entities.Cards.CardPilePosition.Bottom, null, false);
                    ZLog.W("red cradle added card " + inst.Id.Entry);
                }
            }
            catch (Exception e) { ZLog.W("red cradle add cards fail " + e.Message); }
        }

        static async Task Lie(EventModel ev)
        {
            try
            {
                var pl = PlayerOf(ev);
                if (pl != null)
                {
                    // 3.3.104（第五波 P2 #2）：await 确认入包后才给“下一战饥饿 +30”；失败恢复选项可重试。
                    bool ok = await RelicGrant.Obtain<CrimsonCradle>(pl, "red cradle", "CRIMSON_CRADLE", true);
                    if (!ok)
                    {
                        ZLog.W("red cradle lie aborted: relic obtain failed, restoring options for retry");
                        EvGuard.RestoreOrFinish(ev, "RED_CRADLE.pages.INITIAL.description", InitialDescription(), BuildOptions(ev));
                        return;
                    }
                    try
                    {
                        ZhijiStore.QueueEventHunger(pl, 30);
                        ZLog.W("red cradle: lie, next combat hunger +30");
                    }
                    catch (Exception eH) { ZLog.W("red cradle queue hunger fail " + eH.GetBaseException().Message); }
                }
            }
            catch (Exception e) { ZLog.W("red cradle lie fail " + e.Message); }
            Finish(ev, "RED_CRADLE.pages.LIE.description");
            await Task.CompletedTask;
        }

        static async Task Tear(EventModel ev)
        {
            try
            {
                var pl = PlayerOf(ev);
                if (pl != null)
                {
                    int ascT = AscScale.Of(pl);
                    int goldT = AscScale.EventGold(pl, 120);   // 3.3.109 饥约 1 级薄餐
                    pl.Gold += goldT;
                    AddRandomToDeck(pl, c => c is SlitThroat || c is BloodLet || c is BloodDebt, 2);
                    ZLog.W("red cradle: tear, gold=" + goldT + " (base=120 asc=" + ascT + " gold=" + pl.Gold + ") +2 dot");
                }
            }
            catch (Exception e) { ZLog.W("red cradle tear fail " + e.Message); }
            Finish(ev, "RED_CRADLE.pages.TEAR.description");
            await Task.CompletedTask;
        }

        static async Task Contract(EventModel ev)
        {
            try
            {
                var pl = PlayerOf(ev);
                if (pl != null)
                {
                    int ascC = AscScale.Of(pl);
                    int goldC = AscScale.EventGold(pl, 75);
                    pl.Gold += goldC;
                    AddRandomToDeck(pl, c => c is ZhijiCard z && !z.DotStyle, 2);
                    ZLog.W("red cradle: contract, gold=" + goldC + " (base=75 asc=" + ascC + " gold=" + pl.Gold + ") +2 kid cards");
                }
            }
            catch (Exception e) { ZLog.W("red cradle contract fail " + e.Message); }
            Finish(ev, "RED_CRADLE.pages.CONTRACT.description");
            await Task.CompletedTask;
        }

        static async Task Leave(EventModel ev)
        {
            try
            {
                var pl = PlayerOf(ev);
                if (pl != null && pl.Creature != null)
                {
                    int heal = (int)System.Math.Ceiling(pl.Creature.MaxHp * 0.15);
                    pl.Creature.HealInternal(heal);
                    int ascL = AscScale.Of(pl);
                    int goldL = AscScale.EventGold(pl, 50);
                    pl.Gold += goldL;
                    ZLog.W("red cradle: leave heal=" + heal + " gold=" + goldL + " (base=50 asc=" + ascL + " total=" + pl.Gold + ")");
                }
            }
            catch (Exception e) { ZLog.W("red cradle leave fail " + e.Message); }
            Finish(ev, "RED_CRADLE.pages.LEAVE.description");
            await Task.CompletedTask;
        }
    }


    // ===== 红神教会（额外事件，可获遗物/卡）=====
    public static class RedChurchEvent
    {
        public const string Hijacked = "MegaCrit.Sts2.Core.Models.Events.DollRoom";

        static LocString L(string key) => new LocString("events", key);
        public static LocString Title() => L("RED_CHURCH.title");
        public static LocString InitialDescription() => L("RED_CHURCH.pages.INITIAL.description");

        public static IReadOnlyList<EventOption> BuildOptions(EventModel ev)
        {
            var offer = new EventOption(ev, EvGuard.Wrap(ev, "RED_CHURCH.pages.INITIAL.description", "redchurch", () => Offer(ev)), L("RED_CHURCH.options.OFFER.title"), L("RED_CHURCH.options.OFFER.description"), "OFFER", System.Array.Empty<IHoverTip>());
            var listen = new EventOption(ev, EvGuard.Wrap(ev, "RED_CHURCH.pages.INITIAL.description", "redchurch", () => Listen(ev)), L("RED_CHURCH.options.LISTEN.title"), L("RED_CHURCH.options.LISTEN.description"), "LISTEN", System.Array.Empty<IHoverTip>());
            var smash = new EventOption(ev, EvGuard.Wrap(ev, "RED_CHURCH.pages.INITIAL.description", "redchurch", () => Smash(ev)), L("RED_CHURCH.options.SMASH.title"), L("RED_CHURCH.options.SMASH.description"), "SMASH", System.Array.Empty<IHoverTip>());
            var leave = new EventOption(ev, EvGuard.Wrap(ev, "RED_CHURCH.pages.INITIAL.description", "redchurch", () => Leave(ev)), L("RED_CHURCH.options.LEAVE.title"), L("RED_CHURCH.options.LEAVE.description"), "LEAVE", System.Array.Empty<IHoverTip>());
            return new List<EventOption> { offer, listen, smash, leave };
        }

        static void Finish(EventModel ev, string key)
        {
            EvGuard.Finish(ev, key);
        }

        static Player PlayerOf(EventModel ev) => RedCradleEvent.PlayerOfPublic(ev);

        static void AddCards(Player pl, Func<CardModel, bool> filter, int count) => RedCradleEvent.AddCardsPublic(pl, filter, count);

        static async Task Offer(EventModel ev)
        {
            try
            {
                var pl = PlayerOf(ev);
                if (pl != null)
                {
                    // 3.3.104（P2 #2）：先确认遗物入包，再扣 10% 最大生命；失败不扣血、恢复选项。
                    bool ok = await RelicGrant.Obtain<Stigmata>(pl, "red church", "STIGMATA", true);
                    if (!ok)
                    {
                        ZLog.W("red church offer aborted: relic obtain failed, restoring options for retry");
                        EvGuard.RestoreOrFinish(ev, "RED_CHURCH.pages.INITIAL.description", InitialDescription(), BuildOptions(ev));
                        return;
                    }
                    try
                    {
                        if (pl.Creature != null)
                        {
                            int loss = (int)System.Math.Ceiling(pl.Creature.MaxHp * 0.10);
                            pl.Creature.SetMaxHpInternal(System.Math.Max(1, pl.Creature.MaxHp - loss));
                            ZLog.W("red church: offer, max hp -" + loss);
                        }
                    }
                    catch (Exception eHp) { ZLog.W("red church offer maxhp fail " + eHp.GetBaseException().Message); }
                }
            }
            catch (Exception e) { ZLog.W("red church offer fail " + e.Message); }
            Finish(ev, "RED_CHURCH.pages.OFFER.description");
            await Task.CompletedTask;
        }

        static async Task Listen(EventModel ev)
        {
            try
            {
                var pl = PlayerOf(ev);
                if (pl != null)
                {
                    AddCards(pl, c => c is ZhijiCard z && z.DotStyle, 2);
                    ZLog.W("red church: listen, +2 dot");
                }
            }
            catch (Exception e) { ZLog.W("red church listen fail " + e.Message); }
            Finish(ev, "RED_CHURCH.pages.LISTEN.description");
            await Task.CompletedTask;
        }

        static async Task Smash(EventModel ev)
        {
            try
            {
                var pl = PlayerOf(ev);
                if (pl != null)
                {
                    int ascS = AscScale.Of(pl);
                    int goldS = AscScale.EventGold(pl, 100);
                    pl.Gold += goldS;
                    AddCards(pl, c => c.Rarity == MegaCrit.Sts2.Core.Entities.Cards.CardRarity.Rare && !(c is ChildhoodEnd) && !(c is HungerFeast), 1);
                    ZLog.W("red church: smash, +" + goldS + " gold (base=100 asc=" + ascS + " total=" + pl.Gold + ") +1 rare");
                }
            }
            catch (Exception e) { ZLog.W("red church smash fail " + e.Message); }
            Finish(ev, "RED_CHURCH.pages.SMASH.description");
            await Task.CompletedTask;
        }

        static async Task Leave(EventModel ev)
        {
            try
            {
                var pl = PlayerOf(ev);
                if (pl != null && pl.Creature != null)
                {
                    int heal = (int)System.Math.Ceiling(pl.Creature.MaxHp * 0.10);
                    pl.Creature.HealInternal(heal);
                    ZLog.W("red church: leave heal=" + heal);
                }
            }
            catch (Exception e) { ZLog.W("red church leave fail " + e.Message); }
            Finish(ev, "RED_CHURCH.pages.LEAVE.description");
            await Task.CompletedTask;
        }
    }


    // ===== 猩红祭坛（红神强化事件）=====
    public static class CrimsonAltarEvent
    {
        public const string Hijacked = "MegaCrit.Sts2.Core.Models.Events.WhisperingHollow";

        static LocString L(string key) => new LocString("events", key);
        public static LocString Title() => L("CRIMSON_ALTAR.title");
        public static LocString InitialDescription() => L("CRIMSON_ALTAR.pages.INITIAL.description");

        public static IReadOnlyList<EventOption> BuildOptions(EventModel ev)
        {
            var feast = new EventOption(ev, EvGuard.Wrap(ev, "CRIMSON_ALTAR.pages.INITIAL.description", "crimsonaltar", () => Feed(ev)), L("CRIMSON_ALTAR.options.FEED.title"), L("CRIMSON_ALTAR.options.FEED.description"), "FEED", System.Array.Empty<IHoverTip>());
            var fire = new EventOption(ev, EvGuard.Wrap(ev, "CRIMSON_ALTAR.pages.INITIAL.description", "crimsonaltar", () => Fire(ev)), L("CRIMSON_ALTAR.options.FIRE.title"), L("CRIMSON_ALTAR.options.FIRE.description"), "FIRE", System.Array.Empty<IHoverTip>());
            var leave = new EventOption(ev, EvGuard.Wrap(ev, "CRIMSON_ALTAR.pages.INITIAL.description", "crimsonaltar", () => Leave(ev)), L("CRIMSON_ALTAR.options.LEAVE.title"), L("CRIMSON_ALTAR.options.LEAVE.description"), "LEAVE", System.Array.Empty<IHoverTip>());
            return new List<EventOption> { feast, fire, leave };
        }

        static void Finish(EventModel ev, string key)
        {
            EvGuard.Finish(ev, key);
        }

        static async Task Feed(EventModel ev)
        {
            try
            {
                var pl = RedCradleEvent.PlayerOfPublic(ev);
                if (pl != null)
                {
                    // 3.3.98（A-P0 #1 / C3）：自助餐每场战斗开始会清零；改为下一场战斗开始时 +8，
                    // 不再收取 5 点最大生命作为一次性奖励的代价。
                    ZhijiStore.QueueEventFeast(pl, 8);
                    ZLog.W("crimson altar: feed, next combat feast +8");
                }
            }
            catch (Exception e) { ZLog.W("altar feed fail " + e.Message); }
            Finish(ev, "CRIMSON_ALTAR.pages.FEED.description");
            await Task.CompletedTask;
        }

        static async Task Fire(EventModel ev)
        {
            try
            {
                var pl = RedCradleEvent.PlayerOfPublic(ev);
                if (pl != null)
                {
                    RedCradleEvent.AddCardsPublic(pl, c => c is ZhijiCard z && z.DotStyle, 2);
                    ZhijiStore.QueueEventHunger(pl, 20);
                    ZLog.W("crimson altar: fire, +2 dot, next combat hunger +20");
                }
            }
            catch (Exception e) { ZLog.W("altar fire fail " + e.Message); }
            Finish(ev, "CRIMSON_ALTAR.pages.FIRE.description");
            await Task.CompletedTask;
        }

        static async Task Leave(EventModel ev)
        {
            try
            {
                var pl = RedCradleEvent.PlayerOfPublic(ev);
                if (pl != null && pl.Creature != null)
                {
                    int heal = (int)System.Math.Ceiling(pl.Creature.MaxHp * 0.10);
                    pl.Creature.HealInternal(heal);
                }
            }
            catch (Exception e) { ZLog.W("altar leave fail " + e.Message); }
            Finish(ev, "CRIMSON_ALTAR.pages.LEAVE.description");
            await Task.CompletedTask;
        }
    }


    // ===== 卑贱交易所（卑贱体系专属事件）=====
    public static class VileMarketEvent
    {
        public const string Hijacked = "MegaCrit.Sts2.Core.Models.Events.SlipperyBridge";

        static LocString L(string key) => new LocString("events", key);
        public static LocString Title() => L("VILE_MARKET.title");
        public static LocString InitialDescription() => L("VILE_MARKET.pages.INITIAL.description");

        public static IReadOnlyList<EventOption> BuildOptions(EventModel ev)
        {
            var buy = new EventOption(ev, EvGuard.Wrap(ev, "VILE_MARKET.pages.INITIAL.description", "vilemarket", () => Buy(ev)), L("VILE_MARKET.options.BUY.title"), L("VILE_MARKET.options.BUY.description"), "BUY", System.Array.Empty<IHoverTip>());
            var pledge = new EventOption(ev, EvGuard.Wrap(ev, "VILE_MARKET.pages.INITIAL.description", "vilemarket", () => Pledge(ev)), L("VILE_MARKET.options.PLEDGE.title"), L("VILE_MARKET.options.PLEDGE.description"), "PLEDGE", System.Array.Empty<IHoverTip>());
            var leave = new EventOption(ev, EvGuard.Wrap(ev, "VILE_MARKET.pages.INITIAL.description", "vilemarket", () => Leave(ev)), L("VILE_MARKET.options.LEAVE.title"), L("VILE_MARKET.options.LEAVE.description"), "LEAVE", System.Array.Empty<IHoverTip>());
            return new List<EventOption> { buy, pledge, leave };
        }

        static void Finish(EventModel ev, string key)
        {
            EvGuard.Finish(ev, key);
        }

        static async Task Buy(EventModel ev)
        {
            try
            {
                var pl = RedCradleEvent.PlayerOfPublic(ev);
                if (pl != null && pl.Gold >= 60)
                {
                    pl.Gold -= 60;
                    // 3.3.73：新牌「卑贱壁垒」同属卑贱样本包（2 张随机卑贱卡），给新防御件一个事件获取路径。
                    RedCradleEvent.AddCardsPublic(pl, c => c is VileBrand || c is VileWhisper || c is VileBulwark || c is VileOffering || c is VileEnd, 2);
                    ZLog.W("vile market: bought 2 vile cards, gold=" + pl.Gold);
                }
                else ZLog.W("vile market: not enough gold");
            }
            catch (Exception e) { ZLog.W("vile market buy fail " + e.Message); }
            Finish(ev, "VILE_MARKET.pages.BUY.description");
            await Task.CompletedTask;
        }

        static async Task Pledge(EventModel ev)
        {
            try
            {
                var pl = RedCradleEvent.PlayerOfPublic(ev);
                if (pl != null)
                {
                    // 3.3.104（P2 #2）：先 await 王冠入包，再扣 10% 最大生命；失败不扣血、恢复选项。
                    bool ok = await RelicGrant.Obtain<VileCrown>(pl, "vile market", "VILE_CROWN", true);
                    if (!ok)
                    {
                        ZLog.W("vile market pledge aborted: relic obtain failed, restoring options for retry");
                        EvGuard.RestoreOrFinish(ev, "VILE_MARKET.pages.INITIAL.description", InitialDescription(), BuildOptions(ev));
                        return;
                    }
                    try
                    {
                        if (pl.Creature != null)
                        {
                            int loss = (int)System.Math.Ceiling(pl.Creature.MaxHp * 0.10);
                            pl.Creature.SetMaxHpInternal(System.Math.Max(1, pl.Creature.MaxHp - loss));
                            ZLog.W("vile market: pledge -maxhp " + loss);
                        }
                    }
                    catch (Exception eHp) { ZLog.W("vile market pledge maxhp fail " + eHp.GetBaseException().Message); }
                }
            }
            catch (Exception e) { ZLog.W("vile market pledge fail " + e.Message); }
            Finish(ev, "VILE_MARKET.pages.PLEDGE.description");
            await Task.CompletedTask;
        }

        static async Task Leave(EventModel ev)
        {
            try
            {
                var pl = RedCradleEvent.PlayerOfPublic(ev);
                if (pl != null && pl.Creature != null)
                {
                    int heal = (int)System.Math.Ceiling(pl.Creature.MaxHp * 0.10);
                    pl.Creature.HealInternal(heal);
                }
            }
            catch (Exception e) { ZLog.W("vile market leave fail " + e.Message); }
            Finish(ev, "VILE_MARKET.pages.LEAVE.description");
            await Task.CompletedTask;
        }
    }


    // ===== 残影岔路（闪避体系专属事件；借用原版 ThisOrThat 宿主）=====
    // 3.3.76：闪避流此前只有构筑件（疾影/侧步/回旋/影袭/影返/残影斗篷/残影风铃），
    // 没有事件获取路径。本事件提供“用最大生命换 2 张闪避牌”与“买残影风铃”两条路，
    // 已持有风铃时改为补 1 张闪避牌，金币不足时不扣款并给出独立结算页。
    public static class AfterimageForkEvent
    {
        public const string Hijacked = "MegaCrit.Sts2.Core.Models.Events.ThisOrThat";
        public const int ChimePrice = 45;
        public const int MaxHpLossPercent = 8;

        static LocString L(string key) => new LocString("events", key);
        public static LocString Title() => L("AFTERIMAGE_FORK.title");
        public static LocString InitialDescription() => L("AFTERIMAGE_FORK.pages.INITIAL.description");

        // 闪避体系的全部可获卡（与卡池/奖励池同一批牌，不发放红神牌/成对旧牌）。
        // 3.3.84：加入「预判」——它把下一次受伤变成确定的闪避成功，属于闪避体系的可获卡。
        public static bool IsDodgeCard(CardModel c)
        {
            return c is DodgeInstinct || c is DodgeStep || c is DodgeWhirl || c is ShadowStrike || c is DodgeRetort || c is Foretell;
        }

        public static IReadOnlyList<EventOption> BuildOptions(EventModel ev)
        {
            var chase = new EventOption(ev, EvGuard.Wrap(ev, "AFTERIMAGE_FORK.pages.INITIAL.description", "afterimagefork", () => Chase(ev)), L("AFTERIMAGE_FORK.options.CHASE.title"), L("AFTERIMAGE_FORK.options.CHASE.description"), "CHASE", System.Array.Empty<IHoverTip>());
            var buy = new EventOption(ev, EvGuard.Wrap(ev, "AFTERIMAGE_FORK.pages.INITIAL.description", "afterimagefork", () => Buy(ev)), L("AFTERIMAGE_FORK.options.BUY.title"), L("AFTERIMAGE_FORK.options.BUY.description"), "BUY", System.Array.Empty<IHoverTip>());
            var leave = new EventOption(ev, EvGuard.Wrap(ev, "AFTERIMAGE_FORK.pages.INITIAL.description", "afterimagefork", () => Leave(ev)), L("AFTERIMAGE_FORK.options.LEAVE.title"), L("AFTERIMAGE_FORK.options.LEAVE.description"), "LEAVE", System.Array.Empty<IHoverTip>());
            return new List<EventOption> { chase, buy, leave };
        }

        static void Finish(EventModel ev, string key)
        {
            EvGuard.Finish(ev, key);
        }

        static async Task Chase(EventModel ev)
        {
            try
            {
                var pl = RedCradleEvent.PlayerOfPublic(ev);
                if (pl != null)
                {
                    int loss = 0;
                    if (pl.Creature != null)
                    {
                        loss = (int)System.Math.Ceiling(pl.Creature.MaxHp * (MaxHpLossPercent / 100.0));
                        pl.Creature.SetMaxHpInternal(System.Math.Max(1, pl.Creature.MaxHp - loss));
                    }
                    RedCradleEvent.AddCardsPublic(pl, IsDodgeCard, 2);
                    ZLog.W("afterimage fork: chase left maxhp -" + loss + " dodge cards +2");
                }
            }
            catch (Exception e) { ZLog.W("afterimage fork chase fail " + e.Message); }
            Finish(ev, "AFTERIMAGE_FORK.pages.CHASE.description");
            await Task.CompletedTask;
        }

        static async Task Buy(EventModel ev)
        {
            string page = "AFTERIMAGE_FORK.pages.BUY.description";
            try
            {
                var pl = RedCradleEvent.PlayerOfPublic(ev);
                if (pl != null)
                {
                    bool owns = false;
                    try { if (pl.Relics != null) foreach (var r in pl.Relics) if (r is AfterimageChime) { owns = true; break; } } catch { }
                    if (owns)
                    {
                        RedCradleEvent.AddCardsPublic(pl, IsDodgeCard, 1);
                        page = "AFTERIMAGE_FORK.pages.OWNED.description";
                        ZLog.W("afterimage fork: already owned chime -> dodge card +1");
                    }
                    else if (pl.Gold >= ChimePrice)
                    {
                        // 3.3.104（P2 #2）：先 await 铃入包，再扣金币；失败不扣金、恢复选项。
                        bool ok = await RelicGrant.Obtain<AfterimageChime>(pl, "afterimage fork", "AFTERIMAGE_CHIME");
                        if (!ok)
                        {
                            ZLog.W("afterimage fork buy aborted: relic obtain failed, restoring options for retry");
                            EvGuard.RestoreOrFinish(ev, "AFTERIMAGE_FORK.pages.INITIAL.description", InitialDescription(), BuildOptions(ev));
                            return;
                        }
                        pl.Gold -= ChimePrice;
                        ZLog.W("afterimage fork: bought chime gold=" + pl.Gold);
                    }
                    else
                    {
                        page = "AFTERIMAGE_FORK.pages.POOR.description";
                        ZLog.W("afterimage fork: not enough gold gold=" + pl.Gold + " need=" + ChimePrice);
                    }
                }
                else page = "AFTERIMAGE_FORK.pages.POOR.description";
            }
            catch (Exception e) { ZLog.W("afterimage fork buy fail " + e.Message); }
            Finish(ev, page);
            await Task.CompletedTask;
        }

        static async Task Leave(EventModel ev)
        {
            try
            {
                var pl = RedCradleEvent.PlayerOfPublic(ev);
                if (pl != null && pl.Creature != null)
                {
                    int heal = (int)System.Math.Ceiling(pl.Creature.MaxHp * 0.10);
                    pl.Creature.HealInternal(heal);
                    ZLog.W("afterimage fork: leave heal=" + heal);
                }
            }
            catch (Exception e) { ZLog.W("afterimage fork leave fail " + e.Message); }
            Finish(ev, "AFTERIMAGE_FORK.pages.LEAVE.description");
            await Task.CompletedTask;
        }
    }


    // ===== 血之馈赠（DOT 体系专属事件）=====
    public static class BloodGiftEvent
    {
        public const string Hijacked = "MegaCrit.Sts2.Core.Models.Events.SunkenStatue";

        static LocString L(string key) => new LocString("events", key);
        public static LocString Title() => L("BLOOD_GIFT.title");
        public static LocString InitialDescription() => L("BLOOD_GIFT.pages.INITIAL.description");

        public static IReadOnlyList<EventOption> BuildOptions(EventModel ev)
        {
            var offer = new EventOption(ev, EvGuard.Wrap(ev, "BLOOD_GIFT.pages.INITIAL.description", "bloodgift", () => Sample(ev)), L("BLOOD_GIFT.options.SAMPLE.title"), L("BLOOD_GIFT.options.SAMPLE.description"), "SAMPLE", System.Array.Empty<IHoverTip>());
            var shroud = new EventOption(ev, EvGuard.Wrap(ev, "BLOOD_GIFT.pages.INITIAL.description", "bloodgift", () => Wear(ev)), L("BLOOD_GIFT.options.WEAR.title"), L("BLOOD_GIFT.options.WEAR.description"), "WEAR", System.Array.Empty<IHoverTip>());
            var leave = new EventOption(ev, EvGuard.Wrap(ev, "BLOOD_GIFT.pages.INITIAL.description", "bloodgift", () => Leave(ev)), L("BLOOD_GIFT.options.LEAVE.title"), L("BLOOD_GIFT.options.LEAVE.description"), "LEAVE", System.Array.Empty<IHoverTip>());
            return new List<EventOption> { offer, shroud, leave };
        }

        static void Finish(EventModel ev, string key)
        {
            EvGuard.Finish(ev, key);
        }

        static async Task Sample(EventModel ev)
        {
            try
            {
                var pl = RedCradleEvent.PlayerOfPublic(ev);
                if (pl != null)
                {
                    // 3.3.104（P2 #2）：await 确认入包；失败恢复选项可重试。
                    bool ok = await RelicGrant.Obtain<BleedBoard>(pl, "blood gift", "BLEED_BOARD", true);
                    if (!ok)
                    {
                        ZLog.W("blood gift sample aborted: relic obtain failed, restoring options for retry");
                        EvGuard.RestoreOrFinish(ev, "BLOOD_GIFT.pages.INITIAL.description", InitialDescription(), BuildOptions(ev));
                        return;
                    }
                }
            }
            catch (Exception e) { ZLog.W("blood gift sample fail " + e.Message); }
            Finish(ev, "BLOOD_GIFT.pages.SAMPLE.description");
            await Task.CompletedTask;
        }

        static async Task Wear(EventModel ev)
        {
            try
            {
                var pl = RedCradleEvent.PlayerOfPublic(ev);
                if (pl != null)
                {
                    // 3.3.104（P2 #2）：先 await 寿衣入包，成功后再扣 15% 最大生命与置状态；失败不扣血。
                    bool ok = await RelicGrant.Obtain<GoldenShroud>(pl, "blood gift", "GOLDEN_SHROUD", true);
                    if (!ok)
                    {
                        ZLog.W("blood gift wear aborted: relic obtain failed, restoring options for retry");
                        EvGuard.RestoreOrFinish(ev, "BLOOD_GIFT.pages.INITIAL.description", InitialDescription(), BuildOptions(ev));
                        return;
                    }
                    try
                    {
                        EvGuard.InjectMaxHpFail();
                        if (pl.Creature != null)
                        {
                            int loss = (int)System.Math.Ceiling(pl.Creature.MaxHp * 0.15);
                            pl.Creature.SetMaxHpInternal(System.Math.Max(1, pl.Creature.MaxHp - loss));
                        }
                    }
                    catch (Exception eHp) { ZLog.W("blood gift wear maxhp fail " + eHp.GetBaseException().Message); }
                    try { var stS = ZhijiStore.Of(pl); stS.GoldShroud = true; stS.Form = ZhijiForm.Normal; } catch { }
                }
            }
            catch (Exception e) { ZLog.W("blood gift wear fail " + e.Message); }
            Finish(ev, "BLOOD_GIFT.pages.WEAR.description");
            await Task.CompletedTask;
        }

        static async Task Leave(EventModel ev)
        {
            try
            {
                var pl = RedCradleEvent.PlayerOfPublic(ev);
                if (pl != null && pl.Creature != null)
                {
                    int heal = (int)System.Math.Ceiling(pl.Creature.MaxHp * 0.10);
                    pl.Creature.HealInternal(heal);
                }
            }
            catch (Exception e) { ZLog.W("blood gift leave fail " + e.Message); }
            Finish(ev, "BLOOD_GIFT.pages.LEAVE.description");
            await Task.CompletedTask;
        }
    }


    // ===== 饥饿剧场（能力牌/金币事件）=====
    public static class HungerTheaterEvent
    {
        public const string Hijacked = "MegaCrit.Sts2.Core.Models.Events.TeaMaster";

        static LocString L(string key) => new LocString("events", key);
        public static LocString Title() => L("HUNGER_THEATER.title");
        public static LocString InitialDescription() => L("HUNGER_THEATER.pages.INITIAL.description");

        public static IReadOnlyList<EventOption> BuildOptions(EventModel ev)
        {
            var act = new EventOption(ev, EvGuard.Wrap(ev, "HUNGER_THEATER.pages.INITIAL.description", "hungertheater", () => Act(ev)), L("HUNGER_THEATER.options.ACT.title"), L("HUNGER_THEATER.options.ACT.description"), "ACT", System.Array.Empty<IHoverTip>());
            var watch = new EventOption(ev, EvGuard.Wrap(ev, "HUNGER_THEATER.pages.INITIAL.description", "hungertheater", () => Watch(ev)), L("HUNGER_THEATER.options.WATCH.title"), L("HUNGER_THEATER.options.WATCH.description"), "WATCH", System.Array.Empty<IHoverTip>());
            var leave = new EventOption(ev, EvGuard.Wrap(ev, "HUNGER_THEATER.pages.INITIAL.description", "hungertheater", () => Leave(ev)), L("HUNGER_THEATER.options.LEAVE.title"), L("HUNGER_THEATER.options.LEAVE.description"), "LEAVE", System.Array.Empty<IHoverTip>());
            return new List<EventOption> { act, watch, leave };
        }

        static void Finish(EventModel ev, string key)
        {
            EvGuard.Finish(ev, key);
        }

        static async Task Act(EventModel ev)
        {
            try
            {
                var pl = RedCradleEvent.PlayerOfPublic(ev);
                if (pl != null)
                {
                    RedCradleEvent.AddCardsPublic(pl, c => c is ZhijiCard && (c as ZhijiCard) != null && c.Type == MegaCrit.Sts2.Core.Entities.Cards.CardType.Power, 1);
                    ZhijiStore.QueueEventHunger(pl, 15);
                    ZLog.W("hunger theater: act +1 power card, next combat hunger +15");
                }
            }
            catch (Exception e) { ZLog.W("theater act fail " + e.Message); }
            Finish(ev, "HUNGER_THEATER.pages.ACT.description");
            await Task.CompletedTask;
        }

        static async Task Watch(EventModel ev)
        {
            try
            {
                var pl = RedCradleEvent.PlayerOfPublic(ev);
                if (pl != null)
                {
                    int ascW = AscScale.Of(pl);
                    int goldW = AscScale.EventGold(pl, 60);
                    pl.Gold += goldW;
                    if (pl.Creature != null)
                    {
                        int loss = (int)System.Math.Ceiling(pl.Creature.MaxHp * 0.05);
                        pl.Creature.SetMaxHpInternal(System.Math.Max(1, pl.Creature.MaxHp - loss));
                    }
                    ZLog.W("hunger theater: watch +" + goldW + " gold -5% maxhp (base=60 asc=" + ascW + " total=" + pl.Gold + ")");
                }
            }
            catch (Exception e) { ZLog.W("theater watch fail " + e.Message); }
            Finish(ev, "HUNGER_THEATER.pages.WATCH.description");
            await Task.CompletedTask;
        }

        static async Task Leave(EventModel ev)
        {
            try
            {
                var pl = RedCradleEvent.PlayerOfPublic(ev);
                if (pl != null && pl.Creature != null)
                {
                    int heal = (int)System.Math.Ceiling(pl.Creature.MaxHp * 0.10);
                    pl.Creature.HealInternal(heal);
                }
            }
            catch (Exception e) { ZLog.W("theater leave fail " + e.Message); }
            Finish(ev, "HUNGER_THEATER.pages.LEAVE.description");
            await Task.CompletedTask;
        }
    }


    // ===== 战备会议（红神纹章三选一）=====
    public static class WarCouncilEvent
    {
        public const string Hijacked = "MegaCrit.Sts2.Core.Models.Events.RanwidTheElder";

        static LocString L(string key) => new LocString("events", key);
        public static LocString Title() => L("WAR_COUNCIL.title");
        public static LocString InitialDescription() => L("WAR_COUNCIL.pages.INITIAL.description");

        public static IReadOnlyList<EventOption> BuildOptions(EventModel ev)
        {
            var war = new EventOption(ev, EvGuard.Wrap(ev, "WAR_COUNCIL.pages.INITIAL.description", "warcouncil", () => War(ev)), L("WAR_COUNCIL.options.WAR.title"), L("WAR_COUNCIL.options.WAR.description"), "WAR", System.Array.Empty<IHoverTip>());
            var guard = new EventOption(ev, EvGuard.Wrap(ev, "WAR_COUNCIL.pages.INITIAL.description", "warcouncil", () => Guard(ev)), L("WAR_COUNCIL.options.GUARD.title"), L("WAR_COUNCIL.options.GUARD.description"), "GUARD", System.Array.Empty<IHoverTip>());
            // 3.3.79（第 21 轮）：补上均衡纹章——3.3.65 新增的第三枚纹章此前只进遗物池，
            // 战备会议（“三纹章”事件）只有战/守两个选项，均形态玩家没有对应的确定性来源。
            var balance = new EventOption(ev, EvGuard.Wrap(ev, "WAR_COUNCIL.pages.INITIAL.description", "warcouncil", () => Balance(ev)), L("WAR_COUNCIL.options.BALANCE.title"), L("WAR_COUNCIL.options.BALANCE.description"), "BALANCE", System.Array.Empty<IHoverTip>());
            var leave = new EventOption(ev, EvGuard.Wrap(ev, "WAR_COUNCIL.pages.INITIAL.description", "warcouncil", () => Leave(ev)), L("WAR_COUNCIL.options.LEAVE.title"), L("WAR_COUNCIL.options.LEAVE.description"), "LEAVE", System.Array.Empty<IHoverTip>());
            return new List<EventOption> { war, guard, balance, leave };
        }

        static void Finish(EventModel ev, string key)
        {
            EvGuard.Finish(ev, key);
        }

        static void PayHp(Player pl, double pct)
        {
            try
            {
                if (pl == null || pl.Creature == null) return;
                int loss = (int)System.Math.Ceiling(pl.Creature.MaxHp * pct);
                pl.Creature.SetMaxHpInternal(System.Math.Max(1, pl.Creature.MaxHp - loss));
                ZLog.W("war council -maxhp " + loss);
            }
            catch (Exception eP) { ZLog.W("war council payhp fail " + eP.GetBaseException().Message); }
        }

        static async Task War(EventModel ev)
        {
            try
            {
                var pl = RedCradleEvent.PlayerOfPublic(ev);
                if (pl != null)
                {
                    // 3.3.104（P2 #2）：先 await 纹章入包，成功后再 PayHp；失败不扣血、恢复选项。
                    bool ok = await RelicGrant.Obtain<WarSigil>(pl, "war council war", "WAR_SIGIL", true);
                    if (!ok)
                    {
                        ZLog.W("war council war aborted: sigil obtain failed, restoring options for retry");
                        EvGuard.RestoreOrFinish(ev, "WAR_COUNCIL.pages.INITIAL.description", InitialDescription(), BuildOptions(ev));
                        return;
                    }
                    PayHp(pl, 0.05);
                }
            }
            catch (Exception e) { ZLog.W("war council war fail " + e.Message); }
            Finish(ev, "WAR_COUNCIL.pages.WAR.description");
            await Task.CompletedTask;
        }

        static async Task Guard(EventModel ev)
        {
            try
            {
                var pl = RedCradleEvent.PlayerOfPublic(ev);
                if (pl != null)
                {
                    bool ok = await RelicGrant.Obtain<GuardSigil>(pl, "war council guard", "GUARD_SIGIL", true);
                    if (!ok)
                    {
                        ZLog.W("war council guard aborted: sigil obtain failed, restoring options for retry");
                        EvGuard.RestoreOrFinish(ev, "WAR_COUNCIL.pages.INITIAL.description", InitialDescription(), BuildOptions(ev));
                        return;
                    }
                    PayHp(pl, 0.05);
                }
            }
            catch (Exception e) { ZLog.W("war council guard fail " + e.Message); }
            Finish(ev, "WAR_COUNCIL.pages.GUARD.description");
            await Task.CompletedTask;
        }

        static async Task Balance(EventModel ev)
        {
            try
            {
                var pl = RedCradleEvent.PlayerOfPublic(ev);
                if (pl != null)
                {
                    bool ok = await RelicGrant.Obtain<BalanceSigil>(pl, "war council balance", "BALANCE_SIGIL", true);
                    if (!ok)
                    {
                        ZLog.W("war council balance aborted: sigil obtain failed, restoring options for retry");
                        EvGuard.RestoreOrFinish(ev, "WAR_COUNCIL.pages.INITIAL.description", InitialDescription(), BuildOptions(ev));
                        return;
                    }
                    PayHp(pl, 0.05);
                }
            }
            catch (Exception e) { ZLog.W("war council balance fail " + e.Message); }
            Finish(ev, "WAR_COUNCIL.pages.BALANCE.description");
            await Task.CompletedTask;
        }

        static async Task Leave(EventModel ev)
        {
            try
            {
                var pl = RedCradleEvent.PlayerOfPublic(ev);
                if (pl != null && pl.Creature != null)
                {
                    int heal = (int)System.Math.Ceiling(pl.Creature.MaxHp * 0.10);
                    pl.Creature.HealInternal(heal);
                }
            }
            catch (Exception e) { ZLog.W("war council leave fail " + e.Message); }
            Finish(ev, "WAR_COUNCIL.pages.LEAVE.description");
            await Task.CompletedTask;
        }
    }


    // ===== 丰收祭（收割体系事件）=====
    public static class HarvestFestivalEvent
    {
        public const string Hijacked = "MegaCrit.Sts2.Core.Models.Events.SelfHelpBook";

        static LocString L(string key) => new LocString("events", key);
        public static LocString Title() => L("HARVEST_FEST.title");
        public static LocString InitialDescription() => L("HARVEST_FEST.pages.INITIAL.description");

        public static IReadOnlyList<EventOption> BuildOptions(EventModel ev)
        {
            var sell = new EventOption(ev, EvGuard.Wrap(ev, "HARVEST_FEST.pages.INITIAL.description", "harvestfestival", () => Sell(ev)), L("HARVEST_FEST.options.SELL.title"), L("HARVEST_FEST.options.SELL.description"), "SELL", System.Array.Empty<IHoverTip>());
            var scythe = new EventOption(ev, EvGuard.Wrap(ev, "HARVEST_FEST.pages.INITIAL.description", "harvestfestival", () => Scythe(ev)), L("HARVEST_FEST.options.SCYTHE.title"), L("HARVEST_FEST.options.SCYTHE.description"), "SCYTHE", System.Array.Empty<IHoverTip>());
            var leave = new EventOption(ev, EvGuard.Wrap(ev, "HARVEST_FEST.pages.INITIAL.description", "harvestfestival", () => Leave(ev)), L("HARVEST_FEST.options.LEAVE.title"), L("HARVEST_FEST.options.LEAVE.description"), "LEAVE", System.Array.Empty<IHoverTip>());
            return new List<EventOption> { sell, scythe, leave };
        }

        static void Finish(EventModel ev, string key)
        {
            EvGuard.Finish(ev, key);
        }

        static async Task Sell(EventModel ev)
        {
            try
            {
                var pl = RedCradleEvent.PlayerOfPublic(ev);
                if (pl != null)
                {
                    var st = ZhijiStore.Of(pl);
                    int ascH = AscScale.Of(pl);
                    int baseGoldH = st.Reap / 2;
                    int gold = AscScale.EventGold(pl, baseGoldH);
                    st.Reap = 0;
                    pl.Gold += gold;
                    ZLog.W("harvest fest: sell reap -> gold " + gold + " (base=" + baseGoldH + " asc=" + ascH + " total=" + pl.Gold + ")");
                }
            }
            catch (Exception e) { ZLog.W("harvest fest sell fail " + e.Message); }
            Finish(ev, "HARVEST_FEST.pages.SELL.description");
            await Task.CompletedTask;
        }

        static async Task Scythe(EventModel ev)
        {
            try
            {
                var pl = RedCradleEvent.PlayerOfPublic(ev);
                if (pl != null) RedCradleEvent.AddCardsPublic(pl, c => c is ReapScythe, 1);
            }
            catch (Exception e) { ZLog.W("harvest fest scythe fail " + e.Message); }
            Finish(ev, "HARVEST_FEST.pages.SCYTHE.description");
            await Task.CompletedTask;
        }

        static async Task Leave(EventModel ev)
        {
            try
            {
                var pl = RedCradleEvent.PlayerOfPublic(ev);
                if (pl != null && pl.Creature != null)
                {
                    int heal = (int)System.Math.Ceiling(pl.Creature.MaxHp * 0.10);
                    pl.Creature.HealInternal(heal);
                }
            }
            catch (Exception e) { ZLog.W("harvest fest leave fail " + e.Message); }
            Finish(ev, "HARVEST_FEST.pages.LEAVE.description");
            await Task.CompletedTask;
        }
    }


    // ===== 孵化完成（失控红神路线入口）=====
    public static class HatchEvent
    {
        public const string Hijacked = "MegaCrit.Sts2.Core.Models.Events.Reflections";
        public const string HijackedB = "MegaCrit.Sts2.Core.Models.Events.DenseVegetation";
        public const string HijackedC = "MegaCrit.Sts2.Core.Models.Events.SunkenTreasury";

        static LocString L(string key) => new LocString("events", key);
        public static LocString Title() => L("HATCH.title");
        public static LocString InitialDescription() => L("HATCH.pages.INITIAL.description");

        public static IReadOnlyList<EventOption> BuildOptions(EventModel ev)
        {
            var accept = new EventOption(ev, EvGuard.Wrap(ev, "HATCH.pages.INITIAL.description", "hatch", () => Accept(ev)), L("HATCH.options.ACCEPT.title"), L("HATCH.options.ACCEPT.description"), "ACCEPT", System.Array.Empty<IHoverTip>());
            var refuse = new EventOption(ev, EvGuard.Wrap(ev, "HATCH.pages.INITIAL.description", "hatch", () => Refuse(ev)), L("HATCH.options.REFUSE.title"), L("HATCH.options.REFUSE.description"), "REFUSE", System.Array.Empty<IHoverTip>());
            return new List<EventOption> { accept, refuse };
        }

        static void Finish(EventModel ev, string key)
        {
            EvGuard.Finish(ev, key);
        }

        static async Task Accept(EventModel ev)
        {
            try
            {
                var pl = RedCradleEvent.PlayerOfPublic(ev);
                if (pl != null)
                {
                    // 3.3.100（第四波 P1 #2）：先确认失控之心真正入包，再结算附魔/赠牌/完成位。
                    // 失败（异常或注入）时不置 HatchSeen、不 Finish，事件保持打开可重试。
                    bool haveHeart = RelicGrant.Has<UnboundHeart>(pl);
                    if (!haveHeart) haveHeart = await RelicGrant.Obtain<UnboundHeart>(pl, "hatch", "UNBOUND_HEART");
                    if (!haveHeart)
                    {
                        ZLog.W("hatch accept aborted: heart obtain failed, restoring options for retry");
                        EvGuard.RestoreOrFinish(ev, "HATCH.pages.INITIAL.description", InitialDescription(), BuildOptions(ev));
                        return;
                    }
                    // 全牌组附魔「失控」
                    int n = 0;
                    try
                    {
                        if (pl.Deck != null && pl.Deck.Cards != null)
                            foreach (var c in pl.Deck.Cards)
                            {
                                if (c == null) continue;
                                if (c.Type != MegaCrit.Sts2.Core.Entities.Cards.CardType.Attack && c.Type != MegaCrit.Sts2.Core.Entities.Cards.CardType.Skill) continue;
                                try { MegaCrit.Sts2.Core.Commands.CardCmd.Enchant<UnboundRage>(c, 1m); n++; } catch { }
                            }
                    }
                    catch (Exception eE) { ZLog.W("hatch enchant fail " + eE.Message); }
                    ZLog.W("hatch accepted: enchanted " + n + " cards");
                    try { ZhijiRun.Set(pl, ZhijiRun.HatchSeen); } catch { }
                    // 附赠三张基础召唤牌，保证变身后有虫可用
                    try
                    {
                        RedCradleEvent.AddCardsPublic(pl, c => c is FeastCall, 1, true);
                        RedCradleEvent.AddCardsPublic(pl, c => c is MultiplyGuest, 1, true);
                        RedCradleEvent.AddCardsPublic(pl, c => c is SacrificeGuest, 1, true);
                        ZLog.W("hatch granted 3 summon cards");
                    }
                    catch (Exception eGs) { ZLog.W("hatch grant summons fail " + eGs.Message); }
                }
            }
            catch (Exception e) { ZLog.W("hatch accept fail " + e.Message); }
            Finish(ev, "HATCH.pages.ACCEPT.description");
            await Task.CompletedTask;
        }

        static async Task Refuse(EventModel ev)
        {
            try
            {
                var pl = RedCradleEvent.PlayerOfPublic(ev);
                if (pl != null)
                {
                    int ascR = AscScale.Of(pl);
                    int goldR = AscScale.EventGold(pl, 75);
                    pl.Gold += goldR;
                    int healedR = 0;
                    if (pl.Creature != null) { healedR = (int)System.Math.Ceiling(pl.Creature.MaxHp * 0.10); pl.Creature.HealInternal(healedR); }
                    ZLog.W("hatch refused: gold +" + goldR + " (base=75 asc=" + ascR + " total=" + pl.Gold + ") heal=" + healedR);
                    try { ZhijiRun.Set(pl, ZhijiRun.HatchSeen); } catch { }
                    // 3.3.97（并行内容提案 P0）：记下拒绝，让本幕下一个非远古事件可以出现「孵化·余温」。
                    try { ZhijiRun.Set(pl, ZhijiRun.HatchRefused); } catch { }
                }
            }
            catch (Exception e) { ZLog.W("hatch refuse fail " + e.Message); }
            Finish(ev, "HATCH.pages.REFUSE.description");
            await Task.CompletedTask;
        }
    }

    // 3.3.97（并行内容提案 P0）：红神三连第二入口「孵化·余温」。
    // 在首幕拒绝「孵化完成」后，本幕下一个非远古/Neow 事件被劫持为余温：仍可补签（失控之心 +
    // 全牌组附魔 + 1 张随机召唤牌，失去 10% 最大生命），或彻底熄火（+25 金、回复 8% 最大生命）。
    // 完成后 Act2 红神之心 / Act3 红神余宴照常出现；比早签少 2 张召唤牌并多付 10% 生命作为“晚签成本”。
    public static class HatchLateEvent
    {
        public const int MaxHpLossPercent = 10;
        public const int ExtinguishGold = 25;
        public const int ExtinguishHealPercent = 8;

        static LocString L(string key) => new LocString("events", key);
        public static LocString Title() => L("HATCH_LATE.title");
        public static LocString InitialDescription() => L("HATCH_LATE.pages.INITIAL.description");

        // 纯函数门槛：首幕 + 未持失控之心 + 已见过孵化 + 已拒绝 + 尚未晚签。
        public static bool Eligible(int actIndex, bool hasUnboundHeart, bool hatchSeen, bool hatchRefused, bool hatchLateDone)
            => actIndex == 0 && !hasUnboundHeart && hatchSeen && hatchRefused && !hatchLateDone;

        public static IReadOnlyList<EventOption> BuildOptions(EventModel ev)
        {
            var accept = new EventOption(ev, EvGuard.Wrap(ev, "HATCH_LATE.pages.INITIAL.description", "hatchlate accept", () => Accept(ev)), L("HATCH_LATE.options.ACCEPT.title"), L("HATCH_LATE.options.ACCEPT.description"), "ACCEPT", System.Array.Empty<IHoverTip>());
            var extinguish = new EventOption(ev, EvGuard.Wrap(ev, "HATCH_LATE.pages.INITIAL.description", "hatchlate extinguish", () => Extinguish(ev)), L("HATCH_LATE.options.EXTINGUISH.title"), L("HATCH_LATE.options.EXTINGUISH.description"), "EXTINGUISH", System.Array.Empty<IHoverTip>());
            return new List<EventOption> { accept, extinguish };
        }

        static void Finish(EventModel ev, string key)
        {
            EvGuard.Finish(ev, key);
        }

        // 全牌组 Attack/Skill 附魔「失控」——与早签共用同一规则（早签在 HatchEvent.Accept 内联）。
        public static int EnchantDeck(Player pl, string tag)
        {
            int n = 0;
            try
            {
                if (pl != null && pl.Deck != null && pl.Deck.Cards != null)
                    foreach (var c in pl.Deck.Cards)
                    {
                        if (c == null) continue;
                        if (c.Type != MegaCrit.Sts2.Core.Entities.Cards.CardType.Attack && c.Type != MegaCrit.Sts2.Core.Entities.Cards.CardType.Skill) continue;
                        try { MegaCrit.Sts2.Core.Commands.CardCmd.Enchant<UnboundRage>(c, 1m); n++; } catch { }
                    }
            }
            catch (Exception e) { ZLog.W(tag + " enchant fail " + e.Message); }
            return n;
        }

        static async Task Accept(EventModel ev)
        {
            try
            {
                var pl = RedCradleEvent.PlayerOfPublic(ev);
                if (pl != null)
                {
                    // 3.3.100（第四波 P1 #2）：先确认失控之心入包，再附魔/扣最大生命/发召唤牌/置完成位。
                    // 失败则不置 HatchLateDone、不 Finish，事件保持打开可重试。
                    bool haveHeart = RelicGrant.Has<UnboundHeart>(pl);
                    if (!haveHeart) haveHeart = await RelicGrant.Obtain<UnboundHeart>(pl, "hatchlate", "UNBOUND_HEART");
                    if (!haveHeart)
                    {
                        ZLog.W("hatchlate accept aborted: heart obtain failed, restoring options for retry");
                        EvGuard.RestoreOrFinish(ev, "HATCH_LATE.pages.INITIAL.description", InitialDescription(), BuildOptions(ev));
                        return;
                    }
                    // 3.3.106（第六波 P2 #4）：成功获物后先置完成位/新位；后续附魔、扣 MaxHp、发牌
                    // 各自局部兜住，外层 catch 仍 Finish 时不会丢位（否则熄火/迁移会误判、可重领）。
                    try { ZhijiRun.Set(pl, ZhijiRun.HatchLateDone); } catch { }
                    // 3.3.104（第五波 P2 #3）：仅“成功晚签并拿到失控之心”的分支置位；熄火不置位。
                    try { ZhijiRun.Set(pl, ZhijiRun.HatchLateSigned); } catch { }
                    int ench = EnchantDeck(pl, "hatchlate");
                    int lost = 0;
                    try
                    {
                        if (pl.Creature != null)
                        {
                            lost = (int)System.Math.Ceiling(pl.Creature.MaxHp * MaxHpLossPercent / 100.0);
                            pl.Creature.SetMaxHpInternal(System.Math.Max(1, pl.Creature.MaxHp - lost));
                        }
                    }
                    catch (Exception eHp) { ZLog.W("hatchlate maxhp fail " + eHp.GetBaseException().Message); }
                    // 随机 1 张基础召唤牌（早签给三张，晚签只给一张，作为迟到的成本）。
                    try
                    {
                        RedCradleEvent.AddCardsPublic(pl, c => c is FeastCall || c is MultiplyGuest || c is SacrificeGuest, 1, true);
                    }
                    catch (Exception eGs) { ZLog.W("hatchlate grant summon fail " + eGs.Message); }
                    ZLog.W("hatchlate accepted: enchanted " + ench + " cards maxhp -" + lost + " max=" + (pl.Creature != null ? pl.Creature.MaxHp : -1));
                }
            }
            catch (Exception e) { ZLog.W("hatchlate accept fail " + e.Message); }
            Finish(ev, "HATCH_LATE.pages.ACCEPT.description");
            await Task.CompletedTask;
        }

        static async Task Extinguish(EventModel ev)
        {
            try
            {
                var pl = RedCradleEvent.PlayerOfPublic(ev);
                if (pl != null)
                {
                    int ascE = AscScale.Of(pl);
                    int goldE = AscScale.EventGold(pl, ExtinguishGold);
                    pl.Gold += goldE;
                    int healed = 0;
                    if (pl.Creature != null)
                    {
                        healed = (int)System.Math.Ceiling(pl.Creature.MaxHp * ExtinguishHealPercent / 100.0);
                        pl.Creature.HealInternal(healed);
                    }
                    try { ZhijiRun.Set(pl, ZhijiRun.HatchLateDone); } catch { }
                    ZLog.W("hatchlate extinguished: gold +" + goldE + " heal " + healed
                        + " now=" + (pl.Creature != null ? pl.Creature.CurrentHp : -1) + "/" + (pl.Creature != null ? pl.Creature.MaxHp : -1)
                        + " gold=" + pl.Gold + " asc=" + ascE + " baseGold=" + ExtinguishGold);
                }
            }
            catch (Exception e) { ZLog.W("hatchlate extinguish fail " + e.Message); }
            Finish(ev, "HATCH_LATE.pages.EXTINGUISH.description");
            await Task.CompletedTask;
        }
    }


    /// 第二层事件：红神之心（必须先完成第一层「孵化」并持有失控之心）
    public static class RedGodHeartEvent
    {
        static LocString L(string key) => new LocString("events", key);
        public static LocString Title() => L("RED_HEART.title");
        public static LocString InitialDescription() => L("RED_HEART.pages.INITIAL.description");

        public static IReadOnlyList<EventOption> BuildOptions(EventModel ev)
        {
            var accept = new EventOption(ev, EvGuard.Wrap(ev, "RED_HEART.pages.ACCEPT.description", "red heart accept", () => Accept(ev)), L("RED_HEART.options.ACCEPT.title"), L("RED_HEART.options.ACCEPT.description"), "ACCEPT", System.Array.Empty<IHoverTip>());
            var open = new EventOption(ev, EvGuard.Wrap(ev, "RED_HEART.pages.OPEN.description", "red heart open", () => OpenRib(ev)), L("RED_HEART.options.OPEN.title"), L("RED_HEART.options.OPEN.description"), "OPEN", System.Array.Empty<IHoverTip>());
            var leave = new EventOption(ev, EvGuard.Wrap(ev, "RED_HEART.pages.LEAVE.description", "red heart leave", () => Leave(ev)), L("RED_HEART.options.LEAVE.title"), L("RED_HEART.options.LEAVE.description"), "LEAVE", System.Array.Empty<IHoverTip>());
            return new List<EventOption> { accept, open, leave };
        }

        static void Finish(EventModel ev, string key)
        {
            EvGuard.Finish(ev, key);
        }

        static void Consume(Player pl)
        {
            try
            {
                var st = ZhijiStore.Of(pl);
                st.RedHeartPending = false; st.RedHeartDone = true;
                ZhijiRun.Set(pl, ZhijiRun.RedHeartDone);
            }
            catch { }
        }

        static async Task Accept(EventModel ev)
        {
            bool obtained = false;
            try
            {
                var pl = RedCradleEvent.PlayerOfPublic(ev);
                if (pl != null)
                {
                    // 3.3.100（第四波 P1 #2）：红神之心入包失败不扣最大生命、不置 RedHeartDone、不 Finish。
                    bool haveHeart = await RelicGrant.Obtain<RedGodHeart>(pl, "red heart", "RED_GOD_HEART");
                    if (!haveHeart)
                    {
                        ZLog.W("red heart accept aborted: obtain failed, restoring options for retry");
                        EvGuard.RestoreOrFinish(ev, "RED_HEART.pages.INITIAL.description", InitialDescription(), BuildOptions(ev));
                        return;
                    }
                    obtained = true;
                    // 3.3.104（第五波 P2 #5）：SetMaxHpInternal 等抛错时不能让外层 catch 直接 Finish 而
                    // 不置 Consume（否则红心可再触发并再扣 10% 最大生命）。这里局部兜住，成功获物后
                    // 无论扣血是否成功都 Consume + 置 RedHeartAccepted，再 Finish。
                    try
                    {
                        EvGuard.InjectMaxHpFail();
                        if (pl.Creature != null)
                        {
                            int loss = (int)System.Math.Ceiling(pl.Creature.MaxHp * 0.10);
                            pl.Creature.SetMaxHpInternal(System.Math.Max(1, pl.Creature.MaxHp - loss));
                        }
                    }
                    catch (Exception eHp) { ZLog.W("red heart maxhp fail " + eHp.GetBaseException().Message); }
                    ZLog.W("red heart accepted");
                    Consume(pl);
                    // 3.3.104（P2 #3）：只在“成功领受并拿到红神之心”的分支置位；剖胸/关门不置位。
                    try { ZhijiRun.Set(pl, ZhijiRun.RedHeartAccepted); } catch { }
                }
                else Consume(pl);
            }
            catch (Exception e)
            {
                ZLog.W("red heart accept fail " + e.Message);
                // 成功获物后的意外异常：仍置完成位与 RedHeartAccepted，避免同一局再触发再扣 10%。
                if (obtained)
                {
                    try
                    {
                        var pl2 = RedCradleEvent.PlayerOfPublic(ev);
                        Consume(pl2);
                        if (pl2 != null) ZhijiRun.Set(pl2, ZhijiRun.RedHeartAccepted);
                    }
                    catch { }
                }
            }
            Finish(ev, "RED_HEART.pages.ACCEPT.description");
            await Task.CompletedTask;
        }

        static async Task OpenRib(EventModel ev)
        {
            try
            {
                var pl = RedCradleEvent.PlayerOfPublic(ev);
                if (pl != null)
                {
                    try
                    {
                        if (pl.Osty != null && !pl.Osty.IsDead)
                        {
                            // 3.3.67（O-39）：事件奖励的 +10 也走统一上限（普通 60 / 眷属 80）
                            int ribGrow = ZhijiStore.GrowOstyMaxHp(pl, 10, 0);
                            if (ribGrow > 0) pl.Osty.HealInternal(ribGrow);
                            ZLog.W("red heart open rib grow +" + ribGrow + " max=" + pl.Osty.MaxHp);
                        }
                        else
                        {
                            RedCradleEvent.AddCardsPublic(pl, c => c is ZhijiCard, 2, true);
                        }
                    }
                    catch { }
                    if (pl.Creature != null) pl.Creature.LoseHpInternal(8);
                    ZLog.W("red heart opened rib");
                }
                Consume(pl);
            }
            catch (Exception e) { ZLog.W("red heart open fail " + e.Message); }
            Finish(ev, "RED_HEART.pages.OPEN.description");
            await Task.CompletedTask;
        }

        static async Task Leave(EventModel ev)
        {
            try
            {
                var pl = RedCradleEvent.PlayerOfPublic(ev);
                if (pl != null && pl.Creature != null)
                {
                    pl.Creature.HealInternal((int)System.Math.Ceiling(pl.Creature.MaxHp * 0.20));
                }
                ZLog.W("red heart left");
                Consume(pl);
            }
            catch (Exception e) { ZLog.W("red heart leave fail " + e.Message); }
            Finish(ev, "RED_HEART.pages.LEAVE.description");
            await Task.CompletedTask;
        }
    }

    // ===== 红神余宴（第三层红神路线收尾事件；借用任意第三层事件，沿用红神之心背景）=====
    // 3.3.80（第 22 轮）：孵化（第一层）→ 红神之心（第二层）→ 红神余宴（第三层）的完整事件链。
    // 持有红神之心且本局未完成时，第三层任意非远古事件都会被劫持；完成一次后恢复宿主原事件。
    // 奖励补上此前 12 个自建事件都缺少的“牌组精简 / 升级”晚盘选项：
    //   留下旧牌 = 随机移除 1 张基础打击/防御 + 60 金；
    //   留下血肉 = 失去 8% 最大生命 → 随机升级 2 张未升级牌；
    //   什么也不留 = 回复 15% 最大生命 + 30 金。
    public static class RedAfterFeastEvent
    {
        public const int Gold = 60;
        public const int MaxHpLossPercent = 8;
        public const int Upgrades = 2;
        public const int HealPercent = 15;
        public const int LeaveGold = 30;

        static LocString L(string key) => new LocString("events", key);
        public static LocString Title() => L("RED_AFTERFEAST.title");
        public static LocString InitialDescription() => L("RED_AFTERFEAST.pages.INITIAL.description");

        // 纯函数门槛（便于 t:redfeast 断言）：第三层 + 持有红神之心 + 本局未做过。
        public static bool Eligible(int actIndex, bool hasRedGodHeart, bool done)
            => actIndex == 2 && hasRedGodHeart && !done;

        public static IReadOnlyList<EventOption> BuildOptions(EventModel ev)
        {
            var luggage = new EventOption(ev, EvGuard.Wrap(ev, "RED_AFTERFEAST.pages.INITIAL.description", "redafterfeast", () => Luggage(ev)), L("RED_AFTERFEAST.options.LUGGAGE.title"), L("RED_AFTERFEAST.options.LUGGAGE.description"), "LUGGAGE", System.Array.Empty<IHoverTip>());
            var flesh = new EventOption(ev, EvGuard.Wrap(ev, "RED_AFTERFEAST.pages.INITIAL.description", "redafterfeast", () => Flesh(ev)), L("RED_AFTERFEAST.options.FLESH.title"), L("RED_AFTERFEAST.options.FLESH.description"), "FLESH", System.Array.Empty<IHoverTip>());
            var leave = new EventOption(ev, EvGuard.Wrap(ev, "RED_AFTERFEAST.pages.INITIAL.description", "redafterfeast", () => Leave(ev)), L("RED_AFTERFEAST.options.LEAVE.title"), L("RED_AFTERFEAST.options.LEAVE.description"), "LEAVE", System.Array.Empty<IHoverTip>());
            return new List<EventOption> { luggage, flesh, leave };
        }

        static void Finish(EventModel ev, string key)
        {
            EvGuard.Finish(ev, key);
        }

        static void Consume(Player pl)
        {
            try { if (pl != null) ZhijiRun.Set(pl, ZhijiRun.RedFeastDone); } catch { }
        }

        static bool IsBasicStrikeOrDefend(CardModel c)
        {
            if (c == null) return false;
            // 3.3.86：新档初始牌组改为自有基础牌（ZhiJiStrike/ZhiJiDefend）；旧档仍是铁甲基础牌，两者都算。
            return c is MegaCrit.Sts2.Core.Models.Cards.StrikeIronclad
                || c is MegaCrit.Sts2.Core.Models.Cards.DefendIronclad
                || c is ZhijiStrike
                || c is ZhijiDefend;
        }

        static async Task Luggage(EventModel ev)
        {
            try
            {
                var pl = RedCradleEvent.PlayerOfPublic(ev);
                if (pl != null)
                {
                    Consume(pl);
                    var rng = new System.Random();
                    CardModel pick = null;
                    var basics = new List<CardModel>();
                    try
                    {
                        if (pl.Deck != null && pl.Deck.Cards != null)
                            foreach (var c in pl.Deck.Cards) if (IsBasicStrikeOrDefend(c)) basics.Add(c);
                    }
                    catch { }
                    if (basics.Count > 0)
                    {
                        pick = basics[rng.Next(basics.Count)];
                        try { await MegaCrit.Sts2.Core.Commands.CardPileCmd.RemoveFromDeck(pick, true); }
                        catch (Exception eRm) { ZLog.W("red afterfeast remove fail " + eRm.Message); pick = null; }
                    }
                    int ascL2 = AscScale.Of(pl);
                    int goldL2 = AscScale.EventGold(pl, Gold);
                    pl.Gold += goldL2;
                    ZLog.W("red afterfeast: luggage removed=" + (pick != null ? pick.Id.Entry : "none")
                        + " basics=" + basics.Count + " deck=" + (pl.Deck != null ? pl.Deck.Cards.Count : -1)
                        + " gold=" + pl.Gold + " goldGain=" + goldL2 + " baseGold=" + Gold + " asc=" + ascL2);
                }
            }
            catch (Exception e) { ZLog.W("red afterfeast luggage fail " + e.Message); }
            Finish(ev, "RED_AFTERFEAST.pages.LUGGAGE.description");
            await Task.CompletedTask;
        }

        static async Task Flesh(EventModel ev)
        {
            try
            {
                var pl = RedCradleEvent.PlayerOfPublic(ev);
                if (pl != null)
                {
                    Consume(pl);
                    int loss = 0;
                    if (pl.Creature != null)
                    {
                        loss = (int)System.Math.Ceiling(pl.Creature.MaxHp * (MaxHpLossPercent / 100.0));
                        pl.Creature.SetMaxHpInternal(System.Math.Max(1, pl.Creature.MaxHp - loss));
                    }
                    var up = new List<CardModel>();
                    try
                    {
                        if (pl.Deck != null && pl.Deck.Cards != null)
                            foreach (var c in pl.Deck.Cards)
                            {
                                if (c == null) continue;
                                bool can = false;
                                try { can = c.IsUpgradable && !c.IsUpgraded; } catch { }
                                if (can) up.Add(c);
                            }
                    }
                    catch { }
                    int candidates = up.Count;
                    var rng = new System.Random();
                    var picked = new List<string>();
                    int n = 0;
                    for (int i = 0; i < Upgrades && up.Count > 0; i++)
                    {
                        int k = rng.Next(up.Count);
                        var card = up[k];
                        up.RemoveAt(k);
                        try
                        {
                            MegaCrit.Sts2.Core.Commands.CardCmd.Upgrade(card);
                            picked.Add(card.Id.Entry);
                            n++;
                        }
                        catch (Exception eUp) { ZLog.W("red afterfeast upgrade fail " + eUp.Message); }
                    }
                    ZLog.W("red afterfeast: flesh -maxhp " + loss + " upgradeCandidates=" + candidates
                        + " upgraded=" + n + " [" + string.Join(",", picked) + "]"
                        + " maxHp=" + (pl.Creature != null ? pl.Creature.MaxHp.ToString() : "?"));
                }
            }
            catch (Exception e) { ZLog.W("red afterfeast flesh fail " + e.Message); }
            Finish(ev, "RED_AFTERFEAST.pages.FLESH.description");
            await Task.CompletedTask;
        }

        static async Task Leave(EventModel ev)
        {
            try
            {
                var pl = RedCradleEvent.PlayerOfPublic(ev);
                if (pl != null)
                {
                    Consume(pl);
                    int heal = 0;
                    if (pl.Creature != null)
                    {
                        heal = (int)System.Math.Ceiling(pl.Creature.MaxHp * (HealPercent / 100.0));
                        pl.Creature.HealInternal(heal);
                    }
                    int ascA = AscScale.Of(pl);
                    int goldA = AscScale.EventGold(pl, LeaveGold);
                    pl.Gold += goldA;
                    ZLog.W("red afterfeast: leave heal=" + heal + " gold=" + pl.Gold + " goldGain=" + goldA + " baseGold=" + LeaveGold + " asc=" + ascA);
                }
            }
            catch (Exception e) { ZLog.W("red afterfeast leave fail " + e.Message); }
            Finish(ev, "RED_AFTERFEAST.pages.LEAVE.description");
            await Task.CompletedTask;
        }
    }

    // 3.3.115（并行内容提案 P1）：第二幕「夜宵摊」流派补课事件（第 15 个自建事件类；选项劫持，不是新 EventModel 注册）。
    // 资格：第二幕 + 未持失控之心/红神之心 + 未完成红神之心（flag 或状态）+ 未做过夜宵摊（ZhijiRun.NightStallDone=1<<9）。
    // 只对 vanilla 非远古事件强制；13 个 mod 专属宿主（WoodCarvings/DollRoom/TabletOfTruth/…）显式让位，
    // 不抢 Diner/WoodCarvings 等已有内容（保证性弱于原提案，但旧内容不回归）。强制链 RedFeast→RedHeart→NightStall→Hatch→HatchLate。
    // 三分支：加辣（-8% 最大生命，4 选 2 张不同牌：割喉/卑贱烙印/回旋/拾穗）；赊账（-10% 最大生命，
    // 4 件未拥有遗物随机 1；全有→EventGold(75)）；只喝汤（+12% 最大生命 + EventGold(20)）。
    // 3.3.115 复核修正（事务式）：先发奖（原子，失败回滚已加牌/已发遗物/已加金币）→ 再扣血/治疗（异常则回滚奖励并恢复选项）
    // → 全部成功后才置 NightStallDone（标志最后）→ 结果页动态注入实际数值（Loc.Inject；失败退回静态规则页）；
    // 任何失败：恢复初始 3 选项可重试、不置位、不扣血、不重复发奖；1 血不致死（至少留 1）；无新美术（复用 event_red_heart）。
    public static class NightStallEvent
    {
        public const int SpicyMaxHpPercent = 8;
        public const int CreditMaxHpPercent = 10;
        public const int SoupHealPercent = 12;
        public const int CreditGold = 75;
        public const int SoupGold = 20;
        public const int SpicyCardCount = 2;
        public const int MaxHpLossFloor = 1;
        public const string DynSpicyKey = "NIGHT_STALL.PAGES.SPICY.RESULT";
        public const string DynCreditKey = "NIGHT_STALL.PAGES.CREDIT.RESULT";
        public const string DynSoupKey = "NIGHT_STALL.PAGES.SOUP.RESULT";

        public static readonly string[] SpicyCardIds = { "SLIT_THROAT", "VILE_BRAND", "DODGE_WHIRL", "GLEAN" };
        public static readonly string[] CreditRelicIds = { "OLD_SCYTHE", "AFTERIMAGE_CHIME", "VILE_PURSE", "BLOOD_NAIL" };

        static readonly System.Random _rng = new System.Random();
        // 测试台（t:nightstall:fail:*）：DebugFailCardStep 0=关 / 1=第一张前失败 / 2=已加第一张后失败；DebugFailHeal=治疗抛错一次。
        public static int DebugFailCardStep;
        public static bool DebugFailHeal;

        static LocString L(string key) => new LocString("events", key);
        public static LocString Title() => L("NIGHT_STALL.title");
        public static LocString InitialDescription() => L("NIGHT_STALL.pages.INITIAL.description");

        // 纯函数资格：act==1 且未持 UnboundHeart/RedGodHeart 且未完成红神之心（flag 或状态）且未做过夜宵摊。
        public static bool Eligible(int actIndex, bool hasUnboundHeart, bool hasRedGodHeart, bool redHeartDone, bool nightStallDone)
            => actIndex == 1 && !hasUnboundHeart && !hasRedGodHeart && !redHeartDone && !nightStallDone;

        public static IReadOnlyList<EventOption> BuildOptions(EventModel ev)
        {
            var spicy = new EventOption(ev, EvGuard.Wrap(ev, "NIGHT_STALL.pages.INITIAL.description", "night stall spicy", () => Spicy(ev)), L("NIGHT_STALL.options.SPICY.title"), L("NIGHT_STALL.options.SPICY.description"), "SPICY", System.Array.Empty<IHoverTip>());
            var credit = new EventOption(ev, EvGuard.Wrap(ev, "NIGHT_STALL.pages.INITIAL.description", "night stall credit", () => Credit(ev)), L("NIGHT_STALL.options.CREDIT.title"), L("NIGHT_STALL.options.CREDIT.description"), "CREDIT", System.Array.Empty<IHoverTip>());
            var soup = new EventOption(ev, EvGuard.Wrap(ev, "NIGHT_STALL.pages.INITIAL.description", "night stall soup", () => Soup(ev)), L("NIGHT_STALL.options.SOUP.title"), L("NIGHT_STALL.options.SOUP.description"), "SOUP", System.Array.Empty<IHoverTip>());
            return new List<EventOption> { spicy, credit, soup };
        }

        static void Finish(EventModel ev, string key) { EvGuard.Finish(ev, key); }

        static string CardName(string id)
        {
            switch (id)
            {
                case "SLIT_THROAT": return "割喉";
                case "VILE_BRAND": return "卑贱烙印";
                case "DODGE_WHIRL": return "回旋";
                case "GLEAN": return "拾穗";
            }
            return id;
        }

        static string RelicName(string id)
        {
            switch (id)
            {
                case "OLD_SCYTHE": return "旧镰刀";
                case "AFTERIMAGE_CHIME": return "残影风铃";
                case "VILE_PURSE": return "卑贱钱袋";
                case "BLOOD_NAIL": return "血契之钉";
            }
            return id;
        }

        static int PctCeil(decimal maxHp, int pct) => (int)System.Math.Ceiling(maxHp * pct / 100m);

        // 按当前最大生命 pct% 向上取整扣除（至少留 1 最大生命 / 1 当前生命，不致死）。
        // 不吞异常（t:failmaxhp 注入的异常会抛出），由调用方回滚奖励并恢复选项。
        static int ApplyMaxHpLoss(Player pl, int pct)
        {
            if (pl == null || pl.Creature == null) throw new InvalidOperationException("night stall: no creature");
            int maxBefore = (int)pl.Creature.MaxHp;
            int hpBefore = (int)pl.Creature.CurrentHp;
            int want = PctCeil(pl.Creature.MaxHp, pct);
            int newMax = System.Math.Max(MaxHpLossFloor, maxBefore - want);
            int lost = maxBefore - newMax;
            EvGuard.InjectMaxHpFail();   // t:failmaxhp：改前异常（调用方回滚奖励）
            try
            {
                if (lost > 0) pl.Creature.SetMaxHpInternal(newMax);
                if (!pl.Creature.IsDead && (int)pl.Creature.CurrentHp < MaxHpLossFloor) pl.Creature.SetCurrentHpInternal(MaxHpLossFloor);
                EvGuard.InjectMaxHpFailAfter();   // t:failmaxhpafter：改后异常（本函数回滚 max/current 后再抛）
                return lost;
            }
            catch (Exception e)
            {
                // 事务完整性（3.3.115 复核）：若 max/current 已部分改动，先尽力恢复原值再抛给调用方回滚奖励。
                try
                {
                    if ((int)pl.Creature.MaxHp != maxBefore) pl.Creature.SetMaxHpInternal(maxBefore);
                    if ((int)pl.Creature.CurrentHp != hpBefore) pl.Creature.SetCurrentHpInternal(hpBefore);
                    ZLog.W("night stall maxhp restore after exception: max=" + (int)pl.Creature.MaxHp + " hp=" + (int)pl.Creature.CurrentHp + " (was " + maxBefore + "/" + hpBefore + ")");
                }
                catch (Exception eR) { ZLog.W("night stall maxhp restore fail " + eR.GetBaseException().Message); }
                ZLog.W("night stall maxhp after-fail: " + e.GetBaseException().Message);
                throw;
            }
        }

        // 原子发牌：随机 2 张不同（4 选 2）→ 逐张加入；任一步失败（含“已加 1 张后”注入/创建失败/验证失败）
        // 都移除已加实例并返回 null；重试不会重复/多发。
        static async Task<List<string>> GrantSpicyCards(Player pl, string tag, List<CardModel> added)
        {
            added.Clear();
            try
            {
                var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                var rs = rm != null ? rm.DebugOnlyGetState() : null;
                if (rs == null || pl == null) return null;
                var protos = new List<CardModel>();
                foreach (var id in SpicyCardIds)
                {
                    CardModel found = null;
                    foreach (var c in MegaCrit.Sts2.Core.Models.ModelDb.AllCards)
                    {
                        if (c == null) continue;
                        if (string.Equals(c.Id.Entry, id, StringComparison.OrdinalIgnoreCase)) { found = c; break; }
                    }
                    if (found != null) protos.Add(found);
                }
                if (protos.Count < SpicyCardCount) { ZLog.W(tag + " cards prototype pool too small " + protos.Count); return null; }
                int i0 = _rng.Next(protos.Count);
                int i1 = _rng.Next(protos.Count - 1);
                if (i1 >= i0) i1++;
                var pick = new List<CardModel> { protos[i0], protos[i1] };
                var ids = new List<string>();
                for (int k = 0; k < pick.Count; k++)
                {
                    if (DebugFailCardStep == 1 && k == 0)
                    {
                        DebugFailCardStep = 0;
                        ZLog.W(tag + " cards injected fail step=before");
                        await RollbackCards(pl, added, tag);
                        return null;
                    }
                    if (DebugFailCardStep == 2 && k == 1)
                    {
                        DebugFailCardStep = 0;
                        ZLog.W(tag + " cards injected fail step=after1");
                        await RollbackCards(pl, added, tag);
                        return null;
                    }
                    var inst = rs.CreateCard(pick[k], pl);
                    if (inst == null) { ZLog.W(tag + " cards create null " + pick[k].Id.Entry); await RollbackCards(pl, added, tag); return null; }
                    await MegaCrit.Sts2.Core.Commands.CardPileCmd.Add(inst,
                        MegaCrit.Sts2.Core.Entities.Cards.PileType.Deck,
                        MegaCrit.Sts2.Core.Entities.Cards.CardPilePosition.Bottom, null, false);
                    added.Add(inst);
                    ids.Add(inst.Id.Entry);
                }
                bool inDeck = added.Count == SpicyCardCount;
                if (inDeck)
                    foreach (var inst in added)
                    {
                        bool foundInst = false;
                        try { if (pl.Deck != null && pl.Deck.Cards != null) foreach (var c in pl.Deck.Cards) if (ReferenceEquals(c, inst)) { foundInst = true; break; } } catch { }
                        if (!foundInst) { inDeck = false; break; }
                    }
                bool distinct = ids.Count == SpicyCardCount && !string.Equals(ids[0], ids[1], StringComparison.OrdinalIgnoreCase);
                if (!inDeck || !distinct)
                {
                    ZLog.W(tag + " cards verify fail inDeck=" + inDeck + " ids=" + string.Join(",", ids));
                    await RollbackCards(pl, added, tag);
                    return null;
                }
                return ids;
            }
            catch (Exception e)
            {
                ZLog.W(tag + " cards fail " + e.GetBaseException().Message);
                await RollbackCards(pl, added, tag);
                return null;
            }
        }

        // 回滚本次已加入牌组的牌（按实例引用；逐张 RemoveFromDeck），保证重试不重复/不多发。
        static async Task RollbackCards(Player pl, List<CardModel> added, string tag)
        {
            try
            {
                if (pl == null || added == null || added.Count == 0) { if (added != null) added.Clear(); return; }
                var inDeck = new List<CardModel>();
                try
                {
                    if (pl.Deck != null && pl.Deck.Cards != null)
                        foreach (var inst in added)
                            foreach (var c in pl.Deck.Cards)
                                if (ReferenceEquals(c, inst)) { inDeck.Add(inst); break; }
                }
                catch { }
                if (inDeck.Count > 0) await MegaCrit.Sts2.Core.Commands.CardPileCmd.RemoveFromDeck(inDeck, false);
                ZLog.W(tag + " rollback cards removed=" + inDeck.Count + "/" + added.Count);
                added.Clear();
            }
            catch (Exception e) { ZLog.W(tag + " rollback cards fail " + e.GetBaseException().Message); }
        }

        static string RelicKind(RelicModel r)
        {
            if (r is OldScythe) return "OLD_SCYTHE";
            if (r is AfterimageChime) return "AFTERIMAGE_CHIME";
            if (r is VilePurse) return "VILE_PURSE";
            if (r is BloodNail) return "BLOOD_NAIL";
            return "";
        }

        // 回滚一件刚发放的遗物（瞻账后扣血失败时）：只移除一件该类型实例。
        static bool RollbackRelic(Player pl, string id, string tag)
        {
            try
            {
                if (pl == null || pl.Relics == null || string.IsNullOrEmpty(id)) return false;
                RelicModel target = null;
                foreach (var r in pl.Relics)
                {
                    if (r == null) continue;
                    if (string.Equals(RelicKind(r), id, StringComparison.OrdinalIgnoreCase)) { target = r; break; }
                }
                if (target == null) { ZLog.W(tag + " rollback relic none " + id); return false; }
                pl.RemoveRelicInternal(target, true);
                ZLog.W(tag + " rollback relic=" + id + " ok=True");
                return true;
            }
            catch (Exception e) { ZLog.W(tag + " rollback relic fail " + e.GetBaseException().Message); return false; }
        }

        // 随机 1 件未拥有遗物（4 选 1）；全部已拥有 → how=gold（调用方发 75 金并缩放）；Obtain 失败 → ok=false。
        static async Task<(bool ok, string how, string id)> GrantCredit(Player pl, string tag)
        {
            try
            {
                var unowned = new List<string>();
                if (!RelicGrant.Has<OldScythe>(pl)) unowned.Add("OLD_SCYTHE");
                if (!RelicGrant.Has<AfterimageChime>(pl)) unowned.Add("AFTERIMAGE_CHIME");
                if (!RelicGrant.Has<VilePurse>(pl)) unowned.Add("VILE_PURSE");
                if (!RelicGrant.Has<BloodNail>(pl)) unowned.Add("BLOOD_NAIL");
                if (unowned.Count == 0) { ZLog.W(tag + " relic allOwned -> gold"); return (true, "gold", ""); }
                string pick = unowned[_rng.Next(unowned.Count)];
                bool ok;
                if (pick == "OLD_SCYTHE") ok = await RelicGrant.Obtain<OldScythe>(pl, tag, "OLD_SCYTHE");
                else if (pick == "AFTERIMAGE_CHIME") ok = await RelicGrant.Obtain<AfterimageChime>(pl, tag, "AFTERIMAGE_CHIME");
                else if (pick == "VILE_PURSE") ok = await RelicGrant.Obtain<VilePurse>(pl, tag, "VILE_PURSE");
                else ok = await RelicGrant.Obtain<BloodNail>(pl, tag, "BLOOD_NAIL");
                if (!ok) { ZLog.W(tag + " relic obtain failed pick=" + pick); return (false, "", ""); }
                return (true, "relic", pick);
            }
            catch (Exception e) { ZLog.W(tag + " relic fail " + e.GetBaseException().Message); return (false, "", ""); }
        }

        // 结果页：动态注入实际数值（最大生命变化/牌/遗物/金币；首行即数值，t:event desc 与 V3 都可见）；
        // 注入失败（无运行中 LocManager/表缺失）退回静态规则页 pages.*（仍写明规则与缩放）。
        static void FinishResult(EventModel ev, string dynKey, string staticKey, string text)
        {
            bool inj = false;
            try { inj = Loc.Inject("events", dynKey, text); } catch { }
            try { ZLog.W("night stall page key=" + (inj ? dynKey : staticKey) + " text=" + (text ?? "").Replace("\n", " ")); } catch { }
            Finish(ev, inj ? dynKey : staticKey);
        }

        static async Task Spicy(EventModel ev)
        {
            try
            {
                var pl = RedCradleEvent.PlayerOfPublic(ev);
                if (pl != null)
                {
                    int maxBefore = pl.Creature != null ? (int)pl.Creature.MaxHp : 0;
                    var added = new List<CardModel>();
                    var ids = await GrantSpicyCards(pl, "night stall spicy", added);
                    if (ids == null)
                    {
                        ZLog.W("night stall spicy aborted: cards grant failed, restoring options for retry");
                        EvGuard.RestoreOrFinish(ev, "NIGHT_STALL.pages.INITIAL.description", InitialDescription(), BuildOptions(ev));
                        return;
                    }
                    int lost;
                    try { lost = ApplyMaxHpLoss(pl, SpicyMaxHpPercent); }
                    catch (Exception eHp)
                    {
                        ZLog.W("night stall spicy maxhp fail -> rollback cards: " + eHp.GetBaseException().Message);
                        await RollbackCards(pl, added, "night stall spicy");
                        EvGuard.RestoreOrFinish(ev, "NIGHT_STALL.pages.INITIAL.description", InitialDescription(), BuildOptions(ev));
                        return;
                    }
                    // 发奖与扣血都成功后才置完成位（标志最后）。
                    try { ZhijiRun.Set(pl, ZhijiRun.NightStallDone); } catch (Exception eF) { ZLog.W("night stall spicy flag fail " + eF.Message); }
                    int maxNow = pl.Creature != null ? (int)pl.Creature.MaxHp : 0;
                    int hpNow = pl.Creature != null ? (int)pl.Creature.CurrentHp : 0;
                    ZLog.W("night stall spicy: cards=" + string.Join(",", ids) + " maxhp -" + lost + " max=" + maxNow + " hp=" + hpNow + "/" + maxNow);
                    FinishResult(ev, DynSpicyKey, "NIGHT_STALL.pages.SPICY.description",
                        "最大生命 -" + lost + "（" + maxBefore + "→" + maxNow + "）；获得 2 张不同的牌：" + CardName(ids[0]) + "、" + CardName(ids[1]) + "。\n"
                        + "辣子下锅，呛得你眼泪直流。摊主往你手里塞了两张还沾着油星的牌：「辣到位，手就快。」");
                    await Task.CompletedTask;
                    return;
                }
            }
            catch (Exception e) { ZLog.W("night stall spicy fail " + e.GetBaseException().Message); }
            Finish(ev, "NIGHT_STALL.pages.SPICY.description");
            await Task.CompletedTask;
        }

        static async Task Credit(EventModel ev)
        {
            try
            {
                var pl = RedCradleEvent.PlayerOfPublic(ev);
                if (pl != null)
                {
                    int maxBefore = pl.Creature != null ? (int)pl.Creature.MaxHp : 0;
                    var res = await GrantCredit(pl, "night stall credit");
                    if (!res.ok)
                    {
                        ZLog.W("night stall credit aborted: relic grant failed, restoring options for retry");
                        EvGuard.RestoreOrFinish(ev, "NIGHT_STALL.pages.INITIAL.description", InitialDescription(), BuildOptions(ev));
                        return;
                    }
                    int goldAdded = 0;
                    if (res.how == "gold")
                    {
                        goldAdded = AscScale.EventGold(pl, CreditGold);
                        pl.Gold += goldAdded;
                        ZLog.W("night stall credit: allOwned gold +" + goldAdded + " (base=" + CreditGold + " asc=" + AscScale.Of(pl) + " total=" + pl.Gold + ")");
                    }
                    int lost;
                    try { lost = ApplyMaxHpLoss(pl, CreditMaxHpPercent); }
                    catch (Exception eHp)
                    {
                        ZLog.W("night stall credit maxhp fail -> rollback: " + eHp.GetBaseException().Message);
                        if (res.how == "relic") RollbackRelic(pl, res.id, "night stall credit");
                        else { try { pl.Gold -= goldAdded; } catch { } }
                        EvGuard.RestoreOrFinish(ev, "NIGHT_STALL.pages.INITIAL.description", InitialDescription(), BuildOptions(ev));
                        return;
                    }
                    try { ZhijiRun.Set(pl, ZhijiRun.NightStallDone); } catch (Exception eF) { ZLog.W("night stall credit flag fail " + eF.Message); }
                    int maxNow = pl.Creature != null ? (int)pl.Creature.MaxHp : 0;
                    int hpNow = pl.Creature != null ? (int)pl.Creature.CurrentHp : 0;
                    ZLog.W("night stall credit: relic=" + (res.how == "relic" ? res.id : "-") + " goldAdded=" + goldAdded + " gold=" + pl.Gold
                        + " maxhp -" + lost + " max=" + maxNow + " hp=" + hpNow + "/" + maxNow);
                    string fact = res.how == "relic"
                        ? "最大生命 -" + lost + "（" + maxBefore + "→" + maxNow + "）；获得遗物：" + RelicName(res.id) + "。"
                        : "最大生命 -" + lost + "（" + maxBefore + "→" + maxNow + "）；遗物已全部拥有，改为获得 " + goldAdded + " 金币（当前 " + pl.Gold + "）。";
                    FinishResult(ev, DynCreditKey, "NIGHT_STALL.pages.CREDIT.description",
                        fact + "\n你在账本上按了个手印。摊主翻了翻灶台底下，把东西推过来：「先拿去用，回头饭钱一起算。」");
                    await Task.CompletedTask;
                    return;
                }
            }
            catch (Exception e) { ZLog.W("night stall credit fail " + e.GetBaseException().Message); }
            Finish(ev, "NIGHT_STALL.pages.CREDIT.description");
            await Task.CompletedTask;
        }

        static async Task Soup(EventModel ev)
        {
            try
            {
                var pl = RedCradleEvent.PlayerOfPublic(ev);
                if (pl != null)
                {
                    int ascS = AscScale.Of(pl);
                    int goldS = AscScale.EventGold(pl, SoupGold);
                    pl.Gold += goldS;
                    int hpBefore = pl.Creature != null ? (int)pl.Creature.CurrentHp : 0;
                    int maxNow = pl.Creature != null ? (int)pl.Creature.MaxHp : 0;
                    int healed = 0;
                    try
                    {
                        if (DebugFailHeal) { DebugFailHeal = false; ZLog.W("night stall soup heal injected fail"); throw new InvalidOperationException("injected heal fail"); }
                        if (pl.Creature != null)
                        {
                            healed = (int)System.Math.Ceiling(pl.Creature.MaxHp * (SoupHealPercent / 100.0));
                            pl.Creature.HealInternal(healed);
                        }
                    }
                    catch (Exception eH)
                    {
                        ZLog.W("night stall soup heal fail -> rollback gold: " + eH.GetBaseException().Message);
                        try { pl.Gold -= goldS; } catch { }
                        EvGuard.RestoreOrFinish(ev, "NIGHT_STALL.pages.INITIAL.description", InitialDescription(), BuildOptions(ev));
                        return;
                    }
                    try { ZhijiRun.Set(pl, ZhijiRun.NightStallDone); } catch (Exception eF) { ZLog.W("night stall soup flag fail " + eF.Message); }
                    int hpAfter = pl.Creature != null ? (int)pl.Creature.CurrentHp : 0;
                    int gained = hpAfter - hpBefore;
                    ZLog.W("night stall soup: heal=" + healed + " now=" + hpAfter + "/" + maxNow
                        + " gold +" + goldS + " (base=" + SoupGold + " asc=" + ascS + " total=" + pl.Gold + ") gained=" + gained);
                    FinishResult(ev, DynSoupKey, "NIGHT_STALL.pages.SOUP.description",
                        "回复生命 " + gained + "（" + hpBefore + "→" + hpAfter + "）；获得金币 +" + goldS + "（当前 " + pl.Gold + "）。\n"
                        + "汤很烫，盐放得刚好。你喝完最后一口，摊主收了碗，顺手把几枚硬币推到你面前。");
                    await Task.CompletedTask;
                    return;
                }
            }
            catch (Exception e) { ZLog.W("night stall soup fail " + e.GetBaseException().Message); }
            Finish(ev, "NIGHT_STALL.pages.SOUP.description");
            await Task.CompletedTask;
        }
    }
}
