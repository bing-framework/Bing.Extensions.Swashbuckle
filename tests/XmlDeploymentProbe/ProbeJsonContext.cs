using System.Text.Json.Serialization;

// 裁剪场景使用生成式 JSON 元数据，避免报告器自身依赖反射序列化。
[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(Program.ProbeResult))]
internal partial class ProbeJsonContext : JsonSerializerContext
{
}
