using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;

namespace AnimStance.Core;

public sealed record ModManagerDetectionResult(
    string ManagerKind,
    string? InstalledModDir,
    string? ModsSourceDir,
    IReadOnlyList<string> EnabledModNames,
    string? GameDataDir)
{
    public bool IsInstalled => !string.IsNullOrEmpty(InstalledModDir) && Directory.Exists(InstalledModDir);
}

public static class ModManagerLocator
{
    public static ModManagerDetectionResult Detect(string exeDir, string pluginName = "AnimStanceLE.esp")
    {
        string? installedModDir = null;
        string? modsSourceDir = null;
        string? gameDataDir = null;
        string managerKind = "NotFound";
        var enabledModNames = new List<string>();

        // 1) Check if the EXE itself is inside the installed AnimStance mod folder (or its Data subfolder)
        if (IsAnimStanceModDir(exeDir, pluginName))
            installedModDir = exeDir;
        else if (IsAnimStanceModDir(Path.Combine(exeDir, "Data"), pluginName))
            installedModDir = Path.Combine(exeDir, "Data");

        // 2) Try Mod Organizer 2 (portable near exeDir or in %LOCALAPPDATA%\ModOrganizer)
        var mo2Candidates = FindMo2IniCandidates(exeDir);
        foreach (string iniPath in mo2Candidates)
        {
            if (TryParseMo2Ini(iniPath, out string? mo2ModsDir, out string? mo2GameDir, out string? selectedProfile))
            {
                if (!string.IsNullOrEmpty(mo2ModsDir) && Directory.Exists(mo2ModsDir))
                {
                    modsSourceDir ??= mo2ModsDir;
                    managerKind = "MO2";

                    if (!string.IsNullOrEmpty(selectedProfile))
                    {
                        string mo2Root = Path.GetDirectoryName(iniPath) ?? string.Empty;
                        string modlistPath = Path.Combine(mo2Root, "profiles", selectedProfile, "modlist.txt");
                        if (File.Exists(modlistPath))
                        {
                            foreach (string raw in File.ReadAllLines(modlistPath, Encoding.UTF8))
                            {
                                string line = raw.Trim();
                                if (line.StartsWith('+') && line.Length > 1)
                                    enabledModNames.Add(line[1..]);
                            }
                        }
                    }

                    if (installedModDir == null)
                    {
                        // Prefer enabled mods in modlist.txt first, then any folder in mods/
                        foreach (string name in enabledModNames)
                        {
                            string candidate = Path.Combine(mo2ModsDir, name);
                            if (Directory.Exists(candidate) && IsAnimStanceModDir(candidate, pluginName))
                            {
                                installedModDir = candidate;
                                break;
                            }
                        }
                        if (installedModDir == null)
                        {
                            foreach (string dir in Directory.GetDirectories(mo2ModsDir))
                            {
                                if (IsAnimStanceModDir(dir, pluginName))
                                {
                                    installedModDir = dir;
                                    break;
                                }
                            }
                        }
                    }
                }

                if (!string.IsNullOrEmpty(mo2GameDir) && Directory.Exists(Path.Combine(mo2GameDir, "Data")))
                    gameDataDir ??= Path.Combine(mo2GameDir, "Data");

                if (installedModDir != null && modsSourceDir != null)
                    break;
            }
        }

        // 3) Fallback: walk up from exeDir to find an enclosing "mods" folder (MO2 portable or custom install)
        if (modsSourceDir == null)
        {
            var dir = new DirectoryInfo(exeDir.TrimEnd('/', '\\'));
            for (int i = 0; i < 6 && dir != null; i++, dir = dir.Parent)
            {
                if (dir.Name.Equals("mods", StringComparison.OrdinalIgnoreCase))
                {
                    string grand = dir.Parent?.FullName ?? string.Empty;
                    if (!string.IsNullOrEmpty(grand) && File.Exists(Path.Combine(grand, "ModOrganizer.ini")))
                    {
                        modsSourceDir = dir.FullName;
                        managerKind = "MO2";
                        break;
                    }
                }
            }
        }

        // 4) Try Skyrim Registry + Vortex (Data/vortex.deployment.json & %APPDATA%\Vortex)
        if (OperatingSystem.IsWindows())
        {
            gameDataDir ??= FindSkyrimDataFromRegistry();
        }

        if (!string.IsNullOrEmpty(gameDataDir) && Directory.Exists(gameDataDir))
        {
            string vortexDeploy = Path.Combine(gameDataDir, "vortex.deployment.json");
            if (File.Exists(vortexDeploy) && managerKind == "NotFound")
                managerKind = "Vortex";

            if (installedModDir == null && IsAnimStanceModDir(gameDataDir, pluginName))
                installedModDir = gameDataDir;
        }

        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (!string.IsNullOrEmpty(appData))
        {
            string vortexSkyrimMods = Path.Combine(appData, "Vortex", "skyrim", "mods");
            if (Directory.Exists(vortexSkyrimMods))
            {
                if (managerKind == "NotFound") managerKind = "Vortex";
                modsSourceDir ??= vortexSkyrimMods;
                if (installedModDir == null)
                {
                    foreach (string dir in Directory.GetDirectories(vortexSkyrimMods))
                    {
                        if (IsAnimStanceModDir(dir, pluginName))
                        {
                            installedModDir = dir;
                            break;
                        }
                    }
                }
            }
        }

        if (managerKind == "NotFound" && installedModDir != null)
            managerKind = "Data";

        return new ModManagerDetectionResult(managerKind, installedModDir, modsSourceDir, enabledModNames, gameDataDir);
    }

    public static bool IsAnimStanceModDir(string? dir, string pluginName = "AnimStanceLE.esp")
    {
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
            return false;

        if (!string.IsNullOrWhiteSpace(pluginName) && File.Exists(Path.Combine(dir, pluginName)))
            return true;
        if (File.Exists(Path.Combine(dir, "SKSE", "Plugins", "AnimStance.dll")))
            return true;
        if (File.Exists(Path.Combine(dir, "SKSE", "Plugins", "AnimStance.ini")) &&
            Directory.Exists(Path.Combine(dir, "SKSE", "Plugins", "AnimStance.d")))
            return true;

        return false;
    }

    private static List<string> FindMo2IniCandidates(string exeDir)
    {
        var list = new List<string>();
        string cur = exeDir.TrimEnd('/', '\\');
        for (int i = 0; i < 8 && !string.IsNullOrEmpty(cur); i++)
        {
            string cand = Path.Combine(cur, "ModOrganizer.ini");
            if (File.Exists(cand)) list.Add(cand);
            cur = Directory.GetParent(cur)?.FullName ?? string.Empty;
        }

        string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrEmpty(localApp))
        {
            string mo2Base = Path.Combine(localApp, "ModOrganizer");
            if (Directory.Exists(mo2Base))
            {
                foreach (string inst in Directory.GetDirectories(mo2Base))
                {
                    string cand = Path.Combine(inst, "ModOrganizer.ini");
                    if (File.Exists(cand)) list.Add(cand);
                }
            }
        }

        return list.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static bool TryParseMo2Ini(string iniPath, out string? modsDir, out string? gameDir, out string? profile)
    {
        modsDir = null;
        gameDir = null;
        profile = null;
        try
        {
            string baseDir = Path.GetDirectoryName(iniPath) ?? string.Empty;
            string section = string.Empty;
            foreach (string raw in File.ReadAllLines(iniPath, Encoding.UTF8))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith(';') || line.StartsWith('#')) continue;
                if (line.StartsWith('[') && line.EndsWith(']'))
                {
                    section = line[1..^1].Trim();
                    continue;
                }
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string k = line[..eq].Trim();
                string v = line[(eq + 1)..].Trim().Replace("%BASE_DIR%", baseDir, StringComparison.OrdinalIgnoreCase);

                if (section.Equals("General", StringComparison.OrdinalIgnoreCase))
                {
                    if (k.Equals("mod_directory", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(v))
                        modsDir = CleanByteArrayPath(v);
                    else if (k.Equals("selected_profile", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(v))
                        profile = CleanByteArrayPath(v);
                    else if (k.Equals("gamePath", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(v))
                        gameDir = CleanByteArrayPath(v);
                }
                else if (section.Equals("Settings", StringComparison.OrdinalIgnoreCase))
                {
                    if (k.Equals("mod_directory", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(v))
                        modsDir ??= CleanByteArrayPath(v);
                    else if (k.Equals("gamePath", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(v))
                        gameDir ??= CleanByteArrayPath(v);
                }
            }
            modsDir ??= Path.Combine(baseDir, "mods");
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string CleanByteArrayPath(string val)
    {
        string s = val.Replace("@ByteArray(", string.Empty, StringComparison.OrdinalIgnoreCase).TrimEnd(')');
        return s.Replace("\\\\", "\\").Replace("/", "\\").Trim().Trim('"');
    }

    [SupportedOSPlatform("windows")]
    private static string? FindSkyrimDataFromRegistry()
    {
        try
        {
            foreach (string subKey in new[]
            {
                @"SOFTWARE\WOW6432Node\Bethesda Softworks\Skyrim",
                @"SOFTWARE\Bethesda Softworks\Skyrim"
            })
            {
                using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(subKey);
                if (key?.GetValue("Installed Path") is string path && !string.IsNullOrWhiteSpace(path))
                {
                    string data = Path.Combine(path.Trim(), "Data");
                    if (Directory.Exists(data)) return data;
                }
            }
        }
        catch { }
        return null;
    }
}
