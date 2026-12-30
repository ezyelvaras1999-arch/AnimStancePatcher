using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace AnimStance.Gui;

public sealed class OarDarEditorEntry
{
    public string Kind { get; init; } = "OAR"; // "OAR" or "DAR"
    public string ModName { get; init; } = "";
    public string PackName { get; init; } = "";
    public string SubmodName { get; init; } = "";
    public string FolderPath { get; init; } = "";
    public string ConfigPath { get; init; } = ""; // config.json (OAR) or _conditions.txt (DAR)
    public string UserJsonPath { get; init; } = ""; // user.json (OAR)
    public int HkxCount { get; init; }
    public bool HasUserJson => !string.IsNullOrEmpty(UserJsonPath) && File.Exists(UserJsonPath);

    public string DisplayTitle =>
        Kind == "OAR"
            ? $"[OAR] {ModName}  /  {PackName}  /  {SubmodName}" + (HasUserJson ? "  (user.json)" : "")
            : $"[DAR] {(string.IsNullOrEmpty(PackName) || PackName == "DAR" ? ModName : PackName)}  /  {SubmodName}";

    public override string ToString() => DisplayTitle;
}

public static class OarDarScanner
{
    public static List<OarDarEditorEntry> ScanRoot(string rootPath)
    {
        var results = new List<OarDarEditorEntry>();
        if (string.IsNullOrWhiteSpace(rootPath) || !Directory.Exists(rootPath))
            return results;

        rootPath = Path.GetFullPath(rootPath.TrimEnd('\\', '/'));
        string rootName = Path.GetFileName(rootPath);

        if (rootName.Equals("OpenAnimationReplacer", StringComparison.OrdinalIgnoreCase))
        {
            ScanOarFolder(rootPath, ParentName(rootPath), results);
            return results;
        }

        if (rootName.Equals("DynamicAnimationReplacer", StringComparison.OrdinalIgnoreCase))
        {
            string custom = Path.Combine(rootPath, "_CustomConditions");
            if (Directory.Exists(custom))
                ScanDarFolder(custom, ParentName(rootPath), results);
            return results;
        }

        if (HasMeshes(rootPath))
        {
            ScanDataLike(rootPath, rootName, results);
            return results;
        }

        if (HasMeshes(Path.Combine(rootPath, "Data")))
        {
            ScanDataLike(Path.Combine(rootPath, "Data"), rootName, results);
            return results;
        }

        // Otherwise treat as a mods folder containing multiple mod directories
        foreach (string child in SafeDirs(rootPath).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            string childName = Path.GetFileName(child);
            if (HasMeshes(child))
                ScanDataLike(child, childName, results);
            else if (HasMeshes(Path.Combine(child, "Data")))
                ScanDataLike(Path.Combine(child, "Data"), childName, results);
        }

        return results;
    }

    public static List<string> FindOarRootsUnderMeshes(string baseDataDir)
    {
        var found = new List<string>();
        string meshes = Path.Combine(baseDataDir, "meshes");
        if (!Directory.Exists(meshes)) return found;

        var stack = new Stack<string>();
        stack.Push(meshes);
        while (stack.Count > 0)
        {
            string dir = stack.Pop();
            foreach (string sub in SafeDirs(dir))
            {
                string n = Path.GetFileName(sub);
                if (n.Equals("OpenAnimationReplacer", StringComparison.OrdinalIgnoreCase))
                    found.Add(sub);
                else if (n.Equals("DynamicAnimationReplacer", StringComparison.OrdinalIgnoreCase))
                    continue;
                else
                    stack.Push(sub);
            }
        }
        found.Sort(StringComparer.OrdinalIgnoreCase);
        return found;
    }

    public static List<string> FindDarCustomRootsUnderMeshes(string baseDataDir)
    {
        var found = new List<string>();
        string meshes = Path.Combine(baseDataDir, "meshes");
        if (!Directory.Exists(meshes)) return found;

        var stack = new Stack<string>();
        stack.Push(meshes);
        while (stack.Count > 0)
        {
            string dir = stack.Pop();
            foreach (string sub in SafeDirs(dir))
            {
                string n = Path.GetFileName(sub);
                if (n.Equals("DynamicAnimationReplacer", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (string inner in SafeDirs(sub))
                    {
                        if (Path.GetFileName(inner).Equals("_CustomConditions", StringComparison.OrdinalIgnoreCase))
                            found.Add(inner);
                    }
                }
                else if (n.Equals("OpenAnimationReplacer", StringComparison.OrdinalIgnoreCase))
                    continue;
                else
                    stack.Push(sub);
            }
        }
        found.Sort(StringComparer.OrdinalIgnoreCase);
        return found;
    }

    private static void ScanDataLike(string dataDir, string modName, List<OarDarEditorEntry> results)
    {
        foreach (string oarDir in FindOarRootsUnderMeshes(dataDir))
            ScanOarFolder(oarDir, modName, results);
        foreach (string darCustom in FindDarCustomRootsUnderMeshes(dataDir))
            ScanDarFolder(darCustom, modName, results);
    }

    private static void ScanOarFolder(string oarDir, string modName, List<OarDarEditorEntry> results)
    {
        foreach (string packDir in SafeDirs(oarDir).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            string packFolder = Path.GetFileName(packDir);
            string packName = ReadOarName(Path.Combine(packDir, "config.json")) ?? packFolder;

            foreach (string subDir in SafeDirs(packDir).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                string cfgPath = Path.Combine(subDir, "config.json");
                string usrPath = Path.Combine(subDir, "user.json");
                bool hasCfg = File.Exists(cfgPath);
                bool hasUsr = File.Exists(usrPath);
                if (!hasCfg && !hasUsr) continue;

                results.Add(new OarDarEditorEntry
                {
                    Kind = "OAR",
                    ModName = modName,
                    PackName = packName,
                    SubmodName = Path.GetFileName(subDir),
                    FolderPath = subDir,
                    ConfigPath = hasCfg ? cfgPath : Path.Combine(subDir, "config.json"),
                    UserJsonPath = usrPath,
                    HkxCount = CountHkx(subDir)
                });
            }
        }
    }

    private static string ResolveDarLabel(string condFile, string modName)
    {
        bool isGenericMod = string.IsNullOrWhiteSpace(modName) || modName.Equals("Data", StringComparison.OrdinalIgnoreCase);
        if (!isGenericMod) return modName;
        try
        {
            string[] parts = condFile.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = parts.Length - 1; i >= 1; i--)
            {
                if (parts[i].Equals("meshes", StringComparison.OrdinalIgnoreCase))
                {
                    string parent = parts[i - 1];
                    if (parent.Equals("Data", StringComparison.OrdinalIgnoreCase) && i >= 2)
                        return parts[i - 2];
                    return parent;
                }
            }
        }
        catch { }
        return string.IsNullOrWhiteSpace(modName) ? "DAR" : modName;
    }

    private static void ScanDarFolder(string darCustomDir, string modName, List<OarDarEditorEntry> results)
    {
        try
        {
            foreach (string condFile in Directory.EnumerateFiles(darCustomDir, "_conditions.txt", SearchOption.AllDirectories)
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                string folder = Path.GetDirectoryName(condFile) ?? darCustomDir;
                string label = ResolveDarLabel(condFile, modName);
                results.Add(new OarDarEditorEntry
                {
                    Kind = "DAR",
                    ModName = modName,
                    PackName = label,
                    SubmodName = Path.GetFileName(folder),
                    FolderPath = folder,
                    ConfigPath = condFile,
                    UserJsonPath = "",
                    HkxCount = CountHkx(folder)
                });
            }
        }
        catch { }
    }

    private static bool HasMeshes(string dir)
    {
        try
        {
            return Directory.Exists(dir) &&
                   Directory.EnumerateDirectories(dir).Any(d => Path.GetFileName(d).Equals("meshes", StringComparison.OrdinalIgnoreCase));
        }
        catch { return false; }
    }

    private static string ParentName(string path)
    {
        try { return Path.GetFileName(Path.GetDirectoryName(path) ?? "") ?? ""; }
        catch { return ""; }
    }

    private static int CountHkx(string dir)
    {
        try { return Directory.EnumerateFiles(dir, "*.hkx", SearchOption.AllDirectories).Count(); }
        catch { return 0; }
    }

    private static IEnumerable<string> SafeDirs(string dir)
    {
        try { return Directory.EnumerateDirectories(dir).ToList(); }
        catch { return Array.Empty<string>(); }
    }

    private static string? ReadOarName(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
            if (doc.RootElement.TryGetProperty("name", out var el) && el.ValueKind == JsonValueKind.String)
                return el.GetString();
        }
        catch { }
        return null;
    }
}

public sealed class OarDarEditorWindow : Window
{
    private readonly List<OarDarEditorEntry> _allEntries = new();
    private readonly ListBox _listBox;
    private readonly TextBox _searchBox;
    private readonly TextBox _folderBox;
    private readonly TextBlock _statusText;
    private readonly TextBlock _entryInfoText;
    private readonly ComboBox _quickAddBox;

    // OAR quick metadata fields
    private readonly Grid _oarMetaPanel;
    private readonly RadioButton _modeUserRadio;
    private readonly RadioButton _modeAuthorRadio;
    private readonly TextBox _oarNameBox;
    private readonly TextBox _oarPriorityBox;
    private readonly CheckBox _oarDisabledCheck;
    private readonly CheckBox _oarKeepRandomCheck;
    private readonly Button _deleteUserJsonBtn;

    // Raw text / JSON editor
    private readonly TextBox _editorBox;

    private string _kindFilter = "ALL";
    private OarDarEditorEntry? _current;
    private bool _loading;

    private static Brush BgDark => new SolidColorBrush(Color.FromRgb(0x07, 0x0B, 0x14));
    private static Brush BgPanel => new SolidColorBrush(Color.FromRgb(0x0C, 0x13, 0x22));
    private static Brush BgInput => new SolidColorBrush(Color.FromRgb(0x0F, 0x1B, 0x33));
    private static Brush BorderBrushCol => new SolidColorBrush(Color.FromRgb(0x1D, 0x2B, 0x4A));
    private static Brush GoldBrush => new SolidColorBrush(Color.FromRgb(0xD9, 0xBE, 0x7F));
    private static Brush TextMain => new SolidColorBrush(Color.FromRgb(0xE8, 0xEE, 0xFA));
    private static Brush TextDim => new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8));

    public OarDarEditorWindow(string initialFolder, ResourceDictionary? sharedResources = null)
    {
        Title = "AnimStance — OAR / DAR Config Editor";
        Width = 1080;
        Height = 680;
        MinWidth = 820;
        MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = BgDark;
        Foreground = TextMain;
        if (sharedResources != null)
            Resources = sharedResources;

        var root = new Grid { Margin = new Thickness(12) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Top bar
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Main split
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Status bar

        // Top Bar
        var top = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var folderLbl = new TextBlock { Text = "Folder:", VerticalAlignment = VerticalAlignment.Center, Foreground = GoldBrush, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 8, 0) };
        _folderBox = MakeTextBox(initialFolder);
        var pickBtn = MakeButton("Browse...", (_, _) => BrowseFolder());
        pickBtn.Margin = new Thickness(8, 0, 0, 0);
        var rescanBtn = MakeButton("Rescan", async (_, _) => await ScanFolderAsync(_folderBox.Text.Trim()));
        rescanBtn.Margin = new Thickness(6, 0, 0, 0);

        Grid.SetColumn(folderLbl, 0);
        Grid.SetColumn(_folderBox, 1);
        Grid.SetColumn(pickBtn, 2);
        Grid.SetColumn(rescanBtn, 3);
        top.Children.Add(folderLbl);
        top.Children.Add(_folderBox);
        top.Children.Add(pickBtn);
        top.Children.Add(rescanBtn);
        Grid.SetRow(top, 0);
        root.Children.Add(top);

        // Main Split
        var split = new Grid();
        split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(360) });
        split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(split, 1);
        root.Children.Add(split);

        // Left Pane (Search + Filter + List)
        var leftPanel = new Border { Background = BgPanel, BorderBrush = BorderBrushCol, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(8) };
        var leftGrid = new Grid();
        leftGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        leftGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        leftGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        _searchBox = MakeTextBox("");
        _searchBox.ToolTip = "Filter by mod, pack, or submod name";
        _searchBox.TextChanged += (_, _) => ApplyFilter();
        Grid.SetRow(_searchBox, 0);
        leftGrid.Children.Add(_searchBox);

        var filterBar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 6) };
        var allBtn = MakeButton("ALL", (_, _) => { _kindFilter = "ALL"; ApplyFilter(); });
        var oarBtn = MakeButton("OAR", (_, _) => { _kindFilter = "OAR"; ApplyFilter(); });
        var darBtn = MakeButton("DAR", (_, _) => { _kindFilter = "DAR"; ApplyFilter(); });
        oarBtn.Margin = new Thickness(6, 0, 0, 0);
        darBtn.Margin = new Thickness(6, 0, 0, 0);
        filterBar.Children.Add(allBtn);
        filterBar.Children.Add(oarBtn);
        filterBar.Children.Add(darBtn);
        Grid.SetRow(filterBar, 1);
        leftGrid.Children.Add(filterBar);

        _listBox = new ListBox
        {
            Background = BgDark,
            Foreground = TextMain,
            BorderBrush = BorderBrushCol,
            BorderThickness = new Thickness(1),
            FontSize = 12
        };
        _listBox.SelectionChanged += (_, _) => OnEntrySelected();
        Grid.SetRow(_listBox, 2);
        leftGrid.Children.Add(_listBox);
        leftPanel.Child = leftGrid;
        Grid.SetColumn(leftPanel, 0);
        split.Children.Add(leftPanel);

        // Right Pane (Editor)
        var rightPanel = new Border { Background = BgPanel, BorderBrush = BorderBrushCol, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(10) };
        var rightGrid = new Grid();
        rightGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Entry info
        rightGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // OAR meta panel
        rightGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Quick-add toolbar
        rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Raw editor
        rightGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Action buttons

        _entryInfoText = new TextBlock { Text = "Select an OAR or DAR submod on the left.", Foreground = GoldBrush, FontWeight = FontWeights.SemiBold, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 0, 8) };
        Grid.SetRow(_entryInfoText, 0);
        rightGrid.Children.Add(_entryInfoText);

        // OAR Metadata Panel
        _oarMetaPanel = new Grid { Margin = new Thickness(0, 0, 0, 8), Visibility = Visibility.Collapsed };
        _oarMetaPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _oarMetaPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var modeRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        _modeUserRadio = new RadioButton { Content = "User Mode (user.json)", Foreground = TextMain, IsChecked = true, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
        _modeAuthorRadio = new RadioButton { Content = "Author Mode (config.json)", Foreground = TextMain, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
        _modeUserRadio.Checked += (_, _) => LoadCurrentEditorContent();
        _modeAuthorRadio.Checked += (_, _) => LoadCurrentEditorContent();
        _oarDisabledCheck = new CheckBox { Content = "Disabled", Foreground = TextMain, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        _oarKeepRandomCheck = new CheckBox { Content = "Keep random in loop", Foreground = TextMain, VerticalAlignment = VerticalAlignment.Center };
        _oarDisabledCheck.Click += (_, _) => SyncMetaToJson();
        _oarKeepRandomCheck.Click += (_, _) => SyncMetaToJson();
        modeRow.Children.Add(_modeUserRadio);
        modeRow.Children.Add(_modeAuthorRadio);
        modeRow.Children.Add(_oarDisabledCheck);
        modeRow.Children.Add(_oarKeepRandomCheck);
        Grid.SetRow(modeRow, 0);
        _oarMetaPanel.Children.Add(modeRow);

        var metaFields = new Grid();
        metaFields.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        metaFields.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        metaFields.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        metaFields.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });

        var nameLbl = new TextBlock { Text = "Name:", Foreground = TextDim, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        _oarNameBox = MakeTextBox("");
        _oarNameBox.LostFocus += (_, _) => SyncMetaToJson();
        var prioLbl = new TextBlock { Text = "Priority:", Foreground = TextDim, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 6, 0) };
        _oarPriorityBox = MakeTextBox("0");
        _oarPriorityBox.LostFocus += (_, _) => SyncMetaToJson();
        Grid.SetColumn(nameLbl, 0); Grid.SetColumn(_oarNameBox, 1); Grid.SetColumn(prioLbl, 2); Grid.SetColumn(_oarPriorityBox, 3);
        metaFields.Children.Add(nameLbl); metaFields.Children.Add(_oarNameBox); metaFields.Children.Add(prioLbl); metaFields.Children.Add(_oarPriorityBox);
        Grid.SetRow(metaFields, 1);
        _oarMetaPanel.Children.Add(metaFields);

        Grid.SetRow(_oarMetaPanel, 1);
        rightGrid.Children.Add(_oarMetaPanel);

        // Quick-add condition bar
        var addBar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        addBar.Children.Add(new TextBlock { Text = "Quick-Add Condition:", Foreground = TextDim, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        _quickAddBox = new ComboBox { Width = 250, Background = BgInput, Foreground = TextMain, BorderBrush = BorderBrushCol };
        _quickAddBox.Items.Add("IsEquippedRightType (Sword = 1)");
        _quickAddBox.Items.Add("IsEquippedRight (Weapon Form)");
        _quickAddBox.Items.Add("IsEquippedHasKeyword");
        _quickAddBox.Items.Add("HasMagicEffect");
        _quickAddBox.Items.Add("IsWorn");
        _quickAddBox.Items.Add("IsFemale");
        _quickAddBox.Items.Add("IsActorBase (Player)");
        _quickAddBox.SelectedIndex = 0;
        var addCondBtn = MakeButton("+ Insert", (_, _) => InsertQuickCondition());
        addCondBtn.Margin = new Thickness(8, 0, 0, 0);
        var validateBtn = MakeButton("Validate", (_, _) => ValidateCurrent());
        validateBtn.Margin = new Thickness(6, 0, 0, 0);
        addBar.Children.Add(_quickAddBox);
        addBar.Children.Add(addCondBtn);
        addBar.Children.Add(validateBtn);
        Grid.SetRow(addBar, 2);
        rightGrid.Children.Add(addBar);

        // Raw Editor
        _editorBox = new TextBox
        {
            Background = BgDark,
            Foreground = TextMain,
            BorderBrush = BorderBrushCol,
            BorderThickness = new Thickness(1),
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12,
            AcceptsReturn = true,
            AcceptsTab = true,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            TextWrapping = TextWrapping.NoWrap,
            Padding = new Thickness(8)
        };
        Grid.SetRow(_editorBox, 3);
        rightGrid.Children.Add(_editorBox);

        // Bottom Action Bar
        var btnBar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        var openFolderBtn = MakeButton("Open Folder", (_, _) => OpenCurrentFolder());
        openFolderBtn.Margin = new Thickness(0, 0, 8, 0);
        _deleteUserJsonBtn = MakeButton("Delete user.json", (_, _) => DeleteUserJson());
        _deleteUserJsonBtn.Margin = new Thickness(0, 0, 8, 0);
        _deleteUserJsonBtn.Visibility = Visibility.Collapsed;
        var saveBtn = MakeButton("Save (.bak backup)", (_, _) => SaveCurrent());
        saveBtn.BorderBrush = GoldBrush;
        saveBtn.Foreground = GoldBrush;
        saveBtn.FontWeight = FontWeights.SemiBold;
        btnBar.Children.Add(openFolderBtn);
        btnBar.Children.Add(_deleteUserJsonBtn);
        btnBar.Children.Add(saveBtn);
        Grid.SetRow(btnBar, 4);
        rightGrid.Children.Add(btnBar);

        rightPanel.Child = rightGrid;
        Grid.SetColumn(rightPanel, 2);
        split.Children.Add(rightPanel);

        // Status Bar
        _statusText = new TextBlock { Text = "Ready.", Foreground = TextDim, Margin = new Thickness(2, 8, 0, 0), FontSize = 12 };
        Grid.SetRow(_statusText, 2);
        root.Children.Add(_statusText);

        Content = root;

        Loaded += async (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(initialFolder) && Directory.Exists(initialFolder))
                await ScanFolderAsync(initialFolder);
        };
    }

    private async void BrowseFolder()
    {
        var dlg = new OpenFolderDialog { Title = "Select Mods folder, single mod, OpenAnimationReplacer, or DynamicAnimationReplacer" };
        if (Directory.Exists(_folderBox.Text.Trim()))
            dlg.InitialDirectory = _folderBox.Text.Trim();
        if (dlg.ShowDialog(this) == true)
        {
            _folderBox.Text = dlg.FolderName;
            await ScanFolderAsync(dlg.FolderName);
        }
    }

    private async Task ScanFolderAsync(string path)
    {
        _allEntries.Clear();
        ApplyFilter();
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            SetStatus("Folder not found.", true);
            return;
        }
        SetStatus("Scanning OAR / DAR folders...", false);
        try
        {
            var found = await Task.Run(() => OarDarScanner.ScanRoot(path));
            _allEntries.AddRange(found);
            ApplyFilter();
            int oar = _allEntries.Count(e => e.Kind == "OAR");
            int dar = _allEntries.Count(e => e.Kind == "DAR");
            SetStatus($"Found {_allEntries.Count} submods ({oar} OAR, {dar} DAR).", false);
        }
        catch (Exception ex)
        {
            SetStatus($"Scan error: {ex.Message}", true);
        }
    }

    private void ApplyFilter()
    {
        string q = _searchBox.Text.Trim();
        _listBox.Items.Clear();
        foreach (var e in _allEntries)
        {
            if (_kindFilter != "ALL" && e.Kind != _kindFilter) continue;
            if (!string.IsNullOrEmpty(q) &&
                !e.DisplayTitle.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !e.FolderPath.Contains(q, StringComparison.OrdinalIgnoreCase))
                continue;
            _listBox.Items.Add(e);
        }
    }

    private void OnEntrySelected()
    {
        _current = _listBox.SelectedItem as OarDarEditorEntry;
        if (_current == null)
        {
            _oarMetaPanel.Visibility = Visibility.Collapsed;
            _deleteUserJsonBtn.Visibility = Visibility.Collapsed;
            _editorBox.Text = "";
            _entryInfoText.Text = "Select an OAR or DAR submod on the left.";
            return;
        }

        _entryInfoText.Text = $"{_current.Kind}  |  {_current.ModName} / {_current.PackName} / {_current.SubmodName}  ({_current.HkxCount} HKX)";
        bool isOar = _current.Kind == "OAR";
        _oarMetaPanel.Visibility = isOar ? Visibility.Visible : Visibility.Collapsed;
        _deleteUserJsonBtn.Visibility = isOar && _current.HasUserJson ? Visibility.Visible : Visibility.Collapsed;

        _loading = true;
        if (isOar)
        {
            if (_current.HasUserJson) _modeUserRadio.IsChecked = true;
            else if (File.Exists(_current.ConfigPath)) _modeAuthorRadio.IsChecked = true;
            else _modeUserRadio.IsChecked = true;
        }
        _loading = false;
        LoadCurrentEditorContent();
    }

    private string TargetFilePath()
    {
        if (_current == null) return "";
        if (_current.Kind == "DAR") return _current.ConfigPath;
        return _modeUserRadio.IsChecked == true ? _current.UserJsonPath : _current.ConfigPath;
    }

    private void LoadCurrentEditorContent()
    {
        if (_loading || _current == null) return;
        string path = TargetFilePath();
        if (!File.Exists(path) && _current.Kind == "OAR" && _modeUserRadio.IsChecked == true && File.Exists(_current.ConfigPath))
        {
            // Seed user.json preview from config.json without creating it yet
            path = _current.ConfigPath;
        }

        if (!File.Exists(path))
        {
            _editorBox.Text = _current.Kind == "OAR"
                ? "{\n  \"name\": \"" + _current.SubmodName.Replace("\"", "\\\"") + "\",\n  \"priority\": 0,\n  \"conditions\": []\n}"
                : "";
            return;
        }

        try
        {
            string raw = File.ReadAllText(path, Encoding.UTF8);
            _editorBox.Text = raw;
            if (_current.Kind == "OAR")
            {
                _loading = true;
                var node = JsonNode.Parse(raw) as JsonObject;
                if (node != null)
                {
                    _oarNameBox.Text = node["name"]?.GetValue<string>() ?? "";
                    _oarPriorityBox.Text = node["priority"]?.ToString() ?? "0";
                    _oarDisabledCheck.IsChecked = node["disabled"]?.GetValue<bool>() ?? false;
                    _oarKeepRandomCheck.IsChecked = node["keepRandomResultsWithinLoop"]?.GetValue<bool>() ?? false;
                }
                _loading = false;
            }
            SetStatus($"Loaded {Path.GetFileName(path)}.", false);
        }
        catch (Exception ex)
        {
            SetStatus($"Read note ({Path.GetFileName(path)}): {ex.Message}", true);
        }
    }

    private void SyncMetaToJson()
    {
        if (_loading || _current == null || _current.Kind != "OAR") return;
        try
        {
            var node = JsonNode.Parse(_editorBox.Text) as JsonObject;
            if (node == null) return;
            node["name"] = _oarNameBox.Text;
            if (int.TryParse(_oarPriorityBox.Text.Trim(), out int prio))
                node["priority"] = prio;
            node["disabled"] = _oarDisabledCheck.IsChecked == true;
            node["keepRandomResultsWithinLoop"] = _oarKeepRandomCheck.IsChecked == true;
            _editorBox.Text = node.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        }
        catch
        {
            // Leave raw JSON untouched if user is mid-edit
        }
    }

    private void InsertQuickCondition()
    {
        if (_current == null) return;
        string pick = _quickAddBox.SelectedItem?.ToString() ?? "";

        if (_current.Kind == "DAR")
        {
            string line = pick switch
            {
                var s when s.StartsWith("IsEquippedRightType") => "IsEquippedRightType(1) AND",
                var s when s.StartsWith("IsEquippedRight") => "IsEquippedRight(\"YourMod.esp\" | 0x000800) AND",
                var s when s.StartsWith("IsEquippedHasKeyword") => "IsEquippedHasKeyword(\"Skyrim.esm\" | 0x01E711) AND",
                var s when s.StartsWith("HasMagicEffect") => "HasMagicEffect(\"AnimStanceLE.esp\" | 0x000800) AND",
                var s when s.StartsWith("IsWorn") => "IsWorn(\"YourMod.esp\" | 0x000800) AND",
                var s when s.StartsWith("IsFemale") => "IsFemale() AND",
                _ => "IsActorBase(\"Skyrim.esm\" | 0x000007) AND"
            };
            _editorBox.Text = string.IsNullOrWhiteSpace(_editorBox.Text)
                ? line
                : _editorBox.Text.TrimEnd() + Environment.NewLine + line;
            SetStatus("Inserted DAR condition template.", false);
            return;
        }

        // OAR JSON condition object
        try
        {
            var root = JsonNode.Parse(_editorBox.Text) as JsonObject ?? new JsonObject();
            var conds = root["conditions"] as JsonArray;
            if (conds == null) { conds = new JsonArray(); root["conditions"] = conds; }

            JsonObject c = pick switch
            {
                var s when s.StartsWith("IsEquippedRightType") => new JsonObject
                {
                    ["condition"] = "IsEquippedType",
                    ["requiredVersion"] = "1.0.0.0",
                    ["Type"] = new JsonObject { ["value"] = 1.0 }
                },
                var s when s.StartsWith("IsEquippedRight") => new JsonObject
                {
                    ["condition"] = "IsEquipped",
                    ["requiredVersion"] = "1.0.0.0",
                    ["Form"] = new JsonObject { ["pluginName"] = "YourMod.esp", ["formID"] = "000800" }
                },
                var s when s.StartsWith("IsEquippedHasKeyword") => new JsonObject
                {
                    ["condition"] = "IsEquippedHasKeyword",
                    ["requiredVersion"] = "1.0.0.0",
                    ["Keyword"] = new JsonObject { ["editorID"] = "WeapTypeSword" }
                },
                var s when s.StartsWith("HasMagicEffect") => new JsonObject
                {
                    ["condition"] = "HasMagicEffect",
                    ["requiredVersion"] = "1.0.0.0",
                    ["Magic effect"] = new JsonObject { ["pluginName"] = "AnimStanceLE.esp", ["formID"] = "000800" }
                },
                var s when s.StartsWith("IsWorn") => new JsonObject
                {
                    ["condition"] = "IsWorn",
                    ["requiredVersion"] = "1.0.0.0",
                    ["Form"] = new JsonObject { ["pluginName"] = "YourMod.esp", ["formID"] = "000800" }
                },
                var s when s.StartsWith("IsFemale") => new JsonObject
                {
                    ["condition"] = "IsFemale",
                    ["requiredVersion"] = "1.0.0.0"
                },
                _ => new JsonObject
                {
                    ["condition"] = "IsActorBase",
                    ["requiredVersion"] = "1.0.0.0",
                    ["Actor base"] = new JsonObject { ["pluginName"] = "Skyrim.esm", ["formID"] = "000007" }
                }
            };
            conds.Add(c);
            _editorBox.Text = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            SetStatus("Inserted OAR condition template.", false);
        }
        catch (Exception ex)
        {
            SetStatus($"Invalid JSON — fix before inserting: {ex.Message}", true);
        }
    }

    private bool ValidateCurrent()
    {
        if (_current == null) return false;
        if (_current.Kind == "OAR")
        {
            try
            {
                using var _ = JsonDocument.Parse(_editorBox.Text);
                SetStatus("Valid OAR JSON.", false);
                return true;
            }
            catch (Exception ex)
            {
                SetStatus($"JSON error: {ex.Message}", true);
                return false;
            }
        }
        SetStatus("DAR text ready.", false);
        return true;
    }

    private void SaveCurrent()
    {
        if (_current == null) return;
        if (!ValidateCurrent()) return;

        string target = TargetFilePath();
        try
        {
            if (File.Exists(target))
            {
                string bak = target + ".bak";
                if (!File.Exists(bak))
                    File.Copy(target, bak, overwrite: false);
            }
            File.WriteAllText(target, _editorBox.Text, new UTF8Encoding(false));
            _deleteUserJsonBtn.Visibility = _current.Kind == "OAR" && _current.HasUserJson ? Visibility.Visible : Visibility.Collapsed;
            SetStatus($"Saved: {target}", false);
        }
        catch (Exception ex)
        {
            SetStatus($"Save failed: {ex.Message}", true);
        }
    }

    private void DeleteUserJson()
    {
        if (_current == null || _current.Kind != "OAR" || !_current.HasUserJson) return;
        try
        {
            File.Delete(_current.UserJsonPath);
            _deleteUserJsonBtn.Visibility = Visibility.Collapsed;
            _modeAuthorRadio.IsChecked = true;
            LoadCurrentEditorContent();
            SetStatus("Deleted user.json — OAR will use config.json again.", false);
        }
        catch (Exception ex)
        {
            SetStatus($"Delete failed: {ex.Message}", true);
        }
    }

    private void OpenCurrentFolder()
    {
        if (_current == null || !Directory.Exists(_current.FolderPath)) return;
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_current.FolderPath}\"") { UseShellExecute = true }); }
        catch { }
    }

    private void SetStatus(string text, bool isError)
    {
        _statusText.Text = text;
        _statusText.Foreground = isError
            ? new SolidColorBrush(Color.FromRgb(0xF8, 0x71, 0x71))
            : new SolidColorBrush(Color.FromRgb(0x86, 0xEF, 0xAC));
    }

    private static TextBox MakeTextBox(string text) => new()
    {
        Text = text,
        Background = BgInput,
        Foreground = TextMain,
        BorderBrush = BorderBrushCol,
        BorderThickness = new Thickness(1),
        Padding = new Thickness(6, 4, 6, 4),
        VerticalContentAlignment = VerticalAlignment.Center
    };

    private static Button MakeButton(string content, RoutedEventHandler onClick)
    {
        var btn = new Button
        {
            Content = content,
            Background = BgInput,
            Foreground = TextMain,
            BorderBrush = BorderBrushCol,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 4, 10, 4),
            Cursor = System.Windows.Input.Cursors.Hand
        };
        btn.Click += onClick;
        return btn;
    }
}
