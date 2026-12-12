using System;
using System.IO;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace Bing.Swashbuckle.XmlComments;

internal static class XmlModuleMetadata
{
    // 仅使用与当前加载模块一致的 PE；流加载、捆绑或文件被替换时不推测元数据。
    public static T Read<T>(Module module, Func<MetadataReader, T> read, T unavailable)
    {
        try
        {
            using (var stream = new FileStream(module.FullyQualifiedName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var pe = new PEReader(stream))
            {
                var reader = pe.GetMetadataReader();
                return reader.GetGuid(reader.GetModuleDefinition().Mvid) == module.ModuleVersionId ? read(reader) : unavailable;
            }
        }
        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is BadImageFormatException ||
                                      error is ArgumentException || error is InvalidOperationException || error is NotSupportedException ||
                                      error is MissingMemberException || error is TypeLoadException || error is ReflectionTypeLoadException)
        {
            return unavailable;
        }
    }
}
