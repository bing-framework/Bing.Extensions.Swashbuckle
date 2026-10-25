using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.AspNetCore.Mvc.Routing;

namespace Bing.Swashbuckle.Internals;

/// <summary>
/// 产生响应类型模型提供程序
/// </summary>
public class ProduceResponseTypeModelProvider : IApplicationModelProvider
{
    /// <summary>
    /// SwaggerEx 选项配置
    /// </summary>
    private readonly SwaggerExOptions _options;

    /// <summary>
    /// 初始化一个<see cref="ProduceResponseTypeModelProvider"/>类型的实例
    /// </summary>
    public ProduceResponseTypeModelProvider() : this(new SwaggerExOptions()) { }

    /// <summary>
    /// Initializes an instance with the configured Swagger options.
    /// </summary>
    /// <param name="options">Swagger options.</param>
    public ProduceResponseTypeModelProvider(SwaggerExOptions options)
    {
        _options = options;
    }

    /// <inheritdoc />
    public int Order => 3;

    /// <inheritdoc />
    public void OnProvidersExecuting(ApplicationModelProviderContext context)
    {
        if (_options?.GlobalResponseWrapperAction == null) return;
        foreach (var controller in context.Result.Controllers)
        {
            foreach (var action in controller.Actions)
            {
                var actionMethodReturnType = action.ActionMethod.ReturnType;
                if (!TryGetResponseType(actionMethodReturnType, out var responseType))
                    continue;

                _options.GlobalResponseWrapperAction(action, responseType, IsVoid(responseType));
            }
        }
    }

    private static bool TryGetResponseType(Type returnType, out Type responseType)
    {
        responseType = null;
        if (returnType == null)
            return false;

        if (returnType == typeof(void) || returnType == typeof(Task) || returnType == typeof(ValueTask))
        {
            responseType = returnType;
            return true;
        }

        if (returnType == typeof(ActionResult) || typeof(IActionResult).IsAssignableFrom(returnType))
            return false;

        if (returnType.IsGenericType)
        {
            var genericType = returnType.GetGenericTypeDefinition();
            if (genericType == typeof(ActionResult<>) || genericType == typeof(Task<>) || genericType == typeof(ValueTask<>))
                return TryGetResponseType(returnType.GetGenericArguments()[0], out responseType);
        }

        responseType = returnType;
        return true;
    }

    /// <summary>
    /// 是否无结果返回
    /// </summary>
    /// <param name="returnType">返回类型</param>
    private bool IsVoid(Type returnType)
    {
        // 返回 void 类型
        if (returnType == typeof(void))
            return true;
        if (returnType == typeof(Task))
            return true;
        if (returnType == typeof(ValueTask))
            return true;
        return false;
    }

    /// <inheritdoc />
    public void OnProvidersExecuted(ApplicationModelProviderContext context)
    {
    }
}
