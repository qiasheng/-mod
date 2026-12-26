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
        // 3.3.103（C14）：玩家可见文案统一写「2 倍速」而不是「2x」；ModeFromLabel 仍兼容旧的 "2x" 配置值。
        public static readonly string[] Options = { "开", "2 倍速", "关" };
        public static readonly string[] MotionOptions = { "完整", "精简", "关闭" };

        public static bool Installed { get; private set; }
        public static bool AnimInstalled { get; private set; }
        public static bool MotionInstalled { get; private set; }
        public static string Backend { get; private set; } = "none";
        public static string LastError { get; private set; } = "";
        public static int Attempts { get; private set; }
        public static string RuntimeKey { get; private set; } = "";
        public static string MotionRuntimeKey { get; private set; } = "";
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

        /// <summary>状态行（t:anim:status / 启动日志用）。</summary>
        public static string StatusLine()
        {
            return "bridge=" + Backend + " registered=" + Installed
                + (AnimInstalled && RuntimeKey.Length > 0 ? " key=" + RuntimeKey : "")
                + " motionKey=" + (MotionInstalled && MotionRuntimeKey.Length > 0 ? MotionRuntimeKey : "-")
                + " attempts=" + Attempts
                + " animInstalled=" + AnimInstalled + " motionInstalled=" + MotionInstalled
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
                string errA = "", errM = "";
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
                }
                finally { _installing = false; }
                if (errA.Length > 0) LastError = (LastError.Length > 0 ? LastError + "; " : "") + "anim: " + errA;
                if (errM.Length > 0) LastError = (LastError.Length > 0 ? LastError + "; " : "") + "motion: " + errM;
                Installed = AnimInstalled && MotionInstalled;
                // 本地 prefs 为准：把当前值写回 JmcModLib 配置（设置界面立刻显示正确值）。
                if (AnimInstalled) PushToJmc();
                if (MotionInstalled) PushMotionToJmc();
                if (Installed)
                {
                    ZLog.W("settings bridge installed key=" + RuntimeKey + " options=" + string.Join("/", Options)
                        + " motionKey=" + MotionRuntimeKey + " motionOptions=" + string.Join("/", MotionOptions)
                        + " backend=" + Backend);
                    return true;
                }
                ZLog.W("settings bridge partial anim=" + AnimInstalled + " motion=" + MotionInstalled
                    + " animKey=" + (RuntimeKey.Length > 0 ? RuntimeKey : "-")
                    + " motionKey=" + (MotionRuntimeKey.Length > 0 ? MotionRuntimeKey : "-")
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
