using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace AnimStance.Core;

public static class WeaponTables
{
    public static readonly IReadOnlyList<string> CategoryOrder = new[]
    {
        "Unarmed", "OneHandSword", "Dagger", "OneHandAxe", "OneHandMace",
        "TwoHandSword", "TwoHandAxe", "Bow", "Staff", "Crossbow"
    };

    public static readonly IReadOnlyDictionary<string, string> CategoryLabels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["Unarmed"] = "Unarmed",
        ["OneHandSword"] = "One-handed sword",
        ["Dagger"] = "Dagger",
        ["OneHandAxe"] = "One-handed axe",
        ["OneHandMace"] = "One-handed mace",
        ["TwoHandSword"] = "Two-handed sword",
        ["TwoHandAxe"] = "Battleaxe / warhammer",
        ["Bow"] = "Bow",
        ["Staff"] = "Staff",
        ["Crossbow"] = "Crossbow"
    };

    public static IReadOnlyDictionary<int, string> DefaultOarMap { get; } = new Dictionary<int, string>
    {
        [0] = "Unarmed",
        [1] = "OneHandSword",
        [2] = "Dagger",
        [3] = "OneHandAxe",
        [4] = "OneHandMace",
        [5] = "TwoHandSword",
        [6] = "TwoHandAxe",
        [7] = "Bow",
        [8] = "Staff",
        [9] = "Crossbow",
        [10] = "TwoHandAxe"
    };

    public static IReadOnlyDictionary<int, string> DefaultDarMap { get; } = new Dictionary<int, string>
    {
        [0] = "Unarmed",
        [1] = "OneHandSword",
        [2] = "Dagger",
        [3] = "OneHandAxe",
        [4] = "OneHandMace",
        [5] = "TwoHandSword",
        [6] = "TwoHandAxe",
        [7] = "Bow",
        [8] = "Staff"
    };

    public static int CategoryIndex(string cat)
    {
        for (int i = 0; i < CategoryOrder.Count; i++)
            if (CategoryOrder[i] == cat) return i;
        return int.MaxValue;
    }

    /// <summary>
    /// Loads editable weapon_enums.json if provided, otherwise returns the built-in contract tables.
    /// </summary>
    public static (IReadOnlyDictionary<int, string> Oar, IReadOnlyDictionary<int, string> Dar) LoadOrDefault(string? jsonPath)
    {
        if (string.IsNullOrWhiteSpace(jsonPath) || !File.Exists(jsonPath))
            return (DefaultOarMap, DefaultDarMap);

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath, Encoding.UTF8));
            var oar = ReadMap(doc.RootElement, "oar_IsEquippedType_to_category") ?? DefaultOarMap;
            var dar = ReadMap(doc.RootElement, "dar_IsEquippedRightType_to_category") ?? DefaultDarMap;
            return (oar, dar);
        }
        catch
        {
            return (DefaultOarMap, DefaultDarMap);
        }
    }

    private static Dictionary<int, string>? ReadMap(JsonElement root, string sectionName)
    {
        if (!root.TryGetProperty(sectionName, out var sec) || !sec.TryGetProperty("map", out var mapEl))
            return null;
        var dict = new Dictionary<int, string>();
        foreach (var prop in mapEl.EnumerateObject())
        {
            if (int.TryParse(prop.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int key)
                && prop.Value.ValueKind == JsonValueKind.String)
            {
                string? val = prop.Value.GetString();
                if (!string.IsNullOrEmpty(val)) dict[key] = val;
            }
        }
        return dict;
    }
}

public sealed class ReplacerPlan
{
    [JsonPropertyName("path")] public string Path { get; init; } = string.Empty;
    [JsonPropertyName("kind")] public string Kind { get; init; } = string.Empty;
    [JsonPropertyName("categories")] public List<string> Categories { get; init; } = new();
    [JsonPropertyName("slots")] public List<int> Slots { get; init; } = new();
    [JsonPropertyName("selector")] public string Selector { get; init; } = "single";
}

public sealed class CategoryPlan
{
    [JsonPropertyName("slot")] public int Slot { get; init; }
    [JsonPropertyName("effect")] public string Effect { get; init; } = string.Empty;
    [JsonPropertyName("spell")] public string Spell { get; init; } = string.Empty;
    [JsonPropertyName("replacers")] public int Replacers { get; init; }
}

public sealed class AttentionItem
{
    [JsonPropertyName("path")] public string Path { get; init; } = string.Empty;
    [JsonPropertyName("status")] public string Status { get; init; } = string.Empty;
    [JsonPropertyName("reason")] public string Reason { get; init; } = string.Empty;
}

public sealed class IgnoredItem
{
    [JsonPropertyName("path")] public string Path { get; init; } = string.Empty;
    [JsonPropertyName("reason")] public string Reason { get; init; } = string.Empty;
}

public sealed class FragmentPlan
{
    [JsonPropertyName("file")] public string File { get; init; } = string.Empty;
    [JsonPropertyName("text")] public string Text { get; init; } = string.Empty;
}

public sealed class PackPlan
{
    [JsonPropertyName("number")] public int Number { get; init; }
    [JsonPropertyName("modName")] public string ModName { get; init; } = string.Empty;
    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;
    [JsonPropertyName("label")] public string Label { get; init; } = string.Empty;
    [JsonPropertyName("categories")] public Dictionary<string, CategoryPlan> Categories { get; init; } = new();
    [JsonPropertyName("patch")] public List<ReplacerPlan> Patch { get; init; } = new();
    [JsonPropertyName("needsAttention")] public List<AttentionItem> NeedsAttention { get; init; } = new();
    [JsonPropertyName("ignored")] public List<IgnoredItem> Ignored { get; init; } = new();
    [JsonPropertyName("fragment")] public FragmentPlan? Fragment { get; init; }
}

public sealed class BuildPlanResult
{
    [JsonPropertyName("plugin")] public string Plugin { get; init; } = "AnimStanceLE.esp";
    [JsonPropertyName("labelTemplate")] public string LabelTemplate { get; init; } = "{n}. {name}";
    [JsonPropertyName("packs")] public List<PackPlan> Packs { get; init; } = new();
}

public static class ModAnalyzer
{
    private static readonly Regex RxExt = new(@"\.(zip|7z|rar)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex RxNexus = new(@"[-_ ]\d{2,}([-_]\d+)+$", RegexOptions.Compiled);
    private static readonly Regex RxMco = new(@"^\s*MCO[\s_\-:]+", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex RxSlug = new(@"[^a-z0-9]+", RegexOptions.Compiled);
    private static readonly Regex RxDarRight = new(@"(\bNOT\s+)?IsEquippedRightType\s*\(\s*(\d+)\s*\)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex RxDarLeft = new(@"(\bNOT\s+)?IsEquippedLeftType\s*\(\s*(\d+)\s*\)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static string CleanModName(string raw)
    {
        string n = RxExt.Replace(raw, string.Empty);
        n = RxNexus.Replace(n, string.Empty);
        n = RxMco.Replace(n, string.Empty);
        n = n.Trim();
        return string.IsNullOrEmpty(n) ? raw : n;
    }

    public static string DisplayName(string? userName, IEnumerable<string?> oarModLevelNames, string modName)
    {
        if (!string.IsNullOrEmpty(userName)) return userName;
        foreach (var n in oarModLevelNames)
        {
            if (!string.IsNullOrWhiteSpace(n)) return n.Trim();
        }
        return CleanModName(modName);
    }

    public static string Slug(string s)
    {
        string r = RxSlug.Replace(s.ToLowerInvariant(), "-").Trim('-');
        return string.IsNullOrEmpty(r) ? "style" : r;
    }

    private static string? FindDir(string baseDir, params string[] parts)
    {
        string cur = baseDir;
        foreach (string p in parts)
        {
            if (!Directory.Exists(cur)) return null;
            string? next = Directory.GetDirectories(cur)
                .OrderBy(d => Path.GetFileName(d), StringComparer.Ordinal)
                .FirstOrDefault(d => string.Equals(Path.GetFileName(d), p, StringComparison.OrdinalIgnoreCase));
            if (next == null) return null;
            cur = next;
        }
        return cur;
    }

    private static string ReadUtf8Sig(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        return Encoding.UTF8.GetString(bytes);
    }

    private static void CollectOarTypes(JsonElement conds, List<int> right, List<int> left, bool negated = false)
    {
        if (conds.ValueKind != JsonValueKind.Array) return;
        foreach (var c in conds.EnumerateArray())
        {
            if (c.ValueKind != JsonValueKind.Object) continue;
            bool neg = negated || (c.TryGetProperty("negated", out var negEl) && negEl.ValueKind == JsonValueKind.True);

            if (!neg
                && c.TryGetProperty("condition", out var condEl)
                && condEl.ValueKind == JsonValueKind.String
                && condEl.GetString() == "IsEquippedType"
                && c.TryGetProperty("Type", out var typeObj)
                && typeObj.ValueKind == JsonValueKind.Object
                && typeObj.TryGetProperty("value", out var valEl))
            {
                int? v = null;
                if (valEl.ValueKind == JsonValueKind.Number)
                {
                    if (valEl.TryGetInt32(out int iv)) v = iv;
                    else if (valEl.TryGetDouble(out double dv)) v = (int)dv;
                }
                if (v.HasValue)
                {
                    bool isLeft = c.TryGetProperty("Left hand", out var lhEl) && lhEl.ValueKind == JsonValueKind.True;
                    if (isLeft) left.Add(v.Value);
                    else right.Add(v.Value);
                }
            }

            if (c.TryGetProperty("Conditions", out var sub1) && sub1.ValueKind == JsonValueKind.Array)
                CollectOarTypes(sub1, right, left, neg);
            if (c.TryGetProperty("conditions", out var sub2) && sub2.ValueKind == JsonValueKind.Array)
                CollectOarTypes(sub2, right, left, neg);
        }
    }

    private static (List<string> Cats, string Reason) Classify(
        List<int> right,
        List<int> left,
        IReadOnlyDictionary<int, string> table)
    {
        var cats = new HashSet<string>(right.Where(table.ContainsKey).Select(t => table[t]));
        if (cats.Count == 0)
            cats = new HashSet<string>(left.Where(table.ContainsKey).Select(t => table[t]));

        if (cats.Count > 0)
        {
            var sorted = cats.OrderBy(WeaponTables.CategoryIndex).ToList();
            return (sorted, string.Empty);
        }

        var seen = right.Concat(left).Distinct().OrderBy(x => x).ToList();
        if (seen.Count == 0)
            return (new List<string>(), "no weapon type condition");

        string seenStr = "[" + string.Join(", ", seen) + "]";
        return (new List<string>(), $"weapon type(s) {seenStr} are not a right-hand weapon (shield, spell, torch...)");
    }

    private static IEnumerable<(string Folder, string[] Files)> WalkSorted(string root)
    {
        var files = Directory.GetFiles(root).OrderBy(f => Path.GetFileName(f), StringComparer.Ordinal).ToArray();
        yield return (root, files);
        foreach (string sub in Directory.GetDirectories(root).OrderBy(d => Path.GetFileName(d), StringComparer.Ordinal))
        {
            foreach (var item in WalkSorted(sub))
                yield return item;
        }
    }

    private sealed record AnalyzedReplacer(string Path, string Kind, string Status, string Reason, List<string> Categories);

    public static BuildPlanResult BuildPlan(
        IEnumerable<(string Folder, string ModName, string? UserName)> mods,
        IEnumerable<int>? usedSlots = null,
        int firstPackNumber = 1,
        string labelTemplate = "{n}. {name}",
        string plugin = "AnimStanceLE.esp",
        int maxSlots = SlotPool.DefaultSlotCount,
        IReadOnlyDictionary<int, string>? oarMap = null,
        IReadOnlyDictionary<int, string>? darMap = null)
    {
        oarMap ??= WeaponTables.DefaultOarMap;
        darMap ??= WeaponTables.DefaultDarMap;

        var used = new HashSet<int>(usedSlots ?? new[] { 1, 2 });
        int number = firstPackNumber;
        var plan = new BuildPlanResult
        {
            Plugin = plugin,
            LabelTemplate = labelTemplate
        };

        foreach (var (folder, modName, userName) in mods)
        {
            string modRoot = Path.GetFullPath(folder);
            string baseDir = modRoot;
            if (FindDir(baseDir, "meshes") == null && FindDir(baseDir, "Data", "meshes") != null)
                baseDir = FindDir(baseDir, "Data")!;

            string? anims = FindDir(baseDir, "meshes", "actors", "character", "animations");
            var replacers = new List<AnalyzedReplacer>();
            var ignored = new List<IgnoredItem>();
            var modLevelNames = new List<string?>();

            if (anims != null)
            {
                string? oarDir = FindDir(anims, "OpenAnimationReplacer");
                if (oarDir != null)
                {
                    foreach (string root in Directory.GetDirectories(oarDir).OrderBy(d => Path.GetFileName(d), StringComparer.Ordinal))
                    {
                        string rootFull = Path.GetFullPath(root);
                        foreach (var (curFolder, files) in WalkSorted(root))
                        {
                            var low = new Dictionary<string, string>(StringComparer.Ordinal);
                            foreach (string f in files)
                            {
                                string fn = Path.GetFileName(f);
                                low[fn.ToLowerInvariant()] = fn;
                            }

                            if (!low.ContainsKey("config.json") && !low.ContainsKey("user.json"))
                                continue;

                            string relDir = Path.GetRelativePath(baseDir, curFolder).Replace('\\', '/');

                            if (string.Equals(Path.GetFullPath(curFolder), rootFull, StringComparison.OrdinalIgnoreCase))
                            {
                                if (low.TryGetValue("config.json", out string? modCfgName))
                                {
                                    try
                                    {
                                        using var doc = JsonDocument.Parse(ReadUtf8Sig(Path.Combine(curFolder, modCfgName)));
                                        if (doc.RootElement.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String)
                                            modLevelNames.Add(nameEl.GetString());
                                    }
                                    catch
                                    {
                                        // Ignore unreadable mod-level metadata
                                    }
                                }
                                string cfgFile = low.TryGetValue("config.json", out var cfn) ? cfn : "config.json";
                                ignored.Add(new IgnoredItem
                                {
                                    Path = $"{relDir}/{cfgFile}",
                                    Reason = "mod-level config (name/author), not a replacer"
                                });
                                continue;
                            }

                            string eff = low.TryGetValue("user.json", out string? ufn) ? ufn : low["config.json"];
                            string relPath = $"{relDir}/{eff}";
                            try
                            {
                                using var doc = JsonDocument.Parse(ReadUtf8Sig(Path.Combine(curFolder, eff)));
                                var right = new List<int>();
                                var left = new List<int>();
                                if (doc.RootElement.TryGetProperty("conditions", out var conds))
                                    CollectOarTypes(conds, right, left);

                                var (cats, why) = Classify(right, left, oarMap);
                                replacers.Add(new AnalyzedReplacer(relPath, "oar", cats.Count > 0 ? "ok" : "unclassified", why, cats));
                            }
                            catch (Exception ex)
                            {
                                string msg = ex.Message.Length > 60 ? ex.Message[..60] : ex.Message;
                                replacers.Add(new AnalyzedReplacer(relPath, "oar", "unreadable", msg, new List<string>()));
                            }
                        }
                    }
                }

                string? darDir = FindDir(anims, "DynamicAnimationReplacer", "_CustomConditions");
                if (darDir != null)
                {
                    foreach (var (curFolder, files) in WalkSorted(darDir))
                    {
                        var low = new Dictionary<string, string>(StringComparer.Ordinal);
                        foreach (string f in files)
                        {
                            string fn = Path.GetFileName(f);
                            low[fn.ToLowerInvariant()] = fn;
                        }
                        if (!low.TryGetValue("_conditions.txt", out string? condFile))
                            continue;

                        string fullFile = Path.Combine(curFolder, condFile);
                        string relPath = Path.GetRelativePath(baseDir, fullFile).Replace('\\', '/');
                        string txt = ReadUtf8Sig(fullFile);

                        var bodyLines = txt.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None)
                            .Where(l => !l.TrimStart().StartsWith(';'));
                        string body = string.Join("\n", bodyLines);
                        bool hasOr = TextPatcher.DarHasOr(body);

                        var right = new List<int>();
                        foreach (Match m in RxDarRight.Matches(body))
                        {
                            if (!m.Groups[1].Success && int.TryParse(m.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
                                right.Add(v);
                        }
                        var left = new List<int>();
                        foreach (Match m in RxDarLeft.Matches(body))
                        {
                            if (!m.Groups[1].Success && int.TryParse(m.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
                                left.Add(v);
                        }

                        var (cats, why) = Classify(right, left, darMap);
                        if (cats.Count > 0 && hasOr)
                        {
                            replacers.Add(new AnalyzedReplacer(relPath, "dar", "refused", "contains OR: DAR grouping must be edited by hand", cats));
                        }
                        else
                        {
                            replacers.Add(new AnalyzedReplacer(relPath, "dar", cats.Count > 0 ? "ok" : "unclassified", why, cats));
                        }
                    }
                }
            }

            string displayName = DisplayName(userName, modLevelNames, modName);
            var patchOk = replacers.Where(r => r.Status == "ok").ToList();
            var packCats = patchOk
                .SelectMany(r => r.Categories)
                .Distinct()
                .OrderBy(WeaponTables.CategoryIndex)
                .ToList();

            var allocated = new Dictionary<string, int>();
            foreach (string c in packCats)
            {
                int freeSlot = 0;
                for (int i = 1; i <= maxSlots; i++)
                {
                    if (!used.Contains(i))
                    {
                        freeSlot = i;
                        break;
                    }
                }
                if (freeSlot == 0)
                    throw new InvalidOperationException("no free selector slot");
                used.Add(freeSlot);
                allocated[c] = freeSlot;
            }

            string label = labelTemplate
                .Replace("{n}", number.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                .Replace("{name}", displayName, StringComparison.Ordinal);

            var reps = new List<ReplacerPlan>();
            foreach (var r in patchOk)
            {
                var ss = r.Categories.Select(c => allocated[c]).ToList();
                reps.Add(new ReplacerPlan
                {
                    Path = r.Path,
                    Kind = r.Kind,
                    Categories = r.Categories,
                    Slots = ss,
                    Selector = ss.Count == 1 ? "single" : "or"
                });
            }

            FragmentPlan? fragment = null;
            if (packCats.Count > 0)
            {
                var fragLines = new List<string>
                {
                    "; AnimStance Patcher fragment. Remove it with the patcher, not by hand.",
                    $"; pack: {number}",
                    $"; name: {displayName}",
                    $"; plugin: {plugin}"
                };
                foreach (var r in reps)
                    fragLines.Add($"; patched: {r.Path}");

                foreach (string c in packCats)
                {
                    int slot = allocated[c];
                    uint spellId = SlotPool.SlotSpell(slot, maxSlots);
                    fragLines.Add($"[Category.{c}]");
                    fragLines.Add($"Label={WeaponTables.CategoryLabels[c]}");
                    fragLines.Add("Style0=Default (MCO)|0");
                    fragLines.Add($"Style{slot}={label}|0x{spellId:X}");
                }

                fragment = new FragmentPlan
                {
                    File = $"pack{number:D3}-{Slug(displayName)}.ini",
                    Text = string.Join("\n", fragLines) + "\n"
                };
            }

            var catDict = new Dictionary<string, CategoryPlan>();
            foreach (string c in packCats)
            {
                int slot = allocated[c];
                catDict[c] = new CategoryPlan
                {
                    Slot = slot,
                    Effect = $"0x{SlotPool.SlotEffect(slot, maxSlots):X}",
                    Spell = $"0x{SlotPool.SlotSpell(slot, maxSlots):X}",
                    Replacers = reps.Count(r => r.Categories.Contains(c))
                };
            }

            plan.Packs.Add(new PackPlan
            {
                Number = number,
                ModName = modName,
                Name = displayName,
                Label = label,
                Categories = catDict,
                Patch = reps,
                NeedsAttention = replacers
                    .Where(r => r.Status != "ok")
                    .Select(r => new AttentionItem { Path = r.Path, Status = r.Status, Reason = r.Reason })
                    .ToList(),
                Ignored = ignored,
                Fragment = fragment
            });

            number++;
        }

        return plan;
    }
}
