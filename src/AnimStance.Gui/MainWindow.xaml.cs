using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using AnimStance.Core;
using Microsoft.Win32;
using SharpCompress.Archives;
using SharpCompress.Common;

namespace AnimStance.Gui;

public sealed class PatchCandidateItem : INotifyPropertyChanged
{
    private bool _selected;
    private bool _appliedJustNow;
    private string _menuName = string.Empty;
    private string _statusLabel = "Ready";
    private string _statusKey = "ready";
    private string _categoryId = "OneHandSword";
    private string _combinationLabel = "Sword 1H";
    private string _manualBadge = string.Empty;
    private bool _isClassHighlighted;

    public bool Selected
    {
        get => _selected;
        set { if (_selected != value) { _selected = value; OnPropertyChanged(); } }
    }

    public bool AppliedJustNow
    {
        get => _appliedJustNow;
        set { if (_appliedJustNow != value) { _appliedJustNow = value; OnPropertyChanged(); } }
    }

    public string ModName { get; init; } = string.Empty;
    public string ModRoot { get; init; } = string.Empty;
    public string BaseDir { get; init; } = string.Empty;
    public string Kind { get; init; } = "dar";
    public string TargetFilePath { get; init; } = string.Empty;
    public IReadOnlyList<string> AllTargetFilePaths { get; init; } = Array.Empty<string>();
    public string RelativeTarget { get; init; } = string.Empty;

    public string CategoryId
    {
        get => _categoryId;
        set { if (_categoryId != value) { _categoryId = value; OnPropertyChanged(); } }
    }

    public string CombinationLabel
    {
        get => _combinationLabel;
        set { if (_combinationLabel != value) { _combinationLabel = value; OnPropertyChanged(); } }
    }

    public string ManualBadge
    {
        get => _manualBadge;
        set { if (_manualBadge != value) { _manualBadge = value; OnPropertyChanged(); } }
    }

    public bool IsClassHighlighted
    {
        get => _isClassHighlighted;
        set { if (_isClassHighlighted != value) { _isClassHighlighted = value; OnPropertyChanged(); } }
    }

    public bool IsSpecificWeapon { get; init; }
    public bool AlreadyPatched { get; init; }
    public uint? ExistingEffectId { get; init; }
    public bool NeedsAttention { get; init; }
    public string AttentionReason { get; init; } = string.Empty;

    public string StatusKey
    {
        get => _statusKey;
        set { if (_statusKey != value) { _statusKey = value; OnPropertyChanged(); } }
    }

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
    private static readonly Brush GreenOkBrush = new SolidColorBrush(Color.FromRgb(0x4A, 0xDE, 0x80));
    private static readonly Brush GreenBgBrush = new SolidColorBrush(Color.FromRgb(0x0B, 0x2E, 0x1A));
    private static readonly Brush GreenBorderBrush = new SolidColorBrush(Color.FromRgb(0x22, 0xC5, 0x5E));
    private static readonly Brush RedBgBrush = new SolidColorBrush(Color.FromRgb(0x2A, 0x0B, 0x10));
    private static readonly Brush RedBorderBrush = new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44));
    private static readonly Brush BlueBorderBrush = new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB));
    private static readonly Brush CardBgBrush = new SolidColorBrush(Color.FromRgb(0x10, 0x1A, 0x2E));
    private static readonly Brush SelectedClassBgBrush = new SolidColorBrush(Color.FromRgb(0x1D, 0x4E, 0xD8));

    private static readonly (string Family, (string CatId, string ShortLabel)[] Items)[] ClassRows =
    {
        ("Sword", new[] { ("OneHandSword", "Sword"), ("DualSword", "Dual S"), ("SwordShield", "S+Shield"), ("SwordMagic", "S+Magic") }),
        ("Dagger", new[] { ("Dagger", "Dagger"), ("DualDagger", "Dual D"), ("DaggerShield", "D+Shield"), ("DaggerMagic", "D+Magic") }),
        ("Axe", new[] { ("OneHandAxe", "Axe"), ("DualAxe", "Dual A"), ("AxeShield", "A+Shield"), ("AxeMagic", "A+Magic") }),
        ("Mace", new[] { ("OneHandMace", "Mace"), ("DualMace", "Dual M"), ("MaceShield", "M+Shield"), ("MaceMagic", "M+Magic") }),
        ("2H", new[] { ("TwoHandSword", "Greatsword 2H"), ("TwoHandAxe", "Battleaxe 2H"), ("TwoHandWarhammer", "Warhammer 2H") }),
        ("Ranged", new[] { ("Bow", "Bow"), ("Crossbow", "Crossbow"), ("Staff", "Staff"), ("Unarmed", "Unarmed") }),
        ("AA", new[] { ("AARapier", "AA Rapier"), ("AADualRapier", "AA Dual R"), ("AAPike", "AA Pike"), ("AAHalberd", "AA Halberd"), ("AAQtrStaff", "AA QtrStaff"), ("AAClaw", "AA Claws") })
    };

    private readonly ObservableCollection<PatchCandidateItem> _allCandidates = new();
    private readonly ObservableCollection<PatchCandidateItem> _visibleCandidates = new();
    private readonly Dictionary<string, Button> _classChipButtons = new(StringComparer.OrdinalIgnoreCase);

    private RegistrySnapshot _registry = new();
    private ModManagerDetectionResult? _detectedEnv;
    private string _lang = "en";
    private bool _isListExpanded;
    private bool _isEditingCell;
    private bool _isManualMode;
    private bool _manualSortByClass;
    private sealed class SpecificPackCandidate
    {
        public string DisplayName { get; init; } = "";
        public string ModName { get; init; } = "";
        public string AutoPlugin { get; set; } = "";
        public List<string> AutoRefs { get; init; } = new();
        public string StatusText { get; set; } = "";
        public override string ToString() => string.IsNullOrEmpty(StatusText) ? DisplayName : $"{DisplayName}  [{StatusText}]";
    }
    private readonly List<SpecificPackCandidate> _detectedSpecificPacks = new();
    private bool _includeSpecificWeapons = false;
    private bool _showMixedPacks;
    private string? _selectedManualClassId;

    private int _menuHotkeyCode;
    private int _menuHotkeyModCode;
    private int _menuHotkeyHold;
    private int _quickHotkeyCode = 62;
    private int _quickHotkeyModCode;
    private int _quickHotkeyHold;

    private Point _dragStartPt;
    private bool _didStartDrag;
    private ListBoxItem? _pendingMouseUpItem;
    private Popup? _dragBadgePopup;
    private TextBlock? _dragBadgeText;

    [DllImport("user32.dll", EntryPoint = "MapVirtualKeyW")]
    private static extern uint MapVirtualKeyNative(uint uCode, uint uMapType);

    public MainWindow()
    {
        InitializeComponent();
        var wa = SystemParameters.WorkArea;
        if (Width > wa.Width - 20) Width = Math.Max(MinWidth, wa.Width - 20);
        if (Height > wa.Height - 24) Height = Math.Max(MinHeight, wa.Height - 24);
        Left = wa.Left + Math.Max(0, (wa.Width - Width) * 0.5);
        Top = wa.Top + Math.Max(0, (wa.Height - Height) * 0.5);
        CandidatesGrid.ItemsSource = _visibleCandidates;
        ManualPacksList.ItemsSource = _visibleCandidates;

        string exeDir = AppDomain.CurrentDomain.BaseDirectory;
        _detectedEnv = ModManagerLocator.Detect(exeDir);

        if (!string.IsNullOrEmpty(_detectedEnv.InstalledModDir))
        {
            BaseModDirBox.Text = _detectedEnv.InstalledModDir;
            OutputDirBox.Text = _detectedEnv.InstalledModDir;
        }
        else
        {
            BaseModDirBox.Text = string.Empty;
            OutputDirBox.Text = Path.Combine(exeDir, "AnimStance Patches");
        }

        if (!string.IsNullOrEmpty(_detectedEnv.ModsSourceDir))
            SourcePathBox.Text = _detectedEnv.ModsSourceDir;

        if ((string.IsNullOrEmpty(OutputDirBox.Text) || !ModManagerLocator.IsAnimStanceModDir(OutputDirBox.Text.Trim()))
            && !string.IsNullOrEmpty(SourcePathBox.Text) && Directory.Exists(SourcePathBox.Text.Trim()))
        {
            try
            {
                foreach (string sub in Directory.EnumerateDirectories(SourcePathBox.Text.Trim()))
                {
                    if (ModManagerLocator.IsAnimStanceModDir(sub))
                    {
                        BaseModDirBox.Text = sub;
                        OutputDirBox.Text = sub;
                        break;
                    }
                }
            }
            catch { }
        }

        ApplyLanguage("en");
        RefreshRegistryState();
        LoadHotkeysFromIni();
        UpdateStatusRcs();
        BuildManualClassGroups();
        RefreshFilterToggleStyles();

        if (!_detectedEnv.IsInstalled)
            SetStatus(T("ModNotFoundWarn"), true);
        else
            SetStatus(T("ModAutoDetected", _detectedEnv.ManagerKind, _detectedEnv.InstalledModDir!), false);
    }

    private string T(string key, params object[] args)
    {
        string raw = (_lang, key) switch
        {
            ("en", "Subtitle") => "Skyrim LE • OAR / DAR • KHA-OS",
            ("en", "DropTitle") => "Drop Mod Archive (.zip / .rar / .7z) or Animation Folder",
            ("en", "DropSub") => "Extracts to Mods Folder, scans packs, and loads them into the list below",
            ("en", "ExpandList") => "Expand List",
            ("en", "CollapseList") => "Restore Layout",
            ("en", "SpecificWeapons") => "Specific Weapons",
            ("en", "MixedPacks") => "Mixed Packs",
            ("en", "ManualMode") => "Manual Mode",
            ("en", "AutoMode") => "Auto Mode",
            ("en", "EditName") => "Edit Name:",
            ("en", "ApplyName") => "Apply Name",
            ("en", "MergePacks") => "Merge Packs",
            ("en", "ClearList") => "Clear List",
            ("en", "ScanBtn") => "Scan Folder",
            ("en", "ApplyBtn") => "Apply Selected + Generate .INI",
            ("en", "Ready") => "Ready.",
            ("en", "ModAutoDetected") => "Detected {0}: installed mod at '{1}'.",
            ("en", "ModNotFoundWarn") => "AnimStance mod folder not found. Click 'Patch Output' to locate it.",
            ("en", "InvalidPath") => "Invalid or missing path.",
            ("en", "ScanSummary") => "Found {0} combat pack(s) in {1} folder(s) ({2} non-combat, {3} already added skipped).",
            ("en", "ScanSummaryWarn") => "Found {0} combat pack(s) ({1} needing attention; {2} non-combat, {3} already added skipped).",
            ("en", "NameUpdated") => "Name updated to '{0}'.",
            ("en", "ListCleared") => "List cleared.",
            ("en", "ListAlreadyEmpty") => "The list is already empty.",
            ("en", "NoneSelectedApply") => "No pack selected to apply.",
            ("en", "MissingOutputDir") => "Please choose your Patch Output folder first.",
            ("en", "ApplyFailedFile") => "Failed on {0}: {1}",
            ("en", "WarningTitle") => "Attention",
            ("en", "ErrorTitle") => "Error",
            ("en", "ApplyDoneStatus") => "Done: {0} pack(s) written.",
            ("en", "ApplyDoneMsg") => "Applied {0} pack(s) into:\n{1}",
            ("en", "ApplyErrorMsg") => "Error while applying:\n{0}",
            ("en", "StatusReady") => "Ready",
            ("en", "StatusApplied") => "Applied!",
            ("en", "StatusPatched") => "Already patched (0x{0:X})",
            ("en", "StatusSpecific") => "Specific weapon (IsWorn)",
            ("en", "StatusAttention") => "Attention: {0}",
            ("en", "HelpTitle") => "How to Use — AnimStance Patcher",
            ("en", "HelpBody") =>
                "1. Green buttons (Mods Folder / Patch Output / Manage Packs) mean paths were found; Red means click to select.\n" +
                "2. Drop a .zip / .rar / .7z archive or animation folder in the top-left Drop Zone to extract, scan, and load it into the list.\n" +
                "3. Auto Mode: check packs (or press Space) and click Apply Selected + Generate .INI.\n" +
                "4. Manual Mode: select 1 or more packs (Ctrl+Click, Shift+Arrows, or Space) and drag them onto a weapon class chip on the right.\n" +
                "5. Right-click (M2) a single pack to open the floating editable Pack Preview.\n" +
                "6. Manage Packs shows free slots, lets you edit/remove custom packs, and lets you replace base packs with confirmation.",

            ("pt-BR", "Subtitle") => "Skyrim LE • OAR / DAR • KHA-OS",
            ("pt-BR", "DropTitle") => "Arraste um Mod (.zip / .rar / .7z) ou Pasta de Animação",
            ("pt-BR", "DropSub") => "Extrai para a pasta de mods, analisa e carrega na lista abaixo",
            ("pt-BR", "ExpandList") => "Expandir Lista",
            ("pt-BR", "CollapseList") => "Restaurar Layout",
            ("pt-BR", "SpecificWeapons") => "Armas Específicas",
            ("pt-BR", "MixedPacks") => "Packs Mistos",
            ("pt-BR", "ManualMode") => "Modo Manual",
            ("pt-BR", "AutoMode") => "Modo Automático",
            ("pt-BR", "EditName") => "Editar Nome:",
            ("pt-BR", "ApplyName") => "Aplicar Nome",
            ("pt-BR", "MergePacks") => "Unir Packs",
            ("pt-BR", "ClearList") => "Limpar Lista",
            ("pt-BR", "ScanBtn") => "Analisar Pasta",
            ("pt-BR", "ApplyBtn") => "Aplicar Selecionados + Gerar .INI",
            ("pt-BR", "Ready") => "Pronto.",
            ("pt-BR", "ModAutoDetected") => "Detectado {0}: mod instalado em '{1}'.",
            ("pt-BR", "ModNotFoundWarn") => "Pasta do AnimStance não encontrada. Clique em 'Patch Output' para localizar.",
            ("pt-BR", "InvalidPath") => "Caminho inválido ou ausente.",
            ("pt-BR", "ScanSummary") => "Encontrados {0} pack(s) em {1} pasta(s) ({2} fora de combate, {3} já adicionados ignorados).",
            ("pt-BR", "ScanSummaryWarn") => "Encontrados {0} pack(s) ({1} com alerta; {2} fora de combate, {3} já adicionados ignorados).",
            ("pt-BR", "NameUpdated") => "Nome atualizado para '{0}'.",
            ("pt-BR", "ListCleared") => "Lista limpa.",
            ("pt-BR", "ListAlreadyEmpty") => "A lista já está vazia.",
            ("pt-BR", "NoneSelectedApply") => "Nenhum pack selecionado para aplicar.",
            ("pt-BR", "MissingOutputDir") => "Escolha a pasta 'Patch Output' primeiro.",
            ("pt-BR", "ApplyFailedFile") => "Falha em {0}: {1}",
            ("pt-BR", "WarningTitle") => "Atenção",
            ("pt-BR", "ErrorTitle") => "Erro",
            ("pt-BR", "ApplyDoneStatus") => "Concluído: {0} pack(s) gravado(s).",
            ("pt-BR", "ApplyDoneMsg") => "Aplicados {0} pack(s) em:\n{1}",
            ("pt-BR", "ApplyErrorMsg") => "Erro ao aplicar:\n{0}",
            ("pt-BR", "StatusReady") => "Pronto",
            ("pt-BR", "StatusApplied") => "Aplicado!",
            ("pt-BR", "StatusPatched") => "Já aplicado (0x{0:X})",
            ("pt-BR", "StatusSpecific") => "Arma específica (IsWorn)",
            ("pt-BR", "StatusAttention") => "Atenção: {0}",
            ("pt-BR", "HelpTitle") => "Como Usar — AnimStance Patcher",
            ("pt-BR", "HelpBody") =>
                "1. Botões verdes (Mods Folder / Patch Output / Manage Packs) indicam caminho encontrado; vermelhos pedem seleção manual.\n" +
                "2. Arraste um arquivo .zip / .rar / .7z ou pasta de animação na área superior esquerda para extrair, analisar e carregar na lista.\n" +
                "3. Modo Automático: marque os packs (ou pressione Espaço) e clique em Aplicar Selecionados + Gerar .INI.\n" +
                "4. Modo Manual: selecione 1 ou mais packs (Ctrl+Clique, Shift+Setas ou Espaço) e arraste para a classe desejada à direita.\n" +
                "5. Botão direito (M2) em um único pack abre o Pack Preview editável em janela flutuante.\n" +
                "6. Manage Packs mostra os slots livres, permite editar/remover packs extras e substituir packs base com confirmação.",

            ("es", "Subtitle") => "Skyrim LE • OAR / DAR • KHA-OS",
            ("es", "DropTitle") => "Arrastra un Mod (.zip / .rar / .7z) o Carpeta de Animación",
            ("es", "DropSub") => "Extrae a la carpeta de mods, analiza y carga en la lista",
            ("es", "ExpandList") => "Expandir Lista",
            ("es", "CollapseList") => "Restaurar Diseño",
            ("es", "SpecificWeapons") => "Armas Específicas",
            ("es", "MixedPacks") => "Packs Mixtos",
            ("es", "ManualMode") => "Modo Manual",
            ("es", "AutoMode") => "Modo Automático",
            ("es", "EditName") => "Editar Nombre:",
            ("es", "ApplyName") => "Aplicar Nombre",
            ("es", "MergePacks") => "Unir Packs",
            ("es", "ClearList") => "Limpiar Lista",
            ("es", "ScanBtn") => "Analizar Carpeta",
            ("es", "ApplyBtn") => "Aplicar Seleccionados + Generar .INI",
            ("es", "Ready") => "Listo.",
            ("es", "HelpTitle") => "Cómo Usar — AnimStance Patcher",
            ("es", "HelpBody") => "1. Botones verdes = ruta encontrada; rojos = haz clic para seleccionar.\n2. Arrastra un .zip/.rar/.7z o carpeta arriba a la izquierda.\n3. Clic derecho (M2) en un pack abre el Preview editable.",
            _ => key
        };
        return args.Length > 0 ? string.Format(raw, args) : raw;
    }

    private void ApplyLanguage(string lang)
    {
        _lang = lang;
        SubtitleText.Text = T("Subtitle");
        DropZoneTitle.Text = T("DropTitle");
        DropZoneSub.Text = T("DropSub");
        SpecificWeaponsRcBtn.Content = T("SpecificWeapons");
        MixedPacksRcBtn.Content = T("MixedPacks");
        ManualModeBtn.Content = _isManualMode ? T("AutoMode") : T("ManualMode");
        ExpandListBtn.Content = _isListExpanded ? T("CollapseList") : T("ExpandList");
        EditNameLabel.Text = T("EditName");
        ApplyNameBtn.Content = T("ApplyName");
        MergePacksBtn.Content = T("MergePacks");
        ClearListBtn.Content = T("ClearList");
        ScanBtn.Content = T("ScanBtn");
        ApplyBtn.Content = T("ApplyBtn");
        LanguageRcBtn.Content = $"Language: {(lang == "pt-BR" ? "PT" : (lang == "es" ? "ES" : "EN"))}";
        UpdateHotkeyButtons();
        UpdateStatusRcs();
    }

    private void UpdateStatusRcs()
    {
        bool modsOk = !string.IsNullOrWhiteSpace(SourcePathBox.Text) && Directory.Exists(SourcePathBox.Text.Trim());
        bool outOk = !string.IsNullOrWhiteSpace(OutputDirBox.Text) && Directory.Exists(OutputDirBox.Text.Trim());
        bool baseOk = ModManagerLocator.IsAnimStanceModDir(BaseModDirBox.Text.Trim(), _registry.PluginName) || outOk;

        ModsFolderRcBtn.Background = modsOk ? GreenBgBrush : RedBgBrush;
        ModsFolderRcBtn.BorderBrush = modsOk ? GreenBorderBrush : RedBorderBrush;
        ModsFolderRcBtn.Foreground = modsOk ? GreenOkBrush : RedAlertBrush;
        ModsFolderRcBtn.Content = modsOk ? "Mods Folder  ✓" : "Mods Folder  (Locate)";

        PatchOutputRcBtn.Background = outOk ? GreenBgBrush : RedBgBrush;
        PatchOutputRcBtn.BorderBrush = outOk ? GreenBorderBrush : RedBorderBrush;
        PatchOutputRcBtn.Foreground = outOk ? GreenOkBrush : RedAlertBrush;
        PatchOutputRcBtn.Content = outOk ? "Patch Output  ✓" : "Patch Output  (Locate)";

        ManagePacksRcBtn.Background = baseOk ? GreenBgBrush : RedBgBrush;
        ManagePacksRcBtn.BorderBrush = baseOk ? GreenBorderBrush : RedBorderBrush;
        ManagePacksRcBtn.Foreground = baseOk ? GreenOkBrush : RedAlertBrush;
        ManagePacksRcBtn.Content = baseOk
            ? $"Manage Packs ({_registry.FreeSlotCount}/{SlotPool.DefaultSlotCount} free)"
            : "Manage Packs  (Missing)";
    }

    private void RefreshFilterToggleStyles()
    {
        SpecificWeaponsRcBtn.Background = _includeSpecificWeapons ? GreenBgBrush : RedBgBrush;
        SpecificWeaponsRcBtn.BorderBrush = _includeSpecificWeapons ? GreenBorderBrush : RedBorderBrush;
        SpecificWeaponsRcBtn.Foreground = _includeSpecificWeapons ? GreenOkBrush : new SolidColorBrush(Color.FromRgb(0xFF, 0x8A, 0x8A));

        MixedPacksRcBtn.Background = _showMixedPacks ? GreenBgBrush : RedBgBrush;
        MixedPacksRcBtn.BorderBrush = _showMixedPacks ? GreenBorderBrush : RedBorderBrush;
        MixedPacksRcBtn.Foreground = _showMixedPacks ? GreenOkBrush : new SolidColorBrush(Color.FromRgb(0xFF, 0x8A, 0x8A));
    }

    private static string FormatInputCode(int code)
    {
        if (code <= 0) return "None";
        if (code >= 0x1000)
        {
            int mask = code - 0x1000;
            return mask switch
            {
                0x0001 => "DPad Up",
                0x0002 => "DPad Down",
                0x0004 => "DPad Left",
                0x0008 => "DPad Right",
                0x0010 => "Start",
                0x0020 => "Back",
                0x0040 => "L3",
                0x0080 => "R3",
                0x0100 => "LB",
                0x0200 => "RB",
                0x1000 => "A",
                0x2000 => "B",
                0x4000 => "X",
                0x8000 => "Y",
                _ => $"Pad 0x{mask:X}"
            };
        }
        if (code >= 256)
        {
            return (code - 256) switch
            {
                0 => "LMB",
                1 => "RMB",
                2 => "MMB",
                3 => "Mouse 4",
                4 => "Mouse 5",
                5 => "Mouse 6",
                6 => "Mouse 7",
                7 => "Mouse 8",
                8 => "Wheel Up",
                9 => "Wheel Down",
                _ => $"Mouse {code - 256}"
            };
        }
        return code switch
        {
            1 => "Esc", 2 => "1", 3 => "2", 4 => "3", 5 => "4", 6 => "5", 7 => "6", 8 => "7", 9 => "8", 10 => "9", 11 => "0",
            12 => "-", 13 => "=", 14 => "Backspace", 15 => "Tab",
            16 => "Q", 17 => "W", 18 => "E", 19 => "R", 20 => "T", 21 => "Y", 22 => "U", 23 => "I", 24 => "O", 25 => "P",
            26 => "[", 27 => "]", 28 => "Enter", 29 => "LCtrl",
            30 => "A", 31 => "S", 32 => "D", 33 => "F", 34 => "G", 35 => "H", 36 => "J", 37 => "K", 38 => "L",
            39 => ";", 40 => "'", 41 => "`", 42 => "LShift", 43 => "\\",
            44 => "Z", 45 => "X", 46 => "C", 47 => "V", 48 => "B", 49 => "N", 50 => "M",
            51 => ",", 52 => ".", 53 => "/", 54 => "RShift", 55 => "Num*", 56 => "LAlt", 57 => "Space", 58 => "CapsLock",
            59 => "F1", 60 => "F2", 61 => "F3", 62 => "F4", 63 => "F5", 64 => "F6", 65 => "F7", 66 => "F8", 67 => "F9", 68 => "F10",
            69 => "NumLock", 70 => "ScrollLock",
            71 => "Num7", 72 => "Num8", 73 => "Num9", 74 => "Num-", 75 => "Num4", 76 => "Num5", 77 => "Num6", 78 => "Num+",
            79 => "Num1", 80 => "Num2", 81 => "Num3", 82 => "Num0", 83 => "Num.",
            87 => "F11", 88 => "F12", 156 => "NumEnter", 157 => "RCtrl", 181 => "Num/", 184 => "RAlt",
            199 => "Home", 200 => "Up", 201 => "PgUp", 203 => "Left", 205 => "Right", 207 => "End", 208 => "Down", 209 => "PgDn",
            210 => "Insert", 211 => "Delete",
            _ => $"Key {code}"
        };
    }

    private void UpdateHotkeyButtons()
    {
        string mk = FormatInputCode(_menuHotkeyCode);
        if (_menuHotkeyModCode > 0) mk = $"{FormatInputCode(_menuHotkeyModCode)} + {mk}";
        if (_menuHotkeyHold != 0) mk += " (Hold)";
        MenuHotkeyRcBtn.Content = $"Menu Hotkey: {mk}";
        string qk = FormatInputCode(_quickHotkeyCode);
        if (_quickHotkeyModCode > 0) qk = $"{FormatInputCode(_quickHotkeyModCode)} + {qk}";
        if (_quickHotkeyHold != 0) qk += " (Hold)";
        QuickKeyRcBtn.Content = $"Quick Key: {qk}";
    }

    // ---- Top Bar RCs: Hotkey / Quick Key / Language / Help ----
    private void MenuHotkeyRcBtn_Click(object sender, RoutedEventArgs e) => OpenHotkeyDialog(isQuick: false);
    private void QuickKeyRcBtn_Click(object sender, RoutedEventArgs e) => OpenHotkeyDialog(isQuick: true);

    private void OpenHotkeyDialog(bool isQuick)
    {
        var win = new Window
        {
            Title = isQuick ? "Quick Key Configuration" : "Menu Hotkey Configuration",
            Owner = this,
            Width = 390,
            Height = 310,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = new SolidColorBrush(Color.FromRgb(0x07, 0x0A, 0x10)),
            Foreground = WhiteBrush,
            Resources = this.Resources,
            ResizeMode = ResizeMode.NoResize
        };

        int curMain = isQuick ? _quickHotkeyCode : _menuHotkeyCode;
        int curMod = isQuick ? _quickHotkeyModCode : _menuHotkeyModCode;
        int curHold = isQuick ? _quickHotkeyHold : _menuHotkeyHold;
        int captureMode = 0; // 0=none, 1=main, 2=mod

        var root = new StackPanel { Margin = new Thickness(16) };
        var statusLbl = new TextBlock
        {
            Text = $"Current: {(curMod > 0 ? FormatInputCode(curMod) + " + " : "")}{FormatInputCode(curMain)}{(curHold != 0 ? " (Hold 2s)" : " (Tap)")}",
            Foreground = new SolidColorBrush(Color.FromRgb(0x93, 0xC5, 0xFD)),
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 12)
        };
        root.Children.Add(statusLbl);

        var noneBtn = new Button { Content = isQuick ? "Off (Disabled)" : "None (KHA-OS)", Margin = new Thickness(0, 0, 0, 6), Padding = new Thickness(10, 7, 10, 7) };
        var oneKeyBtn = new Button { Content = "1 Key (Click to capture)", Margin = new Thickness(0, 0, 0, 6), Padding = new Thickness(10, 7, 10, 7) };
        var twoKeyBtn = new Button { Content = "2 Keys (Modifier + Key)", Margin = new Thickness(0, 0, 0, 6), Padding = new Thickness(10, 7, 10, 7) };
        var holdBtn = new Button { Content = curHold != 0 ? "Mode: Hold 2s" : "Mode: TAP", Margin = new Thickness(0, 0, 0, 12), Padding = new Thickness(10, 7, 10, 7), Background = curHold != 0 ? GreenBgBrush : CardBgBrush };

        void RefreshLabels()
        {
            statusLbl.Text = captureMode == 1
                ? "Press Main Key / Mouse button (Esc cancels)..."
                : captureMode == 2
                    ? "Press Modifier Key / Mouse button (Esc cancels)..."
                    : $"Current: {(curMod > 0 ? FormatInputCode(curMod) + " + " : "")}{FormatInputCode(curMain)}{(curHold != 0 ? " (Hold 2s)" : " (Tap)")}";
            holdBtn.Content = curHold != 0 ? "Mode: Hold 2s" : "Mode: TAP";
            holdBtn.Background = curHold != 0 ? GreenBgBrush : CardBgBrush;
        }

        noneBtn.Click += (_, _) => { curMain = 0; curMod = 0; captureMode = 0; RefreshLabels(); };
        oneKeyBtn.Click += (_, _) => { curMod = 0; captureMode = 1; RefreshLabels(); };
        twoKeyBtn.Click += (_, _) => { captureMode = 2; RefreshLabels(); };
        holdBtn.Click += (_, _) => { curHold = curHold != 0 ? 0 : 1; RefreshLabels(); };

        win.PreviewKeyDown += (_, ke) =>
        {
            if (captureMode == 0) return;
            ke.Handled = true;
            if (ke.Key == Key.Escape) { captureMode = 0; RefreshLabels(); return; }
            int vk = KeyInterop.VirtualKeyFromKey(ke.Key == Key.System ? ke.SystemKey : ke.Key);
            int dik = (int)MapVirtualKeyNative((uint)vk, 0);
            if (dik > 0)
            {
                if (captureMode == 2) { curMod = dik; captureMode = 1; }
                else { curMain = dik; captureMode = 0; }
                RefreshLabels();
            }
        };

        win.PreviewMouseDown += (_, me) =>
        {
            if (captureMode == 0) return;
            int mCode = me.ChangedButton switch
            {
                MouseButton.Middle => 258,
                MouseButton.XButton1 => 259,
                MouseButton.XButton2 => 260,
                _ => 0
            };
            if (mCode > 0)
            {
                me.Handled = true;
                if (captureMode == 2) { curMod = mCode; captureMode = 1; }
                else { curMain = mCode; captureMode = 0; }
                RefreshLabels();
            }
        };

        var saveBtn = new Button
        {
            Content = "Save",
            Padding = new Thickness(14, 7, 14, 7),
            Background = BlueBorderBrush,
            FontWeight = FontWeights.SemiBold
        };
        saveBtn.Click += (_, _) =>
        {
            if (isQuick)
            {
                _quickHotkeyCode = curMain;
                _quickHotkeyModCode = curMod;
                _quickHotkeyHold = curHold;
                WriteIniIntSetting("QuickHotkey", _quickHotkeyCode);
                WriteIniIntSetting("QuickHotkeyMod", _quickHotkeyModCode);
                WriteIniIntSetting("QuickHotkeyHold", _quickHotkeyHold);
            }
            else
            {
                _menuHotkeyCode = curMain;
                _menuHotkeyModCode = curMod;
                _menuHotkeyHold = curHold;
                WriteIniIntSetting("Hotkey", _menuHotkeyCode);
                WriteIniIntSetting("HotkeyMod", _menuHotkeyModCode);
                WriteIniIntSetting("HotkeyHold", _menuHotkeyHold);
            }
            UpdateHotkeyButtons();
            win.Close();
        };

        root.Children.Add(noneBtn);
        root.Children.Add(oneKeyBtn);
        root.Children.Add(twoKeyBtn); root.Children.Add(holdBtn);
        root.Children.Add(saveBtn);

        win.Content = root;
        win.ShowDialog();
    }

    private void LanguageRcBtn_Click(object sender, RoutedEventArgs e)
    {
        var win = new Window
        {
            Title = "Language",
            Owner = this,
            Width = 260,
            Height = 200,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = new SolidColorBrush(Color.FromRgb(0x07, 0x0A, 0x10)),
            Foreground = WhiteBrush,
            Resources = this.Resources,
            ResizeMode = ResizeMode.NoResize
        };
        var sp = new StackPanel { Margin = new Thickness(14) };
        foreach (var (code, label) in new[] { ("en", "English (Default)"), ("pt-BR", "Português (BR)"), ("es", "Español") })
        {
            var b = new Button { Content = label, Margin = new Thickness(0, 0, 0, 6), Padding = new Thickness(10, 7, 10, 7) };
            b.Click += (_, _) => { ApplyLanguage(code); win.Close(); };
            sp.Children.Add(b);
        }
        win.Content = sp;
        win.ShowDialog();
    }

    private void HelpBtn_Click(object sender, RoutedEventArgs e)
    {
        MessageBox.Show(this, T("HelpBody"), T("HelpTitle"), MessageBoxButton.OK, MessageBoxImage.Information);
    }

    // ---- Drop Zone (.zip / .rar / .7z / folder) ----
    private void ArchiveDropZone_DragOver(object sender, DragEventArgs e)
    {
        bool ok = e.Data.GetDataPresent(DataFormats.FileDrop) ||
                  e.Data.GetDataPresent(DataFormats.UnicodeText) ||
                  e.Data.GetDataPresent(DataFormats.Text);
        e.Effects = ok ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void ArchiveDropZone_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop) &&
            e.Data.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0)
        {
            HandleDroppedSource(paths[0]);
            e.Handled = true;
            return;
        }
        string? txt = (e.Data.GetDataPresent(DataFormats.UnicodeText) ? e.Data.GetData(DataFormats.UnicodeText) : e.Data.GetData(DataFormats.Text)) as string;
        if (!string.IsNullOrWhiteSpace(txt))
        {
            HandleDroppedSource(txt.Trim().Trim('"'));
            e.Handled = true;
        }
    }

    private void ArchiveDropZone_Click(object sender, MouseButtonEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Select Mod Archive (.zip / .rar / .7z)",
            Filter = "Mod Archives (*.zip;*.rar;*.7z)|*.zip;*.rar;*.7z|All Files (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dlg.FileName))
            HandleDroppedSource(dlg.FileName);
    }

    private void Window_KeyDown_Paste(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.V && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            if (Keyboard.FocusedElement is TextBox) return;
            if (Clipboard.ContainsText())
            {
                string txt = Clipboard.GetText().Trim().Trim('"');
                if (!string.IsNullOrEmpty(txt) && (File.Exists(txt) || Directory.Exists(txt)))
                {
                    HandleDroppedSource(txt);
                    e.Handled = true;
                }
            }
        }
    }

    private void Window_DragOver(object sender, DragEventArgs e) => ArchiveDropZone_DragOver(sender, e);
    private void Window_Drop(object sender, DragEventArgs e) => ArchiveDropZone_Drop(sender, e);

    private void HandleDroppedSource(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (File.Exists(path) && (ext == ".zip" || ext == ".rar" || ext == ".7z"))
        {
            string modsRoot = SourcePathBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(modsRoot) || !Directory.Exists(modsRoot))
            {
                MessageBox.Show(this, T("ModNotFoundWarn"), T("WarningTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            string modFolderName = Path.GetFileNameWithoutExtension(path);
            string destDir = Path.Combine(modsRoot, modFolderName);
            try
            {
                Directory.CreateDirectory(destDir);
                using var archive = ArchiveFactory.Open(path);
                foreach (var entry in archive.Entries.Where(en => !en.IsDirectory))
                {
                    entry.WriteToDirectory(destDir, new ExtractionOptions { ExtractFullPath = true, Overwrite = true });
                }
                string scanTarget = destDir;
                var subDirs = Directory.GetDirectories(destDir);
                if (subDirs.Length == 1 && Directory.GetFiles(destDir).Length == 0)
                    scanTarget = subDirs[0];
                SetStatus($"Extracted '{modFolderName}' -> scanning...", false);
                ScanPath(scanTarget);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Failed to extract archive:\n{ex.Message}", T("ErrorTitle"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
            return;
        }
        SourcePathBox.Text = path;
        UpdateStatusRcs();
        ScanPath(path);
    }

    // ---- Expand List (synced with hiding Drop Zone + Status RCs) ----
    private void ExpandListBtn_Click(object sender, RoutedEventArgs e)
    {
        _isListExpanded = !_isListExpanded;
        FoldersPanel.Visibility = _isListExpanded ? Visibility.Collapsed : Visibility.Visible;
        ExpandListBtn.Content = _isListExpanded ? T("CollapseList") : T("ExpandList");
    }

    private void OarDarEditorRcBtn_Click(object sender, RoutedEventArgs e)
    {
        string folder = !string.IsNullOrWhiteSpace(SourcePathBox.Text) ? SourcePathBox.Text.Trim() : BaseModDirBox.Text.Trim();
        var win = new OarDarEditorWindow(folder, this.Resources) { Owner = this };
        win.ShowDialog();
    }

    private void SpecificWeaponsRcBtn_Click(object sender, RoutedEventArgs e)
    {
        OpenSpecificWeaponsWindow();
    }

    private List<string> DiscoverActivePlugins(string modsRoot)
    {
        var set = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(modsRoot) || !Directory.Exists(modsRoot))
            return set.ToList();
        try
        {
            foreach (var modDir in Directory.GetDirectories(modsRoot))
            {
                string dirName = Path.GetFileName(modDir);
                if (dirName.StartsWith("_") || dirName.Equals("overwrite", StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var ext in new[] { "*.esp", "*.esm", "*.esl" })
                {
                    foreach (var fp in Directory.GetFiles(modDir, ext, SearchOption.TopDirectoryOnly))
                    {
                        string fn = Path.GetFileName(fp);
                        if (!fn.Equals(_registry.PluginName, StringComparison.OrdinalIgnoreCase))
                            set.Add(fn);
                    }
                }
            }
        }
        catch { }
        return set.ToList();
    }

    private void OpenSpecificWeaponsWindow()
    {
        string outRoot = string.IsNullOrWhiteSpace(OutputDirBox.Text) ? BaseModDirBox.Text.Trim() : OutputDirBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(outRoot))
        {
            MessageBox.Show(this, "Set Patch Output or Base Mod folder first.", "Specific Weapons", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (_detectedSpecificPacks.Count == 0 && !string.IsNullOrWhiteSpace(SourcePathBox.Text))
            ScanPath(SourcePathBox.Text.Trim());

        var rules = StanceRegistry.ReadSpecificWeaponsFragment(outRoot);
        var availablePlugins = DiscoverActivePlugins(SourcePathBox.Text.Trim());
        var detectedItems = new ObservableCollection<SpecificPackCandidate>();
        var ruleItems = new ObservableCollection<string>();

        string ResolveBestPlugin(SpecificPackCandidate sp)
        {
            if (!string.IsNullOrEmpty(sp.AutoPlugin)) return sp.AutoPlugin;
            string slug = ModAnalyzer.Slug(sp.DisplayName).Replace("-", "");
            return availablePlugins.FirstOrDefault(p =>
            {
                string ps = Path.GetFileNameWithoutExtension(p).Replace(" ", "").Replace("_", "").Replace("-", "");
                return ps.Length >= 3 && slug.Contains(ps, StringComparison.OrdinalIgnoreCase);
            }) ?? "";
        }

        void RefreshLists()
        {
            detectedItems.Clear();
            foreach (var sp in _detectedSpecificPacks)
            {
                string guess = ResolveBestPlugin(sp);
                bool isSaved = (!string.IsNullOrEmpty(guess) && rules.Plugins.Contains(guess, StringComparer.OrdinalIgnoreCase)) ||
                               sp.AutoRefs.Any(r => rules.WeaponRefs.Contains(r, StringComparer.OrdinalIgnoreCase));
                sp.StatusText = isSaved ? $"Linked: {guess}" : (!string.IsNullOrEmpty(guess) ? $"Auto: {guess}" : "Needs ESP");
                detectedItems.Add(sp);
            }
            ruleItems.Clear();
            foreach (var p in rules.Plugins) ruleItems.Add($"Plugin={p}");
            foreach (var r in rules.WeaponRefs) ruleItems.Add($"Weapon={r}");
            foreach (var n in rules.Names) ruleItems.Add($"Name={n}");
        }
        RefreshLists();

        var bg = new SolidColorBrush(Color.FromRgb(0x11, 0x16, 0x1F));
        var cardBg = new SolidColorBrush(Color.FromRgb(0x17, 0x1E, 0x2B));
        var fg = new SolidColorBrush(Color.FromRgb(0xEC, 0xE6, 0xD8));
        var dim = new SolidColorBrush(Color.FromRgb(0x9A, 0xA3, 0xAD));
        var gold = new SolidColorBrush(Color.FromRgb(0xD9, 0xBE, 0x7F));
        var edge = new SolidColorBrush(Color.FromRgb(0x31, 0x3E, 0x52));

        var win = new Window
        {
            Title = "Specific Weapons — Detected Packs & Weapon Mods (0 Slots)",
            Width = 880,
            Height = 560,
            MinWidth = 740,
            MinHeight = 460,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            Background = bg,
            Foreground = fg,
            Resources = this.Resources
        };

        var root = new Grid { Margin = new Thickness(14) };
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });

        // Left column: Detected Specific-Weapon Animation Packs + Saved Rules
        var leftGrid = new Grid();
        leftGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        leftGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.2, GridUnitType.Star) });
        leftGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        leftGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(0.85, GridUnitType.Star) });
        leftGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var detLbl = new TextBlock
        {
            Text = $"Detected Specific-Weapon Animation Packs ({_detectedSpecificPacks.Count})",
            Foreground = gold,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 6)
        };
        Grid.SetRow(detLbl, 0);
        leftGrid.Children.Add(detLbl);

        var detectedList = new ListBox
        {
            ItemsSource = detectedItems,
            Background = cardBg,
            Foreground = fg,
            BorderBrush = edge,
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 0, 12)
        };
        Grid.SetRow(detectedList, 1);
        leftGrid.Children.Add(detectedList);

        var rulesLbl = new TextBlock
        {
            Text = "Saved Zero-Slot Rules (specific_weapons.ini)",
            Foreground = gold,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 6)
        };
        Grid.SetRow(rulesLbl, 2);
        leftGrid.Children.Add(rulesLbl);

        var rulesList = new ListBox
        {
            ItemsSource = ruleItems,
            SelectionMode = SelectionMode.Extended,
            Background = cardBg,
            Foreground = fg,
            BorderBrush = edge,
            BorderThickness = new Thickness(1)
        };
        Grid.SetRow(rulesList, 3);
        leftGrid.Children.Add(rulesList);

        var removeRuleBtn = new Button
        {
            Content = "Remove Selected Rule(s)",
            Margin = new Thickness(0, 6, 0, 0),
            Padding = new Thickness(10, 5, 10, 5),
            HorizontalAlignment = HorizontalAlignment.Left,
            Background = new SolidColorBrush(Color.FromRgb(0x4A, 0x1E, 0x1E)),
            Foreground = fg,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x8A, 0x3A, 0x3A))
        };
        Grid.SetRow(removeRuleBtn, 4);
        leftGrid.Children.Add(removeRuleBtn);

        Grid.SetColumn(leftGrid, 0);
        root.Children.Add(leftGrid);

        // Right column: Weapon Mod (.esp/.esm/.esl) linker
        var rightCard = new Border
        {
            Background = cardBg,
            BorderBrush = edge,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(14)
        };
        var rightStack = new StackPanel();
        rightStack.Children.Add(new TextBlock { Text = "Linked Weapon Mod (.esp)", Foreground = gold, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) });
        rightStack.Children.Add(new TextBlock { Text = "Select a detected specific pack on the left. The EXE auto-fills the weapon ESP when found — change it below if needed.", Foreground = dim, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 0, 0, 12) });

        var rbPlugin = new RadioButton { Content = "Whole Plugin / ESP (Default — recommended)", IsChecked = true, Foreground = fg, Margin = new Thickness(0, 0, 0, 6) };
        var rbExact = new RadioButton { Content = "Exact Weapon (Plugin|0xLocalFormID)", Foreground = fg, Margin = new Thickness(0, 0, 0, 12) };
        rightStack.Children.Add(rbPlugin);
        rightStack.Children.Add(rbExact);

        rightStack.Children.Add(new TextBlock { Text = "Active Weapon Plugin (.esp / .esm / .esl):", Foreground = fg, Margin = new Thickness(0, 0, 0, 4) });
        var pluginCombo = new ComboBox
        {
            IsEditable = true,
            ItemsSource = availablePlugins,
            Background = new SolidColorBrush(Color.FromRgb(0x0E, 0x13, 0x1B)),
            Foreground = fg,
            BorderBrush = edge,
            Margin = new Thickness(0, 0, 0, 12),
            Padding = new Thickness(6, 4, 6, 4)
        };
        rightStack.Children.Add(pluginCombo);

        var fidLabel = new TextBlock { Text = "Local FormID (hex, e.g. 0x00180C):", Foreground = dim, Margin = new Thickness(0, 0, 0, 4) };
        var fidBox = new TextBox
        {
            IsEnabled = false,
            Background = new SolidColorBrush(Color.FromRgb(0x0E, 0x13, 0x1B)),
            Foreground = fg,
            BorderBrush = edge,
            Padding = new Thickness(6, 4, 6, 4),
            Margin = new Thickness(0, 0, 0, 14)
        };
        rightStack.Children.Add(fidLabel);
        rightStack.Children.Add(fidBox);

        rbPlugin.Checked += (_, __) => { fidBox.IsEnabled = false; fidLabel.Foreground = dim; };
        rbExact.Checked += (_, __) => { fidBox.IsEnabled = true; fidLabel.Foreground = fg; };

        static bool IsBaseGameMaster(string plug)
        {
            return plug.Equals("Skyrim.esm", StringComparison.OrdinalIgnoreCase) ||
                   plug.Equals("Update.esm", StringComparison.OrdinalIgnoreCase) ||
                   plug.Equals("Dawnguard.esm", StringComparison.OrdinalIgnoreCase) ||
                   plug.Equals("HearthFires.esm", StringComparison.OrdinalIgnoreCase) ||
                   plug.Equals("Dragonborn.esm", StringComparison.OrdinalIgnoreCase);
        }

        var saveBtn = new Button
        {
            Content = "Save Link to specific_weapons.ini",
            Padding = new Thickness(12, 7, 12, 7),
            Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x4A, 0x2E)),
            Foreground = fg,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x4C, 0xA8, 0x68)),
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 8)
        };
        rightStack.Children.Add(saveBtn);

        var saveAllRefsBtn = new Button
        {
            Content = "Save ALL Auto-Detected Weapon Refs",
            Padding = new Thickness(12, 6, 12, 6),
            Background = new SolidColorBrush(Color.FromRgb(0x20, 0x38, 0x52)),
            Foreground = fg,
            BorderBrush = gold,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 10)
        };
        rightStack.Children.Add(saveAllRefsBtn);

        var statusTxt = new TextBlock { Foreground = dim, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 4, 0, 0) };
        rightStack.Children.Add(statusTxt);

        detectedList.SelectionChanged += (_, __) =>
        {
            if (detectedList.SelectedItem is not SpecificPackCandidate sp) return;
            string bestPlug = ResolveBestPlugin(sp);
            pluginCombo.Text = bestPlug;
            if (sp.AutoRefs.Count > 0 && sp.AutoRefs[0].Contains('|'))
            {
                var parts = sp.AutoRefs[0].Split('|');
                fidBox.Text = parts.Length > 1 ? parts[1] : "";
                if (IsBaseGameMaster(bestPlug) || sp.AutoRefs.Count > 1)
                    rbExact.IsChecked = true;
                statusTxt.Text = $"Auto-detected {sp.AutoRefs.Count} exact ref(s) — first: {sp.AutoRefs[0]}";
            }
            else if (!string.IsNullOrEmpty(bestPlug))
            {
                fidBox.Text = "";
                statusTxt.Text = $"Auto-matched plugin: {bestPlug}";
            }
            else
            {
                fidBox.Text = "";
                statusTxt.Text = $"No plugin auto-matched for '{sp.DisplayName}'. Select the weapon ESP manually.";
            }
        };

        void SaveAll()
        {
            StanceRegistry.SaveSpecificWeaponsFragment(outRoot, rules.Plugins, rules.WeaponRefs, rules.Names);
            RefreshLists();
            RefreshRegistryState();
        }

        saveBtn.Click += (_, __) =>
        {
            string plug = (pluginCombo.Text ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(plug))
            {
                statusTxt.Text = "Select or type a weapon plugin (e.g. Berserker.esp).";
                return;
            }
            if (rbPlugin.IsChecked == true)
            {
                if (IsBaseGameMaster(plug))
                {
                    rbExact.IsChecked = true;
                    statusTxt.Text = $"Blocked: whole-ESP rule for '{plug}' would lock ALL vanilla weapons! Use 'Save ALL Auto-Detected Weapon Refs' or Exact Weapon instead.";
                    MessageBox.Show(win,
                        $"You cannot link '{plug}' as a whole ESP because it would lock all vanilla Skyrim weapons.\n\nClick 'Save ALL Auto-Detected Weapon Refs' to save only the exact weapon FormIDs referenced by this pack.",
                        "Base Master Protected", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                if (!rules.Plugins.Contains(plug, StringComparer.OrdinalIgnoreCase))
                    rules.Plugins.Add(plug);
                SaveAll();
                statusTxt.Text = $"Saved whole-ESP rule: Plugin={plug}";
            }
            else
            {
                string fid = (fidBox.Text ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(fid))
                {
                    statusTxt.Text = "Enter a local FormID (e.g. 0x00180C).";
                    return;
                }
                if (!fid.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) fid = "0x" + fid;
                string spec = $"{plug}|{fid}";
                if (!rules.WeaponRefs.Contains(spec, StringComparer.OrdinalIgnoreCase))
                    rules.WeaponRefs.Add(spec);
                SaveAll();
                statusTxt.Text = $"Saved exact weapon rule: Weapon={spec}";
            }
        };

        saveAllRefsBtn.Click += (_, __) =>
        {
            if (detectedList.SelectedItem is not SpecificPackCandidate sp || sp.AutoRefs.Count == 0)
            {
                statusTxt.Text = "Select a detected pack that has auto-detected weapon refs first.";
                return;
            }
            int added = 0;
            foreach (var r in sp.AutoRefs)
            {
                if (!rules.WeaponRefs.Contains(r, StringComparer.OrdinalIgnoreCase))
                {
                    rules.WeaponRefs.Add(r);
                    added++;
                }
            }
            SaveAll();
            statusTxt.Text = $"Saved {added} exact weapon ref(s) from '{sp.DisplayName}' (total: {sp.AutoRefs.Count}).";
        };

        void RemoveSelectedRules()
        {
            var picked = rulesList.SelectedItems.Cast<string>().ToList();
            if (picked.Count == 0) return;
            foreach (string sel in picked)
            {
                if (sel.StartsWith("Plugin=")) rules.Plugins.RemoveAll(x => x.Equals(sel[7..], StringComparison.OrdinalIgnoreCase));
                else if (sel.StartsWith("Weapon=")) rules.WeaponRefs.RemoveAll(x => x.Equals(sel[7..], StringComparison.OrdinalIgnoreCase));
                else if (sel.StartsWith("Name=")) rules.Names.RemoveAll(x => x.Equals(sel[5..], StringComparison.OrdinalIgnoreCase));
            }
            SaveAll();
            statusTxt.Text = picked.Count == 1 ? $"Removed rule: {picked[0]}" : $"Removed {picked.Count} rules.";
        }

        removeRuleBtn.Click += (_, __) => RemoveSelectedRules();
        rulesList.PreviewKeyDown += (_, ke) =>
        {
            if (ke.Key == Key.Delete || ke.Key == Key.Back)
            {
                RemoveSelectedRules();
                ke.Handled = true;
            }
        };

        rightCard.Child = rightStack;
        Grid.SetColumn(rightCard, 2);
        root.Children.Add(rightCard);

        win.Content = root;
        win.ShowDialog();
    }

    private void MixedPacksRcBtn_Click(object sender, RoutedEventArgs e)
    {
        _showMixedPacks = !_showMixedPacks;
        RefreshFilterToggleStyles();
        RefreshVisibleCandidates();
    }

    private void RefreshVisibleCandidates()
    {
        _visibleCandidates.Clear();
        foreach (var c in _allCandidates)
        {
            if (!_showMixedPacks && IsMixedComboLabel(c.CombinationLabel))
                continue;
            _visibleCandidates.Add(c);
        }
    }

    private static bool IsMixedComboLabel(string label)
    {
        if (string.IsNullOrWhiteSpace(label) || !label.Contains('+')) return false;
        if (label.Contains("Shield", StringComparison.OrdinalIgnoreCase) || label.Contains("Magic", StringComparison.OrdinalIgnoreCase))
            return false;
        return true;
    }

    // ---- Manual Mode & Horizontal Weapon Class Groups ----
    private void ManualModeBtn_Click(object sender, RoutedEventArgs e)
    {
        _isManualMode = !_isManualMode;
        if (_isManualMode)
        {
            CandidatesGrid.Visibility = Visibility.Collapsed;
            ManualPanel.Visibility = Visibility.Visible;
            ManualModeBtn.Content = T("AutoMode");
            ManualModeBtn.Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x3A, 0x8A));
            foreach (var c in _allCandidates)
            {
                if (c.Selected || c.AlreadyPatched || c.AppliedJustNow)
                    c.ManualBadge = $"→ {c.CombinationLabel}";
            }
            BuildManualClassGroups();
            UpdateManualHighlights();
        }
        else
        {
            ManualPanel.Visibility = Visibility.Collapsed;
            CandidatesGrid.Visibility = Visibility.Visible;
            ManualModeBtn.Content = T("ManualMode");
            ManualModeBtn.Background = new SolidColorBrush(Color.FromRgb(0x0F, 0x1B, 0x33));
        }
    }

    private void BuildManualClassGroups()
    {
        if (ManualClassGroupsPanel == null) return;
        _classChipButtons.Clear();
        var items = new List<UIElement>();

        foreach (var (family, cats) in ClassRows)
        {
            var rowWrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            foreach (var (catId, shortLabel) in cats)
            {
                int cnt = _allCandidates.Count(c => (c.Selected || c.AlreadyPatched) &&
                    string.Equals(c.CategoryId, catId, StringComparison.OrdinalIgnoreCase));
                var btn = new Button
                {
                    Content = $"{shortLabel} ({cnt})",
                    Tag = catId,
                    Margin = new Thickness(0, 0, 6, 4),
                    Padding = new Thickness(10, 6, 10, 6),
                    FontSize = 12,
                    Background = (_selectedManualClassId == catId) ? SelectedClassBgBrush : CardBgBrush,
                    BorderBrush = cnt > 0 ? GreenBorderBrush : BlueBorderBrush,
                    Foreground = cnt > 0 ? GreenOkBrush : WhiteBrush,
                    AllowDrop = true
                };
                btn.Click += (_, _) =>
                {
                    _selectedManualClassId = (_selectedManualClassId == catId) ? null : catId;
                    RefreshManualClassCounts();
                    UpdateManualHighlights();
                };
                btn.DragOver += ManualClass_DragOver;
                btn.Drop += ManualClass_Drop;
                _classChipButtons[catId] = btn;
                rowWrap.Children.Add(btn);
            }
            items.Add(rowWrap);
        }
        ManualClassGroupsPanel.ItemsSource = items;
    }

    private void RefreshManualClassCounts()
    {
        foreach (var (_, cats) in ClassRows)
        {
            foreach (var (catId, shortLabel) in cats)
            {
                if (!_classChipButtons.TryGetValue(catId, out var btn)) continue;
                int cnt = _allCandidates.Count(c => (c.Selected || c.AlreadyPatched) &&
                    string.Equals(c.CategoryId, catId, StringComparison.OrdinalIgnoreCase));
                btn.Content = $"{shortLabel} ({cnt})";
                btn.Background = (_selectedManualClassId == catId) ? SelectedClassBgBrush : CardBgBrush;
                btn.BorderBrush = cnt > 0 ? GreenBorderBrush : BlueBorderBrush;
                btn.Foreground = cnt > 0 ? GreenOkBrush : WhiteBrush;
            }
        }
    }

    private void UpdateManualHighlights()
    {
        foreach (var cand in _allCandidates)
        {
            cand.IsClassHighlighted = !string.IsNullOrEmpty(_selectedManualClassId) &&
                string.Equals(cand.CategoryId, _selectedManualClassId, StringComparison.OrdinalIgnoreCase) &&
                (cand.Selected || cand.AlreadyPatched);
        }
    }

    private void ManualSortBtn_Click(object sender, RoutedEventArgs e)
    {
        _manualSortByClass = !_manualSortByClass;
        ManualSortBtn.Content = _manualSortByClass ? "Sort: Class" : "Sort: Name";
        var sorted = _manualSortByClass
            ? _allCandidates.OrderBy(c => WeaponTables.CategoryIndex(c.CategoryId)).ThenBy(c => c.MenuName, StringComparer.OrdinalIgnoreCase).ToList()
            : _allCandidates.OrderBy(c => c.MenuName, StringComparer.OrdinalIgnoreCase).ToList();
        _allCandidates.Clear();
        _detectedSpecificPacks.Clear();
        foreach (var c in sorted) _allCandidates.Add(c);
        RefreshVisibleCandidates();
    }

    // ---- Reliable Multi-Select Drag & Drop with Green Circle Count Badge ----
    private void ShowDragBadge(int count)
    {
        if (_dragBadgePopup == null)
        {
            _dragBadgeText = new TextBlock
            {
                Foreground = WhiteBrush,
                FontWeight = FontWeights.Bold,
                FontSize = 13,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var circle = new Border
            {
                Width = 28,
                Height = 28,
                CornerRadius = new CornerRadius(14),
                Background = new SolidColorBrush(Color.FromRgb(0x16, 0xA3, 0x4A)),
                BorderBrush = WhiteBrush,
                BorderThickness = new Thickness(1.5),
                Child = _dragBadgeText
            };
            _dragBadgePopup = new Popup
            {
                AllowsTransparency = true,
                IsHitTestVisible = false,
                Placement = PlacementMode.Absolute,
                Child = circle
            };
        }
        if (_dragBadgeText != null) _dragBadgeText.Text = count.ToString();
        _dragBadgePopup.IsOpen = true;
    }

    private void MoveDragBadge(Point screenPos)
    {
        if (_dragBadgePopup == null) return;
        _dragBadgePopup.HorizontalOffset = screenPos.X + 14;
        _dragBadgePopup.VerticalOffset = screenPos.Y - 14;
    }

    private void HideDragBadge()
    {
        if (_dragBadgePopup != null) _dragBadgePopup.IsOpen = false;
    }

    private static ListBoxItem? FindAncestorListBoxItem(DependencyObject? d)
    {
        while (d != null)
        {
            if (d is ListBoxItem lbi) return lbi;
            d = VisualTreeHelper.GetParent(d);
        }
        return null;
    }

    private void ManualPacksList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStartPt = e.GetPosition(null);
        _didStartDrag = false;
        _pendingMouseUpItem = null;

        var hit = FindAncestorListBoxItem(e.OriginalSource as DependencyObject);
        if (hit != null && hit.IsSelected && (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) == ModifierKeys.None)
        {
            // Keep multi-selection intact so MouseMove can drag all selected packs!
            _pendingMouseUpItem = hit;
            e.Handled = true;
        }
    }

    private void ManualPacksList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_didStartDrag && _pendingMouseUpItem != null)
        {
            var data = _pendingMouseUpItem.Content;
            ManualPacksList.SelectedItems.Clear();
            ManualPacksList.SelectedItem = data;
        }
        _pendingMouseUpItem = null;
        _didStartDrag = false;
    }

    private void ManualPacksList_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;
        Point cur = e.GetPosition(null);
        Vector diff = _dragStartPt - cur;
        if (Math.Abs(diff.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(diff.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;

        var selected = ManualPacksList.SelectedItems.Cast<PatchCandidateItem>().ToList();
        if (selected.Count == 0) return;

        _didStartDrag = true;
        _pendingMouseUpItem = null;
        ShowDragBadge(selected.Count);
        GiveFeedbackEventHandler fb = (_, args) =>
        {
            MoveDragBadge(PointToScreen(Mouse.GetPosition(this)));
            args.Handled = false;
        };
        ManualPacksList.GiveFeedback += fb;
        try
        {
            DragDrop.DoDragDrop(ManualPacksList, new DataObject("AnimStancePackList", selected), DragDropEffects.Move);
        }
        finally
        {
            ManualPacksList.GiveFeedback -= fb;
            HideDragBadge();
        }
    }

    private void RemoveHighlightedPacks(IList<PatchCandidateItem> toRemove)
    {
        if (toRemove.Count == 0) return;
        foreach (var it in toRemove.ToList()) _allCandidates.Remove(it);
        RefreshVisibleCandidates();
        RefreshManualClassCounts();
        UpdateManualHighlights();
        SetStatus($"Removed {toRemove.Count} pack(s) from list.", false);
    }

    private void ManualPacksList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space)
        {
            var highlighted = ManualPacksList.SelectedItems.Cast<PatchCandidateItem>().ToList();
            if (highlighted.Count > 0)
            {
                bool targetState = !highlighted.All(i => i.Selected);
                foreach (var it in highlighted) it.Selected = targetState;
                RefreshManualClassCounts();
                UpdateManualHighlights();
            }
            e.Handled = true;
        }
        else if (e.Key == Key.Delete || e.Key == Key.Back)
        {
            RemoveHighlightedPacks(ManualPacksList.SelectedItems.Cast<PatchCandidateItem>().ToList());
            e.Handled = true;
        }
    }

    private void ManualClass_DragOver(object sender, DragEventArgs e)
    {
        bool ok = e.Data.GetDataPresent("AnimStancePackList") || e.Data.GetDataPresent(typeof(PatchCandidateItem));
        e.Effects = ok ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void ManualClass_Drop(object sender, DragEventArgs e)
    {
        HideDragBadge();
        if (sender is not FrameworkElement fe || fe.Tag is not string targetCat) return;
        List<PatchCandidateItem> dropped;
        if (e.Data.GetDataPresent("AnimStancePackList") && e.Data.GetData("AnimStancePackList") is List<PatchCandidateItem> list)
            dropped = list;
        else if (e.Data.GetDataPresent(typeof(PatchCandidateItem)) && e.Data.GetData(typeof(PatchCandidateItem)) is PatchCandidateItem single)
            dropped = new List<PatchCandidateItem> { single };
        else
            return;

        foreach (var item in dropped)
            AssignPackToClass(item, targetCat);
    }

    private static bool IsTwoHandCategory(string catId) =>
        catId is "TwoHandSword" or "TwoHandAxe" or "TwoHandWarhammer" or "AAPike" or "AAHalberd" or "AAQtrStaff";

    private static bool IsOneHandCategory(string catId) =>
        catId is "OneHandSword" or "DualSword" or "SwordShield" or "SwordMagic"
            or "Dagger" or "DualDagger" or "DaggerShield" or "DaggerMagic"
            or "OneHandAxe" or "DualAxe" or "AxeShield" or "AxeMagic"
            or "OneHandMace" or "DualMace" or "MaceShield" or "MaceMagic"
            or "AARapier" or "AADualRapier";

    private void AssignPackToClass(PatchCandidateItem item, string targetCat)
    {
        string targetLabel = WeaponTables.CategoryLabels.TryGetValue(targetCat, out var tl) ? tl : targetCat;
        bool dupInSameClass = _allCandidates.Any(c =>
            !ReferenceEquals(c, item) &&
            string.Equals(c.TargetFilePath, item.TargetFilePath, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(c.CategoryId, targetCat, StringComparison.OrdinalIgnoreCase))
            || (item.Selected && string.Equals(item.CategoryId, targetCat, StringComparison.OrdinalIgnoreCase));

        if (dupInSameClass)
        {
            MessageBox.Show(this, $"'{item.MenuName}' is already in '{targetLabel}'.", T("WarningTitle"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        bool src2h = IsTwoHandCategory(item.CategoryId), src1h = IsOneHandCategory(item.CategoryId);
        bool dst2h = IsTwoHandCategory(targetCat), dst1h = IsOneHandCategory(targetCat);
        if ((src2h && dst1h) || (src1h && dst2h))
        {
            if (MessageBox.Show(this, $"Assign '{item.CombinationLabel}' ({(src2h ? "2H" : "1H")}) to '{targetLabel}' ({(dst2h ? "2H" : "1H")})?",
                T("WarningTitle"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
        }

        item.CategoryId = targetCat;
        item.CombinationLabel = targetLabel;
        item.Selected = true;
        item.ManualBadge = $"→ {targetLabel}";
        item.StatusLabel = $"Assigned: {targetLabel}";
        RefreshManualClassCounts();
        UpdateManualHighlights();
    }

    private void ManualPacksList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ManualPacksList.SelectedItem is PatchCandidateItem item)
            EditMenuNameBox.Text = item.MenuName;
    }

    // ---- M2 Floating Editable Pack Preview (Single Pack Only) ----
    private void PackItem_RightClick(object sender, MouseButtonEventArgs e)
    {
        List<PatchCandidateItem> sel = _isManualMode
            ? ManualPacksList.SelectedItems.Cast<PatchCandidateItem>().ToList()
            : CandidatesGrid.SelectedItems.Cast<PatchCandidateItem>().ToList();

        if (sel.Count != 1)
        {
            SetStatus("Right-click preview works on a single selected pack.", true);
            return;
        }
        OpenEditablePreviewWindow(sel[0]);
    }

    private void OpenEditablePreviewWindow(PatchCandidateItem item)
    {
        if (string.IsNullOrEmpty(item.TargetFilePath) || !File.Exists(item.TargetFilePath))
            return;

        var (raw, hasBom) = ReadFileWithBom(item.TargetFilePath);
        var win = new Window
        {
            Title = $"Pack Preview — {item.MenuName}",
            Owner = this,
            Width = 720,
            Height = 520,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = new SolidColorBrush(Color.FromRgb(0x07, 0x0A, 0x10)),
            Foreground = WhiteBrush,
            Resources = this.Resources
        };

        var root = new Grid { Margin = new Thickness(14) };
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var editor = new TextBox
        {
            Text = raw,
            AcceptsReturn = true,
            AcceptsTab = true,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = new SolidColorBrush(Color.FromRgb(0x0A, 0x0E, 0x17)),
            Foreground = WhiteBrush,
            CaretBrush = new SolidColorBrush(Color.FromRgb(0x60, 0xA5, 0xFA)),
            BorderBrush = BlueBorderBrush,
            Padding = new Thickness(8)
        };
        Grid.SetRow(editor, 0);
        root.Children.Add(editor);

        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        var savePatchBtn = new Button { Content = "Save Patch Only", Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 0), Background = BlueBorderBrush };
        var saveBothBtn = new Button { Content = "Save Both (Original + Patch)", Padding = new Thickness(12, 6, 12, 6), Background = RedBgBrush, BorderBrush = RedBorderBrush };

        savePatchBtn.Click += (_, _) =>
        {
            string outRoot = OutputDirBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(outRoot)) { MessageBox.Show(win, T("MissingOutputDir")); return; }
            string rel = NormalizeMeshesRelativePath(item.BaseDir, item.TargetFilePath);
            string dest = Path.Combine(outRoot, rel.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            WriteFileWithBom(dest, editor.Text, hasBom);
            SetStatus($"Saved patch copy: {rel}", false);
            win.Close();
        };

        saveBothBtn.Click += (_, _) =>
        {
            if (MessageBox.Show(win, "Overwrite the ORIGINAL mod file AND the Patch Output copy?", T("WarningTitle"),
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
            WriteFileWithBom(item.TargetFilePath, editor.Text, hasBom);
            string outRoot = OutputDirBox.Text.Trim();
            if (!string.IsNullOrWhiteSpace(outRoot))
            {
                string rel = NormalizeMeshesRelativePath(item.BaseDir, item.TargetFilePath);
                string dest = Path.Combine(outRoot, rel.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                WriteFileWithBom(dest, editor.Text, hasBom);
            }
            SetStatus("Saved both original and patch copy.", false);
            win.Close();
        };

        bar.Children.Add(savePatchBtn);
        bar.Children.Add(saveBothBtn);
        Grid.SetRow(bar, 1);
        root.Children.Add(bar);

        win.Content = root;
        win.ShowDialog();
    }

    // ---- Manage Packs (Base packs protected, replaceable with warning) ----
    private void ManageAddedBtn_Click(object sender, RoutedEventArgs e)
    {
        RefreshRegistryState();
        var win = new Window
        {
            Title = $"Manage Packs — {_registry.FreeSlotCount} / {SlotPool.DefaultSlotCount} free slots",
            Owner = this,
            Width = 820,
            Height = 500,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = new SolidColorBrush(Color.FromRgb(0x07, 0x0A, 0x10)),
            Foreground = WhiteBrush,
            Resources = this.Resources
        };

        var root = new Grid { Margin = new Thickness(14) };
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var list = new ObservableCollection<RegisteredStyle>(_registry.Styles);
        var dg = new DataGrid
        {
            ItemsSource = list,
            AutoGenerateColumns = false,
            IsReadOnly = true,
            SelectionMode = DataGridSelectionMode.Extended,
            Background = new SolidColorBrush(Color.FromRgb(0x0A, 0x0E, 0x17)),
            RowBackground = new SolidColorBrush(Color.FromRgb(0x0A, 0x0F, 0x1A)),
            AlternatingRowBackground = new SolidColorBrush(Color.FromRgb(0x0E, 0x16, 0x26)),
            Foreground = WhiteBrush,
            BorderBrush = BlueBorderBrush,
            BorderThickness = new Thickness(1),
            AlternationCount = 2,
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
            HorizontalGridLinesBrush = new SolidColorBrush(Color.FromRgb(0x17, 0x25, 0x42)),
            HeadersVisibility = DataGridHeadersVisibility.Column
        };
        dg.Columns.Add(new DataGridTextColumn { Header = "Slot", Binding = new System.Windows.Data.Binding("Slot"), Width = 54 });
        dg.Columns.Add(new DataGridTextColumn { Header = "Name", Binding = new System.Windows.Data.Binding("StyleName"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        dg.Columns.Add(new DataGridTextColumn { Header = "Class", Binding = new System.Windows.Data.Binding("CategoryId"), Width = 135 });
        dg.Columns.Add(new DataGridTextColumn { Header = "File", Binding = new System.Windows.Data.Binding("SourceFile"), Width = 190 });
        Grid.SetRow(dg, 0);
        root.Children.Add(dg);

        var bar = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var nameBox = new TextBox { Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        var catBox = new ComboBox { Margin = new Thickness(0, 0, 8, 0), Background = new SolidColorBrush(Color.FromRgb(0x0F, 0x1B, 0x33)), Foreground = WhiteBrush, VerticalAlignment = VerticalAlignment.Center };
        foreach (string cid in WeaponTables.CategoryOrder) catBox.Items.Add(cid);
        if (catBox.Items.Count > 0) catBox.SelectedIndex = 0;

        var saveBtn = new Button { Content = "Save", Margin = new Thickness(0, 0, 6, 0), Background = BlueBorderBrush };
        var replaceBtn = new Button { Content = "Replace Base", Margin = new Thickness(0, 0, 6, 0), Background = new SolidColorBrush(Color.FromRgb(0x78, 0x35, 0x0F)), BorderBrush = new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B)) };
        var delBtn = new Button { Content = "Remove", Background = RedBgBrush, BorderBrush = RedBorderBrush };

        dg.SelectionChanged += (_, _) =>
        {
            if (dg.SelectedItem is RegisteredStyle rs)
            {
                nameBox.Text = rs.StyleName;
                catBox.SelectedItem = rs.CategoryId;
                bool isBase = StanceRegistry.IsBasePack(rs);
                delBtn.IsEnabled = !isBase;
                delBtn.Opacity = isBase ? 0.4 : 1.0;
                replaceBtn.IsEnabled = isBase;
                replaceBtn.Opacity = isBase ? 1.0 : 0.4;
            }
        };

        saveBtn.Click += (_, _) =>
        {
            if (dg.SelectedItem is not RegisteredStyle rs) return;
            string newCat = catBox.SelectedItem?.ToString() ?? rs.CategoryId;
            string newName = string.IsNullOrWhiteSpace(nameBox.Text) ? rs.StyleName : nameBox.Text.Trim();
            if (StanceRegistry.UpdateFragmentCategoryAndName(rs, newCat, newName))
            {
                RefreshRegistryState();
                list.Clear();
                foreach (var s in _registry.Styles) list.Add(s);
                UpdateStatusRcs();
            }
        };

        replaceBtn.Click += (_, _) =>
        {
            if (dg.SelectedItem is not RegisteredStyle rs || !StanceRegistry.IsBasePack(rs)) return;
            string outRoot = string.IsNullOrWhiteSpace(OutputDirBox.Text) ? BaseModDirBox.Text.Trim() : OutputDirBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(outRoot) || !Directory.Exists(outRoot))
            {
                MessageBox.Show(win, "Patch Output folder is not set or does not exist.", T("WarningTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (_allCandidates.Count > 0)
            {
                var pickWin = new Window
                {
                    Title = $"Replace Base Slot {rs.Slot} — {rs.StyleName}",
                    Owner = win,
                    Width = 560,
                    Height = 420,
                    WindowStartupLocation = WindowStartupLocation.CenterOwner,
                    Background = new SolidColorBrush(Color.FromRgb(0x07, 0x0A, 0x10)),
                    Foreground = WhiteBrush,
                    Resources = this.Resources
                };
                var pg = new Grid { Margin = new Thickness(12) };
                pg.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                pg.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                pg.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                pg.Children.Add(new TextBlock
                {
                    Text = $"Choose a scanned pack to write into BASE slot {rs.Slot} (or cancel to only update name/class):",
                    Foreground = new SolidColorBrush(Color.FromRgb(0xD9, 0xBE, 0x7F)),
                    Margin = new Thickness(0, 0, 0, 8),
                    TextWrapping = TextWrapping.Wrap
                });

                var pickList = new ListBox
                {
                    ItemsSource = _allCandidates,
                    DisplayMemberPath = "MenuName",
                    Background = new SolidColorBrush(Color.FromRgb(0x0A, 0x0E, 0x17)),
                    Foreground = WhiteBrush,
                    BorderBrush = BlueBorderBrush,
                    BorderThickness = new Thickness(1)
                };
                Grid.SetRow(pickList, 1);
                pg.Children.Add(pickList);

                var pb = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
                var renameOnlyBtn = new Button { Content = "Update Name/Class Only", Margin = new Thickness(0, 0, 8, 0) };
                var doReplaceBtn = new Button { Content = "Replace Slot", Background = new SolidColorBrush(Color.FromRgb(0x78, 0x35, 0x0F)), BorderBrush = new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B)) };
                pb.Children.Add(renameOnlyBtn);
                pb.Children.Add(doReplaceBtn);
                Grid.SetRow(pb, 2);
                pg.Children.Add(pb);

                renameOnlyBtn.Click += (_, __) =>
                {
                    string newCat = catBox.SelectedItem?.ToString() ?? rs.CategoryId;
                    string newName = string.IsNullOrWhiteSpace(nameBox.Text) ? rs.StyleName : nameBox.Text.Trim();
                    bool ok = StanceRegistry.UpdateFragmentCategoryAndName(rs, newCat, newName);
                    MessageBox.Show(pickWin, ok ? $"Updated '{newName}' ({newCat})." : $"Could not update fragment file: {rs.FullFilePath}", "Replace Base", MessageBoxButton.OK, ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
                    pickWin.Close();
                };

                doReplaceBtn.Click += (_, __) =>
                {
                    if (pickList.SelectedItem is not PatchCandidateItem cand) return;
                    uint effId = SlotPool.SlotEffect(rs.Slot);
                    var targets = cand.AllTargetFilePaths.Count > 0 ? cand.AllTargetFilePaths : new[] { cand.TargetFilePath };
                    var patchedRel = new List<string>();
                    foreach (string tf in targets)
                    {
                        var (raw, hasBom) = ReadFileWithBom(tf);
                        PatchResult res = cand.Kind == "dar"
                            ? TextPatcher.DarAddSelector(raw, _registry.PluginName, effId, allowOr: true)
                            : TextPatcher.OarAddSelector(raw, _registry.PluginName, effId);
                        if (!res.Ok) continue;
                        string rel = NormalizeMeshesRelativePath(cand.BaseDir, tf);
                        string dest = Path.Combine(outRoot, rel.Replace('/', Path.DirectorySeparatorChar));
                        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                        WriteFileWithBom(dest, res.Text, hasBom);
                        patchedRel.Add(rel);
                    }
                    if (patchedRel.Count == 0)
                    {
                        MessageBox.Show(pickWin, "No condition files could be patched for this pack.", T("WarningTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    string newName = string.IsNullOrWhiteSpace(cand.MenuName) ? rs.StyleName : cand.MenuName.Trim();
                    string newCat = string.IsNullOrWhiteSpace(cand.CategoryId) ? rs.CategoryId : cand.CategoryId;
                    if (!string.IsNullOrWhiteSpace(rs.FullFilePath) && File.Exists(rs.FullFilePath))
                        File.Delete(rs.FullFilePath);
                    StanceRegistry.WriteFragment(outRoot, rs.PackNumber is > 0 ? rs.PackNumber.Value : rs.Slot, newName, newCat, rs.Slot, _registry.PluginName, patchedRel, 0);
                    MessageBox.Show(pickWin, $"Replaced base slot {rs.Slot} with '{newName}' ({newCat}).", "Replace Base", MessageBoxButton.OK, MessageBoxImage.Information);
                    pickWin.Close();
                };

                pickWin.Content = pg;
                pickWin.ShowDialog();
            }
            else
            {
                string newCat = catBox.SelectedItem?.ToString() ?? rs.CategoryId;
                string newName = string.IsNullOrWhiteSpace(nameBox.Text) ? rs.StyleName : nameBox.Text.Trim();
                bool ok = StanceRegistry.UpdateFragmentCategoryAndName(rs, newCat, newName);
                MessageBox.Show(win, ok ? $"Updated '{newName}' ({newCat}). Scan mods first to replace with another pack's files." : $"Could not update fragment file: {rs.FullFilePath}", "Replace Base", MessageBoxButton.OK, ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
            }

            RefreshRegistryState();
            list.Clear();
            foreach (var s in _registry.Styles) list.Add(s);
            UpdateStatusRcs();
        };

        void RemoveSelectedPacks()
        {
            var picked = dg.SelectedItems.OfType<RegisteredStyle>().ToList();
            if (picked.Count == 0) return;
            var removable = picked.Where(r => !StanceRegistry.IsBasePack(r)).ToList();
            if (removable.Count == 0)
            {
                MessageBox.Show(win, "Base packs cannot be deleted directly. Use 'Replace Base' instead.", T("WarningTitle"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string prompt = removable.Count == 1
                ? $"Remove '{removable[0].StyleName}' and free slot {removable[0].Slot}?"
                : $"Remove {removable.Count} selected packs and free their slots?";
            if (MessageBox.Show(win, prompt, T("WarningTitle"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
            foreach (var rs in removable)
                StanceRegistry.RemoveFragment(rs);
            RefreshRegistryState();
            list.Clear();
            foreach (var s in _registry.Styles) list.Add(s);
            win.Title = $"Manage Packs — {_registry.FreeSlotCount} / {SlotPool.DefaultSlotCount} free slots";
            UpdateStatusRcs();
        }

        delBtn.Click += (_, _) => RemoveSelectedPacks();
        dg.PreviewKeyDown += (_, ke) =>
        {
            if (ke.Key == Key.Delete || ke.Key == Key.Back)
            {
                RemoveSelectedPacks();
                ke.Handled = true;
            }
        };

        Grid.SetColumn(nameBox, 0);
        Grid.SetColumn(catBox, 1);
        Grid.SetColumn(saveBtn, 2);
        Grid.SetColumn(replaceBtn, 3);
        Grid.SetColumn(delBtn, 4);
        bar.Children.Add(nameBox);
        bar.Children.Add(catBox);
        bar.Children.Add(saveBtn);
        bar.Children.Add(replaceBtn);
        bar.Children.Add(delBtn);

        Grid.SetRow(bar, 1);
        root.Children.Add(bar);

        win.Content = root;
        win.ShowDialog();
    }

    // ---- Merge Packs / Edit Name / Clear ----
    private void MergePacksBtn_Click(object sender, RoutedEventArgs e)
    {
        var selected = _isManualMode
            ? ManualPacksList.SelectedItems.Cast<PatchCandidateItem>().ToList()
            : CandidatesGrid.SelectedItems.Cast<PatchCandidateItem>().ToList();
        if (selected.Count < 2) selected = _allCandidates.Where(c => c.Selected).ToList();
        if (selected.Count < 2)
        {
            MessageBox.Show(this, "Select at least 2 packs to merge into one slot.", "AnimStance Patcher", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var primary = selected[0];
        var mergedPaths = selected.SelectMany(i => i.AllTargetFilePaths.Count > 0 ? i.AllTargetFilePaths : new[] { i.TargetFilePath })
            .Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        var merged = new PatchCandidateItem
        {
            Selected = true,
            ModName = primary.ModName,
            ModRoot = primary.ModRoot,
            BaseDir = primary.BaseDir,
            Kind = primary.Kind,
            TargetFilePath = primary.TargetFilePath,
            AllTargetFilePaths = mergedPaths,
            RelativeTarget = $"{primary.RelativeTarget} (+{selected.Count - 1} merged)",
            CategoryId = primary.CategoryId,
            CombinationLabel = primary.CombinationLabel,
            IsSpecificWeapon = selected.Any(i => i.IsSpecificWeapon),
            StatusKey = "ready",
            StatusLabel = $"Merged ({selected.Count} packs)",
            ManualBadge = $"[{selected.Count}→] {primary.CombinationLabel}",
            MenuName = primary.MenuName
        };
        int idx = _allCandidates.IndexOf(primary);
        foreach (var s in selected) _allCandidates.Remove(s);
        if (idx >= 0 && idx <= _allCandidates.Count) _allCandidates.Insert(idx, merged);
        else _allCandidates.Add(merged);
        RefreshVisibleCandidates();
        RefreshManualClassCounts();
        SetStatus($"Merged {selected.Count} packs into '{merged.MenuName}'.", false);
    }

    private void EditMenuNameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { ApplyMenuName_Click(sender, e); e.Handled = true; }
    }

    private void ApplyMenuName_Click(object sender, RoutedEventArgs e)
    {
        var item = _isManualMode ? ManualPacksList.SelectedItem as PatchCandidateItem : CandidatesGrid.SelectedItem as PatchCandidateItem;
        if (item == null) return;
        string newName = EditMenuNameBox.Text.Trim();
        if (string.IsNullOrEmpty(newName)) return;
        item.MenuName = newName;
        SetStatus(T("NameUpdated", newName), false);
    }

    private void ClearAllItems_Click(object sender, RoutedEventArgs e)
    {
        int count = _allCandidates.Count;
        _allCandidates.Clear();
        _visibleCandidates.Clear();
        EditMenuNameBox.Text = string.Empty;
        RefreshManualClassCounts();
        SetStatus(count > 0 ? T("ListCleared") : T("ListAlreadyEmpty"), false);
    }

    // ---- INI Read/Write ----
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
            if (Directory.Exists(Path.Combine(baseRoot, "Data"))) return Path.Combine(dataPlugins, "AnimStance.ini");
            return Path.Combine(baseRoot, "SKSE", "Plugins", "AnimStance.ini");
        }
        return Path.Combine(string.IsNullOrWhiteSpace(OutputDirBox.Text) ? AppDomain.CurrentDomain.BaseDirectory : OutputDirBox.Text.Trim(), "SKSE", "Plugins", "AnimStance.ini");
    }

    private void LoadHotkeysFromIni()
    {
        string? ini = FindAnimStanceIniForRead();
        if (ini != null)
        {
            foreach (string rawLine in File.ReadAllLines(ini, Encoding.UTF8))
            {
                string line = rawLine.Trim();
                if (line.StartsWith("Hotkey=", StringComparison.OrdinalIgnoreCase) && int.TryParse(line["Hotkey=".Length..].Trim(), out int v)) _menuHotkeyCode = v;
                else if (line.StartsWith("HotkeyMod=", StringComparison.OrdinalIgnoreCase) && int.TryParse(line["HotkeyMod=".Length..].Trim(), out int mm)) _menuHotkeyModCode = mm;
                else if (line.StartsWith("HotkeyHold=", StringComparison.OrdinalIgnoreCase) && int.TryParse(line["HotkeyHold=".Length..].Trim(), out int mh)) _menuHotkeyHold = mh;
                else if (line.StartsWith("QuickHotkey=", StringComparison.OrdinalIgnoreCase) && int.TryParse(line["QuickHotkey=".Length..].Trim(), out int q)) _quickHotkeyCode = q;
                else if (line.StartsWith("QuickHotkeyMod=", StringComparison.OrdinalIgnoreCase) && int.TryParse(line["QuickHotkeyMod=".Length..].Trim(), out int m)) _quickHotkeyModCode = m;
                else if (line.StartsWith("QuickHotkeyHold=", StringComparison.OrdinalIgnoreCase) && int.TryParse(line["QuickHotkeyHold=".Length..].Trim(), out int h)) _quickHotkeyHold = h;
            }
        }
        UpdateHotkeyButtons();
    }

    private void WriteIniIntSetting(string key, int val)
    {
        try
        {
            string iniPath = GetAnimStanceIniWritePath();
            Directory.CreateDirectory(Path.GetDirectoryName(iniPath)!);
            if (File.Exists(iniPath))
            {
                var lines = File.ReadAllLines(iniPath, Encoding.UTF8).ToList();
                bool replaced = false;
                for (int i = 0; i < lines.Count; i++)
                {
                    if (lines[i].Trim().StartsWith(key + "=", StringComparison.OrdinalIgnoreCase))
                    {
                        lines[i] = $"{key}={val}";
                        replaced = true;
                        break;
                    }
                }
                if (!replaced) lines.Add($"{key}={val}");
                File.WriteAllLines(iniPath, lines, new UTF8Encoding(false));
            }
            else
            {
                File.WriteAllText(iniPath, $"; AnimStance LE\n[General]\nPlugin={_registry.PluginName}\n{key}={val}\n", new UTF8Encoding(false));
            }
        }
        catch { }
    }

    // ---- Browse / Scan / Apply ----
    private void BrowseSourceFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Select Mods Folder" };
        if (dlg.ShowDialog() == true)
        {
            SourcePathBox.Text = dlg.FolderName;
            UpdateStatusRcs();
            ScanPath(dlg.FolderName);
        }
    }

    private void BrowseOutputFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Select Patch Output / Installed AnimStance Folder" };
        if (dlg.ShowDialog() == true)
        {
            OutputDirBox.Text = dlg.FolderName;
            if (string.IsNullOrWhiteSpace(BaseModDirBox.Text)) BaseModDirBox.Text = dlg.FolderName;
            RefreshRegistryState();
            UpdateStatusRcs();
        }
    }

    private void RefreshRegistryState()
    {
        _registry = StanceRegistry.Scan(BaseModDirBox.Text.Trim(), OutputDirBox.Text.Trim());
        UpdateStatusRcs();
    }

    private void Scan_Click(object sender, RoutedEventArgs e) => ScanPath(SourcePathBox.Text.Trim());

    private void ScanPath(string targetPath)
    {
        RefreshRegistryState();
        _allCandidates.Clear();
        _visibleCandidates.Clear();
        EditMenuNameBox.Text = string.Empty;

        if (string.IsNullOrWhiteSpace(targetPath) || (!Directory.Exists(targetPath) && !File.Exists(targetPath)))
        {
            SetStatus(T("InvalidPath"), true);
            return;
        }

        var modRoots = DiscoverModRoots(targetPath, BaseModDirBox.Text.Trim(), OutputDirBox.Text.Trim(), _registry.PluginName);
        // Active mods only is now always enforced when scanning the MO2 mods folder
        if (_detectedEnv != null && _detectedEnv.EnabledModNames.Count > 0 && modRoots.Count > 1)
        {
            var activeSet = new HashSet<string>(_detectedEnv.EnabledModNames, StringComparer.OrdinalIgnoreCase);
            modRoots = modRoots.Where(r => activeSet.Contains(Path.GetFileName(r.TrimEnd('/', '\\')))).ToList();
        }

        int skippedNonCombat = 0, skippedAlreadyRegistered = 0, attentionCount = 0;

        foreach (string modRoot in modRoots)
        {
            string modName = Path.GetFileName(modRoot.TrimEnd('/', '\\'));
            string cleanBaseName = ModAnalyzer.CleanModName(modName);
            string baseDir = ResolveBaseDataDir(modRoot);
            var darCustomRoots = OarDarScanner.FindDarCustomRootsUnderMeshes(baseDir);
            var oarRoots = OarDarScanner.FindOarRootsUnderMeshes(baseDir);
            if (darCustomRoots.Count == 0 && oarRoots.Count == 0) continue;

            // DAR (anywhere under meshes\)
            foreach (string darCustom in darCustomRoots)
            {
                var classified = new List<(string FilePath, string SubFolderName, CombatClassification Cls, uint ExistingEff, string Raw)>();
                var specials = new List<(string FilePath, string SubFolderName, uint ExistingEff, string Raw)>();
                foreach (string condFile in Directory.GetFiles(darCustom, "_conditions.txt", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
                {
                    string folder = Path.GetDirectoryName(condFile) ?? string.Empty;
                    var hkxFiles = Directory.Exists(folder)
                        ? Directory.GetFiles(folder, "*.hkx", SearchOption.AllDirectories).Select(Path.GetFileName).Where(n => n != null).Cast<string>().ToList()
                        : new List<string>();
                    var (raw, _) = ReadFileWithBom(condFile);
                    string subName = Path.GetFileName(folder);
                    if (ModAnalyzer.IsDarSpecialAbility(raw))
                    {
                        specials.Add((condFile, subName, TextPatcher.DarFindSelector(raw, _registry.PluginName), raw));
                        continue;
                    }
                    var cls = ModAnalyzer.ClassifyDar(raw, $"{cleanBaseName} {subName}", hkxFiles);
                    if (!cls.IsCombatWeapon) { skippedNonCombat++; continue; }
                    if (cls.IsSpecificWeapon)
                    {
                        var autoRefs = ModAnalyzer.ExtractSpecificWeaponSpecs(raw);
                        string autoPlug = ModAnalyzer.ExtractSpecificWeaponPlugin(raw);
                        string spName = $"{cleanBaseName} ({cls.CombinationLabel})";
                        var existing = _detectedSpecificPacks.FirstOrDefault(x => x.DisplayName.Equals(spName, StringComparison.OrdinalIgnoreCase) && x.ModName.Equals(modName, StringComparison.OrdinalIgnoreCase));
                        if (existing == null)
                        {
                            _detectedSpecificPacks.Add(new SpecificPackCandidate
                            {
                                DisplayName = spName,
                                ModName = modName,
                                AutoPlugin = autoPlug,
                                AutoRefs = autoRefs
                            });
                        }
                        else
                        {
                            if (string.IsNullOrEmpty(existing.AutoPlugin) && !string.IsNullOrEmpty(autoPlug))
                                existing.AutoPlugin = autoPlug;
                            foreach (var r in autoRefs)
                                if (!existing.AutoRefs.Contains(r, StringComparer.OrdinalIgnoreCase))
                                    existing.AutoRefs.Add(r);
                        }
                        continue;
                    }
                    classified.Add((condFile, subName, cls, TextPatcher.DarFindSelector(raw, _registry.PluginName), raw));
                }
                if (specials.Count > 0 && classified.Count > 0)
                {
                    var hostCls = classified[0].Cls;
                    foreach (var sa in specials) classified.Add((sa.FilePath, sa.SubFolderName, hostCls, sa.ExistingEff, sa.Raw));
                }
                foreach (var grp in classified.GroupBy(x => (x.Cls.CategoryId, x.Cls.CombinationLabel, x.Cls.IsSpecificWeapon)))
                {
                    var items = grp.ToList();
                    var allPaths = items.Select(i => i.FilePath).ToList();
                    if (AreAllPathsAlreadyRegistered(baseDir, allPaths)) { skippedAlreadyRegistered++; continue; }
                    var primary = items[0];
                    bool allPatched = items.All(i => i.ExistingEff != 0);
                    _allCandidates.Add(new PatchCandidateItem
                    {
                        Selected = false,
                        ModName = modName,
                        ModRoot = modRoot,
                        BaseDir = baseDir,
                        Kind = "dar",
                        TargetFilePath = primary.FilePath,
                        AllTargetFilePaths = allPaths,
                        RelativeTarget = items.Count == 1 ? $"_CustomConditions/{primary.SubFolderName}/_conditions.txt" : $"_CustomConditions ({items.Count} vars)",
                        CategoryId = primary.Cls.CategoryId,
                        CombinationLabel = primary.Cls.CombinationLabel,
                        IsSpecificWeapon = primary.Cls.IsSpecificWeapon,
                        AlreadyPatched = allPatched,
                        ExistingEffectId = allPatched ? primary.ExistingEff : null,
                        StatusKey = allPatched ? "patched" : "ready",
                        StatusLabel = allPatched ? T("StatusPatched", primary.ExistingEff) : T("StatusReady"),
                        MenuName = ModAnalyzer.SuggestMenuName(cleanBaseName, primary.Cls.CombinationLabel)
                    });
                }
            }

            // OAR (anywhere under meshes\, supports user.json overrides & user.json-only submods)
            foreach (string oarRoot in oarRoots)
            {
                foreach (string packFolder in Directory.GetDirectories(oarRoot).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
                {
                    string packName = ReadOarPackDisplayName(packFolder, Path.GetFileName(packFolder));
                    var classified = new List<(string FilePath, CombatClassification Cls, uint ExistingEff, string Raw)>();
                    var seenSubFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var oarFiles = Directory.GetFiles(packFolder, "user.json", SearchOption.AllDirectories)
                        .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                        .Concat(Directory.GetFiles(packFolder, "config.json", SearchOption.AllDirectories)
                            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase));
                    foreach (string cfg in oarFiles)
                    {
                        string folder = Path.GetDirectoryName(cfg) ?? string.Empty;
                        if (string.Equals(folder, packFolder, StringComparison.OrdinalIgnoreCase)) continue;
                        if (!seenSubFolders.Add(folder)) continue;
                        var hkxFiles = Directory.Exists(folder)
                            ? Directory.GetFiles(folder, "*.hkx", SearchOption.AllDirectories).Select(Path.GetFileName).Where(n => n != null).Cast<string>().ToList()
                            : new List<string>();
                        var (raw, _) = ReadFileWithBom(cfg);
                        var cls = ModAnalyzer.ClassifyOar(raw, $"{packName} {Path.GetFileName(folder)}", hkxFiles);
                        if (!cls.IsCombatWeapon) { skippedNonCombat++; continue; }
                        if (cls.IsSpecificWeapon)
                        {
                            var autoRefs = ModAnalyzer.ExtractSpecificWeaponSpecs(raw);
                            string autoPlug = ModAnalyzer.ExtractSpecificWeaponPlugin(raw);
                            string spName = $"{cleanBaseName} ({cls.CombinationLabel})";
                            var existing = _detectedSpecificPacks.FirstOrDefault(x => x.DisplayName.Equals(spName, StringComparison.OrdinalIgnoreCase) && x.ModName.Equals(modName, StringComparison.OrdinalIgnoreCase));
                            if (existing == null)
                            {
                                _detectedSpecificPacks.Add(new SpecificPackCandidate
                                {
                                    DisplayName = spName,
                                    ModName = modName,
                                    AutoPlugin = autoPlug,
                                    AutoRefs = autoRefs
                                });
                            }
                            else
                            {
                                if (string.IsNullOrEmpty(existing.AutoPlugin) && !string.IsNullOrEmpty(autoPlug))
                                    existing.AutoPlugin = autoPlug;
                                foreach (var r in autoRefs)
                                    if (!existing.AutoRefs.Contains(r, StringComparer.OrdinalIgnoreCase))
                                        existing.AutoRefs.Add(r);
                            }
                            continue;
                        }
                        classified.Add((cfg, cls, TextPatcher.OarFindSelector(raw, _registry.PluginName), raw));
                    }
                    foreach (var grp in classified.GroupBy(x => (x.Cls.CategoryId, x.Cls.CombinationLabel, x.Cls.IsSpecificWeapon)))
                    {
                        var items = grp.ToList();
                        var allPaths = items.Select(i => i.FilePath).ToList();
                        if (AreAllPathsAlreadyRegistered(baseDir, allPaths)) { skippedAlreadyRegistered++; continue; }
                        var primary = items[0];
                        bool allPatched = items.All(i => i.ExistingEff != 0);
                        string baseSuggestion = IsGenericFolderName(packName) ? cleanBaseName : packName;
                        _allCandidates.Add(new PatchCandidateItem
                        {
                            Selected = false,
                            ModName = modName,
                            ModRoot = modRoot,
                            BaseDir = baseDir,
                            Kind = "oar",
                            TargetFilePath = primary.FilePath,
                            AllTargetFilePaths = allPaths,
                            RelativeTarget = items.Count == 1 ? NormalizeMeshesRelativePath(baseDir, primary.FilePath) : $"{NormalizeMeshesRelativePath(baseDir, packFolder)} ({items.Count} vars)",
                            CategoryId = primary.Cls.CategoryId,
                            CombinationLabel = primary.Cls.CombinationLabel,
                            IsSpecificWeapon = primary.Cls.IsSpecificWeapon,
                            AlreadyPatched = allPatched,
                            ExistingEffectId = allPatched ? primary.ExistingEff : null,
                            StatusKey = allPatched ? "patched" : "ready",
                            StatusLabel = allPatched ? T("StatusPatched", primary.ExistingEff) : T("StatusReady"),
                            MenuName = ModAnalyzer.SuggestMenuName(baseSuggestion, primary.Cls.CombinationLabel)
                        });
                    }
                }
            }
        }

        int autoLinkedCount = AutoLinkDetectedSpecificWeapons();

        RefreshVisibleCandidates();
        RefreshManualClassCounts();
        UpdateManualHighlights();
        string baseMsg = attentionCount > 0
            ? T("ScanSummaryWarn", _visibleCandidates.Count, attentionCount, skippedNonCombat, skippedAlreadyRegistered)
            : T("ScanSummary", _visibleCandidates.Count, modRoots.Count, skippedNonCombat, skippedAlreadyRegistered);
        if (autoLinkedCount > 0)
            baseMsg += $"  |  {autoLinkedCount} specific weapon rule(s) auto-linked";
        SetStatus(baseMsg, attentionCount > 0);
    }

    private int AutoLinkDetectedSpecificWeapons()
    {
        if (_detectedSpecificPacks.Count == 0) return 0;
        string outRoot = string.IsNullOrWhiteSpace(OutputDirBox.Text) ? BaseModDirBox.Text.Trim() : OutputDirBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(outRoot) || !Directory.Exists(outRoot)) return 0;

        var cur = StanceRegistry.ReadSpecificWeaponsFragment(outRoot);
        var existingPlugins = new HashSet<string>(cur.Plugins, StringComparer.OrdinalIgnoreCase);
        var existingRefs = new HashSet<string>(cur.WeaponRefs, StringComparer.OrdinalIgnoreCase);
        var newPlugins = new List<string>();
        var newRefs = new List<string>();

        foreach (var sp in _detectedSpecificPacks)
        {
            if (sp.AutoRefs.Count > 0)
            {
                bool anyLinked = false;
                foreach (string r in sp.AutoRefs)
                {
                    if (existingRefs.Add(r))
                        newRefs.Add(r);
                    anyLinked = true;
                }
                if (anyLinked) sp.StatusText = "auto-linked";
            }
            else if (!string.IsNullOrWhiteSpace(sp.AutoPlugin) && !ModAnalyzer.IsBaseMasterPlugin(sp.AutoPlugin))
            {
                if (existingPlugins.Add(sp.AutoPlugin))
                    newPlugins.Add(sp.AutoPlugin);
                sp.StatusText = $"auto: {sp.AutoPlugin}";
            }
        }

        if (newPlugins.Count == 0 && newRefs.Count == 0) return 0;
        StanceRegistry.WriteSpecificWeaponsFragment(outRoot, newRefs, null, newPlugins);
        return newPlugins.Count + newRefs.Count;
    }

    private void CandidatesGrid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_isEditingCell) return;
        if (e.Key == Key.Space)
        {
            var highlighted = CandidatesGrid.SelectedItems.Cast<PatchCandidateItem>().ToList();
            if (highlighted.Count > 0)
            {
                bool targetState = !highlighted.All(i => i.Selected);
                foreach (var it in highlighted) it.Selected = targetState;
            }
            e.Handled = true;
        }
        else if (e.Key == Key.Delete || e.Key == Key.Back)
        {
            RemoveHighlightedPacks(CandidatesGrid.SelectedItems.Cast<PatchCandidateItem>().ToList());
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            ApplySelected_Click(sender, e);
            e.Handled = true;
        }
    }

    private void CandidatesGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CandidatesGrid.SelectedItem is PatchCandidateItem item) EditMenuNameBox.Text = item.MenuName;
    }

    private void CandidatesGrid_BeginningEdit(object sender, DataGridBeginningEditEventArgs e) => _isEditingCell = true;

    private void CandidatesGrid_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
    {
        _isEditingCell = false;
        if (e.Row.Item is PatchCandidateItem item && e.EditingElement is TextBox tb)
        {
            item.MenuName = tb.Text;
            EditMenuNameBox.Text = item.MenuName;
        }
    }

    private void ApplySelected_Click(object sender, RoutedEventArgs e)
    {
        var selectedItems = _allCandidates.Where(c => c.Selected).ToList();
        if (selectedItems.Count == 0)
        {
            MessageBox.Show(this, T("NoneSelectedApply"), "AnimStance Patcher", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        string outRoot = OutputDirBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(outRoot))
        {
            MessageBox.Show(this, T("MissingOutputDir"), "AnimStance Patcher", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        RefreshRegistryState();
        var usedSlots = new HashSet<int>(_registry.UsedSlots);
        var catCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var st in _registry.Styles) catCounts[st.CategoryId] = catCounts.GetValueOrDefault(st.CategoryId, 0) + 1;
        int packNumber = _registry.NextPackNumber;
        int appliedCount = 0;

        try
        {
            foreach (var item in selectedItems)
            {
                int slot = 0;
                if (item.AlreadyPatched && item.ExistingEffectId.HasValue)
                {
                    int existingSlot = SlotPool.SlotFromEffect(item.ExistingEffectId.Value);
                    if (existingSlot > 0 && !usedSlots.Contains(existingSlot))
                    {
                        slot = existingSlot;
                        usedSlots.Add(slot);
                    }
                }
                if (slot <= 0)
                    slot = StanceRegistry.AllocateNextFreeSlot(usedSlots);
                uint effectId = SlotPool.SlotEffect(slot);
                var targets = item.AllTargetFilePaths.Count > 0 ? item.AllTargetFilePaths : new[] { item.TargetFilePath };
                var patchedRelPaths = new List<string>();

                foreach (string targetFile in targets)
                {
                    var (raw, hasBom) = ReadFileWithBom(targetFile);
                    PatchResult res = item.Kind == "dar"
                        ? TextPatcher.DarAddSelector(raw, _registry.PluginName, effectId, allowOr: true)
                        : TextPatcher.OarAddSelector(raw, _registry.PluginName, effectId);
                    if (!res.Ok) continue;

                    string relFile = NormalizeMeshesRelativePath(item.BaseDir, targetFile);
                    string destFile = Path.Combine(outRoot, relFile.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(destFile)!);
                    WriteFileWithBom(destFile, res.Text, hasBom);
                    patchedRelPaths.Add(relFile);
                }

                if (patchedRelPaths.Count == 0) continue;
                string menuStyleName = string.IsNullOrWhiteSpace(item.MenuName) ? ModAnalyzer.SuggestMenuName(item.ModName, item.CombinationLabel) : item.MenuName.Trim();
                int catExisting = catCounts.GetValueOrDefault(item.CategoryId, 0);
                StanceRegistry.WriteFragment(outRoot, packNumber, menuStyleName, item.CategoryId, slot, _registry.PluginName, patchedRelPaths, catExisting);

                item.AppliedJustNow = true;
                item.Selected = false;
                item.StatusKey = "applied";
                item.StatusLabel = T("StatusApplied");
                item.ManualBadge = $"→ {item.CombinationLabel}";
                catCounts[item.CategoryId] = catExisting + 1;
                packNumber++;
                appliedCount++;
            }

            RefreshRegistryState();
            RefreshManualClassCounts();
            UpdateManualHighlights();
            SetStatus(T("ApplyDoneStatus", appliedCount), false);
            StatusText.Foreground = GreenOkBrush;
            MessageBox.Show(this, T("ApplyDoneMsg", appliedCount, outRoot), "AnimStance Patcher", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            SetStatus(T("ApplyErrorMsg", ex.Message), true);
            MessageBox.Show(this, T("ApplyErrorMsg", ex.Message), T("ErrorTitle"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void SetStatus(string text, bool isAlert)
    {
        StatusText.Text = text;
        StatusText.Foreground = isAlert ? RedAlertBrush : WhiteBrush;
    }

    private bool AreAllPathsAlreadyRegistered(string baseDir, IReadOnlyList<string> filePaths)
    {
        if (_registry.PatchedPaths.Count == 0 || filePaths.Count == 0) return false;
        return filePaths.All(p => _registry.PatchedPaths.Contains(NormalizeMeshesRelativePath(baseDir, p)));
    }

    private static string NormalizeMeshesRelativePath(string baseDir, string fullPath)
    {
        string rel = StanceRegistry.NormalizeRelativePath(Path.GetRelativePath(baseDir, fullPath));
        if (rel.StartsWith("Meshes/", StringComparison.OrdinalIgnoreCase)) rel = "meshes/" + rel["Meshes/".Length..];
        return rel;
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
                    if (!string.IsNullOrWhiteSpace(n) && !IsGenericFolderName(n)) return n.Trim();
                }
            }
            catch { }
        }
        return fallbackFolderName;
    }

    private static bool IsGenericFolderName(string name)
    {
        string t = name.Trim();
        return t.Length == 0 || t.All(char.IsDigit) ||
               t.Equals("animations", StringComparison.OrdinalIgnoreCase) ||
               t.Equals("default", StringComparison.OrdinalIgnoreCase) ||
               t.Equals("main", StringComparison.OrdinalIgnoreCase);
    }

    private static List<string> DiscoverModRoots(string path, string baseModDir, string outputDir, string pluginName)
    {
        var roots = new List<string>();
        if (File.Exists(path))
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) roots.Add(dir);
            return roots;
        }
        string fullTarget = Path.GetFullPath(path).TrimEnd('/', '\\');
        string fullBase = string.IsNullOrWhiteSpace(baseModDir) ? string.Empty : Path.GetFullPath(baseModDir).TrimEnd('/', '\\');
        string fullOut = string.IsNullOrWhiteSpace(outputDir) ? string.Empty : Path.GetFullPath(outputDir).TrimEnd('/', '\\');
        if (HasAnimationTree(path))
        {
            if (!IsExcludedAnimStanceRoot(fullTarget, fullBase, fullOut, pluginName)) roots.Add(path);
            return roots;
        }
        foreach (string sub in Directory.GetDirectories(path).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            string fullSub = Path.GetFullPath(sub).TrimEnd('/', '\\');
            if (IsExcludedAnimStanceRoot(fullSub, fullBase, fullOut, pluginName)) continue;
            if (HasAnimationTree(sub)) roots.Add(sub);
        }
        return roots;
    }

    private static bool IsExcludedAnimStanceRoot(string fullFolder, string fullBase, string fullOut, string pluginName)
    {
        if (!string.IsNullOrEmpty(fullBase) && string.Equals(fullFolder, fullBase, StringComparison.OrdinalIgnoreCase)) return true;
        if (!string.IsNullOrEmpty(fullOut) && string.Equals(fullFolder, fullOut, StringComparison.OrdinalIgnoreCase)) return true;
        return ModManagerLocator.IsAnimStanceModDir(ResolveBaseDataDir(fullFolder), pluginName);
    }

    private static string ResolveBaseDataDir(string modRoot)
    {
        string dataSub = Path.Combine(modRoot, "Data");
        return Directory.Exists(Path.Combine(dataSub, "meshes")) ? dataSub : modRoot;
    }

    private static bool HasAnimationTree(string folder)
        => FindSubDirCaseInsensitive(ResolveBaseDataDir(folder), "meshes", "actors", "character", "animations") != null;

    private static string? FindSubDirCaseInsensitive(string start, params string[] parts)
    {
        string cur = start;
        foreach (string part in parts)
        {
            if (!Directory.Exists(cur)) return null;
            string? match = Directory.GetDirectories(cur).FirstOrDefault(d => string.Equals(Path.GetFileName(d), part, StringComparison.OrdinalIgnoreCase));
            if (match == null) return null;
            cur = match;
        }
        return cur;
    }

    private static (string Text, bool HasBom) ReadFileWithBom(string path)
    {
        byte[] raw = File.ReadAllBytes(path);
        bool hasBom = raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF;
        return (hasBom ? Encoding.UTF8.GetString(raw, 3, raw.Length - 3) : Encoding.UTF8.GetString(raw), hasBom);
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
        else File.WriteAllBytes(tmp, body);
        File.Move(tmp, full, overwrite: true);
    }
}
