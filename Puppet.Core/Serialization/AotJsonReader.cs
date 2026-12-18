using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Puppet.Core.Serialization
{
    /// <summary>
    /// NativeAOT 下的 JSON 读入器：JsonDocument + 反射，不实例化任何 STJ 转换器。
    /// 支持基元/Nullable/枚举/数组/List/Dictionary/JsonNode/JsonElement、带公共 setter 的类与位置 record（按参数名匹配）。
    /// 注：OpenLoop.Core 里有一份同源实现（两仓库互不引用）。
    /// shortcut: List/Dictionary 用 MakeGenericType 现造，靠的是这些实例在应用里已被静态引用；出现只在此处用到的泛型实例会缺原生代码，届时改源生成。
    /// </summary>
    internal static class AotJsonReader
    {
        public static T Read<T>(string json, JsonSerializerOptions options)
            => (T)ReadText(json, typeof(T), options);

        public static T ReadElement<T>(JsonElement element, JsonSerializerOptions options)
            => (T)ReadElement(element, typeof(T), options);

        internal const string FailurePrefix = "AOT JSON 读入失败：";

        public static object ReadText(string json, Type type, JsonSerializerOptions options)
        {
            if (string.IsNullOrWhiteSpace(json))
                return type.IsValueType ? Activator.CreateInstance(type) : null;
            using var doc = JsonDocument.Parse(json);
            try
            {
                return FromElement(doc.RootElement, type, options);
            }
            catch (Exception ex) when (!ex.Message.StartsWith(FailurePrefix, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(FailurePrefix + type.FullName + "：" + ex.Message, ex);
            }
        }

        public static object ReadElement(JsonElement element, Type type, JsonSerializerOptions options)
        {
            try
            {
                return FromElement(element, type, options);
            }
            catch (Exception ex) when (!ex.Message.StartsWith(FailurePrefix, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(FailurePrefix + type.FullName + "：" + ex.Message, ex);
            }
        }

        private static InvalidOperationException MemberFailure(Type owner, string member, Type memberType, Exception ex)
            => new($"{FailurePrefix}{owner.FullName}.{member}（{memberType.Name}）：{ex.Message}", ex);

        private static object FromElement(JsonElement el, Type type, JsonSerializerOptions options)
        {
            if (el.ValueKind == JsonValueKind.Null || el.ValueKind == JsonValueKind.Undefined)
                return type.IsValueType ? Activator.CreateInstance(type) : null;

            Type nullable = Nullable.GetUnderlyingType(type);
            if (nullable != null) type = nullable;

            if (type == typeof(object) || type == typeof(JsonElement)) return el.Clone();
            if (type == typeof(JsonNode)) return JsonNode.Parse(el.GetRawText());
            if (type == typeof(JsonObject)) return JsonNode.Parse(el.GetRawText())?.AsObject();
            if (type == typeof(JsonArray)) return JsonNode.Parse(el.GetRawText())?.AsArray();

            if (type == typeof(string)) return el.ValueKind == JsonValueKind.String ? el.GetString() : el.GetRawText();
            if (type == typeof(char))
            {
                string s = el.GetString();
                return string.IsNullOrEmpty(s) ? '\0' : s[0];
            }
            if (type == typeof(bool))
            {
                if (el.ValueKind == JsonValueKind.True) return true;
                if (el.ValueKind == JsonValueKind.False) return false;
                return bool.TryParse(el.ToString(), out bool b) && b;
            }
            if (type == typeof(byte)) return el.ValueKind == JsonValueKind.Number ? el.GetByte() : byte.Parse(el.GetString(), CultureInfo.InvariantCulture);
            if (type == typeof(sbyte)) return el.ValueKind == JsonValueKind.Number ? el.GetSByte() : sbyte.Parse(el.GetString(), CultureInfo.InvariantCulture);
            if (type == typeof(short)) return el.ValueKind == JsonValueKind.Number ? el.GetInt16() : short.Parse(el.GetString(), CultureInfo.InvariantCulture);
            if (type == typeof(ushort)) return el.ValueKind == JsonValueKind.Number ? el.GetUInt16() : ushort.Parse(el.GetString(), CultureInfo.InvariantCulture);
            if (type == typeof(int)) return el.ValueKind == JsonValueKind.Number ? el.GetInt32() : int.Parse(el.GetString(), CultureInfo.InvariantCulture);
            if (type == typeof(uint)) return el.ValueKind == JsonValueKind.Number ? el.GetUInt32() : uint.Parse(el.GetString(), CultureInfo.InvariantCulture);
            if (type == typeof(long)) return el.ValueKind == JsonValueKind.Number ? el.GetInt64() : long.Parse(el.GetString(), CultureInfo.InvariantCulture);
            if (type == typeof(ulong)) return el.ValueKind == JsonValueKind.Number ? el.GetUInt64() : ulong.Parse(el.GetString(), CultureInfo.InvariantCulture);
            if (type == typeof(float)) return el.ValueKind == JsonValueKind.Number ? el.GetSingle() : float.Parse(el.GetString(), CultureInfo.InvariantCulture);
            if (type == typeof(double)) return el.ValueKind == JsonValueKind.Number ? el.GetDouble() : double.Parse(el.GetString(), CultureInfo.InvariantCulture);
            if (type == typeof(decimal)) return el.ValueKind == JsonValueKind.Number ? el.GetDecimal() : decimal.Parse(el.GetString(), CultureInfo.InvariantCulture);
            if (type == typeof(DateTime)) return el.GetDateTime();
            if (type == typeof(DateTimeOffset)) return el.GetDateTimeOffset();
            if (type == typeof(TimeSpan)) return TimeSpan.Parse(el.GetString(), CultureInfo.InvariantCulture);
            if (type == typeof(DateOnly)) return DateOnly.Parse(el.GetString(), CultureInfo.InvariantCulture);
            if (type == typeof(TimeOnly)) return TimeOnly.Parse(el.GetString(), CultureInfo.InvariantCulture);
            if (type == typeof(Guid)) return el.GetGuid();
            if (type == typeof(Uri)) return new Uri(el.GetString(), UriKind.RelativeOrAbsolute);
            if (type == typeof(byte[])) return el.GetBytesFromBase64();
            if (type.IsEnum)
            {
                if (el.ValueKind == JsonValueKind.String) return Enum.Parse(type, el.GetString(), ignoreCase: true);
                return Enum.ToObject(type, el.GetInt64());
            }

            if (el.ValueKind == JsonValueKind.Array)
            {
                Type elem = type.IsArray ? type.GetElementType()
                    : type.IsGenericType ? type.GetGenericArguments()[0] : typeof(object);
                IList list;
                try
                {
                    list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(elem));
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException(
                        $"{FailurePrefix}{type.FullName} 的元素类型 {elem.FullName} 缺原生代码：{ex.Message}", ex);
                }
                int index = 0;
                foreach (JsonElement item in el.EnumerateArray())
                {
                    try
                    {
                        list.Add(FromElement(item, elem, options));
                    }
                    catch (Exception ex)
                    {
                        throw new InvalidOperationException(
                            $"{FailurePrefix}{type.FullName}[{index}]（{elem.Name}）：{ex.Message}", ex);
                    }
                    index++;
                }
                if (type.IsArray)
                {
                    var array = Array.CreateInstance(elem, list.Count);
                    list.CopyTo(array, 0);
                    return array;
                }
                return list;
            }

            if (el.ValueKind == JsonValueKind.Object)
            {
                if (IsDictionaryType(type))
                {
                    Type valType = type.IsGenericType ? type.GetGenericArguments()[1] : typeof(object);
                    IDictionary dict;
                    try
                    {
                        dict = (IDictionary)Activator.CreateInstance(
                            typeof(Dictionary<,>).MakeGenericType(typeof(string), valType));
                    }
                    catch (Exception ex)
                    {
                        throw new InvalidOperationException(
                            $"{FailurePrefix}{type.FullName} 的值类型 {valType.FullName} 缺原生代码：{ex.Message}", ex);
                    }
                    foreach (JsonProperty p in el.EnumerateObject())
                    {
                        try
                        {
                            dict[p.Name] = FromElement(p.Value, valType, options);
                        }
                        catch (Exception ex)
                        {
                            throw new InvalidOperationException(
                                $"{FailurePrefix}{type.FullName}[\"{p.Name}\"]（{valType.Name}）：{ex.Message}", ex);
                        }
                    }
                    if (type.IsAssignableFrom(dict.GetType())) return dict;
                }
                return ReadObject(el, type, options);
            }

            return Convert.ChangeType(el.ToString(), type, CultureInfo.InvariantCulture);
        }

        private static bool IsDictionaryType(Type type)
            => typeof(IDictionary).IsAssignableFrom(type)
               || (type.IsGenericType && (type.GetGenericTypeDefinition() == typeof(IDictionary<,>)
                   || type.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>)));

        private static object ReadObject(JsonElement el,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.NonPublicProperties
                | DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.NonPublicConstructors
                | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]
            Type type, JsonSerializerOptions options)
        {
            PropertyInfo[] props = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.SetMethod != null && p.SetMethod.IsPublic && p.GetIndexParameters().Length == 0
                            && p.GetCustomAttribute<JsonIgnoreAttribute>() == null)
                .ToArray();

            ConstructorInfo ctor = type.GetConstructor(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                null, Type.EmptyTypes, null);
            object instance;
            if (ctor != null)
            {
                instance = ctor.Invoke(null);
            }
            else
            {
                ConstructorInfo full = type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                    .OrderByDescending(c => c.GetParameters().Length).FirstOrDefault();
                if (full == null) return type.IsValueType ? Activator.CreateInstance(type) : null;
                ParameterInfo[] ps = full.GetParameters();
                var args = new object[ps.Length];
                PropertyInfo[] allProps = type.GetProperties(BindingFlags.Public | BindingFlags.Instance);
                for (int i = 0; i < ps.Length; i++)
                {
                    string pname = ps[i].Name;
                    PropertyInfo prop = allProps.FirstOrDefault(p => string.Equals(p.Name, pname, StringComparison.OrdinalIgnoreCase));
                    string jsonName = prop != null ? JsonName(prop, options) : pname;
                    if (TryGet(el, jsonName, pname, options.PropertyNameCaseInsensitive, out JsonElement v))
                    {
                        try
                        {
                            args[i] = FromElement(v, ps[i].ParameterType, options);
                        }
                        catch (Exception ex)
                        {
                            throw MemberFailure(type, pname, ps[i].ParameterType, ex);
                        }
                    }
                    else
                        args[i] = ps[i].HasDefaultValue ? ps[i].DefaultValue
                            : ps[i].ParameterType.IsValueType ? Activator.CreateInstance(ps[i].ParameterType) : null;
                }
                instance = full.Invoke(args);
            }

            if (instance == null) return null;
            foreach (PropertyInfo p in props)
            {
                string jsonName = JsonName(p, options);
                if (!TryGet(el, jsonName, p.Name, options.PropertyNameCaseInsensitive, out JsonElement v)) continue;
                try
                {
                    p.SetValue(instance, FromElement(v, p.PropertyType, options));
                }
                catch (Exception ex)
                {
                    throw MemberFailure(type, p.Name, p.PropertyType, ex);
                }
            }
            return instance;
        }

        private static string JsonName(PropertyInfo p, JsonSerializerOptions options)
            => p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name
               ?? options.PropertyNamingPolicy?.ConvertName(p.Name)
               ?? p.Name;

        private static bool TryGet(JsonElement obj, string jsonName, string clrName, bool insensitive,
            out JsonElement value)
        {
            if (obj.TryGetProperty(jsonName, out value)) return true;
            if (insensitive)
            {
                foreach (JsonProperty p in obj.EnumerateObject())
                {
                    if (string.Equals(p.Name, jsonName, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(p.Name, clrName, StringComparison.OrdinalIgnoreCase))
                    {
                        value = p.Value;
                        return true;
                    }
                }
            }
            value = default;
            return false;
        }
    }
}
