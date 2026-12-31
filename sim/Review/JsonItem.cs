#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace KrosPlus.Sim.Review
{
    public enum JsonKind { Undefined, Null, True, False, Number, String, Array, Object }

    /// <summary>One value of a JSON text. The mod and the command line share it: the game has no System.Text.Json.</summary>
    public readonly struct JsonItem
    {
        readonly object value;                           // Dictionary<string, JsonItem>, List<JsonItem>, string, double
        public readonly JsonKind ValueKind;
        JsonItem(JsonKind kind, object v = null) { ValueKind = kind; value = v; }

        public bool TryGetProperty(string name, out JsonItem item)
        {
            item = default;
            return value is Dictionary<string, JsonItem> d && d.TryGetValue(name, out item);
        }
        public JsonItem GetProperty(string name) => TryGetProperty(name, out var i) ? i : throw new KeyNotFoundException(name);
        public List<JsonItem> EnumerateArray() => (List<JsonItem>)value;
        public string GetString() => value as string;
        public double GetDouble() => (double)value;
        public int GetInt32() => (int)(double)value;

        /// <summary>A field that may be missing.</summary>
        public double Number(string name, double otherwise = 0) => TryGetProperty(name, out var i) && i.ValueKind == JsonKind.Number ? i.GetDouble() : otherwise;
        public string Text(string name) => TryGetProperty(name, out var i) ? i.GetString() ?? "" : "";
        public bool Is(string name) => TryGetProperty(name, out var i) && i.ValueKind == JsonKind.True;
        public List<JsonItem> List(string name) => TryGetProperty(name, out var i) && i.ValueKind == JsonKind.Array ? i.EnumerateArray() : new List<JsonItem>();

        // ---- reading ---------------------------------------------------------------------------

        public static JsonItem Parse(string text)
        {
            int i = 0;
            var v = Read(text, ref i);
            Skip(text, ref i);
            if (i != text.Length) throw new FormatException("JSON: more than one value");
            return v;
        }

        static void Skip(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }

        static char Next(string s, ref int i)
        {
            Skip(s, ref i);
            return i < s.Length ? s[i] : throw new FormatException("JSON: it ends too soon");
        }

        static JsonItem Read(string s, ref int i)
        {
            char c = Next(s, ref i);
            if (c == '"') return new JsonItem(JsonKind.String, Quoted(s, ref i));
            if (c == '{')
            {
                var d = new Dictionary<string, JsonItem>();
                i++;
                while (Next(s, ref i) != '}')
                {
                    if (s[i] == ',') { i++; continue; }
                    string name = Quoted(s, ref i);
                    if (Next(s, ref i) != ':') throw new FormatException("JSON: no : after " + name);
                    i++;
                    d[name] = Read(s, ref i);
                }
                i++;
                return new JsonItem(JsonKind.Object, d);
            }
            if (c == '[')
            {
                var l = new List<JsonItem>();
                i++;
                while (Next(s, ref i) != ']')
                {
                    if (s[i] == ',') { i++; continue; }
                    l.Add(Read(s, ref i));
                }
                i++;
                return new JsonItem(JsonKind.Array, l);
            }
            int from = i;
            while (i < s.Length && ",]} \t\r\n".IndexOf(s[i]) < 0) i++;
            string word = s.Substring(from, i - from);
            if (word == "true") return new JsonItem(JsonKind.True);
            if (word == "false") return new JsonItem(JsonKind.False);
            if (word == "null") return new JsonItem(JsonKind.Null);
            return new JsonItem(JsonKind.Number, double.Parse(word, NumberStyles.Float, CultureInfo.InvariantCulture));
        }

        static string Quoted(string s, ref int i)
        {
            if (Next(s, ref i) != '"') throw new FormatException("JSON: a name was expected");
            int end = ++i;
            while (end < s.Length && s[end] != '"' && s[end] != '\\') end++;
            if (end < s.Length && s[end] == '"') { string plain = s.Substring(i, end - i); i = end + 1; return plain; }
            var b = new StringBuilder();
            for (; i < s.Length && s[i] != '"'; i++)
            {
                if (s[i] != '\\') { b.Append(s[i]); continue; }
                if (++i >= s.Length) break;
                switch (s[i])
                {
                    case 'n': b.Append('\n'); break;
                    case 't': b.Append('\t'); break;
                    case 'r': b.Append('\r'); break;
                    case 'b': b.Append('\b'); break;
                    case 'f': b.Append('\f'); break;
                    case 'u': b.Append((char)int.Parse(s.Substring(i + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture)); i += 4; break;
                    default: b.Append(s[i]); break;
                }
            }
            if (i >= s.Length) throw new FormatException("JSON: a text does not end");
            i++;
            return b.ToString();
        }

        // ---- writing ---------------------------------------------------------------------------

        /// <summary>null, bool, numbers, strings, dictionaries by string and lists, as JSON.</summary>
        public static string Write(object v)
        {
            var b = new StringBuilder();
            Write(b, v);
            return b.ToString();
        }

        static void Write(StringBuilder b, object v)
        {
            switch (v)
            {
                case null: b.Append("null"); break;
                case bool yes: b.Append(yes ? "true" : "false"); break;
                case string s:
                    b.Append('"');
                    foreach (char c in s)
                        if (c == '"' || c == '\\') b.Append('\\').Append(c);
                        else if (c < ' ') b.Append("\\u").Append(((int)c).ToString("x4"));
                        else b.Append(c);
                    b.Append('"');
                    break;
                case double d: b.Append(Math.Round(d, 4).ToString("0.####", CultureInfo.InvariantCulture)); break;
                case IDictionary<string, object> o:
                    b.Append('{').Append(string.Join(",", o.Where(x => x.Value != null).Select(x => Write(x.Key) + ":" + Write(x.Value)))).Append('}');
                    break;
                case System.Collections.IEnumerable list:
                    b.Append('[').Append(string.Join(",", list.Cast<object>().Select(Write))).Append(']');
                    break;
                default: b.Append(Convert.ToString(v, CultureInfo.InvariantCulture)); break;
            }
        }
    }
}
