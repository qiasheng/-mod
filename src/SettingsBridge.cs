using System;
using System.Reflection;

namespace Zhiji
{
    /// <summary>
    /// 3.3.93：把「变身演出：开 / 2x / 关」接入 JmcModLib 的原生模组设置界面（优先路径）。
    /// 3.3.94：同一设置组再注册「角色动态：完整 / 精简 / 关闭」（MotionMode）。
    /// 这里**不引用** JmcModLib 程序集（纯反射），因此没有 JmcModLib 时 mod 仍能正常加载：
    /// 回退入口是选人页「变身演出 / 角色动态」开关与 t:anim、t:motion 调试命令；
    /// 状态可用 t:anim:status / t:motion:status 查看。
    /// 三处读写同一个值（ZhijiPrefs.AnimMode / ZhijiPrefs.MotionMode），改完立即生效并持久化。
    /// </summary>
    public static class ZhijiSettingsBridge
    {
        public const string StorageKey = "zhiji_anim_mode";
        public const string MotionStorageKey = "zhiji_motion_mode";
        public const string GroupName = "吱咿 Zhiji";
        public const string DisplayName = "变身演出";
        public const string Description = "变身与回落演出的播放方式：开=原速完整演出（每局首次全屏，其余就地），2 倍速=两倍速播放，关=完全跳过。修改立即生效并存盘。";
        public const string MotionDisplayName = "角色动态";
        public const string MotionDescription = "战斗内攻击/防御/闪避/受击/待机/收割分镜/骰子/浮字的动态效果：完整=保持现状；精简=动作缩短到 0.20 秒并跳过冲刺与闪白、待机静止、收割只留短斩击、骰子短滚动；关闭=跳过动作与分镜（伤害、点数与浮字照常）。修改立即生效并存盘。";
        // 3.3.109：第三项「饥约」——吱咿专属难度契约 0–5 级（叠在原生晋升上，下一局生效）。
        public const string ContractStorageKey = "zhiji_contract_level";
        public const string ContractDisplayName = "饥约";
        public const string ContractDescription = "吱咿专属难度契约（叠在原生晋升上；下一局开局生效，同一局内不变）：1 薄餐（开局 75 金、自建事件/换牌金币 ×0.75）；2 饥肠（饥饿自伤 7%、变身转化与遗物赠餐减半）；3 慢宴（红神每回合抽牌 4）；4 血祭（变身失去 10% 当前生命、回落治疗减半）；5 无归（药水栏 −1、回落不再回血）。每级另使开战在场敌人最大生命 +4%。通关 N 级解锁 N+1（1 级默认开放）。";
        // 3.3.103（C14）：玩家可见文案统一写「2 倍速」而不是「2x」；ModeFromLabel 仍兼容旧的 "2x" 配置值。
        public static readonly string[] Options = { "开", "2 倍速", "关" };
        public static readonly string[] MotionOptions = { "完整", "精简", "关闭" };
        public static readonly string[] ContractOptions = { "关", "1 级 薄餐", "2 级 饥肠", "3 级 慢宴", "4 级 血祭", "5 级 无归" };
        // 3.3.115（P0）：「首局提示」（原提案“新手提示”；Jmc 按显示名 Unicode 升序，改为「首局提示」使视觉顺序
        // 保持 变身演出→角色动态→饥约→首局提示，饥饿仍为第 3 项；内部 prefs/guideKey 语义不变）。
        // Jmc 不可用时只有 zhiji_prefs.json 的 guideOn + t:guide 调试命令（无选人页开关；文档写明）。
        public const string GuideStorageKey = "zhiji_guide_on";
        public const string GuideDisplayName = "首局提示";
        public const string GuideDescription = "首局 5 条一次性机制提示（空放、搏动/饥饿、变身、收割、奖励悬停）：开=首次遇到时弹出；关=不弹。关闭期间不消耗提示位；修改立即生效并存盘。（Jmc 按显示名排序；本项显示在「饥约」之后）";
        public static readonly string[] GuideOptions = { "开", "关" };

        public static bool Installed { get; private set; }
        public static bool AnimInstalled { get; private set; }
        public static bool MotionInstalled { get; private set; }
        public static bool ContractInstalled { get; private set; }
        public static bool GuideInstalled { get; private set; }
        public static string Backend { get; private set; } = "none";
        public static string LastError { get; private set; } = "";
        public static int Attempts { get; private set; }
        public static string RuntimeKey { get; private set; } = "";
        public static string MotionRuntimeKey { get; private set; } = "";
        public static string ContractRuntimeKey { get; private set; } = "";
        public static string GuideRuntimeKey { get; private set; } = "";
        static bool _installing;   // 注册期间 JmcModLib 会把已存配置同步进 setter：此时不让旧配置覆盖本地 prefs

        public static string LabelOf(int mode) { return mode >= 2 ? "2 倍速" : (mode <= 0 ? "关" : "开"); }

        public static int ModeFromLabel(string label)
        {
            if (string.IsNullOrEmpty(label)) return ZhijiPrefs.AnimMode;
            var s = label.Trim().ToLowerInvariant();
            if (s == "关" || s == "off" || s == "0" || s == "false" || s == "none") return 0;
            if (s == "2x" || s == "2 倍速" || s == "2倍速" || s == "两倍速" || s == "2" || s == "speed2" || s == "fast") return 2;
            return 1;
        }

        /// <summary>3.3.94：角色动态三态标签：0=完整 / 1=精简 / 2=关闭。</summary>
        public static string MotionLabelOf(int mode) { return mode >= 2 ? "关闭" : (mode == 1 ? "精简" : "完整"); }

        public static int MotionModeFromLabel(string label)
        {
            if (string.IsNullOrEmpty(label)) return ZhijiPrefs.MotionMode;
            var s = label.Trim().ToLowerInvariant();
            if (s == "关闭" || s == "关" || s == "off" || s == "2" || s == "none") return 2;
            if (s == "精简" || s == "reduce" || s == "reduced" || s == "1") return 1;
            return 0;
        }

        /// <summary>3.3.109：饥约标签（与 ZhijiContract.Names / 选人页第三开关一致）。</summary>
        public static string ContractLabelOf(int level) { return ZhijiContract.LabelOf(level); }

        /// <summary>3.3.109：从 Jmc 下拉标签还原 0–5（"关"/0 → 0；"N 级 …" 或 "N" → N；未知 → 0）。</summary>
        public static int ContractModeFromLabel(string label)
        {
            if (string.IsNullOrEmpty(label)) return ZhijiPrefs.ContractLevel;
            var s = label.Trim();
            if (s.Length == 0) return ZhijiPrefs.ContractLevel;
            for (int i = 0; i < ContractOptions.Length; i++)
                if (string.Equals(s, ContractOptions[i], StringComparison.OrdinalIgnoreCase)) return i;
            var low = s.ToLowerInvariant();
            if (low == "关" || low == "off" || low == "none" || low == "0") return 0;
            if (low == "开" || low == "on") return 1;
            int v;
            if (int.TryParse(low, out v)) return ZhijiContract.Clamp(v);
            if (low.StartsWith("1")) return 1;
            if (low.StartsWith("2")) return 2;
            if (low.StartsWith("3")) return 3;
            if (low.StartsWith("4")) return 4;
            if (low.StartsWith("5")) return 5;
            return 0;
        }

        /// <summary>3.3.115（P0）：新手提示开/关标签。</summary>
        public static string GuideLabelOf(bool on) { return on ? "开" : "关"; }

        /// <summary>3.3.115（P0）：从 Jmc 下拉标签还原开/关（未知/空 → 保持当前）。</summary>
        public static bool GuideOnFromLabel(string label)
        {
            if (string.IsNullOrEmpty(label)) return ZhijiPrefs.GuideOn;
            var low = label.Trim().ToLowerInvariant();
            if (low == "关" || low == "off" || low == "0" || low == "false" || low == "none") return false;
            return true;
        }

        /// <summary>状态行（t:anim:status / 启动日志用）。3.3.115：末尾追加 guideKey/guideInstalled（旧断言为子串，保持兼容）。</summary>
        public static string StatusLine()
        {
            return "bridge=" + Backend + " registered=" + Installed
                + (AnimInstalled && RuntimeKey.Length > 0 ? " key=" + RuntimeKey : "")
                + " motionKey=" + (MotionInstalled && MotionRuntimeKey.Length > 0 ? MotionRuntimeKey : "-")
                + " attempts=" + Attempts
                + " animInstalled=" + AnimInstalled + " motionInstalled=" + MotionInstalled
                + " contractKey=" + (ContractInstalled && ContractRuntimeKey.Length > 0 ? ContractRuntimeKey : "-")
                + " contractInstalled=" + ContractInstalled
                + " guideKey=" + (GuideInstalled && GuideRuntimeKey.Length > 0 ? GuideRuntimeKey : "-")
                + " guideInstalled=" + GuideInstalled
                + (LastError.Length > 0 ? " err=" + LastError : "");
        }

        static Assembly FindRuntime()
        {
            try
            {
                foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (a == null) continue;
                    string n = "";
                    try { n = a.GetName().Name ?? ""; } catch { }
                    // 实测 JmcModLib 1.10.0：Runtime DLL 的程序集名是 "JmcModLib"（入口/引导是 "JmcModLib.Bootstrap"），
                    // 旧名 "JmcModLib.Runtime" 也兼容，避免以后改名再翻车。
                    if (n == "JmcModLib" || n == "JmcModLib.Runtime") return a;
                }
                try { return Assembly.Load("JmcModLib"); } catch { }
                try { return Assembly.Load("JmcModLib.Runtime"); } catch { }
            }
            catch { }
            return null;
        }

        static void ApplyFromJmc(string label)
        {
            // 注册时 SyncFromStorage 会调用 setter（此时 _installing=true）：此时以本地 zhiji_prefs.json
            // 为准，不采用 JmcModLib 里可能过期的旧值；注册结束后 PushToJmc 会把本地值写回配置。
            if (_installing)
            {
                ZLog.W("settings jmc stored label=" + label + " ignored (prefs authoritative local mode=" + ZhijiPrefs.AnimMode + ")");
                return;
            }
            ApplyMode(ModeFromLabel(label), "jmc");
        }

        static void ApplyFromJmcMotion(string label)
        {
            if (_installing)
            {
                ZLog.W("settings jmc stored motion label=" + label + " ignored (prefs authoritative local motion=" + ZhijiPrefs.MotionMode + ")");
                return;
            }
            ApplyMotionMode(MotionModeFromLabel(label), "jmc");
        }

        static void ApplyFromJmcContract(string label)
        {
            if (_installing)
            {
                ZLog.W("settings jmc stored contract label=" + label + " ignored (prefs authoritative local contract=" + ZhijiPrefs.ContractLevel + ")");
                return;
            }
            ApplyContract(ContractModeFromLabel(label), "jmc");
        }

        static void ApplyFromJmcGuide(string label)
        {
            if (_installing)
            {
                ZLog.W("settings jmc stored guide label=" + label + " ignored (prefs authoritative local guide=" + ZhijiPrefs.GuideOn + ")");
                return;
            }
            ApplyGuideOn(GuideOnFromLabel(label), "jmc");
        }

        /// <summary>统一入口：改变身演出三态 → 存盘 → 刷新选人页按钮 → 回写 JmcModLib（若来自其它入口）。</summary>
        public static void ApplyMode(int mode, string source)
        {
            try
            {
                ZhijiPrefs.Load();
                int m = mode <= 0 ? 0 : (mode >= 2 ? 2 : 1);
                int old = ZhijiPrefs.AnimMode;
                ZhijiPrefs.AnimMode = m;
                ZhijiPrefs.Save();
                ZLog.W("anim mode=" + ZhijiPrefs.AnimMode + " (" + LabelOf(ZhijiPrefs.AnimMode) + ") source=" + source
                    + (old != m ? " changed-from=" + old : " unchanged"));
                try { CharPatches.RefreshAnimToggle(); } catch { }
                if (source != "jmc") PushToJmc();
            }
            catch (Exception e) { ZLog.W("apply anim mode fail " + e.Message); }
        }

        /// <summary>3.3.94：统一入口：改角色动态三态 → 存盘 → 立即应用到在场立绘 → 刷新选人页按钮 → 回写 JmcModLib。</summary>
        public static void ApplyMotionMode(int mode, string source)
        {
            try
            {
                ZhijiPrefs.Load();
                int m = mode <= 0 ? 0 : (mode >= 2 ? 2 : 1);
                int old = ZhijiPrefs.MotionMode;
                ZhijiPrefs.MotionMode = m;
                ZhijiPrefs.Save();
                ZLog.W("motion mode=" + ZhijiPrefs.MotionMode + " (" + MotionLabelOf(ZhijiPrefs.MotionMode) + ") source=" + source
                    + (old != m ? " changed-from=" + old : " unchanged"));
                try { Visuals.OnMotionModeChanged(); } catch { }
                try { CharPatches.RefreshAnimToggle(); } catch { }
                if (source != "jmc") PushMotionToJmc();
            }
            catch (Exception e) { ZLog.W("apply motion mode fail " + e.Message); }
        }

        /// <summary>3.3.109：统一入口：改饥约等级（钳制到已解锁）→ 存盘 → 刷新选人页开关 → 回写 JmcModLib。下一局生效。</summary>
        public static void ApplyContract(int level, string source)
        {
            try
            {
                ZhijiPrefs.Load();
                int maxLv = ZhijiPrefs.ContractUnlocked;
                if (maxLv < 1) maxLv = 1;
                if (maxLv > ZhijiContract.MaxLevel) maxLv = ZhijiContract.MaxLevel;
                int want = ZhijiContract.Clamp(level);
                bool clamped = false;
                if (want > maxLv) { want = maxLv; clamped = true; }
                int old = ZhijiPrefs.ContractLevel;
                ZhijiPrefs.ContractLevel = want;
                ZhijiPrefs.Save();
                ZLog.W("contract level=" + ZhijiPrefs.ContractLevel + " (" + ZhijiContract.LabelOf(ZhijiPrefs.ContractLevel) + ") source=" + source
                    + (old != want ? " changed-from=" + old : " unchanged") + (clamped ? " clamped-to-unlocked=" + maxLv : ""));
                try { CharPatches.RefreshAnimToggle(); } catch { }
                // 3.3.112：source=="jmc" 但被钳到已解锁时也要回写 Jmc，避免下拉仍显示未解锁的高等级（P2-2）。
                // 注意：从 Jmc 下拉回调里同步 SetValue 会被 Jmc 重入保护拒绝（实测 ok=False，下拉仍显示未解锁项），
                // 因此 clamped 的回写延迟到下一帧（CallDeferred）；非 jmc 来源仍同步回写。
                if (source != "jmc") PushContractToJmc();
                else if (clamped)
                {
                    try { Godot.Callable.From((System.Action)PushContractToJmc).CallDeferred(); }
                    catch { }
                }
            }
            catch (Exception e) { ZLog.W("apply contract fail " + e.Message); }
        }

        /// <summary>3.3.115（P0）：统一入口：新手提示开/关 → 存盘 → 回写 Jmc（若来自其它入口）。</summary>
        public static void ApplyGuideOn(bool on, string source)
        {
            try
            {
                ZhijiPrefs.Load();
                bool old = ZhijiPrefs.GuideOn;
                ZhijiPrefs.GuideOn = on;
                ZhijiPrefs.Save();
                ZLog.W("guide on=" + (ZhijiPrefs.GuideOn ? "True" : "False") + " source=" + source
                    + (old != on ? " changed-from=" + (old ? "True" : "False") : " unchanged"));
                if (source != "jmc") PushGuideToJmc();
            }
            catch (Exception e) { ZLog.W("apply guide fail " + e.Message); }
        }

        /// <summary>3.3.115（P0）：把当前新手提示开关回写到 JmcModLib 配置项。</summary>
        public static void PushGuideToJmc()
        {
            if (!GuideInstalled || GuideRuntimeKey.Length == 0) return;
            try
            {
                var asm = FindRuntime();
                if (asm == null) return;
                var cm = asm.GetType("JmcModLib.Config.ConfigManager");
                if (cm == null) return;
                var set = cm.GetMethod("SetValue", BindingFlags.Public | BindingFlags.Static);
                if (set == null) return;
                var label = GuideLabelOf(ZhijiPrefs.GuideOn);
                object ok;
                try { ok = set.Invoke(null, new object[] { GuideRuntimeKey, label, typeof(ZhijiSettingsBridge).Assembly }); }
                catch { ok = set.Invoke(null, new object[] { GuideRuntimeKey, label, null }); }
                ZLog.W("settings push jmc guide label=" + label + " ok=" + ok);
            }
            catch (Exception e) { ZLog.W("settings push jmc guide fail " + e.Message); }
        }

        /// <summary>3.3.109：把当前饥约等级回写到 JmcModLib 配置项。</summary>
        public static void PushContractToJmc()
        {
            if (!ContractInstalled || ContractRuntimeKey.Length == 0) return;
            try
            {
                var asm = FindRuntime();
                if (asm == null) return;
                var cm = asm.GetType("JmcModLib.Config.ConfigManager");
                if (cm == null) return;
                var set = cm.GetMethod("SetValue", BindingFlags.Public | BindingFlags.Static);
                if (set == null) return;
                var label = ZhijiContract.LabelOf(ZhijiPrefs.ContractLevel);
                object ok;
                try { ok = set.Invoke(null, new object[] { ContractRuntimeKey, label, typeof(ZhijiSettingsBridge).Assembly }); }
                catch { ok = set.Invoke(null, new object[] { ContractRuntimeKey, label, null }); }
                ZLog.W("settings push jmc contract label=" + label + " ok=" + ok);
            }
            catch (Exception e) { ZLog.W("settings push jmc contract fail " + e.Message); }
        }

        /// <summary>把当前变身演出三态回写到 JmcModLib 配置项（设置界面会显示新值）。</summary>
        public static void PushToJmc()
        {
            if (!AnimInstalled || RuntimeKey.Length == 0) return;
            try
            {
                var asm = FindRuntime();
                if (asm == null) return;
                var cm = asm.GetType("JmcModLib.Config.ConfigManager");
                if (cm == null) return;
                var set = cm.GetMethod("SetValue", BindingFlags.Public | BindingFlags.Static);
                if (set == null) return;
                var label = LabelOf(ZhijiPrefs.AnimMode);
                object ok;
                try { ok = set.Invoke(null, new object[] { RuntimeKey, label, typeof(ZhijiSettingsBridge).Assembly }); }
                catch { ok = set.Invoke(null, new object[] { RuntimeKey, label, null }); }
                ZLog.W("settings push jmc label=" + label + " ok=" + ok);
            }
            catch (Exception e) { ZLog.W("settings push jmc fail " + e.Message); }
        }

        /// <summary>3.3.94：把当前角色动态三态回写到 JmcModLib 配置项。</summary>
        public static void PushMotionToJmc()
        {
            if (!MotionInstalled || MotionRuntimeKey.Length == 0) return;
            try
            {
                var asm = FindRuntime();
                if (asm == null) return;
                var cm = asm.GetType("JmcModLib.Config.ConfigManager");
                if (cm == null) return;
                var set = cm.GetMethod("SetValue", BindingFlags.Public | BindingFlags.Static);
                if (set == null) return;
                var label = MotionLabelOf(ZhijiPrefs.MotionMode);
                object ok;
                try { ok = set.Invoke(null, new object[] { MotionRuntimeKey, label, typeof(ZhijiSettingsBridge).Assembly }); }
                catch { ok = set.Invoke(null, new object[] { MotionRuntimeKey, label, null }); }
                ZLog.W("settings push jmc motion label=" + label + " ok=" + ok);
            }
            catch (Exception e) { ZLog.W("settings push jmc motion fail " + e.Message); }
        }

        static string RegisterDropdown(MethodInfo reg, Type uiType,
            string displayName, string description, string storageKey, string[] options,
            Func<string> getter, Action<string> setter, Action<string> onChange, out string error)
        {
            error = "";
            object ui = null;
            try { ui = Activator.CreateInstance(uiType, new object[] { options }); }
            catch (Exception eUi) { error = "dropdown attr: " + eUi.GetBaseException().Message; return ""; }
            if (ui == null) { error = "UIDropdownAttribute ctor returned null"; return ""; }
            var generic = reg.MakeGenericMethod(typeof(string));
            var keyObj = generic.Invoke(null, new object[]
            {
                displayName, getter, setter, GroupName, onChange, ui, storageKey,
                null, null, null, description, null, 0, false, typeof(ZhijiSettingsBridge).Assembly
            });
            return keyObj as string ?? "";
        }

        /// <summary>
        /// 尝试注册到 JmcModLib 设置界面。幂等；失败只记 LastError（不抛异常、不影响 mod 功能）。
        /// 3.3.94：一次注册两项（变身演出 / 角色动态）；已注册成功的一项不会重复注册。
        /// </summary>
        public static bool TryInstall()
        {
            if (Installed) return true;
            Attempts++;
            try
            {
                var asm = FindRuntime();
                if (asm == null)
                {
                    Backend = "none";
                    if (Attempts == 1) ZLog.W("settings bridge: JmcModLib not loaded (fallback: char-select toggle + t:anim/t:motion)");
                    return false;
                }
                var cm = asm.GetType("JmcModLib.Config.ConfigManager");
                if (cm == null)
                {
                    LastError = "ConfigManager type missing";
                    if (Attempts == 1) ZLog.W("settings bridge: " + LastError + " (fallback: char-select toggle + t:anim/t:motion)");
                    return false;
                }
                var reg = cm.GetMethod("RegisterConfig", BindingFlags.Public | BindingFlags.Static);
                if (reg == null)
                {
                    LastError = "RegisterConfig method missing";
                    if (Attempts == 1) ZLog.W("settings bridge: " + LastError);
                    return false;
                }
                var uiType = asm.GetType("JmcModLib.Config.UI.UIDropdownAttribute");
                if (uiType == null)
                {
                    LastError = "UIDropdownAttribute type missing";
                    if (Attempts == 1) ZLog.W("settings bridge: " + LastError);
                    return false;
                }
                Backend = "JmcModLib";
                LastError = "";
                string errA = "", errM = "", errC = "", errG = "";
                _installing = true;
                try
                {
                    if (!AnimInstalled)
                    {
                        Func<string> getA = () => { try { ZhijiPrefs.Load(); } catch { } return LabelOf(ZhijiPrefs.AnimMode); };
                        string kA = RegisterDropdown(reg, uiType, DisplayName, Description, StorageKey, Options,
                            getA, ApplyFromJmc, v => { try { ZLog.W("settings jmc changed label=" + v); } catch { } }, out errA);
                        if (kA.Length > 0) { RuntimeKey = kA; AnimInstalled = true; }
                        else if (errA.Length == 0) errA = "anim RegisterConfig returned empty key";
                    }
                    if (!MotionInstalled)
                    {
                        Func<string> getM = () => { try { ZhijiPrefs.Load(); } catch { } return MotionLabelOf(ZhijiPrefs.MotionMode); };
                        string kM = RegisterDropdown(reg, uiType, MotionDisplayName, MotionDescription, MotionStorageKey, MotionOptions,
                            getM, ApplyFromJmcMotion, v => { try { ZLog.W("settings jmc changed motion=" + v); } catch { } }, out errM);
                        if (kM.Length > 0) { MotionRuntimeKey = kM; MotionInstalled = true; }
                        else if (errM.Length == 0) errM = "motion RegisterConfig returned empty key";
                    }
                    if (!ContractInstalled)
                    {
                        Func<string> getC = () => { try { ZhijiPrefs.Load(); } catch { } return ContractLabelOf(ZhijiPrefs.ContractLevel); };
                        string kC = RegisterDropdown(reg, uiType, ContractDisplayName, ContractDescription, ContractStorageKey, ContractOptions,
                            getC, ApplyFromJmcContract, v => { try { ZLog.W("settings jmc changed contract=" + v); } catch { } }, out errC);
                        if (kC.Length > 0) { ContractRuntimeKey = kC; ContractInstalled = true; }
                        else if (errC.Length == 0) errC = "contract RegisterConfig returned empty key";
                    }
                    if (!GuideInstalled)
                    {
                        Func<string> getG = () => { try { ZhijiPrefs.Load(); } catch { } return GuideLabelOf(ZhijiPrefs.GuideOn); };
                        string kG = RegisterDropdown(reg, uiType, GuideDisplayName, GuideDescription, GuideStorageKey, GuideOptions,
                            getG, ApplyFromJmcGuide, v => { try { ZLog.W("settings jmc changed guide=" + v); } catch { } }, out errG);
                        if (kG.Length > 0) { GuideRuntimeKey = kG; GuideInstalled = true; }
                        else if (errG.Length == 0) errG = "guide RegisterConfig returned empty key";
                    }
                }
                finally { _installing = false; }
                if (errA.Length > 0) LastError = (LastError.Length > 0 ? LastError + "; " : "") + "anim: " + errA;
                if (errM.Length > 0) LastError = (LastError.Length > 0 ? LastError + "; " : "") + "motion: " + errM;
                if (errC.Length > 0) LastError = (LastError.Length > 0 ? LastError + "; " : "") + "contract: " + errC;
                if (errG.Length > 0) LastError = (LastError.Length > 0 ? LastError + "; " : "") + "guide: " + errG;
                // 3.3.109：Installed 保持旧语义（anim && motion），第三项单独用 ContractInstalled 报告，
                // 避免旧 V2（t:anim:status / settings 断言）与新 Jmc 版本差异互相影响。
                Installed = AnimInstalled && MotionInstalled;
                // 本地 prefs 为准：把当前值写回 JmcModLib 配置（设置界面立刻显示正确值）。
                if (AnimInstalled) PushToJmc();
                if (MotionInstalled) PushMotionToJmc();
                if (ContractInstalled) PushContractToJmc();
                if (GuideInstalled) PushGuideToJmc();
                if (Installed)
                {
                    ZLog.W("settings bridge installed key=" + RuntimeKey + " options=" + string.Join("/", Options)
                        + " motionKey=" + MotionRuntimeKey + " motionOptions=" + string.Join("/", MotionOptions)
                        + " contractKey=" + ContractRuntimeKey + " contractOptions=" + string.Join("/", ContractOptions)
                        + " guideKey=" + GuideRuntimeKey + " guideOptions=" + string.Join("/", GuideOptions)
                        + " backend=" + Backend);
                    return true;
                }
                ZLog.W("settings bridge partial anim=" + AnimInstalled + " motion=" + MotionInstalled + " contract=" + ContractInstalled
                    + " guide=" + GuideInstalled
                    + " animKey=" + (RuntimeKey.Length > 0 ? RuntimeKey : "-")
                    + " motionKey=" + (MotionRuntimeKey.Length > 0 ? MotionRuntimeKey : "-")
                    + " contractKey=" + (ContractRuntimeKey.Length > 0 ? ContractRuntimeKey : "-")
                    + " guideKey=" + (GuideRuntimeKey.Length > 0 ? GuideRuntimeKey : "-")
                    + (LastError.Length > 0 ? " err=" + LastError : ""));
                return false;
            }
            catch (Exception e)
            {
                LastError = e.GetBaseException().Message;
                if (Attempts <= 2) ZLog.W("settings bridge fail: " + LastError);
                return false;
            }
        }

        /// <summary>供 HUD / 调试命令使用的一行文本（不触发安装）。</summary>
        public static string ModeStateLine()
        {
            try { ZhijiPrefs.Load(); } catch { }
            return "mode=" + ZhijiPrefs.AnimMode + " animOn=" + ZhijiPrefs.AnimOn + " speed=" + ZhijiPrefs.AnimSpeed;
        }

        /// <summary>3.3.94：角色动态状态行（t:motion / 启动日志用）。</summary>
        public static string MotionStateLine()
        {
            try { ZhijiPrefs.Load(); } catch { }
            return "motion mode=" + ZhijiPrefs.MotionMode + " label=" + MotionLabelOf(ZhijiPrefs.MotionMode);
        }
    }
}
