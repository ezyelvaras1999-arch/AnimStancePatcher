using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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
    public IReadOnlyList<string> AllTargetFilePaths { get; init; } = Array.Empty<string>();
    public string RelativeTarget { get; init; } = string.Empty;
    public string CategoryId { get; init; } = "OneHandSword";
    public string CombinationLabel { get; init; } = "Sword 1H";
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
        EditMenuNameBox.Text = string.Empty;
        PatchPreviewBox.Text = string.Empty;
        FragmentPreviewBox.Text = string.Empty;

        if (string.IsNullOrWhiteSpace(targetPath) || (!Directory.Exists(targetPath) && !File.Exists(targetPath)))
        {
            StatusText.Text = "Caminho inválido ou inexistente.";
            return;
        }

        bool includeSpecificWeapons = IncludeSpecificWeaponsCheckBox.IsChecked == true;
        var modRoots = DiscoverModRoots(targetPath);
        int skippedNonCombat = 0;

        foreach (string modRoot in modRoots)
        {
            string modName = Path.GetFileName(modRoot.TrimEnd('/', '\\'));
            string cleanBaseName = ModAnalyzer.CleanModName(modName);
            string baseDir = ResolveBaseDataDir(modRoot);
            string? animsDir = FindSubDirCaseInsensitive(baseDir, "meshes", "actors", "character", "animations");
            if (animsDir == null) continue;

            // 1) DAR _CustomConditions subfolders (agrupa variantes direcionais/keytrace da mesma arma/combinação)
            string? darCustom = FindSubDirCaseInsensitive(animsDir, "DynamicAnimationReplacer", "_CustomConditions");
            if (darCustom != null)
            {
                var classifiedDarSubs = new List<(string FilePath, string SubFolderName, CombatClassification Cls, uint ExistingEff)>();
                foreach (string condFile in Directory.GetFiles(darCustom, "_conditions.txt", SearchOption.AllDirectories)
                             .OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
                {
                    string folder = Path.GetDirectoryName(condFile) ?? string.Empty;
                    var hkxFiles = Directory.Exists(folder)
                        ? Directory.GetFiles(folder, "*.hkx").Select(Path.GetFileName).Where(n => n != null).Cast<string>().ToList()
                        : new List<string>();

                    var (raw, _) = ReadFileWithBom(condFile);
                    string subFolderName = Path.GetFileName(folder);
                    var cls = ModAnalyzer.ClassifyDar(raw, $"{cleanBaseName} {subFolderName}", hkxFiles);

                    if (!cls.IsCombatWeapon)
                    {
                        skippedNonCombat++;
                        continue;
                    }
                    if (cls.IsSpecificWeapon && !includeSpecificWeapons)
                        continue;

                    uint existingEff = TextPatcher.DarFindSelector(raw, _registry.PluginName);
                    classifiedDarSubs.Add((condFile, subFolderName, cls, existingEff));
                }

                foreach (var group in classifiedDarSubs.GroupBy(x => (x.Cls.CategoryId, x.Cls.CombinationLabel, x.Cls.IsSpecificWeapon)))
                {
                    var items = group.ToList();
                    var primary = items[0];
                    var allPaths = items.Select(i => i.FilePath).ToList();
                    bool allPatched = items.All(i => i.ExistingEff != 0);
                    uint? existingEff = allPatched ? primary.ExistingEff : null;

                    string relTarget = items.Count == 1
                        ? $"_CustomConditions/{primary.SubFolderName}/_conditions.txt"
                        : $"_CustomConditions ({items.Count} variantes)";

                    string status = allPatched
                        ? $"Já patcheado (0x{existingEff:X})"
                        : primary.Cls.IsSpecificWeapon ? "Arma específica" : "Pronto";

                    _allCandidates.Add(new PatchCandidateItem
                    {
                        Selected = !allPatched && !primary.Cls.IsSpecificWeapon,
                        ModName = modName,
                        ModRoot = modRoot,
                        BaseDir = baseDir,
                        Kind = "dar",
                        TargetFilePath = primary.FilePath,
                        AllTargetFilePaths = allPaths,
                        RelativeTarget = relTarget,
                        CategoryId = primary.Cls.CategoryId,
                        CombinationLabel = primary.Cls.CombinationLabel,
                        IsSpecificWeapon = primary.Cls.IsSpecificWeapon,
                        AlreadyPatched = allPatched,
                        ExistingEffectId = existingEff,
                        StatusLabel = status,
                        MenuName = ModAnalyzer.SuggestMenuName(cleanBaseName, primary.Cls.CombinationLabel)
                    });
                }
            }

            // 2) OAR packs (groups directional/variant subfolders belonging to the same OAR pack folder)
            string? oarDir = FindSubDirCaseInsensitive(animsDir, "OpenAnimationReplacer");
            if (oarDir != null)
            {
                foreach (string packFolder in Directory.GetDirectories(oarDir).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
                {
                    string packFolderName = Path.GetFileName(packFolder);
                    string oarDisplayPackName = ReadOarPackDisplayName(packFolder, packFolderName);

                    var subJsonFiles = new List<string>();
                    foreach (string subDir in Directory.GetDirectories(packFolder, "*", SearchOption.AllDirectories)
                                 .OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
                    {
                        string userJson = Path.Combine(subDir, "user.json");
                        string cfgJson = Path.Combine(subDir, "config.json");
                        string? chosen = File.Exists(userJson) ? userJson : (File.Exists(cfgJson) ? cfgJson : null);
                        if (chosen != null)
                            subJsonFiles.Add(chosen);
                    }

                    if (subJsonFiles.Count == 0)
                        continue;

                    // Classify each subfolder JSON
                    var classifiedSubs = new List<(string FilePath, CombatClassification Cls, uint ExistingEff)>();
                    foreach (string jsonPath in subJsonFiles)
                    {
                        string subDir = Path.GetDirectoryName(jsonPath) ?? string.Empty;
                        var hkxFiles = Directory.Exists(subDir)
                            ? Directory.GetFiles(subDir, "*.hkx").Select(Path.GetFileName).Where(n => n != null).Cast<string>().ToList()
                            : new List<string>();

                        var (raw, _) = ReadFileWithBom(jsonPath);
                        string subFolderName = Path.GetFileName(subDir);
                        var cls = ModAnalyzer.ClassifyOar(raw, $"{oarDisplayPackName} {subFolderName}", hkxFiles);
                        if (!cls.IsCombatWeapon)
                        {
                            skippedNonCombat++;
                            continue;
                        }
                        if (cls.IsSpecificWeapon && !includeSpecificWeapons)
                            continue;

                        uint existingEff = TextPatcher.OarFindSelector(raw, _registry.PluginName);
                        classifiedSubs.Add((jsonPath, cls, existingEff));
                    }

                    if (classifiedSubs.Count == 0)
                        continue;

                    // Group directional/variant subfolders under the same OAR pack if they share the same weapon/combination
                    foreach (var group in classifiedSubs.GroupBy(x => (x.Cls.CategoryId, x.Cls.CombinationLabel, x.Cls.IsSpecificWeapon)))
                    {
                        var items = group.ToList();
                        var primary = items[0];
                        var allPaths = items.Select(i => i.FilePath).ToList();
                        bool allPatched = items.All(i => i.ExistingEff != 0);
                        uint? existingEff = allPatched ? primary.ExistingEff : null;

                        string relTarget = items.Count == 1
                            ? Path.GetRelativePath(baseDir, primary.FilePath).Replace('\\', '/')
                            : $"{Path.GetRelativePath(baseDir, packFolder).Replace('\\', '/')} ({items.Count} variantes)";

                        string status = allPatched
                            ? $"Já patcheado (0x{existingEff:X})"
                            : primary.Cls.IsSpecificWeapon ? "Arma específica (IsWorn)" : "Pronto";

                        string baseSuggestion = IsGenericFolderName(oarDisplayPackName)
                            ? cleanBaseName
                            : oarDisplayPackName;

                        _allCandidates.Add(new PatchCandidateItem
                        {
                            Selected = !allPatched && !primary.Cls.IsSpecificWeapon,
                            ModName = modName,
                            ModRoot = modRoot,
                            BaseDir = baseDir,
                            Kind = "oar",
                            TargetFilePath = primary.FilePath,
                            AllTargetFilePaths = allPaths,
                            RelativeTarget = relTarget,
                            CategoryId = primary.Cls.CategoryId,
                            CombinationLabel = primary.Cls.CombinationLabel,
                            IsSpecificWeapon = primary.Cls.IsSpecificWeapon,
                            AlreadyPatched = allPatched,
                            ExistingEffectId = existingEff,
                            StatusLabel = status,
                            MenuName = ModAnalyzer.SuggestMenuName(baseSuggestion, primary.Cls.CombinationLabel)
                        });
                    }
                }
            }
        }

        StatusText.Text = $"Encontrados {_allCandidates.Count} conjunto(s) de combate em {modRoots.Count} pasta(s) ({skippedNonCombat} fora de combate ignorado(s)).";
        if (_allCandidates.Count > 0)
            CandidatesGrid.SelectedIndex = 0;
    }

    private void CandidatesGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CandidatesGrid.SelectedItem is not PatchCandidateItem item)
        {
            EditMenuNameBox.Text = string.Empty;
            PatchPreviewBox.Text = string.Empty;
            FragmentPreviewBox.Text = string.Empty;
            return;
        }

        EditMenuNameBox.Text = item.MenuName;
        UpdatePreviewsForItem(item);
    }

    private void CandidatesGrid_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
    {
        if (e.Row.Item is PatchCandidateItem item && e.EditingElement is TextBox tb)
        {
            item.MenuName = tb.Text;
            EditMenuNameBox.Text = item.MenuName;
            UpdatePreviewsForItem(item);
        }
    }

    private void EditMenuNameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ApplyMenuName_Click(sender, e);
            e.Handled = true;
        }
    }

    private void ApplyMenuName_Click(object sender, RoutedEventArgs e)
    {
        if (CandidatesGrid.SelectedItem is not PatchCandidateItem item)
            return;

        string newName = EditMenuNameBox.Text.Trim();
        if (string.IsNullOrEmpty(newName))
            return;

        item.MenuName = newName;
        UpdatePreviewsForItem(item);
        StatusText.Text = $"Nome atualizado para '{newName}'.";
    }

    private void RemoveSelectedItems_Click(object sender, RoutedEventArgs e)
    {
        var toRemove = CandidatesGrid.SelectedItems.Cast<PatchCandidateItem>().ToList();
        if (toRemove.Count == 0)
            toRemove = _allCandidates.Where(c => c.Selected).ToList();

        if (toRemove.Count == 0)
        {
            StatusText.Text = "Nenhum item selecionado na lista para remover.";
            return;
        }

        foreach (var item in toRemove)
            _allCandidates.Remove(item);

        if (_allCandidates.Count > 0)
            CandidatesGrid.SelectedIndex = 0;
        else
        {
            EditMenuNameBox.Text = string.Empty;
            PatchPreviewBox.Text = string.Empty;
            FragmentPreviewBox.Text = string.Empty;
        }

        StatusText.Text = $"Removido(s) {toRemove.Count} item(ns) da lista ({_allCandidates.Count} restante(s)).";
    }

    private void ClearAllItems_Click(object sender, RoutedEventArgs e)
    {
        int count = _allCandidates.Count;
        _allCandidates.Clear();
        EditMenuNameBox.Text = string.Empty;
        PatchPreviewBox.Text = string.Empty;
        FragmentPreviewBox.Text = string.Empty;
        StatusText.Text = count > 0 ? "Lista limpa." : "A lista já está vazia.";
    }

    private void UpdatePreviewsForItem(PatchCandidateItem item)
    {
        if (string.IsNullOrEmpty(item.TargetFilePath) || !File.Exists(item.TargetFilePath))
            return;

        var (raw, _) = ReadFileWithBom(item.TargetFilePath);
        uint previewEffect = item.AlreadyPatched && item.ExistingEffectId.HasValue
            ? item.ExistingEffectId.Value
            : SlotPool.SlotEffect(PeekNextSlot());

        PatchResult patched = item.Kind == "dar"
            ? TextPatcher.DarAddSelector(raw, _registry.PluginName, previewEffect, allowOr: true)
            : TextPatcher.OarAddSelector(raw, _registry.PluginName, previewEffect);

        string headerNote = item.AllTargetFilePaths.Count > 1
            ? $"; [Pack agrupado: {item.AllTargetFilePaths.Count} variantes/direcionais receberão este mesmo slot]\n"
            : string.Empty;

        PatchPreviewBox.Text = headerNote + (patched.Ok ? patched.Text : $"Recusado: {patched.Note}\n\n{raw}");

        int previewSlot = Math.Max(1, SlotPool.SlotFromEffect(previewEffect));
        uint spellId = SlotPool.SlotSpell(previewSlot);
        string catLabel = WeaponTables.CategoryLabels.TryGetValue(item.CategoryId, out var lbl) ? lbl : item.CategoryId;
        int packNum = _registry.NextPackNumber;

        FragmentPreviewBox.Text =
            $"; pack{packNum:D3}-{ModAnalyzer.Slug(item.MenuName)}.ini\n" +
            $"[Category.{item.CategoryId}]\n" +
            $"Label={catLabel}\n" +
            $"Style1=Default|0\n" +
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
                int slot = item.AlreadyPatched && item.ExistingEffectId.HasValue
                    ? Math.Max(1, SlotPool.SlotFromEffect(item.ExistingEffectId.Value))
                    : StanceRegistry.AllocateNextFreeSlot(usedSlots);

                uint effectId = SlotPool.SlotEffect(slot);
                var targets = item.AllTargetFilePaths.Count > 0 ? item.AllTargetFilePaths : new[] { item.TargetFilePath };
                var patchedRelPaths = new List<string>();

                foreach (string targetFile in targets)
                {
                    var (raw, hasBom) = ReadFileWithBom(targetFile);
                    PatchResult res = item.Kind == "dar"
                        ? TextPatcher.DarAddSelector(raw, _registry.PluginName, effectId, allowOr: true)
                        : TextPatcher.OarAddSelector(raw, _registry.PluginName, effectId);

                    if (!res.Ok)
                    {
                        MessageBox.Show(this, $"Falha em {targetFile}: {res.Note}", "Aviso",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
                        continue;
                    }

                    string relFile = Path.GetRelativePath(item.BaseDir, targetFile).Replace('\\', '/');
                    string destFile = Path.Combine(outRoot, relFile.Replace('/', Path.DirectorySeparatorChar));
                    string? destDir = Path.GetDirectoryName(destFile);
                    if (!string.IsNullOrEmpty(destDir))
                        Directory.CreateDirectory(destDir);

                    WriteFileWithBom(destFile, res.Text, hasBom);
                    patchedRelPaths.Add(relFile);
                }

                if (patchedRelPaths.Count == 0)
                    continue;

                string menuStyleName = string.IsNullOrWhiteSpace(item.MenuName)
                    ? ModAnalyzer.SuggestMenuName(item.ModName, item.CombinationLabel)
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
                    patchedRelativePaths: patchedRelPaths,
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

    private static string ReadOarPackDisplayName(string packFolder, string fallbackFolderName)
    {
        string modCfg = Path.Combine(packFolder, "config.json");
        if (File.Exists(modCfg))
        {
            try
            {
                var (raw, _) = ReadFileWithBom(modCfg);
                using var doc = JsonDocument.Parse(raw);
                if (doc.RootElement.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String)
                {
                    string? n = nameEl.GetString();
                    if (!string.IsNullOrWhiteSpace(n) && !IsGenericFolderName(n))
                        return n.Trim();
                }
            }
            catch { }
        }
        return fallbackFolderName;
    }

    private static bool IsGenericFolderName(string name)
    {
        string t = name.Trim();
        return t.Length == 0 ||
               t.All(char.IsDigit) ||
               t.Equals("animations", StringComparison.OrdinalIgnoreCase) ||
               t.Equals("default", StringComparison.OrdinalIgnoreCase) ||
               t.Equals("main", StringComparison.OrdinalIgnoreCase);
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
                roots.Add(AscendToModRoot(dir));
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
