using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Unicode;

namespace Puppet.Core.Serialization
{
    /// <summary>
    /// Puppet 内部统一的 JSON 入口（System.Text.Json）。
    /// NativeAOT 下 Newtonsoft 不可用：实测 13.0.4 编成原生后 POCO 序列化成 {}、
    /// JObject.FromObject 属性数为 0、JSONPath 过滤选不中，故本库不再引用 json.net。
    /// </summary>
    public static class Json
    {
        /// <summary>协议响应：包含 null 字段（Agent 端要能区分「字段不存在」与「值为 null」）。</summary>
        public static readonly JsonSerializerOptions Response = new()
        {
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.Never,
            ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles,
            MaxDepth = 10,
            Encoder = JavaScriptEncoder.Create(UnicodeRanges.All)
        };

        /// <summary>落盘/人读：缩进、包含 null。</summary>
        public static readonly JsonSerializerOptions Indented = new(Response) { WriteIndented = true };

        /// <summary>紧凑、跳过 null（与旧 json.net 默认一致）。</summary>
        public static readonly JsonSerializerOptions Compact = new(Response)
        {
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
        };

        public static string Serialize(object value, JsonSerializerOptions options = null, AgentJsonRules rules = null)
        {
            options ??= Compact;
            // NativeAOT 不生成 STJ 反射转换器的原生代码：改走手写写出器（Puppet.Core.Serialization.AotJsonWriter）。
            if (!System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported)
                return AotJsonWriter.Write(value, options, rules);
            return JsonSerializer.Serialize(value, options);
        }

        public static string SerializeIndented(object value) => Serialize(value, Indented);

        /// <summary>
        /// 写进调用方给的 <see cref="Utf8JsonWriter"/>（池化缓冲等路径）：AOT 下同样避开 STJ 反射转换器。
        /// 注意：AOT 分支不经过 STJ 的流式优化，调用方的池化只省了最后一步 ToArray。
        /// </summary>
        public static void Serialize(Utf8JsonWriter writer, object value, JsonSerializerOptions options = null,
            AgentJsonRules rules = null)
        {
            options ??= Compact;
            if (!System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported)
            {
                AotJsonWriter.WriteTo(writer, value, options, rules);
                return;
            }
            JsonSerializer.Serialize(writer, value, options);
        }

        /// <summary>响应体字节（AOT 安全版）：托管模式直接走 STJ 的字节重载，不做字符串往返。</summary>
        public static byte[] SerializeToUtf8Bytes(object value, JsonSerializerOptions options = null,
            AgentJsonRules rules = null)
        {
            options ??= Compact;
            if (!System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported)
                return Encoding.UTF8.GetBytes(AotJsonWriter.Write(value, options, rules));
            return JsonSerializer.SerializeToUtf8Bytes(value, options);
        }

        public static T Deserialize<T>(string json, JsonSerializerOptions options = null)
        {
            options ??= Compact;
            // NativeAOT 下 STJ 反射转换器缺原生代码（含 Nullable<decimal> 成员的 DTO 实测抛 NotSupportedException）
            if (!System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported)
                return AotJsonReader.Read<T>(json, options);
            return JsonSerializer.Deserialize<T>(json, options);
        }

        public static JsonNode Parse(string json)
        {
            try { return string.IsNullOrWhiteSpace(json) ? null : JsonNode.Parse(json); }
            catch { return null; }
        }

        public static string ToJsonString(JsonNode node) => node?.ToJsonString(Compact) ?? "null";

        /// <summary>节点的文本值：字符串取原文（不带引号），其它取紧凑 JSON 文本。</summary>
        public static string JsonNodeText(JsonNode node) => node switch
        {
            null => null,
            JsonValue value when value.TryGetValue(out string s) => s,
            _ => node.ToJsonString(Compact)
        };
    }

    /// <summary>
    /// JsonNode 转对象：与 json.net 的 <c>JToken.ToObject</c> 一一对应，避免与框架
    /// 自带的 JsonNode 扩展方法重名（同名会让调用点出现二义性）。
    /// </summary>
    public static class JsonNodeExtensions
    {
        public static T ToObject<T>(this JsonNode node, JsonSerializerOptions options = null)
        {
            if (node == null) return default;
            options ??= Json.Compact;
            if (!System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported)
                return AotJsonReader.Read<T>(node.ToJsonString(), options);
            return JsonSerializer.Deserialize<T>(node, options);
        }

        public static object ToObject(this JsonNode node, Type type, JsonSerializerOptions options = null)
        {
            if (node == null) return null;
            options ??= Json.Compact;
            if (!System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported)
                return AotJsonReader.ReadText(node.ToJsonString(), type, options);
            return JsonSerializer.Deserialize(node, type, options);
        }
    }

    /// <summary>
    /// 最小 JSONPath 求值：只覆盖 GetState 支持的形态——<c>$.a.b</c>、<c>$.a[0]</c>、
    /// <c>$.a['k']</c>、<c>$.a[*]</c>、<c>$.a[?(@.name=='x')]</c>。
    /// 结果始终是一个节点：命中多个时取第一个（与旧 SelectToken 行为一致）。
    /// </summary>
    public static class JsonPath
    {
        public static JsonNode Select(JsonNode root, string path)
        {
            if (root == null || string.IsNullOrWhiteSpace(path)) return root;
            string s = path.Trim();
            if (s.StartsWith("$")) s = s[1..];

            JsonNode current = root;
            int i = 0;
            while (i < s.Length && current != null)
            {
                if (s[i] == '.') { i++; continue; }

                if (s[i] == '[')
                {
                    int close = MatchBracket(s, i);
                    if (close < 0) return null;
                    current = Step(current, s[(i + 1)..close]);
                    i = close + 1;
                    continue;
                }

                int end = i;
                while (end < s.Length && s[end] != '.' && s[end] != '[') end++;
                current = Step(current, s[i..end].Trim('\''));
                i = end;
            }
            return current;
        }

        private static int MatchBracket(string s, int open)
        {
            int depth = 0;
            for (int i = open; i < s.Length; i++)
            {
                if (s[i] == '[') depth++;
                else if (s[i] == ']' && --depth == 0) return i;
            }
            return -1;
        }

        private static JsonNode Step(JsonNode node, string part)
        {
            if (string.IsNullOrWhiteSpace(part)) return null;

            if (part == "*")
                return node is JsonArray all ? all.FirstOrDefault() : node;

            if (part.StartsWith("?(") && part.EndsWith(")"))
            {
                // 只支持 @.prop=='value' / @.prop==number 两种过滤
                string expr = part[2..^1];
                int eq = expr.IndexOf("==", StringComparison.Ordinal);
                if (eq < 0 || node is not JsonArray array) return null;
                string prop = expr[..eq].Trim().TrimStart('@', '.');
                string want = expr[(eq + 2)..].Trim().Trim('\'', '"');
                foreach (JsonNode item in array)
                {
                    JsonNode v = item is JsonObject o ? o[prop] : null;
                    if (v != null && string.Equals(v.ToString().Trim('"'), want, StringComparison.Ordinal))
                        return item;
                }
                return null;
            }

            if (int.TryParse(part, out int index))
                return node is JsonArray arr && index >= 0 && index < arr.Count ? arr[index] : null;

            return node is JsonObject obj ? obj[part.Trim('\'')] : null;
        }
    }
}
