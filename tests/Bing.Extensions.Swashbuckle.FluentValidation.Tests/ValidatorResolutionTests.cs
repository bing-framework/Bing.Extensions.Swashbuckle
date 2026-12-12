using Bing.Swashbuckle.FluentValidation;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.Swagger;
using Xunit;
using static Bing.Extensions.Swashbuckle.FluentValidation.Tests.ProjectionTests;

namespace Bing.Extensions.Swashbuckle.FluentValidation.Tests;

public class ValidatorResolutionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Selected_last_interface_registration_does_not_construct_unselected_validators(bool opaqueUnselectedFactory)
    {
        var state = new ResolutionState();
        await using var app = await Start(configure: options => options.AddModel<Value, SelectedValidator>(), services: services =>
        {
            services.AddSingleton(state);
            if (opaqueUnselectedFactory)
                services.AddScoped<IValidator<Value>>(_ => { state.UnselectedCreated++; throw new InvalidOperationException("Unselected factory ran."); });
            else services.AddScoped<IValidator<Value>, UnselectedValidator>();
            services.AddScoped<IValidator<Value>, SelectedValidator>();
        }, endpoints: app => app.MapPost("/selected", (Value value) => value));

        var document = app.Services.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");

        Assert.Equal(3, Resolve(document.Paths["/selected"].Operations[OperationType.Post]
            .RequestBody.Content["application/json"].Schema, document).Properties["name"].MinLength);
        Assert.Equal(1, state.SelectedCreated);
        Assert.Equal(1, state.SelectedDisposed);
        Assert.Equal(0, state.UnselectedCreated);
    }

    [Fact]
    public async Task Earlier_interface_selection_is_rejected_before_constructing_any_validator()
    {
        var state = new ResolutionState();
        await using var app = await Start(configure: options => options.AddModel<Value, SelectedValidator>(), services: services =>
        {
            services.AddSingleton(state);
            services.AddScoped<IValidator<Value>, SelectedValidator>();
            services.AddScoped<IValidator<Value>, UnselectedValidator>();
        }, endpoints: app => app.MapPost("/earlier", (Value value) => value));

        var error = Assert.Throws<InvalidOperationException>(() => app.Services.GetRequiredService<ISwaggerProvider>().GetSwagger("v1"));

        Assert.Contains("VALIDATOR_REGISTRATION", error.ToString());
        Assert.Contains("POST /earlier", error.ToString());
        Assert.Contains(typeof(SelectedValidator).FullName, error.ToString());
        Assert.Contains("concrete", error.ToString());
        Assert.Equal(0, state.SelectedCreated);
        Assert.Equal(0, state.UnselectedCreated);
    }

    [Fact]
    public async Task Opaque_interface_factory_is_not_invoked_to_discover_its_implementation_type()
    {
        var state = new ResolutionState();
        await using var app = await Start(configure: options => options.AddModel<Value, SelectedValidator>(), services: services =>
        {
            services.AddSingleton(state);
            services.AddScoped<IValidator<Value>>(_ => { state.FactoryCalls++; return new SelectedValidator(state); });
        }, endpoints: app => app.MapPost("/factory", (Value value) => value));

        var error = Assert.Throws<InvalidOperationException>(() => app.Services.GetRequiredService<ISwaggerProvider>().GetSwagger("v1"));

        Assert.Contains("VALIDATOR_REGISTRATION", error.ToString());
        Assert.Equal(0, state.FactoryCalls);
        Assert.Equal(0, state.SelectedCreated);
    }

    [Theory]
    [InlineData(ServiceLifetime.Singleton, 1, 0)]
    [InlineData(ServiceLifetime.Scoped, 2, 2)]
    [InlineData(ServiceLifetime.Transient, 2, 2)]
    public async Task Concrete_registration_preserves_container_lifetime_and_disposal(ServiceLifetime lifetime, int expectedCreated, int expectedDisposedBeforeShutdown)
    {
        var state = new ResolutionState();
        await using (var app = await Start(configure: options => options.AddModel<Value, SelectedValidator>(), services: services =>
        {
            services.AddSingleton(state);
            services.Add(new ServiceDescriptor(typeof(SelectedValidator), typeof(SelectedValidator), lifetime));
            services.AddScoped<IValidator<Value>>(provider => provider.GetRequiredService<SelectedValidator>());
            services.AddScoped<IValidator<Value>, UnselectedValidator>();
        }, endpoints: app => app.MapPost("/concrete", (Value value) => value)))
        {
            var provider = app.Services.GetRequiredService<ISwaggerProvider>();
            provider.GetSwagger("v1");
            provider.GetSwagger("v1");

            Assert.Equal(expectedCreated, state.SelectedCreated);
            Assert.Equal(expectedDisposedBeforeShutdown, state.SelectedDisposed);
            Assert.Equal(0, state.UnselectedCreated);
        }

        Assert.Equal(expectedCreated, state.SelectedDisposed);
    }

    [Fact]
    public async Task Known_last_interface_instance_is_reused_without_becoming_adapter_owned()
    {
        var state = new ResolutionState();
        var selected = new SelectedValidator(state);
        await using (var app = await Start(configure: options => options.AddModel<Value, SelectedValidator>(), services: services =>
        {
            services.AddSingleton(state);
            services.AddScoped<IValidator<Value>, UnselectedValidator>();
            services.AddSingleton<IValidator<Value>>(selected);
        }, endpoints: app => app.MapPost("/instance", (Value value) => value)))
        {
            var provider = app.Services.GetRequiredService<ISwaggerProvider>();
            provider.GetSwagger("v1");
            provider.GetSwagger("v1");
            Assert.Equal(1, state.SelectedCreated);
            Assert.Equal(0, state.UnselectedCreated);
            Assert.Equal(0, state.SelectedDisposed);
        }

        Assert.Equal(0, state.SelectedDisposed);
        selected.Dispose();
    }

    public sealed class Value { public string Name { get; set; } }
    public sealed class ResolutionState
    {
        public int SelectedCreated;
        public int SelectedDisposed;
        public int UnselectedCreated;
        public int FactoryCalls;
    }

    public sealed class SelectedValidator : AbstractValidator<Value>, IDisposable
    {
        private readonly ResolutionState _state;
        public SelectedValidator(ResolutionState state)
        {
            _state = state;
            state.SelectedCreated++;
            RuleFor(x => x.Name).MinimumLength(3);
        }
        public void Dispose() => _state.SelectedDisposed++;
    }

    public sealed class UnselectedValidator : AbstractValidator<Value>
    {
        public UnselectedValidator(ResolutionState state)
        {
            state.UnselectedCreated++;
            throw new InvalidOperationException("Unselected validator was constructed.");
        }
    }
}
