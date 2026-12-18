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
    private bool _appliedJustNow;
    private string _menuName = string.Empty;
    private string _statusLabel = "Ready";
    private string _statusKey = "ready";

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
    public string Kind { get; init; } = "dar"; // "dar" or "oar"
    public string TargetFilePath { get; init; } = string.Empty;
    public IReadOnlyList<string> AllTargetFilePaths { get; init; } = Array.Empty<string>();
    public string RelativeTarget { get; init; } = string.Empty;
    private string _categoryId = "OneHandSword";
    private string _combinationLabel = "Sword 1H";
    private string _manualBadge = string.Empty;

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
    private bool _isClassHighlighted;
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

public sealed class WeaponClassDropItem : INotifyPropertyChanged
{
    private int _assignedCount;
    public string CategoryId { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public string HandTag { get; init; } = string.Empty;
    public bool IsTwoHand { get; init; }
    public bool IsOneHand { get; init; }

    public int AssignedCount
    {
        get => _assignedCount;
        set
        {
            if (_assignedCount != value)
            {
                _assignedCount = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(AssignedCountText));
            }
        }
    }

    public string AssignedCountText => _assignedCount > 0 ? $"[{_assignedCount}]" : string.Empty;

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? prop = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
}

public partial class MainWindow : Window
{
    private static readonly Brush WhiteBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF));
    private static readonly Brush RedAlertBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0x5C, 0x5C));
    private static readonly Brush GreenOkBrush = new SolidColorBrush(Color.FromRgb(0x4A, 0xDE, 0x80));
    private static readonly Brush BlueBorderBrush = new SolidColorBrush(Color.FromRgb(0x1D, 0x2B, 0x4A));

    private readonly ObservableCollection<PatchCandidateItem> _allCandidates = new();
    private RegistrySnapshot _registry = new();
    private ModManagerDetectionResult? _detectedEnv;
    private string _lang = "en";
    private bool _loadingHotkey;
    private bool _isListExpanded;
    private bool _foldersCollapsed;
    private bool _isEditingCell;
    private bool _isManualMode;
    private bool _manualSortByClass;
    private int _quickHotkeyCode = 62;
    private int _quickHotkeyModCode = 0;
    private int _quickHotkeyHold = 0;
    private bool _capturingQuickMain;
    private bool _capturingQuickMod;
    private Point _dragStartPt;
    private System.Windows.Controls.Primitives.Popup? _dragBadgePopup;
    private TextBlock? _dragBadgeText;
    private readonly ObservableCollection<WeaponClassDropItem> _manualClasses = new();

    public MainWindow()
    {
        InitializeComponent();
        CandidatesGrid.ItemsSource = _allCandidates;
        ManualPacksList.ItemsSource = _allCandidates;
        ManualClassesList.ItemsSource = _manualClasses;
        InitManualClasses();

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

        LanguageCombo.SelectedIndex = 0;
        ApplyLanguage("en");
        RefreshRegistryState();
        LoadHotkeyFromIni();

        if (!_detectedEnv.IsInstalled)
        {
            BaseModDirBox.BorderBrush = RedAlertBrush;
            SetStatus(T("ModNotFoundWarn"), true);
        }
        else
        {
            BaseModDirBox.BorderBrush = BlueBorderBrush;
            SetStatus(T("ModAutoDetected", _detectedEnv.ManagerKind, _detectedEnv.InstalledModDir!), false);
        }
    }

    private string T(string key, params object[] args)
    {
        string raw = (_lang, key) switch
        {
            // English (Default)
            ("en", "Subtitle") => "Drag a mod folder, an OAR/DAR pack, or MO2/Vortex mods folder here.",
            ("en", "Hotkey") => "Menu Hotkey:",
            ("en", "QuickHotkey") => "Quick Key:",
            ("en", "Language") => "Language:",
            ("en", "HelpBtn") => "? How to Use",
            ("en", "ExpandList") => "Expand List",
            ("en", "CollapseList") => "Restore Layout",
            ("en", "SlotsSummary") => "Free slots: {0} / {1} | Next pack: #{2}",
            ("en", "SourceLabel") => "Mods Folder / Target Mod:",
            ("en", "BrowseFolder") => "Folder...",
            ("en", "BrowseFile") => "File...",
            ("en", "OutputLabel") => "Patch Output (Installed Mod):",
            ("en", "BrowseOutput") => "Choose Output...",
            ("en", "BaseModLabel") => "Installed Mod / ESP:",
            ("en", "RefreshSlots") => "Refresh Slots",
            ("en", "DetectedHeader") => "Detected Combat Packs / Sets  (Space: Toggle | Del/Backspace: Remove | Enter: Apply)",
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
            ("en", "ModAutoDetected") => "Detected {0}: installed mod at '{1}'.",
            ("en", "ModNotFoundWarn") => "WARNING: AnimStance mod folder not found or not installed! Select 'Installed Mod / ESP' manually.",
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
            ("en", "NoneSelectedApply") => "No item checked to apply. Use Space or click the checkbox.",
            ("en", "MissingOutputDir") => "Please specify an output folder (your installed AnimStance mod folder).",
            ("en", "ApplyFailedFile") => "Failed on {0}: {1}",
            ("en", "WarningTitle") => "Attention",
            ("en", "ErrorTitle") => "Error",
            ("en", "ApplyDoneStatus") => "Done: {0} set(s) written to '{1}'.",
            ("en", "ApplyDoneMsg") => "Applied {0} set(s) directly into:\n{1}\n\nNext scan will skip already applied packs.",
            ("en", "ApplyErrorMsg") => "Error while applying:\n{0}",
            ("en", "StatusReady") => "Ready",
            ("en", "StatusApplied") => "Applied!",
            ("en", "StatusPatched") => "Already patched (0x{0:X})",
            ("en", "StatusSpecific") => "Attention: Specific weapon (IsWorn)",
            ("en", "StatusAttention") => "Attention: {0}",
            ("en", "RefusedPrefix") => "REFUSED / MANUAL EDIT REQUIRED: {0}",
            ("en", "GroupedNote") => "; [Grouped pack: {0} variants/directional folders will share this slot]\n",
            ("en", "AttentionHeader") => "; [ATTENTION: {0}]\n",
            ("en", "DlgSelectFolder") => "Select mod folder or MO2/Vortex mods folder",
            ("en", "DlgSelectFile") => "Select config.json, user.json or _conditions.txt",
            ("en", "DlgSelectOutput") => "Select output folder (installed AnimStance mod)",
            ("en", "HelpTitle") => "How to Use — AnimStance Patcher",
            ("en", "HelpBody") =>
                "STEP BY STEP:\n" +
                "1. Check that 'Installed Mod / ESP' and 'Patch Output' point to your installed AnimStance folder (auto-detected via MO2/Vortex).\n" +
                "2. Select your MO2/Vortex 'mods' folder (or drag a mod folder) and click 'Scan Folder'.\n" +
                "3. Select one or more rows with Mouse or Shift + Arrow Keys:\n" +
                "   • Space = Check / Uncheck selected rows\n" +
                "   • Delete / Backspace = Remove selected rows from list\n" +
                "   • Enter = Apply checked rows + generate .INI\n" +
                "4. Applied rows turn GREEN and won't show up again on the next scan.\n" +
                "5. Optionally pick a 'Menu Hotkey' (e.g. F9) to open/close the in-game menu directly.\n\n" +
                "WHAT TO AVOID:\n" +
                "• Do NOT rename or duplicate the AnimStance default packs (ERmoveset / AnimatedArmoury); they are already the built-in default.\n" +
                "• Avoid applying RED rows blindly — red indicates an error, incompatibility, or IsWorn condition that may need manual review.\n" +
                "• In-game, if an animation doesn't update immediately after switching, sheathe and draw your weapon once.",

            // Portuguese (BR)
            ("pt-BR", "Subtitle") => "Arraste uma pasta de mod, um pack OAR/DAR ou a pasta 'mods' do MO2/Vortex para cá.",
            ("pt-BR", "Hotkey") => "Atalho Menu:",
            ("pt-BR", "Language") => "Idioma:",
            ("pt-BR", "HelpBtn") => "? Como Usar",
            ("pt-BR", "ExpandList") => "Expandir Lista",
            ("pt-BR", "CollapseList") => "Restaurar Layout",
            ("pt-BR", "SlotsSummary") => "Slots livres: {0} / {1} | Próx. pack: #{2}",
            ("pt-BR", "SourceLabel") => "Pasta Mods / Mod Alvo:",
            ("pt-BR", "BrowseFolder") => "Pasta...",
            ("pt-BR", "BrowseFile") => "Arquivo...",
            ("pt-BR", "OutputLabel") => "Saída Patch (Mod Instalado):",
            ("pt-BR", "BrowseOutput") => "Escolher Saída...",
            ("pt-BR", "BaseModLabel") => "Mod Instalado / ESP:",
            ("pt-BR", "RefreshSlots") => "Atualizar Slots",
            ("pt-BR", "DetectedHeader") => "Packs / Conjuntos de Combate  (Espaço: Marcar | Del/Backspace: Remover | Enter: Aplicar)",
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
            ("pt-BR", "ModAutoDetected") => "Detectado ({0}): mod instalado em '{1}'.",
            ("pt-BR", "ModNotFoundWarn") => "AVISO: Pasta do mod AnimStance não encontrada ou não instalada! Selecione 'Mod Instalado / ESP' manualmente.",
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
            ("pt-BR", "NoneSelectedApply") => "Nenhum item marcado para aplicar. Use Espaço ou clique na caixa de seleção.",
            ("pt-BR", "MissingOutputDir") => "Indique a pasta de saída (a pasta onde o AnimStance está instalado).",
            ("pt-BR", "ApplyFailedFile") => "Falha em {0}: {1}",
            ("pt-BR", "WarningTitle") => "Atenção",
            ("pt-BR", "ErrorTitle") => "Erro",
            ("pt-BR", "ApplyDoneStatus") => "Concluído: {0} conjunto(s) gravado(s) em '{1}'.",
            ("pt-BR", "ApplyDoneMsg") => "Aplicados {0} conjunto(s) diretamente em:\n{1}\n\nNa próxima análise, os packs aplicados não aparecerão mais.",
            ("pt-BR", "ApplyErrorMsg") => "Erro durante a aplicação:\n{0}",
            ("pt-BR", "StatusReady") => "Pronto",
            ("pt-BR", "StatusApplied") => "Aplicado!",
            ("pt-BR", "StatusPatched") => "Já patcheado (0x{0:X})",
            ("pt-BR", "StatusSpecific") => "Atenção: Arma específica (IsWorn)",
            ("pt-BR", "StatusAttention") => "Atenção: {0}",
            ("pt-BR", "RefusedPrefix") => "RECUSADO / EDIÇÃO MANUAL NECESSÁRIA: {0}",
            ("pt-BR", "GroupedNote") => "; [Pack agrupado: {0} variantes/direcionais receberão este mesmo slot]\n",
            ("pt-BR", "AttentionHeader") => "; [ATENÇÃO: {0}]\n",
            ("pt-BR", "DlgSelectFolder") => "Selecionar pasta do mod ou pasta 'mods' do MO2/Vortex",
            ("pt-BR", "DlgSelectFile") => "Selecionar config.json, user.json ou _conditions.txt",
            ("pt-BR", "DlgSelectOutput") => "Selecionar pasta de saída (mod AnimStance instalado)",
            ("pt-BR", "HelpTitle") => "Como Usar — AnimStance Patcher",
            ("pt-BR", "HelpBody") =>
                "PASSO A PASSO:\n" +
                "1. Confira se 'Mod Instalado / ESP' e 'Saída Patch' apontam para a pasta onde o AnimStance está instalado (detectado via MO2/Vortex).\n" +
                "2. Selecione sua pasta 'mods' do MO2/Vortex (ou arraste um mod) e clique em 'Analisar Pasta'.\n" +
                "3. Selecione linhas com o Mouse ou Shift + Setas:\n" +
                "   • Espaço = Marcar / Desmarcar itens selecionados\n" +
                "   • Delete / Backspace = Remover da lista\n" +
                "   • Enter = Aplicar os marcados + gerar .INI\n" +
                "4. Após aplicar, as linhas ficam VERDES e não aparecerão novamente na próxima abertura.\n" +
                "5. Se quiser, escolha um 'Atalho Menu' (ex.: F9) para abrir/fechar o menu direto no jogo.\n\n" +
                "O QUE EVITAR:\n" +
                "• NÃO duplique os packs padrão do AnimStance (ERmoveset / AnimatedArmoury); eles já vêm integrados como padrão.\n" +
                "• Evite aplicar itens em VERMELHO sem revisar — vermelho indica erro, incompatibilidade ou condição IsWorn que exige atenção manual.\n" +
                "• No jogo, se a animação não mudar na hora após trocar, guarde e saque a arma novamente.",

            // Spanish
            ("es", "Subtitle") => "Arrastra una carpeta de mod, un pack OAR/DAR o la carpeta 'mods' de MO2/Vortex aquí.",
            ("es", "Hotkey") => "Atajo Menú:",
            ("es", "Language") => "Idioma:",
            ("es", "HelpBtn") => "? Cómo Usar",
            ("es", "ExpandList") => "Expandir Lista",
            ("es", "CollapseList") => "Restaurar Diseño",
            ("es", "SlotsSummary") => "Ranuras libres: {0} / {1} | Próx. pack: #{2}",
            ("es", "SourceLabel") => "Carpeta Mods / Mod Objetivo:",
            ("es", "BrowseFolder") => "Carpeta...",
            ("es", "BrowseFile") => "Archivo...",
            ("es", "OutputLabel") => "Salida Patch (Mod Instalado):",
            ("es", "BrowseOutput") => "Elegir Salida...",
            ("es", "BaseModLabel") => "Mod Instalado / ESP:",
            ("es", "RefreshSlots") => "Actualizar Ranuras",
            ("es", "DetectedHeader") => "Packs / Conjuntos de Combate  (Espacio: Marcar | Supr/Retroceso: Quitar | Enter: Aplicar)",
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
            ("es", "ModAutoDetected") => "Detectado ({0}): mod instalado en '{1}'.",
            ("es", "ModNotFoundWarn") => "AVISO: ¡No se encontró la carpeta de AnimStance o no está instalado! Selecciona 'Mod Instalado / ESP' manualmente.",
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
            ("es", "NoneSelectedApply") => "Ningún elemento marcado para aplicar. Usa Espacio o haz clic en la casilla.",
            ("es", "MissingOutputDir") => "Indica la carpeta de salida (donde está instalado AnimStance).",
            ("es", "ApplyFailedFile") => "Error en {0}: {1}",
            ("es", "WarningTitle") => "Atención",
            ("es", "ErrorTitle") => "Error",
            ("es", "ApplyDoneStatus") => "Completado: {0} conjunto(s) guardado(s) en '{1}'.",
            ("es", "ApplyDoneMsg") => "Se aplicaron {0} conjunto(s) directamente en:\n{1}\n\nEn el próximo análisis no volverán a aparecer.",
            ("es", "ApplyErrorMsg") => "Error al aplicar:\n{0}",
            ("es", "StatusReady") => "Listo",
            ("es", "StatusApplied") => "¡Aplicado!",
            ("es", "StatusPatched") => "Ya parcheado (0x{0:X})",
            ("es", "StatusSpecific") => "Atención: Arma específica (IsWorn)",
            ("es", "StatusAttention") => "Atención: {0}",
            ("es", "RefusedPrefix") => "RECHAZADO / EDICIÓN MANUAL NECESARIA: {0}",
            ("es", "GroupedNote") => "; [Pack agrupado: {0} variantes/direccionales compartirán esta ranura]\n",
            ("es", "AttentionHeader") => "; [ATENCIÓN: {0}]\n",
            ("es", "DlgSelectFolder") => "Seleccionar carpeta del mod o carpeta 'mods' de MO2/Vortex",
            ("es", "DlgSelectFile") => "Seleccionar config.json, user.json o _conditions.txt",
            ("es", "DlgSelectOutput") => "Seleccionar carpeta de salida (mod AnimStance instalado)",
            ("es", "HelpTitle") => "Cómo Usar — AnimStance Patcher",
            ("es", "HelpBody") =>
                "PASO A PASO:\n" +
                "1. Verifica que 'Mod Instalado / ESP' y 'Salida Patch' apunten a tu carpeta instalada de AnimStance (detectada vía MO2/Vortex).\n" +
                "2. Selecciona tu carpeta 'mods' de MO2/Vortex (o arrastra un mod) y pulsa 'Analizar Carpeta'.\n" +
                "3. Selecciona filas con el Ratón o Shift + Flechas:\n" +
                "   • Espacio = Marcar / Desmarcar filas seleccionadas\n" +
                "   • Supr / Retroceso = Eliminar de la lista\n" +
                "   • Enter = Aplicar las marcadas + generar .INI\n" +
                "4. Las filas aplicadas se vuelven VERDES y no aparecerán en el próximo análisis.\n" +
                "5. Si deseas, elige un 'Atajo Menú' (ej. F9) para abrir/cerrar el menú directo en el juego.\n\n" +
                "QUÉ EVITAR:\n" +
                "• NO dupliques los packs por defecto de AnimStance (ERmoveset / AnimatedArmoury); ya vienen integrados.\n" +
                "• Evita aplicar filas en ROJO sin revisar — rojo indica error, incompatibilidad o condición IsWorn.\n" +
                "• En el juego, si la animación no cambia de inmediato, guarda y vuelve a desenfundar el arma.",

            _ => key
        };

        return args.Length > 0 ? string.Format(raw, args) : raw;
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
        QuickHotkeyLabel.Text = T("QuickHotkey");
        LanguageLabel.Text = T("Language");
        HelpBtn.Content = T("HelpBtn");
        ExpandListBtn.Content = _isListExpanded ? T("CollapseList") : T("ExpandList");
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
                "applied" => T("StatusApplied"),
                "patched" => T("StatusPatched", item.ExistingEffectId ?? 0),
                "specific" => T("StatusSpecific"),
                "attention" => T("StatusAttention", item.AttentionReason),
                _ => T("StatusReady")
            };
        }

        if (_allCandidates.Count == 0 && (_detectedEnv == null || _detectedEnv.IsInstalled))
            SetStatus(T("Ready"), false);
        else if (CandidatesGrid.SelectedItem is PatchCandidateItem sel)
            UpdatePreviewsForItem(sel);
    }

    private void HelpBtn_Click(object sender, RoutedEventArgs e)
    {
        var win = new Window
        {
            Title = T("HelpTitle"),
            Owner = this,
            Width = 640,
            Height = 460,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = new SolidColorBrush(Color.FromRgb(0x07, 0x0A, 0x10)),
            Foreground = WhiteBrush,
            ResizeMode = ResizeMode.CanResize
        };

        var root = new Grid { Margin = new Thickness(16) };
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var tb = new TextBox
        {
            Text = T("HelpBody"),
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = new SolidColorBrush(Color.FromRgb(0x0D, 0x13, 0x20)),
            Foreground = WhiteBrush,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB)),
            FontSize = 13.5,
            Padding = new Thickness(12)
        };
        Grid.SetRow(tb, 0);
        root.Children.Add(tb);

        var okBtn = new Button
        {
            Content = "OK",
            Width = 100,
            Margin = new Thickness(0, 12, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
            Background = new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB)),
            Foreground = WhiteBrush,
            Padding = new Thickness(12, 6, 12, 6)
        };
        okBtn.Click += (_, _) => win.Close();
        Grid.SetRow(okBtn, 1);
        root.Children.Add(okBtn);

        win.Content = root;
        win.ShowDialog();
    }

    private static bool IsTwoHandCategory(string catId) =>
        catId is "TwoHandSword" or "TwoHandAxe" or "TwoHandWarhammer" or "AAPike" or "AAHalberd" or "AAQtrStaff";

    private static bool IsOneHandCategory(string catId) =>
        catId is "OneHandSword" or "DualSword" or "SwordShield" or "SwordMagic"
              or "Dagger" or "DualDagger" or "DaggerShield" or "DaggerMagic"
              or "OneHandAxe" or "DualAxe" or "AxeShield" or "AxeMagic"
              or "OneHandMace" or "DualMace" or "MaceShield" or "MaceMagic"
              or "AARapier" or "AADualRapier" or "AAClaw";

    private void InitManualClasses()
    {
        _manualClasses.Clear();
        foreach (string catId in WeaponTables.CategoryOrder)
        {
            string lbl = WeaponTables.CategoryLabels.TryGetValue(catId, out var l) ? l : catId;
            bool is2h = IsTwoHandCategory(catId);
            bool is1h = IsOneHandCategory(catId);
            string tag = is2h ? "2H" : (is1h ? "1H" : (catId is "Bow" or "Crossbow" ? "Ranged" : "Other"));
            _manualClasses.Add(new WeaponClassDropItem
            {
                CategoryId = catId,
                Label = lbl,
                HandTag = tag,
                IsTwoHand = is2h,
                IsOneHand = is1h
            });
        }
    }

    private void RefreshManualClassCounts()
    {
        foreach (var cls in _manualClasses)
        {
            cls.AssignedCount = _allCandidates.Count(c => c.Selected &&
                string.Equals(c.CategoryId, cls.CategoryId, StringComparison.OrdinalIgnoreCase));
        }
    }

    private void ManualModeBtn_Click(object sender, RoutedEventArgs e)
    {
        _isManualMode = !_isManualMode;
        if (_isManualMode)
        {
            CandidatesGrid.Visibility = Visibility.Collapsed;
            ManualPanel.Visibility = Visibility.Visible;
            ManualModeBtn.Content = _lang == "pt-BR" ? "Modo Automático" : (_lang == "es" ? "Modo Automático" : "Auto Mode");
            ManualModeBtn.Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x3A, 0x8A));
            foreach (var c in _allCandidates)
            {
                if (c.Selected || c.AlreadyPatched || c.AppliedJustNow)
                    c.ManualBadge = $"→ {c.CombinationLabel}";
            }
            RefreshManualClassCounts();
            ManualClassesList_SelectionChanged(ManualClassesList, null!);
        }
        else
        {
            ManualPanel.Visibility = Visibility.Collapsed;
            CandidatesGrid.Visibility = Visibility.Visible;
            ManualModeBtn.Content = _lang == "pt-BR" ? "Modo Manual (Arrastar)" : (_lang == "es" ? "Modo Manual (Arrastrar)" : "Manual Mode (Drag)");
            ManualModeBtn.Background = new SolidColorBrush(Color.FromRgb(0x0F, 0x1B, 0x33));
        }
    }

    private void ManualPacksList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ManualPacksList.SelectedItem is PatchCandidateItem item)
        {
            EditMenuNameBox.Text = item.MenuName;
            UpdatePreviewsForItem(item);
        }
    }

    private void ManualPacksList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStartPt = e.GetPosition(null);
    }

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
            _dragBadgePopup = new System.Windows.Controls.Primitives.Popup
            {
                AllowsTransparency = true,
                IsHitTestVisible = false,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Absolute,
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

        ShowDragBadge(selected.Count);
        GiveFeedbackEventHandler fb = (_, args) =>
        {
            var pt = System.Windows.Input.Mouse.GetPosition(this);
            MoveDragBadge(PointToScreen(pt));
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

    private void ManualClass_DragOver(object sender, DragEventArgs e)
    {
        bool ok = e.Data.GetDataPresent("AnimStancePackList") || e.Data.GetDataPresent(typeof(PatchCandidateItem));
        e.Effects = ok ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void ManualClassesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        string? selCat = (ManualClassesList.SelectedItem as WeaponClassDropItem)?.CategoryId;
        foreach (var cand in _allCandidates)
        {
            cand.IsClassHighlighted = !string.IsNullOrEmpty(selCat) &&
                string.Equals(cand.CategoryId, selCat, StringComparison.OrdinalIgnoreCase) &&
                (cand.Selected || cand.AlreadyPatched);
        }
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

    private void AssignPackToClass(PatchCandidateItem item, string targetCat)
    {

        string targetLabel = WeaponTables.CategoryLabels.TryGetValue(targetCat, out var tl) ? tl : targetCat;

        // Block adding the exact same pack to the exact same class twice
        bool dupInSameClass = _allCandidates.Any(c =>
            !ReferenceEquals(c, item) &&
            string.Equals(c.TargetFilePath, item.TargetFilePath, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(c.CategoryId, targetCat, StringComparison.OrdinalIgnoreCase))
            || (item.Selected && string.Equals(item.CategoryId, targetCat, StringComparison.OrdinalIgnoreCase));

        if (dupInSameClass)
        {
            string dupTitle = _lang == "pt-BR" ? "Pack Duplicado" : (_lang == "es" ? "Pack Duplicado" : "Duplicate Pack");
            string dupMsg = _lang == "pt-BR"
                ? $"O pack '{item.MenuName}' já está atribuído à classe '{targetLabel}'.\nNão é permitido adicionar o mesmo pack duas vezes na mesma classe."
                : $"Pack '{item.MenuName}' is already assigned to '{targetLabel}'.\nAdding the same pack twice to the same class is not allowed.";
            MessageBox.Show(this, dupMsg, dupTitle, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // Warn on 1H vs 2H mismatch
        bool src2h = IsTwoHandCategory(item.CategoryId);
        bool src1h = IsOneHandCategory(item.CategoryId);
        bool dst2h = IsTwoHandCategory(targetCat);
        bool dst1h = IsOneHandCategory(targetCat);
        if ((src2h && dst1h) || (src1h && dst2h))
        {
            string warnTitle = _lang == "pt-BR" ? "Aviso de Classe Incompatível" : (_lang == "es" ? "Aviso de Clase Incompatible" : "Class Mismatch Warning");
            string warnMsg = _lang == "pt-BR"
                ? $"Você está tentando atribuir uma animação '{item.CombinationLabel}' ({(src2h ? "2H" : "1H")}) para a classe '{targetLabel}' ({(dst2h ? "2H" : "1H")}).\n\nDeseja continuar mesmo assim?"
                : $"You are assigning a '{item.CombinationLabel}' ({(src2h ? "2H" : "1H")}) animation to '{targetLabel}' ({(dst2h ? "2H" : "1H")}).\n\nDo you want to continue anyway?";
            if (MessageBox.Show(this, warnMsg, warnTitle, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
        }

        // If already assigned to another class, offer Duplicate (keep both) vs Move
        bool duplicate = false;
        if (item.Selected && !string.Equals(item.CategoryId, targetCat, StringComparison.OrdinalIgnoreCase))
        {
            string qTitle = _lang == "pt-BR" ? "Duplicar ou Mover Pack?" : (_lang == "es" ? "¿Duplicar o Mover?" : "Duplicate or Move Pack?");
            string qMsg = _lang == "pt-BR"
                ? $"O pack '{item.MenuName}' já está atribuído a '{item.CombinationLabel}'.\n\nSim = DUPLICAR para '{targetLabel}' (manter em ambas as classes)\nNão = MOVER para '{targetLabel}'\nCancelar = Abortar"
                : $"Pack '{item.MenuName}' is already assigned to '{item.CombinationLabel}'.\n\nYes = DUPLICATE to '{targetLabel}' (keep both classes)\nNo = MOVE to '{targetLabel}'\nCancel = Abort";
            var res = MessageBox.Show(this, qMsg, qTitle, MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (res == MessageBoxResult.Cancel) return;
            duplicate = (res == MessageBoxResult.Yes);
        }

        if (duplicate)
        {
            var copy = new PatchCandidateItem
            {
                Selected = true,
                ModName = item.ModName,
                ModRoot = item.ModRoot,
                BaseDir = item.BaseDir,
                Kind = item.Kind,
                TargetFilePath = item.TargetFilePath,
                AllTargetFilePaths = item.AllTargetFilePaths,
                RelativeTarget = item.RelativeTarget,
                CategoryId = targetCat,
                CombinationLabel = targetLabel,
                IsSpecificWeapon = item.IsSpecificWeapon,
                AlreadyPatched = false,
                NeedsAttention = item.NeedsAttention,
                AttentionReason = item.AttentionReason,
                StatusKey = "ready",
                StatusLabel = _lang == "pt-BR" ? $"Duplicado: {targetLabel}" : $"Duplicated: {targetLabel}",
                ManualBadge = $"→ {targetLabel}",
                MenuName = $"{item.MenuName} ({targetLabel})"
            };
            int idx = _allCandidates.IndexOf(item);
            if (idx >= 0 && idx + 1 <= _allCandidates.Count) _allCandidates.Insert(idx + 1, copy);
            else _allCandidates.Add(copy);
            SetStatus(_lang == "pt-BR" ? $"Pack duplicado para {targetLabel}." : $"Pack duplicated to {targetLabel}.", false);
        }
        else
        {
            item.CategoryId = targetCat;
            item.CombinationLabel = targetLabel;
            item.Selected = true;
            item.ManualBadge = $"→ {targetLabel}";
            item.StatusLabel = _lang == "pt-BR" ? $"Atribuído: {targetLabel}" : $"Assigned: {targetLabel}";
            SetStatus(_lang == "pt-BR" ? $"'{item.MenuName}' atribuído para {targetLabel}. Clique em Aplicar quando terminar."
                : $"'{item.MenuName}' assigned to {targetLabel}. Click Apply when done.", false);
        }

        RefreshManualClassCounts();
        ManualClassesList_SelectionChanged(ManualClassesList, null!);
        UpdatePreviewsForItem(item);
    }

    private void ManageAddedBtn_Click(object sender, RoutedEventArgs e)
    {
        RefreshRegistryState();
        var win = new Window
        {
            Title = _lang == "pt-BR" ? "Packs Já Adicionados — Editar ou Remover"
                : (_lang == "es" ? "Packs Ya Añadidos — Editar o Quitar"
                : "Already Added Packs — Edit or Remove"),
            Owner = this,
            Width = 760,
            Height = 480,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = new SolidColorBrush(Color.FromRgb(0x07, 0x0A, 0x10)),
            Foreground = WhiteBrush,
            Resources = this.Resources,
            ResizeMode = ResizeMode.CanResize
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
            SelectionMode = DataGridSelectionMode.Single,
            Background = new SolidColorBrush(Color.FromRgb(0x0A, 0x0E, 0x17)),
            RowBackground = new SolidColorBrush(Color.FromRgb(0x0A, 0x0F, 0x1A)),
            AlternatingRowBackground = new SolidColorBrush(Color.FromRgb(0x0E, 0x16, 0x26)),
            Foreground = WhiteBrush,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x1E, 0x3A, 0x8A)),
            BorderThickness = new Thickness(1),
            AlternationCount = 2,
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
            HorizontalGridLinesBrush = new SolidColorBrush(Color.FromRgb(0x17, 0x25, 0x42)),
            HeadersVisibility = DataGridHeadersVisibility.Column
        };
        dg.Columns.Add(new DataGridTextColumn { Header = "Slot", Binding = new System.Windows.Data.Binding("Slot"), Width = 54 });
        dg.Columns.Add(new DataGridTextColumn { Header = _lang == "pt-BR" ? "Nome" : "Name", Binding = new System.Windows.Data.Binding("StyleName"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        dg.Columns.Add(new DataGridTextColumn { Header = _lang == "pt-BR" ? "Classe" : "Class", Binding = new System.Windows.Data.Binding("CategoryId"), Width = 140 });
        dg.Columns.Add(new DataGridTextColumn { Header = _lang == "pt-BR" ? "Arquivo" : "File", Binding = new System.Windows.Data.Binding("SourceFile"), Width = 190 });
        Grid.SetRow(dg, 0);
        root.Children.Add(dg);

        var bar = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var nameBox = new TextBox
        {
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(Color.FromRgb(0x0A, 0x0E, 0x17)),
            Foreground = WhiteBrush,
            CaretBrush = new SolidColorBrush(Color.FromRgb(0x60, 0xA5, 0xFA)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x1E, 0x3A, 0x8A)),
            Padding = new Thickness(8, 5, 8, 5)
        };
        var catBox = new ComboBox
        {
            Margin = new Thickness(0, 0, 8, 0),
            Background = new SolidColorBrush(Color.FromRgb(0x0F, 0x1B, 0x33)),
            Foreground = new SolidColorBrush(Color.FromRgb(0x0F, 0x17, 0x2A)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB)),
            VerticalAlignment = VerticalAlignment.Center
        };
        foreach (string cid in WeaponTables.CategoryOrder)
            catBox.Items.Add(cid);
        if (catBox.Items.Count > 0) catBox.SelectedIndex = 0;

        dg.SelectionChanged += (_, _) =>
        {
            if (dg.SelectedItem is RegisteredStyle rs)
            {
                nameBox.Text = rs.StyleName;
                catBox.SelectedItem = rs.CategoryId;
            }
        };

        var saveBtn = new Button
        {
            Content = _lang == "pt-BR" ? "Alterar Classe / Nome" : (_lang == "es" ? "Cambiar Clase / Nombre" : "Save Class / Name"),
            Margin = new Thickness(0, 0, 6, 0),
            Padding = new Thickness(12, 6, 12, 6),
            Background = new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB))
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
                SetStatus(_lang == "pt-BR" ? $"Atualizado: '{newName}' -> {newCat}." : $"Updated: '{newName}' -> {newCat}.", false);
            }
        };

        var delBtn = new Button
        {
            Content = _lang == "pt-BR" ? "Remover" : (_lang == "es" ? "Quitar" : "Remove"),
            Padding = new Thickness(12, 6, 12, 6),
            Background = new SolidColorBrush(Color.FromRgb(0x7F, 0x1D, 0x1D)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44))
        };
        delBtn.Click += (_, _) =>
        {
            if (dg.SelectedItem is not RegisteredStyle rs) return;
            string confirm = _lang == "pt-BR"
                ? $"Remover o pack '{rs.StyleName}' ({rs.SourceFile}) do menu KHA-OS?\nO slot {rs.Slot} será liberado."
                : $"Remove pack '{rs.StyleName}' ({rs.SourceFile}) from the KHA-OS menu?\nSlot {rs.Slot} will be freed.";
            if (MessageBox.Show(win, confirm, T("WarningTitle"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
            StanceRegistry.RemoveFragment(rs);
            RefreshRegistryState();
            list.Clear();
            foreach (var s in _registry.Styles) list.Add(s);
            SetStatus(_lang == "pt-BR" ? $"Removido: '{rs.StyleName}'." : $"Removed: '{rs.StyleName}'.", false);
        };

        Grid.SetColumn(nameBox, 0);
        Grid.SetColumn(catBox, 1);
        Grid.SetColumn(saveBtn, 2);
        Grid.SetColumn(delBtn, 3);
        bar.Children.Add(nameBox);
        bar.Children.Add(catBox);
        bar.Children.Add(saveBtn);
        bar.Children.Add(delBtn);

        Grid.SetRow(bar, 1);
        root.Children.Add(bar);

        win.Content = root;
        win.ShowDialog();
    }

    private void ToggleFoldersBtn_Click(object sender, RoutedEventArgs e)
    {
        _foldersCollapsed = !_foldersCollapsed;
        FoldersPanel.Visibility = _foldersCollapsed ? Visibility.Collapsed : Visibility.Visible;
        ToggleFoldersBtn.Content = _foldersCollapsed
            ? (_lang == "pt-BR" ? "Mostrar Pastas" : "Show Folders")
            : (_lang == "pt-BR" ? "Ocultar Pastas" : "Hide Folders");
    }

    private void ManualSortBtn_Click(object sender, RoutedEventArgs e)
    {
        _manualSortByClass = !_manualSortByClass;
        ManualSortBtn.Content = _manualSortByClass
            ? (_lang == "pt-BR" ? "Ordem: Classe" : "Sort: Class")
            : (_lang == "pt-BR" ? "Ordem: Nome" : "Sort: Name");
        var sorted = _manualSortByClass
            ? _allCandidates.OrderBy(c => WeaponTables.CategoryIndex(c.CategoryId)).ThenBy(c => c.MenuName, StringComparer.OrdinalIgnoreCase).ToList()
            : _allCandidates.OrderBy(c => c.MenuName, StringComparer.OrdinalIgnoreCase).ToList();
        _allCandidates.Clear();
        foreach (var c in sorted) _allCandidates.Add(c);
    }

    private void MergePacksBtn_Click(object sender, RoutedEventArgs e)
    {
        var selected = _isManualMode
            ? ManualPacksList.SelectedItems.Cast<PatchCandidateItem>().ToList()
            : CandidatesGrid.SelectedItems.Cast<PatchCandidateItem>().ToList();
        if (selected.Count < 2)
            selected = _allCandidates.Where(c => c.Selected).ToList();

        if (selected.Count < 2)
        {
            MessageBox.Show(this,
                _lang == "pt-BR"
                    ? "Selecione pelo menos 2 packs para unir no mesmo slot."
                    : "Select at least 2 packs to merge into a single slot.",
                "AnimStance Patcher", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var primary = selected[0];
        var mergedPaths = selected
            .SelectMany(i => i.AllTargetFilePaths.Count > 0 ? i.AllTargetFilePaths : new[] { i.TargetFilePath })
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var mergedItem = new PatchCandidateItem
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
            AlreadyPatched = selected.All(i => i.AlreadyPatched),
            ExistingEffectId = primary.ExistingEffectId,
            NeedsAttention = selected.Any(i => i.NeedsAttention),
            AttentionReason = string.Join("; ", selected.Select(i => i.AttentionReason).Where(s => !string.IsNullOrEmpty(s)).Distinct()),
            StatusKey = "ready",
            StatusLabel = _lang == "pt-BR" ? $"Unido ({selected.Count} packs)" : $"Merged ({selected.Count} packs)",
            ManualBadge = $"[{selected.Count}→] {primary.CombinationLabel}",
            MenuName = primary.MenuName
        };

        int insertAt = _allCandidates.IndexOf(primary);
        foreach (var s in selected) _allCandidates.Remove(s);
        if (insertAt >= 0 && insertAt <= _allCandidates.Count) _allCandidates.Insert(insertAt, mergedItem);
        else _allCandidates.Add(mergedItem);

        RefreshManualClassCounts();
        SetStatus(_lang == "pt-BR"
            ? $"{selected.Count} packs unidos em '{mergedItem.MenuName}' ({mergedPaths.Count} ficheiros)."
            : $"Merged {selected.Count} packs into '{mergedItem.MenuName}' ({mergedPaths.Count} files).", false);
    }

    private static string FormatInputCode(int code)
    {
        if (code <= 0) return "None";
        if (code >= 0x1000) return $"Pad 0x{code - 0x1000:X}";
        if (code >= 256) return $"Mouse {code - 256}";
        return $"DIK {code}";
    }

    private void UpdateQuickKeyButtons()
    {
        if (QuickKeyCaptureBtn != null)
            QuickKeyCaptureBtn.Content = _capturingQuickMain ? "Press..." : FormatInputCode(_quickHotkeyCode);
        if (QuickModCaptureBtn != null)
            QuickModCaptureBtn.Content = _capturingQuickMod ? "Press..." : ($"Mod: {FormatInputCode(_quickHotkeyModCode)}");
        if (QuickHoldToggleBtn != null)
            QuickHoldToggleBtn.Content = _quickHotkeyHold != 0 ? "Hold 2s" : "Tap";
    }

    private void QuickKeyCaptureBtn_Click(object sender, RoutedEventArgs e)
    {
        _capturingQuickMod = false;
        _capturingQuickMain = !_capturingQuickMain;
        UpdateQuickKeyButtons();
        SetStatus(_capturingQuickMain ? (_lang == "pt-BR" ? "Pressione qualquer tecla ou botão do rato (Esc cancela)..." : "Press any key or mouse button (Esc cancels)...") : T("Ready"), false);
    }

    private void QuickModCaptureBtn_Click(object sender, RoutedEventArgs e)
    {
        _capturingQuickMain = false;
        _capturingQuickMod = !_capturingQuickMod;
        UpdateQuickKeyButtons();
        SetStatus(_capturingQuickMod ? (_lang == "pt-BR" ? "Pressione tecla/botão modificador (Esc limpa)..." : "Press modifier key/button (Esc clears)...") : T("Ready"), false);
    }

    private void QuickHoldToggleBtn_Click(object sender, RoutedEventArgs e)
    {
        _quickHotkeyHold = _quickHotkeyHold != 0 ? 0 : 1;
        WriteIniIntSetting("QuickHotkeyHold", _quickHotkeyHold);
        UpdateQuickKeyButtons();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (_capturingQuickMain || _capturingQuickMod)
        {
            e.Handled = true;
            if (e.Key == Key.Escape)
            {
                if (_capturingQuickMod) { _quickHotkeyModCode = 0; WriteIniIntSetting("QuickHotkeyMod", 0); }
                _capturingQuickMain = false;
                _capturingQuickMod = false;
                UpdateQuickKeyButtons();
                return;
            }
            int vk = KeyInterop.VirtualKeyFromKey(e.Key == Key.System ? e.SystemKey : e.Key);
            int dik = (int)MapVirtualKeyNative((uint)vk, 0);
            if (dik > 0)
            {
                if (_capturingQuickMod) { _quickHotkeyModCode = dik; WriteIniIntSetting("QuickHotkeyMod", dik); _capturingQuickMod = false; }
                else { _quickHotkeyCode = dik; WriteIniIntSetting("QuickHotkey", dik); _capturingQuickMain = false; }
                UpdateQuickKeyButtons();
            }
            return;
        }
        base.OnPreviewKeyDown(e);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "MapVirtualKeyW")]
    private static extern uint MapVirtualKeyNative(uint uCode, uint uMapType);

    private void ExpandListBtn_Click(object sender, RoutedEventArgs e)
    {
        _isListExpanded = !_isListExpanded;
        if (_isListExpanded)
        {
            FoldersPanel.Visibility = Visibility.Collapsed;
            PreviewPanel.Visibility = Visibility.Collapsed;
            PreviewRow.Height = new GridLength(0);
            ExpandListBtn.Content = T("CollapseList");
        }
        else
        {
            FoldersPanel.Visibility = Visibility.Visible;
            PreviewPanel.Visibility = Visibility.Visible;
            PreviewRow.Height = new GridLength(185);
            ExpandListBtn.Content = T("ExpandList");
        }
    }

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
            int qhk = 62;
            int qmod = 0;
            int qhold = 0;
            string? ini = FindAnimStanceIniForRead();
            if (ini != null)
            {
                foreach (string rawLine in File.ReadAllLines(ini, Encoding.UTF8))
                {
                    string line = rawLine.Trim();
                    if (line.StartsWith("Hotkey=", StringComparison.OrdinalIgnoreCase) &&
                        int.TryParse(line["Hotkey=".Length..].Trim(), out int val))
                        hk = val;
                    else if (line.StartsWith("QuickHotkey=", StringComparison.OrdinalIgnoreCase) &&
                             int.TryParse(line["QuickHotkey=".Length..].Trim(), out int qval))
                        qhk = qval;
                    else if (line.StartsWith("QuickHotkeyMod=", StringComparison.OrdinalIgnoreCase) &&
                             int.TryParse(line["QuickHotkeyMod=".Length..].Trim(), out int mval))
                        qmod = mval;
                    else if (line.StartsWith("QuickHotkeyHold=", StringComparison.OrdinalIgnoreCase) &&
                             int.TryParse(line["QuickHotkeyHold=".Length..].Trim(), out int hval))
                        qhold = hval;
                }
            }
            SelectComboTag(HotkeyCombo, hk, 0);
            _quickHotkeyCode = qhk;
            _quickHotkeyModCode = qmod;
            _quickHotkeyHold = qhold;
            UpdateQuickKeyButtons();
        }
        finally { _loadingHotkey = false; }
    }

    private static void SelectComboTag(ComboBox combo, int value, int fallbackIndex)
    {
        foreach (var obj in combo.Items)
        {
            if (obj is ComboBoxItem cbi && cbi.Tag is string tag && int.TryParse(tag, out int tval) && tval == value)
            {
                combo.SelectedItem = cbi;
                return;
            }
        }
        combo.SelectedIndex = fallbackIndex;
    }



    private void WriteIniIntSetting(string key, int val)
    {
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
                File.WriteAllText(iniPath,
                    $"; AnimStance LE - base configuration\n[General]\nPlugin={_registry.PluginName}\nHotkey=0\nQuickHotkey=62\nQuickMode=0\n{key}={val}\n",
                    new UTF8Encoding(false));
            }
            SetStatus(T("HotkeySaved", val), false);
        }
        catch { }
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
        bool installed = ModManagerLocator.IsAnimStanceModDir(BaseModDirBox.Text.Trim(), _registry.PluginName);
        BaseModDirBox.BorderBrush = installed ? BlueBorderBrush : RedAlertBrush;
        if (!installed)
            SetStatus(T("ModNotFoundWarn"), true);
        else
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
        if (ActiveModsOnlyCheckBox?.IsChecked == true && _detectedEnv != null && _detectedEnv.EnabledModNames.Count > 0)
        {
            var activeSet = new HashSet<string>(_detectedEnv.EnabledModNames, StringComparer.OrdinalIgnoreCase);
            var filtered = modRoots.Where(r =>
            {
                string folderName = Path.GetFileName(r.TrimEnd('/', '\\'));
                return activeSet.Contains(folderName);
            }).ToList();
            // Only apply filter if targetPath is the mods root itself (don't hide a single folder dragged directly)
            if (filtered.Count > 0 || modRoots.Count > 1)
                modRoots = filtered;
        }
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

            // 1) DAR _CustomConditions subfolders
            string? darCustom = FindSubDirCaseInsensitive(animsDir, "DynamicAnimationReplacer", "_CustomConditions");
            if (darCustom != null)
            {
                var classifiedDarSubs = new List<(string FilePath, string SubFolderName, CombatClassification Cls, uint ExistingEff, string Raw)>();
                var specialAbilitySubs = new List<(string FilePath, string SubFolderName, uint ExistingEff, string Raw)>();
                foreach (string condFile in Directory.GetFiles(darCustom, "_conditions.txt", SearchOption.AllDirectories)
                             .OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
                {
                    string folder = Path.GetDirectoryName(condFile) ?? string.Empty;
                    var hkxFiles = Directory.Exists(folder)
                        ? Directory.GetFiles(folder, "*.hkx").Select(Path.GetFileName).Where(n => n != null).Cast<string>().ToList()
                        : new List<string>();

                    var (raw, _) = ReadFileWithBom(condFile);
                    string subFolderName = Path.GetFileName(folder);
                    if (ModAnalyzer.IsDarSpecialAbility(raw))
                    {
                        specialAbilitySubs.Add((condFile, subFolderName, TextPatcher.DarFindSelector(raw, _registry.PluginName), raw));
                        continue;
                    }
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
                if (specialAbilitySubs.Count > 0 && classifiedDarSubs.Count > 0)
                {
                    var hostCls = classifiedDarSubs[0].Cls;
                    foreach (var sa in specialAbilitySubs)
                        classifiedDarSubs.Add((sa.FilePath, sa.SubFolderName, hostCls, sa.ExistingEff, sa.Raw));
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
                        Selected = false, // Nothing comes pre-selected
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

            // 2) OAR packs
            string? oarDir = FindSubDirCaseInsensitive(animsDir, "OpenAnimationReplacer");
            if (oarDir != null)
            {
                foreach (string packFolder in Directory.GetDirectories(oarDir).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
                {
                    string packFolderName = Path.GetFileName(packFolder);
                    string oarDisplayPackName = ReadOarPackDisplayName(packFolder, packFolderName);

                    var subJsonFiles = new List<string>();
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
                            Selected = false, // Nothing comes pre-selected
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

    private void CandidatesGrid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_isEditingCell) return;

        if (e.Key == Key.Space)
        {
            var highlighted = CandidatesGrid.SelectedItems.Cast<PatchCandidateItem>().ToList();
            if (highlighted.Count > 0)
            {
                bool targetState = !highlighted.All(i => i.Selected);
                foreach (var it in highlighted)
                    it.Selected = targetState;
            }
            e.Handled = true;
        }
        else if (e.Key == Key.Delete || e.Key == Key.Back)
        {
            RemoveSelectedItems_Click(sender, e);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            ApplySelected_Click(sender, e);
            e.Handled = true;
        }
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

    private void CandidatesGrid_BeginningEdit(object sender, DataGridBeginningEditEventArgs e)
    {
        _isEditingCell = true;
    }

    private void CandidatesGrid_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
    {
        _isEditingCell = false;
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
        var toRemove = _isManualMode
            ? ManualPacksList.SelectedItems.Cast<PatchCandidateItem>().ToList()
            : CandidatesGrid.SelectedItems.Cast<PatchCandidateItem>().ToList();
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

        PatchPreviewBox.Foreground = (!patched.Ok || item.NeedsAttention) ? RedAlertBrush : (item.AppliedJustNow ? GreenOkBrush : WhiteBrush);
        PatchPreviewBox.Text = headerNote + (patched.Ok ? patched.Text : $"{T("RefusedPrefix", patched.Note)}\n\n{raw}");

        int previewSlot = Math.Max(1, SlotPool.SlotFromEffect(previewEffect));
        uint spellId = SlotPool.SlotSpell(previewSlot);
        string catLabel = WeaponTables.CategoryLabels.TryGetValue(item.CategoryId, out var lbl) ? lbl : item.CategoryId;
        int packNum = _registry.NextPackNumber;

        int catExisting = _registry.Styles.Count(s => string.Equals(s.CategoryId, item.CategoryId, StringComparison.OrdinalIgnoreCase));
        int styleIdx = catExisting + 1;

        FragmentPreviewBox.Text =
            $"; pack{packNum:D3}-{ModAnalyzer.Slug(item.MenuName)}.ini\n" +
            $"[Category.{item.CategoryId}]\n" +
            $"Label={catLabel}\n" +
            $"Style{styleIdx}={packNum}. {item.MenuName}|0x{spellId:X}\n";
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

                item.AppliedJustNow = true;
                item.Selected = false;
                item.StatusKey = "applied";
                item.StatusLabel = T("StatusApplied");

                catCounts[item.CategoryId] = catExistingCount + 1;
                packNumber++;
                appliedCount++;
            }

            RefreshRegistryState();
            SetStatus(T("ApplyDoneStatus", appliedCount, outRoot), false);
            StatusText.Foreground = GreenOkBrush;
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
        return ModManagerLocator.IsAnimStanceModDir(baseDir, pluginName);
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
