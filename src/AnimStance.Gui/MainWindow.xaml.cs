using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using AnimStance.Core;
using Microsoft.Win32;

namespace AnimStance.Gui;

public sealed class PatchCandidateItem : INotifyPropertyChanged
{
    private bool _selected;
    private string _menuName = string.Empty;

    public bool Selected
    {
        get => _selected;
        set { if (_selected != value) { _selected = value; OnPropertyChanged(); } }
    }

    public string ModName { get; init; } = string.Empty;
    public string ModRoot { get; init; } = string.Empty;
    public string BaseDir { get; init; } = string.Empty;
    public string Kind { get; init; } = "dar"; // "dar" or "oar"
    public string TargetFilePath { get; init; } = string.Empty;
    public string RelativeTarget { get; init; } = string.Empty;
    public string CategoryId { get; init; } = "OneHandSword";
    public bool IsSpecificWeapon { get; init; }
    public bool AlreadyPatched { get; init; }
    public uint? ExistingEffectId { get; init; }
    public string StatusLabel { get; init; } = "Pronto";

    public string MenuName
    {
        get => _menuName;
        set { if (_menuName != value) { _menuName = value; OnPropertyChanged(); } }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? prop = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
}

public partial class MainWindow : Window
{
    private static readonly Regex RxDarRight = new(@"(\bNOT\s+)?IsEquippedRightType\s*\(\s*(\d+)\s*\)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex RxIsWorn = new(@"\bIsWorn\s*\(", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly ObservableCollection<PatchCandidateItem> _allCandidates = new();
    private RegistrySnapshot _registry = new();

    public MainWindow()
    {
        InitializeComponent();
        CandidatesGrid.ItemsSource = _allCandidates;

        string exeDir = AppDomain.CurrentDomain.BaseDirectory;
        OutputDirBox.Text = Path.Combine(exeDir, "AnimStance Patches");
        BaseModDirBox.Text = exeDir;
        RefreshRegistryState();
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths || paths.Length == 0) return;

        string first = paths[0];
        SourcePathBox.Text = first;
        ScanPath(first);
    }

    private void BrowseSourceFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Selecionar pasta do mod ou pasta 'mods' do MO2" };
        if (dlg.ShowDialog() == true)
        {
            SourcePathBox.Text = dlg.FolderName;
            ScanPath(dlg.FolderName);
        }
    }

    private void BrowseSingleFile_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Selecionar config.json, user.json ou _conditions.txt",
            Filter = "Packs OAR / DAR (*.json;*.txt)|*.json;*.txt|Todos (*.*)|*.*"
        };
        if (dlg.ShowDialog() == true)
        {
            SourcePathBox.Text = dlg.FileName;
            ScanPath(dlg.FileName);
        }
    }

    private void BrowseOutputFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Selecionar pasta de saída (ex.: AnimStance Patches ou Data)" };
        if (dlg.ShowDialog() == true)
        {
            OutputDirBox.Text = dlg.FolderName;
            RefreshRegistryState();
        }
    }

    private void RefreshRegistry_Click(object sender, RoutedEventArgs e)
    {
        RefreshRegistryState();
        StatusText.Text = $"Slots atualizados: {_registry.FreeSlotCount} livres de {SlotPool.DefaultSlotCount}.";
    }

    private void FilterOption_Changed(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(SourcePathBox.Text))
            ScanPath(SourcePathBox.Text.Trim());
    }

    private void RefreshRegistryState()
    {
        _registry = StanceRegistry.Scan(BaseModDirBox.Text.Trim(), OutputDirBox.Text.Trim());
        SlotsSummaryText.Text = $"Slots livres: {_registry.FreeSlotCount} / {SlotPool.DefaultSlotCount} | Próx. pack: #{_registry.NextPackNumber}";
    }

    private void Scan_Click(object sender, RoutedEventArgs e)
    {
        ScanPath(SourcePathBox.Text.Trim());
    }

    private void ScanPath(string targetPath)
    {
        RefreshRegistryState();
        _allCandidates.Clear();
        PatchPreviewBox.Text = string.Empty;
        FragmentPreviewBox.Text = string.Empty;

        if (string.IsNullOrWhiteSpace(targetPath) || (!Directory.Exists(targetPath) && !File.Exists(targetPath)))
        {
            StatusText.Text = "Caminho inválido ou inexistente.";
            return;
        }

        bool includeSpecificWeapons = IncludeSpecificWeaponsCheckBox.IsChecked == true;
        var modRoots = DiscoverModRoots(targetPath);

        foreach (string modRoot in modRoots)
        {
            string modName = Path.GetFileName(modRoot.TrimEnd('/', '\\'));
            string cleanBaseName = ModAnalyzer.CleanModName(modName);
            string baseDir = ResolveBaseDataDir(modRoot);
            string? animsDir = FindSubDirCaseInsensitive(baseDir, "meshes", "actors", "character", "animations");
            if (animsDir == null) continue;

            // 1) DAR _CustomConditions subfolders
            string? darCustom = FindSubDirCaseInsensitive(animsDir, "DynamicAnimationReplacer", "_CustomConditions");
            if (darCustom != null)
            {
                foreach (string condFile in Directory.GetFiles(darCustom, "_conditions.txt", SearchOption.AllDirectories)
                             .OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
                {
                    var (raw, _) = ReadFileWithBom(condFile);
                    bool isSpecific = RxIsWorn.IsMatch(raw);
                    if (isSpecific && !includeSpecificWeapons)
                        continue;

                    int rightType = ExtractDarRightType(raw);
                    string categoryId = MapDarTypeToCategory(rightType);
                    string shortClass = ShortWeaponLabel(categoryId);
                    string subFolderName = Path.GetFileName(Path.GetDirectoryName(condFile) ?? string.Empty);

                    uint existingEff = TextPatcher.DarFindSelector(raw, _registry.PluginName);
                    bool alreadyPatched = existingEff != 0;

                    string status = alreadyPatched
                        ? $"Já patcheado (0x{existingEff:X})"
                        : isSpecific ? "Arma específica (IsWorn)" : "Pronto";

                    _allCandidates.Add(new PatchCandidateItem
                    {
                        Selected = !alreadyPatched && !isSpecific,
                        ModName = modName,
                        ModRoot = modRoot,
                        BaseDir = baseDir,
                        Kind = "dar",
                        TargetFilePath = condFile,
                        RelativeTarget = $"_CustomConditions/{subFolderName}/_conditions.txt",
                        CategoryId = categoryId,
                        IsSpecificWeapon = isSpecific,
                        AlreadyPatched = alreadyPatched,
                        ExistingEffectId = alreadyPatched ? existingEff : null,
                        StatusLabel = status,
                        MenuName = $"{cleanBaseName} {shortClass}".Trim()
                    });
                }
            }

            // 2) OAR config.json / user.json subfolders
            string? oarDir = FindSubDirCaseInsensitive(animsDir, "OpenAnimationReplacer");
            if (oarDir != null)
            {
                foreach (string packFolder in Directory.GetDirectories(oarDir).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
                {
                    foreach (string subDir in Directory.GetDirectories(packFolder, "*", SearchOption.AllDirectories)
                                 .OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
                    {
                        string userJson = Path.Combine(subDir, "user.json");
                        string cfgJson = Path.Combine(subDir, "config.json");
                        string? chosen = File.Exists(userJson) ? userJson : (File.Exists(cfgJson) ? cfgJson : null);
                        if (chosen == null) continue;

                        var (raw, _) = ReadFileWithBom(chosen);
                        bool isSpecific = raw.Contains("\"IsWorn\"", StringComparison.OrdinalIgnoreCase);
                        if (isSpecific && !includeSpecificWeapons)
                            continue;

                        int oarType = ExtractOarRightType(raw);
                        string categoryId = MapOarTypeToCategory(oarType);
                        string shortClass = ShortWeaponLabel(categoryId);
                        string relTarget = Path.GetRelativePath(baseDir, chosen).Replace('\\', '/');

                        uint existingEff = TextPatcher.OarFindSelector(raw, _registry.PluginName);
                        bool alreadyPatched = existingEff != 0;

                        string status = alreadyPatched
                            ? $"Já patcheado (0x{existingEff:X})"
                            : isSpecific ? "Arma específica (IsWorn)" : "Pronto";

                        _allCandidates.Add(new PatchCandidateItem
                        {
                            Selected = !alreadyPatched && !isSpecific,
                            ModName = modName,
                            ModRoot = modRoot,
                            BaseDir = baseDir,
                            Kind = "oar",
                            TargetFilePath = chosen,
                            RelativeTarget = relTarget,
                            CategoryId = categoryId,
                            IsSpecificWeapon = isSpecific,
                            AlreadyPatched = alreadyPatched,
                            ExistingEffectId = alreadyPatched ? existingEff : null,
                            StatusLabel = status,
                            MenuName = $"{cleanBaseName} {shortClass}".Trim()
                        });
                    }
                }
            }
        }

        StatusText.Text = $"Encontrados {_allCandidates.Count} conjunto(s) em {modRoots.Count} pasta(s).";
        if (_allCandidates.Count > 0)
            CandidatesGrid.SelectedIndex = 0;
    }

    private void CandidatesGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CandidatesGrid.SelectedItem is not PatchCandidateItem item)
            return;

        UpdatePreviewsForItem(item);
    }

    private void UpdatePreviewsForItem(PatchCandidateItem item)
    {
        var (raw, _) = ReadFileWithBom(item.TargetFilePath);
        uint previewEffect = item.AlreadyPatched && item.ExistingEffectId.HasValue
            ? item.ExistingEffectId.Value
            : SlotPool.SlotEffect(PeekNextSlot());

        PatchResult patched = item.Kind == "dar"
            ? TextPatcher.DarAddSelector(raw, _registry.PluginName, previewEffect)
            : TextPatcher.OarAddSelector(raw, _registry.PluginName, previewEffect);

        PatchPreviewBox.Text = patched.Ok ? patched.Text : $"Recusado: {patched.Note}\n\n{raw}";

        int previewSlot = Math.Max(1, SlotPool.SlotFromEffect(previewEffect));
        uint spellId = SlotPool.SlotSpell(previewSlot);
        string catLabel = WeaponTables.CategoryLabels.TryGetValue(item.CategoryId, out var lbl) ? lbl : item.CategoryId;
        int packNum = _registry.NextPackNumber;

        FragmentPreviewBox.Text =
            $"; pack{packNum:D3}-{ModAnalyzer.Slug(item.MenuName)}.ini\n" +
            $"[Category.{item.CategoryId}]\n" +
            $"Label={catLabel}\n" +
            $"Style0=Default (MCO)|0\n" +
            $"Style{previewSlot}={packNum}. {item.MenuName}|0x{spellId:X}\n";
    }

    private void ApplySelected_Click(object sender, RoutedEventArgs e)
    {
        var selectedItems = _allCandidates.Where(c => c.Selected).ToList();
        if (selectedItems.Count == 0)
        {
            MessageBox.Show(this, "Nenhum item selecionado para aplicar.", "AnimStance Patcher",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        string outRoot = OutputDirBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(outRoot))
        {
            MessageBox.Show(this, "Indica uma pasta de saída (ex.: AnimStance Patches).", "AnimStance Patcher",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        RefreshRegistryState();
        var usedSlots = new HashSet<int>(_registry.UsedSlots);
        int packNumber = _registry.NextPackNumber;
        int appliedCount = 0;

        try
        {
            foreach (var item in selectedItems)
            {
                var (raw, hasBom) = ReadFileWithBom(item.TargetFilePath);

                int slot = item.AlreadyPatched && item.ExistingEffectId.HasValue
                    ? Math.Max(1, SlotPool.SlotFromEffect(item.ExistingEffectId.Value))
                    : StanceRegistry.AllocateNextFreeSlot(usedSlots);

                uint effectId = SlotPool.SlotEffect(slot);

                PatchResult res = item.Kind == "dar"
                    ? TextPatcher.DarAddSelector(raw, _registry.PluginName, effectId)
                    : TextPatcher.OarAddSelector(raw, _registry.PluginName, effectId);

                if (!res.Ok)
                {
                    MessageBox.Show(this, $"Falha em {item.RelativeTarget}: {res.Note}", "Aviso",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    continue;
                }

                string destFile = Path.Combine(outRoot, item.RelativeTarget.Replace('/', Path.DirectorySeparatorChar));
                string? destDir = Path.GetDirectoryName(destFile);
                if (!string.IsNullOrEmpty(destDir))
                    Directory.CreateDirectory(destDir);

                WriteFileWithBom(destFile, res.Text, hasBom);

                string menuStyleName = string.IsNullOrWhiteSpace(item.MenuName)
                    ? $"{ModAnalyzer.CleanModName(item.ModName)} {ShortWeaponLabel(item.CategoryId)}"
                    : item.MenuName.Trim();

                int catExistingCount = _registry.Styles.Count(s =>
                    string.Equals(s.CategoryId, item.CategoryId, StringComparison.OrdinalIgnoreCase));
                StanceRegistry.WriteFragment(
                    outputDataRoot: outRoot,
                    packNumber: packNumber,
                    styleName: menuStyleName,
                    categoryId: item.CategoryId,
                    slot: slot,
                    plugin: _registry.PluginName,
                    patchedRelativePaths: new[] { item.RelativeTarget },
                    existingStylesInCategory: catExistingCount);

                packNumber++;
                appliedCount++;
            }

            RefreshRegistryState();
            StatusText.Text = $"Concluído: {appliedCount} conjunto(s) gravado(s) em '{outRoot}' (inclui SKSE/Plugins/AnimStance.d/*.ini).";
            MessageBox.Show(this,
                $"Aplicados {appliedCount} conjunto(s) em:\n{outRoot}\n\nAtiva essa pasta no MO2 abaixo do pack e do AnimStance.",
                "AnimStance Patcher", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Erro durante a aplicação:\n{ex.Message}", "Erro",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private int PeekNextSlot()
    {
        for (int s = 1; s <= SlotPool.DefaultSlotCount; s++)
            if (!_registry.UsedSlots.Contains(s)) return s;
        return 3;
    }

    private static List<string> DiscoverModRoots(string path)
    {
        var roots = new List<string>();
        if (File.Exists(path))
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
            {
                string modRoot = AscendToModRoot(dir);
                roots.Add(modRoot);
            }
            return roots;
        }

        if (HasAnimationTree(path))
        {
            roots.Add(path);
            return roots;
        }

        foreach (string sub in Directory.GetDirectories(path).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            if (HasAnimationTree(sub))
                roots.Add(sub);
        }
        return roots;
    }

    private static string AscendToModRoot(string startDir)
    {
        string cur = startDir;
        while (!string.IsNullOrEmpty(cur))
        {
            if (string.Equals(Path.GetFileName(cur), "meshes", StringComparison.OrdinalIgnoreCase))
            {
                var parent = Directory.GetParent(cur);
                if (parent != null) return parent.FullName;
            }
            var next = Directory.GetParent(cur);
            if (next == null) break;
            cur = next.FullName;
        }
        return startDir;
    }

    private static string ResolveBaseDataDir(string modRoot)
    {
        string dataSub = Path.Combine(modRoot, "Data");
        if (Directory.Exists(Path.Combine(dataSub, "meshes")))
            return dataSub;
        return modRoot;
    }

    private static bool HasAnimationTree(string folder)
    {
        string baseDir = ResolveBaseDataDir(folder);
        return FindSubDirCaseInsensitive(baseDir, "meshes", "actors", "character", "animations") != null;
    }

    private static string? FindSubDirCaseInsensitive(string start, params string[] parts)
    {
        string cur = start;
        foreach (string part in parts)
        {
            if (!Directory.Exists(cur)) return null;
            string? match = Directory.GetDirectories(cur)
                .FirstOrDefault(d => string.Equals(Path.GetFileName(d), part, StringComparison.OrdinalIgnoreCase));
            if (match == null) return null;
            cur = match;
        }
        return cur;
    }

    private static int ExtractDarRightType(string condText)
    {
        foreach (Match m in RxDarRight.Matches(condText))
        {
            if (!m.Groups[1].Success && int.TryParse(m.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
                return v;
        }
        return -1;
    }

    private static int ExtractOarRightType(string jsonText)
    {
        try
        {
            using var doc = JsonDocument.Parse(jsonText);
            if (doc.RootElement.TryGetProperty("conditions", out var conds) && conds.ValueKind == JsonValueKind.Array)
            {
                foreach (var c in conds.EnumerateArray())
                {
                    if (c.ValueKind != JsonValueKind.Object) continue;
                    if (c.TryGetProperty("condition", out var ce) && ce.GetString() == "IsEquippedType" &&
                        c.TryGetProperty("Type", out var tObj) && tObj.TryGetProperty("value", out var vEl))
                    {
                        bool isLeft = c.TryGetProperty("Left hand", out var lh) && lh.ValueKind == JsonValueKind.True;
                        if (!isLeft && vEl.ValueKind == JsonValueKind.Number && vEl.TryGetInt32(out int val))
                            return val;
                    }
                }
            }
        }
        catch { }
        return -1;
    }

    private static string MapDarTypeToCategory(int darType) =>
        WeaponTables.DefaultDarMap.TryGetValue(darType, out var cat) ? cat : "OneHandSword";

    private static string MapOarTypeToCategory(int oarType) =>
        WeaponTables.DefaultOarMap.TryGetValue(oarType, out var cat) ? cat : "OneHandSword";

    private static string ShortWeaponLabel(string categoryId) => categoryId switch
    {
        "Unarmed" => "Unarmed",
        "OneHandSword" => "Sword 1H",
        "Dagger" => "Dagger",
        "OneHandAxe" => "Axe 1H",
        "OneHandMace" => "Mace 1H",
        "TwoHandSword" => "Greatsword 2H",
        "TwoHandAxe" => "Axe/Hammer 2H",
        "Bow" => "Bow",
        "Staff" => "Staff",
        "Crossbow" => "Crossbow",
        _ => categoryId
    };

    private static (string Text, bool HasBom) ReadFileWithBom(string path)
    {
        byte[] raw = File.ReadAllBytes(path);
        bool hasBom = raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF;
        string text = hasBom
            ? Encoding.UTF8.GetString(raw, 3, raw.Length - 3)
            : Encoding.UTF8.GetString(raw);
        return (text, hasBom);
    }

    private static void WriteFileWithBom(string path, string text, bool hasBom)
    {
        string full = Path.GetFullPath(path);
        string tmp = full + "." + Guid.NewGuid().ToString("N") + ".tmp";
        byte[] body = Encoding.UTF8.GetBytes(text);
        if (hasBom)
        {
            var buf = new byte[3 + body.Length];
            buf[0] = 0xEF; buf[1] = 0xBB; buf[2] = 0xBF;
            Buffer.BlockCopy(body, 0, buf, 3, body.Length);
            File.WriteAllBytes(tmp, buf);
        }
        else
        {
            File.WriteAllBytes(tmp, body);
        }
        File.Move(tmp, full, overwrite: true);
    }
}
