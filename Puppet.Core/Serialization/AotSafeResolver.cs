using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Puppet.Core.Serialization
{
    /// <summary>
    /// NativeAOT 下的 STJ 解析器兜底：默认解析器给匿名类型 / object 运行时类型造转换器时要
    /// 运行期实例化泛型（AOT 产物里缺原生代码，抛 NotSupportedException），这里捕获后换成
    /// 手写写出器（<see cref="AotJsonWriter"/>）的只写转换器。托管模式下解析器本来就能成功，不会走到兜底。
    /// 仅用于序列化：反序列化的类型在代码里都是具名的，仍由默认解析器提供元数据。
    /// </summary>
    public sealed class AotSafeResolver : IJsonTypeInfoResolver
    {
        private readonly DefaultJsonTypeInfoResolver _inner = new();
        private JsonTypeInfo _fallback;

        public JsonTypeInfo GetTypeInfo(Type type, JsonSerializerOptions options)
        {
            try
            {
                return _inner.GetTypeInfo(type, options);
            }
            catch (Exception)
            {
                return _fallback ??= JsonMetadataServices.CreateValueInfo<object>(options, new AotWriteOnlyConverter());
            }
        }

        private sealed class AotWriteOnlyConverter : JsonConverter<object>
        {
            public override object Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
                => throw new NotSupportedException("AOT 兜底转换器只写不读");

            public override void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options)
                => AotJsonWriter.WriteValue(writer, value, options);
        }
    }
}
