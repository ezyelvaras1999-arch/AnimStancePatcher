using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace AnimStance.Core;

public sealed record RegisteredStyle(
    int Slot,
    uint SpellFormId,
    uint EffectFormId,
    string CategoryId,
    string StyleName,
    string SourceFile,
    int? PackNumber,
    string FullFilePath = "");

public sealed class RegistrySnapshot
{
    public string PluginName { get; init; } = "AnimStanceLE.esp";
    public IReadOnlyList<RegisteredStyle> Styles { get; init; } = Array.Empty<RegisteredStyle>();
    public IReadOnlySet<int> UsedSlots { get; init; } = new HashSet<int>();
    public IReadOnlySet<string> PatchedPaths { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    public int NextPackNumber { get; init; } = 1;
    public int FreeSlotCount => Math.Max(0, SlotPool.DefaultSlotCount - UsedSlots.Count);
}

/// <summary>
/// Reads AnimStance.ini and all fragments in AnimStance.d/*.ini across one or more Data/mod folders
/// so the patcher knows which slots, spells, and pack numbers are already registered in the KHA-OS menu.
/// </summary>
public static class StanceRegistry
{
    private static readonly Regex RxStyle = new(@"^Style(\d+)\s*=\s*(.+?)\|\s*(0x[0-9a-fA-F]+|\d+)\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex RxPackComment = new(@"^;\s*pack:\s*(\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex RxPatchedComment = new(@"^;\s*patched:\s*(.+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex RxPackFile = new(@"^pack(\d+)-", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static string NormalizeRelativePath(string relPath)
    {
        return relPath.Trim().Replace('\\', '/').TrimStart('/');
    }

    public static RegistrySnapshot Scan(params string?[] dataOrModRoots)
    {
        string plugin = "AnimStanceLE.esp";
        var styles = new List<RegisteredStyle>();
        var usedSlots = new HashSet<int>();
        var patchedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int maxPackNumber = 0;

        var seenFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string? root in dataOrModRoots)
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
                continue;

            string fullRoot = Path.GetFullPath(root);
            string baseDir = Directory.Exists(Path.Combine(fullRoot, "Data"))
                ? Path.Combine(fullRoot, "Data")
                : fullRoot;

            var candidatePluginDirs = new List<string>();
            string directPluginsDir = Path.Combine(baseDir, "SKSE", "Plugins");
            if (Directory.Exists(directPluginsDir))
                candidatePluginDirs.Add(directPluginsDir);

            // Support MO2 / Vortex "mods" root by checking immediate child mod folders too
            try
            {
                foreach (string child in Directory.EnumerateDirectories(fullRoot).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
                {
                    string childBase = Directory.Exists(Path.Combine(child, "Data"))
                        ? Path.Combine(child, "Data")
                        : child;
                    string childPlugins = Path.Combine(childBase, "SKSE", "Plugins");
                    if (Directory.Exists(childPlugins))
                        candidatePluginDirs.Add(childPlugins);
                }
            }
            catch { }

            foreach (string pluginsDir in candidatePluginDirs)
            {
                string mainIni = Path.Combine(pluginsDir, "AnimStance.ini");
                if (File.Exists(mainIni) && seenFiles.Add(mainIni))
                {
                    ParseIniFile(mainIni, isFragment: false, ref plugin, styles, usedSlots, patchedPaths, ref maxPackNumber);
                }

                string fragDir = Path.Combine(pluginsDir, "AnimStance.d");
                if (Directory.Exists(fragDir))
                {
                    foreach (string iniFile in Directory.GetFiles(fragDir, "*.ini").OrderBy(f => Path.GetFileName(f), StringComparer.Ordinal))
                    {
                        if (seenFiles.Add(iniFile))
                        {
                            ParseIniFile(iniFile, isFragment: true, ref plugin, styles, usedSlots, patchedPaths, ref maxPackNumber);
                        }
                    }
                }
            }
        }

        return new RegistrySnapshot
        {
            PluginName = plugin,
            Styles = styles,
            UsedSlots = usedSlots,
            PatchedPaths = patchedPaths,
            NextPackNumber = maxPackNumber + 1
        };
    }

    private static void ParseIniFile(
        string filePath,
        bool isFragment,
        ref string plugin,
        List<RegisteredStyle> styles,
        HashSet<int> usedSlots,
        HashSet<string> patchedPaths,
        ref int maxPackNumber)
    {
        string fileName = Path.GetFileName(filePath);
        int? packNum = null;
        var mFile = RxPackFile.Match(fileName);
        if (mFile.Success && int.TryParse(mFile.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int fnPack))
        {
            packNum = fnPack;
            if (fnPack > maxPackNumber) maxPackNumber = fnPack;
        }

        string section = string.Empty;
        string currentCategory = string.Empty;

        foreach (string rawLine in File.ReadAllLines(filePath, Encoding.UTF8))
        {
            string line = rawLine.Trim();
            if (line.Length == 0) continue;

            if (line.StartsWith(';') || line.StartsWith('#'))
            {
                var mp = RxPackComment.Match(line);
                if (mp.Success && int.TryParse(mp.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int cPack))
                {
                    packNum = cPack;
                    if (cPack > maxPackNumber) maxPackNumber = cPack;
                }
                var mpath = RxPatchedComment.Match(line);
                if (mpath.Success)
                {
                    string norm = NormalizeRelativePath(mpath.Groups[1].Value);
                    if (!string.IsNullOrEmpty(norm))
                        patchedPaths.Add(norm);
                }
                continue;
            }

            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                section = line[1..^1].Trim();
                currentCategory = section.StartsWith("Category.", StringComparison.OrdinalIgnoreCase)
                    ? section["Category.".Length..].Trim()
                    : string.Empty;
                continue;
            }

            if (!isFragment && section.Equals("General", StringComparison.OrdinalIgnoreCase))
            {
                int eq = line.IndexOf('=');
                if (eq > 0)
                {
                    string k = line[..eq].Trim();
                    string v = line[(eq + 1)..].Trim();
                    if (k.Equals("Plugin", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(v))
                        plugin = v;
                }
                continue;
            }

            if (!string.IsNullOrEmpty(currentCategory))
            {
                var ms = RxStyle.Match(line);
                if (ms.Success && SlotPool.TryParseHexOrDec(ms.Groups[3].Value, out uint spellId) && spellId != 0)
                {
                    int slot = SlotPool.SlotFromSpell(spellId);
                    if (slot > 0)
                    {
                        usedSlots.Add(slot);
                        styles.Add(new RegisteredStyle(
                            Slot: slot,
                            SpellFormId: spellId,
                            EffectFormId: SlotPool.SlotEffect(slot),
                            CategoryId: currentCategory,
                            StyleName: ms.Groups[2].Value.Trim(),
                            SourceFile: fileName,
                            PackNumber: packNum,
                            FullFilePath: filePath));
                    }
                }
            }
        }
    }

    public static int AllocateNextFreeSlot(ISet<int> usedSlots, int maxSlots = SlotPool.DefaultSlotCount)
    {
        for (int s = 1; s <= maxSlots; s++)
        {
            if (!usedSlots.Contains(s))
            {
                usedSlots.Add(s);
                return s;
            }
        }
        throw new InvalidOperationException($"Todos os {maxSlots} slots do AnimStanceLE.esp já estão ocupados.");
    }

    /// <summary>
    /// Writes a fragment file into &lt;outputDataRoot&gt;/SKSE/Plugins/AnimStance.d/ so the KHA-OS menu loads it.
    /// </summary>
    public record SpecificWeaponsRules(List<string> Plugins, List<string> WeaponRefs, List<string> Names);

    public static SpecificWeaponsRules ReadSpecificWeaponsFragment(string outputDataRoot)
    {
        var plugins = new List<string>();
        var refs = new List<string>();
        var names = new List<string>();
        if (string.IsNullOrWhiteSpace(outputDataRoot))
            return new SpecificWeaponsRules(plugins, refs, names);

        string fullPath = Path.Combine(Path.GetFullPath(outputDataRoot), "SKSE", "Plugins", "AnimStance.d", "specific_weapons.ini");
        if (!File.Exists(fullPath))
            return new SpecificWeaponsRules(plugins, refs, names);

        foreach (string raw in File.ReadAllLines(fullPath, Encoding.UTF8))
        {
            string line = raw.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith(";") || line.StartsWith("#") || line.StartsWith("[")) continue;
            int eq = line.IndexOf('=');
            if (eq > 0)
            {
                string k = line.Substring(0, eq).Trim();
                string v = line.Substring(eq + 1).Trim();
                if (string.IsNullOrEmpty(v)) continue;
                if (k.Equals("Plugin", StringComparison.OrdinalIgnoreCase)) plugins.Add(v);
                else if (k.Equals("Name", StringComparison.OrdinalIgnoreCase)) names.Add(v);
                else refs.Add(v);
            }
            else
            {
                if (line.Contains('|')) refs.Add(line);
                else if (line.EndsWith(".esp", StringComparison.OrdinalIgnoreCase) ||
                         line.EndsWith(".esm", StringComparison.OrdinalIgnoreCase) ||
                         line.EndsWith(".esl", StringComparison.OrdinalIgnoreCase)) plugins.Add(line);
                else names.Add(line);
            }
        }
        return new SpecificWeaponsRules(plugins, refs, names);
    }

    public static string SaveSpecificWeaponsFragment(
        string outputDataRoot,
        IEnumerable<string> plugins,
        IEnumerable<string> weaponRefs,
        IEnumerable<string>? weaponNames = null)
    {
        string fragDir = Path.Combine(Path.GetFullPath(outputDataRoot), "SKSE", "Plugins", "AnimStance.d");
        Directory.CreateDirectory(fragDir);
        string fullPath = Path.Combine(fragDir, "specific_weapons.ini");

        var pSet = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var rSet = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var nSet = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in plugins) { var s = (p ?? "").Trim(); if (!string.IsNullOrEmpty(s)) pSet.Add(s); }
        foreach (var r in weaponRefs) { var s = (r ?? "").Trim(); if (!string.IsNullOrEmpty(s)) rSet.Add(s); }
        if (weaponNames != null)
            foreach (var n in weaponNames) { var s = (n ?? "").Trim(); if (!string.IsNullOrEmpty(s)) nSet.Add(s); }

        var lines = new List<string>
        {
            "; AnimStance specific weapon auto-registry (zero ESP slots used).",
            "[SpecificWeapons]"
        };
        foreach (string p in pSet) lines.Add($"Plugin={p}");
        foreach (string r in rSet) lines.Add($"Weapon={r}");
        foreach (string n in nSet) lines.Add($"Name={n}");

        File.WriteAllText(fullPath, string.Join("\n", lines) + "\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return fullPath;
    }

    public static string WriteSpecificWeaponsFragment(
        string outputDataRoot,
        IEnumerable<string> pluginFormSpecs,
        IEnumerable<string>? weaponNames = null,
        IEnumerable<string>? wholePlugins = null)
    {
        var cur = ReadSpecificWeaponsFragment(outputDataRoot);
        var plugins = new List<string>(cur.Plugins);
        var refs = new List<string>(cur.WeaponRefs);
        var names = new List<string>(cur.Names);
        if (wholePlugins != null) plugins.AddRange(wholePlugins);
        if (pluginFormSpecs != null) refs.AddRange(pluginFormSpecs);
        if (weaponNames != null) names.AddRange(weaponNames);
        return SaveSpecificWeaponsFragment(outputDataRoot, plugins, refs, names);
    }

    public static string WriteFragment(
        string outputDataRoot,
        int packNumber,
        string styleName,
        string categoryId,
        int slot,
        string plugin = "AnimStanceLE.esp",
        IEnumerable<string>? patchedRelativePaths = null,
        int existingStylesInCategory = 0)
    {
        string fragDir = Path.Combine(Path.GetFullPath(outputDataRoot), "SKSE", "Plugins", "AnimStance.d");
        Directory.CreateDirectory(fragDir);

        uint spellId = SlotPool.SlotSpell(slot);
        uint effectId = SlotPool.SlotEffect(slot);
        string catLabel = WeaponTables.CategoryLabels.TryGetValue(categoryId, out var lbl) ? lbl : categoryId;
        string label = $"{packNumber}. {styleName}";

        var lines = new List<string>
        {
            "; AnimStance Patcher fragment - lido automaticamente pelo menu KHA-OS.",
            $"; pack: {packNumber}",
            $"; name: {styleName}",
            $"; plugin: {plugin}",
            $"; slot: {slot} (effect=0x{effectId:X}, spell=0x{spellId:X})"
        };

        if (patchedRelativePaths != null)
        {
            foreach (string p in patchedRelativePaths)
                lines.Add($"; patched: {p}");
        }

        int styleIndex = existingStylesInCategory + 1;
        lines.Add($"[Category.{categoryId}]");
        lines.Add($"Label={catLabel}");

        lines.Add($"Style{styleIndex}={label}|0x{spellId:X}");

        string fileName = $"pack{packNumber:D3}-{ModAnalyzer.Slug(styleName)}.ini";
        string fullPath = Path.Combine(fragDir, fileName);
        File.WriteAllText(fullPath, string.Join("\n", lines) + "\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return fullPath;
    }

    /// <summary>
    /// Updates the weapon class (category) and/or display name of an already-registered fragment in AnimStance.d.
    /// </summary>
    public static bool UpdateFragmentCategoryAndName(RegisteredStyle style, string newCategoryId, string newStyleName)
    {
        if (string.IsNullOrWhiteSpace(style.FullFilePath) || !File.Exists(style.FullFilePath))
            return false;

        string catLabel = WeaponTables.CategoryLabels.TryGetValue(newCategoryId, out var lbl) ? lbl : newCategoryId;
        var lines = File.ReadAllLines(style.FullFilePath, Encoding.UTF8).ToList();
        bool inTargetSection = false;
        bool updatedHeader = false;
        bool updatedLabel = false;

        for (int i = 0; i < lines.Count; i++)
        {
            string trimmed = lines[i].Trim();
            if (trimmed.StartsWith("; name:", StringComparison.OrdinalIgnoreCase))
            {
                lines[i] = $"; name: {newStyleName}";
                continue;
            }
            if (trimmed.StartsWith("[Category.", StringComparison.OrdinalIgnoreCase) && trimmed.EndsWith(']'))
            {
                string secCat = trimmed["[Category.".Length..^1].Trim();
                if (secCat.Equals(style.CategoryId, StringComparison.OrdinalIgnoreCase) && !updatedHeader)
                {
                    lines[i] = $"[Category.{newCategoryId}]";
                    inTargetSection = true;
                    updatedHeader = true;
                    continue;
                }
                inTargetSection = false;
                continue;
            }
            if (inTargetSection)
            {
                if (trimmed.StartsWith("Label=", StringComparison.OrdinalIgnoreCase) && !updatedLabel)
                {
                    lines[i] = $"Label={catLabel}";
                    updatedLabel = true;
                    continue;
                }
                var ms = RxStyle.Match(trimmed);
                if (ms.Success && SlotPool.TryParseHexOrDec(ms.Groups[3].Value, out uint sid) && sid == style.SpellFormId)
                {
                    lines[i] = $"Style{ms.Groups[1].Value}={newStyleName}|0x{style.SpellFormId:X}";
                }
            }
        }

        if (!updatedHeader) return false;
        File.WriteAllText(style.FullFilePath, string.Join("\n", lines) + "\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return true;
    }

    /// <summary>
    /// Removes a fragment file from AnimStance.d and returns any "; patched:" relative paths it recorded.
    /// </summary>
    public static bool IsBasePack(RegisteredStyle style)
    {
        if (style.PackNumber is >= 1 and <= 17) return true;
        string src = style.SourceFile ?? string.Empty;
        return src.Contains("er-moveset", StringComparison.OrdinalIgnoreCase)
            || src.Contains("animatedarmoury", StringComparison.OrdinalIgnoreCase);
    }

    public static List<string> RemoveFragment(RegisteredStyle style)
    {
        var patched = new List<string>();
        if (string.IsNullOrWhiteSpace(style.FullFilePath) || !File.Exists(style.FullFilePath))
            return patched;

        foreach (string rawLine in File.ReadAllLines(style.FullFilePath, Encoding.UTF8))
        {
            var m = RxPatchedComment.Match(rawLine.Trim());
            if (m.Success)
            {
                string norm = NormalizeRelativePath(m.Groups[1].Value);
                if (!string.IsNullOrEmpty(norm)) patched.Add(norm);
            }
        }
        File.Delete(style.FullFilePath);
        return patched;
    }
}
