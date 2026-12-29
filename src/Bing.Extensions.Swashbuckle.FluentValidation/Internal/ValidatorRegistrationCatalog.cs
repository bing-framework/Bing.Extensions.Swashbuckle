using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;

namespace Bing.Swashbuckle.FluentValidation.Internal;

internal sealed class ValidatorRegistrationCatalog
{
    private readonly ServiceDescriptor[] _registrations;

    internal ValidatorRegistrationCatalog(IEnumerable<ServiceDescriptor> registrations)
        => _registrations = registrations.ToArray();

    /// <summary>
    /// 确定最后一次无键注册的验证器实现类型。
    /// </summary>
    /// <param name="serviceType">模型对应的验证器接口。</param>
    /// <returns>注册的实现类型，未注册或仅能通过工厂确定时返回 null。</returns>
    internal Type LastImplementationType(Type serviceType)
    {
        for (var index = _registrations.Length - 1; index >= 0; index--)
        {
            var registration = _registrations[index];
            if (registration.ServiceType != serviceType) continue;
#if NET8_0_OR_GREATER
            if (registration.IsKeyedService) continue;
#endif
            // 接口工厂不声明返回实现类型，不能通过执行工厂来猜测。
            return registration.ImplementationType ?? registration.ImplementationInstance?.GetType();
        }
        return null;
    }
}
