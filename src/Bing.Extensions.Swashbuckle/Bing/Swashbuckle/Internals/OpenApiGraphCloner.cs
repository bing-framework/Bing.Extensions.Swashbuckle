using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Expressions;
using Microsoft.OpenApi.Models;

namespace Bing.Swashbuckle.Internals;

/// <summary>只复制已知 OpenAPI 模型及容器；引用映射保留共享/循环结构，未知节点交给调用方回退。</summary>
internal static class OpenApiGraphCloner
{
    private static readonly ConcurrentDictionary<Type, Plan> Plans = new();
    private static readonly MethodInfo ShallowCopy = typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly HashSet<Type> ImmutablePrimitives = new()
    {
        typeof(OpenApiBoolean), typeof(OpenApiInteger), typeof(OpenApiLong), typeof(OpenApiFloat), typeof(OpenApiDouble),
        typeof(OpenApiString), typeof(OpenApiPassword), typeof(OpenApiDate), typeof(OpenApiDateTime), typeof(OpenApiNull)
    };

    internal static bool TryClone(OpenApiDocument source, out OpenApiDocument result)
    {
        try { result = (OpenApiDocument)new Context().Copy(source, 0); return true; }
        catch (UnsupportedNodeException) { result = null; return false; }
    }

    private sealed class Context
    {
        private readonly Dictionary<object, object> _copies = new(IdentityComparer.Instance);

        public object Copy(object source, int depth)
        {
            if (source == null || source is string || source is Uri) return source;
            var type = source.GetType();
            // 仅明确的不可变值可共享；自定义结构体可能持有可变引用，不能直接返回。
            if (type.IsEnum || type.IsPrimitive || source is decimal || source is DateTime || source is DateTimeOffset || source is TimeSpan || source is Guid)
                return source;
            if (_copies.TryGetValue(source, out var existing)) return existing;
            if (depth > 256) throw new UnsupportedNodeException();
            object target;
            if (source is OpenApiUnsignedLong number) target = new OpenApiUnsignedLong(number.Value);
            else if (ImmutablePrimitives.Contains(type)) target = ShallowCopy.Invoke(source, null);
            else if (type == typeof(byte[])) target = ((byte[])source).Clone();
            else if (type == typeof(OpenApiByte)) target = new OpenApiByte((byte[])Copy(((OpenApiByte)source).Value, depth + 1));
            else if (type == typeof(OpenApiBinary)) target = new OpenApiBinary((byte[])Copy(((OpenApiBinary)source).Value, depth + 1));
            else if (source is RuntimeExpression expression && type.Assembly == typeof(OpenApiDocument).Assembly)
                target = RuntimeExpression.Build(expression.Expression);
            else if (source is HashSet<string> set && type == typeof(HashSet<string>))
            {
                if (!Equals(set.Comparer, EqualityComparer<string>.Default) && !Equals(set.Comparer, StringComparer.Ordinal) && !Equals(set.Comparer, StringComparer.OrdinalIgnoreCase))
                    throw new UnsupportedNodeException();
                target = new HashSet<string>(set, set.Comparer);
            }
            else
            {
                var knownModel = type.Assembly == typeof(OpenApiDocument).Assembly && type.Namespace == "Microsoft.OpenApi.Models";
                var knownContainer = type == typeof(OpenApiObject) || type == typeof(OpenApiArray) ||
                    type.IsGenericType && (type.GetGenericTypeDefinition() == typeof(Dictionary<,>) || type.GetGenericTypeDefinition() == typeof(List<>));
                if (!knownModel && !knownContainer) throw new UnsupportedNodeException();
                var plan = Plans.GetOrAdd(type, CreatePlan);
                target = plan.Create();
                _copies.Add(source, target);
                if (source is IDictionary dictionary)
                {
                    // Reader 产生标准 comparer；自定义 comparer 的字典不在候选路径中猜测其等价性。
                    if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Dictionary<,>))
                    {
                        var comparer = type.GetProperty("Comparer").GetValue(source);
                        var targetComparer = type.GetProperty("Comparer").GetValue(target);
                        if (!Equals(comparer, targetComparer)) throw new UnsupportedNodeException();
                    }
                    var destination = (IDictionary)target;
                    foreach (DictionaryEntry pair in dictionary)
                        destination.Add(Copy(pair.Key, depth + 1), Copy(pair.Value, depth + 1));
                }
                else if (source is IList list)
                {
                    var destination = (IList)target;
                    foreach (var item in list) destination.Add(Copy(item, depth + 1));
                }
                foreach (var property in plan.Properties)
                    property.Set(target, Copy(property.Get(source), depth + 1));
                return target;
            }
            _copies.Add(source, target);
            return target;
        }
    }

    private static Plan CreatePlan(Type type)
    {
        var constructor = type.GetConstructor(Type.EmptyTypes);
        if (constructor == null) throw new UnsupportedNodeException();
        var source = Expression.Parameter(typeof(object), "source");
        var value = Expression.Parameter(typeof(object), "value");
        var properties = type.GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(property => property.GetIndexParameters().Length == 0 && property.GetMethod?.IsPublic == true && property.SetMethod?.IsPublic == true &&
                // 容器 Capacity 是实现细节，不复制多余的保留空间。
                property.Name != "Capacity")
            .Select(property =>
            {
                var access = Expression.Property(Expression.Convert(source, type), property);
                return new Property
                {
                    Get = Expression.Lambda<Func<object, object>>(Expression.Convert(access, typeof(object)), source).Compile(),
                    Set = Expression.Lambda<Action<object, object>>(Expression.Assign(access, Expression.Convert(value, property.PropertyType)), source, value).Compile()
                };
            }).ToArray();
        return new Plan
        {
            Create = Expression.Lambda<Func<object>>(Expression.Convert(Expression.New(constructor), typeof(object))).Compile(),
            Properties = properties
        };
    }

    private sealed class Plan { public Func<object> Create; public Property[] Properties; }
    private sealed class Property { public Func<object, object> Get; public Action<object, object> Set; }
    private sealed class UnsupportedNodeException : Exception { }
    private sealed class IdentityComparer : IEqualityComparer<object>
    {
        public static readonly IdentityComparer Instance = new();
        public new bool Equals(object x, object y) => ReferenceEquals(x, y);
        public int GetHashCode(object obj) => RuntimeHelpers.GetHashCode(obj);
    }
}
