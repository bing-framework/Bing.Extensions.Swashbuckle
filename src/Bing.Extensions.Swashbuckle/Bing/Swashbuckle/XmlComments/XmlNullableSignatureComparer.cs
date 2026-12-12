using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Runtime.CompilerServices;

namespace Bing.Swashbuckle.XmlComments;

// 此比较只参与多重接口绑定的文档消歧，不改变 CLR 签名或运行时分派。
internal static class XmlNullableSignatureComparer
{
    private const string CompilerServices = "System.Runtime.CompilerServices";
    private const string NullableAttributeName = CompilerServices + ".NullableAttribute";
    private const string NullableContextName = CompilerServices + ".NullableContextAttribute";
    private const string NullablePublicOnlyName = CompilerServices + ".NullablePublicOnlyAttribute";
    private static readonly ConditionalWeakTable<Module, ModuleMetadata> Metadata = new ConditionalWeakTable<Module, ModuleMetadata>();

    public static bool SameMethod(MethodInfo source, MethodInfo destination)
    {
        try { return SameMethodCore(source, destination); }
        catch (Exception error) when (IsMetadataUnavailable(error)) { return false; }
    }

    private static bool SameMethodCore(MethodInfo source, MethodInfo destination)
    {
        var sourceBinding = source.DeclaringType;
        var destinationOwner = destination.DeclaringType;
        if (!TryGetDefinition(source, out source) || !TryGetDefinition(destination, out destination) ||
            !MetadataIsVisible(source) || !MetadataIsVisible(destination) ||
            !TryGetContext(source, out var sourceContext) || !TryGetContext(destination, out var destinationContext) ||
            !TryGetDirectBinding(destinationOwner, sourceBinding, source.DeclaringType, out var annotatedBindings))
            return false;

        if (!XmlNullableFlowContract.Equivalent(source, destination))
            return false;

        if (!SameParameter(source.ReturnParameter, sourceContext, destination.ReturnParameter, destinationContext, annotatedBindings))
            return false;
        var sourceParameters = source.GetParameters();
        var destinationParameters = destination.GetParameters();
        if (sourceParameters.Length != destinationParameters.Length)
            return false;
        for (var index = 0; index < sourceParameters.Length; index++)
        {
            if (!SameParameter(sourceParameters[index], sourceContext, destinationParameters[index], destinationContext, annotatedBindings))
                return false;
        }

        var sourceArguments = source.GetGenericArguments();
        var destinationArguments = destination.GetGenericArguments();
        if (sourceArguments.Length != destinationArguments.Length)
            return false;
        for (var index = 0; index < sourceArguments.Length; index++)
        {
            if (!TryReadAttribute(sourceArguments[index].GetCustomAttributesData(), out var sourceFlags) ||
                !TryReadAttribute(destinationArguments[index].GetCustomAttributesData(), out var destinationFlags) ||
                !SingleFlag(sourceFlags, sourceContext, out var sourceFlag) ||
                !SingleFlag(destinationFlags, destinationContext, out var destinationFlag) || sourceFlag != destinationFlag)
                return false;
        }
        return true;
    }

    public static bool SameConstraint(Type binding, Type sourceParameter, int sourceIndex, Type sourceConstraint,
        Type destinationParameter, int destinationIndex, Type destinationConstraint)
    {
        try { return SameConstraintCore(binding, sourceParameter, sourceIndex, sourceConstraint, destinationParameter, destinationIndex, destinationConstraint); }
        catch (Exception error) when (IsMetadataUnavailable(error)) { return false; }
    }

    private static bool SameConstraintCore(Type binding, Type sourceParameter, int sourceIndex, Type sourceConstraint,
        Type destinationParameter, int destinationIndex, Type destinationConstraint)
    {
        if (!(sourceParameter.DeclaringMethod is MethodInfo sourceMethod) ||
            !(destinationParameter.DeclaringMethod is MethodInfo destinationMethod) ||
            !TryGetDefinition(sourceMethod, out sourceMethod) || !TryGetDefinition(destinationMethod, out destinationMethod) ||
            !TryGetContext(sourceMethod, out var sourceContext) || !TryGetContext(destinationMethod, out var destinationContext) ||
            !TryGetDirectBinding(destinationMethod.DeclaringType, binding, sourceMethod.DeclaringType, out var bindings))
            return false;

        var sourceResult = Metadata.GetValue(sourceParameter.Module, module => new ModuleMetadata(module)).GetConstraints(sourceParameter);
        var destinationResult = Metadata.GetValue(destinationParameter.Module, module => new ModuleMetadata(module)).GetConstraints(destinationParameter);
        if (!sourceResult.Success || !destinationResult.Success || sourceIndex >= sourceResult.Items.Length || destinationIndex >= destinationResult.Items.Length)
            return false;
        var sourceEntry = sourceResult.Items[sourceIndex];
        var destinationEntry = destinationResult.Items[destinationIndex];
        if (!ResolvesTo(sourceParameter.Module, sourceEntry.TypeToken, sourceMethod, sourceConstraint) ||
            !ResolvesTo(destinationParameter.Module, destinationEntry.TypeToken, destinationMethod, destinationConstraint))
            return false;

        return SameTypes(sourceConstraint, new FlagReader(sourceEntry.Flags, sourceContext),
            destinationConstraint, new FlagReader(destinationEntry.Flags, destinationContext), bindings);
    }

    private static bool SameParameter(ParameterInfo source, byte sourceContext, ParameterInfo destination, byte destinationContext,
        Dictionary<Type, NullableNode> annotatedBindings)
    {
        return TryReadAttribute(source.GetCustomAttributesData(), out var sourceFlags) &&
               TryReadAttribute(destination.GetCustomAttributesData(), out var destinationFlags) &&
               SameTypes(source.ParameterType, new FlagReader(sourceFlags, sourceContext),
                   destination.ParameterType, new FlagReader(destinationFlags, destinationContext), annotatedBindings);
    }

    private static bool IsMetadataUnavailable(Exception error) =>
        error is IOException || error is UnauthorizedAccessException || error is TypeLoadException ||
        error is ReflectionTypeLoadException || error is CustomAttributeFormatException || error is BadImageFormatException ||
        error is NotSupportedException || error is InvalidOperationException || error is ArgumentException;

    private static bool SameTypes(Type source, FlagReader sourceFlags, Type destination, FlagReader destinationFlags,
        Dictionary<Type, NullableNode> bindings)
    {
        return NullableNode.TryRead(source, sourceFlags, out var left) && sourceFlags.AtEnd &&
               NullableNode.TryRead(destination, destinationFlags, out var right) && destinationFlags.AtEnd &&
               left.Matches(right, bindings);
    }

    // 标记按编译器的先序顺序读取。替换只作用于来源声明节点，实参内部的类型参数属于目标接口。
    private sealed class NullableNode
    {
        private readonly Type _type;
        private readonly byte _flag;
        private readonly NullableNode[] _children;

        private NullableNode(Type type, byte flag, NullableNode[] children)
        {
            _type = type;
            _flag = flag;
            _children = children;
        }

        public static bool TryRead(Type type, FlagReader flags, out NullableNode node)
        {
            node = null;
            byte flag = 0;
            var wrapper = type.IsByRef || type.IsPointer;
            var generic = type.IsGenericType;
            var consumesFlag = !wrapper && (generic ? type.GetGenericTypeDefinition() != typeof(Nullable<>) : !type.IsValueType);
            if (consumesFlag && !flags.TryNext(out flag))
                return false;
            var arguments = type.HasElementType ? new[] { type.GetElementType() } :
                generic ? type.GetGenericArguments() : Type.EmptyTypes;
            var children = arguments.Length == 0 ? Array.Empty<NullableNode>() : new NullableNode[arguments.Length];
            for (var index = 0; index < arguments.Length; index++)
            {
                if (!TryRead(arguments[index], flags, out children[index]))
                    return false;
            }
            node = new NullableNode(type, flag, children);
            return true;
        }

        public bool Bind(Type definition, out Dictionary<Type, NullableNode> bindings)
        {
            bindings = null;
            if (_flag == 2)
                return false;
            if (!_type.IsGenericType)
                return _type == definition;
            if (_type.GetGenericTypeDefinition() != definition)
                return false;

            var parameters = definition.GetGenericArguments();
            var annotated = _children.Any(child => child.ContainsNullable);
            if (annotated && _children.Any(child => child.ContainsUnknownReference))
                return false;
            bindings = new Dictionary<Type, NullableNode>();
            for (var index = 0; index < parameters.Length; index++)
                bindings.Add(parameters[index], _children[index]);
            return true;
        }

        private bool ContainsNullable => _flag == 2 || _children.Any(child => child.ContainsNullable);
        private bool ContainsUnknownReference => _flag == 0 && !_type.IsValueType && !_type.IsByRef && !_type.IsPointer &&
            !(_type.IsGenericParameter && (_type.GenericParameterAttributes & GenericParameterAttributes.NotNullableValueTypeConstraint) != 0) ||
            _children.Any(child => child.ContainsUnknownReference);

        public bool Matches(NullableNode other, Dictionary<Type, NullableNode> bindings, byte? rootFlag = null)
        {
            if (_type.IsGenericParameter && bindings != null && bindings.TryGetValue(_type, out var actual))
            {
                // T? 仅影响被替换类型的根；T 保留实参已有的可空性，未知声明不能证明带注解的替换。
                if (_flag == 0 && actual.ContainsNullable)
                    return false;
                var reference = !actual._type.IsValueType;
                var combined = !reference ? actual._flag : _flag == 2 ? (byte)2 :
                    _flag == 0 || actual._flag == 0 ? (byte)0 : actual._flag;
                return actual.Matches(other, null, combined);
            }
            if ((rootFlag ?? _flag) != other._flag || _children.Length != other._children.Length)
                return false;
            if (_type.IsGenericParameter || other._type.IsGenericParameter)
                return _type == other._type || _type.IsGenericParameter && other._type.IsGenericParameter &&
                       _type.DeclaringMethod != null && other._type.DeclaringMethod != null &&
                       _type.GenericParameterPosition == other._type.GenericParameterPosition;
            if (!SameShape(_type, other._type))
                return false;
            for (var index = 0; index < _children.Length; index++)
            {
                if (!_children[index].Matches(other._children[index], bindings))
                    return false;
            }
            return true;
        }

        private static bool SameShape(Type left, Type right)
        {
            if (left.IsGenericType)
                return right.IsGenericType && left.GetGenericTypeDefinition() == right.GetGenericTypeDefinition();
            if (left.IsArray)
                return right.IsArray && left.GetArrayRank() == right.GetArrayRank() &&
                       (left == left.GetElementType().MakeArrayType()) == (right == right.GetElementType().MakeArrayType());
            if (left.IsByRef || left.IsPointer)
                return left.IsByRef == right.IsByRef && left.IsPointer == right.IsPointer;
            return left == right;
        }
    }

    private static bool TryGetDirectBinding(Type destination, Type binding, Type sourceDefinition,
        out Dictionary<Type, NullableNode> annotatedBindings)
    {
        annotatedBindings = null;
        // NullableContext 属于接口声明而不是访问器；重声明所继承的构造接口必须能从该接口直接证明。
        if (!TryGetTypeContext(destination, out var typeContext))
            return false;
        var definition = destination.IsGenericType ? destination.GetGenericTypeDefinition() : destination;
        var result = Metadata.GetValue(definition.Module, module => new ModuleMetadata(module)).GetInterfaces(definition);
        if (!result.Success)
            return false;
        MetadataEntry selected = null;
        Type definitionBinding = null;
        foreach (var entry in result.Items)
        {
            if (!TryResolveType(definition.Module, entry.TypeToken, destination.GetGenericArguments(), Type.EmptyTypes, out var actual) || actual != binding)
                continue;
            if (selected != null || !TryResolveType(definition.Module, entry.TypeToken, definition.GetGenericArguments(), Type.EmptyTypes, out definitionBinding))
                return false;
            selected = entry;
        }
        if (selected == null)
            return false;

        var flags = new FlagReader(selected.Flags, typeContext);
        return NullableNode.TryRead(definitionBinding, flags, out var root) && flags.AtEnd &&
               root.Bind(sourceDefinition, out annotatedBindings);
    }

    private static bool TryGetDefinition(MethodInfo method, out MethodInfo definition)
    {
        definition = method;
        var owner = method.DeclaringType;
        if (owner == null)
            return false;
        if (!owner.IsGenericType || owner.IsGenericTypeDefinition)
            return true;
        try
        {
            definition = owner.GetGenericTypeDefinition().GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .SingleOrDefault(candidate => candidate.Module == method.Module && candidate.MetadataToken == method.MetadataToken);
            return definition != null;
        }
        catch (InvalidOperationException) { return false; }
        catch (NotSupportedException) { return false; }
    }

    private static bool MetadataIsVisible(MethodInfo method)
    {
        return method.DeclaringType.IsVisible || !method.Module.GetCustomAttributesData().Any(attribute => attribute.AttributeType.FullName == NullablePublicOnlyName);
    }

    private static bool TryGetContext(MethodInfo method, out byte context)
    {
        if (!TryReadContext(method.GetCustomAttributesData(), out var value))
        {
            context = 0;
            return false;
        }
        if (value.HasValue)
        {
            context = value.Value;
            return true;
        }
        return TryGetTypeContext(method.DeclaringType, out context);
    }

    private static bool TryGetTypeContext(Type type, out byte context)
    {
        for (; type != null; type = type.DeclaringType)
        {
            if (!TryReadContext(type.GetCustomAttributesData(), out var value))
            {
                context = 0;
                return false;
            }
            if (value.HasValue)
            {
                context = value.Value;
                return true;
            }
        }
        context = 0;
        return true;
    }

    private static bool TryReadContext(IList<CustomAttributeData> attributes, out byte? context)
    {
        context = null;
        foreach (var attribute in attributes.Where(item => item.AttributeType.FullName == NullableContextName))
        {
            if (context.HasValue || attribute.ConstructorArguments.Count != 1 ||
                !(attribute.ConstructorArguments[0].Value is byte value) || value > 2)
                return false;
            context = value;
        }
        return true;
    }

    private static bool TryReadAttribute(IList<CustomAttributeData> attributes, out byte[] flags)
    {
        flags = null;
        foreach (var attribute in attributes.Where(item => item.AttributeType.FullName == NullableAttributeName))
        {
            if (flags != null || attribute.ConstructorArguments.Count != 1)
                return false;
            var value = attribute.ConstructorArguments[0].Value;
            if (value is byte single)
                flags = new[] { single };
            else if (value is IEnumerable<CustomAttributeTypedArgument> elements)
            {
                var values = elements.ToArray();
                if (values.Length == 0 || values.Length > 1024 || values.Any(item => !(item.Value is byte)))
                    return false;
                flags = values.Select(item => (byte)item.Value).ToArray();
            }
            else
                return false;
            if (flags.Any(flag => flag > 2))
                return false;
        }
        return true;
    }

    private static bool SingleFlag(byte[] flags, byte context, out byte flag)
    {
        flag = flags == null ? context : flags[0];
        return flags == null || flags.Length == 1;
    }

    private static bool ResolvesTo(Module module, int token, MethodInfo method, Type expected)
    {
        var typeArguments = method.DeclaringType.IsGenericType ? method.DeclaringType.GetGenericArguments() : Type.EmptyTypes;
        return TryResolveType(module, token, typeArguments, method.GetGenericArguments(), out var actual) && actual == expected;
    }

    private static bool TryResolveType(Module module, int token, Type[] typeArguments, Type[] methodArguments, out Type result)
    {
        try
        {
            result = module.ResolveType(token, typeArguments, methodArguments);
            return result != null;
        }
        catch (ArgumentException) { result = null; return false; }
        catch (InvalidOperationException) { result = null; return false; }
        catch (NotSupportedException) { result = null; return false; }
        catch (TypeLoadException) { result = null; return false; }
    }

    private sealed class FlagReader
    {
        private readonly byte[] _flags;
        private readonly byte _context;
        private int _position;

        public FlagReader(byte[] flags, byte context) { _flags = flags; _context = context; }
        public bool AtEnd => _flags == null || _flags.Length == 1 || _position == _flags.Length;
        public bool TryNext(out byte flag)
        {
            if (_flags == null) { flag = _context; return true; }
            if (_flags.Length == 1) { flag = _flags[0]; return true; }
            if (_position >= _flags.Length) { flag = 0; return false; }
            flag = _flags[_position++];
            return true;
        }
    }

    private sealed class MetadataEntry
    {
        public MetadataEntry(int typeToken, byte[] flags) { TypeToken = typeToken; Flags = flags; }
        public int TypeToken { get; }
        public byte[] Flags { get; }
    }

    private sealed class MetadataResult
    {
        public static readonly MetadataResult Unavailable = new MetadataResult(false, Array.Empty<MetadataEntry>());
        public MetadataResult(bool success, MetadataEntry[] items) { Success = success; Items = items; }
        public bool Success { get; }
        public MetadataEntry[] Items { get; }
    }

    private sealed class ModuleMetadata
    {
        private readonly Module _module;
        private readonly ConcurrentDictionary<int, MetadataResult> _interfaces = new ConcurrentDictionary<int, MetadataResult>();
        private readonly ConcurrentDictionary<int, MetadataResult> _constraints = new ConcurrentDictionary<int, MetadataResult>();
        public ModuleMetadata(Module module) { _module = module; }

        public MetadataResult GetInterfaces(Type type) => _interfaces.GetOrAdd(type.MetadataToken, ReadInterfaces);
        public MetadataResult GetConstraints(Type parameter) => _constraints.GetOrAdd(parameter.MetadataToken, ReadConstraints);

        private MetadataResult ReadInterfaces(int token) => Read(reader =>
        {
            var type = reader.GetTypeDefinition(MetadataTokens.TypeDefinitionHandle(token & 0x00ffffff));
            var entries = new List<MetadataEntry>();
            foreach (var handle in type.GetInterfaceImplementations())
            {
                var item = reader.GetInterfaceImplementation(handle);
                if (!TryReadMetadataFlags(reader, item.GetCustomAttributes(), out var flags))
                    return MetadataResult.Unavailable;
                entries.Add(new MetadataEntry(MetadataTokens.GetToken(item.Interface), flags));
            }
            return new MetadataResult(true, entries.ToArray());
        });

        private MetadataResult ReadConstraints(int token) => Read(reader =>
        {
            var parameter = reader.GetGenericParameter(MetadataTokens.GenericParameterHandle(token & 0x00ffffff));
            var entries = new List<MetadataEntry>();
            foreach (var handle in parameter.GetConstraints())
            {
                var item = reader.GetGenericParameterConstraint(handle);
                if (!TryReadMetadataFlags(reader, item.GetCustomAttributes(), out var flags))
                    return MetadataResult.Unavailable;
                entries.Add(new MetadataEntry(MetadataTokens.GetToken(item.Type), flags));
            }
            return new MetadataResult(true, entries.ToArray());
        });

        private MetadataResult Read(Func<MetadataReader, MetadataResult> read) =>
            XmlModuleMetadata.Read(_module, read, MetadataResult.Unavailable);
    }

    private static bool TryReadMetadataFlags(MetadataReader reader, CustomAttributeHandleCollection handles, out byte[] flags)
    {
        flags = null;
        foreach (var handle in handles)
        {
            var attribute = reader.GetCustomAttribute(handle);
            EntityHandle owner;
            BlobHandle signature;
            if (attribute.Constructor.Kind == HandleKind.MethodDefinition)
            {
                var method = reader.GetMethodDefinition((MethodDefinitionHandle)attribute.Constructor);
                owner = method.GetDeclaringType();
                signature = method.Signature;
            }
            else if (attribute.Constructor.Kind == HandleKind.MemberReference)
            {
                var method = reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor);
                owner = method.Parent;
                signature = method.Signature;
            }
            else
                continue;

            string name;
            string space;
            if (owner.Kind == HandleKind.TypeDefinition)
            {
                var type = reader.GetTypeDefinition((TypeDefinitionHandle)owner);
                name = reader.GetString(type.Name); space = reader.GetString(type.Namespace);
            }
            else if (owner.Kind == HandleKind.TypeReference)
            {
                var type = reader.GetTypeReference((TypeReferenceHandle)owner);
                name = reader.GetString(type.Name); space = reader.GetString(type.Namespace);
            }
            else
                continue;
            if (name != "NullableAttribute" || space != CompilerServices)
                continue;
            if (flags != null)
                return false;
            var constructor = reader.GetBlobBytes(signature);
            var blob = reader.GetBlobBytes(attribute.Value);
            if (blob.Length > 1032 || blob.Length < 5 || blob[0] != 1 || blob[1] != 0)
                return false;
            if (constructor.SequenceEqual(new byte[] { 0x20, 0x01, 0x01, 0x05 }) && blob.Length == 5 && blob[3] == 0 && blob[4] == 0)
                flags = new[] { blob[2] };
            else if (constructor.SequenceEqual(new byte[] { 0x20, 0x01, 0x01, 0x1d, 0x05 }) && blob.Length >= 8)
            {
                var count = BitConverter.ToInt32(blob, 2);
                if (count <= 0 || count > 1024 || blob.Length != count + 8 || blob[count + 6] != 0 || blob[count + 7] != 0)
                    return false;
                flags = blob.Skip(6).Take(count).ToArray();
            }
            else
                return false;
            if (flags.Any(flag => flag > 2))
                return false;
        }
        return true;
    }
}
