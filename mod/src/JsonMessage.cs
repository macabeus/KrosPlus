#nullable disable
// JSON -> protocol message: the reverse of KrosPlus's MessageJson.
using System;
using System.Collections;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Google.Protobuf;
using Google.Protobuf.Reflection;
using Newtonsoft.Json.Linq;

namespace KrosPlus
{
    public static class JsonMessage
    {
        static readonly Assembly Protocol = typeof(Ankama.OMG.Games.GamesPublicProtocol.GameStartedEvent).Assembly;

        public static IMessage Parse(string typeName, JObject json)
        {
            var type = Protocol.GetType(typeName) ?? throw new ArgumentException("unknown message " + typeName);
            return (IMessage)Fill((IMessage)Activator.CreateInstance(type), json);
        }

        static IMessage Fill(IMessage m, JObject json)
        {
            foreach (var p in json.Properties())
            {
                var field = m.Descriptor.Fields.InFieldNumberOrder().FirstOrDefault(f => f.JsonName == p.Name)
                            ?? throw new ArgumentException(m.Descriptor.Name + " has no field " + p.Name);
                var prop = m.GetType().GetProperty(field.PropertyName(m.GetType()));
                if (field.IsMap) throw new NotSupportedException("map " + p.Name);
                if (field.IsRepeated)
                {
                    var list = (IList)prop.GetValue(m, null);
                    var item = list.GetType().GetGenericArguments()[0];
                    foreach (var v in (JArray)p.Value) list.Add(Value(field, item, v));
                }
                else prop.SetValue(m, Value(field, prop.PropertyType, p.Value), null);
            }
            return m;
        }

        static string PropertyName(this FieldDescriptor field, Type type)
        {
            string plain = field.Name.Replace("_", "");
            return type.GetProperties().First(p => string.Equals(p.Name, plain, StringComparison.OrdinalIgnoreCase)
                                                   || string.Equals(p.Name, plain + "_", StringComparison.OrdinalIgnoreCase)).Name;
        }

        static object Value(FieldDescriptor field, Type type, JToken v)
        {
            type = Nullable.GetUnderlyingType(type) ?? type;
            if (typeof(IMessage).IsAssignableFrom(type)) return Fill((IMessage)Activator.CreateInstance(type), (JObject)v);
            if (type.IsEnum)
                return Enum.ToObject(type, v.Type == JTokenType.Integer ? (int)v : field.EnumType.FindValueByName((string)v)?.Number
                                                                                  ?? throw new ArgumentException("no " + type.Name + " " + v));
            if (type == typeof(ByteString)) return ByteString.FromBase64((string)v);
            return Convert.ChangeType(((JValue)v).Value, type, CultureInfo.InvariantCulture);
        }
    }
}
