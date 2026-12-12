using System.Globalization;
using System.Reflection;
using Bing.Swashbuckle;
using Xunit;

namespace Bing.Extensions.Swashbuckle.Tests;

public sealed class XmlNullableSignatureBoundaryTests
{
    [Fact]
    public void Missing_attribute_dependency_rejects_a_candidate_without_throwing()
    {
        var comparer = typeof(SwaggerXmlCommentsOptions).Assembly.GetType("Bing.Swashbuckle.XmlComments.XmlNullableSignatureComparer", throwOnError: true);
        var compare = comparer.GetMethod("SameMethod", BindingFlags.Public | BindingFlags.Static);
        var source = typeof(IXmlNullableSource<,>).GetMethod(nameof(IXmlNullableSource<object, object>.EqualParameter));
        var destination = typeof(IXmlNullableDestination<,>).GetMethod(nameof(IXmlNullableDestination<object, object>.EqualParameter));

        var result = compare.Invoke(null, new object[] { new MissingAttributeMethod(source), destination });

        Assert.Equal(false, result);
    }

    // 模拟真实程序集在读取其他自定义特性时，其特性程序集已经不可用。
    private sealed class MissingAttributeMethod : MethodInfo
    {
        private readonly MethodInfo _inner;
        public MissingAttributeMethod(MethodInfo inner) => _inner = inner;
        public override IList<CustomAttributeData> GetCustomAttributesData() => throw new FileNotFoundException("Attribute dependency unavailable");
        public override Type DeclaringType => _inner.DeclaringType;
        public override Type ReflectedType => _inner.ReflectedType;
        public override Module Module => _inner.Module;
        public override string Name => _inner.Name;
        public override MethodAttributes Attributes => _inner.Attributes;
        public override RuntimeMethodHandle MethodHandle => _inner.MethodHandle;
        public override Type ReturnType => _inner.ReturnType;
        public override ICustomAttributeProvider ReturnTypeCustomAttributes => _inner.ReturnTypeCustomAttributes;
        public override MethodInfo GetBaseDefinition() => _inner.GetBaseDefinition();
        public override MethodImplAttributes GetMethodImplementationFlags() => _inner.GetMethodImplementationFlags();
        public override ParameterInfo[] GetParameters() => _inner.GetParameters();
        public override object[] GetCustomAttributes(bool inherit) => _inner.GetCustomAttributes(inherit);
        public override object[] GetCustomAttributes(Type attributeType, bool inherit) => _inner.GetCustomAttributes(attributeType, inherit);
        public override bool IsDefined(Type attributeType, bool inherit) => _inner.IsDefined(attributeType, inherit);
        public override object Invoke(object obj, BindingFlags invokeAttr, Binder binder, object[] parameters, CultureInfo culture) =>
            _inner.Invoke(obj, invokeAttr, binder, parameters, culture);
    }
}
