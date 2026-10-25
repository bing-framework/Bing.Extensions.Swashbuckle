using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Xml;
using System.Xml.Linq;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Bing.Swashbuckle.XmlComments;

internal sealed class XmlCommentInheritanceResolver
{
    private static readonly BindingFlags DeclaredMembers = BindingFlags.Public | BindingFlags.NonPublic |
        BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private readonly IDictionary<string, XmlCommentMember> _members;
    private readonly XmlCommentMemberIndex _memberIndex;

    public XmlCommentInheritanceResolver(IDictionary<string, XmlCommentMember> members, IEnumerable<Assembly> assemblies)
    {
        _members = members;
        _memberIndex = new XmlCommentMemberIndex(assemblies);
    }

    public void ResolveAll()
    {
        foreach (var member in _members.Values)
            Resolve(member, new List<string>());
    }

    private void Resolve(XmlCommentMember member, IList<string> chain)
    {
        if (chain.Contains(member.Name))
        {
            var cycle = string.Join(" -> ", chain.Concat(new[] { member.Name }));
            throw Diagnostic(member, member.Element, $"Circular inheritdoc reference detected: {cycle}.");
        }

        chain.Add(member.Name);
        try
        {
            var nested = member.Element.Descendants()
                .FirstOrDefault(element => element.Name.LocalName == "inheritdoc" && !ReferenceEquals(element.Parent, member.Element));
            if (nested != null)
                throw Diagnostic(member, nested, "Nested <inheritdoc> elements are not supported; place inheritdoc directly under <member>.");

            var inheritdocNodes = member.Element.Elements().Where(element => element.Name.LocalName == "inheritdoc").ToArray();
            foreach (var inheritdoc in inheritdocNodes)
            {
                var unsupportedAttribute = inheritdoc.Attributes().FirstOrDefault(attribute => attribute.Name.LocalName != "cref");
                if (unsupportedAttribute != null)
                    throw Diagnostic(member, inheritdoc, $"The inheritdoc attribute '{unsupportedAttribute.Name.LocalName}' is not supported; use only cref or implicit base/interface resolution.");
                if (inheritdoc.Elements().Any() || !string.IsNullOrWhiteSpace(inheritdoc.Value))
                    throw Diagnostic(member, inheritdoc, "The content of <inheritdoc> is not supported.");

                var cref = (string)inheritdoc.Attribute("cref");
                var target = ResolveTarget(member, inheritdoc, cref);
                Resolve(target, chain);
                MergeDocumentation(member, target);
                inheritdoc.Remove();
            }
        }
        finally
        {
            chain.RemoveAt(chain.Count - 1);
        }
    }

    private XmlCommentMember ResolveTarget(XmlCommentMember member, XElement inheritdoc, string cref)
    {
        if (!string.IsNullOrWhiteSpace(cref))
        {
            if (_members.TryGetValue(cref, out var explicitTarget))
                return explicitTarget;

            throw Diagnostic(member, inheritdoc, $"inheritdoc target '{cref}' was not found in the registered XML documents.");
        }

        if (!_memberIndex.TryGet(member.Name, out var reflectionMember))
            throw Diagnostic(member, inheritdoc,
                "Implicit inheritdoc could not map this XML member to a registered assembly member; specify cref.");

        var candidates = _memberIndex.GetInheritedMemberNames(reflectionMember).ToArray();
        foreach (var candidate in candidates)
        {
            if (_members.TryGetValue(candidate, out var inherited))
                return inherited;
        }

        var attempted = candidates.Length == 0 ? "no base or interface members were found" : string.Join(", ", candidates);
        throw Diagnostic(member, inheritdoc,
            $"Implicit inheritdoc target was not found in the registered XML documents ({attempted}); specify cref to select a target.");
    }

    private void MergeDocumentation(XmlCommentMember destination, XmlCommentMember source)
    {
        var destinationInfo = _memberIndex.GetMemberOrNull(destination.Name);
        var sourceInfo = _memberIndex.GetMemberOrNull(source.Name);
        var sourceParameters = GetParameters(sourceInfo);
        var destinationParameters = GetParameters(destinationInfo);
        var sourceTypeParameters = GetTypeParameters(sourceInfo);
        var destinationTypeParameters = GetTypeParameters(destinationInfo);
        foreach (var inheritedElement in source.Element.Elements().Where(element => element.Name.LocalName != "inheritdoc"))
        {
            var name = inheritedElement.Name.LocalName;
            if (name == "param" || name == "typeparam")
            {
                var sourceNames = name == "param" ? sourceParameters : sourceTypeParameters;
                var destinationNames = name == "param" ? destinationParameters : destinationTypeParameters;
                var inheritedName = (string)inheritedElement.Attribute("name");
                var canMapByPosition = HasUsableNames(sourceNames) && HasUsableNames(destinationNames);
                var position = canMapByPosition ? FindPosition(inheritedName, sourceNames) : -1;

                if ((canMapByPosition && position >= 0 && HasLocalByPosition(destination.Element, name, destinationNames, position)) ||
                    ((!canMapByPosition || position < 0) && HasLocalByName(destination.Element, name, inheritedName)))
                    continue;

                var copy = new XElement(inheritedElement);
                if (position >= 0 && position < destinationNames.Length)
                    copy.SetAttributeValue("name", destinationNames[position]);
                destination.Element.Add(copy);
                continue;
            }

            var key = GetElementKey(inheritedElement);
            if (destination.Element.Elements().Any(element =>
                    element.Name.LocalName != "inheritdoc" && string.Equals(GetElementKey(element), key, StringComparison.Ordinal)))
                continue;

            destination.Element.Add(new XElement(inheritedElement));
        }
    }

    private static string GetElementKey(XElement element)
    {
        var name = element.Name.LocalName;
        if (name == "response")
            return name + ":" + ((string)element.Attribute("code") ?? string.Empty);
        if (name == "exception" || name == "see" || name == "seealso")
            return name + ":" + ((string)element.Attribute("cref") ?? (string)element.Attribute("href") ?? string.Empty);
        return name;
    }

    private static bool HasLocalByPosition(XElement member, string elementName, string[] parameterNames, int position)
    {
        if (position < 0)
            return false;

        var localElements = member.Elements().Where(element => element.Name.LocalName == elementName).ToArray();
        foreach (var element in localElements)
        {
            if (FindPosition((string)element.Attribute("name"), parameterNames) == position)
                return true;
        }

        return false;
    }

    private static bool HasLocalByName(XElement member, string elementName, string parameterName)
    {
        if (string.IsNullOrEmpty(parameterName))
            return false;

        return member.Elements().Any(element => element.Name.LocalName == elementName &&
            string.Equals((string)element.Attribute("name"), parameterName, StringComparison.Ordinal));
    }

    private static bool HasUsableNames(string[] parameterNames)
    {
        return parameterNames.Length > 0 && parameterNames.All(name => !string.IsNullOrEmpty(name));
    }

    private static int FindPosition(string name, string[] parameterNames)
    {
        if (!string.IsNullOrEmpty(name))
        {
            for (var index = 0; index < parameterNames.Length; index++)
            {
                if (string.Equals(parameterNames[index], name, StringComparison.Ordinal))
                    return index;
            }
        }

        return -1;
    }

    private static string[] GetParameters(MemberInfo member)
    {
        return (member as MethodBase)?.GetParameters().Select(parameter => parameter.Name ?? string.Empty).ToArray() ?? Array.Empty<string>();
    }

    private static string[] GetTypeParameters(MemberInfo member)
    {
        if (member is MethodInfo method)
            return method.IsGenericMethod ? method.GetGenericArguments().Select(argument => argument.Name).ToArray() : Array.Empty<string>();
        if (member is Type type)
            return type.IsGenericType ? type.GetGenericArguments().Select(argument => argument.Name).ToArray() : Array.Empty<string>();
        return Array.Empty<string>();
    }

    private static InvalidOperationException Diagnostic(XmlCommentMember member, XElement element, string message)
    {
        return XmlCommentsDocumentBuilder.CreateDiagnostic(member.Path, element, $"{message} Member '{member.Name}'.");
    }

    private sealed class XmlCommentMemberIndex
    {
        private readonly Dictionary<string, MemberInfo> _byName = new Dictionary<string, MemberInfo>(StringComparer.Ordinal);

        public XmlCommentMemberIndex(IEnumerable<Assembly> assemblies)
        {
            foreach (var assembly in assemblies)
            {
                foreach (var type in GetLoadableTypes(assembly))
                {
                    Add(XmlCommentsNodeNameHelper.GetMemberNameForType(type), type);
                    foreach (var member in type.GetMembers(DeclaredMembers))
                    {
                        if (member is MethodInfo method)
                            Add(XmlCommentsNodeNameHelper.GetMemberNameForMethod(method), method);
                        else if (member is PropertyInfo || member is FieldInfo)
                            Add(XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(member), member);
                    }
                }
            }
        }

        public bool TryGet(string name, out MemberInfo member) => _byName.TryGetValue(name, out member);

        public MemberInfo GetMemberOrNull(string name) => _byName.TryGetValue(name, out var member) ? member : null;

        public IEnumerable<string> GetInheritedMemberNames(MemberInfo member)
        {
            foreach (var inherited in GetInheritedMembers(member))
            {
                var name = GetMemberName(inherited);
                if (!string.IsNullOrEmpty(name))
                    yield return name;
            }
        }

        private void Add(string name, MemberInfo member)
        {
            if (!string.IsNullOrEmpty(name) && !_byName.ContainsKey(name))
                _byName.Add(name, member);
        }

        private static IEnumerable<Type> GetLoadableTypes(Assembly assembly)
        {
            try
            {
                return assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException exception)
            {
                return exception.Types.Where(type => type != null);
            }
        }

        private static string GetMemberName(MemberInfo member)
        {
            member = NormalizeToDocumentationDefinition(member);
            if (member is Type type)
                return XmlCommentsNodeNameHelper.GetMemberNameForType(type);
            if (member is MethodInfo method)
                return XmlCommentsNodeNameHelper.GetMemberNameForMethod(method);
            if (member is PropertyInfo || member is FieldInfo)
                return XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(member);
            return null;
        }

        private static MemberInfo NormalizeToDocumentationDefinition(MemberInfo member)
        {
            if (member is Type type)
                return type.IsGenericType && !type.IsGenericTypeDefinition ? type.GetGenericTypeDefinition() : type;

            if (member is MethodInfo method && method.IsGenericMethod && !method.IsGenericMethodDefinition)
                member = method.GetGenericMethodDefinition();

            var declaringType = member.DeclaringType;
            if (declaringType == null || !declaringType.IsGenericType || declaringType.IsGenericTypeDefinition)
                return member;

            var genericDefinition = declaringType.GetGenericTypeDefinition();
            IEnumerable<MemberInfo> candidates;
            if (member is MethodInfo)
                candidates = genericDefinition.GetMethods(DeclaredMembers);
            else if (member is PropertyInfo)
                candidates = genericDefinition.GetProperties(DeclaredMembers);
            else if (member is FieldInfo)
                candidates = genericDefinition.GetFields(DeclaredMembers);
            else if (member is EventInfo)
                candidates = genericDefinition.GetEvents(DeclaredMembers);
            else
                return member;

            try
            {
                return candidates.FirstOrDefault(candidate => candidate.MetadataToken == member.MetadataToken &&
                    candidate.Module == member.Module) ?? member;
            }
            catch (InvalidOperationException)
            {
                return member;
            }
        }

        private static IEnumerable<MemberInfo> GetInheritedMembers(MemberInfo member)
        {
            if (member is Type type)
            {
                if (type.BaseType != null)
                    yield return type.BaseType;
                foreach (var interfaceType in type.GetInterfaces().OrderBy(candidate => candidate.FullName, StringComparer.Ordinal))
                    yield return interfaceType;
                yield break;
            }

            var declaringType = member.DeclaringType;
            if (declaringType == null)
                yield break;

            for (var baseType = declaringType.BaseType; baseType != null; baseType = baseType.BaseType)
            {
                foreach (var inherited in FindMatchingMembers(baseType, member))
                    yield return inherited;
            }

            foreach (var inherited in FindInterfaceMembers(declaringType, member))
                yield return inherited;
        }

        private static IEnumerable<MemberInfo> FindMatchingMembers(Type type, MemberInfo member)
        {
            if (member is MethodInfo method)
                return type.GetMethods(DeclaredMembers).Where(candidate => SameMethodSignature(method, candidate));
            if (member is PropertyInfo property)
                return type.GetProperties(DeclaredMembers).Where(candidate => SamePropertySignature(property, candidate));
            if (member is EventInfo eventInfo)
                return type.GetEvents(DeclaredMembers).Where(candidate => string.Equals(candidate.Name, eventInfo.Name, StringComparison.Ordinal));
            return Enumerable.Empty<MemberInfo>();
        }

        private static IEnumerable<MemberInfo> FindInterfaceMembers(Type declaringType, MemberInfo member)
        {
            var interfaces = declaringType.GetInterfaces().OrderBy(type => type.FullName, StringComparer.Ordinal);
            foreach (var interfaceType in interfaces)
            {
                if (declaringType.IsInterface)
                {
                    foreach (var inherited in FindMatchingMembers(interfaceType, member))
                        yield return inherited;
                    continue;
                }

                InterfaceMapping map;
                try
                {
                    map = declaringType.GetInterfaceMap(interfaceType);
                }
                catch (ArgumentException)
                {
                    continue;
                }
                catch (NotSupportedException)
                {
                    continue;
                }

                for (var index = 0; index < map.TargetMethods.Length; index++)
                {
                    var target = map.TargetMethods[index];
                    if (!MatchesImplementation(member, target))
                        continue;

                    var interfaceMethod = map.InterfaceMethods[index];
                    if (member is MethodInfo)
                        yield return interfaceMethod;
                    else if (member is PropertyInfo)
                    {
                        var property = interfaceType.GetProperties().FirstOrDefault(candidate =>
                            candidate.GetMethod == interfaceMethod || candidate.SetMethod == interfaceMethod);
                        if (property != null)
                            yield return property;
                    }
                    else if (member is EventInfo)
                    {
                        var eventInfo = interfaceType.GetEvents().FirstOrDefault(candidate =>
                            candidate.AddMethod == interfaceMethod || candidate.RemoveMethod == interfaceMethod);
                        if (eventInfo != null)
                            yield return eventInfo;
                    }
                }
            }
        }

        private static bool MatchesImplementation(MemberInfo member, MethodInfo target)
        {
            if (member is MethodInfo method)
                return method.Equals(target) || method.GetBaseDefinition().Equals(target.GetBaseDefinition());
            if (member is PropertyInfo property)
                return property.GetMethod?.Equals(target) == true || property.SetMethod?.Equals(target) == true;
            if (member is EventInfo eventInfo)
                return eventInfo.AddMethod?.Equals(target) == true || eventInfo.RemoveMethod?.Equals(target) == true;
            return false;
        }

        private static bool SameMethodSignature(MethodInfo left, MethodInfo right)
        {
            if (!string.Equals(left.Name, right.Name, StringComparison.Ordinal) ||
                left.GetGenericArguments().Length != right.GetGenericArguments().Length)
                return false;

            var leftParameters = left.GetParameters();
            var rightParameters = right.GetParameters();
            if (leftParameters.Length != rightParameters.Length)
                return false;

            for (var index = 0; index < leftParameters.Length; index++)
            {
                if (!SameParameterType(leftParameters[index].ParameterType, rightParameters[index].ParameterType))
                    return false;
            }

            return true;
        }

        private static bool SamePropertySignature(PropertyInfo left, PropertyInfo right)
        {
            if (!string.Equals(left.Name, right.Name, StringComparison.Ordinal) ||
                !SameParameterType(left.PropertyType, right.PropertyType))
                return false;

            var leftParameters = left.GetIndexParameters();
            var rightParameters = right.GetIndexParameters();
            if (leftParameters.Length != rightParameters.Length)
                return false;
            for (var index = 0; index < leftParameters.Length; index++)
            {
                if (!SameParameterType(leftParameters[index].ParameterType, rightParameters[index].ParameterType))
                    return false;
            }

            return true;
        }

        private static bool SameParameterType(Type left, Type right)
        {
            if (left == right)
                return true;
            if (left.IsByRef || right.IsByRef)
                return left.IsByRef && right.IsByRef && SameParameterType(left.GetElementType(), right.GetElementType());
            if (left.IsPointer || right.IsPointer)
                return left.IsPointer && right.IsPointer && SameParameterType(left.GetElementType(), right.GetElementType());
            if (left.IsArray || right.IsArray)
                return left.IsArray && right.IsArray && left.GetArrayRank() == right.GetArrayRank() &&
                       SameParameterType(left.GetElementType(), right.GetElementType());
            if (left.IsGenericParameter || right.IsGenericParameter)
                return left.IsGenericParameter && right.IsGenericParameter &&
                       left.GenericParameterPosition == right.GenericParameterPosition &&
                       (left.DeclaringMethod == null) == (right.DeclaringMethod == null);
            if (!left.IsGenericType || !right.IsGenericType || left.GetGenericTypeDefinition() != right.GetGenericTypeDefinition())
                return false;
            var leftArguments = left.GetGenericArguments();
            var rightArguments = right.GetGenericArguments();
            if (leftArguments.Length != rightArguments.Length)
                return false;
            for (var index = 0; index < leftArguments.Length; index++)
            {
                if (!SameParameterType(leftArguments[index], rightArguments[index]))
                    return false;
            }
            return true;
        }
    }
}
