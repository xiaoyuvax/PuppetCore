// 本库已不使用 json.net：NativeAOT 下 Newtonsoft 13.0.4 的反射序列化整体失效
// （POCO 序列化成 {}、JObject.FromObject 属性数为 0、JSONPath 过滤选不中），
// 统一走 System.Text.Json（见 Serialization/Json.cs）。
global using System.Text.Json.Nodes;
global using Puppet.Core.Serialization;
