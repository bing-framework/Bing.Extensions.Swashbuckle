using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata.Ecma335;
using System.Runtime.CompilerServices;

namespace Bing.Swashbuckle.XmlComments;

// 接口上的显式实现和重新抽象化不是按名称隐藏的 new 成员。只沿 MethodImpl 指向的实际声明槽查找。
internal static class XmlInterfaceDispatch
{
    private const BindingFlags Declared = BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly ConditionalWeakTable<Type, SlotMap> Maps = new ConditionalWeakTable<Type, SlotMap>();

    public static bool IsExplicit(MemberInfo member) =>
        member.DeclaringType?.IsInterface == true && Accessors(member).Any(IsExplicitBody);

    private static bool IsExplicitBody(MethodInfo method) =>
        !method.IsStatic && method.IsVirtual && (method.IsFinal || method.Name.IndexOf('.') >= 0);

    private static MethodInfo[] Accessors(MemberInfo member) => member is PropertyInfo property
        ? property.GetAccessors(true) : member is MethodInfo method ? new[] { method } : Array.Empty<MethodInfo>();

    public static MemberInfo GetDeclaration(MemberInfo body)
    {
        var map = Maps.GetValue(body.DeclaringType, ReadMap);
        if (map == SlotMap.Unavailable)
            return null;

        MemberInfo result = null;
        foreach (var accessor in Accessors(body))
        {
            if (!map.Declarations.TryGetValue(accessor.MetadataToken, out var declaration))
                return null;
            if (body is MethodInfo)
                return declaration;
            var property = declaration.DeclaringType.GetProperties(Declared).FirstOrDefault(candidate =>
                candidate.GetMethod == declaration || candidate.SetMethod == declaration);
            if (property == null || result != null && !result.Equals(property))
                return null;
            result = property;
        }
        return result;
    }

    public static bool TryGetOverrides(Type destination, MemberInfo declaration, out List<MemberInfo> overrides)
    {
        overrides = new List<MemberInfo>();
        foreach (var parent in destination.GetInterfaces())
        {
            if (!parent.GetInterfaces().Contains(declaration.DeclaringType))
                continue;
            IEnumerable<MemberInfo> candidates = declaration is MethodInfo
                ? parent.GetMethods(Declared).Cast<MemberInfo>() : parent.GetProperties(Declared).Cast<MemberInfo>();
            foreach (var body in candidates.Where(IsExplicit))
            {
                var slot = GetDeclaration(body);
                if (slot == null)
                    return false;
                if (slot.DeclaringType == declaration.DeclaringType && slot.Module == declaration.Module &&
                    slot.MetadataToken == declaration.MetadataToken)
                    overrides.Add(body);
            }
        }
        return true;
    }

    private static SlotMap ReadMap(Type owner) => XmlModuleMetadata.Read(owner.Module, reader =>
    {
        var definition = reader.GetTypeDefinition(MetadataTokens.TypeDefinitionHandle(owner.MetadataToken & 0x00ffffff));
        var map = new SlotMap();
        foreach (var handle in definition.GetMethodImplementations())
        {
            var implementation = reader.GetMethodImplementation(handle);
            var body = MetadataTokens.GetToken(implementation.MethodBody);
            var slot = owner.Module.ResolveMethod(MetadataTokens.GetToken(implementation.MethodDeclaration),
                owner.GetGenericArguments(), Type.EmptyTypes) as MethodInfo;
            if (slot == null || map.Declarations.ContainsKey(body))
                return SlotMap.Unavailable;
            map.Declarations.Add(body, slot);
        }
        return map;
    }, SlotMap.Unavailable);

    private sealed class SlotMap
    {
        internal static readonly SlotMap Unavailable = new SlotMap();
        internal readonly Dictionary<int, MethodInfo> Declarations = new Dictionary<int, MethodInfo>();
    }
}
