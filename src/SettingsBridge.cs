using System;
using System.Reflection;

namespace Zhiji
{
    /// <summary>
    /// 3.3.93：把「变身演出：开 / 2x / 关」接入 JmcModLib 的原生模组设置界面（优先路径）。
    /// 这里**不引用** JmcModLib 程序集（纯反射），因此没有 JmcModLib 时 mod 仍能正常加载：
    /// 回退入口是选人页「变身演出」开关与 t:anim 调试命令；状态可用 t:anim:status 查看。
    /// 三处读写同一个值（ZhijiPrefs.AnimMode），改完立即生效并持久化。
    /// </summary>
    public static class ZhijiSettingsBridge
    {
        public const string StorageKey = "zhiji_anim_mode";
        public const string GroupName = "吱咿 Zhiji";
        public const string DisplayName = "变身演出";
        public const string Description = "变身与回落演出的播放方式：开=原速完整演出（每局首次全屏，其余就地），2x=两倍速，关=完全跳过。修改立即生效并存盘。";
        public static readonly string[] Options = { "开", "2x", "关" };

        public static bool Installed { get; private set; }
        public static string Backend { get; private set; } = "none";
        public static string LastError { get; private set; } = "";
        public static int Attempts { get; private set; }
        public static string RuntimeKey { get; private set; } = "";
        static bool _installing;   // 注册期间 JmcModLib 会把已存配置同步进 setter：此时不让旧配置覆盖本地 prefs

        public static string LabelOf(int mode) { return mode >= 2 ? "2x" : (mode <= 0 ? "关" : "开"); }

        public static int ModeFromLabel(string label)
        {
            if (string.IsNullOrEmpty(label)) return ZhijiPrefs.AnimMode;
            var s = label.Trim().ToLowerInvariant();
            if (s == "关" || s == "off" || s == "0" || s == "false" || s == "none") return 0;
            if (s == "2x" || s == "2" || s == "speed2" || s == "fast") return 2;
            return 1;
        }

        /// <summary>状态行（t:anim:status / 启动日志用）。</summary>
        public static string StatusLine()
        {
            return "bridge=" + Backend + " registered=" + Installed
                + (Installed && RuntimeKey.Length > 0 ? " key=" + RuntimeKey : "")
                + " attempts=" + Attempts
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

        /// <summary>统一入口：改三态 → 存盘 → 刷新选人页按钮 → 回写 JmcModLib（若来自其它入口）。</summary>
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

        /// <summary>把当前三态回写到 JmcModLib 配置项（设置界面会显示新值）。</summary>
        public static void PushToJmc()
        {
            if (!Installed) return;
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

        /// <summary>
        /// 尝试注册到 JmcModLib 设置界面。幂等；失败只记 LastError（不抛异常、不影响 mod 功能）。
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
                    if (Attempts == 1) ZLog.W("settings bridge: JmcModLib not loaded (fallback: char-select toggle + t:anim)");
                    return false;
                }
                var cm = asm.GetType("JmcModLib.Config.ConfigManager");
                if (cm == null)
                {
                    LastError = "ConfigManager type missing";
                    if (Attempts == 1) ZLog.W("settings bridge: " + LastError + " (fallback: char-select toggle + t:anim)");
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
                object ui = null;
                if (uiType != null)
                {
                    try { ui = Activator.CreateInstance(uiType, new object[] { Options }); }
                    catch (Exception eUi) { LastError = "dropdown attr: " + eUi.GetBaseException().Message; }
                }
                if (ui == null)
                {
                    if (uiType == null) LastError = "UIDropdownAttribute type missing";
                    if (Attempts == 1) ZLog.W("settings bridge: " + LastError);
                    return false;
                }

                // 反射构造 Func<string>/Action<string> 委托（避免编译期依赖 JmcModLib）。
                Func<string> getter = () => { try { ZhijiPrefs.Load(); } catch { } return LabelOf(ZhijiPrefs.AnimMode); };
                Action<string> setter = ApplyFromJmc;
                Action<string> onChange = v => { try { ZLog.W("settings jmc changed label=" + v); } catch { } };
                var generic = reg.MakeGenericMethod(typeof(string));
                object keyObj;
                _installing = true;
                try
                {
                    keyObj = generic.Invoke(null, new object[]
                    {
                        DisplayName, getter, setter, GroupName, onChange, ui, StorageKey,
                        null, null, null, Description, null, 0, false, typeof(ZhijiSettingsBridge).Assembly
                    });
                }
                finally { _installing = false; }
                RuntimeKey = keyObj as string ?? "";
                if (RuntimeKey.Length == 0) { LastError = "RegisterConfig returned empty key"; return false; }
                Installed = true;
                Backend = "JmcModLib";
                LastError = "";
                ZLog.W("settings bridge installed key=" + RuntimeKey + " options=" + string.Join("/", Options) + " backend=" + Backend);
                // 本地 prefs 为准：把当前三态写回 JmcModLib 配置（设置界面立刻显示正确值）。
                PushToJmc();
                return true;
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
    }
}
