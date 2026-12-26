using System;
using Godot;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;

namespace Zhiji
{
    /// 让吱咿复用铁甲战士的资源路径（立绘/动画/图标），避免资源缺失崩溃
    public static class CharPatches
    {
        static bool Mine(object inst, ref string __result, string ironcladPath)
        {
            if (!(inst is Zhiji)) return true;
            __result = ironcladPath;
            return false;
        }

        public static bool VisualsPath(CharacterModel __instance, ref string __result)
            => Mine(__instance, ref __result, SceneHelper.GetScenePath("creature_visuals/ironclad"));

        public static bool IconPath(CharacterModel __instance, ref string __result)
            => Mine(__instance, ref __result, SceneHelper.GetScenePath("ui/character_icons/ironclad_icon"));

        public static bool SelectIcon(CharacterModel __instance, ref string __result)
            => Mine(__instance, ref __result, ImageHelper.GetImagePath("packed/character_select/char_select_ironclad.png"));

        public static bool SelectLockedIcon(CharacterModel __instance, ref string __result)
            => Mine(__instance, ref __result, ImageHelper.GetImagePath("packed/character_select/char_select_ironclad_locked.png"));

        public static bool SelectBg(CharacterModel __instance, ref string __result)
            => Mine(__instance, ref __result, SceneHelper.GetScenePath("screens/char_select/char_select_bg_ironclad"));

        public static bool EnergyCounter(CharacterModel __instance, ref string __result)
            => Mine(__instance, ref __result, SceneHelper.GetScenePath("combat/energy_counters/ironclad_energy_counter"));

        public static bool RestSite(CharacterModel __instance, ref string __result)
            => Mine(__instance, ref __result, SceneHelper.GetScenePath("rest_site/characters/ironclad_rest_site"));

        public static bool Merchant(CharacterModel __instance, ref string __result)
            => Mine(__instance, ref __result, SceneHelper.GetScenePath("merchant/characters/ironclad_merchant"));

        public static bool Transition(CharacterModel __instance, ref string __result)
            => Mine(__instance, ref __result, "res://materials/transitions/ironclad_transition_mat.tres");

        public static bool MapMarker(CharacterModel __instance, ref string __result)
            => Mine(__instance, ref __result, ImageHelper.GetImagePath("packed/map/icons/map_marker_ironclad.png"));

        public static bool Trail(CharacterModel __instance, ref string __result)
            => Mine(__instance, ref __result, SceneHelper.GetScenePath("vfx/card_trail_ironclad"));

        // 顶栏/局内头像：直接换成本体立绘纹理
        public static bool IconTexture(CharacterModel __instance, ref Texture2D __result)
        {
            if (!(__instance is Zhiji)) return true;
            var t = Art.Get("zhiji");
            if (t == null) return true;
            __result = t;
            return false;
        }

        // 地图上的玩家标记：换成吱咿头像
        public static void MapMarkerAfter(object __instance, MegaCrit.Sts2.Core.Entities.Players.Player player)
        {
            try
            {
                if (player == null || !(player.Character is Zhiji)) return;
                var tr = __instance as Godot.TextureRect;
                if (tr == null) return;
                var tex = Art.Get("map_marker");
                if (tex == null) { ZLog.W("map marker: no art"); return; }
                tr.Texture = tex;
                ZLog.W("map marker replaced");
            }
            catch (Exception e) { ZLog.W("map marker fail " + e.Message); }
        }

        public static bool TopIconTexture(CharacterModel __instance, ref string __result)
            => Mine(__instance, ref __result, ImageHelper.GetImagePath("ui/top_panel/character_icon_ironclad.png"));

        public static bool TopIconOutline(CharacterModel __instance, ref string __result)
            => Mine(__instance, ref __result, ImageHelper.GetImagePath("ui/top_panel/character_icon_ironclad_outline.png"));

        // 角色按钮初始化后强制解锁并换成铁甲战士图标
        public static void AfterButtonInit(object __instance, MegaCrit.Sts2.Core.Models.CharacterModel character)
        {
            if (!(character is Zhiji)) return;
            var inst = __instance;
            try
            {
                Godot.Callable.From(() => ApplySelectButton(inst)).CallDeferred();
            }
            catch (Exception e) { ZLog.W("button init defer fail " + e.Message); }
        }

        static void ApplySelectButton(object __instance)
        {
            try
            {
                if (__instance == null) return;
                var t = __instance.GetType();
                var tex = Art.Get("zhiji");
                if (tex == null) { ZLog.W("select icon: no art"); return; }

                var iconField = t.GetField("_icon", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                var iconObj = iconField != null ? iconField.GetValue(__instance) : null;
                if (iconObj != null)
                {
                    var p = iconObj.GetType().GetProperty("Texture");
                    if (p != null) { p.SetValue(iconObj, tex); ZLog.W("select icon applied"); }
                }

                var locked = t.GetField("_isLocked", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                if (locked != null) locked.SetValue(__instance, false);
                var lockField = t.GetField("_lock", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                var lockObj = lockField != null ? lockField.GetValue(__instance) : null;
                if (lockObj is CanvasItem ci) ci.Visible = false;
            }
            catch (Exception e) { ZLog.W("select icon fail " + e.Message); }
        }

        public static void AfterSelect(object __instance)
        {
            try
            {
                var t = __instance.GetType();
                var f = t.GetField("_character", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                var ch = f != null ? f.GetValue(__instance) as MegaCrit.Sts2.Core.Models.CharacterModel : null;
                ZLog.W("button focus -> " + (ch != null ? ch.Id.Entry : "?") + (ch is Zhiji ? " (ZHIJI)" : ""));
            }
            catch (Exception e) { ZLog.W("after select fail " + e.Message); }
        }

        public static void AfterScreenSelect(object __instance, object charSelectButton, MegaCrit.Sts2.Core.Models.CharacterModel characterModel)
        {
            try
            {
                // 3.3.93：若入口初始化时 JmcModLib 尚未就绪，进选人页时再试一次注册设置项（幂等）。
                try { if (!ZhijiSettingsBridge.Installed) ZhijiSettingsBridge.TryInstall(); } catch { }
                // 3.3.92（第 35 轮）：v0.115.0 的 NCharacterSelectScreen.SelectCharacter 只剩
                // (NCharacterSelectButton charSelectButton) 一个参数，旧 postfix 的 characterModel
                // 参数名匹配失败 → 整个钩子从未执行（日志 `patch fail ... characterModel not found`），
                // 导致选人页背景覆盖与「变身演出」开关都不生效。这里从按钮的 Character 属性补取。
                if (characterModel == null && charSelectButton != null)
                {
                    try
                    {
                        var cp = charSelectButton.GetType().GetProperty("Character",
                            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                        if (cp != null) characterModel = cp.GetValue(charSelectButton) as MegaCrit.Sts2.Core.Models.CharacterModel;
                    }
                    catch (Exception eC) { ZLog.W("resolve select character fail " + eC.Message); }
                }
                var t = __instance.GetType();
                string nl = "?";
                var nf = t.GetField("_name", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                var nobj = nf != null ? nf.GetValue(__instance) : null;
                if (nobj != null)
                {
                    var tp = nobj.GetType().GetProperty("Text");
                    if (tp != null) nl = System.Convert.ToString(tp.GetValue(nobj));
                }
                var eb = t.GetField("_embarkButton", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                var eobj = eb != null ? eb.GetValue(__instance) : null;
                string dis = "?";
                if (eobj != null)
                {
                    var dp = eobj.GetType().GetProperty("Disabled");
                    if (dp != null) dis = System.Convert.ToString(dp.GetValue(eobj));
                }
                ZLog.W("SCREEN select " + (characterModel != null ? characterModel.Id.Entry : "?") + " name=" + nl + " embarkDisabled=" + dis);
                if (characterModel is Zhiji)
                {
                    try { EnsureAnimToggle(); } catch (Exception eT) { ZLog.W("anim toggle fail " + eT.Message); }
                    // 3.3.14：背景图解码+建纹理是同步开销，放在 SelectCharacter 里会让"出战按钮"
                    // 晚一步才可用（AutoSlay/连点会点空）。改为延后一帧执行。
                    try
                    {
                        var scr = __instance;
                        Godot.Callable.From(() => { try { ApplySelectBg(scr); } catch { } }).CallDeferred();
                    }
                    catch { ApplySelectBg(__instance); }
                }
                else
                {
                    // 3.3.92：从吱咿切到其它角色时隐藏 Root 层开关，避免它留在别的角色选人页上。
                    try { HideAnimToggle(); } catch { }
                }
            }
            catch (Exception e) { ZLog.W("screen select log fail " + e.Message); }
        }

        // 3.3.30：选人页「变身演出」按钮，独立挂在 Root 上（不依赖选人页容器）
        // 3.3.93：三态「开 / 2x / 关」；与 JmcModLib 设置项、t:anim 命令读写同一个 ZhijiPrefs.AnimMode。
        // 3.3.94：同层再挂「角色动态」按钮（完整 / 精简 / 关闭），读写 ZhijiPrefs.MotionMode，
        // 与 JmcModLib 设置项、t:motion 命令、HUD「角色动态」提示共用同一个值。
        static Godot.CanvasLayer _animToggleLayer;
        static Godot.Button _animToggleBtn;
        static Godot.Button _motionToggleBtn;
        // 3.3.109：第三个开关「饥约」（0=关；1–5 级，只循环已解锁级），与 Jmc 第三项、t:contract 共用。
        static Godot.Button _contractToggleBtn;

        /// <summary>供设置桥/调试命令同步按钮文案（不创建按钮）。</summary>
        public static void RefreshAnimToggle()
        {
            try
            {
                ZhijiPrefs.Load();
                if (_animToggleBtn != null && Godot.GodotObject.IsInstanceValid(_animToggleBtn))
                    _animToggleBtn.Text = "变身演出：" + ZhijiSettingsBridge.LabelOf(ZhijiPrefs.AnimMode);
                if (_motionToggleBtn != null && Godot.GodotObject.IsInstanceValid(_motionToggleBtn))
                    _motionToggleBtn.Text = "角色动态：" + ZhijiSettingsBridge.MotionLabelOf(ZhijiPrefs.MotionMode);
                if (_contractToggleBtn != null && Godot.GodotObject.IsInstanceValid(_contractToggleBtn))
                    _contractToggleBtn.Text = "饥约：" + ZhijiContract.LabelOf(ZhijiPrefs.ContractLevel);
            }
            catch { }
        }

        public static void HideAnimToggle()
        {
            try
            {
                if (_animToggleLayer != null && Godot.GodotObject.IsInstanceValid(_animToggleLayer) && _animToggleLayer.Visible)
                {
                    _animToggleLayer.Visible = false;
                    ZLog.W("anim toggle hidden");
                }
            }
            catch { }
        }

        public static void EnsureAnimToggle()
        {
            try
            {
                var tree = Godot.Engine.GetMainLoop() as Godot.SceneTree;
                if (tree == null) return;
                if (_animToggleLayer != null && Godot.GodotObject.IsInstanceValid(_animToggleLayer))
                {
                    RefreshAnimToggle();
                    _animToggleLayer.Visible = true;
                    return;
                }
                ZhijiPrefs.Load();
                _animToggleLayer = new Godot.CanvasLayer();
                _animToggleLayer.Layer = 80;
                _animToggleLayer.Name = "ZhijiAnimToggleLayer";
                tree.Root.AddChild(_animToggleLayer);
                var btn = new Godot.Button();
                btn.Name = "ZhijiAnimToggle";
                btn.Text = "变身演出：" + ZhijiSettingsBridge.LabelOf(ZhijiPrefs.AnimMode);
                btn.Position = new Vector2(60, 640);
                btn.Size = new Vector2(240, 52);
                try { btn.TooltipText = "左键切换：开 → 2 倍速 → 关；也可在 设置 → 模组设置 中修改（立即生效）"; } catch { }
                _animToggleLayer.AddChild(btn);
                _animToggleBtn = btn;
                var bRef = btn;
                btn.Pressed += () =>
                {
                    try
                    {
                        // 3.3.93：三态循环 开(1) → 2x(2) → 关(0) → 开(1)
                        int cur = ZhijiPrefs.AnimMode;
                        int next = cur == 1 ? 2 : (cur == 2 ? 0 : 1);
                        ZhijiSettingsBridge.ApplyMode(next, "charselect");
                        if (Godot.GodotObject.IsInstanceValid(bRef))
                            bRef.Text = "变身演出：" + ZhijiSettingsBridge.LabelOf(ZhijiPrefs.AnimMode);
                        ZLog.W("anim toggle clicked mode=" + ZhijiPrefs.AnimMode + " animOn=" + ZhijiPrefs.AnimOn + " speed=" + ZhijiPrefs.AnimSpeed);
                    }
                    catch { }
                };
                ZLog.W("anim toggle created (root layer)");

                // 3.3.94：「角色动态」三态开关（完整 → 精简 → 关闭），与 Jmc「角色动态」下拉同步。
                var mbtn = new Godot.Button();
                mbtn.Name = "ZhijiMotionToggle";
                mbtn.Text = "角色动态：" + ZhijiSettingsBridge.MotionLabelOf(ZhijiPrefs.MotionMode);
                mbtn.Position = new Vector2(60, 704);
                mbtn.Size = new Vector2(240, 52);
                try { mbtn.TooltipText = "左键切换：完整 → 精简 → 关闭；也可在 设置 → 模组设置 中修改（立即生效）"; } catch { }
                _animToggleLayer.AddChild(mbtn);
                _motionToggleBtn = mbtn;
                var mRef = mbtn;
                mbtn.Pressed += () =>
                {
                    try
                    {
                        int cur = ZhijiPrefs.MotionMode;
                        int next = cur >= 2 ? 0 : cur + 1;
                        ZhijiSettingsBridge.ApplyMotionMode(next, "charselect");
                        if (Godot.GodotObject.IsInstanceValid(mRef))
                            mRef.Text = "角色动态：" + ZhijiSettingsBridge.MotionLabelOf(ZhijiPrefs.MotionMode);
                        ZLog.W("motion toggle clicked mode=" + ZhijiPrefs.MotionMode + " label=" + ZhijiSettingsBridge.MotionLabelOf(ZhijiPrefs.MotionMode));
                    }
                    catch { }
                };
                ZLog.W("motion toggle created (root layer)");

                // 3.3.109：第三开关「饥约」（0=关 → 1 级薄餐 → … → 已解锁最高级 → 关），与 Jmc「饥约」下拉同步。
                var cbtn = new Godot.Button();
                cbtn.Name = "ZhijiContractToggle";
                cbtn.Text = "饥约：" + ZhijiContract.LabelOf(ZhijiPrefs.ContractLevel);
                cbtn.Position = new Vector2(140, 768);
                cbtn.Size = new Vector2(240, 52);
                try { cbtn.TooltipText = "左键切换：关 → 1 级薄餐 → 2 级饥肠 → 3 级慢宴 → 4 级血祭 → 5 级无归（逐级叠加；每级另使开战在场敌人最大生命 +4%；通关 N 级解锁 N+1，1 级默认开放）；也可在 设置 → 模组设置 中修改（下一局生效）"; } catch { }
                _animToggleLayer.AddChild(cbtn);
                _contractToggleBtn = cbtn;
                var cRef = cbtn;
                cbtn.Pressed += () =>
                {
                    try
                    {
                        ZhijiPrefs.Load();
                        int unlocked = ZhijiPrefs.ContractUnlocked;
                        if (unlocked < 1) unlocked = 1;
                        if (unlocked > ZhijiContract.MaxLevel) unlocked = ZhijiContract.MaxLevel;
                        int cur = ZhijiPrefs.ContractLevel;
                        int next = cur >= unlocked ? 0 : cur + 1;
                        ZhijiSettingsBridge.ApplyContract(next, "charselect");
                        if (Godot.GodotObject.IsInstanceValid(cRef))
                            cRef.Text = "饥约：" + ZhijiContract.LabelOf(ZhijiPrefs.ContractLevel);
                        ZLog.W("contract toggle clicked level=" + ZhijiPrefs.ContractLevel + " unlocked=" + ZhijiPrefs.ContractUnlocked);
                    }
                    catch { }
                };
                ZLog.W("contract toggle created (root layer)");
            }
            catch (Exception e) { ZLog.W("ensure anim toggle fail " + e.Message); }
        }

        // 选人界面的背景大图：用我们自己的立绘替换铁甲战士的场景
        static void ApplySelectBg(object screen)
        {
            try
            {
                var t = screen.GetType();
                var bf = t.GetField("_bgContainer", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                var cont = bf != null ? bf.GetValue(screen) as Godot.Control : null;
                if (cont == null) { ZLog.W("no bg container"); return; }
                Godot.TextureRect tr = null;
                foreach (var c in cont.GetChildren())
                {
                    if (c is Godot.TextureRect t0 && t0.Name.ToString() == "ZhijiSelectBg") { tr = t0; continue; }
                    var ci = c as Godot.CanvasItem;
                    if (ci != null) ci.Visible = false;
                }
                var tex = Art.Get("zhiji_bg");
                if (tex == null) { ZLog.W("no bg art"); return; }
                if (tr == null || !Godot.GodotObject.IsInstanceValid(tr))
                {
                    tr = new Godot.TextureRect();
                    tr.Name = "ZhijiSelectBg";
                    tr.ExpandMode = Godot.TextureRect.ExpandModeEnum.IgnoreSize;
                    tr.StretchMode = Godot.TextureRect.StretchModeEnum.KeepAspectCovered;
                    tr.SetAnchorsPreset(Godot.Control.LayoutPreset.FullRect);
                    tr.MouseFilter = Godot.Control.MouseFilterEnum.Ignore;
                    cont.AddChild(tr);
                    ZLog.W("select bg created");
                }
                tr.Texture = tex;
                tr.Visible = true;
                // 3.3.92：3.3.29 在背景容器里创建的旧按钮已删除（3.3.30 起统一由 Root 层
                // EnsureAnimToggle 提供「变身演出」开关；修好 SelectCharacter 钩子后两处会重叠）。
                ZLog.W("select bg applied");
            }
            catch (Exception e) { ZLog.W("select bg fail " + e.Message); }
        }

        // 战斗中的小人：隐藏 Spine，换成我们的贴图
        static bool _visLogged;
        public static void AfterCreateVisuals(object character, object visuals)
        {
            // 不再挂到 creature 节点上（CreateVisuals 早于入树，时序不可靠）
            // 战斗小人改为独立 CanvasLayer 覆盖层，由战斗开始/结束事件控制
        }

        // 能力图标
        public static bool PowerIcon(object __instance, ref Godot.Texture2D __result)
        {
            try
            {
                string key = null;
                switch (__instance.GetType().Name)
                {
                    case "PulsePower": key = "icon_pulse"; break;
                    case "HungerPower": key = "icon_hunger"; break;
                    case "FeastPower": key = "icon_feast"; break;
                    case "StandPower": key = "icon_stand"; break;
                    case "CravingPower": key = "icon_craving"; break;
                    case "BleedPower": key = "icon_bleed"; break;
                    case "ReapPower": key = "icon_hunger"; break;
                    case "AutumnHarvestPower": key = "icon_buff_autumn_harvest"; break;
                    case "SanguineDebtPower": key = "icon_craving"; break;
                    case "BloodBankPower": key = "icon_stilts"; break;
                }
                if (key == null)
                {
                    // 我们自己的 Power 没单独配图时，统一用饥饿图标兜底，避免出现 NO PE 占位图
                    var tn = __instance.GetType().FullName ?? "";
                    if (tn.StartsWith("Zhiji.")) key = "icon_hunger";
                    else return true;
                }
                var t = Art.Get(key);
                if (t == null) return true;
                __result = t;
                return false;
            }
            catch { return true; }
        }

        public static bool RelicIcon(MegaCrit.Sts2.Core.Models.RelicModel __instance, ref Godot.Texture2D __result)
        {
            try
            {
                // 3.3.63（R9-06）：遗物图标此前只在 NRelic.Create 节点上换成本地贴图；
                // 顶栏/提示等走 RelicModel.Icon 的路径仍显示原版占位（如开饭铃一直是 calling_bell）。
                // 统一走同一张本地映射表，让所有获得本地图的遗物在每条 UI 路径上一致。
                var keyName = RelicIconKey(__instance);
                if (keyName == null) return true;
                var t = Art.Get(keyName);
                if (t == null) return true;
                __result = t;
                return false;
            }
            catch { return true; }
        }

        /// 遗物 → 本地图标 key（3.3.63 起 get_Icon 与 NRelic.Create 共用；找不到本地图时由调用方回退原版）。
        public static string RelicIconKey(MegaCrit.Sts2.Core.Models.RelicModel relic)
        {
            if (relic == null) return null;
            switch (relic.GetType().Name)
            {
                case "GoldenShroud": return "icon_shroud";
                case "FleshStilts": return "icon_stilts";
                case "CrimsonStage": return "icon_stage";
                case "BloodGoblet": return "icon_craving";
                case "CarvingKnife": return "icon_bleed";
                case "EndlessPlate": return "icon_feast";
                case "BleedBoard": return "icon_bleed";
                case "DinnerBell": return "icon_bell";
                case "CrimsonCradle": return "icon_cradle";
                case "BloodNail": return "icon_bleed";
                case "Stigmata": return "icon_feast";
                case "BloodFunnel": return "icon_bleed";
                case "VilePurse": return "icon_vile";
                case "HungerBell": return "icon_hunger";
                case "VileCrown": return "icon_vile";
                case "CrimsonVisor": return "icon_feast";
                case "WarSigil": return "icon_feast";
                case "BalanceSigil": return "icon_balance";
                case "RationBag": return "icon_hunger";
                case "OldScythe": return "icon_feast";
                case "Reapstone": return "icon_buff_reap";
                case "UnboundHeart": return "icon_unboundheart";
                case "SatedStomach": return "icon_feast";
                case "ShadowCloak": return "icon_buff_dodge_chance";
                case "AfterimageChime": return "icon_chime";
                case "ForeseeCharm": return "icon_foresee";
                case "RedGodHeart": return "icon_redheart";
                case "GuardSigil": return "icon_bleed";
                case "BloodHourglass": return "icon_bleed";
                case "VileWatch": return "icon_vile";
                case "BlackNapkin": return "icon_bleed";
                default: return null;
            }
        }

        // 遗物的动态描述：跳过原版的变量/图标前缀处理，避免选人界面 NRE
        public static bool RelicDynamicDesc(MegaCrit.Sts2.Core.Models.RelicModel __instance, ref MegaCrit.Sts2.Core.Localization.LocString __result)
        {
            try
            {
                if (!(__instance is FleshStilts) && !(__instance is CrimsonStage)) return true;
                __result = new MegaCrit.Sts2.Core.Localization.LocString("relics", __instance.Id.Entry + ".description");
                return false;
            }
            catch { return true; }
        }

        // 遗物大图（详情页）
        public static bool RelicBigIcon(MegaCrit.Sts2.Core.Models.RelicModel __instance, ref Godot.Texture2D __result)
        {
            try
            {
                // 3.3.64（W4）：详情页大图与顶栏/图标统一走 RelicIconKey：
                // 优先 {key}_big（512px 现有大图），没有则回退 {key}（128px 本地小图）。
                // 之前只有 FleshStilts/CrimsonStage/CrimsonCradle 三件有专属大图，其余 25 件
                // 全部显示同一张 icon_hunger，玩家在遗物详情里看到的是错误图标。
                var key = RelicIconKey(__instance);
                if (key != null)
                {
                    var big = Art.Get(key + "_big");
                    if (big == null) big = Art.Get(key);
                    if (big != null) { __result = big; return false; }
                }
                // 兜底：我们自己但未映射到本地图的遗物，用饥饿大图避免 NO PE 占位。
                var tn = __instance.GetType().FullName ?? "";
                if (tn.StartsWith("Zhiji."))
                {
                    var t = Art.Get("icon_hunger_big");
                    if (t == null) t = Art.Get("icon_hunger");
                    if (t != null) { __result = t; return false; }
                }
                return true;
            }
            catch { return true; }
        }

        // 3.3.68（O-45）：红神之心/失控之心是事件遗物，不在任何 RelicPool 的 AllRelics 中，原版
        // RelicModel.Pool => ModelDb.AllRelicPools.First(p => p.AllRelicIds.Contains(Id)) 会对它们抛
        // “Sequence contains no matching element”。EnergyIconHelper.GetPrefix（遗物详情/提示动态描述）和
        // 其它需要 Pool 的路径都会踩到。把两件事件遗物归到吱咿遗物池，只影响能量图标前缀与池查询，
        // 不会让它们进奖励/商店（池的 AllRelics 不含它们，Random 池仍不会生成）。
        public static bool RelicPool(MegaCrit.Sts2.Core.Models.RelicModel __instance, ref MegaCrit.Sts2.Core.Models.RelicPoolModel __result)
        {
            try
            {
                if (!(__instance is RedGodHeart) && !(__instance is UnboundHeart)) return true;
                var pool = ModelDb.RelicPool<ZhijiRelicPool>();
                if (pool == null) return true;
                __result = pool;
                return false;
            }
            catch { return true; }
        }

        // 卡图：优先用 mod 自带贴图
        static readonly System.Collections.Generic.HashSet<string> _noArtIds = new System.Collections.Generic.HashSet<string>();

        // 3.3.61：卡图候选链收敛成纯函数，运行时与 tools/audit 共用同一份映射，避免审计与实现漂移。
        // 顺序：{ID}_up（仅升级）→ {ID} → 旧 alias/通用图 → drive → zhiji_idle。
        public static System.Collections.Generic.List<string> ArtCandidates(string id, bool upgraded)
        {
            var list = new System.Collections.Generic.List<string>();
            if (string.IsNullOrEmpty(id)) return list;
            // v0.115.0：类名 Brace→ZhijiBrace 后 ID 变为 ZHIJI_BRACE；卡图沿用 brace(_up).png
            string entry = id == "ZHIJI_BRACE" ? "BRACE" : id;
            entry = entry.ToLowerInvariant();
            if (upgraded) list.Add(entry + "_up");
            list.Add(entry);
            // 镜像/衍生卡没有独立立绘时，退回主卡立绘，避免奖励界面拿到 null 纹理卡死
            string alias = null;
            switch (id)
            {
                case "DRIVE_GUARD": alias = "drive"; break;
                case "PULSE_STRIKE": alias = "pulse_aid"; break;
                case "ESCAPE_COVER": alias = "escape"; break;
                case "HUNGER_FEAST": alias = "hunger_feast"; break;
                case "NOURISH": alias = "suture"; break;
                case "FLESH_REND": alias = "gluttony"; break;
                case "FLESH_WALL": alias = "suture"; break;
                case "BALANCE_BLADE": alias = "drive"; break;
                // 3.3.65：新红神牌的本地派生图缺失时，回退到同形态既有红神牌图（仍有 drive/zhiji_idle 兜底）
                case "BLOOD_RAGE": alias = "gluttony"; break;
                case "BLOOD_LANCE": alias = "the_missing"; break;
                case "POISE": alias = "balance_blade"; break;
                default: alias = "zhiji_idle"; break;
            }
            if (!string.IsNullOrEmpty(alias) && !list.Contains(alias)) list.Add(alias);
            // 3.3.35：兜底链——衍生/两用卡如果没有独立立绘，依次退回通用图，
            // 避免"卡面空白但仍占位"（玩家反馈：有概率出现一张空白牌）
            if (!list.Contains("drive")) list.Add("drive");
            if (!list.Contains("zhiji_idle")) list.Add("zhiji_idle");
            return list;
        }

        public static bool CardPortrait(CardModel __instance, ref Texture2D __result)
        {
            if (!(__instance is ZhijiCard)) return true;
            var t = (Texture2D)null;
            string idC = "?";
            try
            {
                idC = __instance.Id.Entry;
                // 升级后的卡用"_up"版本卡面（金色调 + 发光），让升级有视觉反馈
                foreach (var key in ArtCandidates(idC, __instance.IsUpgraded))
                {
                    t = Art.Get(key);
                    if (t != null) break;
                }
            }
            catch { }
            if (t == null)
            {
                if (_noArtIds.Add(idC)) ZLog.W("card art missing (no fallback): " + idC);
                return true;
            }
            __result = t;
            return false;
        }
    }
}
