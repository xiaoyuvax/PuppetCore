using System.Reflection;
using System.Text.Json.Serialization.Metadata;

namespace Puppet.Core.Serialization
{
    /// <summary>
    /// 控制 Agent 状态序列化的字段暴露（System.Text.Json 版，等价于原 Newtonsoft ContractResolver）：
    /// - 跳过 [PuppetIgnore] 标记的成员
    /// - 支持 include 白名单（仅序列化指定字段）
    /// - 支持 exclude 黑名单（排除指定字段）
    /// - 全量模式只序列化简单类型，并跳过 WinForms/ComponentModel 基类声明的属性
    /// </summary>
    public static class AgentJsonFilter
    {
        /// <param name="include">白名单字段名（仅序列化这些字段），null=不限</param>
        /// <param name="exclude">黑名单字段名（排除这些字段），null=不限</param>
        /// <param name="rootType">序列化根类型。声明于 WinForms/ComponentModel 基类（Control/Form 等）的属性
        /// 会被跳过全量序列化：部分基类属性 getter 有副作用或依赖 COM/UIA，实测曾抛
        /// NotSupportedException 甚至直接崩溃进程。业务类型自身声明的属性不受影响。</param>
        public static IJsonTypeInfoResolver Resolver(string[] include, string[] exclude, Type rootType)
        {
            var includeSet = include?.Length > 0 ? new HashSet<string>(include, StringComparer.OrdinalIgnoreCase) : null;
            var excludeSet = exclude?.Length > 0 ? new HashSet<string>(exclude, StringComparer.OrdinalIgnoreCase) : null;
            return new DefaultJsonTypeInfoResolver
            {
                Modifiers = { info => Apply(info, includeSet, excludeSet, rootType) }
            };
        }

        private static void Apply(JsonTypeInfo info, HashSet<string> include, HashSet<string> exclude, Type rootType)
        {
            if (info.Kind != JsonTypeInfoKind.Object) return;

            foreach (JsonPropertyInfo property in info.Properties)
            {
                MemberInfo member = property.AttributeProvider as MemberInfo;
                string name = property.Name;

                // 跳过 [PuppetIgnore] 标记
                if (member?.GetCustomAttribute<PuppetIgnoreAttribute>() != null)
                {
                    property.ShouldSerialize = (_, _) => false;
                    continue;
                }

                // 跳过 WinForms/ComponentModel 基类声明的属性（仅全量序列化根类型自身及项目基类的成员）
                if (rootType != null && member?.DeclaringType != null && member.DeclaringType != rootType
                    && (member.DeclaringType.Namespace == "System.Windows.Forms"
                        || member.DeclaringType.Namespace == "System.ComponentModel"))
                {
                    property.ShouldSerialize = (_, _) => false;
                    continue;
                }

                // 全量模式仅序列化简单类型属性：复杂导航属性会带出数亿级对象图
                if (include == null && !IsSimpleSerializableType(property.PropertyType))
                {
                    property.ShouldSerialize = (_, _) => false;
                    continue;
                }

                if (include != null && !include.Contains(name))
                {
                    property.ShouldSerialize = (_, _) => false;
                    continue;
                }

                if (exclude != null && exclude.Contains(name))
                    property.ShouldSerialize = (_, _) => false;
            }
        }

        /// <summary>
        /// 判断类型是否适合全量状态序列化：基本类型、字符串、枚举、decimal、日期时间、Guid、Uri
        /// 及其 Nullable 包装。集合/复杂对象不在其列。
        /// </summary>
        private static bool IsSimpleSerializableType(Type type)
        {
            if (type == null) return false;
            if (type.IsPrimitive) return true;
            if (type.IsEnum) return true;
            if (type == typeof(string) || type == typeof(decimal) || type == typeof(char)) return true;
            if (type == typeof(DateTime) || type == typeof(DateTimeOffset) || type == typeof(TimeSpan)) return true;
            if (type == typeof(Guid) || type == typeof(Uri)) return true;
            var underlying = Nullable.GetUnderlyingType(type);
            return underlying != null && IsSimpleSerializableType(underlying);
        }
    }
}
