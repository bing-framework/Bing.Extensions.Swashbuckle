using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.Loader;
using System.Xml.Linq;
using Bing.Swashbuckle;
using Bing.Swashbuckle.XmlComments;
using Xunit;

namespace Bing.Extensions.Swashbuckle.Tests;

public sealed partial class XmlCommentsTests
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void Nullable_substitution_rejects_property_flow_without_special_name(bool sourceSide, bool explicitCref)
    {
        var owner = sourceSide ? typeof(IXmlNullableSubstitutionSource<,>) : typeof(IXmlNullableSubstitutionEqual<,>);
        var name = sourceSide ? "FlowValue" : "DestinationFlowValue";
        var flowName = sourceSide ? "MaybeNullAttribute" : "DisallowNullAttribute";
        var property = owner.GetProperty(name);
        var parameter = property.GetAccessors(true)
            .SelectMany(method => method.GetParameters().Append(method.ReturnParameter))
            .Single(item => item.GetCustomAttributesData().Any(attribute => attribute.AttributeType.Name == flowName));
        var image = File.ReadAllBytes(owner.Assembly.Location);

        // 保持属性和访问器的关联，仅交换无参特性的构造函数并清除访问器标志。
        using (var pe = new PEReader(new MemoryStream(image, writable: false)))
        {
            var reader = pe.GetMetadataReader();
            var propertyHandle = MetadataTokens.PropertyDefinitionHandle(property.MetadataToken & 0x00ffffff);
            var parameterHandle = MetadataTokens.ParameterHandle(parameter.MetadataToken & 0x00ffffff);
            var propertyAttribute = FindAttribute(reader, reader.GetPropertyDefinition(propertyHandle).GetCustomAttributes(),
                nameof(XmlNullableMetadataPlaceholderAttribute));
            var parameterAttribute = FindAttribute(reader, reader.GetParameter(parameterHandle).GetCustomAttributes(), flowName);
            Assert.Equal(reader.GetBlobBytes(reader.GetCustomAttribute(propertyAttribute).Value),
                reader.GetBlobBytes(reader.GetCustomAttribute(parameterAttribute).Value));

            var parentTables = new[]
            {
                TableIndex.MethodDef, TableIndex.Field, TableIndex.TypeRef, TableIndex.TypeDef, TableIndex.Param,
                TableIndex.InterfaceImpl, TableIndex.MemberRef, TableIndex.Module, TableIndex.DeclSecurity,
                TableIndex.Property, TableIndex.Event, TableIndex.StandAloneSig, TableIndex.ModuleRef, TableIndex.TypeSpec,
                TableIndex.Assembly, TableIndex.AssemblyRef, TableIndex.File, TableIndex.ExportedType,
                TableIndex.ManifestResource, TableIndex.GenericParam, TableIndex.GenericParamConstraint, TableIndex.MethodSpec
            };
            var parentSize = parentTables.Any(table => reader.GetTableRowCount(table) >= 2048) ? 4 : 2;
            var constructorSize = reader.GetTableRowCount(TableIndex.MethodDef) >= 8192 ||
                                  reader.GetTableRowCount(TableIndex.MemberRef) >= 8192 ? 4 : 2;
            var attributeTable = pe.PEHeaders.MetadataStartOffset + reader.GetTableMetadataOffset(TableIndex.CustomAttribute);
            var attributeRowSize = reader.GetTableRowSize(TableIndex.CustomAttribute);
            var propertyConstructor = attributeTable + (MetadataTokens.GetRowNumber(propertyAttribute) - 1) * attributeRowSize + parentSize;
            var parameterConstructor = attributeTable + (MetadataTokens.GetRowNumber(parameterAttribute) - 1) * attributeRowSize + parentSize;
            for (var index = 0; index < constructorSize; index++)
                (image[propertyConstructor + index], image[parameterConstructor + index]) =
                    (image[parameterConstructor + index], image[propertyConstructor + index]);

            var methodTable = pe.PEHeaders.MetadataStartOffset + reader.GetTableMetadataOffset(TableIndex.MethodDef);
            var methodRowSize = reader.GetTableRowSize(TableIndex.MethodDef);
            foreach (var accessor in property.GetAccessors(true))
            {
                var offset = methodTable + ((accessor.MetadataToken & 0x00ffffff) - 1) * methodRowSize + 6;
                var flags = BitConverter.ToUInt16(image, offset);
                Assert.True((flags & (ushort)MethodAttributes.SpecialName) != 0);
                image[offset + 1] &= 0xf7;
            }
        }

        var path = Path.Combine(Path.GetTempPath(), "Bing.Swashbuckle.NullableMetadata-" + Guid.NewGuid().ToString("N") + ".dll");
        ExceptionDispatchInfo failure = null;
        try
        {
            File.WriteAllBytes(path, image);
            var contextReference = AssertPatchedPropertyFlowIsRejected(path, owner.FullName, name, flowName, explicitCref, out failure);
            for (var attempt = 0; attempt < 10 && contextReference.IsAlive; attempt++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
            Assert.False(contextReference.IsAlive, "The isolated fixture assembly should be unloadable.");
        }
        finally { File.Delete(path); }
        failure?.Throw();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference AssertPatchedPropertyFlowIsRejected(string path, string ownerName, string propertyName, string flowName,
        bool explicitCref, out ExceptionDispatchInfo failure)
    {
        var context = new AssemblyLoadContext("nullable-metadata-" + Guid.NewGuid(), isCollectible: true);
        failure = null;
        try
        {
            var assembly = context.LoadFromAssemblyPath(path);
            var patched = assembly.GetType(ownerName, throwOnError: true).GetProperty(propertyName);
            Assert.All(patched.GetAccessors(true), accessor => Assert.False(accessor.IsSpecialName));
            Assert.Contains(patched.GetCustomAttributesData(), attribute => attribute.AttributeType.Name == flowName);
            Assert.DoesNotContain(patched.GetAccessors(true).SelectMany(method => method.GetParameters().Append(method.ReturnParameter))
                .SelectMany(parameter => parameter.GetCustomAttributesData()), attribute => attribute.AttributeType.Name == flowName);

            var source = assembly.GetType(typeof(IXmlNullableSubstitutionSource<,>).FullName, throwOnError: true);
            var destination = assembly.GetType(typeof(IXmlNullableSubstitutionEqual<,>).FullName, throwOnError: true);
            var sourceId = NullableSubstitutionMemberId(source, propertyName);
            var destinationId = NullableSubstitutionMemberId(destination, propertyName);
            using var xml = new TempXmlFile(
                Member(sourceId, new XElement("summary", new XElement("typeparamref", new XAttribute("name", "TElement")))),
                Member(destinationId, new XElement("summary", explicitCref ? Inheritdoc(sourceId) : new XElement("inheritdoc"))));
            var options = new SwaggerXmlCommentsOptions { IgnoreMissingFiles = true };
            options.Assemblies.Add(assembly);
            options.XmlPaths.Add(xml.Path);

            var error = Assert.Throws<InvalidOperationException>(() => XmlCommentsDocumentBuilder.CreateXPathDocument(options.Snapshot()));
            Assert.Contains(destinationId, error.Message);
            return new WeakReference(context, trackResurrection: true);
        }
        catch (Exception error)
        {
            failure = ExceptionDispatchInfo.Capture(error);
            return new WeakReference(context, trackResurrection: true);
        }
        finally
        {
            context.Unload();
        }
    }

    private static CustomAttributeHandle FindAttribute(MetadataReader reader, CustomAttributeHandleCollection handles, string name) =>
        handles.Single(handle =>
        {
            var constructor = reader.GetCustomAttribute(handle).Constructor;
            var owner = constructor.Kind == HandleKind.MethodDefinition
                ? reader.GetMethodDefinition((MethodDefinitionHandle)constructor).GetDeclaringType()
                : reader.GetMemberReference((MemberReferenceHandle)constructor).Parent;
            return owner.Kind == HandleKind.TypeDefinition
                ? reader.GetString(reader.GetTypeDefinition((TypeDefinitionHandle)owner).Name) == name
                : owner.Kind == HandleKind.TypeReference && reader.GetString(reader.GetTypeReference((TypeReferenceHandle)owner).Name) == name;
        });
}
