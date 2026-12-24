#nullable disable
// A protocol message as JSON, for the match history's messages.json column: what an agent or a
// script reads instead of the protobuf bytes.
//
// Field names are the protocol's JSON names (camelCase), enums their protocol names
// (RANDOM_RANKED, TURN_STARTED). Numbers stay numbers, 64-bit ones too. A field that is not set
// (a message, an optional value, the other members of a oneof) and an empty list or map are left
// out; any other field is written, zero, false and "" included.

using System;
using System.Collections;
using System.Globalization;
using System.Text;
using Google.Protobuf;
using Google.Protobuf.Reflection;

namespace KrosPlus
{
    public static class MessageJson
    {
        public static string Format(IMessage message)
        {
            var sb = new StringBuilder();
            Message(sb, message);
            return sb.ToString();
        }

        static void Message(StringBuilder sb, IMessage m)
        {
            sb.Append('{');
            bool first = true;
            foreach (var field in m.Descriptor.Fields.InFieldNumberOrder())
            {
                var oneof = field.ContainingOneof;
                if (oneof != null && oneof.Accessor.GetCaseFieldDescriptor(m) != field) continue;
                object value = field.Accessor.GetValue(m);
                if (value == null) continue;
                if (field.IsMap || field.IsRepeated) { if (((ICollection)value).Count == 0) continue; }
                if (!first) sb.Append(',');
                first = false;
                Str(sb, field.JsonName);
                sb.Append(':');
                if (field.IsMap) Map(sb, field, (IDictionary)value);
                else if (field.IsRepeated)
                {
                    sb.Append('[');
                    bool f = true;
                    foreach (var item in (IEnumerable)value)
                    {
                        if (!f) sb.Append(',');
                        f = false;
                        Value(sb, field, item);
                    }
                    sb.Append(']');
                }
                else Value(sb, field, value);
            }
            sb.Append('}');
        }

        static void Map(StringBuilder sb, FieldDescriptor field, IDictionary map)
        {
            var valueField = field.MessageType.FindFieldByNumber(2);
            sb.Append('{');
            bool first = true;
            foreach (DictionaryEntry e in map)
            {
                if (!first) sb.Append(',');
                first = false;
                Str(sb, Convert.ToString(e.Key, CultureInfo.InvariantCulture));
                sb.Append(':');
                Value(sb, valueField, e.Value);
            }
            sb.Append('}');
        }

        static void Value(StringBuilder sb, FieldDescriptor field, object v)
        {
            switch (v)
            {
                case null: sb.Append("null"); return;
                case IMessage msg: Message(sb, msg); return;
                case string s: Str(sb, s); return;
                case bool b: sb.Append(b ? "true" : "false"); return;
                case ByteString bytes: Str(sb, bytes.ToBase64()); return;
                case float f: Number(sb, f); return;
                case double d: Number(sb, d); return;
                case Enum e:
                    {
                        int n = Convert.ToInt32(e, CultureInfo.InvariantCulture);
                        var named = field.FieldType == FieldType.Enum ? field.EnumType.FindValueByNumber(n) : null;
                        if (named != null) Str(sb, named.Name);
                        else sb.Append(n.ToString(CultureInfo.InvariantCulture));
                        return;
                    }
                case IFormattable n: sb.Append(n.ToString(null, CultureInfo.InvariantCulture)); return;   // ints, wrapper values too
                default: Str(sb, v.ToString()); return;
            }
        }

        static void Number(StringBuilder sb, double d)
        {
            if (double.IsNaN(d) || double.IsInfinity(d)) { Str(sb, d.ToString(CultureInfo.InvariantCulture)); return; }
            var s = d.ToString("R", CultureInfo.InvariantCulture);
            sb.Append(s.IndexOf('.') < 0 && s.IndexOf('E') < 0 ? s + ".0" : s);
        }

        static void Str(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (var ch in s)
            {
                switch (ch)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < 0x20) sb.Append("\\u").Append(((int)ch).ToString("x4"));
                        else sb.Append(ch);
                        break;
                }
            }
            sb.Append('"');
        }
    }
}
