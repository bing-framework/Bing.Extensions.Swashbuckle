using Bing.Swashbuckle;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Swashbuckle.AspNetCore.Swagger;
using Swashbuckle.AspNetCore.SwaggerGen;
using Swashbuckle.AspNetCore.SwaggerUI;
using Xunit;

namespace Bing.Extensions.Swashbuckle.Tests;

public class ConfigurationTests
{
    [Fact]
    public void Token_configuration_keeps_legacy_entry_point_and_defaults_to_document_isolation()
    {
        var legacy = new SwaggerUIOptions();
        legacy.UseTokenStorage("Bearer");
        Assert.False((bool)legacy.ConfigObject.AdditionalItems["token_storage_share_documents"]);
        Assert.Equal(new[] { "Bearer" }, (string[])legacy.ConfigObject.AdditionalItems["token_storage_security_definitions"]);
        var multiple = new SwaggerUIOptions();
        multiple.UseTokenStorage(options =>
        {
            options.SecurityDefinitions.Add("Bearer"); options.SecurityDefinitions.Add("QueryKey");
            options.CacheType = WebCacheType.Local;
        });
        Assert.False((bool)multiple.ConfigObject.AdditionalItems["token_storage_share_documents"]);
        Assert.Equal("Local", multiple.ConfigObject.AdditionalItems["token_storage_cache_type"]);
        Assert.False(multiple.ConfigObject.PersistAuthorization);
    }
    [Fact]
    public async Task Generator_can_resolve_before_UI_and_two_apps_keep_independent_options()
    {
        using var one = Start("first", "docs-a", "first-prefix");
        using var two = Start("second", "docs-b", "second-prefix");
        using var clientOne = one.CreateClient();
        using var clientTwo = two.CreateClient();
        var htmlOne = await clientOne.GetStringAsync("/docs-a/index.html");
        var htmlTwo = await clientTwo.GetStringAsync("/docs-b/index.html");
        Assert.Contains("first", htmlOne);
        Assert.DoesNotContain("second", htmlOne);
        Assert.Contains("second", htmlTwo);
        var firstOptions = one.Services.GetRequiredService<SwaggerExOptions>();
        var secondOptions = two.Services.GetRequiredService<SwaggerExOptions>();
        Assert.NotSame(firstOptions, secondOptions);
        Assert.Equal("first-prefix", firstOptions.EnumPrefix);
        Assert.Equal("second-prefix", secondOptions.EnumPrefix);
        Assert.Equal("first", one.Services.GetRequiredService<ISwaggerProvider>().GetSwagger("v1").Info.Title);
        Assert.Equal("second", two.Services.GetRequiredService<ISwaggerProvider>().GetSwagger("v1").Info.Title);
    }

    [Fact]
    public async Task Named_Swagger_scheme_does_not_become_the_host_default()
    {
        var services = new ServiceCollection();
        services.AddSwaggerEx();
        using var provider = services.BuildServiceProvider();
        var schemes = provider.GetRequiredService<IAuthenticationSchemeProvider>();
        Assert.Null(await schemes.GetDefaultAuthenticateSchemeAsync());
        Assert.Null(await schemes.GetDefaultChallengeSchemeAsync());
    }

#if NET10_0_OR_GREATER
    [Fact]
    public async Task Implicit_host_default_is_preserved_after_adding_the_Swagger_scheme()
    {
        var services = new ServiceCollection();
        services.AddAuthentication().AddCookie("ImplicitHost");
        services.AddSwaggerEx();
        using var provider = services.BuildServiceProvider();
        var schemes = provider.GetRequiredService<IAuthenticationSchemeProvider>();
        Assert.Equal("ImplicitHost", (await schemes.GetDefaultAuthenticateSchemeAsync()).Name);
        Assert.Equal("ImplicitHost", (await schemes.GetDefaultChallengeSchemeAsync()).Name);
    }
#endif

    [Fact]
    public void Enum_extensions_work_with_standalone_AddSwaggerGen()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSwaggerGen(options => options.ShowEnumDescription());
        using var provider = services.BuildServiceProvider();
        var repository = new SchemaRepository();
        provider.GetRequiredService<ISchemaGenerator>().GenerateSchema(typeof(TestEnum), repository);
        Assert.Contains("1", repository.Schemas[nameof(TestEnum)].Description);
    }

    private static TestServer Start(string name, string prefix, string enumPrefix) => new(new WebHostBuilder()
        .ConfigureServices(services =>
        {
            services.AddControllers().AddApplicationPart(typeof(AuthorizationTestController).Assembly);
            services.AddSwaggerEx(options =>
            {
                options.ProjectName = name;
                options.EnumPrefix = enumPrefix;
                options.RoutePrefix = prefix;
                options.AddSwaggerGenAction = generator => generator.SwaggerDoc("v1", new() { Title = name, Version = "v1" });
            });
        }).Configure(app =>
        {
            // 在 UI 初始化前生成文档，回归旧版依赖全局 UI 配置的问题。
            app.ApplicationServices.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
            app.UseSwaggerEx();
        }));

    public enum TestEnum { One = 1 }
}
