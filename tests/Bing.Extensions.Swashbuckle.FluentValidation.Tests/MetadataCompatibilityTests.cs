using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Bing.Extensions.Swashbuckle.FluentValidation.Tests;

public class MetadataCompatibilityTests
{
    [Fact]
    public void Public_metadata_can_be_read_without_executing_rules_and_scoped_dependencies_are_released()
    {
        Assert.Equal(11, typeof(Bing.Swashbuckle.FluentValidation.SwaggerFluentValidationOptions).Assembly
            .GetReferencedAssemblies().Single(x => x.Name == "FluentValidation").Version.Major);
        var services = new ServiceCollection();
        services.AddScoped<Dependency>();
        services.AddScoped<IValidator<Model>, Validator>();
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        Dependency dependency;
        using (var scope = provider.CreateScope())
        {
            dependency = scope.ServiceProvider.GetRequiredService<Dependency>();
            var validator = scope.ServiceProvider.GetRequiredService<IValidator<Model>>();
            var rules = validator.CreateDescriptor().Rules.ToArray();
            Assert.Equal(2, rules.Length);
            Assert.Equal(nameof(Model.Name), rules[0].Member.Name);
            Assert.Equal(2, rules[0].Components.Count());
            Assert.True(rules[1].Components.Single().HasCondition);
            Assert.Equal(0, dependency.Calls);
        }
        Assert.True(dependency.Disposed);
#if FV12
        Assert.Equal(12, typeof(IValidator).Assembly.GetName().Version.Major);
#else
        Assert.Equal(11, typeof(IValidator).Assembly.GetName().Version.Major);
#endif
    }

    public class Model { public string Name { get; set; } }
    public class Dependency : IDisposable
    {
        public int Calls;
        public bool Disposed;
        public void Dispose() => Disposed = true;
    }
    public class Validator : AbstractValidator<Model>
    {
        public Validator(Dependency dependency)
        {
            RuleFor(x => x.Name).NotNull().Length(2, 20);
            RuleFor(x => x.Name).Must(_ => { dependency.Calls++; return true; })
                .When(_ => { dependency.Calls++; return true; });
        }
    }
}
