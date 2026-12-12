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
using System.Windows.Media;
using AnimStance.Core;
using Microsoft.Win32;

namespace AnimStance.Gui;

public sealed class PatchCandidateItem : INotifyPropertyChanged
{
    private bool _selected;
    private string _menuName = string.Empty;
    private string _statusLabel = "Ready";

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
    public bool NeedsAttention { get; init; }
    public string AttentionReason { get; init; } = string.Empty;
    public string StatusKey { get; init; } = "ready";

    public string StatusLabel
    {
        get => _statusLabel;
        set { if (_statusLabel != value) { _statusLabel = value; OnPropertyChanged(); } }
    }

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
    private static readonly Brush WhiteBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF));
    private static readonly Brush RedAlertBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0x5C, 0x5C));

    private readonly ObservableCollection<PatchCandidateItem> _allCandidates = new();
    private RegistrySnapshot _registry = new();
    private string _lang = "en";

    public MainWindow()
    {
        InitializeComponent();
        CandidatesGrid.ItemsSource = _allCandidates;

        string exeDir = AppDomain.CurrentDomain.BaseDirectory;
        OutputDirBox.Text = Path.Combine(exeDir, "AnimStance Patches");
        BaseModDirBox.Text = exeDir;
        LanguageCombo.SelectedIndex = 0;
        ApplyLanguage("en");
        RefreshRegistryState();
        LoadHotkeyFromIni();
    }

    private string T(string key, params object[] args)
    {
        string raw = (_lang, key) switch
        {
            // English (Default)
            ("en", "Subtitle") => "Drag a mod folder, an OAR/DAR pack, or MO2's 'mods' folder here.",
            ("en", "Hotkey") => "Menu Hotkey:",
            ("en", "Language") => "Language:",
            ("en", "SlotsSummary") => "Free slots: {0} / {1} | Next pack: #{2}",
            ("en", "SourceLabel") => "Mods Folder / Target Mod:",
            ("en", "BrowseFolder") => "Folder...",
            ("en", "BrowseFile") => "File...",
            ("en", "OutputLabel") => "Patch Output (MO2):",
            ("en", "BrowseOutput") => "Choose Output...",
            ("en", "BaseModLabel") => "Main Mod / ESP:",
            ("en", "RefreshSlots") => "Refresh Slots",
            ("en", "DetectedHeader") => "Detected Combat Packs / Sets",
            ("en", "IncludeSpecific") => "Include specific weapons (IsWorn)",
            ("en", "ColApply") => "Apply",
            ("en", "ColMod") => "Mod / Pack",
            ("en", "ColTarget") => "Target (OAR / DAR)",
            ("en", "ColCombo") => "Detected Combo",
            ("en", "ColCategory") => "Category",
            ("en", "ColMenuName") => "Menu Name (Editable)",
            ("en", "ColStatus") => "Status",
            ("en", "EditName") => "Edit Name:",
            ("en", "ApplyName") => "Apply Name",
            ("en", "RemoveSelected") => "Remove Selected",
            ("en", "ClearList") => "Clear List",
            ("en", "PackPreview") => "Pack Preview (config.json / _conditions.txt)",
            ("en", "FragmentPreview") => "Generated KHA-OS Fragment (AnimStance.d/*.ini)",
            ("en", "ScanBtn") => "Scan Folder",
            ("en", "ApplyBtn") => "Apply Selected + Generate .INI",
            ("en", "Ready") => "Ready.",
            ("en", "HotkeySaved") => "Menu hotkey saved to AnimStance.ini (DIK={0}).",
            ("en", "SlotsRefreshed") => "Slots refreshed: {0} free of {1}.",
            ("en", "InvalidPath") => "Invalid or missing path.",
            ("en", "ScanSummary") => "Found {0} combat set(s) in {1} folder(s) ({2} non-combat, {3} already registered skipped).",
            ("en", "ScanSummaryWarn") => "Found {0} combat set(s) ({1} needing attention/manual review; {2} non-combat, {3} already registered skipped).",
            ("en", "NameUpdated") => "Name updated to '{0}'.",
            ("en", "NoneToRemove") => "No item selected in the list to remove.",
            ("en", "RemovedItems") => "Removed {0} item(s) from the list ({1} remaining).",
            ("en", "ListCleared") => "List cleared.",
            ("en", "ListAlreadyEmpty") => "The list is already empty.",
            ("en", "NoneSelectedApply") => "No item selected to apply.",
            ("en", "MissingOutputDir") => "Please specify an output folder (e.g. AnimStance Patches).",
            ("en", "ApplyFailedFile") => "Failed on {0}: {1}",
            ("en", "WarningTitle") => "Attention",
            ("en", "ErrorTitle") => "Error",
            ("en", "ApplyDoneStatus") => "Done: {0} set(s) written to '{1}' (includes SKSE/Plugins/AnimStance.d/*.ini).",
            ("en", "ApplyDoneMsg") => "Applied {0} set(s) in:\n{1}\n\nEnable this folder in MO2 below the animation packs and AnimStance.",
            ("en", "ApplyErrorMsg") => "Error while applying:\n{0}",
            ("en", "StatusReady") => "Ready",
            ("en", "StatusPatched") => "Already patched (0x{0:X})",
            ("en", "StatusSpecific") => "Attention: Specific weapon (IsWorn)",
            ("en", "StatusAttention") => "Attention: {0}",
            ("en", "RefusedPrefix") => "REFUSED / MANUAL EDIT REQUIRED: {0}",
            ("en", "GroupedNote") => "; [Grouped pack: {0} variants/directional folders will share this slot]\n",
            ("en", "AttentionHeader") => "; [ATTENTION: {0}]\n",
            ("en", "DlgSelectFolder") => "Select mod folder or MO2 'mods' folder",
            ("en", "DlgSelectFile") => "Select config.json, user.json or _conditions.txt",
            ("en", "DlgSelectOutput") => "Select output folder (e.g. AnimStance Patches or Data)",

            // Portuguese (BR)
            ("pt-BR", "Subtitle") => "Arraste uma pasta de mod, um pack OAR/DAR ou a pasta 'mods' do MO2 para cá.",
            ("pt-BR", "Hotkey") => "Atalho Menu:",
            ("pt-BR", "Language") => "Idioma:",
            ("pt-BR", "SlotsSummary") => "Slots livres: {0} / {1} | Próx. pack: #{2}",
            ("pt-BR", "SourceLabel") => "Pasta Mods / Mod Alvo:",
            ("pt-BR", "BrowseFolder") => "Pasta...",
            ("pt-BR", "BrowseFile") => "Arquivo...",
            ("pt-BR", "OutputLabel") => "Saída Patch (MO2):",
            ("pt-BR", "BrowseOutput") => "Escolher Saída...",
            ("pt-BR", "BaseModLabel") => "Mod Principal / ESP:",
            ("pt-BR", "RefreshSlots") => "Atualizar Slots",
            ("pt-BR", "DetectedHeader") => "Packs / Conjuntos de Combate Detectados",
            ("pt-BR", "IncludeSpecific") => "Incluir armas específicas (IsWorn)",
            ("pt-BR", "ColApply") => "Aplicar",
            ("pt-BR", "ColMod") => "Mod / Pack",
            ("pt-BR", "ColTarget") => "Alvo (OAR / DAR)",
            ("pt-BR", "ColCombo") => "Combinação Detectada",
            ("pt-BR", "ColCategory") => "Categoria",
            ("pt-BR", "ColMenuName") => "Nome no Menu (Editável)",
            ("pt-BR", "ColStatus") => "Estado",
            ("pt-BR", "EditName") => "Editar Nome:",
            ("pt-BR", "ApplyName") => "Aplicar Nome",
            ("pt-BR", "RemoveSelected") => "Remover Selecionado(s)",
            ("pt-BR", "ClearList") => "Limpar Lista",
            ("pt-BR", "PackPreview") => "Pré-visualização do Pack (config.json / _conditions.txt)",
            ("pt-BR", "FragmentPreview") => "Fragmento Gerado para Menu KHA-OS (AnimStance.d/*.ini)",
            ("pt-BR", "ScanBtn") => "Analisar Pasta",
            ("pt-BR", "ApplyBtn") => "Aplicar Selecionados + Gerar .INI",
            ("pt-BR", "Ready") => "Pronto.",
            ("pt-BR", "HotkeySaved") => "Atalho do menu salvo em AnimStance.ini (DIK={0}).",
            ("pt-BR", "SlotsRefreshed") => "Slots atualizados: {0} livres de {1}.",
            ("pt-BR", "InvalidPath") => "Caminho inválido ou inexistente.",
            ("pt-BR", "ScanSummary") => "Encontrados {0} conjunto(s) de combate em {1} pasta(s) ({2} fora de combate, {3} já registrados ignorados).",
            ("pt-BR", "ScanSummaryWarn") => "Encontrados {0} conjunto(s) ({1} exigindo atenção/revisão manual; {2} fora de combate, {3} já registrados ignorados).",
            ("pt-BR", "NameUpdated") => "Nome atualizado para '{0}'.",
            ("pt-BR", "NoneToRemove") => "Nenhum item selecionado na lista para remover.",
            ("pt-BR", "RemovedItems") => "Removido(s) {0} item(ns) da lista ({1} restante(s)).",
            ("pt-BR", "ListCleared") => "Lista limpa.",
            ("pt-BR", "ListAlreadyEmpty") => "A lista já está vazia.",
            ("pt-BR", "NoneSelectedApply") => "Nenhum item selecionado para aplicar.",
            ("pt-BR", "MissingOutputDir") => "Indique uma pasta de saída (ex.: AnimStance Patches).",
            ("pt-BR", "ApplyFailedFile") => "Falha em {0}: {1}",
            ("pt-BR", "WarningTitle") => "Atenção",
            ("pt-BR", "ErrorTitle") => "Erro",
            ("pt-BR", "ApplyDoneStatus") => "Concluído: {0} conjunto(s) gravado(s) em '{1}' (inclui SKSE/Plugins/AnimStance.d/*.ini).",
            ("pt-BR", "ApplyDoneMsg") => "Aplicados {0} conjunto(s) em:\n{1}\n\nAtive essa pasta no MO2 abaixo dos packs e do AnimStance.",
            ("pt-BR", "ApplyErrorMsg") => "Erro durante a aplicação:\n{0}",
            ("pt-BR", "StatusReady") => "Pronto",
            ("pt-BR", "StatusPatched") => "Já patcheado (0x{0:X})",
            ("pt-BR", "StatusSpecific") => "Atenção: Arma específica (IsWorn)",
            ("pt-BR", "StatusAttention") => "Atenção: {0}",
            ("pt-BR", "RefusedPrefix") => "RECUSADO / EDIÇÃO MANUAL NECESSÁRIA: {0}",
            ("pt-BR", "GroupedNote") => "; [Pack agrupado: {0} variantes/direcionais receberão este mesmo slot]\n",
            ("pt-BR", "AttentionHeader") => "; [ATENÇÃO: {0}]\n",
            ("pt-BR", "DlgSelectFolder") => "Selecionar pasta do mod ou pasta 'mods' do MO2",
            ("pt-BR", "DlgSelectFile") => "Selecionar config.json, user.json ou _conditions.txt",
            ("pt-BR", "DlgSelectOutput") => "Selecionar pasta de saída (ex.: AnimStance Patches ou Data)",

            // Spanish
            ("es", "Subtitle") => "Arrastra una carpeta de mod, un pack OAR/DAR o la carpeta 'mods' de MO2 aquí.",
            ("es", "Hotkey") => "Atajo Menú:",
            ("es", "Language") => "Idioma:",
            ("es", "SlotsSummary") => "Ranuras libres: {0} / {1} | Próx. pack: #{2}",
            ("es", "SourceLabel") => "Carpeta Mods / Mod Objetivo:",
            ("es", "BrowseFolder") => "Carpeta...",
            ("es", "BrowseFile") => "Archivo...",
            ("es", "OutputLabel") => "Salida Patch (MO2):",
            ("es", "BrowseOutput") => "Elegir Salida...",
            ("es", "BaseModLabel") => "Mod Principal / ESP:",
            ("es", "RefreshSlots") => "Actualizar Ranuras",
            ("es", "DetectedHeader") => "Packs / Conjuntos de Combate Detectados",
            ("es", "IncludeSpecific") => "Incluir armas específicas (IsWorn)",
            ("es", "ColApply") => "Aplicar",
            ("es", "ColMod") => "Mod / Pack",
            ("es", "ColTarget") => "Objetivo (OAR / DAR)",
            ("es", "ColCombo") => "Combinación Detectada",
            ("es", "ColCategory") => "Categoría",
            ("es", "ColMenuName") => "Nombre en Menú (Editable)",
            ("es", "ColStatus") => "Estado",
            ("es", "EditName") => "Editar Nombre:",
            ("es", "ApplyName") => "Aplicar Nombre",
            ("es", "RemoveSelected") => "Eliminar Seleccionados",
            ("es", "ClearList") => "Limpiar Lista",
            ("es", "PackPreview") => "Vista Previa del Pack (config.json / _conditions.txt)",
            ("es", "FragmentPreview") => "Fragmento Generado para Menú KHA-OS (AnimStance.d/*.ini)",
            ("es", "ScanBtn") => "Analizar Carpeta",
            ("es", "ApplyBtn") => "Aplicar Seleccionados + Generar .INI",
            ("es", "Ready") => "Listo.",
            ("es", "HotkeySaved") => "Atajo del menú guardado en AnimStance.ini (DIK={0}).",
            ("es", "SlotsRefreshed") => "Ranuras actualizadas: {0} libres de {1}.",
            ("es", "InvalidPath") => "Ruta inválida o inexistente.",
            ("es", "ScanSummary") => "Se encontraron {0} conjunto(s) de combate en {1} carpeta(s) ({2} fuera de combate, {3} ya registrados omitidos).",
            ("es", "ScanSummaryWarn") => "Se encontraron {0} conjunto(s) ({1} requieren atención/revisión manual; {2} fuera de combate, {3} ya registrados omitidos).",
            ("es", "NameUpdated") => "Nombre actualizado a '{0}'.",
            ("es", "NoneToRemove") => "Ningún elemento seleccionado en la lista para eliminar.",
            ("es", "RemovedItems") => "Se eliminaron {0} elemento(s) de la lista ({1} restante(s)).",
            ("es", "ListCleared") => "Lista limpiada.",
            ("es", "ListAlreadyEmpty") => "La lista ya está vacía.",
            ("es", "NoneSelectedApply") => "Ningún elemento seleccionado para aplicar.",
            ("es", "MissingOutputDir") => "Indica una carpeta de salida (ej. AnimStance Patches).",
            ("es", "ApplyFailedFile") => "Error en {0}: {1}",
            ("es", "WarningTitle") => "Atención",
            ("es", "ErrorTitle") => "Error",
            ("es", "ApplyDoneStatus") => "Completado: {0} conjunto(s) guardado(s) en '{1}' (incluye SKSE/Plugins/AnimStance.d/*.ini).",
            ("es", "ApplyDoneMsg") => "Se aplicaron {0} conjunto(s) en:\n{1}\n\nActiva esta carpeta en MO2 debajo de los packs y de AnimStance.",
            ("es", "ApplyErrorMsg") => "Error al aplicar:\n{0}",
            ("es", "StatusReady") => "Listo",
            ("es", "StatusPatched") => "Ya parcheado (0x{0:X})",
            ("es", "StatusSpecific") => "Atención: Arma específica (IsWorn)",
            ("es", "StatusAttention") => "Atención: {0}",
            ("es", "RefusedPrefix") => "RECHAZADO / EDICIÓN MANUAL NECESARIA: {0}",
            ("es", "GroupedNote") => "; [Pack agrupado: {0} variantes/direccionales compartirán esta ranura]\n",
            ("es", "AttentionHeader") => "; [ATENCIÓN: {0}]\n",
            ("es", "DlgSelectFolder") => "Seleccionar carpeta del mod o carpeta 'mods' de MO2",
            ("es", "DlgSelectFile") => "Seleccionar config.json, user.json o _conditions.txt",
            ("es", "DlgSelectOutput") => "Seleccionar carpeta de salida (ej. AnimStance Patches o Data)",

            _ => key
        };

        return args.Length > 0 ? string.Format(raw, args) : raw;
    }

    private bool _loadingHotkey;

    private string? FindAnimStanceIniForRead()
    {
        foreach (string root in new[] { OutputDirBox.Text.Trim(), BaseModDirBox.Text.Trim() })
        {
            if (string.IsNullOrWhiteSpace(root)) continue;
            string p1 = Path.Combine(root, "SKSE", "Plugins", "AnimStance.ini");
            if (File.Exists(p1)) return p1;
            string p2 = Path.Combine(root, "Data", "SKSE", "Plugins", "AnimStance.ini");
            if (File.Exists(p2)) return p2;
        }
        return null;
    }

    private string GetAnimStanceIniWritePath()
    {
        string baseRoot = BaseModDirBox.Text.Trim();
        if (!string.IsNullOrWhiteSpace(baseRoot))
        {
            string dataPlugins = Path.Combine(baseRoot, "Data", "SKSE", "Plugins");
            if (Directory.Exists(Path.Combine(baseRoot, "Data")))
                return Path.Combine(dataPlugins, "AnimStance.ini");
            string rootPlugins = Path.Combine(baseRoot, "SKSE", "Plugins");
            if (Directory.Exists(rootPlugins) || File.Exists(Path.Combine(baseRoot, _registry.PluginName)))
                return Path.Combine(rootPlugins, "AnimStance.ini");
        }
        string outRoot = OutputDirBox.Text.Trim();
        return Path.Combine(string.IsNullOrWhiteSpace(outRoot) ? AppDomain.CurrentDomain.BaseDirectory : outRoot, "SKSE", "Plugins", "AnimStance.ini");
    }

    private void LoadHotkeyFromIni()
    {
        _loadingHotkey = true;
        try
        {
            int hk = 0;
            string? ini = FindAnimStanceIniForRead();
            if (ini != null)
            {
                foreach (string rawLine in File.ReadAllLines(ini, Encoding.UTF8))
                {
                    string line = rawLine.Trim();
                    if (line.StartsWith("Hotkey=", StringComparison.OrdinalIgnoreCase) &&
                        int.TryParse(line["Hotkey=".Length..].Trim(), out int val))
                    {
                        hk = val;
                        break;
                    }
                }
            }
            foreach (var obj in HotkeyCombo.Items)
            {
                if (obj is ComboBoxItem cbi && cbi.Tag is string tag && int.TryParse(tag, out int tval) && tval == hk)
                {
                    HotkeyCombo.SelectedItem = cbi;
                    return;
                }
            }
            HotkeyCombo.SelectedIndex = 0;
        }
        finally { _loadingHotkey = false; }
    }

    private void HotkeyCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingHotkey || HotkeyLabel == null) return;
        if (HotkeyCombo.SelectedItem is not ComboBoxItem cbi || cbi.Tag is not string tag || !int.TryParse(tag, out int dik))
            return;

        try
        {
            string iniPath = GetAnimStanceIniWritePath();
            string? dir = Path.GetDirectoryName(iniPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            if (File.Exists(iniPath))
            {
                var lines = File.ReadAllLines(iniPath, Encoding.UTF8).ToList();
                bool replaced = false;
                for (int i = 0; i < lines.Count; i++)
                {
                    if (lines[i].Trim().StartsWith("Hotkey=", StringComparison.OrdinalIgnoreCase))
                    {
                        lines[i] = $"Hotkey={dik}";
                        replaced = true;
                        break;
                    }
                }
                if (!replaced) lines.Add($"Hotkey={dik}");
                File.WriteAllLines(iniPath, lines, new UTF8Encoding(false));
            }
            else
            {
                File.WriteAllText(iniPath,
                    $"; AnimStance LE - base configuration\n[General]\nPlugin={_registry.PluginName}\nHotkey={dik}\n",
                    new UTF8Encoding(false));
            }
            SetStatus(T("HotkeySaved", dik), false);
        }
        catch { }
    }

    private void LanguageCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SubtitleText == null) return;
        if (LanguageCombo.SelectedItem is ComboBoxItem cbi && cbi.Tag is string code)
            ApplyLanguage(code);
    }

    private void ApplyLanguage(string langCode)
    {
        _lang = langCode;
        SubtitleText.Text = T("Subtitle");
        HotkeyLabel.Text = T("Hotkey");
        LanguageLabel.Text = T("Language");
        SourceLabel.Text = T("SourceLabel");
        BrowseFolderBtn.Content = T("BrowseFolder");
        BrowseFileBtn.Content = T("BrowseFile");
        OutputLabel.Text = T("OutputLabel");
        BrowseOutputBtn.Content = T("BrowseOutput");
        BaseModLabel.Text = T("BaseModLabel");
        RefreshSlotsBtn.Content = T("RefreshSlots");
        DetectedHeaderText.Text = T("DetectedHeader");
        IncludeSpecificWeaponsCheckBox.Content = T("IncludeSpecific");
        ColApply.Header = T("ColApply");
        ColMod.Header = T("ColMod");
        ColTarget.Header = T("ColTarget");
        ColCombo.Header = T("ColCombo");
        ColCategory.Header = T("ColCategory");
        ColMenuName.Header = T("ColMenuName");
        ColStatus.Header = T("ColStatus");
        EditNameLabel.Text = T("EditName");
        ApplyNameBtn.Content = T("ApplyName");
        RemoveSelectedBtn.Content = T("RemoveSelected");
        ClearListBtn.Content = T("ClearList");
        PackPreviewHeader.Text = T("PackPreview");
        FragmentPreviewHeader.Text = T("FragmentPreview");
        ScanBtn.Content = T("ScanBtn");
        ApplyBtn.Content = T("ApplyBtn");

        SlotsSummaryText.Text = T("SlotsSummary", _registry.FreeSlotCount, SlotPool.DefaultSlotCount, _registry.NextPackNumber);

        foreach (var item in _allCandidates)
        {
            item.StatusLabel = item.StatusKey switch
            {
                "patched" => T("StatusPatched", item.ExistingEffectId ?? 0),
                "specific" => T("StatusSpecific"),
                "attention" => T("StatusAttention", item.AttentionReason),
                _ => T("StatusReady")
            };
        }

        if (_allCandidates.Count == 0)
            SetStatus(T("Ready"), false);
        else if (CandidatesGrid.SelectedItem is PatchCandidateItem sel)
            UpdatePreviewsForItem(sel);
    }

    private void SetStatus(string text, bool isAlert)
    {
        StatusText.Text = text;
        StatusText.Foreground = isAlert ? RedAlertBrush : WhiteBrush;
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
        var dlg = new OpenFolderDialog { Title = T("DlgSelectFolder") };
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
            Title = T("DlgSelectFile"),
            Filter = "Packs OAR / DAR (*.json;*.txt)|*.json;*.txt|All (*.*)|*.*"
        };
        if (dlg.ShowDialog() == true)
        {
            SourcePathBox.Text = dlg.FileName;
            ScanPath(dlg.FileName);
        }
    }

    private void BrowseOutputFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = T("DlgSelectOutput") };
        if (dlg.ShowDialog() == true)
        {
            OutputDirBox.Text = dlg.FolderName;
            RefreshRegistryState();
        }
    }

    private void RefreshRegistry_Click(object sender, RoutedEventArgs e)
    {
        RefreshRegistryState();
        SetStatus(T("SlotsRefreshed", _registry.FreeSlotCount, SlotPool.DefaultSlotCount), _registry.FreeSlotCount == 0);
    }

    private void FilterOption_Changed(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(SourcePathBox.Text))
            ScanPath(SourcePathBox.Text.Trim());
    }

    private void RefreshRegistryState()
    {
        _registry = StanceRegistry.Scan(BaseModDirBox.Text.Trim(), OutputDirBox.Text.Trim());
        SlotsSummaryText.Text = T("SlotsSummary", _registry.FreeSlotCount, SlotPool.DefaultSlotCount, _registry.NextPackNumber);
        SlotsSummaryText.Foreground = _registry.FreeSlotCount == 0 ? RedAlertBrush : new SolidColorBrush(Color.FromRgb(0x60, 0xA5, 0xFA));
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
            SetStatus(T("InvalidPath"), true);
            return;
        }

        bool includeSpecificWeapons = IncludeSpecificWeaponsCheckBox.IsChecked == true;
        var modRoots = DiscoverModRoots(targetPath, BaseModDirBox.Text.Trim(), OutputDirBox.Text.Trim(), _registry.PluginName);
        int skippedNonCombat = 0;
        int skippedAlreadyRegistered = 0;
        int attentionCount = 0;

        foreach (string modRoot in modRoots)
        {
            string modName = Path.GetFileName(modRoot.TrimEnd('/', '\\'));
            string cleanBaseName = ModAnalyzer.CleanModName(modName);
            string baseDir = ResolveBaseDataDir(modRoot);
            string? animsDir = FindSubDirCaseInsensitive(baseDir, "meshes", "actors", "character", "animations");
            if (animsDir == null) continue;

            // 1) DAR _CustomConditions subfolders (grouped by weapon/combination)
            string? darCustom = FindSubDirCaseInsensitive(animsDir, "DynamicAnimationReplacer", "_CustomConditions");
            if (darCustom != null)
            {
                var classifiedDarSubs = new List<(string FilePath, string SubFolderName, CombatClassification Cls, uint ExistingEff, string Raw)>();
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
                    classifiedDarSubs.Add((condFile, subFolderName, cls, existingEff, raw));
                }

                foreach (var group in classifiedDarSubs.GroupBy(x => (x.Cls.CategoryId, x.Cls.CombinationLabel, x.Cls.IsSpecificWeapon)))
                {
                    var items = group.ToList();
                    var allPaths = items.Select(i => i.FilePath).ToList();

                    if (AreAllPathsAlreadyRegistered(baseDir, allPaths))
                    {
                        skippedAlreadyRegistered++;
                        continue;
                    }

                    var primary = items[0];
                    bool allPatched = items.All(i => i.ExistingEff != 0);
                    uint? existingEff = allPatched ? primary.ExistingEff : null;

                    // Pre-check patchability for red attention highlighting
                    string attentionReason = string.Empty;
                    bool needsAttention = false;
                    uint testEff = existingEff ?? SlotPool.SlotEffect(PeekNextSlot());
                    foreach (var it in items)
                    {
                        var testRes = TextPatcher.DarAddSelector(it.Raw, _registry.PluginName, testEff, allowOr: true);
                        if (!testRes.Ok)
                        {
                            needsAttention = true;
                            attentionReason = testRes.Note;
                            break;
                        }
                    }
                    if (!needsAttention && primary.Cls.IsSpecificWeapon)
                    {
                        needsAttention = true;
                        attentionReason = "IsWorn";
                    }
                    if (!needsAttention && items.Any(i => i.ExistingEff != 0) && !allPatched)
                    {
                        needsAttention = true;
                        attentionReason = "Partial patch";
                    }

                    if (needsAttention) attentionCount++;

                    string relTarget = items.Count == 1
                        ? $"_CustomConditions/{primary.SubFolderName}/_conditions.txt"
                        : $"_CustomConditions ({items.Count} variantes)";

                    string statusKey = !string.IsNullOrEmpty(attentionReason) && attentionReason != "IsWorn"
                        ? "attention"
                        : (allPatched ? "patched" : (primary.Cls.IsSpecificWeapon ? "specific" : "ready"));

                    string status = statusKey switch
                    {
                        "patched" => T("StatusPatched", existingEff ?? 0),
                        "specific" => T("StatusSpecific"),
                        "attention" => T("StatusAttention", attentionReason),
                        _ => T("StatusReady")
                    };

                    _allCandidates.Add(new PatchCandidateItem
                    {
                        Selected = !allPatched && !primary.Cls.IsSpecificWeapon && statusKey != "attention",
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
                        NeedsAttention = needsAttention,
                        AttentionReason = attentionReason,
                        StatusKey = statusKey,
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
                    // Also check root packFolder if it directly contains .hkx + config.json
                    if (Directory.GetFiles(packFolder, "*.hkx").Length > 0)
                    {
                        string rootUser = Path.Combine(packFolder, "user.json");
                        string rootCfg = Path.Combine(packFolder, "config.json");
                        string? rootChosen = File.Exists(rootUser) ? rootUser : (File.Exists(rootCfg) ? rootCfg : null);
                        if (rootChosen != null)
                            subJsonFiles.Add(rootChosen);
                    }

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

                    var classifiedSubs = new List<(string FilePath, CombatClassification Cls, uint ExistingEff, string Raw)>();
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
                        classifiedSubs.Add((jsonPath, cls, existingEff, raw));
                    }

                    if (classifiedSubs.Count == 0)
                        continue;

                    foreach (var group in classifiedSubs.GroupBy(x => (x.Cls.CategoryId, x.Cls.CombinationLabel, x.Cls.IsSpecificWeapon)))
                    {
                        var items = group.ToList();
                        var allPaths = items.Select(i => i.FilePath).ToList();

                        if (AreAllPathsAlreadyRegistered(baseDir, allPaths))
                        {
                            skippedAlreadyRegistered++;
                            continue;
                        }

                        var primary = items[0];
                        bool allPatched = items.All(i => i.ExistingEff != 0);
                        uint? existingEff = allPatched ? primary.ExistingEff : null;

                        string attentionReason = string.Empty;
                        bool needsAttention = false;
                        uint testEff = existingEff ?? SlotPool.SlotEffect(PeekNextSlot());
                        foreach (var it in items)
                        {
                            var testRes = TextPatcher.OarAddSelector(it.Raw, _registry.PluginName, testEff);
                            if (!testRes.Ok)
                            {
                                needsAttention = true;
                                attentionReason = testRes.Note;
                                break;
                            }
                        }
                        if (!needsAttention && primary.Cls.IsSpecificWeapon)
                        {
                            needsAttention = true;
                            attentionReason = "IsWorn";
                        }
                        if (!needsAttention && items.Any(i => i.ExistingEff != 0) && !allPatched)
                        {
                            needsAttention = true;
                            attentionReason = "Partial patch";
                        }

                        if (needsAttention) attentionCount++;

                        string relTarget = items.Count == 1
                            ? NormalizeMeshesRelativePath(baseDir, primary.FilePath)
                            : $"{NormalizeMeshesRelativePath(baseDir, packFolder)} ({items.Count} variantes)";

                        string statusKey = !string.IsNullOrEmpty(attentionReason) && attentionReason != "IsWorn"
                            ? "attention"
                            : (allPatched ? "patched" : (primary.Cls.IsSpecificWeapon ? "specific" : "ready"));

                        string status = statusKey switch
                        {
                            "patched" => T("StatusPatched", existingEff ?? 0),
                            "specific" => T("StatusSpecific"),
                            "attention" => T("StatusAttention", attentionReason),
                            _ => T("StatusReady")
                        };

                        string baseSuggestion = IsGenericFolderName(oarDisplayPackName)
                            ? cleanBaseName
                            : oarDisplayPackName;

                        _allCandidates.Add(new PatchCandidateItem
                        {
                            Selected = !allPatched && !primary.Cls.IsSpecificWeapon && statusKey != "attention",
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
                            NeedsAttention = needsAttention,
                            AttentionReason = attentionReason,
                            StatusKey = statusKey,
                            StatusLabel = status,
                            MenuName = ModAnalyzer.SuggestMenuName(baseSuggestion, primary.Cls.CombinationLabel)
                        });
                    }
                }
            }
        }

        if (attentionCount > 0)
            SetStatus(T("ScanSummaryWarn", _allCandidates.Count, attentionCount, skippedNonCombat, skippedAlreadyRegistered), true);
        else
            SetStatus(T("ScanSummary", _allCandidates.Count, modRoots.Count, skippedNonCombat, skippedAlreadyRegistered), false);

        if (_allCandidates.Count > 0)
            CandidatesGrid.SelectedIndex = 0;
    }

    private bool AreAllPathsAlreadyRegistered(string baseDir, IReadOnlyList<string> filePaths)
    {
        if (_registry.PatchedPaths.Count == 0 || filePaths.Count == 0)
            return false;

        foreach (string p in filePaths)
        {
            string norm = NormalizeMeshesRelativePath(baseDir, p);
            if (!_registry.PatchedPaths.Contains(norm))
                return false;
        }
        return true;
    }

    private static string NormalizeMeshesRelativePath(string baseDir, string fullPath)
    {
        string rel = StanceRegistry.NormalizeRelativePath(Path.GetRelativePath(baseDir, fullPath));
        if (rel.StartsWith("Meshes/", StringComparison.OrdinalIgnoreCase))
            rel = "meshes/" + rel["Meshes/".Length..];
        return rel;
    }

    private void CandidatesGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CandidatesGrid.SelectedItem is not PatchCandidateItem item)
        {
            EditMenuNameBox.Text = string.Empty;
            PatchPreviewBox.Text = string.Empty;
            PatchPreviewBox.Foreground = WhiteBrush;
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
        SetStatus(T("NameUpdated", newName), false);
    }

    private void RemoveSelectedItems_Click(object sender, RoutedEventArgs e)
    {
        var toRemove = CandidatesGrid.SelectedItems.Cast<PatchCandidateItem>().ToList();
        if (toRemove.Count == 0)
            toRemove = _allCandidates.Where(c => c.Selected).ToList();

        if (toRemove.Count == 0)
        {
            SetStatus(T("NoneToRemove"), true);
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
            PatchPreviewBox.Foreground = WhiteBrush;
            FragmentPreviewBox.Text = string.Empty;
        }

        SetStatus(T("RemovedItems", toRemove.Count, _allCandidates.Count), false);
    }

    private void ClearAllItems_Click(object sender, RoutedEventArgs e)
    {
        int count = _allCandidates.Count;
        _allCandidates.Clear();
        EditMenuNameBox.Text = string.Empty;
        PatchPreviewBox.Text = string.Empty;
        PatchPreviewBox.Foreground = WhiteBrush;
        FragmentPreviewBox.Text = string.Empty;
        SetStatus(count > 0 ? T("ListCleared") : T("ListAlreadyEmpty"), false);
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
            ? T("GroupedNote", item.AllTargetFilePaths.Count)
            : string.Empty;

        if (!string.IsNullOrEmpty(item.AttentionReason))
            headerNote = T("AttentionHeader", item.AttentionReason) + headerNote;

        PatchPreviewBox.Foreground = (!patched.Ok || item.NeedsAttention) ? RedAlertBrush : WhiteBrush;
        PatchPreviewBox.Text = headerNote + (patched.Ok ? patched.Text : $"{T("RefusedPrefix", patched.Note)}\n\n{raw}");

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
            MessageBox.Show(this, T("NoneSelectedApply"), "AnimStance Patcher",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        string outRoot = OutputDirBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(outRoot))
        {
            MessageBox.Show(this, T("MissingOutputDir"), "AnimStance Patcher",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        RefreshRegistryState();
        var usedSlots = new HashSet<int>(_registry.UsedSlots);
        var catCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var st in _registry.Styles)
            catCounts[st.CategoryId] = catCounts.GetValueOrDefault(st.CategoryId, 0) + 1;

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
                        MessageBox.Show(this, T("ApplyFailedFile", targetFile, res.Note), T("WarningTitle"),
                            MessageBoxButton.OK, MessageBoxImage.Warning);
                        continue;
                    }

                    string relFile = NormalizeMeshesRelativePath(item.BaseDir, targetFile);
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

                int catExistingCount = catCounts.GetValueOrDefault(item.CategoryId, 0);
                StanceRegistry.WriteFragment(
                    outputDataRoot: outRoot,
                    packNumber: packNumber,
                    styleName: menuStyleName,
                    categoryId: item.CategoryId,
                    slot: slot,
                    plugin: _registry.PluginName,
                    patchedRelativePaths: patchedRelPaths,
                    existingStylesInCategory: catExistingCount);

                catCounts[item.CategoryId] = catExistingCount + 1;
                packNumber++;
                appliedCount++;
            }

            RefreshRegistryState();
            SetStatus(T("ApplyDoneStatus", appliedCount, outRoot), false);
            MessageBox.Show(this, T("ApplyDoneMsg", appliedCount, outRoot),
                "AnimStance Patcher", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            SetStatus(T("ApplyErrorMsg", ex.Message), true);
            MessageBox.Show(this, T("ApplyErrorMsg", ex.Message), T("ErrorTitle"),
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

    private static List<string> DiscoverModRoots(string path, string baseModDir, string outputDir, string pluginName)
    {
        var roots = new List<string>();
        if (File.Exists(path))
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                roots.Add(AscendToModRoot(dir));
            return roots;
        }

        string fullTarget = Path.GetFullPath(path).TrimEnd('/', '\\');
        string fullBase = string.IsNullOrWhiteSpace(baseModDir) ? string.Empty : Path.GetFullPath(baseModDir).TrimEnd('/', '\\');
        string fullOut = string.IsNullOrWhiteSpace(outputDir) ? string.Empty : Path.GetFullPath(outputDir).TrimEnd('/', '\\');

        if (HasAnimationTree(path))
        {
            if (!IsExcludedAnimStanceRoot(fullTarget, fullBase, fullOut, pluginName))
                roots.Add(path);
            return roots;
        }

        foreach (string sub in Directory.GetDirectories(path).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            string fullSub = Path.GetFullPath(sub).TrimEnd('/', '\\');
            if (IsExcludedAnimStanceRoot(fullSub, fullBase, fullOut, pluginName))
                continue;
            if (HasAnimationTree(sub))
                roots.Add(sub);
        }
        return roots;
    }

    private static bool IsExcludedAnimStanceRoot(string fullFolder, string fullBase, string fullOut, string pluginName)
    {
        if (!string.IsNullOrEmpty(fullBase) && string.Equals(fullFolder, fullBase, StringComparison.OrdinalIgnoreCase))
            return true;
        if (!string.IsNullOrEmpty(fullOut) && string.Equals(fullFolder, fullOut, StringComparison.OrdinalIgnoreCase))
            return true;

        string baseDir = ResolveBaseDataDir(fullFolder);
        if (!string.IsNullOrWhiteSpace(pluginName) && File.Exists(Path.Combine(baseDir, pluginName)))
            return true;
        if (File.Exists(Path.Combine(baseDir, "SKSE", "Plugins", "AnimStance.dll")) ||
            File.Exists(Path.Combine(baseDir, "SKSE", "Plugins", "AnimStance.ini")) ||
            Directory.Exists(Path.Combine(baseDir, "SKSE", "Plugins", "AnimStance.d")))
            return true;

        return false;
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
