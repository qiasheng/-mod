using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;

// 吱咿 Zhiji 反射审计（V1）：把原 /tmp/zhiji_verify 的程序迁入仓库，并加入卡图/升级图审计。
// 用法（在仓库根目录）：
//   /home/firefly/dotnet9/dotnet run --project tools/audit -c Release
//   /home/firefly/dotnet9/dotnet run --project tools/audit -c Release -- --art=/path/to/art --verbose
//   --ignore-up：生成升级卡图脚本用（把 _up 一律视作缺失，列出应生成清单）
// 退出码：0=无结构性问题；1=有缺标题/描述/占位符/升级失败/重名。
class Program
{
    static bool Verbose;
    static bool IgnoreUp;
    static string ArtDir;

    static Dictionary<string, string> Build(string table)
    {
        var asm = typeof(Zhiji.ZhijiCard).Assembly;
        var locT = asm.GetType("Zhiji.Loc");
        return (Dictionary<string, string>)locT.GetMethod("Build", BindingFlags.NonPublic | BindingFlags.Static)
            .Invoke(null, new object[] { table });
    }

    static string Snake(string s) => Regex.Replace(s, "(?<!^)([A-Z])", "_$1").ToLowerInvariant();

    static string FindArtDir(string explicitDir)
    {
        var cands = new List<string>();
        if (!string.IsNullOrEmpty(explicitDir)) cands.Add(explicitDir);
        cands.Add(Path.Combine(Directory.GetCurrentDirectory(), "pkg", "zhiji", "art"));
        cands.Add(Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "pkg", "zhiji", "art"));
        cands.Add("/home/firefly/zhiji-project/pkg/zhiji/art");
        foreach (var d in cands)
        {
            try { if (Directory.Exists(d)) return Path.GetFullPath(d); } catch { }
        }
        return null;
    }

    static void Main(string[] args)
    {
        // 3.3.69：审计进程没有 Godot 运行时；ZLog.W 会调 Godot.GD.Print 导致原生段错误。静默日志后再调用 OnUpgrade。
        try { Zhiji.ZLog.Muted = true; } catch { }
        foreach (var a in args)
        {
            if (a == "--verbose" || a == "-v") Verbose = true;
            if (a.StartsWith("--art=")) ArtDir = a.Substring(6);
            if (a == "--ignore-up") IgnoreUp = true;
        }
        ArtDir = FindArtDir(ArtDir);

        var asm = typeof(Zhiji.ZhijiCard).Assembly;
        var cardsLoc = Build("cards");
        var cardTypes = asm.GetTypes()
            .Where(t => !t.IsAbstract && typeof(Zhiji.ZhijiCard).IsAssignableFrom(t))
            .OrderBy(t => t.Name).ToList();

        int missTitle = 0, missDesc = 0, missVar = 0, noVars = 0, notUpgradable = 0, upTested = 0, upFail = 0, upNoop = 0, upTextMissing = 0;
        var errors = new List<string>();
        var noVarList = new List<string>();
        var notUpList = new List<string>();
        var noopList = new List<string>();
        var upTextList = new List<string>();
        var cardRows = new List<(string id, string title, bool hasBase, bool hasUp, string firstMissing)>();
        var artFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (ArtDir != null)
        {
            foreach (var f in Directory.GetFiles(ArtDir, "*.*", SearchOption.TopDirectoryOnly))
                artFiles.Add(Path.GetFileNameWithoutExtension(f).ToLowerInvariant());
        }

        foreach (var t in cardTypes)
        {
            var c = (Zhiji.ZhijiCard)Activator.CreateInstance(t);
            string id = c.Id.Entry;
            if (Verbose) Console.WriteLine("CHECK " + id);
            string key = id.ToLowerInvariant();
            cardsLoc.TryGetValue(key + ".title", out var title);
            cardsLoc.TryGetValue(key + ".description", out var desc);
            if (string.IsNullOrEmpty(title)) { missTitle++; errors.Add("no-title:" + id); }
            if (string.IsNullOrEmpty(desc)) { missDesc++; errors.Add("no-desc:" + id); }
            var keys = c.DynamicVars.Keys.ToList();
            if (desc != null)
                foreach (Match m in Regex.Matches(desc, @"\{([A-Za-z_][A-Za-z0-9_]*)\}"))
                    if (!keys.Contains(m.Groups[1].Value)) { missVar++; errors.Add("var:" + id + ":" + m.Groups[1].Value); }
            if (keys.Count == 0) { noVars++; noVarList.Add(id); }
            // 3.3.69（O-46）：升级审计覆盖所有可升级卡（不只带变量的卡）。比较“费用 + 所有变量值”是否真的变化；
            // 旧实现漏掉 noVars 卡，且 ModEntry.CardSig 把 IsUpgraded 放进签名，导致 0 费空升级（童年的终结/作弊卡）静默通过。
            if (c.MaxUpgradeLevel <= 0) { notUpgradable++; notUpList.Add(id); }
            else
            {
                // 无变量可升级卡唯一收益是降 1 费：卡面必须写明“升级”，否则玩家看不到收益（O-46）。
                if (keys.Count == 0 && desc != null && !desc.Contains("升级"))
                { upTextMissing++; upTextList.Add(id); errors.Add("no-up-text:" + id); }
                try
                {
                    int costBefore = c.EnergyCost != null ? c.EnergyCost.GetResolved() : -1;
                    var before = keys.ToDictionary(k => k, k => c.DynamicVars[k].BaseValue);
                    c.GetType().GetMethod("OnUpgrade", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).Invoke(c, null);
                    upTested++;
                    int costAfter = c.EnergyCost != null ? c.EnergyCost.GetResolved() : -1;
                    var ch = keys.Where(k => c.DynamicVars[k].BaseValue != before[k]).ToList();
                    // 注意：V1 里 Activator 创建的是 canonical 模型，CardEnergyCost.UpgradeBy 的 AssertMutable 会抛异常并被
                    // ZhijiCard.OnUpgrade 捕获，所以费用不会真的下降（运行期 t:upaudit 用可变实例才看得到）。
                    // 因此这里按“变量变化 或 基础费用>0（升级走基类降费分支）”判定；真正的费用/变量双检由 V2 t:upaudit 负责。
                    bool changed = ch.Count > 0 || costBefore > 0;
                    if (!changed) { upNoop++; noopList.Add(id); errors.Add("up-noop:" + id); }
                    if (Verbose && new[] { "PREPARE", "DISMEMBER", "DODGE_STEP" }.Contains(id))
                        Console.WriteLine("UPGRADE " + id + " cost:" + costBefore + "->" + costAfter + " ["
                            + string.Join(",", ch.Select(k => k + ":" + before[k] + "->" + c.DynamicVars[k].BaseValue)) + "]");
                }
                catch (Exception e) { upFail++; Console.WriteLine("UPFAIL " + id + " " + e.InnerException?.Message); }
            }

            // 卡图/升级图：与运行时共享 CharPatches.ArtCandidates 的候选链
            bool hasBase = false, hasUp = false;
            string firstMissing = "";
            if (ArtDir != null)
            {
                var baseCands = Zhiji.CharPatches.ArtCandidates(id, false);
                var upCands = Zhiji.CharPatches.ArtCandidates(id, true);
                hasBase = baseCands.Any(k => artFiles.Contains(k));
                hasUp = upCands.Any(k => artFiles.Contains(k));
                if (!hasBase) firstMissing = "base:" + string.Join(">", baseCands);
                else if (!hasUp) firstMissing = "up:" + string.Join(">", upCands);
            }
            cardRows.Add((id, title, hasBase, hasUp, firstMissing));

            if (Verbose)
            {
                cardsLoc.TryGetValue(key + ".description", out var dEsc);
                Console.WriteLine("CARD " + id + " | " + (title ?? "?") + " | baseArt=" + hasBase + " upArt=" + hasUp
                    + (string.IsNullOrEmpty(dEsc) ? "" : " | " + dEsc.Replace("\n", "\\n")));
            }
        }

        Console.WriteLine($"AUDIT cards={cardTypes.Count} missingTitle={missTitle} missingDesc={missDesc} missingVar={missVar} "
            + $"noVars={noVars} notUpgradable={notUpgradable} upTested={upTested} upFail={upFail} upNoop={upNoop} upTextMissing={upTextMissing}");
        Console.WriteLine("NOVARS " + string.Join(",", noVarList));
        Console.WriteLine("NOTUPGRADABLE " + string.Join(",", notUpList));
        Console.WriteLine("UPNOOP " + string.Join(",", noopList));
        Console.WriteLine("UPNOTEXT " + string.Join(",", upTextList));
        if (errors.Count > 0) Console.WriteLine("ERRORS " + string.Join(" ", errors));

        // ---- 卡图审计 ----
        if (ArtDir == null)
        {
            Console.WriteLine("ART skipped (art dir not found)");
        }
        else
        {
            int baseOwn = 0, baseFallback = 0, baseMissing = 0, upOwn = 0, upFallback = 0, upMissing = 0;
            var noBase = new List<string>();
            var noUp = new List<string>();
            var upFallbackList = new List<string>();
            foreach (var r in cardRows)
            {
                var baseCands = Zhiji.CharPatches.ArtCandidates(r.id, false);
                var upCands = Zhiji.CharPatches.ArtCandidates(r.id, true);
                string baseHit = baseCands.FirstOrDefault(k => artFiles.Contains(k));
                string upHit = upCands.FirstOrDefault(k => artFiles.Contains(k));
                if (baseHit == null) { baseMissing++; noBase.Add(r.id); }
                else if (baseHit == baseCands[0]) baseOwn++;
                else baseFallback++;
                bool ownUpFile = artFiles.Contains(upCands[0]);
                if (upHit == null) { upMissing++; noUp.Add(r.id + "(" + string.Join("/", upCands.Take(2)) + ")"); }
                else if (ownUpFile && !IgnoreUp) upOwn++;
                else { upFallback++; upFallbackList.Add(r.id); }
            }
            Console.WriteLine($"ART dir={ArtDir} files={artFiles.Count} cards={cardRows.Count} "
                + $"baseOwn={baseOwn} baseFallback={baseFallback} baseMissing={baseMissing} "
                + $"upOwn={upOwn} upFallback={upFallback} upMissing={upMissing}");
            if (noBase.Count > 0) Console.WriteLine("ART_NOBASE " + string.Join(",", noBase));
            if (upFallbackList.Count > 0) Console.WriteLine("ART_UPFALLBACK " + string.Join(",", upFallbackList));
            if (noUp.Count > 0) Console.WriteLine("ART_NOUP " + string.Join(",", noUp));
            if (Verbose)
            {
                foreach (var r in cardRows)
                    Console.WriteLine("ART " + r.id + " base=" + r.hasBase + " up=" + r.hasUp + (r.firstMissing == "" ? "" : " missing=" + r.firstMissing));
            }
        }

        // ---- 遗物图标审计（3.3.64）：RelicIconKey 是否映射到真实本地图、是否有 `_big` ----
        if (ArtDir != null)
        {
            int relicMapped = 0, relicIconMissing = 0, relicNoBig = 0;
            var missIconList = new List<string>();
            var noBigList = new List<string>();
            foreach (var t in asm.GetTypes().Where(t => !t.IsAbstract && typeof(RelicModel).IsAssignableFrom(t)).OrderBy(t => t.Name))
            {
                RelicModel inst = null;
                try { inst = (RelicModel)Activator.CreateInstance(t); } catch { }
                if (inst == null) { missIconList.Add(t.Name + "(noinstance)"); continue; }
                string rk = null;
                try { rk = Zhiji.CharPatches.RelicIconKey(inst); } catch { }
                if (string.IsNullOrEmpty(rk)) { missIconList.Add(t.Name + "(nomap)"); continue; }
                if (!artFiles.Contains(rk)) { relicIconMissing++; missIconList.Add(t.Name + "->" + rk); continue; }
                relicMapped++;
                if (!artFiles.Contains(rk + "_big")) { relicNoBig++; noBigList.Add(t.Name + "->" + rk); }
            }
            Console.WriteLine($"RELICART mapped={relicMapped} missing={relicIconMissing} noBig={relicNoBig}"
                + (missIconList.Count > 0 ? " MISSING[" + string.Join(",", missIconList) + "]" : "")
                + (noBigList.Count > 0 ? " NOBIG[" + string.Join(",", noBigList) + "]" : ""));
        }

        // ---- 药水审计（3.3.90，第 33 轮）----
        // 自有药水池 4 瓶：potions 表 title/description 齐全、描述占位符都有对应 DynamicVar、
        // 本地图标（potion_*.png）存在、稀有度分布可读。池成员/选项/随机生成由 V2 t:potion 实机核对。
        var potionsLoc = Build("potions");
        var potionTypes = asm.GetTypes()
            .Where(t => !t.IsAbstract && typeof(PotionModel).IsAssignableFrom(t) && typeof(Zhiji.ZhijiPotion).IsAssignableFrom(t))
            .OrderBy(t => t.Name).ToList();
        int potMissTitle = 0, potMissDesc = 0, potMissVar = 0, potIconMissing = 0;
        var potRarities = new SortedDictionary<string, int>();
        var potProblems = new List<string>();
        foreach (var t in potionTypes)
        {
            Zhiji.ZhijiPotion p = null;
            try { p = (Zhiji.ZhijiPotion)Activator.CreateInstance(t); } catch { }
            if (p == null) { potProblems.Add("noinstance:" + t.Name); continue; }
            string pid = p.Id.Entry;
            string pkey = pid.ToLowerInvariant();
            potionsLoc.TryGetValue(pkey + ".title", out var ptitle);
            potionsLoc.TryGetValue(pkey + ".description", out var pdesc);
            if (string.IsNullOrEmpty(ptitle)) { potMissTitle++; potProblems.Add("no-title:" + pid); }
            if (string.IsNullOrEmpty(pdesc)) { potMissDesc++; potProblems.Add("no-desc:" + pid); }
            var pkeys = p.DynamicVars.Keys.ToList();
            if (pdesc != null)
                foreach (Match m in Regex.Matches(pdesc, @"\{([A-Za-z_][A-Za-z0-9_]*)\}"))
                    if (!pkeys.Contains(m.Groups[1].Value)) { potMissVar++; potProblems.Add("var:" + pid + ":" + m.Groups[1].Value); }
            string icon = p.IconName;
            if (ArtDir == null || string.IsNullOrEmpty(icon) || !artFiles.Contains(icon))
            { potIconMissing++; potProblems.Add("icon:" + pid + "->" + (icon ?? "?")); }
            string rar = p.Rarity.ToString();
            int rcount; potRarities.TryGetValue(rar, out rcount); potRarities[rar] = rcount + 1;
            if (Verbose) Console.WriteLine("POTION " + pid + " | " + (ptitle ?? "?") + " | " + rar + " | " + p.Usage + " | " + p.TargetType + " | icon=" + icon);
        }
        // 池存在性：反射查 ZhijiPotionPool 类型（PotionPoolModel 子类）
        bool poolType = asm.GetType("Zhiji.ZhijiPotionPool") != null;
        if (!poolType) potProblems.Add("pool-type-missing");
        // 同池药水标题不得重复（与原版药水的 ID 冲突在 IDCONFLICT 段统一核对）
        var potDupTitles = potionTypes
            .Select(t => { var p = (Zhiji.ZhijiPotion)Activator.CreateInstance(t); potionsLoc.TryGetValue(p.Id.Entry.ToLowerInvariant() + ".title", out var tt); return (id: p.Id.Entry, title: tt); })
            .Where(x => x.title != null).GroupBy(x => x.title).Where(g => g.Count() > 1).ToList();
        foreach (var g in potDupTitles) potProblems.Add("dup-title:" + g.Key);
        string potRarStr = "";
        foreach (var kv in potRarities) potRarStr += (potRarStr.Length > 0 ? "," : "") + kv.Key + ":" + kv.Value;
        Console.WriteLine($"POTION potions={potionTypes.Count} missingTitle={potMissTitle} missingDesc={potMissDesc} missingVar={potMissVar} "
            + $"iconsMissing={potIconMissing} poolType={poolType} rarities={potRarStr}"
            + (potProblems.Count > 0 ? " PROBLEMS[" + string.Join(",", potProblems) + "]" : ""));
        errors.AddRange(potProblems.Select(x => "potion:" + x));

        // ---- 文案/能力/遗物覆盖 ----
        // 3.3.87（O-70）：机制定义改为每个关键词一条独立 HoverTip。notes=至少命中一个关键词的卡数，
        // tips=卡面关键词总命中数，keywords=关键词表条目数；每条定义的标题键/文本/图标都要齐全。
        int inline = 0, notes = 0, tipHits = 0, keywordCount = 0, tipsBad = 0;
        var tipErrors = new List<string>();
        var locType = asm.GetType("Zhiji.Loc");
        object[] tipArr = null;
        Type tipType = null;
        FieldInfo fTerm = null, fTitleKey = null, fText = null, fIcon = null;
        try
        {
            var tipsField = locType.GetField("MechanicTips", BindingFlags.Public | BindingFlags.Static);
            tipArr = (object[])tipsField.GetValue(null);
            keywordCount = tipArr.Length;
            tipType = tipsField.FieldType.GetElementType();
            fTerm = tipType.GetField("Term");
            fTitleKey = tipType.GetField("TitleKey");
            fText = tipType.GetField("Text");
            fIcon = tipType.GetField("Icon");
            foreach (var tip in tipArr)
            {
                string term = fTerm.GetValue(tip) as string;
                string titleKey = fTitleKey.GetValue(tip) as string;
                string text = fText.GetValue(tip) as string;
                string icon = fIcon.GetValue(tip) as string;
                if (string.IsNullOrEmpty(term) || string.IsNullOrEmpty(titleKey) || !cardsLoc.ContainsKey(titleKey) || string.IsNullOrEmpty(text))
                {
                    tipsBad++;
                    tipErrors.Add("tip-bad:" + (term ?? "?"));
                }
                if (!string.IsNullOrEmpty(icon) && ArtDir != null && !artFiles.Contains(icon))
                {
                    tipsBad++;
                    tipErrors.Add("tip-icon:" + term + "->" + icon);
                }
            }
        }
        catch (Exception eTipAudit)
        {
            tipsBad++;
            tipErrors.Add("tip-audit-ex:" + eTipAudit.GetBaseException().Message);
        }
        foreach (var kv in cardsLoc)
        {
            if (!kv.Key.EndsWith(".description", StringComparison.OrdinalIgnoreCase)) continue;
            if (kv.Value.Contains("机制说明：")) inline++;
        }
        // 3.3.87：与运行时 ExtraHoverTips 同口径（卡名 + 描述），直接调用 Loc.MechanicTipsForCard。
        try
        {
            var tipsForCard = locType.GetMethod("MechanicTipsForCard", BindingFlags.Public | BindingFlags.Static);
            if (tipsForCard != null)
            {
                foreach (var t in cardTypes)
                {
                    var c = (Zhiji.ZhijiCard)Activator.CreateInstance(t);
                    var list = tipsForCard.Invoke(null, new object[] { c.Id.Entry }) as System.Collections.IList;
                    int hits = list != null ? list.Count : 0;
                    if (hits > 0) notes++;
                    tipHits += hits;
                }
            }
        }
        catch (Exception eCount)
        {
            tipsBad++;
            tipErrors.Add("tip-count-ex:" + eCount.GetBaseException().Message);
        }
        Console.WriteLine($"LOC entries={cardsLoc.Count} inline={inline} notes={notes} tips={tipHits} keywords={keywordCount} tipsBad={tipsBad}"
            + (tipErrors.Count > 0 ? " TIPS[" + string.Join(",", tipErrors) + "]" : ""));
        errors.AddRange(tipErrors);
        var relicsLoc = Build("relics");
        var powersLoc = Build("powers");
        var relicMissList = new List<string>();
        var relicFlavorMissList = new List<string>();
        var powerMissList = new List<string>();
        foreach (var t in asm.GetTypes().Where(t => !t.IsAbstract && typeof(RelicModel).IsAssignableFrom(t)).OrderBy(t => t.Name))
        {
            if (!relicsLoc.ContainsKey(Snake(t.Name) + ".description")) relicMissList.Add(t.Name);
            // 3.3.68（O-34）：原版遗物详情页会读 {id}.flavor；缺失会在运行期抛 KeyNotFound 并中断渲染。
            if (!relicsLoc.ContainsKey(Snake(t.Name) + ".flavor")) relicFlavorMissList.Add(t.Name);
        }
        foreach (var t in asm.GetTypes().Where(t => !t.IsAbstract && typeof(PowerModel).IsAssignableFrom(t)).OrderBy(t => t.Name))
            if (!powersLoc.ContainsKey(Snake(t.Name) + ".description")) powerMissList.Add(t.Name);
        Console.WriteLine($"COVER relicsMissing={relicMissList.Count} [{string.Join(",", relicMissList)}] relicsFlavorMissing={relicFlavorMissList.Count} [{string.Join(",", relicFlavorMissList)}] powersMissing={powerMissList.Count} [{string.Join(",", powerMissList)}]");
        int relicCount = asm.GetTypes().Count(t => !t.IsAbstract && typeof(RelicModel).IsAssignableFrom(t));
        int powerCount = asm.GetTypes().Count(t => !t.IsAbstract && typeof(PowerModel).IsAssignableFrom(t));
        Console.WriteLine($"COUNTS cards={cardTypes.Count} relics={relicCount} powers={powerCount} potions={potionTypes.Count}");

        // ---- ID 冲突审计（3.3.66）：吱咿新增/重命名的卡牌、遗物、能力 ID 不得与原版或其它已加载模型相同 ----
        int idConflicts = 0;
        var idConflictList = new List<string>();
        try
        {
            var cardIds = new HashSet<string>(cardTypes.Select(t => ((Zhiji.ZhijiCard)Activator.CreateInstance(t)).Id.Entry),
                StringComparer.OrdinalIgnoreCase);
            var relicIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in asm.GetTypes().Where(t => !t.IsAbstract && typeof(RelicModel).IsAssignableFrom(t)))
            {
                try { relicIds.Add(((RelicModel)Activator.CreateInstance(t)).Id.Entry); } catch { }
            }
            var powerIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in asm.GetTypes().Where(t => !t.IsAbstract && typeof(PowerModel).IsAssignableFrom(t)))
            {
                try { powerIds.Add(((PowerModel)Activator.CreateInstance(t)).Id.Entry); } catch { }
            }
            // 原版 ID 直接从 sts2 程序集的模型类反射（不依赖 ModelDb 初始化，审计进程没有完整运行环境）。
            var vanillaAsm = typeof(CardModel).Assembly;
            var vanillaCards = IdSet(vanillaAsm, typeof(CardModel));
            var vanillaRelics = IdSet(vanillaAsm, typeof(RelicModel));
            var vanillaPowers = IdSet(vanillaAsm, typeof(PowerModel));
            var vanillaPotions = IdSet(vanillaAsm, typeof(PotionModel));
            var potionIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in potionTypes)
            {
                try { potionIds.Add(((Zhiji.ZhijiPotion)Activator.CreateInstance(t)).Id.Entry); } catch { }
            }
            Console.WriteLine($"IDCONFLICT refs cards={vanillaCards.Count} relics={vanillaRelics.Count} powers={vanillaPowers.Count} potions={vanillaPotions.Count}");
            foreach (var id in cardIds.Where(vanillaCards.Contains)) { idConflicts++; idConflictList.Add("card:" + id); }
            foreach (var id in relicIds.Where(vanillaRelics.Contains)) { idConflicts++; idConflictList.Add("relic:" + id); }
            foreach (var id in powerIds.Where(vanillaPowers.Contains)) { idConflicts++; idConflictList.Add("power:" + id); }
            foreach (var id in potionIds.Where(vanillaPotions.Contains)) { idConflicts++; idConflictList.Add("potion:" + id); }
        }
        catch (Exception e) { Console.WriteLine("IDCONFLICT fail " + e.GetBaseException().Message); }
        Console.WriteLine("IDCONFLICT conflicts=" + idConflicts
            + (idConflictList.Count > 0 ? " [" + string.Join(",", idConflictList) + "]" : ""));
        errors.AddRange(idConflictList.Select(x => "id-conflict:" + x));

        // ---- Harmony 钩子参数名漂移审计（3.3.92）----
        HookAudit(errors);

        // ---- 变身演出设置（3.3.93）：三态映射 + 本地偏好往返 + 无编译期 JmcModLib 依赖 ----
        SettingsAudit(errors);

        // ---- 角色动态设置（3.3.94）：三态映射 + 时长/开关纯函数 + 本地偏好往返 ----
        MotionAudit(errors);

        // ---- 原生晋升接入（3.3.101）：门槛/取整纯函数 + 事件金币全部走 AscScale ----
        AscensionAudit(errors);

        // ---- 饥约 0–5 级（3.3.109）：常量/纯函数/存档字段/hooks/Events 调用点 ----
        ContractAudit(errors);

        // ---- 「第一课」新手提示（3.3.115，P0）：5 条 Loc/兜底/掩码/prefs 默认/Jmc 第 4 项 ----
        GuideAudit(errors);

        // ---- 「夜宵摊」（3.3.115，P1）：11 条 events Loc/events=170/门控/旗标 1<<9/13 宿主让位/金缩放/4 牌 4 遗物 ----
        NightStallAudit(errors);

        // ---- 旧档迁移规则（3.3.114，O-80）：BRACE 仅在旧铁甲基础牌指纹存在时迁移 ----
        LegacyAudit(errors);

        // ---- 卡池/遗物池结构审计（3.3.95，红队 P1 #9）----
        PoolAudit(cardTypes, errors);

        // ---- 重名 ----
        var dup = cardTypes
            .Select(t => { var c = (Zhiji.ZhijiCard)Activator.CreateInstance(t); cardsLoc.TryGetValue(c.Id.Entry.ToLowerInvariant() + ".title", out var title); return (id: c.Id.Entry, title); })
            .Where(x => x.title != null)
            .GroupBy(x => x.title).Where(g => g.Count() > 1);
        foreach (var g in dup) Console.WriteLine("DUP " + g.Key + " -> " + string.Join(",", g.Select(x => x.id)));
        Console.WriteLine("VERSION=" + typeof(Zhiji.ZhijiPatcher).Assembly.GetName().Version);

        bool fail = missTitle + missDesc + missVar + upFail + upNoop + upTextMissing + idConflicts + relicFlavorMissList.Count > 0 || errors.Count > 0 || dup.Any();
        Environment.ExitCode = fail ? 1 : 0;
    }

    // 从程序集反射某类模型的全部 Id.Entry；实例化失败/无 Id 的类型跳过。
    static HashSet<string> IdSet(System.Reflection.Assembly a, Type baseType)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in a.GetTypes())
        {
            if (t.IsAbstract || !baseType.IsAssignableFrom(t)) continue;
            try
            {
                var inst = Activator.CreateInstance(t);
                var idObj = inst?.GetType().GetProperty("Id", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(inst);
                var entry = idObj?.GetType().GetProperty("Entry", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(idObj) as string;
                if (!string.IsNullOrEmpty(entry)) set.Add(entry);
            }
            catch { }
        }
        return set;
    }

    // 3.3.93（第 36 轮）：变身演出设置静态审计（V1）。
    // 三态「开 / 2 倍速 / 关」的映射必须自洽（3.3.103 C14：玩家可见文案由 2x 统一为 2 倍速，ModeFromLabel 仍兼容 "2x"）；
    // ZhijiPrefs.AnimMode 必须能往返 0/1/2（旧 AnimOn/AnimSpeed 兼容字段
    // 跟随派生）；且 mod 程序集不能编译期引用 JmcModLib（有它才走原生设置 UI，没有时回退选人页开关）。
    static void SettingsAudit(List<string> errors)
    {
        try
        {
            var opts = Zhiji.ZhijiSettingsBridge.Options;
            string optsStr = string.Join("/", opts);
            string labels = Zhiji.ZhijiSettingsBridge.LabelOf(0) + "/" + Zhiji.ZhijiSettingsBridge.LabelOf(1) + "/" + Zhiji.ZhijiSettingsBridge.LabelOf(2);
            string parse = Zhiji.ZhijiSettingsBridge.ModeFromLabel("关") + "/" + Zhiji.ZhijiSettingsBridge.ModeFromLabel("开") + "/" + Zhiji.ZhijiSettingsBridge.ModeFromLabel("2x");
            bool round = true;
            for (int m = 0; m <= 2; m++)
            {
                Zhiji.ZhijiPrefs.AnimMode = m;
                if (Zhiji.ZhijiPrefs.AnimMode != m) round = false;
            }
            Zhiji.ZhijiPrefs.AnimMode = 1;
            bool noJmc = !typeof(Zhiji.ZhijiSettingsBridge).Assembly.GetReferencedAssemblies()
                .Any(a => (a.Name ?? "").IndexOf("JmcModLib", StringComparison.OrdinalIgnoreCase) >= 0);
            // 3.3.93：每局第一次变身/第一次回落放全屏，之后就地（回落旧实现每次全屏 7.2s）。
            string inplace = Zhiji.Visuals.ShouldPlayInPlace("transform", 0, 0) + "/" + Zhiji.Visuals.ShouldPlayInPlace("transform", 1, 0)
                + "/" + Zhiji.Visuals.ShouldPlayInPlace("transform_back", 0, 0) + "/" + Zhiji.Visuals.ShouldPlayInPlace("transform_back", 0, 1);
            bool ok = opts.Length == 3 && optsStr == "开/2 倍速/关" && labels == "关/开/2 倍速" && parse == "0/1/2" && round && noJmc
                && inplace == "False/True/False/True";
            Console.WriteLine($"SETTINGS options={optsStr} labels={labels} parse={parse} roundtrip={round} noJmcDep={noJmc} inplace={inplace} ok={ok}");
            if (!ok) errors.Add("settings-audit");
        }
        catch (Exception e)
        {
            Console.WriteLine("SETTINGS fail " + e.GetBaseException().Message);
            errors.Add("settings-audit-fail");
        }
    }

    // 3.3.94（第 37 轮）：角色动态三态「完整 / 精简 / 关闭」静态审计（V1）。
    // 三态映射必须自洽；MotionMode 默认 0 且能往返 0/1/2；动作时长/待机/收割/骰子/浮字/HUD 的
    // 纯函数输出必须与文档约定一致（精简动作 ≤0.25s、跳过冲刺/闪白；关闭不播动作；完整=3.3.93 现状）。
    static void MotionAudit(List<string> errors)
    {
        try
        {
            var opts = Zhiji.ZhijiSettingsBridge.MotionOptions;
            string optsStr = string.Join("/", opts);
            string labels = Zhiji.ZhijiSettingsBridge.MotionLabelOf(0) + "/" + Zhiji.ZhijiSettingsBridge.MotionLabelOf(1) + "/" + Zhiji.ZhijiSettingsBridge.MotionLabelOf(2);
            string parse = Zhiji.ZhijiSettingsBridge.MotionModeFromLabel("完整") + "/" + Zhiji.ZhijiSettingsBridge.MotionModeFromLabel("精简") + "/" + Zhiji.ZhijiSettingsBridge.MotionModeFromLabel("关闭");
            bool round = true;
            int dflt = Zhiji.ZhijiPrefs.MotionMode;
            for (int m = 0; m <= 2; m++)
            {
                Zhiji.ZhijiPrefs.MotionMode = m;
                if (Zhiji.ZhijiPrefs.MotionMode != m) round = false;
            }
            Zhiji.ZhijiPrefs.MotionMode = 0;
            string p0 = Zhiji.Visuals.MotionPlan(0), p1 = Zhiji.Visuals.MotionPlan(1), p2 = Zhiji.Visuals.MotionPlan(2);
            string exp0 = "attack=0.55 defend=0.50 dodge=0.45 hit=0.45 lunge=True flash=True idlePaused=False harvest=full dice=full popup=float hud=[]";
            string exp1 = "attack=0.20 defend=0.20 dodge=0.20 hit=0.20 lunge=False flash=False idlePaused=True harvest=reduced dice=reduced popup=static hud=[角色动态 精简]";
            string exp2 = "attack=0.00 defend=0.00 dodge=0.00 hit=0.00 lunge=False flash=False idlePaused=True harvest=skip dice=static popup=static hud=[角色动态 关闭]";
            bool plans = p0 == exp0 && p1 == exp1 && p2 == exp2;
            bool ok = opts.Length == 3 && optsStr == "完整/精简/关闭" && labels == "完整/精简/关闭" && parse == "0/1/2" && round && dflt == 0 && plans;
            Console.WriteLine($"MOTION options={optsStr} labels={labels} parse={parse} roundtrip={round} default={dflt} plans={plans} plan0=[{p0}] plan1=[{p1}] plan2=[{p2}] ok={ok}");
            if (!ok) errors.Add("motion-audit");
        }
        catch (Exception e)
        {
            Console.WriteLine("MOTION fail " + e.GetBaseException().Message);
            errors.Add("motion-audit-fail");
        }
    }

    // 3.3.101（第 43 轮，晋升提案 P0）：原生 Ascension 接入静态审计（V1）。
    // 第 3 级「贫困」：自建事件固定金币与饭馆换牌 ×0.75（向下取整）；第 7 级「稀缺」：关闭三处奖励注入。
    // 同时扫描 src/Events.cs：所有 `.Gold +=` 都必须走 AscScale 助手，禁止再写裸数字金币。
    static void AscensionAudit(List<string> errors)
    {
        try
        {
            int[] bases = { 60, 120, 75, 100, 25, 30, 50 };
            Func<int, string> golds = asc => string.Join("/", bases.Select(v => Zhiji.AscScale.EventGold(asc, v)));
            Func<int, string> diners = asc => string.Join("/", new[] { 6, 3, 1, 0 }.Select(n => Zhiji.AscScale.DinerPoints(asc, n)));
            string g0 = golds(0), g2 = golds(2), g3 = golds(3), g6 = golds(6), g7 = golds(7), g10 = golds(10);
            string d0 = diners(0), d3 = diners(3), d7 = diners(7);
            string poverty = string.Join("/", new[] { 0, 2, 3, 6, 7, 10 }.Select(a => Zhiji.AscScale.Poverty(a) ? "T" : "F"));
            string noInject = string.Join("/", new[] { 0, 2, 3, 6, 7, 10 }.Select(a => Zhiji.AscScale.NoInject(a) ? "T" : "F"));
            int ofNull = Zhiji.AscScale.Of(null);
            string root = Directory.GetCurrentDirectory();
            string eventsPath = Path.Combine(root, "src", "Events.cs");
            int goldSites = 0, literal = 0, helperCalls = 0;
            if (File.Exists(eventsPath))
            {
                string src = Regex.Replace(File.ReadAllText(eventsPath), @"//[^\r\n]*", "");
                goldSites = Regex.Matches(src, @"\.Gold\s*\+=").Count;
                literal = Regex.Matches(src, @"\.Gold\s*\+=\s*\d").Count;
                helperCalls = Regex.Matches(src, @"AscScale\.(EventGold|DinerPoints)\(").Count;
            }
            bool ok = Zhiji.AscScale.PovertyLevel == 3 && Zhiji.AscScale.ScarcityLevel == 7
                && Zhiji.AscScale.PovertyMult == 0.75m
                && g0 == "60/120/75/100/25/30/50"
                && g2 == g0 && g3 == "45/90/56/75/18/22/37" && g6 == g3 && g7 == g3 && g10 == g3
                && d0 == "210/105/35/0" && d3 == "157/78/26/0" && d7 == d3
                && poverty == "F/F/T/T/T/T" && noInject == "F/F/F/F/T/T"
                && ofNull == 0 && goldSites == 13 && helperCalls == 13 && literal == 0;
            Console.WriteLine($"ASC poverty={Zhiji.AscScale.PovertyLevel} scarcity={Zhiji.AscScale.ScarcityLevel} mult={Zhiji.AscScale.PovertyMult} "
                + $"g0=[{g0}] g3=[{g3}] g7=[{g7}] d0=[{d0}] d3=[{d3}] gates={poverty} noInject={noInject} ofNull={ofNull} "
                + $"goldSites={goldSites} helperCalls={helperCalls} literal={literal} ok={ok}");
            if (!ok) errors.Add("asc-audit");
        }
        catch (Exception e)
        {
            Console.WriteLine("ASC fail " + e.GetBaseException().Message);
            errors.Add("asc-audit-fail");
        }
    }

    // 3.3.109（饥约，P1）：0–5 级契约的 V1 审计——常量/纯函数期望写死，字段/hook 存在性反射，
    // Events.cs 金币调用点全部走 Player 重载（无 AscScale.EventGold(asc…)/DinerPoints(asc…) 残留）。
    static void ContractAudit(List<string> errors)
    {
        try
        {
            var C = typeof(Zhiji.ZhijiContract);
            string names = string.Join("/", Zhiji.ZhijiContract.Names);
            string flags = "";
            for (int lv = 0; lv <= 5; lv++)
            {
                if (lv > 0) flags += ",";
                flags += lv + ":" + (Zhiji.ZhijiContract.ThinMeal(lv) ? "T" : "F")
                    + (Zhiji.ZhijiContract.HungryGut(lv) ? "T" : "F")
                    + (Zhiji.ZhijiContract.SlowBanquet(lv) ? "T" : "F")
                    + (Zhiji.ZhijiContract.BloodRite(lv) ? "T" : "F")
                    + (Zhiji.ZhijiContract.NoReturn(lv) ? "T" : "F");
            }
            string enemy = string.Join("/", new[] { 0, 1, 2, 3, 4, 5 }.Select(lv => Zhiji.ZhijiContract.EnemyMaxHp(lv, 100)));
            int e252 = Zhiji.ZhijiContract.EnemyMaxHp(3, 252);
            int e7 = Zhiji.ZhijiContract.EnemyMaxHp(5, 7);
            string selfK = Zhiji.ZhijiContract.SelfK(0, false).ToString("0.###") + "/"
                + Zhiji.ZhijiContract.SelfK(2, false).ToString("0.###") + "/"
                + Zhiji.ZhijiContract.SelfK(2, true).ToString("0.###") + "/"
                + Zhiji.ZhijiContract.SelfK(1, true).ToString("0.###");
            string red = string.Join("/", new[] { 0, 1, 2, 3, 4, 5 }.Select(lv => Zhiji.ZhijiContract.RedHandDraw(lv)));
            string gifts = Zhiji.ZhijiContract.RelicGift(2, 8) + "/" + Zhiji.ZhijiContract.RelicGift(2, 6) + "/" + Zhiji.ZhijiContract.RelicGift(2, 10)
                + ":" + Zhiji.ZhijiContract.RelicGift(1, 8);
            string conv = Zhiji.ZhijiContract.FeastsFromConvert(1, 0, 20) + "/" + Zhiji.ZhijiContract.FeastsFromConvert(2, 0, 20) + "/"
                + Zhiji.ZhijiContract.FeastsFromConvert(2, 40, 20);
            string cost = Zhiji.ZhijiContract.BloodRiteCost(4, 139) + "/" + Zhiji.ZhijiContract.BloodRiteCost(4, 100) + "/"
                + Zhiji.ZhijiContract.BloodRiteCost(4, 9) + "/" + Zhiji.ZhijiContract.BloodRiteCost(4, 1) + "/"
                + Zhiji.ZhijiContract.BloodRiteCost(3, 139) + "/" + Zhiji.ZhijiContract.BloodRiteCost(5, 10);
            string heal = Zhiji.ZhijiContract.RevertHeal(3, 39) + "/" + Zhiji.ZhijiContract.RevertHeal(4, 39) + "/"
                + Zhiji.ZhijiContract.RevertHeal(5, 39) + "/" + Zhiji.ZhijiContract.RevertHeal(4, 0) + "/"
                + Zhiji.ZhijiContract.RevertHeal(4, 3);
            string pots = Zhiji.ZhijiContract.PotionSlotsAfter(5, 3) + "/" + Zhiji.ZhijiContract.PotionSlotsAfter(5, 1) + "/"
                + Zhiji.ZhijiContract.PotionSlotsAfter(4, 3) + "/" + Zhiji.ZhijiContract.PotionSlotsAfter(5, 2);
            string g1 = string.Join("/", new[] { 60, 120, 75, 100, 25, 30, 50 }.Select(v => Zhiji.AscScale.EventGold(0, 1, v)));
            string g3 = string.Join("/", new[] { 60, 120, 75, 100, 25, 30, 50 }.Select(v => Zhiji.AscScale.EventGold(3, 1, v)));
            string g0 = string.Join("/", new[] { 60, 120, 75, 100, 25, 30, 50 }.Select(v => Zhiji.AscScale.EventGold(0, 0, v)));
            string g00 = string.Join("/", new[] { 60, 120, 75, 100, 25, 30, 50 }.Select(v => Zhiji.AscScale.EventGold(3, 0, v)));
            string d1 = string.Join("/", new[] { 6, 3, 1, 0 }.Select(c => Zhiji.AscScale.DinerPoints(0, 1, c)));
            string d3 = string.Join("/", new[] { 6, 3, 1, 0 }.Select(c => Zhiji.AscScale.DinerPoints(3, 1, c)));
            string d0 = string.Join("/", new[] { 6, 3, 1, 0 }.Select(c => Zhiji.AscScale.DinerPoints(0, 0, c)));
            string d30 = string.Join("/", new[] { 6, 3, 1, 0 }.Select(c => Zhiji.AscScale.DinerPoints(3, 0, c)));
            bool fields = typeof(Zhiji.FleshStilts).GetProperty("ZhijiContract") != null
                && typeof(Zhiji.ZhijiPrefs).GetField("ContractLevel") != null
                && typeof(Zhiji.ZhijiPrefs).GetField("ContractUnlocked") != null;
            bool hooks = typeof(Zhiji.ZhijiPatcher).GetMethod("CombatCreateCreaturePostfix") != null
                && typeof(Zhiji.ZhijiPatcher).GetMethod("ContractRunEndedPostfix") != null;
            bool consts = Zhiji.ZhijiContract.MaxLevel == 5 && Zhiji.ZhijiContract.DefaultUnlocked == 1
                && Zhiji.ZhijiContract.ThinMealGold == 75 && Zhiji.ZhijiContract.ThinMealMult == 0.75m
                && Zhiji.ZhijiContract.EnemyHpPerLevel == 0.04m && Zhiji.ZhijiContract.BloodRiteHpPct == 0.10m
                && Zhiji.ZhijiContract.NoReturnMinPotion == 1;
            bool labels = names == "关/1 级 薄餐/2 级 饥肠/3 级 慢宴/4 级 血祭/5 级 无归";
            string hudHints = Zhiji.Visuals.StatContractHint(-1) + "|" + Zhiji.Visuals.StatContractHint(0) + "|"
                + Zhiji.Visuals.StatContractHint(1) + "|" + Zhiji.Visuals.StatContractHint(3) + "|"
                + Zhiji.Visuals.StatContractHint(5) + "|" + Zhiji.Visuals.StatContractHint(9);
            bool hudOk = hudHints == "||饥约 1|饥约 3|饥约 5|饥约 5";
            bool settingsOk = false;
            try
            {
                settingsOk = Zhiji.ZhijiSettingsBridge.ContractOptions.Length == 6
                    && string.Join("/", Zhiji.ZhijiSettingsBridge.ContractOptions) == names
                    && Enumerable.Range(0, 6).All(lv =>
                        Zhiji.ZhijiSettingsBridge.ContractModeFromLabel(Zhiji.ZhijiSettingsBridge.ContractLabelOf(lv)) == lv)
                    && Zhiji.ZhijiSettingsBridge.ContractModeFromLabel("关") == 0
                    && Zhiji.ZhijiSettingsBridge.ContractModeFromLabel("5 级 无归") == 5
                    && Zhiji.ZhijiSettingsBridge.ContractModeFromLabel("3") == 3;
            }
            catch { settingsOk = false; }
            string root = Directory.GetCurrentDirectory();
            string eventsPath = Path.Combine(root, "src", "Events.cs");
            int ascLeft = 0, callsTotal = 0;
            if (File.Exists(eventsPath))
            {
                string src = Regex.Replace(File.ReadAllText(eventsPath), @"//[^\r\n]*", "");
                ascLeft = Regex.Matches(src, @"AscScale\.(EventGold|DinerPoints)\(\s*asc").Count;
                callsTotal = Regex.Matches(src, @"AscScale\.(EventGold|DinerPoints)\(").Count;
            }
            bool ok = flags == "0:FFFFF,1:TFFFF,2:TTFFF,3:TTTFF,4:TTTTF,5:TTTTT"
                && enemy == "100/104/108/112/116/120" && e252 == 283 && e7 == 9
                && selfK == "0.06/0.07/0.035/0.03" && red == "5/5/5/4/4/4"
                && gifts == "4/3/5:8" && conv == "5/2/12"
                && cost == "14/10/1/0/0/1" && heal == "19/9/0/0/0" && pots == "2/1/3/1"
                && g1 == "45/90/56/75/18/22/37" && g3 == "33/67/42/56/13/16/27"
                && g0 == "60/120/75/100/25/30/50" && g00 == "45/90/56/75/18/22/37"
                && d1 == "157/78/26/0" && d3 == "117/58/19/0" && d0 == "210/105/35/0" && d30 == "157/78/26/0"
                && fields && hooks && consts && labels && settingsOk && hudOk && ascLeft == 0 && callsTotal == 13;
            Console.WriteLine("CONTRACT names=[" + names + "] flags=" + flags + " enemy100=[" + enemy + "] e252=" + e252 + " e7=" + e7
                + " selfK=[" + selfK + "] red=[" + red + "] gifts=" + gifts + " conv=" + conv + " bloodRite=" + cost + " revertHeal=" + heal
                + " potions=" + pots + " g1=[" + g1 + "] g3=[" + g3 + "] d1=[" + d1 + "] d3=[" + d3 + "]"
                + " fields=" + fields + " hooks=" + hooks + " consts=" + consts + " labels=" + labels + " settings=" + settingsOk
                + " hud=" + hudOk + " eventsLeft=" + ascLeft + " eventsCalls=" + callsTotal + " ok=" + ok);
            if (!ok) errors.Add("contract-audit");
        }
        catch (Exception e) { Console.WriteLine("CONTRACT fail " + e.GetBaseException().Message); errors.Add("contract-audit-fail"); }
    }

    // 3.3.115（P0）：「第一课」新手提示静态审计（V1）——5 条 Loc 与兜底逐字一致、掩码位 1/2/4/8/16
    // （并集 0x1F）、ZhijiPrefs guide/guideOn 字段与默认（旧 prefs 缺键=开/0）、Jmc 第 4 项（保留第 3 项饥约）、
    // 文案事实口径（① 基础牌仍计防守；③ ≥75/无通用变身停止；④ 【收获】除外）。
    static void GuideAudit(List<string> errors)
    {
        try
        {
            var keys = Zhiji.ZhijiGuide.Keys;
            var bits = Zhiji.ZhijiGuide.Bits;
            var fb = Zhiji.ZhijiGuide.Fallback;
            string bitsStr = string.Join("/", bits);
            int locOk = 0;
            string texts = "";
            var loc = Build("guide");
            for (int i = 0; i < keys.Length; i++)
            {
                string v;
                if (loc != null && loc.TryGetValue(keys[i], out v) && !string.IsNullOrEmpty(v))
                {
                    locOk++;
                    texts += (v == fb[i]) ? "1" : "0";
                }
                else texts += "-";
            }
            bool masks = bits.Length == 5 && bitsStr == "1/2/4/8/16"
                && (bits[0] | bits[1] | bits[2] | bits[3] | bits[4]) == 0x1F && Zhiji.ZhijiGuide.MaxMask == 0x1F;
            bool prefsFields = typeof(Zhiji.ZhijiPrefs).GetField("GuideOn") != null && typeof(Zhiji.ZhijiPrefs).GetField("GuideMask") != null;
            bool defaults = Zhiji.ZhijiPrefs.GuideOn && Zhiji.ZhijiPrefs.GuideMask == 0;
            bool jmc4 = Zhiji.ZhijiSettingsBridge.GuideOptions.Length == 2
                && string.Join("/", Zhiji.ZhijiSettingsBridge.GuideOptions) == "开/关"
                && Zhiji.ZhijiSettingsBridge.GuideDisplayName == "首局提示"
                && Zhiji.ZhijiSettingsBridge.GuideLabelOf(true) == "开" && Zhiji.ZhijiSettingsBridge.GuideLabelOf(false) == "关"
                && Zhiji.ZhijiSettingsBridge.GuideOnFromLabel("关") == false && Zhiji.ZhijiSettingsBridge.GuideOnFromLabel("开") == true
                && Zhiji.ZhijiSettingsBridge.ContractStorageKey == "zhiji_contract_level";
            // 3.3.115 复核：逐字语义断言（防“寿衣豁免两段”的误读；① 基础牌仍计防守无空放奖励；④ 【收获】除外）。
            string F0 = "拖到空白/自己=空放：基础牌仍计防守，但没有空放额外奖励";
            string F1 = "4 点搏动=1 点饥饿；饥饿满 100 获得【童年的终结】，打出后变身红神";
            string F2 = "饥饿>0 时每回合开始按最大生命比例自伤（红神/寿衣/回落中免此项）；幼年≥75 仍 +2 搏动、-3 生命";
            string F3 = "红神牌（【收获】除外）每张 +15 收割；收割满 100 自动获得【收获】";
            string F4 = "奖励/选牌时悬停卡牌与关键词可看机制说明";
            bool facts = fb[0] == F0 && fb[1] == F1 && fb[2] == F2 && fb[3] == F3 && fb[4] == F4
                && F2.Contains("免此项") && F2.Contains("仍 +2 搏动") && !F2.Contains("不自伤");
            bool ok = keys.Length == 5 && locOk == 5 && texts == "11111" && masks && prefsFields && defaults && jmc4 && facts;
            Console.WriteLine("GUIDE keys=" + locOk + "/" + keys.Length + " fallback=" + texts + " bits=" + bitsStr + " masks=" + masks
                + " prefs=" + prefsFields + " defaults=" + defaults + " jmc4=" + jmc4 + " facts=" + facts + " ok=" + ok);
            if (!ok) errors.Add("guide-audit");
        }
        catch (Exception e) { Console.WriteLine("GUIDE fail " + e.GetBaseException().Message); errors.Add("guide-audit-fail"); }
    }

    // 3.3.115（P1）：「夜宵摊」静态审计（V1）——events 表 170 键、11 条 NIGHT_STALL Loc、3 选项/标题、
    // Eligible 纯函数 7 例矩阵、NightStallDone=1<<9（旧 0..8 位不动）、13 个 mod 专属宿主让位、
    // 4 牌 4 遗物 2 张不同、金走 EventGold/饥约缩放（75→56→42、20→15→11）、无新美术。
    static void NightStallAudit(List<string> errors)
    {
        try
        {
            var evLoc = Build("events");
            string[] keys = {
                "NIGHT_STALL.title", "NIGHT_STALL.pages.INITIAL.description",
                "NIGHT_STALL.options.SPICY.title", "NIGHT_STALL.options.SPICY.description",
                "NIGHT_STALL.options.CREDIT.title", "NIGHT_STALL.options.CREDIT.description",
                "NIGHT_STALL.options.SOUP.title", "NIGHT_STALL.options.SOUP.description",
                "NIGHT_STALL.pages.SPICY.description", "NIGHT_STALL.pages.CREDIT.description", "NIGHT_STALL.pages.SOUP.description"
            };
            int keyOk = 0;
            foreach (var k in keys) { string v; if (evLoc != null && evLoc.TryGetValue(k, out v) && !string.IsNullOrEmpty(v)) keyOk++; }
            string titles = "";
            foreach (var k in new[] { "NIGHT_STALL.options.SPICY.title", "NIGHT_STALL.options.CREDIT.title", "NIGHT_STALL.options.SOUP.title" })
            { string v; if (evLoc != null && evLoc.TryGetValue(k, out v)) titles += (titles.Length > 0 ? "/" : "") + v; }
            int eventsCount = evLoc != null ? evLoc.Count : 0;
            // EventOption 构造在无游戏运行时（审计进程）会解析 EVENT.ROUND_TEA_PARTY 而失败；
            // 选项数改为源码计数（3 个 new EventOption(ev, ...)），实机由 t:nightstall options=3 断言。
            string evSrc = "";
            try { evSrc = File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(), "src", "Events.cs")); } catch { }
            int nsAt = evSrc.IndexOf("public static class NightStallEvent", StringComparison.Ordinal);
            int optCount = nsAt >= 0 ? Regex.Matches(evSrc.Substring(nsAt), @"new EventOption\(ev,").Count : -1;
            bool buildOptions = typeof(Zhiji.NightStallEvent).GetMethod("BuildOptions") != null;
            bool gate = Zhiji.NightStallEvent.Eligible(1, false, false, false, false)
                && !Zhiji.NightStallEvent.Eligible(0, false, false, false, false)
                && !Zhiji.NightStallEvent.Eligible(2, false, false, false, false)
                && !Zhiji.NightStallEvent.Eligible(1, true, false, false, false)
                && !Zhiji.NightStallEvent.Eligible(1, false, true, false, false)
                && !Zhiji.NightStallEvent.Eligible(1, false, false, true, false)
                && !Zhiji.NightStallEvent.Eligible(1, false, false, false, true);
            int flag = Zhiji.ZhijiRun.NightStallDone;
            bool flags = flag == (1 << 9)
                && Zhiji.ZhijiRun.HatchSeen == 1 && Zhiji.ZhijiRun.RedHeartDone == 2 && Zhiji.ZhijiRun.VassalGrown == 4
                && Zhiji.ZhijiRun.DinerSeen == 8 && Zhiji.ZhijiRun.RedFeastDone == 16 && Zhiji.ZhijiRun.HatchRefused == 32
                && Zhiji.ZhijiRun.HatchLateDone == 64 && Zhiji.ZhijiRun.HatchLateSigned == 128 && Zhiji.ZhijiRun.RedHeartAccepted == 256;
            var hsField = typeof(Zhiji.ZhijiPatcher).GetField("_nightStallExcludedHosts", BindingFlags.NonPublic | BindingFlags.Static);
            var hs = hsField != null ? hsField.GetValue(null) as string[] : null;
            bool hosts = hs != null && hs.Length == 13
                && new HashSet<string>(hs).Count == 13
                && hs[0] == "MegaCrit.Sts2.Core.Models.Events.WoodCarvings"
                && System.Array.IndexOf(hs, "MegaCrit.Sts2.Core.Models.Events.Reflections") >= 0
                && System.Array.IndexOf(hs, "MegaCrit.Sts2.Core.Models.Events.DenseVegetation") >= 0
                && System.Array.IndexOf(hs, "MegaCrit.Sts2.Core.Models.Events.SunkenTreasury") >= 0;
            string[] cards = Zhiji.NightStallEvent.SpicyCardIds;
            string[] relics = Zhiji.NightStallEvent.CreditRelicIds;
            bool pool = cards.Length == 4 && string.Join(",", cards) == "SLIT_THROAT,VILE_BRAND,DODGE_WHIRL,GLEAN"
                && relics.Length == 4 && string.Join(",", relics) == "OLD_SCYTHE,AFTERIMAGE_CHIME,VILE_PURSE,BLOOD_NAIL"
                && Zhiji.NightStallEvent.SpicyCardCount == 2
                && typeof(Zhiji.SlitThroat) != null && typeof(Zhiji.VileBrand) != null && typeof(Zhiji.DodgeWhirl) != null && typeof(Zhiji.Glean) != null
                && typeof(Zhiji.OldScythe) != null && typeof(Zhiji.AfterimageChime) != null && typeof(Zhiji.VilePurse) != null && typeof(Zhiji.BloodNail) != null;
            string gold = Zhiji.AscScale.EventGold(0, 0, 75) + "/" + Zhiji.AscScale.EventGold(3, 0, 75) + "/" + Zhiji.AscScale.EventGold(3, 1, 75)
                + "/" + Zhiji.AscScale.EventGold(0, 0, 20) + "/" + Zhiji.AscScale.EventGold(3, 0, 20) + "/" + Zhiji.AscScale.EventGold(3, 1, 20);
            bool consts = Zhiji.NightStallEvent.SpicyMaxHpPercent == 8 && Zhiji.NightStallEvent.CreditMaxHpPercent == 10
                && Zhiji.NightStallEvent.SoupHealPercent == 12 && Zhiji.NightStallEvent.CreditGold == 75 && Zhiji.NightStallEvent.SoupGold == 20
                && Zhiji.NightStallEvent.MaxHpLossFloor == 1;
            // 3.3.115 复核：结果页静态兜底写清规则（不再只有风味）；动态键常量存在且互异；失败注入测试台字段存在。
            string pages = "";
            foreach (var pk in new[] { "NIGHT_STALL.pages.SPICY.description", "NIGHT_STALL.pages.CREDIT.description", "NIGHT_STALL.pages.SOUP.description" })
            { string pv; if (evLoc != null && evLoc.TryGetValue(pk, out pv)) pages += pv + "|"; }
            bool pageFacts = pages.Contains("最大生命按上限 8% 扣除") && pages.Contains("最大生命按上限 10% 扣除") && pages.Contains("回复最大生命 12%")
                && pages.Contains("获得 2 张不同的牌") && pages.Contains("随机 1 件") && pages.Contains("获得 20 金币");
            bool dyn = Zhiji.NightStallEvent.DynSpicyKey == "NIGHT_STALL.PAGES.SPICY.RESULT"
                && Zhiji.NightStallEvent.DynCreditKey == "NIGHT_STALL.PAGES.CREDIT.RESULT"
                && Zhiji.NightStallEvent.DynSoupKey == "NIGHT_STALL.PAGES.SOUP.RESULT";
            bool failHooks = typeof(Zhiji.NightStallEvent).GetField("DebugFailCardStep") != null && typeof(Zhiji.NightStallEvent).GetField("DebugFailHeal") != null;
            bool ok = keyOk == 11 && eventsCount == 170 && titles == "加辣/赊账/只喝汤" && optCount == 3 && buildOptions && gate && flags && hosts && pool
                && gold == "75/56/42/20/15/11" && consts && pageFacts && dyn && failHooks;
            Console.WriteLine("NIGHTSTALL keys=" + keyOk + "/" + keys.Length + " events=" + eventsCount + " options=" + optCount
                + " titles=" + titles + " gate=" + gate + " flag=" + flag + " flags=" + flags + " hosts=" + (hs != null ? hs.Length : -1)
                + " pool=" + pool + " gold=" + gold + " consts=" + consts + " pages=" + pageFacts + " dyn=" + dyn + " failHooks=" + failHooks + " ok=" + ok);
            if (!ok) errors.Add("nightstall-audit");
        }
        catch (Exception e) { Console.WriteLine("NIGHTSTALL fail " + e.GetBaseException().Message); errors.Add("nightstall-audit-fail"); }
    }

    // 3.3.114（O-80）：旧档 CARD.BRACE 选择器纯函数校验。
    // v0.115 起原版也有 CARD.BRACE；只有同一牌组快照还含 STRIKE_IRONCLAD/DEFEND_IRONCLAD
    // （3.3.86 前吱咿初始牌组）时才迁成 ZHIJI_BRACE，否则保留原版卡。
    static void LegacyAudit(List<string> errors)
    {
        try
        {
            string strike = Zhiji.LegacyDeckRules.TargetOf("STRIKE_IRONCLAD", false);
            string defend = Zhiji.LegacyDeckRules.TargetOf("DEFEND_IRONCLAD", false);
            string braceOld = Zhiji.LegacyDeckRules.TargetOf("BRACE", true);
            string braceNew = Zhiji.LegacyDeckRules.TargetOf("BRACE", false);
            string other = Zhiji.LegacyDeckRules.TargetOf("ZHIJI_BRACE", true);
            string fp = Zhiji.LegacyDeckRules.IsLegacyBasic("STRIKE_IRONCLAD") + ":"
                + Zhiji.LegacyDeckRules.IsLegacyBasic("DEFEND_IRONCLAD") + ":"
                + Zhiji.LegacyDeckRules.IsLegacyBasic("BRACE") + ":"
                + Zhiji.LegacyDeckRules.HasLegacyFingerprint(false, false) + ":"
                + Zhiji.LegacyDeckRules.HasLegacyFingerprint(true, false) + ":"
                + Zhiji.LegacyDeckRules.HasLegacyFingerprint(false, true);
            bool ok = strike == "ZHIJI_STRIKE" && defend == "ZHIJI_DEFEND"
                && braceOld == "ZHIJI_BRACE" && braceNew == null && other == null
                && fp == "True:True:False:False:True:True";
            Console.WriteLine("LEGACY strike=" + strike + " defend=" + defend
                + " braceOld=" + braceOld + " braceNew=" + (braceNew ?? "-")
                + " other=" + (other ?? "-") + " fingerprint=" + fp + " ok=" + ok);
            if (!ok) errors.Add("legacy-audit");
        }
        catch (Exception e) { Console.WriteLine("LEGACY fail " + e.GetBaseException().Message); errors.Add("legacy-audit-fail"); }
    }

    // 3.3.92（第 35 轮）：Harmony 钩子参数名漂移审计（V1）。
    // 背景：v0.115.0 的 NCharacterSelectScreen.SelectCharacter 去掉了 characterModel 参数，
    // mod 的 postfix 仍声明 (…, CharacterModel characterModel)，Harmony 启动时报
    // "Parameter \"characterModel\" not found" → 整个选人页钩子静默失效（背景覆盖 / 变身演出开关不生效），
    // 而编译、V1 其余检查与 V2 回归都发现不了。这里扫描 src/ModEntry.cs 里的 TryPatch* 注册，
    // 反射目标方法与钩子方法的参数名：钩子的每个非特殊参数（不以 __ / ___ 开头）都必须能在目标
    // 方法（或任一重载）中找到，否则记为失败（退出码 1）。
    // 3.3.96（O-79）：内联/动态补丁统一由 PatchCounted 注册并计入运行时 hooks；这里统计其调用点，
    // 并拒绝计数 helper 之外的裸 harmony.Patch(...)（防止再次出现静默失效的未计数补丁）。
    // 同时校验 EvGuard 的反射契约 EventModel.SetEventFinished / SetEventState 精确签名。
    static void HookAudit(List<string> errors)
    {
        int regs = 0, resolved = 0, checkedHooks = 0, failed = 0, skipped = 0;
        int inlineSites = 0, contracts = 0, contractFail = 0, uncounted = 0;
        var fails = new List<string>();
        try
        {
            string root = Directory.GetCurrentDirectory();
            string modEntryPath = Path.Combine(root, "src", "ModEntry.cs");
            string eventsPath = Path.Combine(root, "src", "Events.cs");
            if (!File.Exists(modEntryPath)) { Console.WriteLine("HOOKS skipped (src/ModEntry.cs not found)"); return; }
            string modEntry = Regex.Replace(File.ReadAllText(modEntryPath), @"//[^\r\n]*", "");
            string eventsSrc = File.Exists(eventsPath) ? Regex.Replace(File.ReadAllText(eventsPath), @"//[^\r\n]*", "") : "";
            // 局部字符串变量（如 var cm = "MegaCrit.Sts2.Core.Models.CharacterModel";）
            var varMap = new Dictionary<string, string>();
            foreach (Match m in Regex.Matches(modEntry, @"\b(?:var|string)\s+(\w+)\s*=\s*""([^""]+)""\s*;"))
                if (!varMap.ContainsKey(m.Groups[1].Value)) varMap[m.Groups[1].Value] = m.Groups[2].Value;
            // 事件类里的 const string Hijacked* = "TypeName"（注册里写作 DinerEvent.Hijacked 等）
            var constMap = new Dictionary<string, string>();
            foreach (Match cm in Regex.Matches(eventsSrc, @"class\s+(\w+)[^{]*\{([\s\S]*?)^\s{4}\}", RegexOptions.Multiline))
            {
                string cls = cm.Groups[1].Value;
                foreach (Match k in Regex.Matches(cm.Groups[2].Value, @"const\s+string\s+(\w+)\s*=\s*""([^""]+)"""))
                    constMap[cls + "." + k.Groups[1].Value] = k.Groups[2].Value;
            }
            var gameAsm = typeof(ModelDb).Assembly;
            var patcher = typeof(Zhiji.ZhijiPatcher);
            var rx = new Regex(@"TryPatch\w*\(\s*harmony\s*,\s*(?:""([^""]+)""|([A-Za-z_][\w.]*))\s*,\s*""([^""]+)""\s*,\s*(?:(\d+)\s*,\s*)?""([^""]+)""");
            foreach (Match m in rx.Matches(modEntry))
            {
                regs++;
                string typeName = m.Groups[1].Success ? m.Groups[1].Value : null;
                if (typeName == null)
                {
                    string expr = m.Groups[2].Value;
                    if (expr.Contains("."))
                    {
                        string rc;
                        if (constMap.TryGetValue(expr, out rc)) typeName = rc;
                    }
                    else
                    {
                        string rv;
                        if (varMap.TryGetValue(expr, out rv)) typeName = rv;
                    }
                }
                if (typeName == null) { skipped++; continue; }
                resolved++;
                string methodName = m.Groups[3].Value;
                string hookName = m.Groups[5].Value;
                int argc = m.Groups[4].Success ? int.Parse(m.Groups[4].Value) : -1;
                var targetType = gameAsm.GetType(typeName, false);
                if (targetType == null) { failed++; fails.Add("type:" + typeName + "." + methodName); continue; }
                var targets = targetType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static)
                    .Where(x => x.Name == methodName).ToList();
                if (argc >= 0) targets = targets.Where(x => x.GetParameters().Length == argc).ToList();
                if (targets.Count == 0) { failed++; fails.Add("method:" + typeName + "." + methodName + (argc >= 0 ? "/" + argc : "")); continue; }
                var hook = patcher.GetMethod(hookName, BindingFlags.Public | BindingFlags.Static);
                if (hook == null) { failed++; fails.Add("hook:" + hookName); continue; }
                checkedHooks++;
                bool ok = false;
                string missing = "";
                foreach (var tm in targets)
                {
                    var tparams = new HashSet<string>(tm.GetParameters().Select(p => p.Name));
                    missing = "";
                    foreach (var hp in hook.GetParameters())
                    {
                        string pn = hp.Name ?? "";
                        if (pn.StartsWith("__") || pn.StartsWith("___")) continue;
                        if (!tparams.Contains(pn)) { missing = pn; break; }
                    }
                    if (missing == "") { ok = true; break; }
                }
                if (!ok) { failed++; fails.Add("param:" + typeName + "." + methodName + " <- " + hookName + " missing=" + missing); }
            }
            // 3.3.96（O-79）：内联补丁点 + 裸 harmony.Patch 守卫。
            inlineSites = Regex.Matches(modEntry, @"\bPatchCounted\s*\(").Count;
            // 3.3.98（B-P1）：PatchCounted 返回 bool 后声明本身也会命中；计数只算调用点。
            if (Regex.IsMatch(modEntry, @"static\s+bool\s+PatchCounted\s*\(")) inlineSites--;
            if (inlineSites == 0) fails.Add("inline:no PatchCounted call sites");
            var countedHelpers = new HashSet<string> { "TryPatch", "TryPatchPrefix", "TryPatchPrefixEx", "TryPatchPostfixRef",
                "TryPatchPostfixTwo", "TryPatchExact", "TryPatchVoidPrefix", "TryAddFinalizer", "PatchCounted" };
            var spans = new List<Tuple<string, int, int>>();
            foreach (Match m in Regex.Matches(modEntry, @"static\s+(?:void|bool)\s+(\w+)\s*\([^)]*\)\s*\{"))
            {
                if (!countedHelpers.Contains(m.Groups[1].Value)) continue;
                int open = m.Index + m.Length - 1, depth = 0, i = open;
                for (; i < modEntry.Length; i++)
                {
                    if (modEntry[i] == '{') depth++;
                    else if (modEntry[i] == '}') { depth--; if (depth == 0) break; }
                }
                spans.Add(Tuple.Create(m.Groups[1].Value, open, i));
            }
            // 3.3.98（B-P1 #1）：扫描所有 `<实例>.Patch(`（不再只认 harmony.Patch）；
            // 只有 listed helper 方法体内可调用，其余一律失败（如 TryPatchMapMarker 的 h.Patch 已改走 PatchCounted）。
            foreach (Match m in Regex.Matches(modEntry, @"\b\w+\.Patch\s*\("))
            {
                bool inside = false;
                foreach (var sp in spans) if (m.Index >= sp.Item2 && m.Index <= sp.Item3) { inside = true; break; }
                if (inside) continue;
                uncounted++;
                int line = modEntry.Substring(0, m.Index).Count(ch => ch == '\n') + 1;
                fails.Add("uncounted:" + m.Value.TrimEnd('(', ' ') + "@line" + line);
            }
            if (uncounted > 0) failed += uncounted;
            // 3.3.96（O-79）：EvGuard 反射契约（与运行时 CheckReflectionContracts 同一口径）。
            var evT = gameAsm.GetType("MegaCrit.Sts2.Core.Models.EventModel", false);
            foreach (var spec in new[] {
                new KeyValuePair<string, string[]>("SetEventFinished", new[] { "LocString" }),
                new KeyValuePair<string, string[]>("SetEventState", new[] { "LocString", "IEnumerable`1" }) })
            {
                // 3.3.106（第六波 P2 #3）：契约要求“恰好一个”匹配签名；重载（>1）按失败计，
                // 与运行时 ContractMethod / EvGuard 精确反射同口径。
                int matches = 0;
                if (evT != null)
                {
                    foreach (var m in evT.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                    {
                        if (m.Name != spec.Key) continue;
                        var ps = m.GetParameters();
                        if (ps.Length != spec.Value.Length) continue;
                        bool sigOk = true;
                        for (int i = 0; i < ps.Length; i++) if (ps[i].ParameterType.Name != spec.Value[i]) { sigOk = false; break; }
                        if (sigOk) matches++;
                    }
                }
                if (matches == 1) contracts++;
                else
                {
                    contractFail++;
                    fails.Add(matches > 1 ? "contract:" + spec.Key + ":ambiguous" + matches : "contract:" + spec.Key);
                    failed++;
                }
            }
            Console.WriteLine($"HOOKS regs={regs} resolved={resolved} hooks={checkedHooks} failed={failed} skipped={skipped} inline={inlineSites} contracts={contracts} uncounted={uncounted}"
                + (fails.Count > 0 ? " [" + string.Join(";", fails) + "]" : ""));
            errors.AddRange(fails.Select(x => "hook:" + x));
        }
        catch (Exception e)
        {
            Console.WriteLine("HOOKS fail " + e.GetBaseException().Message);
            errors.Add("hooks-ex:" + e.GetBaseException().Message);
        }
    }

    // 3.3.95（红队 P1 #9）：V1 卡池/遗物池结构硬校验（离线、不依赖 ModelDb 运行期）。
    // 运行期的实际 AllCards/AllRelics、null=0、期望数量由启动 pool validate 与 t:poolcount 断言。
    // 这里无条件检查：自有卡三稀有度齐全、Basic+Strike / Basic+Defend 标签存在、
    // 池类与 ValidateRuntime 方法存在、遗物类型数 = 池内期望（事件遗物 2 件不入池）。
    static void PoolAudit(List<Type> cardTypes, List<string> errors)
    {
        try
        {
            int common = 0, uncommon = 0, rare = 0, basic = 0, redgod = 0;
            bool strikeBasic = false, defendBasic = false;
            var tagPi = typeof(CardModel).GetProperty("CanonicalTags", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            foreach (var t in cardTypes)
            {
                var c = (Zhiji.ZhijiCard)Activator.CreateInstance(t);
                if (c.RedGod) { redgod++; continue; }
                if (c.Rarity == CardRarity.Common) common++;
                else if (c.Rarity == CardRarity.Uncommon) uncommon++;
                else if (c.Rarity == CardRarity.Rare) rare++;
                else if (c.Rarity == CardRarity.Basic) basic++;
                if (c.Rarity == CardRarity.Basic && tagPi != null)
                {
                    try
                    {
                        var tags = tagPi.GetValue(c) as System.Collections.IEnumerable;
                        if (tags != null)
                            foreach (var x in tags)
                            {
                                string n = x != null ? x.ToString() : "";
                                if (n == "Strike") strikeBasic = true;
                                else if (n == "Defend") defendBasic = true;
                            }
                    }
                    catch { }
                }
            }
            var asm = typeof(Zhiji.ZhijiCard).Assembly;
            int relicTypes = asm.GetTypes().Count(t => !t.IsAbstract && typeof(RelicModel).IsAssignableFrom(t) && t.Namespace == "Zhiji");
            int relicPoolExpected = relicTypes - 2;   // RedGodHeart / UnboundHeart 为事件遗物，不入池
            bool cardPoolType = asm.GetType("Zhiji.ZhijiCardPool") != null;
            bool relicPoolType = asm.GetType("Zhiji.ZhijiRelicPool") != null;
            bool cardValidate = asm.GetType("Zhiji.ZhijiCardPool")?.GetMethod("ValidateRuntime", BindingFlags.Public | BindingFlags.Static) != null;
            bool relicValidate = asm.GetType("Zhiji.ZhijiRelicPool")?.GetMethod("ValidateRuntime", BindingFlags.Public | BindingFlags.Static) != null;
            var problems = new List<string>();
            if (cardTypes.Count != 106) problems.Add("cards(" + cardTypes.Count + "!=106)");
            if (common <= 0) problems.Add("no-common");
            if (uncommon <= 0) problems.Add("no-uncommon");
            if (rare <= 0) problems.Add("no-rare");
            if (!strikeBasic) problems.Add("no-basic-strike");
            if (!defendBasic) problems.Add("no-basic-defend");
            if (redgod != 9) problems.Add("redgod(" + redgod + "!=9)");
            if (!cardPoolType || !relicPoolType) problems.Add("pool-type-missing");
            if (!cardValidate || !relicValidate) problems.Add("pool-validate-missing");
            if (relicPoolExpected != 29) problems.Add("relic-pool(" + relicPoolExpected + "!=29)");
            bool ok = problems.Count == 0;
            Console.WriteLine($"POOL cards={cardTypes.Count} common={common} uncommon={uncommon} rare={rare} basic={basic} redgod={redgod} "
                + $"strikeBasic={(strikeBasic ? 1 : 0)} defendBasic={(defendBasic ? 1 : 0)} relicTypes={relicTypes} relicPool={relicPoolExpected} "
                + $"cardPool={cardPoolType} relicPoolType={relicPoolType} validate={cardValidate && relicValidate} ok={ok}"
                + (problems.Count > 0 ? " PROBLEMS[" + string.Join(",", problems) + "]" : ""));
            errors.AddRange(problems.Select(x => "pool:" + x));
        }
        catch (Exception e)
        {
            Console.WriteLine("POOL fail " + e.GetBaseException().Message);
            errors.Add("pool-ex:" + e.GetBaseException().Message);
        }
    }
}
