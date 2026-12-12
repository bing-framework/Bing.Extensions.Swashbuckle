using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Bing.Swashbuckle.XmlComments;

// 比较声明的流分析契约，不执行特性，也不从实现代码推测更强或更弱的保证。
internal static class XmlNullableFlowContract
{
    public static bool Equivalent(MethodInfo source, MethodInfo destination) =>
        TryRead(source, out var left) && TryRead(destination, out var right) && left.SetEquals(right);

    private static bool TryRead(MethodInfo method, out HashSet<string> facts)
    {
        facts = new HashSet<string>(StringComparer.Ordinal);
        var parameters = method.GetParameters();
        if (!Add(method.GetCustomAttributesData(), "method", parameters, facts) ||
            !Add(method.ReturnParameter.GetCustomAttributesData(), "return", parameters, facts))
            return false;
        foreach (var parameter in parameters)
        {
            if (!Add(parameter.GetCustomAttributesData(), "parameter" + parameter.Position, parameters, facts))
                return false;
        }

        // MethodSemantics 与 SpecialName 相互独立。属性输入约束属于 setter 最后一个参数，输出属于 getter 返回值。
        foreach (var property in method.DeclaringType.GetProperties(BindingFlags.Public | BindingFlags.NonPublic |
                     BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static))
        {
            var getter = IsAccessor(property.GetGetMethod(true), method);
            if (!getter && !IsAccessor(property.GetSetMethod(true), method))
                continue;
            var slot = getter ? "return" : "parameter" + (parameters.Length - 1);
            if (!Add(property.GetCustomAttributesData(), slot, parameters, facts, getter))
                return false;
        }
        return true;
    }

    private static bool IsAccessor(MethodInfo accessor, MethodInfo method) =>
        accessor != null && accessor.Module == method.Module && accessor.MetadataToken == method.MetadataToken;

    private static bool Add(IList<CustomAttributeData> attributes, string slot, ParameterInfo[] parameters,
        HashSet<string> facts, bool? getter = null)
    {
        foreach (var attribute in attributes)
        {
            if (attribute.AttributeType.Namespace != "System.Diagnostics.CodeAnalysis")
                continue;
            var name = attribute.AttributeType.Name;
            var key = slot + ":" + name;
            var args = attribute.ConstructorArguments;
            switch (name)
            {
                case "AllowNullAttribute":
                case "DisallowNullAttribute":
                    if (getter == true)
                        continue;
                    if (args.Count != 0 || !AddExclusive(facts, key, slot + ":" +
                        (name == "AllowNullAttribute" ? "DisallowNullAttribute" : "AllowNullAttribute")))
                        return false;
                    break;
                case "MaybeNullAttribute":
                case "NotNullAttribute":
                    if (getter == false)
                        continue;
                    if (args.Count != 0 || !AddExclusive(facts, key, slot + ":" +
                        (name == "MaybeNullAttribute" ? "NotNullAttribute" : "MaybeNullAttribute")))
                        return false;
                    break;
                case "DoesNotReturnAttribute":
                    if (args.Count != 0)
                        return false;
                    facts.Add(key);
                    break;
                case "NotNullWhenAttribute":
                case "MaybeNullWhenAttribute":
                case "DoesNotReturnIfAttribute":
                    if (args.Count != 1 || !(args[0].Value is bool condition))
                        return false;
                    facts.Add(key + ":" + condition);
                    break;
                case "NotNullIfNotNullAttribute":
                    if (args.Count != 1 || !(args[0].Value is string parameterName) || string.IsNullOrEmpty(parameterName))
                        return false;
                    var referenced = parameters.Where(p => p.Name == parameterName).ToArray();
                    if (referenced.Length != 1)
                        return false;
                    facts.Add(key + ":" + referenced[0].Position);
                    break;
                case "MemberNotNullAttribute":
                case "MemberNotNullWhenAttribute":
                    var conditional = name == "MemberNotNullWhenAttribute";
                    if (args.Count != (conditional ? 2 : 1) || conditional && !(args[0].Value is bool))
                        return false;
                    if (conditional)
                        key += ":" + args[0].Value;
                    var members = args[args.Count - 1].Value;
                    if (members is string single && single.Length > 0)
                        facts.Add(key + ":" + single);
                    else if (members is IList<CustomAttributeTypedArgument> list && list.Count > 0)
                    {
                        foreach (var item in list)
                        {
                            if (!(item.Value is string member) || string.IsNullOrEmpty(member))
                                return false;
                            facts.Add(key + ":" + member);
                        }
                    }
                    else
                        return false;
                    break;
                default:
                    continue;
            }
            if (attribute.NamedArguments.Count != 0)
                return false;
        }
        return true;
    }

    private static bool AddExclusive(HashSet<string> facts, string key, string opposite)
    {
        if (facts.Contains(opposite))
            return false;
        facts.Add(key);
        return true;
    }
}
