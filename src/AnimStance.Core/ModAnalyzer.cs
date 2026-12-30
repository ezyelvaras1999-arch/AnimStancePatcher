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
        "Unarmed",
        "OneHandSword", "DualSword", "SwordShield", "SwordMagic",
        "Dagger", "DualDagger", "DaggerShield", "DaggerMagic",
        "OneHandAxe", "DualAxe", "AxeShield", "AxeMagic",
        "OneHandMace", "DualMace", "MaceShield", "MaceMagic",
        "TwoHandSword", "TwoHandAxe", "TwoHandWarhammer",
        "Bow", "Staff", "Crossbow",
        "AARapier", "AADualRapier", "AAPike", "AAHalberd", "AAQtrStaff", "AAClaw"
    };

    public static readonly IReadOnlyDictionary<string, string> CategoryLabels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["Unarmed"] = "Unarmed",
        ["OneHandSword"] = "Sword 1H",
        ["DualSword"] = "Dual Sword",
        ["SwordShield"] = "Sword + Shield",
        ["SwordMagic"] = "Sword + Magic",
        ["Dagger"] = "Dagger 1H",
        ["DualDagger"] = "Dual Dagger",
        ["DaggerShield"] = "Dagger + Shield",
        ["DaggerMagic"] = "Dagger + Magic",
        ["OneHandAxe"] = "Axe 1H",
        ["DualAxe"] = "Dual Axe",
        ["AxeShield"] = "Axe + Shield",
        ["AxeMagic"] = "Axe + Magic",
        ["OneHandMace"] = "Mace 1H",
        ["DualMace"] = "Dual Mace",
        ["MaceShield"] = "Mace + Shield",
        ["MaceMagic"] = "Mace + Magic",
        ["TwoHandSword"] = "Greatsword 2H",
        ["TwoHandAxe"] = "Battleaxe 2H",
        ["TwoHandWarhammer"] = "Warhammer 2H",
        ["Bow"] = "Bow",
        ["Staff"] = "Staff",
        ["Crossbow"] = "Crossbow",
        ["AARapier"] = "AA Rapier 1H",
        ["AADualRapier"] = "AA Dual Rapier",
        ["AAPike"] = "AA Spear / Pike",
        ["AAHalberd"] = "AA Halberd",
        ["AAQtrStaff"] = "AA Quarterstaff",
        ["AAClaw"] = "AA Claws"
    };

    // OAR IsEquippedType values (LE & SE):
    // 0=HandToHand, 1=Sword, 2=Dagger, 3=WarAxe, 4=Mace, 5=Greatsword, 6=Battleaxe, 7=Bow, 8=Staff, 9=Crossbow, 10=Warhammer
    // Values >= 11 (spells, scrolls, shields, torches, etc.) are intentionally excluded from right-hand weapon classes.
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
        [10] = "TwoHandWarhammer"
    };

    // DAR IsEquippedRightType values (LE & SE):
    // 0=HandToHand, 1=Sword, 2=Dagger, 3=WarAxe, 4=Mace, 5=Greatsword, 6=Battleaxe/Warhammer, 7=Bow, 8=Staff, 9=Crossbow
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
        [8] = "Staff",
        [9] = "Crossbow"
    };

    public static int CategoryIndex(string cat)
    {
        for (int i = 0; i < CategoryOrder.Count; i++)
            if (CategoryOrder[i] == cat) return i;
        return int.MaxValue;
    }

    public static string ShortLabelForWeaponCode(int code, bool isOar, string? hintText = null)
    {
        if (code == 6 || code == 10)
        {
            if (isOar && code == 10) return "Warhammer 2H";
            if (!string.IsNullOrWhiteSpace(hintText) &&
                (hintText.Contains("warhammer", StringComparison.OrdinalIgnoreCase) ||
                 hintText.Contains("hammer", StringComparison.OrdinalIgnoreCase) ||
                 hintText.Contains("martelo", StringComparison.OrdinalIgnoreCase)))
                return "Warhammer 2H";
            return "Battleaxe 2H";
        }

        return code switch
        {
            0 => "Unarmed",
            1 => "Sword 1H",
            2 => "Dagger",
            3 => "Axe 1H",
            4 => "Mace 1H",
            5 => "Greatsword 2H",
            7 => "Bow",
            8 => "Staff",
            9 => "Crossbow",
            _ => string.Empty
        };
    }

    public static string ShortLabelForCategory(string categoryId, string? hintText = null)
    {
        if (string.Equals(categoryId, "TwoHandAxe", StringComparison.OrdinalIgnoreCase))
        {
            if (!string.IsNullOrWhiteSpace(hintText) &&
                (hintText.Contains("warhammer", StringComparison.OrdinalIgnoreCase) ||
                 hintText.Contains("hammer", StringComparison.OrdinalIgnoreCase)))
                return "Warhammer 2H";
            return "Battleaxe 2H";
        }

        return categoryId switch
        {
            "Unarmed" => "Unarmed",
            "OneHandSword" => "Sword 1H",
            "Dagger" => "Dagger",
            "OneHandAxe" => "Axe 1H",
            "OneHandMace" => "Mace 1H",
            "TwoHandSword" => "Greatsword 2H",
            "Bow" => "Bow",
            "Staff" => "Staff",
            "Crossbow" => "Crossbow",
            _ => categoryId
        };
    }

    public static string BareWeaponWord(int code, bool isOar, string? hintText = null)
    {
        if (code == 6 || code == 10)
        {
            if (isOar && code == 10) return "Warhammer";
            if (!string.IsNullOrWhiteSpace(hintText) &&
                (hintText.Contains("warhammer", StringComparison.OrdinalIgnoreCase) ||
                 hintText.Contains("hammer", StringComparison.OrdinalIgnoreCase)))
                return "Warhammer";
            return "Battleaxe";
        }

        return code switch
        {
            0 => "Unarmed",
            1 => "Sword",
            2 => "Dagger",
            3 => "Axe",
            4 => "Mace",
            5 => "Greatsword",
            7 => "Bow",
            8 => "Staff",
            9 => "Crossbow",
            _ => string.Empty
        };
    }

    public static bool IsOneHandMeleeCode(int code) => code is 1 or 2 or 3 or 4;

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

public sealed record CombatClassification(
    bool IsCombatWeapon,
    string CategoryId,
    string CombinationLabel,
    string RejectReason,
    bool IsSpecificWeapon);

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
    private static readonly Regex RxDarRightEmpty = new(@"IsEquippedRightType\s*\(\s*\)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex RxDarShield = new(@"(\bNOT\s+)?(?:IsEquippedLeftHasKeyword|IsEquippedHasKeyword)\s*\([^)]*ArmorShield[^)]*\)|(\bNOT\s+)?HasShield\s*\(", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex RxIsWorn = new(@"\b(?:IsWorn|IsEquipped|IsEquippedRight|IsEquippedLeft|IsEquippedWeapon|IsEquippedRightHasKeyword|IsEquippedLeftHasKeyword|IsEquippedHasKeyword|IsEquippedWeaponHasKeyword|HasWeaponKeyword)\s*\(\s*""", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly string[] NonCombatConditions =
    {
        "IsRunning", "IsSprinting", "IsSneaking", "IsSwimming", "IsSitting",
        "IsSleeping", "IsRiding", "IsInAir", "IsFalling", "IsJumping",
        "IsTalking", "IsBleedingOut", "IsUnconscious"
    };

    private static readonly Regex RxDarNpcOnly = new(@"\bNOT\s+IsActorBase\s*\(\s*""Skyrim\.esm""\s*\|\s*0x0*7\s*\)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly string[] NonCombatHkxSubstrings =
    {
        "sprint", "blockhit", "blockidle", "blockanticipate", "guardbreak",
        "maxsu_shield", "maxsu_weapon", "_equip", "_unequip", "_walk", "_run",
        "_idle", "idledummy", "mt_run", "mt_sprint", "mt_walk", "mt_jump",
        "mt_fall", "mt_sneak", "mt_swim", "chair_", "bed_", "bench_", "throne_",
        "eat", "drink", "alchemy", "enchant", "smithing", "grindstone", "workbench",
        "tanning", "woodchop", "mining"
    };

    private static readonly string[] AttackMovesetIndicators =
    {
        "attack", "powerattack", "mco_", "adxp_", "combo", "bash", "parry", "riposte",
        "bow_draw", "bow_release", "crossbow_reload", "dodge"
    };

    private static bool IsNonMovesetHkxOnly(IEnumerable<string>? hkxFileNames)
    {
        if (hkxFileNames == null) return false;
        var list = hkxFileNames
            .Select(f => Path.GetFileNameWithoutExtension(f) ?? string.Empty)
            .Where(n => n.Length > 0)
            .ToList();
        if (list.Count == 0) return false;
        bool hasAttack = list.Any(n => AttackMovesetIndicators.Any(a => n.Contains(a, StringComparison.OrdinalIgnoreCase)));
        if (hasAttack) return false;
        return list.All(n => NonCombatHkxSubstrings.Any(nc => n.Contains(nc, StringComparison.OrdinalIgnoreCase)));
    }

    private static readonly string[] CombatHkxIndicators =
    {
        "attack", "powerattack", "bash", "block", "parry", "riposte", "dodge",
        "mco_", "adxp_", "1hm_", "2hm_", "2hw_", "h2h_", "bow_", "crossbow_", "staff_", "dw_"
    };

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

    /// <summary>
    /// Builds a clean style name without duplicating weapon/shield tokens already present in the OAR pack name or mod name.
    /// </summary>
    public static string SuggestMenuName(string baseName, string combinationLabel)
    {
        string cleanBase = CleanModName(baseName).Trim();
        if (string.IsNullOrWhiteSpace(combinationLabel))
            return cleanBase;

        // If baseName already explicitly contains the weapon/combo keywords (e.g. "Afeera - Mace Shield"),
        // avoid appending redundant "Mace + Shield".
        var comboTokens = combinationLabel
            .Split(new[] { ' ', '+', '/', '-' }, StringSplitOptions.RemoveEmptyEntries)
            .Where(t => t.Length > 1 && !t.Equals("1H", StringComparison.OrdinalIgnoreCase) && !t.Equals("2H", StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (comboTokens.Count > 0 && comboTokens.All(tok => cleanBase.Contains(tok, StringComparison.OrdinalIgnoreCase)))
            return cleanBase;

        return $"{cleanBase} {combinationLabel}".Trim();
    }

    /// <summary>
    /// Classifies a DAR _conditions.txt file, filtering out magic (>=10), empty right-hand movement/scenario animations,
    /// and identifying right-hand primary weapon + the 3 specific 1H off-hand combinations.
    /// </summary>
    public static CombatClassification ClassifyDar(string condText, string hintName, IEnumerable<string>? hkxFileNames = null)
    {
        var bodyLines = condText.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith(';'))
            .ToList();
        string body = string.Join("\n", bodyLines);

        bool isSpecific = RxIsWorn.IsMatch(body);

        if (RxDarNpcOnly.IsMatch(body))
            return new CombatClassification(false, string.Empty, string.Empty, "Pack exclusivo para NPC (NOT Player)", isSpecific);

        if (IsNonMovesetHkxOnly(hkxFileNames))
            return new CombatClassification(false, string.Empty, string.Empty, "Pack de sprint/blockhit/idle/walk (não é moveset de combate)", isSpecific);

        if (RxDarRightEmpty.IsMatch(body))
            return new CombatClassification(false, string.Empty, string.Empty, "Mão direita vazia IsEquippedRightType() — movimento/fora de combate", isSpecific);

        var rightTypes = new List<int>();
        foreach (Match m in RxDarRight.Matches(body))
        {
            if (!m.Groups[1].Success && int.TryParse(m.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
                rightTypes.Add(v);
        }

        var leftTypes = new List<int>();
        foreach (Match m in RxDarLeft.Matches(body))
        {
            if (!m.Groups[1].Success && int.TryParse(m.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
                leftTypes.Add(v);
        }

        bool hasLeftShield = leftTypes.Contains(11);
        foreach (Match m in RxDarShield.Matches(body))
        {
            if (!m.Groups[1].Success && !m.Groups[2].Success)
                hasLeftShield = true;
        }

        if (rightTypes.Any(v => v >= 10) && !rightTypes.Any(v => v >= 0 && v <= 9))
            return new CombatClassification(false, string.Empty, string.Empty, "Animação de magia (>= 10) ignorada", isSpecific);

        int? rightWeapon = rightTypes.FirstOrDefault(v => v >= 0 && v <= 9);
        bool hasExplicitRight = rightTypes.Any(v => v >= 0 && v <= 9);

        if (!hasExplicitRight)
        {
            // In Skyrim, bows (7) and crossbows (9) are commonly checked on the left hand (e.g. IsEquippedLeftType(7) in SupremeArcher).
            if (leftTypes.Contains(7))
                return new CombatClassification(true, "Bow", "Bow", string.Empty, isSpecific);
            if (leftTypes.Contains(9))
                return new CombatClassification(true, "Crossbow", "Crossbow", string.Empty, isSpecific);

            // Try keyword / hint / hkx fallback before rejecting
            var fallback = ClassifyByKeywordsOrFiles(body, hintName, hkxFileNames, isOar: false, isSpecific);
            return fallback;
        }

        int rCode = rightWeapon!.Value;

        // If right hand == 0 (Unarmed), verify it is actual unarmed combat and not run/idle/furniture
        if (rCode == 0)
        {
            if (LooksLikeNonCombat(body, hkxFileNames))
                return new CombatClassification(false, string.Empty, string.Empty, "Movimentação/idle/cenário desarmado (não é combate)", isSpecific);
            return new CombatClassification(true, "Unarmed", "Unarmed", string.Empty, isSpecific);
        }

        if (LooksLikeNonCombat(body, hkxFileNames) && !HasCombatEvidence(body, hkxFileNames))
            return new CombatClassification(false, string.Empty, string.Empty, "Condição de corrida/cenário fora de combate", isSpecific);

        string categoryId = ResolveCategoryWithOffhand(rCode, leftTypes, hasLeftShield, isOar: false, hintName);
        string comboLabel = BuildCombinationLabel(rCode, leftTypes, hasLeftShield, isOar: false, hintName);
        return new CombatClassification(true, categoryId, comboLabel, string.Empty, isSpecific);
    }

    /// <summary>
    /// Classifies an OAR config.json / user.json file, applying the same combat/magic/movement filters,
    /// right-hand primary weapon rule, Battleaxe vs Warhammer distinction, and 1H off-hand combinations.
    /// </summary>
    /// <summary>
    /// Detects DAR special-ability subfolders (e.g. HasMagicEffect(...) without weapon-type conditions)
    /// so they can be grouped/merged into the same mod's primary combat pack rather than listed separately.
    /// </summary>
    public static bool IsDarSpecialAbility(string condText)
    {
        if (string.IsNullOrWhiteSpace(condText)) return false;
        if (RxDarRight.IsMatch(condText) || RxDarLeft.IsMatch(condText)) return false;
        if (RxIsWorn.IsMatch(condText)) return false;
        return Regex.IsMatch(condText, @"\bHasMagicEffect\s*\(", RegexOptions.IgnoreCase);
    }

    public static CombatClassification ClassifyOar(string jsonText, string hintName, IEnumerable<string>? hkxFileNames = null)
    {
        bool isSpecific = RxOarSpecificCond.IsMatch(jsonText);

        var rightTypes = new List<int>();
        var leftTypes = new List<int>();
        bool hasLeftShield = false;
        bool hasNonCombatCond = false;
        bool hasCombatCond = false;

        try
        {
            using var doc = JsonDocument.Parse(jsonText);
            if (doc.RootElement.TryGetProperty("conditions", out var conds))
                InspectOarConditions(conds, rightTypes, leftTypes, ref hasLeftShield, ref hasNonCombatCond, ref hasCombatCond, negated: false);
        }
        catch (Exception ex)
        {
            return new CombatClassification(false, string.Empty, string.Empty, $"JSON inválido: {ex.Message}", isSpecific);
        }

        bool isOarNpcOnly = Regex.IsMatch(jsonText, @"""condition""\s*:\s*""IsActorBase""[\s\S]{0,220}""negated""\s*:\s*true[\s\S]{0,220}""0*7""", RegexOptions.IgnoreCase)
            || Regex.IsMatch(jsonText, @"""condition""\s*:\s*""IsActorBase""[\s\S]{0,220}""0*7""[\s\S]{0,220}""negated""\s*:\s*true", RegexOptions.IgnoreCase);
        if (isOarNpcOnly)
            return new CombatClassification(false, string.Empty, string.Empty, "Pack exclusivo para NPC (NOT Player)", isSpecific);

        if (IsNonMovesetHkxOnly(hkxFileNames))
            return new CombatClassification(false, string.Empty, string.Empty, "Pack de sprint/blockhit/idle/walk (não é moveset de combate)", isSpecific);

        if (rightTypes.Any(v => v >= 11) && !rightTypes.Any(v => v >= 0 && v <= 10))
            return new CombatClassification(false, string.Empty, string.Empty, "Animação de magia (>= 11) ignorada", isSpecific);

        bool hasExplicitRight = rightTypes.Any(v => v >= 0 && v <= 10);
        if (!hasExplicitRight)
        {
            if (leftTypes.Contains(7))
                return new CombatClassification(true, "Bow", "Bow", string.Empty, isSpecific);
            if (leftTypes.Contains(9))
                return new CombatClassification(true, "Crossbow", "Crossbow", string.Empty, isSpecific);

            if (hasNonCombatCond && !hasCombatCond)
                return new CombatClassification(false, string.Empty, string.Empty, "Animação de locomoção/cenário (sem arma)", isSpecific);

            return ClassifyByKeywordsOrFiles(jsonText, hintName, hkxFileNames, isOar: true, isSpecific);
        }

        int rCode = rightTypes.First(v => v >= 0 && v <= 10);

        if (rCode == 0)
        {
            if (hasNonCombatCond || LooksLikeNonCombat(jsonText, hkxFileNames))
                return new CombatClassification(false, string.Empty, string.Empty, "Movimentação/idle/cenário desarmado (não é combate)", isSpecific);
            return new CombatClassification(true, "Unarmed", "Unarmed", string.Empty, isSpecific);
        }

        if (hasNonCombatCond && !hasCombatCond && !HasCombatEvidence(jsonText, hkxFileNames))
            return new CombatClassification(false, string.Empty, string.Empty, "Condição de corrida/cenário fora de combate", isSpecific);

        string categoryId = ResolveCategoryWithOffhand(rCode, leftTypes, hasLeftShield, isOar: true, hintName);
        string comboLabel = BuildCombinationLabel(rCode, leftTypes, hasLeftShield, isOar: true, hintName);
        return new CombatClassification(true, categoryId, comboLabel, string.Empty, isSpecific);
    }

    private static string ResolveCategoryWithOffhand(int rightCode, List<int> leftTypes, bool hasLeftShield, bool isOar, string hintName)
    {
        if (rightCode == 6 || rightCode == 10)
        {
            if (isOar && rightCode == 10) return "TwoHandWarhammer";
            if (!string.IsNullOrWhiteSpace(hintName) &&
                (hintName.Contains("warhammer", StringComparison.OrdinalIgnoreCase) ||
                 hintName.Contains("hammer", StringComparison.OrdinalIgnoreCase) ||
                 hintName.Contains("martelo", StringComparison.OrdinalIgnoreCase) ||
                 hintName.Contains("jormungandr", StringComparison.OrdinalIgnoreCase)) &&
                !hintName.Contains("battleaxe", StringComparison.OrdinalIgnoreCase))
                return "TwoHandWarhammer";
            return "TwoHandAxe";
        }

        if (WeaponTables.IsOneHandMeleeCode(rightCode))
        {
            bool shieldOnLeft = hasLeftShield || leftTypes.Contains(11);
            if (shieldOnLeft)
            {
                return rightCode switch
                {
                    1 => "SwordShield",
                    2 => "DaggerShield",
                    3 => "AxeShield",
                    4 => "MaceShield",
                    _ => WeaponTables.DefaultOarMap[rightCode]
                };
            }
            if (leftTypes.Any(v => v >= 12 && v <= 16) || (!isOar && leftTypes.Contains(10)))
            {
                return rightCode switch
                {
                    1 => "SwordMagic",
                    2 => "DaggerMagic",
                    3 => "AxeMagic",
                    4 => "MaceMagic",
                    _ => WeaponTables.DefaultOarMap[rightCode]
                };
            }
            if (leftTypes.Any(v => WeaponTables.IsOneHandMeleeCode(v)))
            {
                return rightCode switch
                {
                    1 => "DualSword",
                    2 => "DualDagger",
                    3 => "DualAxe",
                    4 => "DualMace",
                    _ => WeaponTables.DefaultOarMap[rightCode]
                };
            }
        }

        return isOar ? WeaponTables.DefaultOarMap[rightCode] : WeaponTables.DefaultDarMap[rightCode];
    }

    private static string BuildCombinationLabel(int rightCode, List<int> leftTypes, bool hasLeftShield, bool isOar, string hintName)
    {
        string rightBase = WeaponTables.ShortLabelForWeaponCode(rightCode, isOar, hintName);
        if (!WeaponTables.IsOneHandMeleeCode(rightCode))
            return rightBase;

        string rightWord = WeaponTables.BareWeaponWord(rightCode, isOar, hintName);

        // Case 3: 1H Weapon + Shield (11) or 1H Weapon + Magic (12..16)
        if (hasLeftShield || leftTypes.Contains(11))
            return $"{rightWord} + Shield";

        if (leftTypes.Any(v => v >= 12 && v <= 16) || (!isOar && leftTypes.Contains(10)))
            return $"{rightWord} + Magic";

        int? leftWeapon = leftTypes.FirstOrDefault(v => WeaponTables.IsOneHandMeleeCode(v));
        if (leftTypes.Any(v => WeaponTables.IsOneHandMeleeCode(v)))
        {
            int lCode = leftWeapon!.Value;
            // Case 1: Two equal 1H weapons (Dual Wield same class)
            if (lCode == rightCode)
                return $"Dual {rightWord}";

            // Case 2: Two different 1H weapons (e.g., Sword + Dagger)
            string leftWord = WeaponTables.BareWeaponWord(lCode, isOar, hintName);
            return $"{rightWord} + {leftWord}";
        }

        // Standard 1H (right hand dictates weapon class; off-hand unrestricted)
        return rightBase;
    }

    private static CombatClassification ClassifyByKeywordsOrFiles(
        string rawText,
        string hintName,
        IEnumerable<string>? hkxFileNames,
        bool isOar,
        bool isSpecific)
    {
        if (LooksLikeNonCombat(rawText, hkxFileNames) && !HasCombatEvidence(rawText, hkxFileNames))
            return new CombatClassification(false, string.Empty, string.Empty, "Animação fora de combate (corrida/idle/cenário)", isSpecific);

        string combined = $"{rawText}\n{hintName}";

        bool hasShield = combined.Contains("ArmorShield", StringComparison.OrdinalIgnoreCase) ||
                         Regex.IsMatch(hintName,@"\bshield\b", RegexOptions.IgnoreCase);

        if (ContainsAny(combined, "WeapTypeGreatsword", "2hm_", "greatsword"))
            return new CombatClassification(true, "TwoHandSword", "Greatsword 2H", string.Empty, isSpecific);

        if (ContainsAny(combined, "WeapTypeWarhammer", "warhammer"))
            return new CombatClassification(true, "TwoHandWarhammer", "Warhammer 2H", string.Empty, isSpecific);

        if (ContainsAny(combined, "WeapTypeBattleaxe", "battleaxe"))
            return new CombatClassification(true, "TwoHandAxe", "Battleaxe 2H", string.Empty, isSpecific);

        if (ContainsAny(combined, "2hw_"))
        {
            string lbl = WeaponTables.ShortLabelForCategory("TwoHandAxe", hintName);
            return new CombatClassification(true, "TwoHandAxe", lbl, string.Empty, isSpecific);
        }

        if (ContainsAny(combined, "WeapTypeCrossbow", "crossbow"))
            return new CombatClassification(true, "Crossbow", "Crossbow", string.Empty, isSpecific);

        if (ContainsAny(combined, "WeapTypeBow", "bow_"))
            return new CombatClassification(true, "Bow", "Bow", string.Empty, isSpecific);

        if (ContainsAny(combined, "WeapTypeStaff", "staff_"))
            return new CombatClassification(true, "Staff", "Staff", string.Empty, isSpecific);

        // Animated Armoury (NewArmoury.esp) keyword FormIDs & weapon types
        bool isNewArmoury = combined.Contains("NewArmoury.esp", StringComparison.OrdinalIgnoreCase);
        bool isDualArmoury =
            (rawText.Contains("\"Left hand\": true", StringComparison.OrdinalIgnoreCase) &&
             rawText.Contains("\"Left hand\": false", StringComparison.OrdinalIgnoreCase)) ||
            (rawText.Contains("IsEquippedLeftHasKeyword", StringComparison.OrdinalIgnoreCase) &&
             rawText.Contains("IsEquippedRightHasKeyword", StringComparison.OrdinalIgnoreCase)) ||
            hintName.Contains("ERDW", StringComparison.OrdinalIgnoreCase);

        if ((isNewArmoury && ContainsAny(rawText, "\"E4580\"", "0x0e4580", "0xe4580")) ||
            ContainsAny(combined, "WeapTypeHalberd", "crossnaginata", "naginata", "halberd"))
            return new CombatClassification(true, "AAHalberd", "Halberd 2H", string.Empty, isSpecific);

        if ((isNewArmoury && ContainsAny(rawText, "\"E457E\"", "\"E457F\"", "0x0e457e", "0xe457e", "0x0e457f", "0xe457f")) ||
            ContainsAny(combined, "WeapTypePike", "WeapTypeSpear", "pike", "lance"))
            return new CombatClassification(true, "AAPike", "Pike / Lance 2H", string.Empty, isSpecific);

        if ((isNewArmoury && ContainsAny(rawText, "\"E4581\"", "0x0e4581", "0xe4581")) ||
            ContainsAny(combined, "WeapTypeQtrStaff", "twinblade", "qtrstaff", "quarterstaff"))
            return new CombatClassification(true, "AAQtrStaff", "Twinblade 2H", string.Empty, isSpecific);

        if ((isNewArmoury && (ContainsAny(rawText, "\"801\"", "0x000801", "0x801"))) ||
            ContainsAny(combined, "WeapTypeRapier", "rapier"))
            return new CombatClassification(true, isDualArmoury ? "AADualRapier" : "AARapier", isDualArmoury ? "Dual Rapier" : (hasShield ? "Rapier + Shield" : "Rapier 1H"), string.Empty, isSpecific);

        if ((isNewArmoury && ContainsAny(rawText, "\"19AAB4\"", "0x19aab4")) ||
            ContainsAny(combined, "WeapTypeClaw", "beastclaw", "claws"))
            return new CombatClassification(true, "AAClaw", isDualArmoury ? "Dual Claw" : "Claw", string.Empty, isSpecific);

        if (ContainsAny(combined, "WeapTypeDagger", "dagger"))
            return new CombatClassification(true, hasShield ? "DaggerShield" : "Dagger", hasShield ? "Dagger + Shield" : "Dagger", string.Empty, isSpecific);

        if (ContainsAny(combined, "WeapTypeWarAxe", "waraxe", "1h axe", "axe 1h"))
            return new CombatClassification(true, hasShield ? "AxeShield" : "OneHandAxe", hasShield ? "Axe + Shield" : "Axe 1H", string.Empty, isSpecific);

        if (ContainsAny(combined, "WeapTypeMace", "mace"))
            return new CombatClassification(true, hasShield ? "MaceShield" : "OneHandMace", hasShield ? "Mace + Shield" : "Mace 1H", string.Empty, isSpecific);

        if (ContainsAny(combined, "WeapTypeSword", "1hm_", "sword"))
            return new CombatClassification(true, hasShield ? "SwordShield" : "OneHandSword", hasShield ? "Sword + Shield" : "Sword 1H", string.Empty, isSpecific);

        if (ContainsAny(combined, "h2h_", "unarmed"))
            return new CombatClassification(true, "Unarmed", "Unarmed", string.Empty, isSpecific);

        if (ContainsAny(combined, "KatanaCrafting.esp", "katana") &&
            ContainsAny(rawText, "IsEquippedHasKeyword", "IsEquipped"))
        {
            if (ContainsAny(combined, "dual wielding", "dual katana", "dw "))
                return new CombatClassification(true, "DualSword", "Dual Katana", string.Empty, true);
            if (ContainsAny(combined, "two handed", "dai katana", "2h", "daikatana"))
                return new CombatClassification(true, "TwoHandSword", "Dai Katana 2H", string.Empty, true);
            return new CombatClassification(true, "OneHandSword", "Katana 1H", string.Empty, true);
        }

        if (isSpecific && (rawText.Contains("IsEquippedRight(", StringComparison.OrdinalIgnoreCase) ||
                           rawText.Contains("IsEquippedLeft(", StringComparison.OrdinalIgnoreCase) ||
                           rawText.Contains("IsEquippedRightHasKeyword", StringComparison.OrdinalIgnoreCase) ||
                           rawText.Contains("IsEquippedLeftHasKeyword", StringComparison.OrdinalIgnoreCase) ||
                           rawText.Contains("IsEquippedHasKeyword", StringComparison.OrdinalIgnoreCase) ||
                           rawText.Contains("\"condition\": \"IsEquipped\"", StringComparison.OrdinalIgnoreCase)))
            return new CombatClassification(true, "OneHandSword", "Specific Weapon", string.Empty, true);

        return new CombatClassification(false, string.Empty, string.Empty, "Sem condição de arma de combate reconhecida", isSpecific);
    }

    private static readonly Regex RxDarSpecificForm = new(
        @"\b(?:IsEquippedRight|IsEquippedLeft|IsEquipped|IsWorn)\s*\(\s*""([^""]+\.(?:esp|esm|esl))""\s*\|\s*(0x[0-9a-fA-F]+|\d+)\s*\)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex RxOarSpecificCond = new(
        @"""condition""\s*:\s*""(?:IsWorn|IsEquipped|IsEquippedRight|IsEquippedLeft|IsEquippedWeapon|IsEquippedHasKeyword|IsEquippedRightHasKeyword|IsEquippedLeftHasKeyword|IsEquippedWeaponHasKeyword|HasWeaponKeyword)""",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex RxOarExactWeaponCond = new(
        @"""condition""\s*:\s*""(?:IsWorn|IsEquipped|IsEquippedRight|IsEquippedLeft|IsEquippedWeapon)""",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex RxOarSpecificPluginBlock = new(
        @"""condition""\s*:\s*""(?:IsWorn|IsEquipped|IsEquippedRight|IsEquippedLeft|IsEquippedWeapon|IsEquippedHasKeyword|IsEquippedRightHasKeyword|IsEquippedLeftHasKeyword|IsEquippedWeaponHasKeyword|HasWeaponKeyword)""[\s\S]{0,360}?""pluginName""\s*:\s*""([^""]+\.(?:esp|esm|esl))""",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex RxDarSpecificKeywordPlugin = new(
        @"\b(?:IsEquippedRightHasKeyword|IsEquippedLeftHasKeyword|IsEquippedHasKeyword|IsEquippedWeaponHasKeyword|HasWeaponKeyword)\s*\(\s*""([^""]+\.(?:esp|esm|esl))""\s*\|",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly HashSet<string> NonWeaponFrameworkPlugins = new(StringComparer.OrdinalIgnoreCase)
    {
        "Skyrim.esm", "Update.esm", "Dawnguard.esm", "HearthFires.esm", "Dragonborn.esm",
        "Keytrace.esp", "EldenCounter.esp", "Abyss.esp", "EldenSkyrim.esp",
        "Anchor spell for MCO.esp", "TrueDirectionalMovement.esp", "Precision.esp",
        "MCO.esp", "Attack_MCO.esp", "Attack_DXP.esp", "FNIS.esp", "SkyUI.esp"
    };

    public static bool IsBaseMasterPlugin(string name) =>
        name.Equals("Skyrim.esm", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("Update.esm", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("Dawnguard.esm", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("HearthFires.esm", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("Dragonborn.esm", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Extracts the custom weapon plugin (.esp/.esm/.esl) from DAR/OAR specific-weapon or weapon-keyword conditions,
    /// skipping base-game masters and known animation-framework helper ESPs.
    /// </summary>
    public static string ExtractSpecificWeaponPlugin(string rawConditionText)
    {
        if (string.IsNullOrWhiteSpace(rawConditionText)) return string.Empty;
        foreach (string spec in ExtractSpecificWeaponSpecs(rawConditionText))
        {
            string plug = spec.Split('|')[0].Trim();
            if (!string.IsNullOrEmpty(plug) && !NonWeaponFrameworkPlugins.Contains(plug))
                return plug;
        }
        foreach (Match m in RxDarSpecificKeywordPlugin.Matches(rawConditionText))
        {
            string plug = m.Groups[1].Value.Trim();
            if (!string.IsNullOrEmpty(plug) && !NonWeaponFrameworkPlugins.Contains(plug))
                return plug;
        }
        foreach (Match m in RxOarSpecificPluginBlock.Matches(rawConditionText))
        {
            string plug = m.Groups[1].Value.Trim();
            if (!string.IsNullOrEmpty(plug) && !NonWeaponFrameworkPlugins.Contains(plug))
                return plug;
        }
        return string.Empty;
    }

    private static readonly Regex RxOarSpecificForm = new(
        @"""pluginName""\s*:\s*""([^""]+\.(?:esp|esm|esl))""[^}]{0,220}?""formID""\s*:\s*""?(0x[0-9a-fA-F]+|[0-9a-fA-F]{1,8})""?",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

    /// <summary>
    /// Extracts Plugin.esp|0xLocalFormID weapon references from DAR/OAR specific-weapon conditions.
    /// </summary>
    public static List<string> ExtractSpecificWeaponSpecs(string rawConditionText)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(rawConditionText)) return result;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (Match m in RxDarSpecificForm.Matches(rawConditionText))
        {
            string plug = m.Groups[1].Value.Trim();
            string num = m.Groups[2].Value.Trim();
            string norm = num.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? num : $"0x{num}";
            string spec = $"{plug}|{norm}";
            if (seen.Add(spec)) result.Add(spec);
        }

        if (RxOarExactWeaponCond.IsMatch(rawConditionText))
        {
            foreach (Match m in RxOarSpecificForm.Matches(rawConditionText))
            {
                string plug = m.Groups[1].Value.Trim();
                string num = m.Groups[2].Value.Trim();
                if (!num.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) num = $"0x{num}";
                string spec = $"{plug}|{num}";
                if (seen.Add(spec)) result.Add(spec);
            }
        }

        return result;
    }

    private static bool ContainsAny(string text, params string[] tokens)
    {
        foreach (string t in tokens)
            if (text.Contains(t, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static bool LooksLikeNonCombat(string condText, IEnumerable<string>? hkxFileNames)
    {
        foreach (string nc in NonCombatConditions)
        {
            if (Regex.IsMatch(condText, $@"{nc}", RegexOptions.IgnoreCase))
                return true;
        }

        if (IsNonMovesetHkxOnly(hkxFileNames))
            return true;
        return false;
    }

    private static bool HasCombatEvidence(string condText, IEnumerable<string>? hkxFileNames)
    {
        if (condText.Contains("IsInCombat", StringComparison.OrdinalIgnoreCase) ||
            condText.Contains("IsWeaponDrawn", StringComparison.OrdinalIgnoreCase))
            return true;

        if (hkxFileNames != null)
        {
            foreach (string f in hkxFileNames)
            {
                string name = Path.GetFileNameWithoutExtension(f);
                if (CombatHkxIndicators.Any(ind => name.Contains(ind, StringComparison.OrdinalIgnoreCase)))
                    return true;
            }
        }
        return false;
    }

    private static void InspectOarConditions(
        JsonElement conds,
        List<int> right,
        List<int> left,
        ref bool hasLeftShield,
        ref bool hasNonCombatCond,
        ref bool hasCombatCond,
        bool negated)
    {
        if (conds.ValueKind != JsonValueKind.Array) return;
        foreach (var c in conds.EnumerateArray())
        {
            if (c.ValueKind != JsonValueKind.Object) continue;
            bool neg = negated || (c.TryGetProperty("negated", out var negEl) && negEl.ValueKind == JsonValueKind.True);

            if (c.TryGetProperty("condition", out var condEl) && condEl.ValueKind == JsonValueKind.String)
            {
                string condName = condEl.GetString() ?? string.Empty;

                if (!neg && condName.Equals("IsEquippedType", StringComparison.OrdinalIgnoreCase)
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
                else if (!neg && (condName.Equals("IsEquippedHasKeyword", StringComparison.OrdinalIgnoreCase) ||
                                  condName.Equals("HasKeyword", StringComparison.OrdinalIgnoreCase)))
                {
                    string rawObj = c.GetRawText();
                    if (rawObj.Contains("ArmorShield", StringComparison.OrdinalIgnoreCase))
                        hasLeftShield = true;
                }
                else if (!neg && condName.Equals("HasShield", StringComparison.OrdinalIgnoreCase))
                {
                    hasLeftShield = true;
                }
                else if (!neg && NonCombatConditions.Any(nc => condName.Equals(nc, StringComparison.OrdinalIgnoreCase)))
                {
                    hasNonCombatCond = true;
                }
                else if (!neg && (condName.Equals("IsInCombat", StringComparison.OrdinalIgnoreCase) ||
                                  condName.Equals("IsWeaponDrawn", StringComparison.OrdinalIgnoreCase)))
                {
                    hasCombatCond = true;
                }
            }

            if (c.TryGetProperty("Conditions", out var sub1) && sub1.ValueKind == JsonValueKind.Array)
                InspectOarConditions(sub1, right, left, ref hasLeftShield, ref hasNonCombatCond, ref hasCombatCond, neg);
            if (c.TryGetProperty("conditions", out var sub2) && sub2.ValueKind == JsonValueKind.Array)
                InspectOarConditions(sub2, right, left, ref hasLeftShield, ref hasNonCombatCond, ref hasCombatCond, neg);
        }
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

            var replacers = new List<AnalyzedReplacer>();
            var ignored = new List<IgnoredItem>();
            var modLevelNames = new List<string?>();

            var oarDirs = new List<string>();
            var darDirs = new List<string>();
            string? meshesRoot = FindDir(baseDir, "meshes");
            if (meshesRoot != null)
            {
                var stack = new Stack<string>();
                stack.Push(meshesRoot);
                while (stack.Count > 0)
                {
                    string d = stack.Pop();
                    IEnumerable<string> subs;
                    try { subs = Directory.EnumerateDirectories(d).ToList(); }
                    catch { continue; }
                    foreach (string sub in subs)
                    {
                        string sn = Path.GetFileName(sub);
                        if (sn.Equals("OpenAnimationReplacer", StringComparison.OrdinalIgnoreCase))
                            oarDirs.Add(sub);
                        else if (sn.Equals("DynamicAnimationReplacer", StringComparison.OrdinalIgnoreCase))
                        {
                            string? custom = FindDir(sub, "_CustomConditions");
                            if (custom != null) darDirs.Add(custom);
                        }
                        else
                            stack.Push(sub);
                    }
                }
                oarDirs.Sort(StringComparer.OrdinalIgnoreCase);
                darDirs.Sort(StringComparer.OrdinalIgnoreCase);
            }

            {
                foreach (string oarDir in oarDirs)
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
                                    catch { }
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

                foreach (string darDir in darDirs)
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
