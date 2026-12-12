using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace AnimStance.Core;

public readonly record struct SlotInfo(int Slot, uint EffectFormId, uint SpellFormId);

public static class SlotPool
{
    public const int DefaultSlotCount = 128;

    public static uint SlotEffect(int n, int maxSlots = DefaultSlotCount)
    {
        if (n < 1 || n > maxSlots) return 0;
        return n <= 16 ? (uint)(0x800 + (n - 1)) : (uint)(0x1000 + (n - 17));
    }

    public static uint SlotSpell(int n, int maxSlots = DefaultSlotCount)
    {
        if (n < 1 || n > maxSlots) return 0;
        return n <= 16 ? (uint)(0x810 + (n - 1)) : (uint)(0x1100 + (n - 17));
    }

    public static int SlotFromEffect(uint localId, int maxSlots = DefaultSlotCount)
    {
        for (int n = 1; n <= maxSlots; n++)
            if (SlotEffect(n, maxSlots) == localId) return n;
        return 0;
    }

    public static int SlotFromSpell(uint localId, int maxSlots = DefaultSlotCount)
    {
        for (int n = 1; n <= maxSlots; n++)
            if (SlotSpell(n, maxSlots) == localId) return n;
        return 0;
    }

    public static bool TryParseHexOrDec(string raw, out uint value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        string t = raw.Trim();
        if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return uint.TryParse(t.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
        return uint.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    public static bool TryParseHex(string raw, out uint value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var sb = new StringBuilder(raw.Length);
        foreach (char c in raw)
            if (!char.IsWhiteSpace(c)) sb.Append(c);
        string t = sb.ToString();
        if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            t = t[2..];
        if (t.Length == 0 || t.Length > 8) return false;
        return uint.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>
    /// Parses AnimStanceLE.esp (TES4/GRUP/MGEF/SPEL) to discover the dynamic selector pool.
    /// Falls back to the 64-slot formula if the file is missing or unreadable.
    /// </summary>
    public static IReadOnlyList<SlotInfo> DiscoverFromEspOrFallback(string? espPath)
    {
        if (!string.IsNullOrWhiteSpace(espPath) && File.Exists(espPath))
        {
            try
            {
                var parsed = ParseEsp(File.ReadAllBytes(espPath));
                if (parsed.Count > 0) return parsed;
            }
            catch
            {
                // Fallback to formula below
            }
        }
        return BuildFormulaPool(DefaultSlotCount);
    }

    public static IReadOnlyList<SlotInfo> BuildFormulaPool(int count = DefaultSlotCount)
    {
        var list = new List<SlotInfo>(count);
        for (int n = 1; n <= count; n++)
            list.Add(new SlotInfo(n, SlotEffect(n, count), SlotSpell(n, count)));
        return list;
    }

    private static List<SlotInfo> ParseEsp(byte[] data)
    {
        var mgefSlotByFormId = new Dictionary<uint, int>();
        var spelToMgef = new List<(uint SpelId, uint MgefId)>();
        var rxEdid = new Regex(@"^ASL_(?:Unarmed_Sel|Slot)(\d+)_", RegexOptions.IgnoreCase);

        void Walk(int offset, int end)
        {
            int pos = offset;
            while (pos + 20 <= end)
            {
                string sig = Encoding.ASCII.GetString(data, pos, 4);
                uint size = BitConverter.ToUInt32(data, pos + 4);
                if (sig == "GRUP")
                {
                    int grupEnd = pos + (int)size;
                    if (grupEnd > end || size < 20) break;
                    Walk(pos + 20, grupEnd);
                    pos = grupEnd;
                }
                else
                {
                    uint flags = BitConverter.ToUInt32(data, pos + 8);
                    uint formId = BitConverter.ToUInt32(data, pos + 12) & 0x00FFFFFFu;
                    int bodyStart = pos + 20;
                    int bodyEnd = bodyStart + (int)size;
                    if (bodyEnd > end) break;

                    if (sig == "MGEF" || sig == "SPEL")
                    {
                        byte[] recData = ExtractRecordBody(data, bodyStart, (int)size, (flags & 0x00040000u) != 0);
                        ParseSubrecords(sig, formId, recData, rxEdid, mgefSlotByFormId, spelToMgef);
                    }
                    pos = bodyEnd;
                }
            }
        }

        Walk(0, data.Length);

        var result = new SortedDictionary<int, SlotInfo>();
        foreach (var (spelId, mgefId) in spelToMgef)
        {
            if (mgefSlotByFormId.TryGetValue(mgefId, out int slot) && !result.ContainsKey(slot))
                result[slot] = new SlotInfo(slot, mgefId, spelId);
        }
        return new List<SlotInfo>(result.Values);
    }

    private static byte[] ExtractRecordBody(byte[] data, int offset, int size, bool compressed)
    {
        if (!compressed)
        {
            var raw = new byte[size];
            Buffer.BlockCopy(data, offset, raw, 0, size);
            return raw;
        }
        uint decompSize = BitConverter.ToUInt32(data, offset);
        using var ms = new MemoryStream(data, offset + 4, size - 4);
        using var zlib = new ZLibStream(ms, CompressionMode.Decompress);
        var outBuf = new byte[decompSize];
        int total = 0;
        while (total < outBuf.Length)
        {
            int read = zlib.Read(outBuf, total, outBuf.Length - total);
            if (read <= 0) break;
            total += read;
        }
        return outBuf;
    }

    private static void ParseSubrecords(
        string sig,
        uint formId,
        byte[] body,
        Regex rxEdid,
        Dictionary<uint, int> mgefSlotByFormId,
        List<(uint SpelId, uint MgefId)> spelToMgef)
    {
        int p = 0;
        while (p + 6 <= body.Length)
        {
            string sub = Encoding.ASCII.GetString(body, p, 4);
            ushort subSize = BitConverter.ToUInt16(body, p + 4);
            int dStart = p + 6;
            if (dStart + subSize > body.Length) break;

            if (sig == "MGEF" && sub == "EDID" && subSize > 0)
            {
                int len = subSize;
                while (len > 0 && body[dStart + len - 1] == 0) len--;
                string edid = Encoding.UTF8.GetString(body, dStart, len);
                var m = rxEdid.Match(edid);
                if (m.Success && int.TryParse(m.Groups[1].Value, out int slot))
                    mgefSlotByFormId[formId] = slot;
            }
            else if (sig == "SPEL" && sub == "EFID" && subSize >= 4)
            {
                uint efid = BitConverter.ToUInt32(body, dStart) & 0x00FFFFFFu;
                spelToMgef.Add((formId, efid));
            }
            p = dStart + subSize;
        }
    }
}
