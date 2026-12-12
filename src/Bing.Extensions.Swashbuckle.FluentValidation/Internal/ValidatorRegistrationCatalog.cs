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

    internal Type LastImplementationType(Type serviceType)
    {
        for (var index = _registrations.Length - 1; index >= 0; index--)
        {
            var registration = _registrations[index];
            if (registration.ServiceType != serviceType) continue;
#if NET10_0_OR_GREATER
            if (registration.IsKeyedService) continue;
#endif
            // 接口工厂不声明返回实现类型，不能通过执行工厂来猜测。
            return registration.ImplementationType ?? registration.ImplementationInstance?.GetType();
        }
        return null;
    }
}
