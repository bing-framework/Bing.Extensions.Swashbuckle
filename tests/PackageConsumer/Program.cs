using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using Bing.Swashbuckle;
using Bing.Swashbuckle.Core.Authorization;
using Bing.Swashbuckle.Controllers;
using Bing.Swashbuckle.Examples;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.Swagger;
using Swashbuckle.AspNetCore.SwaggerGen;

public static class PackageSmoke
{
#if !NETSTANDARD2_0
    public static async Task Main() { await VerifyAsync(); await HttpConsumerSmoke.VerifyAsync(); Console.WriteLine("PACKAGE_CONSUMER_PASS " + System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription); }
#endif
    public static async Task VerifyAsync()
    {
        var services = new ServiceCollection();
        services.AddSingleton<Microsoft.Extensions.Logging.ILoggerFactory>(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        services.AddSingleton(typeof(Microsoft.Extensions.Logging.ILogger<>), typeof(Microsoft.Extensions.Logging.Abstractions.NullLogger<>));
        var environment = new ConsumerEnvironment();
        services.AddSingleton<Microsoft.AspNetCore.Hosting.IHostingEnvironment>(environment);
#if !NETSTANDARD2_0
        services.AddSingleton<Microsoft.AspNetCore.Hosting.IWebHostEnvironment>(environment);
#endif
        services.AddMvcCore().AddApiExplorer();
        services.AddSingleton<IApiDescriptionGroupCollectionProvider>(new EmptyDescriptions());
        services.AddSwaggerExamples(examples => examples.AddDefaultProvider<string, ConsumerExamples>());
        services.AddSwaggerEx(options =>
        {
            options.EnableCached = true;
            options.Authorization.ExpireTimeSpan = TimeSpan.FromHours(1);
            options.AddSwaggerGenAction = generator =>
            {
                generator.SwaggerDoc("v1", new OpenApiInfo { Title = "package-consumer", Version = "v1" });
                generator.ShowEnumDescription();
                generator.ShowEnumMetadata();
                generator.EnableExamples();
                generator.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme { Type = SecuritySchemeType.Http, Scheme = "bearer" });
                generator.ShowAuthorizeInfo();
            };
        });
        using var provider = services.BuildServiceProvider();
        var schemas = new SchemaRepository();
        var day = provider.GetRequiredService<ISchemaGenerator>().GenerateSchema(typeof(DayOfWeek), schemas);
        if (day.Reference != null) day = schemas.Schemas[day.Reference.Id];
        if (day.Enum.Count != 7) throw new Exception("Enum values were lost during schema generation");
        var version = typeof(ISchemaGenerator).Assembly.GetName().Version.ToString(3);
        var requested = Environment.GetEnvironmentVariable("TestSwashbuckleVersion");
        if (!string.IsNullOrEmpty(requested) && version != requested)
            throw new Exception($"Expected SwaggerGen {requested}, loaded {version}");
        Console.WriteLine("SwaggerGen " + version);
        var first = provider.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
        first.Info.Title = "modified";
        var second = await provider.GetRequiredService<IAsyncSwaggerProvider>().GetSwaggerAsync("v1");
        if (second.Info.Title != "package-consumer") throw new Exception("Cache isolation failed");
        if (provider.GetRequiredService<ISwaggerAuthorizationSessionStore>() == null) throw new Exception("Session store missing");
        var resource = await new ResourcesController().GetAsync("jquery-3.3.1.min.js");
        if (resource.StatusCode != 200 || !resource.Content.Contains("jQuery v3.7.1")) throw new Exception("Legacy resource alias failed");
        var assembly = typeof(SwaggerExOptions).GetTypeInfo().Assembly;
        using var login = assembly.GetManifestResourceStream("Bing.Swashbuckle.Resources.login.html");
        if (login == null || login.Length == 0) throw new Exception("Login resource missing");
        await VerifyDocumentationExportAsync(provider);
    }

    private static async Task VerifyDocumentationExportAsync(IServiceProvider provider)
    {
        var directory = Path.Combine(Path.GetTempPath(), "swagger-consumer-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var xmlPath = Path.Combine(directory, "comments.xml");
            File.WriteAllText(xmlPath, "<doc><members><member name=\"T:PackageSmoke\"><summary>consumer comments</summary></member></members></doc>");
            var options = new SwaggerGenOptions();
            options.IncludeXmlCommentsFromAssemblies(xml => xml.XmlPaths.Add(xmlPath));
            if (options.SchemaFilterDescriptors.Count == 0) throw new Exception("XML comment registration failed");
            var files = await provider.ExportSwaggerAsync(export =>
            {
                export.OutputDirectory = directory;
                export.DocumentNames.Add("v1");
                export.Formats = SwaggerExportFormat.Json | SwaggerExportFormat.Html;
            });
            if (files.Count != 2 || !File.ReadAllText(files[0]).Contains("package-consumer"))
                throw new Exception("Offline export failed");
        }
        finally { Directory.Delete(directory, true); }
    }
    private sealed class EmptyDescriptions : IApiDescriptionGroupCollectionProvider
    {
        public ApiDescriptionGroupCollection ApiDescriptionGroups => new ApiDescriptionGroupCollection(new List<ApiDescriptionGroup>(), 0);
    }
    public sealed class ConsumerExamples : ISwaggerExamplesProvider<string>
    {
        public IEnumerable<SwaggerExample<string>> GetExamples()
        {
            yield return new SwaggerExample<string>("default", "package-consumer");
        }
    }
}

internal sealed class ConsumerEnvironment : Microsoft.AspNetCore.Hosting.IHostingEnvironment
#if !NETSTANDARD2_0
    , Microsoft.AspNetCore.Hosting.IWebHostEnvironment
#endif
{
    public string ApplicationName { get; set; } = typeof(PackageSmoke).GetTypeInfo().Assembly.FullName;
    public string EnvironmentName { get; set; } = "Development";
    public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
    public string WebRootPath { get; set; } = AppContext.BaseDirectory;
    public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
    public Microsoft.Extensions.FileProviders.IFileProvider WebRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
}
