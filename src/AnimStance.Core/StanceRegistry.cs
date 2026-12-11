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
    int? PackNumber);

public sealed class RegistrySnapshot
{
    public string PluginName { get; init; } = "AnimStanceLE.esp";
    public IReadOnlyList<RegisteredStyle> Styles { get; init; } = Array.Empty<RegisteredStyle>();
    public IReadOnlySet<int> UsedSlots { get; init; } = new HashSet<int>();
    public int NextPackNumber { get; init; } = 1;
    public int FreeSlotCount => Math.Max(0, SlotPool.DefaultSlotCount - UsedSlots.Count);
}

/// <summary>
/// Reads AnimStance.ini and all fragments in AnimStance.d/*.ini across one or more Data/mod folders
/// so the patcher knows which slots, spells, and pack numbers are already registered in the KHA-OS menu.
/// </summary>
public static class StanceRegistry
{
    public static readonly IReadOnlyList<(int Slot, int PackNumber, string CategoryId, string StyleName)> BuiltInDefaultPacks = new[]
    {
        (1,  1,  "Unarmed",      "ER Moveset Unarmed"),
        (2,  2,  "OneHandSword", "ER Moveset Sword 1H"),
        (3,  3,  "OneHandSword", "ER Moveset Dual Sword"),
        (4,  4,  "Dagger",       "ER Moveset Dagger"),
        (5,  5,  "Dagger",       "ER Moveset Dual Dagger"),
        (6,  6,  "OneHandAxe",   "ER Moveset Axe 1H"),
        (7,  7,  "OneHandAxe",   "ER Moveset Dual Axe"),
        (8,  8,  "OneHandMace",  "ER Moveset Mace 1H"),
        (9,  9,  "TwoHandSword", "ER Moveset Greatsword 2H"),
        (10, 10, "TwoHandAxe",   "ER Moveset Battleaxe 2H"),
        (11, 11, "TwoHandAxe",   "ER Moveset Warhammer 2H"),
        (12, 12, "TwoHandAxe",   "AnimatedArmoury CrossNaginata"),
        (13, 13, "TwoHandSword", "AnimatedArmoury Lance"),
        (14, 14, "TwoHandAxe",   "AnimatedArmoury Twinblades"),
        (15, 15, "OneHandSword", "AnimatedArmoury Rapier"),
        (16, 16, "OneHandSword", "AnimatedArmoury Dual Rapier"),
        (17, 17, "Dagger",       "AnimatedArmoury Beastclaws"),
    };

    public static IReadOnlyList<int> DefaultUsedSlots { get; } =
        BuiltInDefaultPacks.Select(p => p.Slot).ToArray();

    public const int DefaultNextPackNumber = 18;

    private static readonly Regex RxStyle = new(@"^Style(\d+)\s*=\s*(.+?)\|\s*(0x[0-9a-fA-F]+|\d+)\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex RxPackComment = new(@"^;\s*pack:\s*(\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex RxPackFile = new(@"^pack(\d+)-", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static RegistrySnapshot Scan(params string?[] dataOrModRoots)
    {
        string plugin = "AnimStanceLE.esp";
        var styles = new List<RegisteredStyle>();
        var usedSlots = new HashSet<int>();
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

            string pluginsDir = Path.Combine(baseDir, "SKSE", "Plugins");
            if (!Directory.Exists(pluginsDir))
                continue;

            string mainIni = Path.Combine(pluginsDir, "AnimStance.ini");
            if (File.Exists(mainIni) && seenFiles.Add(mainIni))
            {
                ParseIniFile(mainIni, isFragment: false, ref plugin, styles, usedSlots, ref maxPackNumber);
            }

            string fragDir = Path.Combine(pluginsDir, "AnimStance.d");
            if (Directory.Exists(fragDir))
            {
                foreach (string iniFile in Directory.GetFiles(fragDir, "*.ini").OrderBy(f => Path.GetFileName(f), StringComparer.Ordinal))
                {
                    if (seenFiles.Add(iniFile))
                    {
                        ParseIniFile(iniFile, isFragment: true, ref plugin, styles, usedSlots, ref maxPackNumber);
                    }
                }
            }
        }

        foreach (var (slot, packNum, catId, styleName) in BuiltInDefaultPacks)
        {
            if (!usedSlots.Contains(slot))
            {
                usedSlots.Add(slot);
                styles.Add(new RegisteredStyle(
                    Slot: slot,
                    SpellFormId: SlotPool.SlotSpell(slot),
                    EffectFormId: SlotPool.SlotEffect(slot),
                    CategoryId: catId,
                    StyleName: styleName,
                    SourceFile: $"[built-in] pack{packNum:D3}-{ModAnalyzer.Slug(styleName)}.ini",
                    PackNumber: packNum));
            }
            if (packNum > maxPackNumber)
                maxPackNumber = packNum;
        }

        return new RegistrySnapshot
        {
            PluginName = plugin,
            Styles = styles,
            UsedSlots = usedSlots,
            NextPackNumber = maxPackNumber + 1
        };
    }

    private static void ParseIniFile(
        string filePath,
        bool isFragment,
        ref string plugin,
        List<RegisteredStyle> styles,
        HashSet<int> usedSlots,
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
                            PackNumber: packNum));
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
        if (styleIndex == 1)
        {
            lines.Add("Style1=Default (MCO)|0");
            styleIndex = 2;
        }
        lines.Add($"Style{styleIndex}={label}|0x{spellId:X}");

        string fileName = $"pack{packNumber:D3}-{ModAnalyzer.Slug(styleName)}.ini";
        string fullPath = Path.Combine(fragDir, fileName);
        File.WriteAllText(fullPath, string.Join("\n", lines) + "\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return fullPath;
    }
}
