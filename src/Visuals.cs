using System;
using System.Reflection;
using System.Collections.Generic;
using System.IO;
using Godot;
using MegaCrit.Sts2.Core.Models;

namespace Zhiji
{
    /// 战斗内的小人：用 GIF 拆帧做成 AnimatedSprite2D
    public static class Visuals
    {
        static bool _red;

        static bool IsUnboundMode()
        {
            try
            {
                var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                var rs = rm != null ? rm.DebugOnlyGetState() : null;
                var pl = rs != null && rs.Players != null && rs.Players.Count > 0 ? rs.Players[0] : null;
                if (pl == null || pl.Relics == null) return false;
                foreach (var r in pl.Relics) if (r is UnboundHeart) return true;
            }
            catch { }
            return false;
        }

        static string RedP(string kind) => (IsUnboundMode() ? "unbound_" : "red_") + kind;

        // ===== 3.3.94：角色动态三态（完整 / 精简 / 关闭）=====
        // 用户「角色动态优化」专题：把攻击/防御/闪避/受击/待机/收割分镜/骰子/浮字统一到一个开关。
        // 0=完整（默认，保持 3.3.93 及之前的行为）；1=精简；2=关闭。
        // 下面的是纯函数（V1 MOTION 段直接断言），运行时方法都用它们，避免文档/实现/测试三处漂移。
        public const int MotionFull = 0, MotionReduced = 1, MotionOff = 2;

        static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;
        static string F2(float v) { return v.ToString("0.00", Inv); }

        public static string MotionName(int motion) { return motion <= 0 ? "full" : (motion == 1 ? "reduced" : "off"); }

        /// <summary>动作 one-shot 时长：完整=原时长；精简=0.20s（≤0.25s）；关闭=0（不播）。</summary>
        public static float MotionActionSecs(int motion, float fullSecs)
        {
            if (motion <= 0) return fullSecs;
            return motion == 1 ? 0.20f : 0f;
        }
        public static bool MotionSkipLunge(int motion) { return motion != 0; }
        public static bool MotionSkipFlash(int motion) { return motion != 0; }
        public static bool MotionIdlePaused(int motion) { return motion != 0; }
        public static string MotionHarvestMode(int motion) { return motion <= 0 ? "full" : (motion == 1 ? "reduced" : "skip"); }
        public static string MotionDiceMode(int motion) { return motion <= 0 ? "full" : (motion == 1 ? "reduced" : "static"); }
        public static string MotionPopupMode(int motion) { return motion <= 0 ? "float" : "static"; }

        /// <summary>HUD 上的非默认动态提示（完整不显示，保持 HUD 原样）。</summary>
        public static string MotionHudHint(int motion)
        {
            if (motion == 1) return "    角色动态 精简";
            if (motion >= 2) return "    角色动态 关闭";
            return "";
        }

        /// <summary>实际生效的时长/开关（V1 MOTION 段与 t:motion 共用；由纯函数生成，不读偏好）。</summary>
        public static string MotionPlan(int motion)
        {
            return "attack=" + F2(MotionActionSecs(motion, 0.55f))
                + " defend=" + F2(MotionActionSecs(motion, 0.50f))
                + " dodge=" + F2(MotionActionSecs(motion, 0.45f))
                + " hit=" + F2(MotionActionSecs(motion, 0.45f))
                + " lunge=" + (!MotionSkipLunge(motion))
                + " flash=" + (!MotionSkipFlash(motion))
                + " idlePaused=" + MotionIdlePaused(motion)
                + " harvest=" + MotionHarvestMode(motion)
                + " dice=" + MotionDiceMode(motion)
                + " popup=" + MotionPopupMode(motion)
                + " hud=[" + MotionHudHint(motion).Trim() + "]";
        }

        /// <summary>待机动画：完整=循环播放；精简/关闭=暂停在当前帧（变形态/重画立绘后仍由调用方重新应用）。</summary>
        static void ApplyIdleMotion(Godot.AnimatedSprite2D spr)
        {
            try
            {
                if (spr == null || !GodotObject.IsInstanceValid(spr) || spr.SpriteFrames == null) return;
                if (MotionIdlePaused(ZhijiPrefs.MotionMode))
                {
                    if (spr.IsPlaying()) spr.Pause();
                }
                else if (!spr.IsPlaying())
                {
                    spr.Play("default");
                }
            }
            catch { }
        }

        /// <summary>3.3.94：设置变更即时生效——暂停/恢复已在场的战斗立绘、场景立绘与事件立绘。</summary>
        public static void OnMotionModeChanged()
        {
            try
            {
                int m = ZhijiPrefs.MotionMode;
                int n = 0;
                try
                {
                    ApplyIdleMotion(_overlay);
                    if (_overlay != null && GodotObject.IsInstanceValid(_overlay)) n++;
                }
                catch { }
                for (int i = _sceneSprites.Count - 1; i >= 0; i--)
                {
                    var sp = _sceneSprites[i] as Godot.AnimatedSprite2D;
                    if (sp == null || !GodotObject.IsInstanceValid(sp)) { _sceneSprites.RemoveAt(i); continue; }
                    ApplyIdleMotion(sp);
                    n++;
                }
                ZLog.W("motion applied mode=" + m + " (" + MotionName(m) + ") sprites=" + n
                    + " idle=" + (MotionIdlePaused(m) ? "static" : "loop") + " plan=" + MotionPlan(m));
            }
            catch (Exception e) { ZLog.W("motion apply fail " + e.Message); }
        }


        // 黄金寿衣：幼年立绘换成金色披肩版本（gold_* 帧，缺失则回退 kid_*）
        static string KidPrefix(string prefix)
        {
            try
            {
                if (string.IsNullOrEmpty(prefix)) return prefix;
                var tree = Godot.Engine.GetMainLoop() as Godot.SceneTree;
                if (tree == null) return prefix;
                MegaCrit.Sts2.Core.Entities.Players.Player pl = null;
                try { var cm = MegaCrit.Sts2.Core.Combat.CombatManager.Instance; var cs = cm != null ? cm.DebugOnlyGetState() : null; pl = cs != null && cs.Players != null && cs.Players.Count > 0 ? cs.Players[0] : null; } catch { }
                if (pl == null) { pl = MegaCrit.Sts2.Core.Runs.RunManager.Instance != null ? MegaCrit.Sts2.Core.Runs.RunManager.Instance.DebugOnlyGetState()?.Players?[0] : null; }
                if (pl == null || !ZhijiStore.Of(pl).GoldShroud) return prefix;
                string cand = prefix.StartsWith("kid_") ? "gold_" + prefix.Substring(4) : prefix;
                string dir = Art.Dir();
                if (dir == null) return prefix;
                string animDir = Path.Combine(dir, "anim");
                if (!Directory.Exists(animDir)) return prefix;
                return Directory.GetFiles(animDir, cand + "_*.png").Length > 0 ? cand : prefix;
            }
            catch { return prefix; }
        }

        static SpriteFrames Build(string prefix, float fps = 10f, float scale = 0.5f)
        {
            var sf = new SpriteFrames();
            string dir = Art.Dir();
            if (dir == null) return sf;
            string anim = Path.Combine(dir, "anim");
            if (!Directory.Exists(anim)) { ZLog.W("no anim dir"); return sf; }
            var firstSize = Vector2.Zero;
            var files = new List<string>(Directory.GetFiles(anim, prefix + "_*.png"));
            files.Sort(StringComparer.Ordinal);
            if (files.Count == 0) { ZLog.W("no frames for " + prefix); return sf; }
            if (!sf.HasAnimation("default")) sf.AddAnimation("default");
            sf.SetAnimationLoop("default", true);
            sf.SetAnimationSpeed("default", fps);
            // 所有帧统一贴到 640x320 画布、底边对齐，避免不同动作帧尺寸不同导致立绘上下跳
            const int CW = 900, CH = 320;
            foreach (var f in files)
            {
                try
                {
                    using var img = new Image();
                    if (img.LoadPngFromBuffer(File.ReadAllBytes(f)) != Error.Ok) continue;
                    int w = img.GetWidth(), h = img.GetHeight();
                    float k = System.Math.Min(1f, System.Math.Min(CW / (float)w, CH / (float)h));
                    if (k < 1f)
                    {
                        img.Resize((int)(w * k), (int)(h * k), Image.Interpolation.Lanczos);
                        w = img.GetWidth(); h = img.GetHeight();
                    }
                    using var canvas = Image.CreateEmpty(CW, CH, false, Image.Format.Rgba8);
                    canvas.Fill(new Color(0, 0, 0, 0));
                    canvas.BlendRect(img, new Rect2I(0, 0, w, h), new Vector2I((CW - w) / 2, CH - h));
                    var tex = ImageTexture.CreateFromImage(canvas);
                    if (firstSize == Vector2.Zero) { firstSize = new Vector2(CW, CH); ZLog.W("frame size " + prefix + " " + firstSize); }
                    sf.AddFrame("default", tex);
                }
                catch { }
            }
            ZLog.W("frames " + prefix + " = " + files.Count);
            return sf;
        }

        // ==== 休息点 / 商人：用吱咿闲置动画替换铁甲战士模型 ====
        static readonly HashSet<ulong> _sceneCharsDone = new HashSet<ulong>();
        static readonly List<CanvasItem> _sceneSprites = new List<CanvasItem>();
        static int _sceneTick;

        // 进入房间时立刻刷新一次场景替身（避免先看到原版战士）
        public static bool SceneEnabled = true;
        public static bool SceneMerchantReplace = true;   // 商人立绘替换（排查货架不渲染时先关）
        public static void ForceSceneRefresh()
        {
            try
            {
                var tree = Engine.GetMainLoop() as SceneTree;
                if (tree != null) WalkScene(tree.Root);
            }
            catch { }
        }

        public static void TickSceneCharacters()
        {
            try
            {
                _sceneTick++;
                var tree = Engine.GetMainLoop() as SceneTree;
                if (tree == null) return;
                if (SceneEnabled && (_sceneTick & 3) == 1) WalkScene(tree.Root);   // 约每 1 秒扫一次替换

                // 地图/牌堆等全屏界面打开时，把场景替身收起来，避免"站在地图上"
                bool uiOnTop = false;
                try
                {
                    var ms = MegaCrit.Sts2.Core.Nodes.Screens.Map.NMapScreen.Instance;
                    if (ms != null && GodotObject.IsInstanceValid(ms) && ms.Visible) uiOnTop = true;
                }
                catch { }
                if ((CurrentUiLayers() & (UiLayerFlags.Pile | UiLayerFlags.Shop | UiLayerFlags.Overlay)) != 0) uiOnTop = true;
                _sceneSprites.RemoveAll(sp => sp == null || !GodotObject.IsInstanceValid(sp));
                foreach (var sp in _sceneSprites) sp.Visible = !uiOnTop;
            }
            catch { }
        }

        // 各类全屏界面（升级/选牌/看牌/牌堆/地图/商店）出现时都要把场景替身藏起来
        static readonly string[] _fullScreenNames = new[]
        {
            "NDeckUpgradeSelectScreen", "NCardUpgradeScreen",
            "NCardGridSelectionScreen", "NCardRewardSelectionScreen",
            "NChooseACardSelectionScreen", "NSimpleCardSelectScreen",
            "NDeckCardSelectScreen", "NCombatPileCardSelectScreen",
            "NCardsViewScreen", "NSimpleCardsViewScreen", "NInspectCardScreen",
            "NCardPileScreen", "NDeckViewScreen", "NCardGridScreen",
            "NRewardsScreen"
        };

        [Flags]
        enum UiLayerFlags { None = 0, Pile = 1, Shop = 2, Overlay = 4, RelicInspect = 8, Pause = 16 }

        // 3.3.64（W5）：一次 UI 树遍历同时得到牌堆/商店/全屏覆盖层状态，并按引擎帧缓存。
        // 0.25s 的调试 pump 会连续调用 TickSceneCharacters/SyncOverlayForRoom/SyncOverlayForUI，
        // 之前各自遍历整棵 UI 树（每拍最多 6 次）；现在每拍 1 次、同帧共享。
        static readonly Dictionary<Type, UiLayerFlags> _uiLayerByType = new Dictionary<Type, UiLayerFlags>();
        static UiLayerFlags _uiScanResult;
        static ulong _uiScanFrame = ulong.MaxValue;

        // 3.3.83：地图界面是否正在显示（含战斗/事件后从奖励页 Skip 回来的常规地图）。
        static bool MapScreenVisible()
        {
            try
            {
                var ms = MegaCrit.Sts2.Core.Nodes.Screens.Map.NMapScreen.Instance;
                return ms != null && GodotObject.IsInstanceValid(ms) && ms.Visible;
            }
            catch { return false; }
        }

        static UiLayerFlags UiLayerOfType(Type t)
        {
            if (_uiLayerByType.TryGetValue(t, out var f)) return f;
            f = UiLayerFlags.None;
            string tn = t.Name;
            if (tn == "NInspectRelicScreen") f = UiLayerFlags.RelicInspect;
            else if (tn == "NPauseMenu") f = UiLayerFlags.Pause;
            else if (tn == "NCardPileScreen") f = UiLayerFlags.Pile;
            else if (tn.Contains("MerchantInventory")) f = UiLayerFlags.Shop;
            else
            {
                foreach (var want in _fullScreenNames)
                    if (tn == want) { f = UiLayerFlags.Overlay; break; }
            }
            _uiLayerByType[t] = f;
            return f;
        }

        static UiLayerFlags ScanUiLayers(Node n, int depth)
        {
            if (n == null || depth > 16) return UiLayerFlags.None;
            UiLayerFlags flags = UiLayerFlags.None;
            try
            {
                // 3.3.64：父节点不可见 → 整棵子树不可见（与 SyncUiOcclusion 的 FindVisibleUi 同一剪枝思路）。
                // 旧写法不剪枝，完整扫描在战斗场景约 2.7ms/次；剪枝后隐藏界面不再被子树遍历拖累。
                if (n is CanvasItem self && !self.Visible) return UiLayerFlags.None;
                var layer = UiLayerOfType(n.GetType());
                // 3.3.83：奖励页在 Skip 后仍可能留在覆盖层栈里（Visible=true）并被地图压住；
                // 地图可见时它不再算“挡住 HUD/立绘”的前台覆盖层（否则地图心声与 HUD 遮挡判断都会误判）。
                if (layer == UiLayerFlags.Overlay && n.GetType().Name == "NRewardsScreen" && MapScreenVisible())
                    layer = UiLayerFlags.None;
                if (layer != UiLayerFlags.None)
                {
                    var ci = n as CanvasItem;
                    if (layer == UiLayerFlags.Pile)
                    {
                        if (ci != null && ci.IsVisibleInTree()) flags |= UiLayerFlags.Pile;
                    }
                    else if (ci != null && ci.Visible) flags |= layer;
                }
            }
            catch { }
            // 3.3.74（O-55）：GetChildren() 每次返回新的 Array<Node>（整树扫描 ~70KB/次，触发 Gen0/1
            // 停顿导致 uiTop 出现 16~21ms 尖峰）；改为 GetChildCount()+GetChild(i) 零托管分配遍历。
            try
            {
                int cc = n.GetChildCount();
                for (int i = 0; i < cc; i++)
                {
                    var c = n.GetChild(i);
                    if (c != null) flags |= ScanUiLayers(c, depth + 1);
                }
            }
            catch { }
            return flags;
        }

        // 同一帧内复用结果；t:perf 用 ScanUiTopNow() 量未缓存的真实成本。
        static UiLayerFlags CurrentUiLayers()
        {
            var tree = Engine.GetMainLoop() as SceneTree;
            if (tree == null) return UiLayerFlags.None;
            ulong frame = Engine.GetProcessFrames();
            if (frame != _uiScanFrame)
            {
                _uiScanFrame = frame;
                _uiScanResult = ScanUiLayers(tree.Root, 0);
            }
            return _uiScanResult;
        }

        public static void ScanUiTopNow()
        {
            try
            {
                var tree = Engine.GetMainLoop() as SceneTree;
                if (tree != null) ScanUiLayers(tree.Root, 0);
            }
            catch { }
        }

        // 3.3.83：UI 状态诊断（t:uistate）。输出遮挡用的全屏 UI 类名、UI 层标志、地图界面/
        // HUD 层/心声标签的当前可见性，供无头会话定位“心声该显示却没显示”这类层级问题。
        static void CollectBlockingUi(Godot.Node n, int depth, System.Text.StringBuilder sb)
        {
            if (n == null || depth > 14) return;
            try
            {
                if (n is Godot.CanvasItem ci && !ci.Visible) return;
                string tn = n.GetType().Name;
                // 3.3.83：地图打开时跳过被压在下面的 NRewardsScreen 子树（Skip 后仍留在覆盖层栈中）。
                if (tn == "NRewardsScreen" && MapScreenVisible()) return;
                foreach (var t in BlockingUiTypes)
                    if (tn == t)
                    {
                        if (sb.Length > 0) sb.Append(',');
                        sb.Append(tn);
                        // 诊断：附上祖先链的类型与可见性（CanvasItem/CanvasLayer），定位“已关闭界面仍被当成可见”。
                        var p = n.GetParent();
                        int g = 0;
                        while (p != null && g++ < 8)
                        {
                            bool pv = true;
                            try
                            {
                                if (p is Godot.CanvasItem pci) pv = pci.Visible;
                                else if (p is Godot.CanvasLayer pcl) pv = pcl.Visible;
                            }
                            catch { }
                            sb.Append('<').Append(p.GetType().Name).Append(':').Append(pv ? '1' : '0').Append('>');
                            p = p.GetParent();
                        }
                        break;
                    }
                int cc = n.GetChildCount();
                for (int i = 0; i < cc; i++)
                {
                    var c = n.GetChild(i);
                    if (c != null) CollectBlockingUi(c, depth + 1, sb);
                }
            }
            catch { }
        }

        public static string DebugUiState()
        {
            try
            {
                var tree = Engine.GetMainLoop() as SceneTree;
                bool mapVis = MapScreenVisible();
                var sbB = new System.Text.StringBuilder();
                if (tree != null) CollectBlockingUi(tree.Root, 0, sbB);
                string thoughtText = _thought ?? "";
                string toastInfo = "-";
                // 3.3.106 诊断：FindVisibleUi 的原始结果、watcher 是否存在、遮挡节流距今毫秒数。
                bool blockedNow = false;
                try { if (tree != null) blockedNow = FindVisibleUi(tree.Root, 0); } catch { }
                bool watcherPresent = false;
                try { watcherPresent = tree != null && tree.Root != null && tree.Root.GetNodeOrNull("ZhijiOverlayWatcher") != null; } catch { }
                long occlAge = -1;
                try { occlAge = System.Environment.TickCount64 - _lastOcclusion; } catch { }
                try
                {
                    if (_toastLabel != null && GodotObject.IsInstanceValid(_toastLabel))
                        toastInfo = (_toastLabel.Visible ? "1" : "0") + ":"
                            + (int)_toastLabel.Size.X + "x" + (int)_toastLabel.Size.Y + "@"
                            + (int)_toastLabel.Position.X + "," + (int)_toastLabel.Position.Y + ":"
                            + (_toastLabel.Text ?? "");
                }
                catch { }
                return "layers=" + (int)CurrentUiLayers()
                    + " map=" + mapVis
                    + " blocking=" + (sbB.Length > 0 ? sbB.ToString() : "-")
                    + " blocked=" + blockedNow
                    + " watcher=" + watcherPresent
                    + " occlAge=" + occlAge
                    + " statLayer=" + (_statLayer != null && GodotObject.IsInstanceValid(_statLayer) && _statLayer.Visible)
                    + " ostyLayer=" + (_ostyLayer != null && GodotObject.IsInstanceValid(_ostyLayer) && _ostyLayer.Visible)
                    + " ostyParent=" + (_ostyLayer != null && GodotObject.IsInstanceValid(_ostyLayer) && _ostyLayer.GetParent() != null ? _ostyLayer.GetParent().Name.ToString() : "-")
                    + " ostySkinParent=" + ParentNameOf(_ostySkin)
                    + " overlayParent=" + ParentNameOf(_overlay)
                    + " selfDrawnHidden=" + _selfDrawnHidden
                    + " hudYield=" + _hudYielded
                    + " tips=" + HoverTipRectsSummary()
                    + " thought=" + (_thoughtLabel != null && GodotObject.IsInstanceValid(_thoughtLabel) && _thoughtLabel.Visible)
                    + " thoughtText=" + thoughtText
                    + " toast=" + toastInfo;
            }
            catch (Exception e) { return "err=" + e.Message; }
        }

        static string ParentNameOf(Godot.Node n)
        {
            try
            {
                if (n == null || !GodotObject.IsInstanceValid(n)) return "-";
                var p = n.GetParent();
                return p != null && p.Name != null ? p.Name.ToString() : "-";
            }
            catch { return "-"; }
        }

        static void WalkScene(Node n)
        {
            if (n == null) return;
            string tn = n.GetType().Name;
            if (tn == "NCreature") TryReplacePlayerCreature(n);
            if (tn == "NRestSiteCharacter" || (tn == "NMerchantCharacter" && SceneMerchantReplace))
            {
                ulong id = (ulong)n.GetInstanceId();
                if (!_sceneCharsDone.Contains(id))
                {
                    _sceneCharsDone.Add(id);
                    ApplySceneCharacter(n, tn == "NMerchantCharacter");
                }
            }
            // 3.3.74（O-55）：零分配遍历（同 ScanUiLayers）
            try
            {
                int cc = n.GetChildCount();
                for (int i = 0; i < cc; i++)
                {
                    var c = n.GetChild(i);
                    if (c != null) WalkScene(c);
                }
            }
            catch { }
        }

        static readonly HashSet<ulong> _playerCreatureDone = new HashSet<ulong>();

        // 事件/结局等非战斗场景里的玩家 creature：换成吱咿闲置动画
        static void TryReplacePlayerCreature(Node n)
        {
            try
            {
                var nc = n as MegaCrit.Sts2.Core.Nodes.Combat.NCreature;
                if (nc == null) return;
                ulong id = (ulong)nc.GetInstanceId();
                if (_playerCreatureDone.Contains(id)) return;

                var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                var rs = rm != null ? rm.DebugOnlyGetState() : null;
                if (rs == null) return;
                var room = rs.CurrentRoom;
                string roomName = room != null ? room.GetType().Name : "";
                if (roomName == "CombatRoom") return;          // 战斗里由战斗覆盖层负责

                var pc = (rs.Players != null && rs.Players.Count > 0 && rs.Players[0] != null) ? rs.Players[0].Creature : null;
                if (pc == null || nc.Entity != pc) return;

                _playerCreatureDone.Add(id);

                try { if (nc.Visuals != null) nc.Visuals.Visible = false; } catch { }
                HideSpineRecursive(nc, 0);

                var f = Frames(KidPrefix("kid_idle"));
                if (f == null || f.GetFrameCount("default") == 0) return;
                var spr = new AnimatedSprite2D();
                spr.Name = "ZhijiEventChar";
                spr.SpriteFrames = f;
                spr.Centered = true;
                float frameH = 320f;
                var treeVp = (Engine.GetMainLoop() as SceneTree);
                var vpS = treeVp != null ? treeVp.Root.GetVisibleRect().Size : new Vector2(1920, 1080);
                float targetH = vpS.Y * 0.30f;      // 事件场景里按屏高比例，避免 Control 尺寸为 0
                float sc = targetH / frameH;
                spr.Scale = new Vector2(sc, sc);
                spr.Position = new Vector2(nc.Size.X * 0.5f, nc.Size.Y * 0.72f);
                spr.ZIndex = -2;   // 事件/商店 UI 之下，避免立绘盖住商店页面
                nc.AddChild(spr);
                spr.Play("default");
                ApplyIdleMotion(spr);
                _sceneSprites.Add(spr);
                ZLog.W("event char replaced: " + roomName + " size=" + nc.Size.X + "x" + nc.Size.Y);
            }
            catch (Exception e) { ZLog.W("event char fail " + e.Message); }
        }

        static void ApplySceneCharacter(Node node, bool merchant)
        {
            try
            {
                var tree = Engine.GetMainLoop() as SceneTree;
                var vp = tree != null ? tree.Root.GetVisibleRect().Size : new Vector2(1920, 1080);

                foreach (var c in node.GetChildren())
                {
                    string ct = c.GetType().Name;
                    if (c is CanvasItem ci2 && !(c is Control) && (c is Node2D || ct.Contains("Spine") || ct.Contains("Sprite")))
                    {
                        try { ci2.Visible = false; } catch { }
                    }
                }

                var f = Frames(KidPrefix("kid_idle"));
                if (f == null || f.GetFrameCount("default") == 0) return;
                var spr = new AnimatedSprite2D();
                spr.Name = "ZhijiSceneChar";
                spr.SpriteFrames = f;
                spr.Centered = true;
                float frameH = 320f;
                float targetH = vp.Y * (merchant ? 0.34f : 0.46f);
                float sc = targetH / frameH;
                spr.Scale = new Vector2(sc, sc);
                spr.FlipH = true;              // 原图朝左，翻转后面向火堆/店主
                spr.Position = new Vector2(0, -targetH * 0.5f);
                spr.ZIndex = 20;
                node.AddChild(spr);
                spr.Play("default");
                ApplyIdleMotion(spr);
                _sceneSprites.Add(spr);
                ZLog.W("scene character replaced: " + (merchant ? "merchant" : "rest"));
            }
            catch (Exception e) { ZLog.W("scene char fail " + e.Message); }
        }

        // ================= 战斗状态计数器 HUD =================
        static float _lastThoughtAt;
        static string _thought;
        static readonly System.Random _autoRngThought = new System.Random();

        static CanvasLayer _statLayer;
        static Label _statLabel;
        static Label _thoughtLabel;
        static int _lastStatSig;
        static string _lastStatText;
        static Godot.TextureRect _ostySkin;
        static Godot.ColorRect _ostyBg, _ostyFill;
        static Label _ostyHp;
        // 3.3.100（O-71 / UX ①）：osty 独立挂到 NGame 默认画布（HoverTipsContainer 之前），
        // 这样它在战斗场景之上、原生提示框之下；HUD 留在 CanvasLayer(5)，提示框压到 HUD 时临时让位。
        static Godot.Control _ostyLayer;
        static Godot.Node _hoverTipsNode;
        static bool _hudYielded;
        // 3.3.102（第五波 P2 #4）：结算/战败 GameOver 界面压入后 HideAllSelfDrawn 要一直压住
        // 自绘层，直到下一场战斗 ShowOverlay 重新放行；否则 SyncUiOcclusion 每 150ms 会把
        // 已迁到 _ostyLayer 的血肉/玩家立绘重新显示出来（胜利结算页 ≤0.7s 残影）。
        static bool _selfDrawnHidden;

        static void EnsureStatPanel()
        {
            if (_statLayer != null && GodotObject.IsInstanceValid(_statLayer)) return;
            try
            {
                var tree = Engine.GetMainLoop() as SceneTree;
                if (tree == null) return;
                _statLayer = new CanvasLayer();
                _statLayer.Name = "ZhijiStatLayer";
                _statLayer.Layer = 5;
                tree.Root.AddChild(_statLayer);
                _statLabel = new Label();
                _statLabel.Position = new Vector2(18, 150);
                _statLabel.MouseFilter = Control.MouseFilterEnum.Ignore;
                var ls = new LabelSettings();
                ls.FontSize = 26;
                ls.FontColor = new Color(1f, 0.92f, 0.92f, 0.95f);
                ls.OutlineSize = 8;
                ls.OutlineColor = new Color(0f, 0f, 0f, 0.85f);
                _statLabel.LabelSettings = ls;
                _statLayer.AddChild(_statLabel);
                _thoughtLabel = new Label();
                // 3.3.73：HUD 在有卑贱层数时会多出第三行，心声标签下移避免与其重叠（地图上无 HUD，位置变化无影响）。
                _thoughtLabel.Position = new Vector2(18, 272);
                _thoughtLabel.MouseFilter = Control.MouseFilterEnum.Ignore;
                var lsT = new LabelSettings();
                lsT.FontSize = 24;
                lsT.FontColor = new Color(1f, 0.55f, 0.55f, 0.95f);
                lsT.OutlineSize = 7;
                lsT.OutlineColor = new Color(0f, 0f, 0f, 0.9f);
                _thoughtLabel.LabelSettings = lsT;
                _thoughtLabel.Visible = false;
                _statLayer.AddChild(_thoughtLabel);
                try
                {
                    _ostySkin = new Godot.TextureRect();
                    _ostySkin.MouseFilter = Control.MouseFilterEnum.Ignore;
                    _ostySkin.StretchMode = Godot.TextureRect.StretchModeEnum.Scale;
                    _ostySkin.ExpandMode = Godot.TextureRect.ExpandModeEnum.IgnoreSize;
                    _ostySkin.Visible = false;
                    AddOstyChild(_ostySkin);
                }
                catch { }
                try
                {
                    var tmr = new Godot.Timer();
                    tmr.WaitTime = 0.7;
                    tmr.Autostart = true;
                    tmr.OneShot = false;
                    tmr.Timeout += () => UpdateMapThought();
                    _statLayer.AddChild(tmr);
                }
                catch (Exception eT) { ZLog.W("thought timer fail " + eT.Message); }
                // 死亡结算专用快 tick（0.15s）：0.7s 的常规 tick 会让死亡收尾拖到 2s+
                try
                {
                    var tmrD = new Godot.Timer();
                    tmrD.WaitTime = 0.15;
                    tmrD.Autostart = true;
                    tmrD.OneShot = false;
                    tmrD.Timeout += () => ZhijiPatcher.TickDeathSettle();
                    _statLayer.AddChild(tmrD);
                    ZLog.W("death settle timer ready");
                }
                catch (Exception eD) { ZLog.W("death timer fail " + eD.Message); }
                ZLog.W("stat panel ready");
            }
            catch (Exception e) { ZLog.W("stat panel fail " + e.Message); }
        }

        static bool _ostyHidden;

        // 3.3.100（第四波 P1 #5 / O-71）：原生 hover tips 挂在 NGame 根节点下的 HoverTipsContainer
        // （默认画布，位于 RootSceneContainer 之后）。HUD 的 CanvasLayer(5) 画在它之上，所以旧实现把
        // 血肉/眷属立绘与血条放在 statLayer 时会压住提示框（QA o71-02：悬停【逃离】5 条 tips 被血肉遮住）。
        // 现在 osty 节点挂到 NGame 根节点下、插在 HoverTipsContainer 之前：高于战斗场景、低于提示框。
        static Godot.Node HoverTipsNode(SceneTree tree)
        {
            try
            {
                if (_hoverTipsNode != null && GodotObject.IsInstanceValid(_hoverTipsNode)) return _hoverTipsNode;
                _hoverTipsNode = tree != null && tree.Root != null ? tree.Root.FindChild("HoverTipsContainer", true, false) : null;
                return _hoverTipsNode;
            }
            catch { return null; }
        }

        static void EnsureOstyLayer()
        {
            try
            {
                if (_ostyLayer != null && GodotObject.IsInstanceValid(_ostyLayer)) return;
                var tree = Engine.GetMainLoop() as SceneTree;
                if (tree == null) return;
                var hover = HoverTipsNode(tree);
                if (hover == null) return;
                var parent = hover.GetParent();
                if (parent == null) return;
                var layer = new Godot.Control();
                layer.Name = "ZhijiOstyLayer";
                layer.MouseFilter = Godot.Control.MouseFilterEnum.Ignore;
                layer.Position = new Vector2(0, 0);
                layer.Size = new Vector2(1920, 1080);
                layer.ClipContents = false;
                parent.AddChild(layer);
                try { parent.MoveChild(layer, hover.GetIndex()); } catch { }
                _ostyLayer = layer;
                ZLog.W("osty layer ready parent=" + (parent.Name != null ? parent.Name.ToString() : "?")
                    + " before=" + (hover.Name != null ? hover.Name.ToString() : "?"));
            }
            catch (Exception e) { ZLog.W("osty layer fail " + e.Message); }
        }

        static void AddOstyChild(Godot.Node n)
        {
            try
            {
                if (n == null) return;
                EnsureOstyLayer();
                if (_ostyLayer != null && GodotObject.IsInstanceValid(_ostyLayer)) _ostyLayer.AddChild(n);
                else if (_statLayer != null && GodotObject.IsInstanceValid(_statLayer)) _statLayer.AddChild(n);
                else if (_layer != null && GodotObject.IsInstanceValid(_layer)) _layer.AddChild(n);
            }
            catch { }
        }

        // 3.3.100（UX ①）：HUD 固定在 (18,150) 起的三行区域，与顶栏遗物/状态提示框重叠。
        // 提示框（HoverTipsContainer 的可见子节点）压到 HUD 区域时 HUD 暂时让位，离开后 0.25s 内恢复；
        // 不再出现“提示框正文与饥饿/搏动/替身文字叠在一起”的读不清状态。
        static bool HoverTipCoversHud()
        {
            try
            {
                var tree = Engine.GetMainLoop() as SceneTree;
                if (tree == null) return false;
                var hover = HoverTipsNode(tree);
                if (hover == null) return false;
                int cc = hover.GetChildCount();
                if (cc <= 0) return false;
                // 3.3.102（第五波 P2 #6）：不再用 1080p 硬编码矩形。实际 HUD 标签的 GlobalRect
                // 随文本/分辨率/缩放变化（16:10 更宽/更高），用它 + 8px 内边距决定让位区域。
                var hudRect = new Rect2(0, 140, 780, 190);
                try
                {
                    if (_statLabel != null && GodotObject.IsInstanceValid(_statLabel))
                    {
                        var hr = _statLabel.GetGlobalRect();
                        if (hr.Size.X > 40 && hr.Size.Y > 20) hudRect = hr.Grow(8f);
                    }
                }
                catch { }
                for (int i = 0; i < cc; i++)
                {
                    var c = hover.GetChild(i);
                    if (c == null) continue;
                    // 只对顶栏来源（遗物/药水/生命/金币/层数等）的提示框让位：手牌/敌人提示框
                    // 即使与 HUD 有像素相交也不隐藏 HUD（避免 16:10/缩放下卡牌悬停误隐藏/闪烁）。
                    if (!TipNodeFromTopBar(c)) continue;
                    if (TipNodeHitsHud(c, 0, hudRect)) return true;
                }
            }
            catch { }
            return false;
        }

        // NHoverTipSet._owner 是私有字段；沿 owner 的祖先链找顶栏语义节点。取不到 owner 时
        // 保守返回 false（卡牌/敌人/遗物详情等提示不触发 HUD 让位；顶栏遗物/药水/生命/金币/
        // 层数/进阶提示的 owner 都在 TopBar 子树内）。
        static bool TipNodeFromTopBar(Godot.Node setNode)
        {
            try
            {
                if (setNode == null) return false;
                var f = setNode.GetType().GetField("_owner", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                var owner = f != null ? f.GetValue(setNode) as Godot.Node : null;
                int guard = 0;
                while (owner != null && guard++ < 10)
                {
                    string nm = owner.Name != null ? owner.Name.ToString() : "";
                    string tn = owner.GetType().Name;
                    if (nm.Contains("TopBar") || tn.Contains("TopBar")
                        || tn.Contains("Relic") || tn.Contains("Potion")
                        || tn.Contains("Ascension") || tn.Contains("Floor")
                        || tn.Contains("Gold") || tn.Contains("Health") || tn.Contains("Portrait")
                        || tn.Contains("Timer"))
                        return true;
                    owner = owner.GetParent();
                }
            }
            catch { }
            return false;
        }

        // NHoverTipSet 自身 Size 常为 0，真正可见的框在它的 text/card 容器子节点上；
        // 所以递归检查可见 Control 的 GlobalRect（深度 ≤3），而不是只看 set 根节点。
        static bool TipNodeHitsHud(Godot.Node n, int depth, Rect2 hudRect)
        {
            if (n == null || depth > 4) return false;
            try
            {
                if (n is Control c)
                {
                    if (!c.IsVisibleInTree()) return false;
                    // 只看真正的提示框条目（HoverTip / card_hover_tip 的子控件），跳过会包住整片空白区的
                    // 容器：NHoverTipSet 根、VFlowContainer（本轮实测 428,211,722x869 覆盖 HUD 但其中
                    // 实际条目从 y=250 起、左上条目从 y=372 起）、NHoverTipCardContainer。
                    string tn = n.GetType().Name;
                    bool container = tn == "NHoverTipSet" || tn == "VFlowContainer" || tn == "NHoverTipCardContainer";
                    if (!container)
                    {
                        var r = c.GetGlobalRect();
                        if (r.Size.X > 1 && r.Size.Y > 1 && r.Intersects(hudRect)) return true;
                    }
                }
                int cc = n.GetChildCount();
                for (int j = 0; j < cc; j++)
                {
                    var ch = n.GetChild(j);
                    if (ch != null && TipNodeHitsHud(ch, depth + 1, hudRect)) return true;
                }
            }
            catch { }
            return false;
        }

        // 诊断（t:uistate / hud yield 变化时写日志）：列出当前可见提示框的 GlobalRect，
        // 便于在无头会话里判断“HUD 让位”是提示框真的压到 HUD，还是检测到了零尺寸/装饰节点。
        static string HoverTipRectsSummary()
        {
            try
            {
                var tree = Engine.GetMainLoop() as SceneTree;
                if (tree == null) return "-";
                var hover = HoverTipsNode(tree);
                if (hover == null) return "-";
                var sb = new System.Text.StringBuilder();
                int cc = hover.GetChildCount();
                for (int i = 0; i < cc && sb.Length < 500; i++)
                {
                    var c = hover.GetChild(i);
                    if (c != null) AppendTipRects(c, 0, sb);
                }
                return sb.Length > 0 ? sb.ToString() : "-";
            }
            catch { return "-"; }
        }

        static void AppendTipRects(Godot.Node n, int depth, System.Text.StringBuilder sb)
        {
            if (n == null || depth > 2) return;
            try
            {
                if (n is Control c && c.IsVisibleInTree())
                {
                    var r = c.GetGlobalRect();
                    if (r.Size.X > 1 && r.Size.Y > 1)
                    {
                        var nm = n.Name != null ? n.Name.ToString() : "?";
                        sb.Append(nm).Append(':').Append((int)r.Position.X).Append(',').Append((int)r.Position.Y)
                            .Append(',').Append((int)r.Size.X).Append('x').Append((int)r.Size.Y).Append(';');
                    }
                }
                int cc = n.GetChildCount();
                for (int j = 0; j < cc; j++) AppendTipRects(n.GetChild(j), depth + 1, sb);
            }
            catch { }
        }

        static void EnsureOstyBar()
        {
            try
            {
                if (_statLayer == null || !GodotObject.IsInstanceValid(_statLayer)) return;
                if (_ostyBg != null && GodotObject.IsInstanceValid(_ostyBg) && _ostyFill != null && GodotObject.IsInstanceValid(_ostyFill) && _ostyHp != null && GodotObject.IsInstanceValid(_ostyHp)) return;
                _ostyBg = new Godot.ColorRect(); _ostyBg.Color = new Color(0f, 0f, 0f, 0.75f); _ostyBg.MouseFilter = Control.MouseFilterEnum.Ignore;
                AddOstyChild(_ostyBg);
                _ostyFill = new Godot.ColorRect(); _ostyFill.Color = new Color(0.85f, 0.15f, 0.15f, 1f); _ostyFill.MouseFilter = Control.MouseFilterEnum.Ignore;
                AddOstyChild(_ostyFill);
                _ostyHp = new Label(); _ostyHp.MouseFilter = Control.MouseFilterEnum.Ignore;
                var ls = new LabelSettings(); ls.FontSize = 17; ls.FontColor = new Color(1f, 0.85f, 0.85f, 1f); ls.OutlineSize = 5; ls.OutlineColor = new Color(0f, 0f, 0f, 0.9f);
                _ostyHp.LabelSettings = ls;
                AddOstyChild(_ostyHp);
            }
            catch { }
        }

        public static void UpdateOstySkin()
        {
            try
            {
                if (_statLayer == null || !GodotObject.IsInstanceValid(_statLayer)) return;
                if (_ostySkin == null || !GodotObject.IsInstanceValid(_ostySkin))
                {
                    _ostySkin = new Godot.TextureRect();
                    _ostySkin.MouseFilter = Control.MouseFilterEnum.Ignore;
                    _ostySkin.StretchMode = Godot.TextureRect.StretchModeEnum.Scale;
                    _ostySkin.ExpandMode = Godot.TextureRect.ExpandModeEnum.IgnoreSize;
                    _ostySkin.Visible = false;
                    AddOstyChild(_ostySkin);
                }
                bool inCombat = false;
                try { inCombat = MegaCrit.Sts2.Core.Combat.CombatManager.Instance != null && MegaCrit.Sts2.Core.Combat.CombatManager.Instance.DebugOnlyGetState() != null; } catch { }
                if (!inCombat)
                {
                    try { _ostySkin.Visible = false; if (_ostyBg != null && GodotObject.IsInstanceValid(_ostyBg)) _ostyBg.Visible = false; if (_ostyFill != null && GodotObject.IsInstanceValid(_ostyFill)) _ostyFill.Visible = false; if (_ostyHp != null && GodotObject.IsInstanceValid(_ostyHp)) _ostyHp.Visible = false; } catch { }
                    return;
                }
                // 3.3.102（第五波 P2 #4）：结算/战败 GameOver 界面压入后 HideAllSelfDrawn 置位，
                // 抑制期间不重新显示血肉/血条（新战斗 ShowOverlay 会清除该位）。
                if (_selfDrawnHidden)
                {
                    try
                    {
                        _ostySkin.Visible = false;
                        if (_ostyBg != null && GodotObject.IsInstanceValid(_ostyBg)) _ostyBg.Visible = false;
                        if (_ostyFill != null && GodotObject.IsInstanceValid(_ostyFill)) _ostyFill.Visible = false;
                        if (_ostyHp != null && GodotObject.IsInstanceValid(_ostyHp)) _ostyHp.Visible = false;
                        if (_ostyLayer != null && GodotObject.IsInstanceValid(_ostyLayer)) _ostyLayer.Visible = false;
                    }
                    catch { }
                    return;
                }
                var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                var rs = rm != null ? rm.DebugOnlyGetState() : null;
                var pl = rs != null && rs.Players != null && rs.Players.Count > 0 ? rs.Players[0] : null;
                // HP 归零兜底：引擎偶尔不走死亡结算（自伤/调试），统一交给 ZhijiPatcher 处理
                try
                {
                    if (pl != null && pl.Creature != null && !pl.Creature.IsDead && (int)pl.Creature.CurrentHp <= 0)
                        ZhijiPatcher.EnsureDeathSettled(pl, "visual-tick");
                }
                catch { }
                // 玩家死亡：隐藏所有自绘层，避免残留在结算界面
                // 3.3.106（第六波 P2 #1）：遗物详情打开时 UpdateOstySkin 的 0.7s 重显不能把
                // _ostyLayer 拉回来（它挂在 NGame 默认画布，高于遗物详情页）；单独判断，不复用
                // 只由 ShowOverlay 清的 _selfDrawnHidden。
                bool inspectOpen = false;
                try { inspectOpen = (CurrentUiLayers() & UiLayerFlags.RelicInspect) != 0; } catch { }
                try
                {
                    bool dead = pl == null || pl.Creature == null || pl.Creature.IsDead || (int)pl.Creature.CurrentHp <= 0;
                    if (dead)
                    {
                        if (_statLayer != null && GodotObject.IsInstanceValid(_statLayer)) _statLayer.Visible = false;
                        if (_ostyLayer != null && GodotObject.IsInstanceValid(_ostyLayer)) _ostyLayer.Visible = false;
                        try
                        {
                            if (_ostySkin != null && GodotObject.IsInstanceValid(_ostySkin)) _ostySkin.Visible = false;
                            if (_ostyBg != null && GodotObject.IsInstanceValid(_ostyBg)) _ostyBg.Visible = false;
                            if (_ostyFill != null && GodotObject.IsInstanceValid(_ostyFill)) _ostyFill.Visible = false;
                            if (_ostyHp != null && GodotObject.IsInstanceValid(_ostyHp)) _ostyHp.Visible = false;
                        }
                        catch { }
                        if (_fxLayer != null && GodotObject.IsInstanceValid(_fxLayer)) _fxLayer.Visible = false;
                        if (_zoomLayer != null && GodotObject.IsInstanceValid(_zoomLayer)) _zoomLayer.Visible = false;
                        return;
                    }
                    else if (!inspectOpen && _statLayer != null && GodotObject.IsInstanceValid(_statLayer))
                    {
                        _statLayer.Visible = true;
                        try { if (_ostyLayer != null && GodotObject.IsInstanceValid(_ostyLayer)) _ostyLayer.Visible = true; } catch { }
                    }
                }
                catch { }
                // 保险：战斗中途装/换 mod 时，引擎的玩家立绘可能没被隐藏，会和自绘层叠在一起
                try
                {
                    if (pl != null && IsZhijiPlayer(pl) && pl.Creature != null && HiddenCreature.Count == 0)
                    {
                        var pn = pl.Creature.GetCreatureNode();
                        if (pn != null && GodotObject.IsInstanceValid(pn)) HidePlayerCreature(pl);
                    }
                }
                catch { }
                var osty = pl != null ? pl.Osty : null;
                bool alive = osty != null && !osty.IsDead && osty.CurrentHp > 0;
                if (!alive)
                {
                    _ostySkin.Visible = false;
                    try { if (_ostyBg != null && GodotObject.IsInstanceValid(_ostyBg)) _ostyBg.Visible = false; if (_ostyFill != null && GodotObject.IsInstanceValid(_ostyFill)) _ostyFill.Visible = false; if (_ostyHp != null && GodotObject.IsInstanceValid(_ostyHp)) _ostyHp.Visible = false; } catch { }
                    return;
                }
                var nc = osty.GetCreatureNode();
                if (nc == null || !GodotObject.IsInstanceValid(nc)) { _ostySkin.Visible = false; return; }
                try { nc.Modulate = new Color(1f, 1f, 1f, 0f); nc.Visible = false; } catch { }
                EnsureOstyBar();
                var gp = nc.GetGlobalTransformWithCanvas().Origin;
                bool vassal = false;
                try { vassal = ZhijiStore.Of(pl).Vassal; } catch { }
                var wantTex = Art.Get(vassal ? "vassal" : "summon_idle");
                if (wantTex != null && _ostySkin.Texture != wantTex) _ostySkin.Texture = wantTex;
                _ostySkin.Visible = true;
                if (vassal)
                {
                    _ostySkin.Size = new Vector2(155, 272);
                    _ostySkin.Position = new Vector2(gp.X - 77f, gp.Y - 272f);
                }
                else
                {
                    float grow = 1f;
                    try { grow = System.Math.Clamp(0.85f + (float)osty.MaxHp / 40f, 0.85f, 1.35f); } catch { }
                    float sw = 170f * grow, sh = 128f * grow;
                    _ostySkin.Size = new Vector2(sw, sh);
                    _ostySkin.Position = new Vector2(gp.X - sw * 0.5f, gp.Y - sh);
                }
                // 专用血条（不与其他 HUD 刷新互相覆盖）
                try
                {
                    var cur = (int)osty.CurrentHp; var max = (int)osty.MaxHp;
                    if (_ostyBg != null && GodotObject.IsInstanceValid(_ostyBg)) { _ostyBg.Visible = true; _ostyBg.Position = new Vector2(gp.X - 60f, gp.Y + 6f); _ostyBg.Size = new Vector2(120, 9); }
                    if (_ostyFill != null && GodotObject.IsInstanceValid(_ostyFill))
                    {
                        _ostyFill.Visible = true;
                        _ostyFill.Position = new Vector2(gp.X - 60f, gp.Y + 6f);
                        _ostyFill.Size = new Vector2(120f * System.Math.Clamp((float)cur / System.Math.Max(1, max), 0f, 1f), 9f);
                    }
                    if (_ostyHp != null && GodotObject.IsInstanceValid(_ostyHp)) { _ostyHp.Visible = true; _ostyHp.Position = new Vector2(gp.X - 56f, gp.Y + 17f); _ostyHp.Text = (vassal ? "眷属 " : "血肉 ") + cur + "/" + max; }
                }
                catch { }
            }
            catch { }
        }

        static bool _eventArtDumped;
        public static void EventArtTickPublic() { try { ApplyEventArtTick(); } catch { } }
        static void ApplyEventArtTick()
        {
            try
            {
                if (!ZhijiPatcher.RedHeartArtActive) return;
                var tree = Godot.Engine.GetMainLoop() as Godot.SceneTree;
                if (tree == null) return;
                Godot.Node room = null;
                try
                {
                    var tNR = ZhijiPatcher.GameAsmType("MegaCrit.Sts2.Core.Nodes.Rooms.NEventRoom");
                    if (tNR != null)
                    {
                        var inst = tNR.GetProperty("Instance", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)?.GetValue(null);
                        room = inst as Godot.Node;
                    }
                }
                catch { }
                if (room == null) room = FindNodeByTypeName(tree.Root, "NEventRoom", 0);
                // 事件房可能在两次 tick 之间被释放：对已释放的 Godot 对象调 GetChildren 会原生段错误
                if (room == null || !GodotObject.IsInstanceValid(room)) { _eventArtDumped = false; return; }
                if (room == null)
                {
                    if (!_eventArtDumped)
                    {
                        _eventArtDumped = true;
                        ZLog.W("event art: no NEventRoom found active=" + ZhijiPatcher.RedHeartArtActive);
                        DumpEventNodes(tree.Root, 0);
                    }
                    return;
                }
                var tex = Art.Get("event_red_heart");
                if (tex == null) return;
                var stack = new Stack<Godot.Node>();
                stack.Push(room);
                int applied = 0, seen = 0;
                while (stack.Count > 0)
                {
                    var n = stack.Pop();
                    if (n == null) continue;
                    foreach (var ch in n.GetChildren()) if (ch is Godot.Node cn) stack.Push(cn);
                    if (n is Godot.TextureRect tr && tr.Size.X >= 300)
                    {
                        seen++;
                        if (!_eventArtDumped) ZLog.W("event art node " + tr.Name + " size=" + tr.Size + " parent=" + tr.GetParent()?.Name);
                        try { tr.Texture = tex; applied++; } catch { }
                    }
                }
                int hid = HideVanillaEventDecor(room, !_eventArtDumped);
                if (!_eventArtDumped) { ZLog.W("event art walk: room=" + room.Name + " texrects=" + seen + " applied=" + applied + " hidden=" + hid); _eventArtDumped = true; }
            }
            catch (Exception e) { if (!_eventArtDumped) { ZLog.W("event art tick fail " + e.Message); _eventArtDumped = true; } }
        }

        // 隐藏原版事件场景的前景剪影 / 特效层（藤蔓 DenseVegetationForeground、虫子、雾与落叶粒子）
        // 这些不是 TextureRect，旧逻辑漏掉 → 换完背景仍叠在画面上（待办 #5）
        public static int HideVanillaEventDecor(Godot.Node room, bool log)
        {
            int hid = 0;
            try
            {
                if (room == null || !GodotObject.IsInstanceValid(room)) return 0;
                var stack = new Stack<Godot.Node>();
                stack.Push(room);
                while (stack.Count > 0)
                {
                    var n = stack.Pop();
                    if (n == null || !GodotObject.IsInstanceValid(n)) continue;
                    foreach (var ch in n.GetChildren()) if (ch is Godot.Node cn) stack.Push(cn);
                    var nm = n.Name.ToString();
                    bool target = nm.EndsWith("Vfx") || nm.Contains("Foreground") || nm == "VfxContainer" || nm == "dark_overlay";
                    if (!target || !(n is Godot.CanvasItem ci)) continue;
                    if (!ci.Visible) continue;
                    ci.Visible = false;
                    hid++;
                    if (log) ZLog.W("event art hide scene node " + n.GetType().Name + " '" + nm + "'");
                }
            }
            catch (Exception e) { if (log) ZLog.W("hide event decor fail " + e.Message); }
            return hid;
        }

        public static Godot.Node FindRoomNodePublic(Godot.Node n, string typeName, int depth)
        {
            return FindNodeByTypeName(n, typeName, depth);
        }

        // 事件节点树 dump：类型 / 名字 / 可见 / 尺寸（用于定位原版剪影/特效残留）
        public static void DumpNodeTree(Godot.Node n, int depth, int maxDepth)
        {
            try
            {
                if (n == null || !GodotObject.IsInstanceValid(n) || depth > maxDepth) return;
                string sz = "";
                if (n is Godot.Control c) sz = " size=" + c.Size.X.ToString("0") + "x" + c.Size.Y.ToString("0");
                else if (n is Godot.Sprite2D sp) sz = " tex=" + (sp.Texture != null ? sp.Texture.GetWidth() + "x" + sp.Texture.GetHeight() : "null") + " pos=" + sp.Position.X.ToString("0") + "," + sp.Position.Y.ToString("0");
                else if (n is Godot.AnimatedSprite2D asp) sz = " frames=" + (asp.SpriteFrames != null ? "yes" : "null");
                ZLog.W("evdump " + new string(' ', depth) + n.GetType().Name + " '" + n.Name + "' vis=" + (n is Godot.CanvasItem ci ? ci.Visible.ToString() : "?") + sz);
                foreach (var ch in n.GetChildren()) DumpNodeTree(ch, depth + 1, maxDepth);
            }
            catch { }
        }

        static void DumpEventNodes(Godot.Node n, int depth)
        {
            if (n == null || depth > 10) return;
            var tn = n.GetType().Name;
            if (tn.Contains("Event") || n.Name.ToString().ToLower().Contains("event") || tn.Contains("Portrait"))
                ZLog.W("event node " + depth + " " + tn + " name=" + n.Name);
            foreach (var ch in n.GetChildren()) if (ch is Godot.Node cn) DumpEventNodes(cn, depth + 1);
        }

        static Godot.Node FindNodeByTypeName(Godot.Node node, string typeName, int depth)
        {
            if (node == null || depth > 12) return null;
            if (node.GetType().Name == typeName) return node;
            foreach (var ch in node.GetChildren())
                if (ch is Godot.Node cn) { var r = FindNodeByTypeName(cn, typeName, depth + 1); if (r != null) return r; }
            return null;
        }

        static void UpdateMapThought()
        {
            try { ApplyEventArtTick(); } catch { }
            try { ZhijiPatcher.TryConsumeAutoPlay(); } catch { }
            try { UpdateOstySkin(); } catch { }
            try
            {
                var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                var rs = rm != null ? rm.DebugOnlyGetState() : null;
                var room = rs != null ? rs.CurrentRoom : null;
                bool isMap = room != null && room.GetType().Name == "MapRoom";
                // 3.3.83：战斗/事件/商店结束后回到地图时 CurrentRoom 仍是刚完成的房间（RunManager.Proceed
                // 只调用 NMapScreen.Open），MapRoom 仅在幕开端/读档无已访问节点时进入。旧判断只看
                // CurrentRoom 类型，导致 UnboundHeart 的地图心声在常规选路地图上从不出现。
                // 现在以地图界面本身是否可见为准，并在任何全屏覆盖层（牌堆/详情/奖励等）打开时隐藏。
                bool mapVisible = MapScreenVisible();
                bool mapCovered = false;
                try
                {
                    mapCovered = (CurrentUiLayers() & (UiLayerFlags.Pile | UiLayerFlags.Shop | UiLayerFlags.Overlay | UiLayerFlags.RelicInspect | UiLayerFlags.Pause)) != 0;
                }
                catch { }
                bool hasUH = false;
                var pl = rs != null && rs.Players != null && rs.Players.Count > 0 ? rs.Players[0] : null;
                if (pl != null && pl.Relics != null) foreach (var r in pl.Relics) if (r is UnboundHeart) { hasUH = true; break; }
                if (_thoughtLabel == null || !GodotObject.IsInstanceValid(_thoughtLabel)) return;
                if ((mapVisible || isMap) && hasUH && !mapCovered)
                {
                    float t = (float)Godot.Time.GetTicksMsec() / 1000f;
                    if (t - _lastThoughtAt > 12f || string.IsNullOrEmpty(_thought))
                    {
                        _lastThoughtAt = t;
                        string[] thoughts = { "「这条路闻起来更香。」", "「左边那个，能吃。」", "「别拦我。」", "「还有一个胃是空的。」" };
                        _thought = thoughts[_autoRngThought.Next(thoughts.Length)];
                    }
                    _thoughtLabel.Visible = true;
                    _thoughtLabel.Text = "她的想法：" + _thought;
                }
                else
                {
                    _thoughtLabel.Visible = false;
                }
            }
            catch { }
        }

        public static void ShowThought()
        {
            try
            {
                EnsureStatPanel();
                if (_thoughtLabel == null || !GodotObject.IsInstanceValid(_thoughtLabel)) return;
                string[] thoughts = { "「这条路闻起来更香。」", "「左边那个，能吃。」", "「别拦我。」", "「还有一个胃是空的。」" };
                _thought = thoughts[_autoRngThought.Next(thoughts.Length)];
                _thoughtLabel.Visible = true;
                _thoughtLabel.Text = "她的想法：" + _thought;
            }
            catch { }
        }

        /// 形态提示（3.3.70）：HUD 与 t:hudtext 共用；空串表示红神形态下无攻防计数可显示。
        public static string StatFormHint(ZhijiState z)
        {
            try
            {
                if (z == null) return "";
                if (z.Form == ZhijiForm.Normal)
                {
                    if (z.GoldShroud) return "黄金寿衣：永久幼年";
                    string pred = z.AtkCount > z.DefCount ? "红神·战"
                        : (z.AtkCount < z.DefCount ? "红神·守" : "红神·均");
                    return "下次变身→" + pred + "（攻" + z.AtkCount + "/守" + z.DefCount + "）"
                        + (z.Hunger >= 100 ? "    变身就绪" : "");
                }
                if (z.AtkCount + z.DefCount > 0) return "攻" + z.AtkCount + "/守" + z.DefCount;
            }
            catch { }
            return "";
        }

        /// 替身 HUD 提示（3.3.83）：HUD 与 t:standhud 共用；0 层不显示，超过上限按上限显示。
        public static string StatStandHint(int stand)
        {
            try
            {
                if (stand <= 0) return "";
                int shown = System.Math.Min(stand, ZhijiState.StandCap);
                return "替身 " + shown + "/" + ZhijiState.StandCap;
            }
            catch { return ""; }
        }

        /// 饥约 HUD 提示（3.3.112）：仅快照等级 >0 时在资源行末尾追加「饥约 N」；0 级/无效返回空串
        /// （0 级 HUD 文本与 3.3.109 完全一致，逐像素不变）。HUD 与 t:hudtext/t:hudtest 共用。
        public static string StatContractHint(int level)
        {
            try
            {
                int lv = ZhijiContract.Clamp(level);
                if (lv <= 0) return "";
                return "饥约 " + lv;
            }
            catch { return ""; }
        }

        /// 卑贱流 HUD 提示（3.3.73）：HUD 与 t:vilehud 共用；卑贱层数 ≥10 时预告回合结束的额外回合，
        /// 并把每场战斗 2 次的额外回合上限显示出来（此前只能悬停力量图标查看）。
        public static string StatVileHint(int stacks, int extraUsed)
        {
            try
            {
                if (stacks < 0) stacks = 0;
                if (extraUsed < 0) extraUsed = 0;
                int cap = VileThingPower.ExtraTurnCapPerCombat;
                if (stacks == 0 && extraUsed == 0) return "";
                if (extraUsed >= cap) return "卑贱 " + stacks + "（额外回合已用尽 " + extraUsed + "/" + cap + "）";
                if (stacks >= 10) return "卑贱 " + stacks + "（回合结束触发额外回合，已用 " + extraUsed + "/" + cap + "）";
                return "卑贱 " + stacks + "（额外回合 " + extraUsed + "/" + cap + "）";
            }
            catch { return ""; }
        }

        static CanvasLayer _toastLayer;
        static Label _toastLabel;
        static long _lastVileToastMs = -1000000;
        static long _toastUntilMs;
        static int _toastSeq;
        static bool _toastIsGuide;
        // 3.3.115（P0/P1 复核修正）：统一 toast 队列——一次只显示一条、4.5s。
        //  - guideQueue：(序号 1..5, bit) 新手提示；vileQueue：卑贱额外回合提示（优先于排队中的 guide）。
        //  - 任何 toast 显示期间到来的新 toast 一律入队等待，不覆盖当前条；guide 位只在真正显示时才会被展示
        //    （Fire 已置位/存盘；若当前是 guide toast，Vile 排队后会在它 4.5s 结束后先显示，guide 条不被吞）。
        static readonly Queue<KeyValuePair<int, int>> _guideQueue = new Queue<KeyValuePair<int, int>>();
        static readonly Queue<string> _vileQueue = new Queue<string>();

        /// 卑贱之物额外回合触发提示文本（3.3.75）：HUD 与 t:viletoast 共用；
        /// used/cap 为「本场已用/每场上限」。非法输入（0、负数、used>cap）返回空串不显示。
        public static string VileExtraTurnToast(int used, int cap)
        {
            try
            {
                if (used <= 0 || cap <= 0 || used > cap) return "";
                return "卑贱之物：额外回合（" + used + "/" + cap + "）";
            }
            catch { return ""; }
        }

        static Label EnsureToastLabel(SceneTree tree)
        {
            if (tree == null) return null;
            if (_toastLayer == null || !GodotObject.IsInstanceValid(_toastLayer))
            {
                _toastLayer = new CanvasLayer();
                _toastLayer.Name = "ZhijiToastLayer";
                _toastLayer.Layer = 60;
                tree.Root.AddChild(_toastLayer);
            }
            if (_toastLabel == null || !GodotObject.IsInstanceValid(_toastLabel))
            {
                _toastLabel = new Label();
                _toastLabel.Name = "ZhijiToastLabel";
                _toastLabel.MouseFilter = Control.MouseFilterEnum.Ignore;
                _toastLabel.HorizontalAlignment = HorizontalAlignment.Center;
                _toastLabel.VerticalAlignment = VerticalAlignment.Center;
                var ls = new LabelSettings();
                ls.FontSize = 36;
                ls.FontColor = new Color(1f, 0.86f, 0.42f, 1f);
                ls.OutlineSize = 12;
                ls.OutlineColor = new Color(0f, 0f, 0f, 0.9f);
                _toastLabel.LabelSettings = ls;
                _toastLayer.AddChild(_toastLabel);
            }
            return _toastLabel;
        }

        /// 3.3.75/3.3.115：统一弹出（位置按 yFrac；4.5s 由 TickToast + 定时器兜底隐藏；seq 防止旧定时器提前隐藏新提示）。
        static void ShowToastText(string text, float yFrac, bool guide)
        {
            try
            {
                var tree = Engine.GetMainLoop() as SceneTree;
                if (tree == null) return;
                var label = EnsureToastLabel(tree);
                if (label == null) return;
                var vp = tree.Root.GetVisibleRect().Size;
                label.Size = new Vector2(vp.X, 64f);
                label.Position = new Vector2(0f, vp.Y * yFrac);
                label.Text = text;
                label.Visible = true;
                _toastIsGuide = guide;
                _toastUntilMs = System.Environment.TickCount64 + 4500;
                int seq = ++_toastSeq;
                try
                {
                    var tmr = tree.CreateTimer(4.5);
                    if (tmr != null)
                        tmr.Timeout += () =>
                        {
                            try { if (seq == _toastSeq) TickToast(); }
                            catch { }
                        };
                }
                catch { }
            }
            catch (Exception eTs) { ZLog.W("toast show fail " + eTs.Message); }
        }

        /// 卑贱额外回合触发反馈（3.3.75）：屏幕上方居中的 36px 金橙提示（y=0.13），持续 4.5s 后自动隐藏。
        /// 3.3.115：不再直接覆盖当前 toast；无 toast 时立刻显示，有 toast（如新手提示）时入队，待当前条结束后优先显示。
        /// 重复调用 400ms 内去抖，避免引擎同帧多次询问额外回合时刷屏。
        public static void ShowVileExtraTurn(int used, int cap)
        {
            try
            {
                string text = VileExtraTurnToast(used, cap);
                if (text.Length == 0) return;
                long nowMs = System.Environment.TickCount64;
                if (nowMs - _lastVileToastMs < 400) return;
                _lastVileToastMs = nowMs;
                _vileQueue.Enqueue(text);
                bool busy = _toastLabel != null && GodotObject.IsInstanceValid(_toastLabel) && _toastLabel.Visible;
                if (busy) { ZLog.W("vile toast queued: " + text); return; }
                ShowNextToast();
            }
            catch (Exception eTs) { ZLog.W("vile toast fail " + eTs.Message); }
        }

        /// 3.3.115（P0）：新手提示 toast——入队；当前无 toast 时立刻显示（或让位的 Vile 显示完后显示），否则排队（4.5s/条）。
        /// 位置 y=0.30*屏高（避开 HUD 150/272、手牌与意图）；不改变 ShowVileExtraTurn 的 0.13 位置。
        public static void ShowGuideToast(int index, int bit)
        {
            try
            {
                _guideQueue.Enqueue(new KeyValuePair<int, int>(index, bit));
                ShowNextToast();
            }
            catch (Exception eGt) { ZLog.W("guide toast fail " + eGt.GetBaseException().Message); }
        }

        /// 显示下一条（仅当当前无可见 toast）：Vile 优先，其次 guide；两者都空则无操作。
        static void ShowNextToast()
        {
            try
            {
                if (_toastLabel != null && GodotObject.IsInstanceValid(_toastLabel) && _toastLabel.Visible) return;
                if (_vileQueue.Count > 0)
                {
                    string vt = _vileQueue.Dequeue();
                    ShowToastText(vt, 0.13f, false);
                    ZLog.W("vile toast shown: " + vt);
                    return;
                }
                if (_guideQueue.Count > 0)
                {
                    var kv = _guideQueue.Dequeue();
                    string txt = ZhijiGuide.TextOf(kv.Key - 1);
                    if (string.IsNullOrEmpty(txt)) { ZLog.W("guide toast skip empty index=" + kv.Key); return; }
                    ShowToastText(txt, 0.30f, true);
                    _toastIsGuide = true;
                    string geo = "";
                    try { geo = " pos=" + (int)_toastLabel.Position.X + "," + (int)_toastLabel.Position.Y + " size=" + (int)_toastLabel.Size.X + "x" + (int)_toastLabel.Size.Y; } catch { }
                    ZLog.W("guide toast shown: #" + kv.Key + " bit=" + kv.Value + geo + " text=" + txt);
                }
            }
            catch (Exception eSn) { ZLog.W("toast next fail " + eSn.GetBaseException().Message); }
        }

        public static int GuideQueueCount()
        {
            try { return _guideQueue.Count; } catch { return 0; }
        }

        public static void ClearGuideQueue()
        {
            try { _guideQueue.Clear(); } catch { }
        }

        /// 到 4.5s 后隐藏提示（不依赖 Godot.Timer 子节点）；由 debug pump（0.25s）与 OverlayWatcher 调用。
        /// 3.3.115：到期后按队列顺序显示下一条（Vile 优先，其次 guide）；不吞任何一条。
        public static void TickToast()
        {
            try
            {
                if (_toastLabel == null || !GodotObject.IsInstanceValid(_toastLabel)) return;
                if (!_toastLabel.Visible)
                {
                    if (_vileQueue.Count > 0 || _guideQueue.Count > 0) ShowNextToast();
                    return;
                }
                if (_toastUntilMs > 0 && System.Environment.TickCount64 >= _toastUntilMs)
                {
                    _toastLabel.Visible = false;
                    if (_toastIsGuide) ZLog.W("guide toast hidden");
                    else ZLog.W("vile toast hidden");
                    _toastIsGuide = false;
                    ShowNextToast();
                }
            }
            catch { }
        }

        /// 3.3.115（P0）：奖励屏（NRewardsScreen）是否可见——用于第 ⑤ 条提示；仅在该位未置位时由 Tick 调用。
        public static bool RewardScreenVisible()
        {
            try
            {
                var tree = Engine.GetMainLoop() as SceneTree;
                if (tree == null || tree.Root == null) return false;
                if (MapScreenVisible()) return false;   // 奖励页被地图压住时不算（3.3.83）
                return FindVisibleRewards(tree.Root, 0);
            }
            catch { return false; }
        }

        static bool FindVisibleRewards(Node n, int depth)
        {
            try
            {
                if (n == null || depth > 18) return false;
                if (n is CanvasItem sci && !sci.Visible) return false;
                if (n.GetType().Name == "NRewardsScreen")
                {
                    var ci = n as CanvasItem;
                    if (ci != null && ci.IsVisibleInTree()) return true;
                }
                int cc = n.GetChildCount();
                for (int i = 0; i < cc; i++)
                {
                    var c = n.GetChild(i);
                    if (c != null && FindVisibleRewards(c, depth + 1)) return true;
                }
            }
            catch { }
            return false;
        }

        /// 每 0.25s 刷新一次：形态 / 搏动 / 饥饿 / 自助餐 / 收割
        public static void SyncStatPanel()
        {
            try
            {
                // 3.3.83：读档直接落在奖励页/地图（或幕开地图）时本局可能从未进过战斗，
                // 旧路径不会创建 HUD 层与 0.7s 心声定时器，导致 UnboundHeart 心声永远不出现。
                try { if (MapScreenVisible()) EnsureStatPanel(); } catch { }
                var cm = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                var st = cm != null ? cm.DebugOnlyGetState() : null;
                var pl = st != null && st.Players != null && st.Players.Count > 0 ? st.Players[0] : null;
                if (pl == null || !(pl.Character is Zhiji)) { if (_statLabel != null) _statLabel.Visible = false; return; }
                // 3.3.63（W5）：用类型判断替代每拍 GetType().Name 字符串分配。
                bool inCombatRoom = false;
                try { var rmS = MegaCrit.Sts2.Core.Runs.RunManager.Instance; var rsS = rmS != null ? rmS.DebugOnlyGetState() : null; var crS = rsS != null ? rsS.CurrentRoom : null; inCombatRoom = crS is MegaCrit.Sts2.Core.Rooms.CombatRoom; } catch { }
                if (!inCombatRoom) { if (_statLabel != null) _statLabel.Visible = false; return; }
                bool fighting = false;
                try { fighting = MegaCrit.Sts2.Core.Combat.CombatManager.Instance.IsInProgress; } catch { }
                if (!fighting) { if (_statLabel != null) _statLabel.Visible = false; return; }
                // 3.3.72（W4，r14 截图发现）：遗物详情页（NInspectRelicScreen）打开时隐藏 HUD。
                // 旧版 HUD 面板始终在最上层，第二行“下次变身→… 闪避 X%”会直接压住详情页标题
                // （均衡纹章/残影风铃截图可见）。只在详情页打开期间隐藏，关闭后 0.25s 内自动恢复。
                try
                {
                    if ((CurrentUiLayers() & UiLayerFlags.RelicInspect) != 0)
                    {
                        if (_statLabel != null) _statLabel.Visible = false;
                        if (_thoughtLabel != null && GodotObject.IsInstanceValid(_thoughtLabel)) _thoughtLabel.Visible = false;
                        return;
                    }
                }
                catch { }
                EnsureStatPanel();
                if (_statLabel == null) return;
                var z = ZhijiStore.Of(pl);
                string formName = z.Form == ZhijiForm.RedGod
                    ? (z.RForm == RedForm.War ? "红神·战" : (z.RForm == RedForm.Guard ? "红神·守" : "红神·均"))
                    : "幼年";
                int selfLoss = 0;
                try
                {
                    // 3.3.63（W4）：HUD 自伤预告此前仍用旧 10% 系数，且没算血肉半减与 8% 上限；
                    // 对齐 ModEntry.OnPlayerTurnStart 的真实结算：6%（有血肉时再 ×0.5），封顶 8% MaxHp。
                    // 寿衣/回落/归还手牌期间不会自伤，也不显示预告。
                    if (z.Form == ZhijiForm.Normal && z.Hunger > 0 && !z.GoldShroud && !z.PendingRevert && !z.Restoring)
                    {
                        // 3.3.109：饥约 2 级 7%，与真实结算/预览共用 ZhijiContract.SelfK。
                        bool hasPet = pl.Osty != null && !pl.Osty.IsDead && pl.Osty.CurrentHp > 0;
                        double selfK = ZhijiContract.SelfK(ZhijiContract.LevelOf(pl), hasPet);
                        int maxHpLoss = (int)pl.Creature.MaxHp;
                        int lossPreview = (int)System.Math.Ceiling(maxHpLoss * (z.Hunger / 100.0) * selfK);
                        int lossCap = (int)System.Math.Ceiling(maxHpLoss * 0.08);
                        if (lossPreview > lossCap) lossPreview = lossCap;
                        selfLoss = lossPreview;
                    }
                }
                catch { }
                int dodgeP = 10;
                try
                {
                    bool hasCloak = false;
                    if (pl.Relics != null) foreach (var r in pl.Relics) if (r is ShadowCloak) { hasCloak = true; break; }
                    if (hasCloak) dodgeP += 5;
                    if (pl.Creature != null) dodgeP += pl.Creature.GetPowerAmount<DodgeChancePower>();
                    if (dodgeP > 60) dodgeP = 60;
                }
                catch { }
                // 3.3.28：HUD 上显示变身演出状态（玩家至少能看到当前是开/关）
                int animCode = 1;
                try
                {
                    ZhijiPrefs.Load();
                    animCode = !ZhijiPrefs.AnimOn ? 0 : (ZhijiPrefs.AnimSpeed >= 2 ? 2 : 1);
                }
                catch { }
                // 3.3.94：角色动态三态（完整=0 不显示，保持 HUD 原样；精简=1 / 关闭=2 在第二行末尾提示）
                int motionCode = 0;
                try { motionCode = ZhijiPrefs.MotionMode; } catch { }
                // 3.3.112（饥约 B 批）：快照等级 >0 时在资源行末尾追加「饥约 N」；0 级不追加（布局逐像素不变）。
                int contractLv = 0;
                try { contractLv = ZhijiContract.LevelOf(pl); } catch { }
                string contractHint = StatContractHint(contractLv);
                // 3.3.73（W4）：卑贱流资源在 HUD 可见——层数、本场已用额外回合、是否会在回合结束触发。
                // 放在第二行之后的独立第三行，避免把已经很长的一行继续拉宽；无卑贱层数/额外回合时不显示。
                int vileStacks = 0;
                try { if (pl.Creature != null) vileStacks = pl.Creature.GetPowerAmount<VileThingPower>(); } catch { }
                string vileHint = StatVileHint(vileStacks, z.VileExtraTurns);
                int maxHpNow = 0;
                try { if (pl.Creature != null) maxHpNow = (int)pl.Creature.MaxHp; } catch { }
                // 3.3.70（W4）：核心形态规则可见化——幼年形态在 HUD 直接预告下次变身形态
                // （攻>守→红神·战 / 守>攻→红神·守 / 相等→红神·均）、饥饿满 100 提示“变身就绪”，
                // 黄金寿衣提示“永久幼年”；红神形态继续显示当前攻防计数；自助餐透支时显示回合结束将付的债务。
                // 文本由 StatFormHint 统一生成（HUD 与 t:hudtext 调试/回归共用，避免两处口径漂移）。
                string hintText = StatFormHint(z);
                string formHint = hintText.Length > 0 ? ("    " + hintText) : "";
                // 3.3.83（W4）：戏服替身是核心资源（变身时按 Stand/4 转自助餐），旧 HUD 只在力量图标里可见。
                string standHint = StatStandHint(z.Stand);
                // 3.3.63（W5）：0.25s 每拍重建 HUD 字符串会持续产生拼接/装箱分配；
                // 改用签名缓存，仅在形态/资源/攻防/血量/闪避/演出/心声变化时重建文本。
                int sig = 17;
                unchecked
                {
                    sig = sig * 31 + (int)z.Form;
                    sig = sig * 31 + (int)z.RForm;
                    sig = sig * 31 + z.Pulse;
                    sig = sig * 31 + z.Stand;
                    sig = sig * 31 + z.Hunger;
                    sig = sig * 31 + z.Feast;
                    sig = sig * 31 + z.Reap;
                    sig = sig * 31 + z.AtkCount;
                    sig = sig * 31 + z.DefCount;
                    sig = sig * 31 + selfLoss;
                    sig = sig * 31 + dodgeP;
                    sig = sig * 31 + vileStacks;
                    sig = sig * 31 + z.VileExtraTurns;
                    sig = sig * 31 + animCode;
                    sig = sig * 31 + motionCode;
                    sig = sig * 31 + contractLv;
                    sig = sig * 31 + maxHpNow;
                    sig = sig * 31 + z.Debt;
                    sig = sig * 31 + (z.GoldShroud ? 1 : 0);
                    sig = sig * 31 + (_thought != null ? _thought.GetHashCode() : 0);
                }
                if (sig != _lastStatSig || _lastStatText == null)
                {
                    string textS = formName
                        + "    搏动 " + z.Pulse
                        + "    饥饿 " + z.Hunger + "/100"
                        + (standHint.Length > 0 ? ("    " + standHint) : "")
                        + "\n自助餐 " + z.Feast
                        + "    收割 " + z.Reap + "/100"
                        + (selfLoss > 0 ? ("    下回合自伤 -" + selfLoss) : "")
                        + (z.Form == ZhijiForm.Normal && z.Hunger >= 75 ? "    饥饿反噬：+2搏动/-3生命" : "")
                        + formHint
                        + (z.Debt > 0 ? ("    自助餐透支 " + z.Debt + "（回合结束失去等量生命）") : "")
                        + "    闪避 " + dodgeP + "%";
                    if (animCode == 0) textS += "    变身演出 关";
                    else if (animCode == 2) textS += "    变身演出 2 倍速";
                    textS += MotionHudHint(motionCode);
                    if (contractHint.Length > 0) textS += "    " + contractHint;
                    if (vileHint.Length > 0) textS += "\n" + vileHint;
                    _lastStatSig = sig;
                    _lastStatText = textS;
                }
                _statLabel.Text = _lastStatText;
                // 3.3.100（UX ①）：提示框压到 HUD 区域时让位，避免与顶栏遗物/状态提示框叠字。
                bool hudYield = HoverTipCoversHud();
                if (hudYield != _hudYielded)
                {
                    _hudYielded = hudYield;
                    ZLog.W("hud yield=" + hudYield + " (hover tip over hud) tips=" + HoverTipRectsSummary());
                }
                _statLabel.Visible = !hudYield;
                // 3.3.83：地图上的心声改由 UpdateMapThought 按 NMapScreen 可见性负责（旧实现在这里
                // 以 `!inCombatNow` 分支显示，但 SyncStatPanel 在非战斗/非战斗房早已提前 return，
                // 而 0.7s 的 UpdateMapThought 又只认 CurrentRoom==MapRoom，导致常规地图上从不出现）。
                if (_thoughtLabel != null && GodotObject.IsInstanceValid(_thoughtLabel)) _thoughtLabel.Visible = false;
                // 失控心声：战斗中偶尔显示（纯反馈，不强制选路）。旧条件 `csL == null` 在本分支
                // （正在战斗）永不成立，等于从未显示；现在按是否持有 UnboundHeart 判断。
                try
                {
                    bool unboundLine = false;
                    if (pl.Relics != null)
                    {
                        foreach (var rl in pl.Relics) if (rl is UnboundHeart) { unboundLine = true; break; }
                    }
                    if (unboundLine)
                    {
                        float t = (float)Godot.Time.GetTicksMsec() / 1000f;
                        if (t - _lastThoughtAt > 12f || string.IsNullOrEmpty(_thought))
                        {
                            _lastThoughtAt = t;
                            string[] thoughts = { "「这条路闻起来更香。」", "「左边那个，能吃。」", "「别拦我。」", "「还有一个胃是空的。」" };
                            _thought = thoughts[_autoRngThought.Next(thoughts.Length)];
                        }
                        if (!string.IsNullOrEmpty(_thought)) _statLabel.Text += "\n她的想法：" + _thought;
                    }
                }
                catch { }
            }
            catch { }
        }

        // ================= 收获·大招演出 =================
        static CanvasLayer _fxLayer;
        static ColorRect _flashRect;

        static void EnsureFx()
        {
            if (_fxLayer != null && GodotObject.IsInstanceValid(_fxLayer)) return;
            try
            {
                var tree = Engine.GetMainLoop() as SceneTree;
                if (tree == null) return;
                _fxLayer = new CanvasLayer();
                _fxLayer.Name = "ZhijiFxLayer";
                _fxLayer.Layer = 95;
                tree.Root.AddChild(_fxLayer);
                _flashRect = new ColorRect();
                _flashRect.Color = new Color(1f, 1f, 1f, 0f);
                _flashRect.MouseFilter = Control.MouseFilterEnum.Ignore;
                _flashRect.SetAnchorsPreset(Control.LayoutPreset.FullRect);
                _fxLayer.AddChild(_flashRect);
            }
            catch (Exception e) { ZLog.W("fx init fail " + e.Message); }
        }

        /// 取敌人在屏幕上的归一化位置（0~1），用于镜头对焦
        public static Vector2 CreatureNorm(MegaCrit.Sts2.Core.Entities.Creatures.Creature c)
        {
            try
            {
                var room = MegaCrit.Sts2.Core.Nodes.Rooms.NCombatRoom.Instance;
                var tree = Engine.GetMainLoop() as SceneTree;
                if (room == null || tree == null || c == null) return new Vector2(0.7f, 0.5f);
                var nc = room.GetCreatureNode(c);
                if (nc == null) return new Vector2(0.7f, 0.5f);
                var vp = tree.Root.GetVisibleRect().Size;
                var p = nc.GetGlobalTransformWithCanvas().Origin;
                return new Vector2(Mathf.Clamp(p.X / vp.X, 0.05f, 0.95f), Mathf.Clamp(p.Y / vp.Y, 0.05f, 0.95f));
            }
            catch { return new Vector2(0.7f, 0.5f); }
        }

        static void Flash(float peak, float up, float down)
        {
            try
            {
                if (MotionSkipFlash(ZhijiPrefs.MotionMode)) return;   // 3.3.94：精简/关闭跳过闪白
                EnsureFx();
                if (_flashRect == null) return;
                var tree = Engine.GetMainLoop() as SceneTree;
                if (tree == null) return;
                _flashRect.Color = new Color(1f, 1f, 1f, 0f);
                var t1 = tree.CreateTimer(up);
                t1.Timeout += () =>
                {
                    try
                    {
                        if (_flashRect != null && GodotObject.IsInstanceValid(_flashRect)) _flashRect.Color = new Color(1f, 1f, 1f, peak);
                        var t2 = tree.CreateTimer(down);
                        t2.Timeout += () => { try { if (_flashRect != null && GodotObject.IsInstanceValid(_flashRect)) _flashRect.Color = new Color(1f, 1f, 1f, 0f); } catch { } };
                    }
                    catch { }
                };
            }
            catch { }
        }

        /// 一道斜向斩击光带
        static void SlashBand(Vector2 norm, float angleDeg, float len, float thick, Color col, float dur)
        {
            try
            {
                EnsureFx();
                var tree = Engine.GetMainLoop() as SceneTree;
                if (tree == null || _fxLayer == null) return;
                var vp = tree.Root.GetVisibleRect().Size;
                var band = new ColorRect();
                band.Color = col;
                band.MouseFilter = Control.MouseFilterEnum.Ignore;
                band.PivotOffset = new Vector2(0.5f, 0.5f);
                band.Size = new Vector2(vp.X * len, thick);
                band.Position = new Vector2(norm.X * vp.X - band.Size.X * 0.5f, norm.Y * vp.Y - thick * 0.5f);
                band.RotationDegrees = angleDeg;
                band.Scale = new Vector2(0.15f, 1f);
                band.Modulate = new Color(1, 1, 1, 0f);
                _fxLayer.AddChild(band);
                int steps = 6; float step = dur / steps;
                int i = 0;
                void Tick()
                {
                    try
                    {
                        if (band == null || !GodotObject.IsInstanceValid(band)) return;
                        i++;
                        float p = (float)i / steps;
                        band.Scale = new Vector2(0.15f + 1.1f * p, 1f - 0.6f * p);
                        band.Modulate = new Color(1, 1, 1, p < 0.45f ? p / 0.45f : Math.Max(0f, 1f - (p - 0.45f) / 0.55f));
                        if (p >= 1f) { try { band.QueueFree(); } catch { } return; }
                        var t = tree.CreateTimer(step);
                        t.Timeout += Tick;
                    }
                    catch { }
                }
                var t0 = tree.CreateTimer(step);
                t0.Timeout += Tick;
            }
            catch { }
        }

        static readonly List<CanvasItem> _hiddenPlayCards = new List<CanvasItem>();

        static void HidePlayedCardsWalk(Node n, bool inHand, int depth)
        {
            if (n == null || depth > 8) return;
            string tn = n.GetType().Name;
            bool nowInHand = inHand || tn == "NPlayerHand";
            if (!nowInHand && tn == "NCard")
            {
                var ci = n as CanvasItem;
                if (ci != null && ci.Visible) { ci.Visible = false; _hiddenPlayCards.Add(ci); }
            }
            // 3.3.74（O-55）：零分配遍历（同 ScanUiLayers）
            try
            {
                int cc = n.GetChildCount();
                for (int i = 0; i < cc; i++)
                {
                    var c = n.GetChild(i);
                    if (c != null) HidePlayedCardsWalk(c, nowInHand, depth + 1);
                }
            }
            catch { }
        }

        /// 演出期间把"正在打出的卡"隐藏掉，避免挡住目标
        public static void HidePlayedCards()
        {
            try
            {
                _hiddenPlayCards.Clear();
                var room = MegaCrit.Sts2.Core.Nodes.Rooms.NCombatRoom.Instance;
                if (room == null) return;
                HidePlayedCardsWalk(room, false, 0);
                if (_hiddenPlayCards.Count > 0) ZLog.W("hid played cards=" + _hiddenPlayCards.Count);
            }
            catch (Exception e) { ZLog.W("hide played cards fail " + e.Message); }
        }

        public static void RestorePlayedCards()
        {
            try
            {
                foreach (var ci in _hiddenPlayCards)
                    if (ci != null && GodotObject.IsInstanceValid(ci)) ci.Visible = true;
                _hiddenPlayCards.Clear();
            }
            catch { }
        }

        public static void HarvestStart(MegaCrit.Sts2.Core.Entities.Creatures.Creature target)
        {
            try
            {
                // 3.3.94：角色动态——精简=跳过镜头推拉/暗角/藏手牌（斩击仍保留）；关闭=整段分镜跳过。
                int motion = ZhijiPrefs.MotionMode;
                if (motion >= 2) { ZLog.W("harvest cine skipped motion=off"); return; }
                if (motion == 1) { ZLog.W("harvest cine reduced motion=reduced (no zoom/vignette/hide cards)"); return; }
                EnsureFx();
                HidePlayedCards();
                var n = CreatureNorm(target);
                // 3.3.107（P2 #6）：推镜到 1.9 后保持（hold=true），直到 HarvestEnd 才收镜；
                // 旧行为在 0.45s tween 结束时就 StopScreenZoom 隐藏 zoom 层（中段斩击无缩放/红光）。
                PlayScreenZoomXY(1.0f, 1.9f, 0.5f, 0.55f, n.X, n.Y, 0.45f, 0.02f, 0.98f, true);
                SetZoomPulse(0.5f);
                SetZoomVignette(0.55f);
                ZLog.W("harvest cine start focus=" + n.X.ToString("0.00") + "," + n.Y.ToString("0.00"));
            }
            catch (Exception e) { ZLog.W("harvest start fail " + e.Message); }
        }

        public static void HarvestHit(int idx, MegaCrit.Sts2.Core.Entities.Creatures.Creature target)
        {
            try
            {
                int motion = ZhijiPrefs.MotionMode;
                if (motion >= 2) return;
                var n = CreatureNorm(target);
                float ang = -60f + (idx % 4) * 40f;
                // 外层红光 + 内层白色刀光，形成"斩击"层次
                SlashBand(n, ang, 1.6f, 46f, new Color(0.95f, 0.08f, 0.08f, 0.75f), 0.22f);
                SlashBand(n, ang, 1.6f, 14f, new Color(1f, 0.97f, 0.97f, 1f), 0.20f);
                SlashBand(n, ang + 62f, 1.4f, 34f, new Color(0.9f, 0.1f, 0.1f, 0.65f), 0.24f);
                SlashBand(n, ang + 62f, 1.4f, 10f, new Color(1f, 1f, 1f, 1f), 0.22f);
                if (motion == 1) { ZLog.W("harvest hit fx reduced " + idx + " at " + n.X.ToString("0.00") + "," + n.Y.ToString("0.00")); return; }
                // 3.3.99（A-P1 #8）：均形态收获 4 轮 × 多敌时 idx 可到 15（旧 3 轮也已能到 11），
                // 原式 `0.75 - 0.1*idx` 会变负；shader 的 pulse 是 mix 系数，负值会反向推色。
                // 钳到 0：多段连击后段不再溢色/发暗，不影响 1~5 段的既有观感。
                SetZoomPulse(Math.Max(0f, 0.75f - idx * 0.1f));
                var game = MegaCrit.Sts2.Core.Nodes.NGame.Instance;
                if (game != null)
                {
                    try
                    {
                        game.ScreenShake(
                            idx % 2 == 0 ? MegaCrit.Sts2.Core.Nodes.Vfx.Utilities.ShakeStrength.Medium : MegaCrit.Sts2.Core.Nodes.Vfx.Utilities.ShakeStrength.Weak,
                            MegaCrit.Sts2.Core.Nodes.Vfx.Utilities.ShakeDuration.Short);
                    }
                    catch { }
                }
                Flash(0.28f, 0.02f, 0.12f);
                ZLog.W("harvest hit fx " + idx + " at " + n.X.ToString("0.00") + "," + n.Y.ToString("0.00"));
            }
            catch (Exception e) { ZLog.W("harvest hit fail " + e.Message); }
        }

        public static void HarvestEnd()
        {
            try
            {
                int motion = ZhijiPrefs.MotionMode;
                RestorePlayedCards();
                if (motion >= 2) { ZLog.W("harvest cine end skipped motion=off"); return; }
                if (motion == 1)
                {
                    SetZoomPulse(0f);
                    SetZoomVignette(0f);
                    ZLog.W("harvest cine end reduced motion=reduced");
                    return;
                }
                // 3.3.107（P2 #6）：从当前 zoom/focus 平滑收回 1.0/屏幕中心（旧代码从固定 1.9 + 固定
                // 中心的 _fx0/_f0 起步：推镜未完成时开场跳变，且焦点在收镜瞬间从目标跳回中心）。
                PlayScreenZoomXY(_zCur, 1.0f, _fxCur, _fyCur, 0.5f, 0.55f, 0.40f, 0.02f, 0.98f);
                SetZoomPulse(0f);
                SetZoomVignette(0f);
                Flash(0.5f, 0.03f, 0.35f);
                var game = MegaCrit.Sts2.Core.Nodes.NGame.Instance;
                if (game != null)
                {
                    try { game.ScreenShake(MegaCrit.Sts2.Core.Nodes.Vfx.Utilities.ShakeStrength.Strong, MegaCrit.Sts2.Core.Nodes.Vfx.Utilities.ShakeDuration.Short); } catch { }
                }
                ZLog.W("harvest cine end");
            }
            catch (Exception e) { ZLog.W("harvest end fail " + e.Message); }
        }

        static bool _overlayWanted;

        /// 打开抽牌/弃牌/消耗堆界面时，把自己的立绘藏起来，避免盖住 UI
        public static void SyncOverlayForUI()
        {
            try
            {
                if (_overlay == null || !GodotObject.IsInstanceValid(_overlay)) return;
                bool pile = (CurrentUiLayers() & UiLayerFlags.Pile) != 0;
                if (pile)
                {
                    if (_overlay.Visible) { _overlay.Visible = false; ZLog.W("overlay hidden (pile screen)"); }
                }
                else if (_overlayWanted && !_overlay.Visible)
                {
                    _overlay.Visible = true;
                    ZLog.W("overlay restored (pile screen closed)");
                }
            }
            catch { }
        }

        // 3.3.52（W4/W5）：战斗结算/死亡后抑制「按房间自动重画立绘」，直到房间切换。
        // 否则 debug pump 每 0.25s 会把刚隐藏的立绘又弹回奖励页/死亡页。
        static bool _overlaySuppressed;
        public static void SuppressOverlay(string why)
        {
            if (!_overlaySuppressed) ZLog.W("overlay suppressed (" + why + ")");
            _overlaySuppressed = true;
            HideOverlay();
        }

        // 3.3.52（W4）：按「当前房间类型」决定立绘显隐。
        // 由 debug pump（0.25s）每拍调用——这是模组里最可靠的主线程节拍，
        // 避免依赖 OverlayWatcher._Process（部分加载路径下不 tick）和只会在战斗期触发的 Powers.Sync。
        public static void SyncOverlayForRoom()
        {
            try
            {
                var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                var rs = rm != null ? rm.DebugOnlyGetState() : null;
                // 3.3.113（P1）：原版角色（非 ZHIJI）不得显示吱咿立绘替身；每拍先按角色门控。
                var player0 = rs != null && rs.Players != null && rs.Players.Count > 0 ? rs.Players[0] : null;
                if (player0 != null && !IsZhijiPlayer(player0))
                {
                    if (_overlayWanted) HideOverlay();
                    return;
                }
                var room = rs != null ? rs.CurrentRoom : null;
                string rt;
                try { rt = room != null ? room.RoomType.ToString() : "<none>"; }
                catch (Exception eRT) { rt = "<ERR:" + eRT.GetBaseException().GetType().Name + ":" + eRT.GetBaseException().Message + ">"; }
                if (rt != _lastRoomType) { _lastRoomType = rt; _overlaySuppressed = false; ZLog.W("room type -> '" + rt + "'"); }
                // 3.3.54：事件房不再显示覆盖层立绘（3.3.52 门控激活后，事件里没有玩家角色节点，
                // 立绘只能落在兜底位置，会突兀地插在事件画面里）。事件若本身有玩家角色，
                // 由 TryReplacePlayerCreature 的场景替身负责。
                bool showRoom = rt.Contains("Combat") || rt.Contains("Monster") || rt.Contains("Elite") || rt.Contains("Boss")
                    || rt.Contains("Shop") || rt.Contains("Merchant");
                // 3.3.59（R5-03）：读档会停在「奖励/地图」界面，此时 CurrentRoom 仍是 Monster，
                // 旧逻辑只认房间类型，会把覆盖层立绘重新弹到奖励页/地图上（读档复现）。
                // 地图、奖励、牌堆、选牌等全屏界面在最上层时不自动显示立绘。
                bool uiTop = false;
                try
                {
                    var msTop = MegaCrit.Sts2.Core.Nodes.Screens.Map.NMapScreen.Instance;
                    if (msTop != null && GodotObject.IsInstanceValid(msTop) && msTop.Visible) uiTop = true;
                    if (!uiTop && (CurrentUiLayers() & (UiLayerFlags.Pile | UiLayerFlags.Overlay)) != 0) uiTop = true;
                }
                catch { }
                if (showRoom && !uiTop)
                {
                    if (_overlaySuppressed) return;   // 战斗结算/死亡后不再自动重画（W5），直到换房间
                    bool need = !_overlayWanted || _overlay == null || !GodotObject.IsInstanceValid(_overlay) || !_overlay.Visible;
                    if (need) ShowOverlay(ZhijiStore.CurrentForm() == ZhijiForm.RedGod);
                }
                else if (_overlayWanted) { HideOverlay(); ZLog.W("overlay hidden (room=" + rt + ")"); }
            }
            catch (Exception e) { ZLog.W("room gating fail " + e.Message); }
        }

        // 3.3.53（W4）：立绘跟随引擎侧角色节点缩放。
        // PlaceOverlay 只在「显示那一刻」乘一次 node.Scale，之后 buff 改变缩放不会更新；
        // 这里每拍检查一次，变了就重算位置与缩放（只对可见立绘生效）。
        static float _syncNodeScale = -1f;
        public static void SyncOverlayScale()
        {
            try
            {
                if (_overlay == null || !GodotObject.IsInstanceValid(_overlay) || !_overlay.Visible) return;
                var cm = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                var st = cm != null ? cm.DebugOnlyGetState() : null;
                var pl = st != null && st.Players != null && st.Players.Count > 0 ? st.Players[0] : null;
                var nc = pl != null && pl.Creature != null ? pl.Creature.GetCreatureNode() : null;
                if (nc == null || !GodotObject.IsInstanceValid(nc)) { _syncNodeScale = -1f; return; }
                float ns = nc.Scale.X;
                if (ns <= 0.05f || ns >= 3f) return;
                if (System.Math.Abs(ns - _syncNodeScale) < 0.005f) return;
                _syncNodeScale = ns;
                var tree = Engine.GetMainLoop() as SceneTree;
                if (tree == null) return;
                PlaceOverlay(tree.Root.GetVisibleRect().Size, _red);
                ZLog.W("overlay scale follow node=" + ns.ToString("0.00") + " scale=" + _overlay.Scale.X.ToString("0.00"));
            }
            catch { }
        }

        static CanvasLayer _layer;
        static AnimatedSprite2D _overlay;
        static Vector2 _overlayBase;
        static float _overlaySc = 1f;

        // 站位：与战斗里的玩家位置对齐（左侧、脚踩地面，血条在其正下方）
        static void PlaceOverlay(Vector2 vp, bool red)
        {
            float frameH = 320f;
            float h = vp.Y * (red ? 0.42f : 0.22f);    // 屏幕高度占比（红神/失控放大，恢复变身后的压迫感）
            float sc = h / frameH;
            // 3.3.36（W4）：立绘跟随引擎侧角色节点的缩放（缩小类 buff 才会真的把立绘缩小）
            try
            {
                var cmS2 = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                var stS2 = cmS2 != null ? cmS2.DebugOnlyGetState() : null;
                var plS2 = stS2 != null && stS2.Players != null && stS2.Players.Count > 0 ? stS2.Players[0] : null;
                var ncS2 = plS2 != null && plS2.Creature != null ? plS2.Creature.GetCreatureNode() : null;
                if (ncS2 != null && GodotObject.IsInstanceValid(ncS2))
                {
                    float ns = ncS2.Scale.X;
                    if (ns > 0.05f && ns < 3f) { sc *= ns; _syncNodeScale = ns; }   // 3.3.53：记下已应用值，避免 pump 重复重排
                }
            }
            catch { }
            _overlay.Centered = true;
            _overlay.FlipH = red;                       // 红神原图朝左，翻转后朝右
            _overlay.Scale = new Vector2(sc, sc);
            float groundY = vp.Y * 0.63f;               // 脚底（地板线，血条上方）
            float centerX = vp.X * 0.195f;              // 玩家站位（兜底）
            // 优先用玩家的 creature 节点位置，保证立绘正好在血条上方
            try
            {
                var cmO = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                var stO = cmO != null ? cmO.DebugOnlyGetState() : null;
                var plO = stO != null && stO.Players != null && stO.Players.Count > 0 ? stO.Players[0] : null;
                var ncO = plO != null && plO.Creature != null ? plO.Creature.GetCreatureNode() : null;
                if (ncO != null && GodotObject.IsInstanceValid(ncO))
                {
                    var gp = ncO.GetGlobalTransformWithCanvas().Origin;
                    if (gp.X > 1 && gp.Y > 1) { centerX = gp.X; groundY = gp.Y; }
                }
            }
            catch { }
            _overlay.Position = new Vector2(centerX, groundY - h * 0.5f);
            _overlayBase = _overlay.Position;
            _overlaySc = sc;
        }

        // ===== 死亡贴图（3.3.3）=====
        // 玩家死亡后不再显示原版角色立绘（观感割裂），改为「肉堆 + 红冠」：
        // 常态 art/death_kid.png，红神 art/death_red.png。
        static Sprite2D _deathSprite;
        static bool _deathWanted;

        public static bool DeathSpriteVisible()
        {
            try { return _deathSprite != null && GodotObject.IsInstanceValid(_deathSprite) && _deathSprite.Visible; }
            catch { return false; }
        }

        static void EnsureSpriteLayer()
        {
            try
            {
                var tree = Engine.GetMainLoop() as SceneTree;
                if (tree == null) return;
                if (_layer != null && GodotObject.IsInstanceValid(_layer)) return;
                var watcher = new OverlayWatcher();
                watcher.Name = "ZhijiOverlayWatcher";
                tree.Root.AddChild(watcher);
                _layer = new CanvasLayer();
                _layer.Name = "ZhijiSpriteLayer";
                _layer.Layer = 1;
                tree.Root.AddChild(_layer);
            }
            catch { }
        }

        // 结算/战败界面是否已经出现（RunManager 标记 + 顶层 overlay 类型）
        static bool GameOverUp()
        {
            try
            {
                var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                if (rm != null && rm.IsGameOver) return true;
            }
            catch { }
            try
            {
                var st = MegaCrit.Sts2.Core.Nodes.Screens.Overlays.NOverlayStack.Instance;
                if (st != null && GodotObject.IsInstanceValid(st))
                {
                    var peek = st.Peek();
                    if (peek != null && peek.GetType().Name.Contains("GameOver")) return true;
                }
            }
            catch { }
            return false;
        }

        // 结算界面出现：mod 自绘层全部收起（死亡贴图保留，作为战败背景）
        public static void HideAllSelfDrawn(string why)
        {
            try
            {
                // 3.3.102（第五波 P2 #4）：GameOver 界面压入后持续压住自绘层，直到下一场战斗
                // ShowOverlay 重新放行；否则 SyncUiOcclusion 会把已迁到 _ostyLayer 的血肉/立绘再显示。
                _selfDrawnHidden = true;
                HideOverlay();
                Godot.CanvasLayer[] layers = { _statLayer, _fxLayer, _zoomLayer };
                int n = 0;
                foreach (var cl in layers)
                {
                    if (cl == null || !GodotObject.IsInstanceValid(cl)) continue;
                    if (!cl.Visible) continue;
                    cl.Visible = false;
                    n++;
                }
                if (_ostyLayer != null && GodotObject.IsInstanceValid(_ostyLayer))
                {
                    if (_ostyLayer.Visible) { _ostyLayer.Visible = false; n++; }
                    try { if (_ostySkin != null && GodotObject.IsInstanceValid(_ostySkin)) _ostySkin.Visible = false; } catch { }
                    try { if (_ostyBg != null && GodotObject.IsInstanceValid(_ostyBg)) _ostyBg.Visible = false; } catch { }
                    try { if (_ostyFill != null && GodotObject.IsInstanceValid(_ostyFill)) _ostyFill.Visible = false; } catch { }
                    try { if (_ostyHp != null && GodotObject.IsInstanceValid(_ostyHp)) _ostyHp.Visible = false; } catch { }
                }
                ZLog.W("self-drawn hidden (" + why + ") n=" + n);
            }
            catch (Exception e) { ZLog.W("hide self-drawn fail " + e.Message); }
        }

        public static void ShowDeathSprite(bool red)
        {
            try
            {
                _overlaySuppressed = true;      // 死亡贴图期间不许 pump 把立绘弹回来
                EnsureSpriteLayer();
                var tree = Engine.GetMainLoop() as SceneTree;
                if (tree == null || _layer == null || !GodotObject.IsInstanceValid(_layer)) return;
                var tex = Art.Get(red ? "death_red" : "death_kid");
                if (tex == null) { ZLog.W("death art missing red=" + red); return; }
                if (_deathSprite == null || !GodotObject.IsInstanceValid(_deathSprite))
                {
                    _deathSprite = new Sprite2D();
                    _deathSprite.Name = "ZhijiDeath";
                    _layer.AddChild(_deathSprite);
                }
                _deathSprite.Texture = tex;
                _deathSprite.Centered = true;
                _deathSprite.FlipH = false;
                var vp = tree.Root.GetVisibleRect().Size;
                float h = vp.Y * (red ? 0.135f : 0.125f);
                float sc = h / System.Math.Max(1f, tex.GetHeight());
                _deathSprite.Scale = new Vector2(sc, sc);
                float groundY = vp.Y * 0.63f;
                float centerX = vp.X * 0.195f;
                try
                {
                    var cmO = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                    var stO = cmO != null ? cmO.DebugOnlyGetState() : null;
                    var plO = stO != null && stO.Players != null && stO.Players.Count > 0 ? stO.Players[0] : null;
                    var ncO = plO != null && plO.Creature != null ? plO.Creature.GetCreatureNode() : null;
                    if (ncO != null && GodotObject.IsInstanceValid(ncO))
                    {
                        var gp = ncO.GetGlobalTransformWithCanvas().Origin;
                        if (gp.X > 1 && gp.Y > 1) { centerX = gp.X; groundY = gp.Y; }
                    }
                }
                catch { }
                _deathSprite.Position = new Vector2(centerX, groundY - h * 0.5f);
                _deathSprite.ZIndex = 6;
                _deathSprite.Visible = true;
                _deathWanted = true;
                ZLog.W("death sprite " + (red ? "red" : "kid") + " h=" + h.ToString("0") + " pos="
                    + centerX.ToString("0") + "," + (_deathSprite.Position.Y).ToString("0"));
            }
            catch (Exception e) { ZLog.W("death sprite fail " + e.Message); }
        }

        public static void HideDeathSprite(string why)
        {
            try
            {
                _deathWanted = false;
                bool was = _deathSprite != null && GodotObject.IsInstanceValid(_deathSprite) && _deathSprite.Visible;
                if (_deathSprite != null && GodotObject.IsInstanceValid(_deathSprite)) _deathSprite.Visible = false;
                if (was && !string.IsNullOrEmpty(why)) ZLog.W("death sprite hidden (" + why + ")");
            }
            catch { }
        }

        public static void Warmup()
        {
            try
            {
                foreach (var p in new[] { "kid_idle","kid_attack","kid_skill1","kid_defend","kid_hit","kid_dodge",
                                          "red_idle","red_attack","red_defend","red_hit","red_dodge",
                                          "unbound_idle","unbound_attack","unbound_defend","unbound_hit","unbound_dodge" })
                {
                    try { var f = Frames(p); if (f != null) { var _ = f.GetFrameCount("default"); } } catch { }
                }
                ZLog.W("overlay warmup done");
            }
            catch { }
        }

        static readonly string[] BlockingUiTypes = {
            "NCardPileScreen","NCardsViewScreen","NDeckViewScreen","NSimpleCardsViewScreen",
            "NChooseACardSelectionScreen","NCardRewardSelectionScreen","NDeckCardSelectScreen",
            "NDeckUpgradeSelectScreen","NDeckTransformSelectScreen","NDeckEnchantSelectScreen",
            "NInspectCardScreen","NRewardsScreen","NCardGridSelectionScreen","NChooseARelicSelection",
            // 3.3.106（第六波 P2 #1，v3-16）：战斗内遗物详情也是前台遮挡 UI。_ostyLayer 挂在 NGame
            // 默认画布（高于 NOverlayStack），不列入遮挡就会压住详情文字；加入后 SyncUiOcclusion
            // 在 150ms 内隐藏 _ostyLayer，UpdateOstySkin 的重显分支也按 RelicInspect 跳过。
            "NInspectRelicScreen","NPauseMenu"
        };

        static bool FindVisibleUi(Godot.Node n, int depth)
        {
            if (n == null || depth > 12) return false;
            var tn = n.GetType().Name;
            if (n is Godot.CanvasItem ci)
            {
                if (!ci.Visible) return false;      // 父节点不渲染，子树也看不到 → 直接剪枝
                // 3.3.83：地图打开时被压在下面的奖励页不算遮挡。
                if (tn == "NRewardsScreen" && MapScreenVisible()) return false;
                foreach (var t in BlockingUiTypes) if (tn == t) return true;
            }
            // 3.3.74（O-55）：零分配遍历（同 ScanUiLayers）
            try
            {
                int cc = n.GetChildCount();
                for (int i = 0; i < cc; i++)
                {
                    var cn = n.GetChild(i);
                    if (cn != null && FindVisibleUi(cn, depth + 1)) return true;
                }
            }
            catch { }
            return false;
        }

        static long _lastCardRefresh;
        static int _lastSig;
        static bool _refreshDbg;
        static string _lastRoomType;
        public static void RefreshHandValues()
        {
            try
            {
                if (!_refreshDbg) { _refreshDbg = true; ZLog.W("refresh tick alive"); }
                long now = System.Environment.TickCount64;
                if (now - _lastCardRefresh < 300) return;
                _lastCardRefresh = now;
                var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                var rs = rm != null ? rm.DebugOnlyGetState() : null;
                var pl = rs != null && rs.Players != null && rs.Players.Count > 0 ? rs.Players[0] : null;
                if (pl == null) return;
                var st = ZhijiStore.Of(pl);
                // 3.3.63（W5）：立绘门控已由 debug pump 每 0.25s 调用 SyncOverlayForRoom() 驱动
                // （StartAutoTestWatcher 起始终装载）；OverlayWatcher._Process 每帧经 300ms 节流再调一次
                // 会重复遍历场景树，故这里不再重复调用。
                int sig = st.Pulse * 31 + st.Hunger * 13 + st.Feast * 17 + st.Stand * 7 + st.Craving * 3;
                if (sig == _lastSig) return;
                _lastSig = sig;
                var handNode = MegaCrit.Sts2.Core.Nodes.Combat.NPlayerHand.Instance;
                if (handNode != null)
                {
                    var hand = MegaCrit.Sts2.Core.Entities.Cards.CardPile.Get(MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand, pl);
                    int n = 0;
                    if (hand != null && hand.Cards != null)
                        foreach (var c in hand.Cards)
                        {
                            if (c == null) continue;
                            try { var node = handNode.GetCard(c); if (node != null && GodotObject.IsInstanceValid(node)) { node.UpdateVisuals(MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand, MegaCrit.Sts2.Core.Entities.Cards.CardPreviewMode.None); n++; } } catch { }
                        }
                    if (n > 0) ZLog.W("hand refresh cards=" + n + " sig=" + sig);
                }
                
            }
            catch { }
        }

        public static long OcclusionIntervalMs = 150;   // 调试可设为 0 测原始开销
        static long _lastOcclusion;
        public static void SyncUiOcclusion()
        {
            try
            {
                // 每帧调用太浪费：150ms 一次足够（界面开合不会更快）
                long nowO = System.Environment.TickCount64;
                if (OcclusionIntervalMs > 0 && nowO - _lastOcclusion < OcclusionIntervalMs) return;
                _lastOcclusion = nowO;
                var tree = Engine.GetMainLoop() as SceneTree;
                if (tree == null) return;
                bool blocked = FindVisibleUi(tree.Root, 0);
                // 3.3.106（v3-16 实测恢复）：SyncUiOcclusion 现在由 0.25s debug pump 可靠驱动；结算/战败页
                // 不在 BlockingUiTypes 里，必须同时尊重 HideAllSelfDrawn 的 _selfDrawnHidden，否则会把
                // 刚隐藏的 _statLayer（及旧 _layer）重新显示，O-71/结算隐藏回归。
                if (_layer != null && GodotObject.IsInstanceValid(_layer)) _layer.Visible = !blocked && !_selfDrawnHidden;
                if (_statLayer != null && GodotObject.IsInstanceValid(_statLayer)) _statLayer.Visible = !blocked && !_selfDrawnHidden;
                if (_ostyLayer != null && GodotObject.IsInstanceValid(_ostyLayer)) _ostyLayer.Visible = !blocked && !_selfDrawnHidden;
            }
            catch { }
        }

        public static void EnsureWatcher()
        {
            try
            {
                var tree = Engine.GetMainLoop() as SceneTree;
                if (tree == null || tree.Root == null) return;
                if (tree.Root.GetNodeOrNull("ZhijiOverlayWatcher") != null) return;
                var watcher = new OverlayWatcher();
                watcher.Name = "ZhijiOverlayWatcher";
                tree.Root.CallDeferred(Godot.Node.MethodName.AddChild, watcher);
                ZLog.W("overlay watcher queued");
            }
            catch (Exception e) { ZLog.W("ensure watcher fail " + e.Message); }
        }

        public static void ShowOverlay(bool red)
        {
            try
            {
                // 3.3.113（P1）：所有 ShowOverlay 入口统一按当前角色门控（非 ZHIJI 不创建/不显示替身）。
                var rmP = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
                var rsP = rmP != null ? rmP.DebugOnlyGetState() : null;
                var plP = rsP != null && rsP.Players != null && rsP.Players.Count > 0 ? rsP.Players[0] : null;
                if (plP != null && !IsZhijiPlayer(plP))
                {
                    if (_overlayWanted) HideOverlay();
                    return;
                }
                var tree = Engine.GetMainLoop() as SceneTree;
                if (tree == null) return;
                if (_layer == null || !GodotObject.IsInstanceValid(_layer))
                {
                    var watcher = new OverlayWatcher();
                    watcher.Name = "ZhijiOverlayWatcher";
                    tree.Root.AddChild(watcher);
                    _layer = new CanvasLayer();
                    _layer.Name = "ZhijiSpriteLayer";
                    _layer.Layer = 1;
                    tree.Root.AddChild(_layer);
                }
                // 结算/战败界面期间不允许再弹出立绘（否则会盖住分数面板）
                if (GameOverUp()) { ZLog.W("overlay skipped (game over screen up)"); return; }
                // 3.3.102（第五波 P2 #4）：新战斗/新一局重新放行自绘层（HideAllSelfDrawn 的抑制解除）。
                _selfDrawnHidden = false;
                _red = red;                                  // ← 每次显示都按真实形态重置，避免沿用上一局的标记
                if (_deathWanted || DeathSpriteVisible()) HideDeathSprite("overlay shown");
                if (_overlay == null || !GodotObject.IsInstanceValid(_overlay))
                {
                    _overlay = new AnimatedSprite2D();
                    _overlay.Name = "ZhijiOverlay";
                    // 3.3.100（O-71 扩展）：玩家自绘立绘同样挂到 NGame 默认画布（HoverTipsContainer 之前），
                    // 否则它和旧 osty 一样会盖住提示框（红神大立绘 + 悬停左侧卡牌时 QA/本轮截图可见）。
                    AddOstyChild(_overlay);
                }
                var vp = tree.Root.GetVisibleRect().Size;
                var frames = Frames(red ? RedP("idle") : KidPrefix("kid_idle"));
                if (frames == null || frames.GetFrameCount("default") == 0) { ZLog.W("overlay: no frames"); return; }
                _overlay.SpriteFrames = frames;
                PlaceOverlay(vp, red);
                // 同一默认画布内 z_index 高于 HoverTipsContainer(0) 会把提示框重新压下去；保持 0。
                _overlay.ZIndex = 0;
                _overlay.Visible = true;
                _overlayWanted = true;
                _overlay.Play("default");
                ApplyIdleMotion(_overlay);
                ZLog.W("overlay shown red=" + red + " vp=" + vp.X + "x" + vp.Y + " scale=" + _overlay.Scale.X.ToString("0.00") + " pos=" + _overlay.Position.X.ToString("0") + "," + _overlay.Position.Y.ToString("0"));
            }
            catch (Exception e) { ZLog.W("overlay fail " + e.Message); }
        }

        static readonly List<CanvasItem> HiddenCreature = new List<CanvasItem>();

        // 3.3.113（P1）：原版角色与吱咿自绘立绘/隐藏原版 Spine 共用同一角色门控。
        static bool IsZhijiPlayer(MegaCrit.Sts2.Core.Entities.Players.Player player)
        {
            try { return player != null && player.Character != null && player.Character.Id.Entry == "ZHIJI"; }
            catch { return false; }
        }

        static void HideSpineRecursive(Node n, int depth)
        {
            if (n == null || depth > 4) return;
            try
            {
                foreach (var c in n.GetChildren())
                {
                    var cn = c as Node;
                    if (cn == null) continue;
                    string nm = cn.Name.ToString();
                    string tn = cn.GetType().Name;
                    if (nm.Contains("Visuals") || nm.Contains("Spine") || tn.Contains("Spine"))
                    {
                        var ci = cn as CanvasItem;
                        if (ci != null && ci.Visible) { ci.Visible = false; HiddenCreature.Add(ci); }
                    }
                    HideSpineRecursive(cn, depth + 1);
                }
            }
            catch { }
        }

        public static void HidePlayerCreature(MegaCrit.Sts2.Core.Entities.Players.Player player)
        {
            try
            {
                if (player == null || player.Creature == null) return;
                if (!IsZhijiPlayer(player)) return;
                var node = player.Creature.GetCreatureNode();
                if (node == null) { ZLog.W("no creature node yet"); return; }
                HideSpineRecursive(node, 0);
                try
                {
                    var ostyC = player.Osty;
                    if (ostyC != null)
                    {
                        var on = ostyC.GetCreatureNode();
                        if (on != null && GodotObject.IsInstanceValid(on)) { on.Visible = false; on.Modulate = new Color(1f, 1f, 1f, 0f); }
                    }
                }
                catch { }
                ZLog.W("hid player spine nodes=" + HiddenCreature.Count);
            }
            catch (Exception e) { ZLog.W("hide player fail " + e.Message); }
        }

        /// 清理已经死亡的敌人节点（直接 LoseHpInternal 打死时引擎不会自动移除尸体）

        // ===== 屏幕实时放大（Godot 4 hint_screen_texture）=====
        static CanvasLayer _zoomLayer;
        static ColorRect _zoomRect;
        static ShaderMaterial _zoomMat;
        static Timer _zoomTimer;
        static float _zDur, _zT;
        static float _z0, _z1;          // zoom 起止
        static ulong _animStartMs;      // 演出起始时间（按真实时间推进，低帧率不拖慢）
        static float _f0, _f1;          // focus 起止（旧 API，仅 Y）
        static float _fx0 = 0.5f, _fx1 = 0.5f;   // focus X 起止
        static float _bt, _bb;          // 横带上下边界（0~1）
        static bool _zActive;
        static bool _zHold;                     // 3.3.107：tween 完成后保持 zoom/pulse/vignette（Harvest 中段）
        static float _zCur = 1f, _fxCur = 0.5f, _fyCur = 0.55f;   // 当前 zoom/focus（HarvestEnd 从此处平滑收回）

        const string ZoomShader = @"
shader_type canvas_item;
uniform sampler2D screen_tex : hint_screen_texture, filter_linear;
uniform float zoom = 1.0;
uniform float focus_x = 0.5;
uniform float focus_y = 0.5;
uniform float band_top = 0.0;
uniform float band_bottom = 1.0;
uniform float alpha = 1.0;
uniform float vignette = 0.0;     // 暗角强度
uniform float pulse = 0.0;        // 红光脉冲
void fragment() {
    vec2 uv = SCREEN_UV;
    if (uv.y < band_top || uv.y > band_bottom) { COLOR = vec4(0.0); }
    else {
        vec2 c = vec2(focus_x, focus_y);
        vec2 z = (uv - c) / max(zoom, 1.0) + vec2(0.5, 0.5);   // 把焦点拉到屏幕中心
        vec3 col = texture(screen_tex, z).rgb;
        // 暗角
        float d = distance(uv, vec2(0.5, (band_top + band_bottom) * 0.5)) / 0.75;
        col *= mix(1.0, smoothstep(1.15, 0.25, d), vignette);
        // 红光脉冲（边缘更强）
        col = mix(col, vec3(0.75, 0.05, 0.05), pulse * smoothstep(0.35, 1.05, d));
        // 横带上下缘的暗影
        float edge = min(uv.y - band_top, band_bottom - uv.y);
        col *= mix(0.45, 1.0, smoothstep(0.0, 0.06, edge));
        COLOR = vec4(col, alpha);
    }
}
";

        public static void EnsureScreenZoom()
        {
            if (_zoomLayer != null) return;
            try
            {
                var tree = Engine.GetMainLoop() as SceneTree;
                if (tree == null) return;
                var sh = new Shader();
                sh.Code = ZoomShader;
                _zoomMat = new ShaderMaterial();
                _zoomMat.Shader = sh;
                _zoomLayer = new CanvasLayer();
                _zoomLayer.Layer = 92;
                // 必须先拷贝屏幕，否则采不到本帧内容
                var bb = new BackBufferCopy();
                bb.CopyMode = BackBufferCopy.CopyModeEnum.Viewport;
                _zoomLayer.AddChild(bb);
                _zoomRect = new ColorRect();
                _zoomRect.Color = new Color(1, 1, 1, 1);
                _zoomRect.Material = _zoomMat;
                _zoomRect.MouseFilter = Control.MouseFilterEnum.Ignore;
                _zoomRect.SetAnchorsPreset(Control.LayoutPreset.FullRect);
                _zoomRect.Visible = false;
                _zoomLayer.AddChild(_zoomRect);
                tree.Root.AddChild(_zoomLayer);
                _zoomTimer = new Timer();
                _zoomTimer.WaitTime = 1.0 / 60.0;
                _zoomTimer.Autostart = false;
                _zoomTimer.Timeout += OnZoomTick;
                _zoomLayer.AddChild(_zoomTimer);
                ZLog.W("screen zoom layer ready");
            }
            catch (Exception e) { ZLog.W("screen zoom init fail " + e.Message); }
        }

        /// 带 X 焦点的版本（瞄准目标用）
        public static void PlayScreenZoomXY(float z0, float z1, float fx0, float fy0, float fx1, float fy1, float dur, float bandTop = 0.05f, float bandBottom = 0.95f, bool hold = false)
        {
            try
            {
                EnsureScreenZoom();
                if (_zoomRect == null || _zoomMat == null) return;
                _z0 = z0; _z1 = z1;
                _fx0 = fx0; _fx1 = fx1; _f0 = fy0; _f1 = fy1;
                _zDur = Math.Max(0.05f, dur); _zT = 0f;
                _bt = bandTop; _bb = bandBottom;
                _zActive = true;
                _zHold = hold;
                _zoomRect.Visible = true;
                ApplyZoomXY(z0, fx0, fy0);
                if (_zoomTimer != null) _zoomTimer.Start();
                ZLog.W("zoom-xy " + z0 + "->" + z1 + " focus " + fx0 + "," + fy0 + " -> " + fx1 + "," + fy1 + " dur=" + dur + " hold=" + hold);
            }
            catch (Exception e) { ZLog.W("zoom-xy fail " + e.Message); }
        }

        static void ApplyZoomXY(float z, float fx, float fy)
        {
            _zCur = z; _fxCur = fx; _fyCur = fy;
            if (_zoomMat == null) return;
            _zoomMat.SetShaderParameter("zoom", z);
            _zoomMat.SetShaderParameter("focus_x", fx);
            _zoomMat.SetShaderParameter("focus_y", fy);
            _zoomMat.SetShaderParameter("band_top", _bt);
            _zoomMat.SetShaderParameter("band_bottom", _bb);
            _zoomMat.SetShaderParameter("alpha", 1.0f);
        }

        public static void SetZoomVignette(float v)
        {
            try { if (_zoomMat != null) _zoomMat.SetShaderParameter("vignette", v); } catch { }
        }

        /// 红光脉冲（0~1），收获出伤害时打一下
        public static void SetZoomPulse(float v)
        {
            try { if (_zoomMat != null) _zoomMat.SetShaderParameter("pulse", v); } catch { }
        }

        static void OnZoomTick()
        {
            try
            {
                if (!_zActive) { StopScreenZoom(); return; }
                _zT += 1f / 60f;
                float p = Math.Min(1f, _zT / _zDur);
                float e = p * p * (3f - 2f * p);
                ApplyZoomXY(_z0 + (_z1 - _z0) * e, _fx0 + (_fx1 - _fx0) * e, _f0 + (_f1 - _f0) * e);
                if (p >= 1f)
                {
                    _zActive = false;
                    // 3.3.107：hold=true 时停在终值（zoom 层保持可见、pulse/vignette 保留）；收镜由
                    // HarvestEnd 的另一次 PlayScreenZoomXY(hold=false) 完成。旧代码在 tween 结束时
                    // 直接 StopScreenZoom → 收镜 0.45s（P2 #6）。
                    if (_zHold)
                    {
                        if (_zoomTimer != null) _zoomTimer.Stop();
                        ZLog.W("zoom-xy held z=" + _zCur.ToString("0.00") + " fx=" + _fxCur.ToString("0.00")
                            + " fy=" + _fyCur.ToString("0.00"));
                    }
                    else StopScreenZoom();
                }
            }
            catch (Exception e) { ZLog.W("zoom tick fail " + e.Message); StopScreenZoom(); }
        }

        public static void StopScreenZoom()
        {
            _zActive = false;
            _zHold = false;
            try
            {
                if (_zoomTimer != null) _zoomTimer.Stop();
                if (_zoomRect != null)
                {
                    if (_zoomRect.Visible) ZLog.W("screen zoom stopped");
                    _zoomRect.Visible = false;
                }
            }
            catch { }
        }

        /// 刷新所有敌人的血条 UI（直接改 MaxHp 时血条不会自动更新）
        public static void RefreshEnemyHpBars()
        {
            try
            {
                var cm = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                var cs = cm != null ? cm.DebugOnlyGetState() : null;
                if (cs == null || cs.Enemies == null) return;
                int n = 0;
                foreach (var e in cs.Enemies)
                {
                    if (e == null) continue;
                    var node = e.GetCreatureNode();
                    if (node == null) continue;
                    // 血条真实节点类型是 NCreatureStateDisplay（挂在 %HealthBar 上）
                    var bar = FindNodeByType(node, "NCreatureStateDisplay", 0);
                    if (bar == null) bar = FindNodeByType(node, "NHealthBar", 0);
                    if (bar == null) { ZLog.W("no hp node for " + e.GetType().Name); continue; }
                    foreach (var mn in new[] { "RefreshValues", "RefreshText" })
                    {
                        var mi = bar.GetType().GetMethod(mn, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance, null, System.Type.EmptyTypes, null);
                        if (mi != null) mi.Invoke(bar, null);
                    }
                    ZLog.W("hp node refreshed: " + e.MaxHp + "/" + e.CurrentHp);
                    n++;
                }
                if (n > 0) ZLog.W("hp bars refreshed: " + n);
            }
            catch (Exception e) { ZLog.W("hp bar refresh fail " + e.Message); }
        }

        /// 强制刷新手牌布局（清空/新增手牌后调用，修复"牌都挤在右半边"）
        public static void RefreshHandLayout()
        {
            try
            {
                var tree = Godot.Engine.GetMainLoop() as Godot.SceneTree;
                if (tree == null) return;
                var found = FindNodeByType(tree.Root, "NPlayerHand", 0);
                if (found == null) { ZLog.W("hand node not found"); return; }
                var t = found.GetType();
                // 先清掉可能卡住的"正在出牌"状态，否则手牌会全部不可点
                foreach (var mn in new[] { "CancelAllCardPlay", "UpdateHandDisabledState" })
                {
                    var mi2 = t.GetMethod(mn, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance, null, System.Type.EmptyTypes, null);
                    if (mi2 != null) { mi2.Invoke(found, null); }
                }
                foreach (var mn in new[] { "ForceRefreshCardIndices", "RefreshLayout" })
                {
                    var mi = t.GetMethod(mn, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance, null, System.Type.EmptyTypes, null);
                    if (mi != null) { mi.Invoke(found, null); ZLog.W("hand layout: " + mn); }
                }
            }
            catch (Exception e) { ZLog.W("hand layout fail " + e.Message); }
        }

        static Godot.Node FindNodeByType(Godot.Node root, string typeName, int depth)
        {
            if (root == null || depth > 12) return null;
            try
            {
                if (root.GetType().Name == typeName) return root;
                foreach (var c in root.GetChildren())
                {
                    var cn = c as Godot.Node;
                    if (cn == null) continue;
                    var r = FindNodeByType(cn, typeName, depth + 1);
                    if (r != null) return r;
                }
            }
            catch { }
            return null;
        }

        public static void CleanupDeadEnemies()
        {
            try
            {
                var cs = MegaCrit.Sts2.Core.Combat.CombatManager.Instance != null
                    ? MegaCrit.Sts2.Core.Combat.CombatManager.Instance.DebugOnlyGetState() : null;
                if (cs == null || cs.Enemies == null) return;
                int removed = 0; bool anyAlive = false;
                foreach (var e in cs.Enemies)
                {
                    if (e == null) continue;
                    if (!e.IsDead)
                    {
                        anyAlive = true;
                        // 复活/被召唤回来的敌人：恢复可见
                        try
                        {
                            var n2 = e.GetCreatureNode();
                            if (n2 != null && GodotObject.IsInstanceValid(n2)) (n2 as CanvasItem).Visible = true;
                        }
                        catch { }
                        continue;
                    }
                    var node = e.GetCreatureNode();
                    if (node != null && GodotObject.IsInstanceValid(node))
                    {
                        // 只隐藏、不销毁：引擎的胜利流程还会用到这个节点
                        try { (node as CanvasItem).Visible = false; } catch { }
                        HideSpineRecursive(node, 0);
                        removed++;
                    }
                }
                if (removed > 0) ZLog.W("cleanup dead enemy nodes=" + removed);
                // 全灭时主动结算一次（直接扣血打死不会自动触发胜利判定）
                if (!anyAlive)
                {
                    TryResolveWin("all enemies dead");
                }
            }
            catch (Exception ex) { ZLog.W("cleanup dead fail " + ex.Message); }
        }

        /// 手动触发一次战斗胜利判定（用于绕过引擎死亡动画直接击杀的情况）
        public static void TryResolveWin(string why)
        {
            try
            {
                var cm = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                if (cm == null) return;
                System.Reflection.MethodInfo mi = null;
                foreach (var m in cm.GetType().GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance))
                {
                    if (m.Name != "CheckWinCondition") continue;
                    if (m.GetParameters().Length != 0) continue;   // 只取无参版本，避免 Ambiguous match
                    mi = m; break;
                }
                if (mi == null) { ZLog.W("nowin method"); return; }
                var res = mi.Invoke(cm, null);
                ZLog.W("manual win check (" + why + ") -> " + (res == null ? "void" : "task"));
            }
            catch (Exception e) { ZLog.W("manual win fail " + e.Message); }
        }

        public static void RestorePlayerCreature()
        {
            try
            {
                foreach (var h in HiddenCreature)
                {
                    try { if (h != null && GodotObject.IsInstanceValid(h)) h.Visible = true; } catch { }
                }
                if (HiddenCreature.Count > 0) ZLog.W("restored spine nodes=" + HiddenCreature.Count);
                HiddenCreature.Clear();
            }
            catch { }
        }

        public static bool OverlayVisible()
        {
            return _overlay != null && GodotObject.IsInstanceValid(_overlay) && _overlay.Visible;
        }

        // 3.3.53：调试用——读当前立绘缩放（<0 表示没有立绘层）
        public static float OverlayScaleDebug()
        {
            try { return _overlay != null && GodotObject.IsInstanceValid(_overlay) ? _overlay.Scale.X : -1f; }
            catch { return -2f; }
        }

        // ===== 强化敌人开关 =====
        // 0=关  1=普通（5/10/20 倍）  2=测试（4000 倍，方便测机制）
        public static int BuffMode = 0;   // 已停用（强化敌人开关移除）
        public static bool BuffEnemies => BuffMode != 0;
        static Button _diffBtn;

        public static void ShowDifficultyToggle(MegaCrit.Sts2.Core.Entities.Players.Player player)
        {
            if (true) return;   // 开关已按需求移除
            try
            {
                var tree = Engine.GetMainLoop() as SceneTree;
                if (tree == null) return;
                if (_diffBtn != null && GodotObject.IsInstanceValid(_diffBtn)) return;
                var vp = tree.Root.GetVisibleRect().Size;
                var layer = new CanvasLayer();
                layer.Layer = 94;
                tree.Root.AddChild(layer);
                _diffBtn = new Button();
                _diffBtn.Text = BuffMode == 0 ? "强化敌人：关"
                              : (BuffMode == 1 ? "强化敌人：开" : "测试血量：4000×");
                _diffBtn.Position = new Vector2(24, vp.Y - 210);
                _diffBtn.Size = new Vector2(260, 56);
                _diffBtn.AddThemeFontSizeOverride("font_size", 22);
                _diffBtn.Pressed += () =>
                {
                    BuffMode = (BuffMode + 1) % 3;
                    _diffBtn.Text = BuffMode == 0 ? "强化敌人：关"
                              : (BuffMode == 1 ? "强化敌人：开" : "测试血量：4000×");
                    ZLog.W("buff mode = " + BuffMode);
                    try { ZhijiPatcher.ReapplyEnemyBuff(); } catch { }
                };
                layer.AddChild(_diffBtn);
                ZLog.W("difficulty toggle shown");
            }
            catch (Exception e) { ZLog.W("difficulty toggle fail " + e.Message); }
        }

        // ===== 全屏变身演出（用 Godot Timer 驱动，逐帧懒加载） =====
        static Godot.Timer _animTimer;
        static Godot.CanvasLayer _animLayer;
        static Godot.TextureRect _animRect;
        static int _animIndex;
        static int _animTotal;

        static string _animFolder = "transform";

        // ===== 变身帧后台预取（3.3.6）=====
        // 实测（PC/Xvfb）：单帧 File+Webp 解码+建纹理 avg 5ms / max 10ms（t:bench:30 → 149ms/30）。
        // 播放是按真实时间跳帧的（低帧率时一次跳很多帧），所以"顺序预取"命中率极低；
        // 这里改为**单槽预测**：主线程每 tick 预测下一帧号，后台线程只解码那一帧。
        static readonly System.Collections.Generic.Dictionary<int, Godot.Image> _pre =
            new System.Collections.Generic.Dictionary<int, Godot.Image>();
        static readonly object _preLock = new object();
        static System.Threading.Thread _preThread;
        static volatile int _preToken;
        static volatile int _preWant = -1;        // 主线程写入的"想要的帧号"
        static string _preFolder;
        const int PreBufferMax = 4;               // 最多缓存 4 帧（1280x720 RGBA ≈ 3.7MB/帧）
        static int _animPrefetchHits, _animTotalFrames, _animStalls, _animMaxFrameMs;
        static int _animLastIndex;
        public static bool NoPrefetch;            // 调试：true = 走旧的同步逐帧加载

        static void StopPrefetch()
        {
            try
            {
                _preToken++;
                _preThread = null;
                _preWant = -1;
                lock (_preLock)
                {
                    foreach (var kv in _pre) { try { kv.Value?.Dispose(); } catch { } }
                    _pre.Clear();
                }
            }
            catch { }
        }

        static void StartPrefetch(string folder)
        {
            try
            {
                StopPrefetch();
                _preFolder = folder;
                int token = _preToken;
                _preThread = new System.Threading.Thread(() =>
                {
                    try
                    {
                        while (token == _preToken)
                        {
                            int want = _preWant;
                            if (want < 0 || want > 900) { System.Threading.Thread.Sleep(2); continue; }
                            bool have;
                            lock (_preLock) have = _pre.ContainsKey(want);
                            if (have) { System.Threading.Thread.Sleep(2); continue; }
                            var img = Art.GetImage(folder, want);
                            if (img == null) { System.Threading.Thread.Sleep(5); continue; }
                            lock (_preLock)
                            {
                                if (!_pre.ContainsKey(want)) _pre[want] = img;
                                else { try { img.Dispose(); } catch { } }
                                // 缓存超限：丢掉最旧的
                                while (_pre.Count > PreBufferMax)
                                {
                                    int oldest = int.MaxValue;
                                    foreach (var k in _pre.Keys) if (k < oldest) oldest = k;
                                    try { _pre[oldest]?.Dispose(); } catch { }
                                    _pre.Remove(oldest);
                                }
                            }
                        }
                    }
                    catch { }
                });
                _preThread.IsBackground = true;
                _preThread.Start();
            }
            catch (Exception e) { ZLog.W("prefetch start fail " + e.Message); }
        }

        // 主线程取一帧已解码的图（无则返回 null，调用方回退到同步加载）
        static Godot.Texture2D TakePrefetched(int index)
        {
            Godot.Image img = null;
            lock (_preLock)
            {
                if (_pre.TryGetValue(index, out img)) _pre.Remove(index);
            }
            if (img == null) return null;
            try { return Godot.ImageTexture.CreateFromImage(img); }
            finally { try { img.Dispose(); } catch { } }
        }

        public static int TransformPlayed;
        public static int TransformBackPlayed;   // 3.3.93：回落演出同样每局只在第一次全屏
        public static void ResetTransformCount() { TransformPlayed = 0; TransformBackPlayed = 0; }

        /// <summary>
        /// 3.3.93：是否改为「就地变形」（不再全屏）。每局第一次变身/第一次回落放全屏，之后就地；
        /// 纯函数，供 V1 审计直接断言（V2/V3 的自然第二次回落难以稳定构造）。
        /// </summary>
        public static bool ShouldPlayInPlace(string folder, int fwdPlayed, int backPlayed)
        {
            if (folder == "transform") return fwdPlayed >= 1;
            if (folder == "transform_back") return backPlayed >= 1;
            return false;
        }

        public static void PlayTransform(string folder = "transform")
        {
            try
            {
                var tree = Engine.GetMainLoop() as SceneTree;
                if (tree == null) return;
                StopTransform();
                // 3.3.19：变身演出开关（user://zhiji_prefs.json）
                ZhijiPrefs.Load();
                bool isFwd = folder == "transform";
                bool isBack = folder == "transform_back";
                // 3.3.27：开关对**所有**变形演出生效（含 transform_back 与任何调用方）
                if (!ZhijiPrefs.AnimOn)
                {
                    if (isFwd) TransformPlayed++;
                    else if (isBack) TransformBackPlayed++;
                    ZLog.W("transform anim disabled, skip folder=" + folder + " (#" + TransformPlayed + "/" + TransformBackPlayed + ")");
                    return;
                }
                // 第二次及以后：原地变身，不再放全屏演出
                if (isFwd && ShouldPlayInPlace(folder, TransformPlayed, TransformBackPlayed))
                {
                    TransformPlayed++;
                    ZLog.W("transform in place (#" + TransformPlayed + ")");
                    return;
                }
                // 3.3.93：回落也只有在每局第一次才放全屏演出（旧实现每次回落都放 7.2s）。
                if (isBack && ShouldPlayInPlace(folder, TransformPlayed, TransformBackPlayed))
                {
                    TransformBackPlayed++;
                    ZLog.W("transform_back in place (#" + TransformBackPlayed + ")");
                    return;
                }
                if (isFwd) TransformPlayed++;
                else if (isBack) TransformBackPlayed++;
                _animFolder = folder;
                var first = Art.GetSequence(folder, 0);
                if (first == null) { ZLog.W("no transform frames"); return; }
                _animLayer = new CanvasLayer();
                _animLayer.Layer = 90;
                tree.Root.AddChild(_animLayer);
                var vp = tree.Root.GetVisibleRect().Size;
                _animRect = new TextureRect();
                _animRect.Position = Vector2.Zero;
                _animRect.Size = vp;
                _animRect.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
                _animRect.StretchMode = TextureRect.StretchModeEnum.Scale;
                _animRect.MouseFilter = Control.MouseFilterEnum.Ignore;
                _animRect.Texture = first;
                _animLayer.AddChild(_animRect);
                _animIndex = 0;
                _animLastIndex = 0;
                _animTotal = 0;
                _animPrefetchHits = 0; _animTotalFrames = 0; _animStalls = 0; _animMaxFrameMs = 0;
                if (!NoPrefetch) StartPrefetch(folder);
                _animStartMs = Godot.Time.GetTicksMsec();
                _animTimer = new Timer();
                // 3.3.93：2x 真正两倍速——旧实现把 tick 间隔从 1/30 拉到 2/30，但帧号仍按真实时间×30，
                // 结果只是刷新变稀、总时长仍 7.2s。现在 tick 间隔 / 速度，帧号也按速度推进。
                float speed = ZhijiPrefs.AnimSpeed >= 2 ? 2f : 1f;
                _animTimer.WaitTime = (1.0 / 30.0) / speed;
                _animTimer.Autostart = true;
                _animTimer.Timeout += OnAnimTick;
                tree.Root.AddChild(_animTimer);
                ZLog.W("transform anim start size=" + vp + " folder=" + folder + " mode=" + ZhijiPrefs.AnimMode + " speed=" + speed);
            }
            catch (Exception e) { ZLog.W("transform play fail " + e.Message); }
        }

        static void OnAnimTick()
        {
            try
            {
                // 3.3.93：播放中把设置改成「关」→ 下一拍立即停止（修改立即生效）
                try
                {
                    if (!ZhijiPrefs.AnimOn)
                    {
                        ZLog.W("transform anim disabled mid-play, stop folder=" + _animFolder);
                        StopTransform();
                        return;
                    }
                }
                catch { }
                // 空格/Esc/鼠标左键：跳过变身演出
                try
                {
                    if (Godot.Input.IsKeyPressed(Godot.Key.Space) || Godot.Input.IsKeyPressed(Godot.Key.Escape) || Godot.Input.IsMouseButtonPressed(Godot.MouseButton.Left))
                    {
                        ZLog.W("transform anim skipped by input");
                        StopTransform();
                        return;
                    }
                }
                catch { }
                // 按真实时间计算帧号：低帧率时直接跳帧，不会把演出拖长
                ulong now = Godot.Time.GetTicksMsec();
                float speedNow = ZhijiPrefs.AnimSpeed >= 2 ? 2f : 1f;   // 3.3.93：2x 帧号也按两倍推进
                int target = (int)((now - _animStartMs) / 1000.0 * 30.0 * speedNow);
                if (target > _animIndex) _animIndex = target;
                else _animIndex++;
                ulong t0 = Godot.Time.GetTicksMsec();
                // 预测下一帧号：按上一次 tick 的跳帧步长
                try
                {
                    int step = _animIndex - _animLastIndex;
                    if (step < 1) step = 1;
                    _preWant = _animIndex + step;
                }
                catch { }
                var tex = TakePrefetched(_animIndex);
                bool hit = tex != null;
                if (tex == null) tex = Art.GetSequence(_animFolder, _animIndex);
                ulong cost = Godot.Time.GetTicksMsec() - t0;
                if (tex == null || _animIndex > 900)
                {
                    ZLog.W("transform anim done at " + _animIndex
                        + " frames=" + _animTotalFrames + " prefetchHits=" + _animPrefetchHits
                        + " stalls=" + _animStalls + " maxFrameMs=" + _animMaxFrameMs
                        + " ms=" + (Godot.Time.GetTicksMsec() - _animStartMs) + " mode=" + ZhijiPrefs.AnimMode);
                    StopTransform();
                    return;
                }
                if (hit) _animPrefetchHits++;
                _animLastIndex = _animIndex;
                _animTotalFrames++;
                if ((int)cost > _animMaxFrameMs) _animMaxFrameMs = (int)cost;
                if (cost > 12ul) _animStalls++;
                _animRect.Texture = tex;
            }
            catch (Exception e) { ZLog.W("anim tick fail " + e.Message); StopTransform(); }
        }

        public static void StopTransform()
        {
            try
            {
                StopPrefetch();
                if (_animTimer != null && GodotObject.IsInstanceValid(_animTimer)) { _animTimer.Stop(); _animTimer.QueueFree(); }
                _animTimer = null;
                if (_animLayer != null && GodotObject.IsInstanceValid(_animLayer)) _animLayer.QueueFree();
                _animLayer = null; _animRect = null; _animIndex = 0;
            }
            catch { }
        }

        static CanvasLayer _diceLayer;
        static Label _diceLabel;
        static Timer _diceTimer;
        static int _diceFrame;
        static int _diceFinal;
        static string _diceText;
        static int _diceMode;   // 3.3.94：本次骰子演出的角色动态模式（0=完整 / 1=精简 / 2=关闭）

        // 骰子演出：快速跳动 -> 定格 -> 上浮淡出
        public static void ShowDice(int value, string label)
        {
            try
            {
                var tree = Engine.GetMainLoop() as SceneTree;
                if (tree == null) return;
                var vp = tree.Root.GetVisibleRect().Size;
                if (_diceLayer == null || !GodotObject.IsInstanceValid(_diceLayer))
                {
                    _diceLayer = new CanvasLayer();
                    _diceLayer.Layer = 88;
                    tree.Root.AddChild(_diceLayer);
                    _diceLabel = new Label();
                    _diceLabel.AddThemeFontSizeOverride("font_size", 110);
                    _diceLabel.AddThemeColorOverride("font_color", new Color(1f, 0.86f, 0.3f));
                    _diceLabel.AddThemeColorOverride("font_outline_color", new Color(0.15f, 0.02f, 0.02f));
                    _diceLabel.AddThemeConstantOverride("outline_size", 14);
                    _diceLabel.MouseFilter = Control.MouseFilterEnum.Ignore;
                    _diceLayer.AddChild(_diceLabel);

                    _diceTimer = new Timer();
                    _diceTimer.WaitTime = 0.075;
                    _diceTimer.Timeout += DiceTick;
                    _diceLayer.AddChild(_diceTimer);
                }
                _diceFinal = value;
                _diceText = label;
                _diceFrame = 0;
                _diceLabel.Visible = true;
                _diceLabel.Modulate = new Color(1, 1, 1, 1);
                _diceLabel.Scale = Vector2.One;
                int motion = ZhijiPrefs.MotionMode;
                _diceMode = motion;
                if (_diceTimer != null) _diceTimer.Stop();
                if (motion >= 2)
                {
                    // 3.3.94 关闭：不滚动、不缩放、不位移，直接显示最终点数并停留 0.6s。
                    _diceLabel.Text = value + "   " + label;
                    _diceLabel.Position = new Vector2(vp.X * 0.36f, vp.Y * 0.26f);
                    _diceTimer.WaitTime = 0.6;
                    _diceTimer.Start();
                    ZLog.W("dice ui mode=off static value=" + value);
                    return;
                }
                _diceLabel.Text = "?";
                _diceLabel.Position = new Vector2(vp.X * 0.44f, vp.Y * 0.26f);
                // 3.3.94 精简：0.03s × 3 次滚动 + 定格 + 0.12s 淡出（不缩放、不上浮），约 0.42s；
                // 完整：保持 0.075s × 20 拍 + 0.12s 缩放 + 0.35s 上浮淡出。
                _diceTimer.WaitTime = motion == 1 ? 0.03 : 0.075;
                _diceTimer.Start();
                if (motion == 1) ZLog.W("dice ui mode=reduced value=" + value);
            }
            catch (Exception e) { ZLog.W("dice ui fail " + e.Message); }
        }

        static void DiceTick()
        {
            try
            {
                var tree = Engine.GetMainLoop() as SceneTree;
                if (tree == null || _diceLabel == null) return;
                int mode = _diceMode;
                _diceFrame++;
                if (mode >= 2)
                {
                    if (_diceFrame >= 1) { _diceTimer.Stop(); _diceLabel.Visible = false; }
                    return;
                }
                bool full = mode == 0;
                int spins = full ? 7 : 3;
                if (_diceFrame <= spins)
                {
                    var rnd = new Random();
                    _diceLabel.Text = rnd.Next(1, 7).ToString();
                    if (full)
                    {
                        var s = 0.9f + (float)rnd.NextDouble() * 0.25f;
                        _diceLabel.Scale = new Vector2(s, s);
                    }
                    return;
                }
                if (_diceFrame == spins + 1)
                {
                    _diceLabel.Text = _diceFinal + "   " + _diceText;
                    _diceLabel.Position = new Vector2(tree.Root.GetVisibleRect().Size.X * 0.36f,
                                                      tree.Root.GetVisibleRect().Size.Y * 0.26f);
                    if (full)
                    {
                        var tw = _diceLabel.CreateTween();
                        tw.SetParallel(true);
                        tw.TweenProperty(_diceLabel, "scale", new Vector2(1.25f, 1.25f), 0.12f);
                        tw.Chain().TweenProperty(_diceLabel, "scale", Vector2.One, 0.12f);
                    }
                    return;
                }
                int fadeAt = full ? 20 : 10;
                if (_diceFrame >= fadeAt)
                {
                    _diceTimer.Stop();
                    var tw2 = _diceLabel.CreateTween();
                    tw2.SetParallel(true);
                    if (full)
                    {
                        tw2.TweenProperty(_diceLabel, "position:y", _diceLabel.Position.Y - 70f, 0.35f);
                        tw2.TweenProperty(_diceLabel, "modulate:a", 0.0f, 0.35f);
                    }
                    else
                    {
                        tw2.TweenProperty(_diceLabel, "modulate:a", 0.0f, 0.12f);
                    }
                    tw2.Chain().TweenCallback(Callable.From(() => { try { _diceLabel.Visible = false; } catch { } }));
                }
            }
            catch (Exception e) { ZLog.W("dice tick fail " + e.Message); }
        }

        public static void HideOverlay()
        {
            try
            {
                _overlayWanted = false;
                if (_overlay != null && GodotObject.IsInstanceValid(_overlay)) _overlay.Visible = false;
                ZLog.W("overlay hidden");
            }
            catch { }
        }

        public static void SetOverlayForm(bool red)
        {
            try
            {
                if (_overlay == null || !GodotObject.IsInstanceValid(_overlay) || !_overlay.Visible) return;
                var tree = Engine.GetMainLoop() as SceneTree;
                if (tree == null) return;
                var vp = tree.Root.GetVisibleRect().Size;
                var frames = Frames(red ? RedP("idle") : KidPrefix("kid_idle"));
                if (frames == null || frames.GetFrameCount("default") == 0) return;
                // 已经是同一形态同一套帧：只保证在播放，不重复重算缩放/位置（避免立绘大小跳动）
                if (_red == red && _overlay.SpriteFrames == frames)
                {
                    if (_overlay.Animation != "default") _overlay.Play("default");
                    ApplyIdleMotion(_overlay);
                    return;
                }
                _red = red;
                _overlay.SpriteFrames = frames;
                PlaceOverlay(vp, red);
                _overlay.Play("default");
                ApplyIdleMotion(_overlay);
                ZLog.W("overlay form red=" + red);
            }
            catch (Exception e) { ZLog.W("overlay form fail " + e.Message); }
        }

        // 攻击：前置冲刺 + 闪白 + 动作帧
        public static void Lunge(bool red)
        {
            try
            {
                if (MotionSkipLunge(ZhijiPrefs.MotionMode)) return;   // 3.3.94：精简/关闭跳过前冲
                if (_overlay == null || !GodotObject.IsInstanceValid(_overlay)) return;
                var tree = _overlay.GetTree();
                if (tree == null) return;
                var vp = tree.Root.GetVisibleRect().Size;
                float sc = _overlaySc;
                var basePos = _overlayBase != Vector2.Zero ? _overlayBase : _overlay.Position;
                var tw = _overlay.CreateTween();
                tw.SetTrans(Tween.TransitionType.Cubic);
                tw.TweenProperty(_overlay, "position", basePos + new Vector2(vp.X * 0.045f, 0f), 0.12f);
                tw.Parallel().TweenProperty(_overlay, "scale", new Vector2(sc * 1.06f, sc * 1.06f), 0.12f);
                tw.TweenProperty(_overlay, "position", basePos, 0.18f);
                tw.Parallel().TweenProperty(_overlay, "scale", new Vector2(sc, sc), 0.18f);
            }
            catch (Exception e) { ZLog.W("lunge fail " + e.Message); }
        }

        public static void OneShotOverlay(string prefix, float secs)
        {
            try
            {
                if (ZhijiPrefs.MotionMode >= 2) return;   // 3.3.94：关闭角色动态时不播动作帧
                if (_overlay == null || !GodotObject.IsInstanceValid(_overlay) || !_overlay.Visible) return;
                var f = Frames(prefix);
                if (f == null || f.GetFrameCount("default") == 0) return;
                _overlay.SpriteFrames = f;
                _overlay.Play("default");
                var tree = _overlay.GetTree();
                if (tree == null) return;
                var t = tree.CreateTimer(secs);
                t.Timeout += () => { try { SetOverlayForm(_red); } catch { } };
            }
            catch (Exception e) { ZLog.W("overlay oneshot fail " + e.Message); }
        }

        static readonly Dictionary<string, SpriteFrames> Cache = new Dictionary<string, SpriteFrames>();

        public static int FrameCount(string prefix)
        {
            try { var f = Frames(prefix); return f != null ? f.GetFrameCount("default") : -1; } catch { return -1; }
        }

        static SpriteFrames Frames(string prefix)
        {
            SpriteFrames f;
            if (Cache.TryGetValue(prefix, out f) && f != null) return f;
            float fps = prefix == "gold_idle" ? 20f : 10f;   // 金色形态 GIF 是 40 帧/2 秒
            f = Build(prefix, fps);
            Cache[prefix] = f;
            return f;
        }

        public static void Attack()
        {
            int motion = ZhijiPrefs.MotionMode;
            float secs = MotionActionSecs(motion, 0.55f);
            if (secs <= 0f) { ZLog.W("anim attack skipped motion=off"); return; }
            string p1 = _red ? RedP("attack") : KidPrefix("kid_attack");
            if (Frames(p1) == null || Frames(p1).GetFrameCount("default") == 0) p1 = _red ? RedP("attack") : KidPrefix("kid_skill1");
            OneShotOverlay(p1, secs);
            if (!MotionSkipLunge(motion)) Lunge(_red);
            ZLog.W("anim attack motion=" + MotionName(motion) + " secs=" + F2(secs) + " lunge=" + (!MotionSkipLunge(motion)));
        }

        public static void Defend()
        {
            int motion = ZhijiPrefs.MotionMode;
            float secs = MotionActionSecs(motion, 0.5f);
            if (secs <= 0f) { ZLog.W("anim defend skipped motion=off red=" + _red); return; }
            OneShotOverlay(_red ? RedP("defend") : KidPrefix("kid_defend"), secs);
            ZLog.W("anim defend red=" + _red + " motion=" + MotionName(motion) + " secs=" + F2(secs));
        }

        static Godot.Label _popLabel;
        static float _popUntil;
        public static void Popup(string text, Godot.Color col)
        {
            try
            {
                if (_statLayer == null || !GodotObject.IsInstanceValid(_statLayer)) return;
                if (_popLabel == null || !GodotObject.IsInstanceValid(_popLabel))
                {
                    _popLabel = new Godot.Label();
                    _popLabel.MouseFilter = Godot.Control.MouseFilterEnum.Ignore;
                    _popLabel.AddThemeFontSizeOverride("font_size", 26);
                    _popLabel.AddThemeColorOverride("font_color", col);
                    _statLayer.AddChild(_popLabel);
                }
                _popLabel.Text = text;
                _popLabel.Visible = true;
                var vp = _statLayer.GetViewport().GetVisibleRect().Size;
                _popLabel.Position = new Vector2(vp.X * 0.14f, vp.Y * 0.42f);
                // 3.3.94：精简/关闭角色动态时浮字静止（信息保留 1.6s，不向上飘）。
                _popUntil = (float)Godot.Time.GetTicksMsec() / 1000f + 1.6f;
                // 独立计时器隐藏：不依赖其他刷新循环
                try
                {
                    var treeP = Engine.GetMainLoop() as SceneTree;
                    if (treeP != null)
                    {
                        var tP = treeP.CreateTimer(1.6);
                        tP.Timeout += () =>
                        {
                            try
                            {
                                if (_popLabel != null && GodotObject.IsInstanceValid(_popLabel)) _popLabel.Visible = false;
                            }
                            catch { }
                        };
                    }
                }
                catch { }
            }
            catch { }
        }
        public static void TickPopup()
        {
            try
            {
                if (_popLabel == null || !GodotObject.IsInstanceValid(_popLabel)) return;
                if (!_popLabel.Visible) return;
                if ((float)Godot.Time.GetTicksMsec() / 1000f > _popUntil) { _popLabel.Visible = false; return; }
                if (MotionPopupMode(ZhijiPrefs.MotionMode) != "float") return;
                _popLabel.Position += new Vector2(0, -0.6f);
            }
            catch { }
        }

        public static void Dodge()
        {
            try
            {
                int motion = ZhijiPrefs.MotionMode;
                float secs = MotionActionSecs(motion, 0.45f);
                if (secs <= 0f) { ZLog.W("anim dodge skipped motion=off red=" + _red); return; }
                if (_red)
                {
                    var f = Frames(RedP("dodge"));
                    if (f != null && f.GetFrameCount("default") > 0)
                    {
                        OneShotOverlay(RedP("dodge"), secs);
                        ZLog.W("anim dodge red=True motion=" + MotionName(motion) + " secs=" + F2(secs));
                        return;
                    }
                }
                var kd = KidPrefix("kid_dodge");
                var kf = Frames(kd);
                OneShotOverlay((kf != null && kf.GetFrameCount("default") > 0) ? kd : KidPrefix("kid_defend"), secs);
                ZLog.W("anim dodge red=" + _red + " motion=" + MotionName(motion) + " secs=" + F2(secs));
            }
            catch { }
        }

        public static void Hit()
        {
            try
            {
                int motion = ZhijiPrefs.MotionMode;
                float secs = MotionActionSecs(motion, 0.45f);
                if (secs <= 0f) { ZLog.W("anim hit skipped motion=off red=" + _red); return; }
                string mt = " motion=" + MotionName(motion) + " secs=" + F2(secs);
                if (_red) { OneShotOverlay(RedP("hit"), secs); ZLog.W("anim hit red=True" + mt); return; }
                string kh = KidPrefix("kid_hit");
                var f = Frames(kh);
                if (f != null && f.GetFrameCount("default") > 0) { OneShotOverlay(kh, secs); ZLog.W("anim hit kid" + mt); return; }
                OneShotOverlay(KidPrefix("kid_defend"), MotionActionSecs(motion, 0.4f)); ZLog.W("anim hit kid(fallback)" + mt);
            }
            catch { }
        }

        public static void Flash(Node parent)
        {
            try
            {
                int motion = ZhijiPrefs.MotionMode;
                if (MotionSkipFlash(motion)) { ZLog.W("flash skipped motion=" + MotionName(motion)); return; }
                // 变身瞬闪：拉一个白色覆盖层再淡出
                var tree = Engine.GetMainLoop() as SceneTree;
                if (tree == null) return;
                var rect = new ColorRect();
                rect.Color = new Color(1, 0.85f, 0.85f, 0.85f);
                rect.SetAnchorsPreset(Control.LayoutPreset.FullRect);
                rect.MouseFilter = Control.MouseFilterEnum.Ignore;
                tree.Root.AddChild(rect);
                var tw = rect.CreateTween();
                tw.TweenProperty(rect, "color:a", 0.0f, 0.45f);
                tw.TweenCallback(Callable.From(() => { try { rect.QueueFree(); } catch { } }));
            }
            catch (Exception e) { ZLog.W("flash fail " + e.Message); }
        }
    }
}

namespace Zhiji
{
    /// 每帧兜底：不在战斗中就把小人藏起来（不依赖任何事件是否触发）
    public partial class OverlayWatcher : Godot.Node
    {
        public override void _Process(double delta)
        {
            try { Visuals.TickPopup(); } catch { }
            try { Visuals.TickToast(); } catch { }
            try { Visuals.EventArtTickPublic(); } catch { }
            try { Visuals.SyncUiOcclusion(); } catch { }
            try { Visuals.RefreshHandValues(); } catch { }
            try
            {
                if (!Visuals.OverlayVisible()) return;
                var cm = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                bool inCombat = cm != null && !cm.IsEnding && !cm.IsOverOrEnding && !cm.IsAboutToLose
                    && (cm.IsInProgress || cm.IsStarting || cm.CurrentCombatId != null);
                if (inCombat)
                {
                    // 敌人全灭（结算界面已出现）→ 立刻隐藏
                    try
                    {
                        var st = cm.DebugOnlyGetState();
                        if (st != null && st.Enemies != null)
                        {
                            bool anyAlive = false;
                            foreach (var e in st.Enemies) if (e != null && !e.IsDead) { anyAlive = true; break; }
                            if (!anyAlive) inCombat = false;
                        }
                    }
                    catch { }
                }
                if (!inCombat) Visuals.HideOverlay();
            }
            catch { }
        }
    }
}
