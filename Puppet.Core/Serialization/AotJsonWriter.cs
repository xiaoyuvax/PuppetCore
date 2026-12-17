using System.Collections;
using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Unicode;

namespace Puppet.Core.Serialization
{
    /// <summary>
    /// NativeAOT 下的 JSON 写出器：STJ 的反射转换器靠运行期 MakeGenericType 生成，AOT 产物里缺失
    /// （实测抛 SmallObjectWithParameterizedConstructorConverter ... missing native code）；
    /// 这里直接用 Utf8JsonWriter + 反射读公共属性，不实例化任何泛型转换器。
    /// 托管模式下不走这里（仍由 STJ 处理），只有 RuntimeFeature.IsDynamicCodeSupported == false 时启用。
    /// </summary>
    public static class AotJsonWriter
    {
        /// <summary>STJ 转换器入口：把任意对象写进已有 writer（AotSafeResolver 的兜底转换器用它）。</summary>
        public static void WriteValue(Utf8JsonWriter writer, object value, JsonSerializerOptions options)
            => WriteValue(writer, value, options, null, 0, new HashSet<object>(ReferenceEqualityComparer.Instance));

        public static string Write(object value, JsonSerializerOptions options, AgentJsonRules rules)
        {
            using var buffer = new MemoryStream();
            var writerOptions = new JsonWriterOptions
            {
                Indented = options.WriteIndented,
                Encoder = options.Encoder ?? JavaScriptEncoder.Create(UnicodeRanges.All),
            };
            using (var writer = new Utf8JsonWriter(buffer, writerOptions))
                WriteTo(writer, value, options, rules);
            return Encoding.UTF8.GetString(buffer.ToArray());
        }

        /// <summary>写进调用方给的 writer（Service 侧的池化缓冲路径复用同一份写出逻辑）。</summary>
        public static void WriteTo(Utf8JsonWriter writer, object value, JsonSerializerOptions options, AgentJsonRules rules)
            => WriteValue(writer, value, options, rules, 0, new HashSet<object>(ReferenceEqualityComparer.Instance));

        private static void WriteValue(Utf8JsonWriter w, object value, JsonSerializerOptions options,
            AgentJsonRules rules, int depth, HashSet<object> path)
        {
            if (value == null) { w.WriteNullValue(); return; }
            // STJ 里 MaxDepth=0 表示默认 64，不是 1：按 1 截断会把所有嵌套值写成 null。
            if (depth > (options.MaxDepth > 0 ? options.MaxDepth : 64)) { w.WriteNullValue(); return; }

            switch (value)
            {
                case string s: w.WriteStringValue(s); return;
                case char c: w.WriteStringValue(c.ToString()); return;
                case bool b: w.WriteBooleanValue(b); return;
                case byte v: w.WriteNumberValue(v); return;
                case sbyte v: w.WriteNumberValue(v); return;
                case short v: w.WriteNumberValue(v); return;
                case ushort v: w.WriteNumberValue(v); return;
                case int v: w.WriteNumberValue(v); return;
                case uint v: w.WriteNumberValue(v); return;
                case long v: w.WriteNumberValue(v); return;
                case ulong v: w.WriteNumberValue(v); return;
                case float v: w.WriteNumberValue(v); return;
                case double v: w.WriteNumberValue(v); return;
                case decimal v: w.WriteNumberValue(v); return;
                case DateTime v: w.WriteStringValue(v.ToString("O")); return;
                case DateTimeOffset v: w.WriteStringValue(v.ToString("O")); return;
                case TimeSpan v: w.WriteStringValue(v.ToString()); return;
                case Guid v: w.WriteStringValue(v.ToString()); return;
                case Uri v: w.WriteStringValue(v.OriginalString); return;
                case byte[] v: w.WriteBase64StringValue(v); return;
                case JsonNode node: node.WriteTo(w, options); return;
                case JsonElement el: el.WriteTo(w); return;
                case JsonDocument doc: doc.RootElement.WriteTo(w); return;
            }

            Type type = value.GetType();
            if (type.IsEnum)
            {
                w.WriteNumberValue(Convert.ToInt64(value));
                return;
            }

            if (!type.IsValueType && !path.Add(value))
            {
                w.WriteNullValue();
                return;
            }
            try
            {
                if (value is IDictionary dict)
                {
                    w.WriteStartObject();
                    foreach (DictionaryEntry entry in dict)
                    {
                        string key = entry.Key?.ToString() ?? "";
                        w.WritePropertyName(key);
                        WriteValue(w, entry.Value, options, rules, depth + 1, path);
                    }
                    w.WriteEndObject();
                    return;
                }

                if (value is IEnumerable enumerable)
                {
                    w.WriteStartArray();
                    foreach (object item in enumerable)
                        WriteValue(w, item, options, rules, depth + 1, path);
                    w.WriteEndArray();
                    return;
                }

                w.WriteStartObject();
                foreach (PropertyInfo p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (!p.CanRead || p.GetIndexParameters().Length > 0) continue;
                    if (p.GetCustomAttribute<JsonIgnoreAttribute>() != null) continue;

                    string name = p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name
                        ?? options.PropertyNamingPolicy?.ConvertName(p.Name)
                        ?? p.Name;
                    if (rules != null && rules.Skip(p, name, p.PropertyType)) continue;

                    object propValue;
                    try { propValue = p.GetValue(value); }
                    catch { continue; }

                    if (propValue == null &&
                        options.DefaultIgnoreCondition == JsonIgnoreCondition.WhenWritingNull) continue;

                    w.WritePropertyName(name);
                    try
                    {
                        WriteValue(w, propValue, options, rules, depth + 1, path);
                    }
                    catch (Exception ex)
                    {
                        throw new InvalidOperationException(
                            $"AOT JSON 写出失败：{type.FullName}.{p.Name}（{p.PropertyType.Name}）：{ex.Message}", ex);
                    }
                }
                w.WriteEndObject();
            }
            finally
            {
                if (!type.IsValueType) path.Remove(value);
            }
        }
    }
}
