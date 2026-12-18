using System.Text.Json;
using System.Text;
namespace Kit;

public sealed partial class Script
{
    sealed record Missing(string Name);
    static readonly Missing Null = new("null"), Undefined = new("undefined");
    sealed record Dataset(Node Node);
    static string DataKey(string name) => "data-" + System.Text.RegularExpressions.Regex.Replace(name, "[A-Z]", m => "-" + m.Value.ToLowerInvariant());
    string ready = "loading";
    public void Ready()
    {
        ready = "interactive";
        Fire(root, "DOMContentLoaded");
        ready = "complete";
        Fire(root, "load");
    }
    object ParseJson(string source)
    {
        using var document = JsonDocument.Parse(source, new JsonDocumentOptions { MaxDepth = 32 });
        object ConvertElement(JsonElement v)
        {
            Tick();
            switch (v.ValueKind)
            {
                case JsonValueKind.Number:
                    return v.GetDouble();
                case JsonValueKind.String:
                    return v.GetString()!;
                case JsonValueKind.True:
                case JsonValueKind.False:
                    return v.GetBoolean();
                case JsonValueKind.Object:
                    Dictionary<string, object> map = [];
                    foreach (var p in v.EnumerateObject())
                        map[p.Name] = ConvertElement(p.Value);
                    return map;
                case JsonValueKind.Array:
                    return v.EnumerateArray().Select(ConvertElement).ToList();
                default:
                    return Null;
            }
        }
        return ConvertElement(document.RootElement);
    }
    // Serialize JS data only. Never reflect over a host object.
    string Stringify(object value)
    {
        using var stream = new MemoryStream();
        using var writer = new Utf8JsonWriter(stream);
        void Write(object obj, int level)
        {
            Tick();
            if (level > 32 || writer.BytesCommitted + writer.BytesPending > 65536)
                throw new InvalidDataException("JSON 超限");
            switch (obj)
            {
                case string s:
                    writer.WriteStringValue(s);
                    break;
                case double d when double.IsFinite(d):
                    writer.WriteNumberValue(d);
                    break;
                case bool b:
                    writer.WriteBooleanValue(b);
                    break;
                case Missing or double:
                    writer.WriteNullValue();
                    break;
                case List<object> list:
                    writer.WriteStartArray();
                    foreach (var item in list)
                        Write(item, level + 1);
                    writer.WriteEndArray();
                    break;
                case Dictionary<string, object> map:
                    writer.WriteStartObject();
                    foreach (var pair in map)
                    {
                        if (ReferenceEquals(pair.Value, Undefined) || pair.Value is Function)
                            continue;
                        writer.WritePropertyName(pair.Key);
                        Write(pair.Value, level + 1);
                    }
                    writer.WriteEndObject();
                    break;
                default:
                    throw new InvalidDataException("无法序列化此对象");
            }
        }
        Write(value, 0);
        writer.Flush();
        return Limited(Encoding.UTF8.GetString(stream.ToArray()));
    }
}
