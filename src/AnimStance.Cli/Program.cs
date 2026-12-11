using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using AnimStance.Core;

namespace AnimStance.Cli;

public static class Program
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    public static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            Console.Error.WriteLine("Usage: AnimStance.Cli <patch-file|plan> ...");
            return 2;
        }

        try
        {
            return args[0] switch
            {
                "patch-file" => RunPatchFile(args[1..]),
                "plan" => RunPlan(args[1..]),
                _ => UnknownCommand(args[0])
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"ERROR: {ex.Message}");
            return 1;
        }
    }

    private static int UnknownCommand(string cmd)
    {
        Console.Error.WriteLine($"Unknown subcommand: {cmd}");
        return 2;
    }

    // <exe> patch-file --type oar|dar --effect 0x802 [--plugin P] [--remove] <input> <output>
    // Exit 0 = written; Exit 3 = refused (nothing written).
    private static int RunPatchFile(string[] args)
    {
        string? kind = null;
        string? effectStr = null;
        string plugin = "AnimStanceLE.esp";
        bool remove = false;
        var positional = new List<string>();

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--type" when i + 1 < args.Length:
                    kind = args[++i];
                    break;
                case "--effect" when i + 1 < args.Length:
                    effectStr = args[++i];
                    break;
                case "--plugin" when i + 1 < args.Length:
                    plugin = args[++i];
                    break;
                case "--remove":
                    remove = true;
                    break;
                default:
                    positional.Add(args[i]);
                    break;
            }
        }

        if (positional.Count != 2 || string.IsNullOrEmpty(kind) || (!remove && string.IsNullOrEmpty(effectStr)))
        {
            Console.Error.WriteLine("Usage: patch-file --type oar|dar --effect 0x802 [--plugin P] [--remove] <input> <output>");
            return 2;
        }

        uint effectLocal = 0;
        if (!string.IsNullOrEmpty(effectStr) && !SlotPool.TryParseHexOrDec(effectStr, out effectLocal))
        {
            Console.Error.WriteLine($"Invalid effect FormID: {effectStr}");
            return 2;
        }

        string inputPath = Path.GetFullPath(positional[0]);
        string outputPath = Path.GetFullPath(positional[1]);
        byte[] rawBytes = File.ReadAllBytes(inputPath);
        bool hasUtf8Bom = rawBytes.Length >= 3 && rawBytes[0] == 0xEF && rawBytes[1] == 0xBB && rawBytes[2] == 0xBF;
        string raw = hasUtf8Bom
            ? Encoding.UTF8.GetString(rawBytes, 3, rawBytes.Length - 3)
            : Encoding.UTF8.GetString(rawBytes);

        PatchResult res;
        if (string.Equals(kind, "oar", StringComparison.OrdinalIgnoreCase))
        {
            res = remove
                ? TextPatcher.OarRemoveSelector(raw, plugin)
                : TextPatcher.OarAddSelector(raw, plugin, effectLocal);
        }
        else if (string.Equals(kind, "dar", StringComparison.OrdinalIgnoreCase))
        {
            res = remove
                ? TextPatcher.DarRemoveSelector(raw, plugin)
                : TextPatcher.DarAddSelector(raw, plugin, effectLocal);
        }
        else
        {
            Console.Error.WriteLine($"Unsupported type: {kind}");
            return 2;
        }

        if (!res.Ok)
        {
            Console.Error.WriteLine($"Refused: {res.Note}");
            return 3;
        }

        string? outDir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(outDir))
            Directory.CreateDirectory(outDir);

        string tmpPath = outputPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        byte[] bodyBytes = Encoding.UTF8.GetBytes(res.Text);
        if (hasUtf8Bom)
        {
            var outBytes = new byte[3 + bodyBytes.Length];
            outBytes[0] = 0xEF; outBytes[1] = 0xBB; outBytes[2] = 0xBF;
            Buffer.BlockCopy(bodyBytes, 0, outBytes, 3, bodyBytes.Length);
            File.WriteAllBytes(tmpPath, outBytes);
        }
        else
        {
            File.WriteAllBytes(tmpPath, bodyBytes);
        }
        File.Move(tmpPath, outputPath, overwrite: true);
        return 0;
    }

    // <cmd> plan [--used-slots 1,2] [--template T] <mod folder>[::<user name>] ...
    private static int RunPlan(string[] args)
    {
        IEnumerable<int>? usedSlots = null;
        int firstPackNumber = StanceRegistry.DefaultNextPackNumber;
        string template = "{n}. {name}";
        var mods = new List<(string Folder, string ModName, string? UserName)>();

        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--used-slots" && i + 1 < args.Length)
            {
                string raw = args[++i];
                usedSlots = raw.Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Select(s => int.Parse(s.Trim(), CultureInfo.InvariantCulture))
                    .ToArray();
                firstPackNumber = 1;
            }
            else if (args[i] == "--template" && i + 1 < args.Length)
            {
                template = args[++i];
            }
            else
            {
                string spec = args[i];
                int sep = spec.IndexOf("::", StringComparison.Ordinal);
                string folder = sep >= 0 ? spec[..sep] : spec;
                string? userName = sep >= 0 && sep + 2 < spec.Length ? spec[(sep + 2)..] : null;
                string trimmedFolder = folder.TrimEnd('/', '\\');
                string modName = Path.GetFileName(trimmedFolder);
                mods.Add((folder, modName, userName));
            }
        }

        var plan = ModAnalyzer.BuildPlan(mods, usedSlots, firstPackNumber: firstPackNumber, labelTemplate: template);
        var opts = new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };
        Console.OutputEncoding = Utf8NoBom;
        Console.WriteLine(JsonSerializer.Serialize(plan, opts));
        return 0;
    }
}
