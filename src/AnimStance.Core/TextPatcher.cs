using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace AnimStance.Core;

public readonly record struct PatchResult(bool Ok, bool Changed, string Text, string Note)
{
    public static PatchResult Refused(string text, string why) => new(false, false, text, why);
}

/// <summary>
/// Faithful C# port of reference_cpp/patch.cpp.
/// Edits OAR config.json / user.json and DAR _conditions.txt as raw text,
/// preserving BOM, line endings, indentation, minified layout, and unrelated keys.
/// </summary>
public static class TextPatcher
{
    private readonly record struct Span(int B, int E);

    private sealed class TopObject
    {
        public int ObjOpen = -1;
        public int ObjClose = -1;
        public int KeyBegin = -1;
        public int ArrOpen = -1;
        public int ArrClose = -1;
        public bool NotArray;
    }

    private readonly record struct DarHit(int B, int E, uint Value);

    private static int BomLen(string s) =>
        s.Length >= 1 && (s[0] == '\uFEFF' || s[0] == '\uFFFD') ? 1 : 0;

    private static bool IsWs(char c) => c == ' ' || c == '\t' || c == '\r' || c == '\n';

    private static int SkipWs(string s, int i)
    {
        while (i < s.Length && IsWs(s[i])) i++;
        return i;
    }

    private static string NewlineOf(string s) => s.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

    private static string HexUpper(uint v) => v.ToString("X", CultureInfo.InvariantCulture);

    private static bool PluginIsSafe(string p)
    {
        if (string.IsNullOrEmpty(p)) return false;
        foreach (char c in p)
            if (c == '"' || c == '\\' || c < 0x20) return false;
        return true;
    }

    // Reads JSON string literal starting at s[i] == '"'. Returns index after closing quote, or -1 if unterminated.
    private static int ReadString(string s, int i, StringBuilder? outSb)
    {
        outSb?.Clear();
        i++;
        while (i < s.Length)
        {
            char c = s[i];
            if (c == '\\')
            {
                if (outSb != null && i + 1 < s.Length)
                {
                    outSb.Append(s[i]);
                    outSb.Append(s[i + 1]);
                }
                i += 2;
                continue;
            }
            if (c == '"') return i + 1;
            outSb?.Append(c);
            i++;
        }
        return -1;
    }

    private static bool ScanTop(string s, out TopObject t)
    {
        t = new TopObject();
        int i = SkipWs(s, BomLen(s));
        if (i >= s.Length || s[i] != '{') return false;
        t.ObjOpen = i;
        int depth = 0;
        bool inCond = false;
        var sb = new StringBuilder();

        while (i < s.Length)
        {
            char c = s[i];
            if (c == '"')
            {
                int start = i;
                int e = ReadString(s, i, sb);
                if (e < 0) return false;
                if (depth == 1 && sb.ToString() == "conditions" && t.KeyBegin < 0)
                {
                    int j = SkipWs(s, e);
                    if (j < s.Length && s[j] == ':')
                    {
                        int k = SkipWs(s, j + 1);
                        t.KeyBegin = start;
                        if (k < s.Length && s[k] == '[')
                        {
                            t.ArrOpen = k;
                            inCond = true;
                        }
                        else
                        {
                            t.NotArray = true;
                        }
                    }
                }
                i = e;
                continue;
            }
            if (c == '{' || c == '[')
            {
                depth++;
            }
            else if (c == '}' || c == ']')
            {
                depth--;
                if (inCond && c == ']' && depth == 1)
                {
                    t.ArrClose = i;
                    inCond = false;
                }
                if (depth == 0)
                {
                    t.ObjClose = i;
                    return t.ObjClose >= 0;
                }
            }
            i++;
        }
        return false;
    }

    private static List<Span> ArrayElements(string s, int arrOpen, int arrClose)
    {
        var list = new List<Span>();
        int depth = 0;
        int begin = -1;
        for (int i = arrOpen + 1; i < arrClose;)
        {
            char c = s[i];
            if (c == '"')
            {
                int e = ReadString(s, i, null);
                if (e < 0) break;
                i = e;
                continue;
            }
            if (c == '{')
            {
                if (depth == 0) begin = i;
                depth++;
            }
            else if (c == '}')
            {
                depth--;
                if (depth == 0 && begin >= 0)
                {
                    list.Add(new Span(begin, i + 1));
                    begin = -1;
                }
            }
            else if (c == '[') depth++;
            else if (c == ']') depth--;
            i++;
        }
        return list;
    }

    private static string StringValue(string s, int b, int e, string name)
    {
        var sb = new StringBuilder();
        var valSb = new StringBuilder();
        for (int i = b; i < e;)
        {
            if (s[i] == '"')
            {
                int en = ReadString(s, i, sb);
                if (en < 0 || en > e) return string.Empty;
                if (sb.ToString() == name)
                {
                    int j = SkipWs(s, en);
                    if (j < e && s[j] == ':')
                    {
                        int k = SkipWs(s, j + 1);
                        if (k < e && s[k] == '"')
                        {
                            ReadString(s, k, valSb);
                            return valSb.ToString();
                        }
                    }
                }
                i = en;
                continue;
            }
            i++;
        }
        return string.Empty;
    }

    private static bool IsOurSelector(string s, Span sp, string plugin, out uint effect)
    {
        effect = 0;
        if (!string.Equals(StringValue(s, sp.B, sp.E, "condition"), "HasMagicEffect", StringComparison.OrdinalIgnoreCase))
            return false;
        if (!string.Equals(StringValue(s, sp.B, sp.E, "pluginName"), plugin, StringComparison.OrdinalIgnoreCase))
            return false;
        if (!SlotPool.TryParseHex(StringValue(s, sp.B, sp.E, "formID"), out uint v))
            return false;
        effect = v;
        return true;
    }

    private static string LineIndent(string s, int pos)
    {
        int searchFrom = pos == 0 ? 0 : pos - 1;
        int ls = searchFrom < s.Length ? s.LastIndexOf('\n', searchFrom) : -1;
        ls = ls < 0 ? 0 : ls + 1;
        int e = ls;
        while (e < s.Length && (s[e] == ' ' || s[e] == '\t')) e++;
        return s.Substring(ls, e - ls);
    }

    private static string SelectorObject(string plugin, uint effect, string I, string u, string NL)
    {
        var sb = new StringBuilder();
        sb.Append('{').Append(NL);
        sb.Append(I).Append(u).Append("\"condition\": \"HasMagicEffect\",").Append(NL);
        sb.Append(I).Append(u).Append("\"requiredVersion\": \"1.0.0.0\",").Append(NL);
        sb.Append(I).Append(u).Append("\"Magic effect\": {").Append(NL);
        sb.Append(I).Append(u).Append(u).Append("\"pluginName\": \"").Append(plugin).Append("\",").Append(NL);
        sb.Append(I).Append(u).Append(u).Append("\"formID\": \"").Append(HexUpper(effect)).Append('"').Append(NL);
        sb.Append(I).Append(u).Append("},").Append(NL);
        sb.Append(I).Append(u).Append("\"Active effects only\": false").Append(NL);
        sb.Append(I).Append('}');
        return sb.ToString();
    }

    // ==================== OAR ====================

    public static uint OarFindSelector(string json, string plugin)
    {
        if (!ScanTop(json, out var t) || t.ArrOpen < 0 || t.ArrClose < 0) return 0;
        foreach (var sp in ArrayElements(json, t.ArrOpen, t.ArrClose))
        {
            if (IsOurSelector(json, sp, plugin, out uint v)) return v;
        }
        return 0;
    }

    public static PatchResult OarRemoveSelector(string json, string plugin)
    {
        if (!ScanTop(json, out var t)) return PatchResult.Refused(json, "not a JSON object");
        if (t.ArrOpen < 0 || t.ArrClose < 0) return new PatchResult(true, false, json, string.Empty);

        var cur = new StringBuilder(json);
        bool changed = false;
        var els = ArrayElements(json, t.ArrOpen, t.ArrClose);
        var ours = new List<Span>();
        foreach (var sp in els)
            if (IsOurSelector(json, sp, plugin, out _)) ours.Add(sp);

        for (int k = ours.Count - 1; k >= 0; k--)
        {
            Span sp = ours[k];
            int before = sp.B;
            while (before > t.ArrOpen + 1 && IsWs(cur[before - 1])) before--;
            bool hasPrev = before > t.ArrOpen + 1 && cur[before - 1] == ',';

            int after = sp.E;
            while (after < cur.Length && IsWs(cur[after])) after++;
            bool hasNext = after < t.ArrClose && cur[after] == ',';

            if (hasPrev)
            {
                cur.Remove(before - 1, sp.E - (before - 1));
            }
            else if (hasNext)
            {
                cur.Remove(sp.B, (after + 1) - sp.B);
            }
            else
            {
                cur.Remove(sp.B, sp.E - sp.B);
            }

            changed = true;
        }
        return new PatchResult(true, changed, cur.ToString(), string.Empty);
    }

    public static PatchResult OarAddSelector(string json, string plugin, uint effectLocal)
    {
        if (!PluginIsSafe(plugin)) return PatchResult.Refused(json, "unsafe plugin name");
        if (!ScanTop(json, out var t)) return PatchResult.Refused(json, "not a JSON object");
        if (t.NotArray) return PatchResult.Refused(json, "\"conditions\" is not an array");

        uint existing = OarFindSelector(json, plugin);
        if (existing == effectLocal)
            return new PatchResult(true, false, json, string.Empty);

        string baseText = json;
        bool removed = false;
        if (existing != 0)
        {
            var r = OarRemoveSelector(json, plugin);
            baseText = r.Text;
            removed = r.Changed;
        }

        if (!ScanTop(baseText, out var t2))
            return PatchResult.Refused(json, "internal: rescan failed");

        string NL = NewlineOf(baseText);
        string outText;

        if (t2.ArrOpen >= 0 && t2.ArrClose >= 0)
        {
            var els = ArrayElements(baseText, t2.ArrOpen, t2.ArrClose);
            string keyIndent = LineIndent(baseText, t2.KeyBegin);
            string u = keyIndent.Contains('\t') ? "\t" : "    ";
            string I = els.Count == 0 ? keyIndent + u : LineIndent(baseText, els[0].B);

            if (els.Count == 0)
            {
                string obj = SelectorObject(plugin, effectLocal, I, u, NL);
                outText = baseText[..(t2.ArrOpen + 1)] + NL + I + obj + NL + keyIndent + baseText[t2.ArrClose..];
            }
            else
            {
                string lastIndent = LineIndent(baseText, els[^1].B);
                string itemIndent = string.IsNullOrEmpty(lastIndent) ? I : lastIndent;
                string obj = SelectorObject(plugin, effectLocal, itemIndent, u, NL);
                int lastEnd = els[^1].E;
                outText = baseText[..lastEnd] + "," + NL + itemIndent + obj + baseText[lastEnd..];
            }
        }
        else
        {
            int after = SkipWs(baseText, t2.ObjOpen + 1);
            bool emptyObj = after < baseText.Length && baseText[after] == '}';
            string objIndent = LineIndent(baseText, t2.ObjOpen);
            string u = objIndent.Contains('\t') ? "\t" : "    ";
            string K = objIndent + u;
            string I = K + u;
            string ins = NL + K + "\"conditions\": [" + NL + I + SelectorObject(plugin, effectLocal, I, u, NL) + NL + K + "]" + (emptyObj ? "" : ",");

            if (emptyObj)
                outText = baseText[..(t2.ObjOpen + 1)] + ins + NL + objIndent + baseText[after..];
            else
                outText = baseText[..(t2.ObjOpen + 1)] + ins + baseText[(t2.ObjOpen + 1)..];
        }

        return new PatchResult(true, true, outText, removed ? "replaced an existing selector" : string.Empty);
    }

    // ==================== DAR ====================

    private static bool DarFind(string s, string plugin, out DarHit hit)
    {
        hit = default;
        const string key = "hasmagiceffect";
        var sb = new StringBuilder();
        int pos = 0;

        while ((pos = s.IndexOf(key, pos, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            int i = SkipWs(s, pos + key.Length);
            if (i < s.Length && s[i] == '(')
            {
                i = SkipWs(s, i + 1);
                if (i < s.Length && s[i] == '"')
                {
                    int e = ReadString(s, i, sb);
                    if (e >= 0)
                    {
                        int j = SkipWs(s, e);
                        if (j < s.Length && s[j] == '|')
                        {
                            j = SkipWs(s, j + 1);
                            int m = j;
                            while (m < s.Length && (Uri.IsHexDigit(s[m]) || s[m] == 'x' || s[m] == 'X')) m++;
                            int close = SkipWs(s, m);
                            if (string.Equals(sb.ToString(), plugin, StringComparison.OrdinalIgnoreCase)
                                && close < s.Length && s[close] == ')'
                                && SlotPool.TryParseHex(s.Substring(j, m - j), out uint v))
                            {
                                hit = new DarHit(pos, close + 1, v);
                                return true;
                            }
                        }
                    }
                }
            }
            pos += key.Length;
        }
        return false;
    }

    public static bool DarHasOr(string s)
    {
        int i = 0;
        while (i < s.Length)
        {
            char c = s[i];
            if (c == ';')
            {
                while (i < s.Length && s[i] != '\n') i++;
                continue;
            }
            if (c == '"')
            {
                int e = ReadString(s, i, null);
                if (e < 0) break;
                i = e;
                continue;
            }
            if (char.IsLetter(c))
            {
                int j = i;
                while (j < s.Length && (char.IsLetterOrDigit(s[j]) || s[j] == '_')) j++;
                if (j - i == 2 && (s[i] == 'o' || s[i] == 'O') && (s[i + 1] == 'r' || s[i + 1] == 'R'))
                    return true;
                i = j;
                continue;
            }
            i++;
        }
        return false;
    }

    private static bool DarHasContent(string s)
    {
        int i = BomLen(s);
        while (i < s.Length)
        {
            int j = SkipWs(s, i);
            if (j >= s.Length) return false;
            if (s[j] == ';')
            {
                while (j < s.Length && s[j] != '\n') j++;
                i = j;
                continue;
            }
            return true;
        }
        return false;
    }

    public static uint DarFindSelector(string text, string plugin) =>
        DarFind(text, plugin, out var h) ? h.Value : 0;

    public static PatchResult DarRemoveSelector(string text, string plugin)
    {
        var cur = new StringBuilder(text);
        bool changed = false;
        int guard = 0;

        while (DarFind(cur.ToString(), plugin, out var h) && guard++ < 64)
        {
            string snap = cur.ToString();
            int searchFrom = h.B == 0 ? 0 : h.B - 1;
            int ls = searchFrom < snap.Length ? snap.LastIndexOf('\n', searchFrom) : -1;
            ls = ls < 0 ? 0 : ls + 1;
            int le = snap.IndexOf('\n', h.E);
            int lineEnd = le < 0 ? snap.Length : le + 1;

            string before = snap.Substring(ls, h.B - ls);
            string after = snap.Substring(h.E, (le < 0 ? snap.Length : le) - h.E);

            static bool IsBlank(string x)
            {
                foreach (char c in x)
                    if (!IsWs(c)) return false;
                return true;
            }

            static bool IsOnlyAnd(string x)
            {
                var sb = new StringBuilder();
                foreach (char c in x)
                    if (!IsWs(c)) sb.Append(char.ToLowerInvariant(c));
                string t = sb.ToString();
                return t.Length == 0 || t == "and";
            }

            if (IsBlank(before) && IsOnlyAnd(after))
            {
                cur.Remove(ls, lineEnd - ls);
            }
            else
            {
                int a = SkipWs(snap, h.E);
                if (a + 3 <= snap.Length && string.Equals(snap.Substring(a, 3), "and", StringComparison.OrdinalIgnoreCase))
                {
                    cur.Remove(h.B, SkipWs(snap, a + 3) - h.B);
                }
                else
                {
                    int p = h.B;
                    while (p > 0 && IsWs(snap[p - 1])) p--;
                    if (p >= 3 && string.Equals(snap.Substring(p - 3, 3), "and", StringComparison.OrdinalIgnoreCase))
                        cur.Remove(p - 3, h.E - (p - 3));
                    else
                        return PatchResult.Refused(text, "could not remove the selector safely; edit the file by hand");
                }
            }
            changed = true;
        }
        return new PatchResult(true, changed, cur.ToString(), string.Empty);
    }

    private static string StripTrailingDarBooleanOp(string text)
    {
        int i = text.Length;
        while (i > 0 && IsWs(text[i - 1])) i--;
        if (i >= 3 && string.Equals(text.Substring(i - 3, 3), "AND", StringComparison.OrdinalIgnoreCase) &&
            (i == 3 || IsWs(text[i - 4])))
        {
            int cut = i - 3;
            while (cut > 0 && (text[cut - 1] == ' ' || text[cut - 1] == '\t')) cut--;
            return text[..cut] + text[i..];
        }
        if (i >= 2 && string.Equals(text.Substring(i - 2, 2), "OR", StringComparison.OrdinalIgnoreCase) &&
            (i == 2 || IsWs(text[i - 3])))
        {
            int cut = i - 2;
            while (cut > 0 && (text[cut - 1] == ' ' || text[cut - 1] == '\t')) cut--;
            return text[..cut] + text[i..];
        }
        return text;
    }

    public static PatchResult DarAddSelector(string text, string plugin, uint effectLocal, bool allowOr = false)
    {
        if (!PluginIsSafe(plugin)) return PatchResult.Refused(text, "unsafe plugin name");
        string cleanedInput = StripTrailingDarBooleanOp(text);
        if (DarFind(cleanedInput, plugin, out var h) && h.Value == effectLocal)
        {
            bool fixedTrailing = !string.Equals(cleanedInput, text, StringComparison.Ordinal);
            return new PatchResult(true, fixedTrailing, cleanedInput, fixedTrailing ? "removed trailing AND/OR" : string.Empty);
        }

        string baseText = cleanedInput;
        bool replaced = false;
        if (DarFind(text, plugin, out _))
        {
            var r = DarRemoveSelector(text, plugin);
            if (!r.Ok) return r;
            baseText = r.Text;
            replaced = true;
        }

        string NL = NewlineOf(baseText);
        int b = BomLen(baseText);
        string cond = $"HasMagicEffect(\"{plugin}\"|0x{HexUpper(effectLocal)})";

        if (DarHasOr(baseText))
        {
            if (!allowOr)
                return PatchResult.Refused(text, "contains OR; DAR condition grouping must be edited by hand");

            string body = baseText[b..];
            var sb = new StringBuilder();
            sb.Append(cond).Append(" AND").Append(NL);
            int i = 0;
            while (i < body.Length)
            {
                char c = body[i];
                if (c == ';')
                {
                    int start = i;
                    while (i < body.Length && body[i] != '\n') i++;
                    sb.Append(body, start, i - start);
                    continue;
                }
                if (c == '"')
                {
                    int e = ReadString(body, i, null);
                    if (e < 0)
                    {
                        sb.Append(body, i, body.Length - i);
                        break;
                    }
                    sb.Append(body, i, e - i);
                    i = e;
                    continue;
                }
                if (char.IsLetter(c))
                {
                    int j = i;
                    while (j < body.Length && (char.IsLetterOrDigit(body[j]) || body[j] == '_')) j++;
                    if (j - i == 2 && (body[i] == 'o' || body[i] == 'O') && (body[i + 1] == 'r' || body[i + 1] == 'R'))
                    {
                        sb.Append(body, i, 2);
                        i = j;
                        while (i < body.Length && (body[i] == ' ' || body[i] == '\t' || body[i] == '\r' || body[i] == '\n'))
                        {
                            sb.Append(body[i]);
                            i++;
                        }
                        if (i < body.Length)
                            sb.Append(cond).Append(" AND").Append(NL);
                        continue;
                    }
                    sb.Append(body, i, j - i);
                    i = j;
                    continue;
                }
                sb.Append(c);
                i++;
            }
            return new PatchResult(true, true, baseText[..b] + sb.ToString(), replaced ? "replaced an existing selector" : string.Empty);
        }

        string line = cond;
        if (DarHasContent(baseText)) line += " AND";

        string outText = baseText[..b] + line + NL + baseText[b..];
        return new PatchResult(true, true, outText, replaced ? "replaced an existing selector" : string.Empty);
    }
}
