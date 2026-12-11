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
        [8] = "Staff",
        [9] = "Crossbow"
    };

    // Animated Armoury (NewArmoury.esp) Keyword FormIDs -> Category + Label
    public static readonly IReadOnlyDictionary<string, (string CategoryId, string Label)> AnimatedArmouryKeywords =
        new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase)
        {
            ["801"] = ("OneHandSword", "Rapier (AA)"),
            ["000801"] = ("OneHandSword", "Rapier (AA)"),
            ["E457E"] = ("TwoHandSword", "Pike / Spear (AA)"),
            ["0E457E"] = ("TwoHandSword", "Pike / Spear (AA)"),
            ["E457F"] = ("TwoHandSword", "Lance / Spear (AA)"),
            ["0E457F"] = ("TwoHandSword", "Lance / Spear (AA)"),
            ["E4580"] = ("TwoHandAxe", "Halberd / Naginata (AA)"),
            ["0E4580"] = ("TwoHandAxe", "Halberd / Naginata (AA)"),
            ["E4581"] = ("TwoHandSword", "Twinblade / Quarterstaff (AA)"),
            ["0E4581"] = ("TwoHandSword", "Twinblade / Quarterstaff (AA)"),
            ["19AAB4"] = ("Unarmed", "Claws (AA)")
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
    bool IsSpecificWeapon,
    bool RequiresManualAdjustment = false,
    string ManualReason = "");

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
