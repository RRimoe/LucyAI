using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace LucyAI
{
    // 0.7: a small, strict JSON reader and writer for the MCP bridge and saved procedures.
    // Values: Dictionary<string, object>, List<object>, string, double, bool, null.
    // Shared by LucyAI.exe and LucyMcp.exe; bounded depth so a hostile message cannot overflow the stack.
    internal static class MiniJson
    {
        private const int MaxDepth = 32;

        // The value, or null for anything that is not one strict JSON document (also when too big or deep).
        internal static object Parse(string text)
        {
            object value;
            return TryParse(text, out value) ? value : null;
        }

        internal static bool TryParse(string text, out object value)
        {
            value = null;
            if (text == null || text.Length > (4 << 20)) return false;
            try
            {
                int i = 0;
                value = Read(text, ref i, 0);
                Skip(text, ref i);
                if (i == text.Length) return true;
            }
            catch (FormatException) { }
            value = null;
            return false;
        }

        private static void Skip(string s, ref int i)
        {
            while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\r' || s[i] == '\n')) i++;
        }

        private static object Read(string s, ref int i, int depth)
        {
            if (depth > MaxDepth) throw new FormatException("too deep");
            Skip(s, ref i);
            if (i >= s.Length) throw new FormatException("unexpected end");
            char c = s[i];
            if (c == '{')
            {
                var map = new Dictionary<string, object>(StringComparer.Ordinal);
                i++;
                Skip(s, ref i);
                if (i < s.Length && s[i] == '}') { i++; return map; }
                while (true)
                {
                    Skip(s, ref i);
                    if (i >= s.Length || s[i] != '"') throw new FormatException("key expected");
                    string key = ReadString(s, ref i);
                    Skip(s, ref i);
                    if (i >= s.Length || s[i] != ':') throw new FormatException("colon expected");
                    i++;
                    if (map.ContainsKey(key)) throw new FormatException("duplicate key");
                    map[key] = Read(s, ref i, depth + 1);
                    Skip(s, ref i);
                    if (i < s.Length && s[i] == ',') { i++; continue; }
                    if (i < s.Length && s[i] == '}') { i++; return map; }
                    throw new FormatException("object not closed");
                }
            }
            if (c == '[')
            {
                var list = new List<object>();
                i++;
                Skip(s, ref i);
                if (i < s.Length && s[i] == ']') { i++; return list; }
                while (true)
                {
                    list.Add(Read(s, ref i, depth + 1));
                    Skip(s, ref i);
                    if (i < s.Length && s[i] == ',') { i++; continue; }
                    if (i < s.Length && s[i] == ']') { i++; return list; }
                    throw new FormatException("array not closed");
                }
            }
            if (c == '"') return ReadString(s, ref i);
            if (Word(s, ref i, "true")) return true;
            if (Word(s, ref i, "false")) return false;
            if (Word(s, ref i, "null")) return null;
            int start = i;
            while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            double number;
            if (i == start || !Double.TryParse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out number))
                throw new FormatException("bad value");
            return number;
        }

        private static bool Word(string s, ref int i, string word)
        {
            if (String.CompareOrdinal(s, i, word, 0, word.Length) != 0) return false;
            i += word.Length;
            return true;
        }

        private static string ReadString(string s, ref int i)
        {
            var text = new StringBuilder();
            i++; // opening quote
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') return text.ToString();
                if (c < ' ') throw new FormatException("control character in string");
                if (c != '\\') { text.Append(c); continue; }
                if (i >= s.Length) break;
                char e = s[i++];
                switch (e)
                {
                    case '"': text.Append('"'); break;
                    case '\\': text.Append('\\'); break;
                    case '/': text.Append('/'); break;
                    case 'b': text.Append('\b'); break;
                    case 'f': text.Append('\f'); break;
                    case 'n': text.Append('\n'); break;
                    case 'r': text.Append('\r'); break;
                    case 't': text.Append('\t'); break;
                    case 'u':
                        int code;
                        if (i + 4 > s.Length || !Int32.TryParse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                            throw new FormatException("bad escape");
                        text.Append((char)code);
                        i += 4;
                        break;
                    default: throw new FormatException("bad escape");
                }
            }
            throw new FormatException("string not closed");
        }

        internal static string Write(object value)
        {
            var text = new StringBuilder();
            Write(text, value, 0);
            return text.ToString();
        }

        private static void Write(StringBuilder text, object value, int depth)
        {
            if (depth > MaxDepth) throw new FormatException("too deep");
            if (value == null) { text.Append("null"); return; }
            var s = value as string;
            if (s != null) { text.Append(Quote(s)); return; }
            if (value is bool) { text.Append((bool)value ? "true" : "false"); return; }
            if (value is int || value is long || value is double || value is float)
            {
                text.Append(Convert.ToDouble(value, CultureInfo.InvariantCulture).ToString("R", CultureInfo.InvariantCulture));
                return;
            }
            var map = value as IDictionary<string, object>;
            if (map != null)
            {
                text.Append('{');
                bool first = true;
                foreach (var pair in map)
                {
                    if (!first) text.Append(',');
                    first = false;
                    text.Append(Quote(pair.Key)).Append(':');
                    Write(text, pair.Value, depth + 1);
                }
                text.Append('}');
                return;
            }
            var list = value as System.Collections.IEnumerable;
            if (list != null)
            {
                text.Append('[');
                bool first = true;
                foreach (object item in list)
                {
                    if (!first) text.Append(',');
                    first = false;
                    Write(text, item, depth + 1);
                }
                text.Append(']');
                return;
            }
            throw new FormatException("unsupported type " + value.GetType().Name);
        }

        // Same escaping as Json.Quote, kept here so LucyMcp.exe needs no desktop code.
        internal static string Quote(string value)
        {
            var quoted = new StringBuilder("\"");
            foreach (char c in value ?? "")
            {
                if (c == '"') quoted.Append("\\\"");
                else if (c == '\\') quoted.Append("\\\\");
                else if (c < ' ' || c == '\u2028' || c == '\u2029' || c == '\u007f')
                    quoted.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                else quoted.Append(c);
            }
            return quoted.Append('"').ToString();
        }

        // Helpers for reading a parsed object.
        internal static string Str(IDictionary<string, object> map, string key)
        {
            object value;
            return map != null && map.TryGetValue(key, out value) ? value as string : null;
        }

        internal static IDictionary<string, object> Obj(IDictionary<string, object> map, string key)
        {
            object value;
            return map != null && map.TryGetValue(key, out value) ? value as IDictionary<string, object> : null;
        }

        internal static Dictionary<string, object> Map(params object[] pairs)
        {
            var map = new Dictionary<string, object>(StringComparer.Ordinal);
            for (int i = 0; i + 1 < pairs.Length; i += 2) map[(string)pairs[i]] = pairs[i + 1];
            return map;
        }
    }
}
