using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Bing.Swashbuckle;
using Bing.Swashbuckle.FluentValidation;
using FluentValidation;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.Swagger;

public static class Consumer
{
#if !NETSTANDARD2_0
    public static void Main() { Verify(); Console.WriteLine("FV_PACKAGE_CONSUMER_PASS " + System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription + " FV=" + typeof(IValidator).Assembly.GetName().Version); }
#endif
    public static void Verify()
    {
        var services = new ServiceCollection();
#if NETSTANDARD2_0
        services.AddSingleton<Microsoft.Extensions.Logging.ILoggerFactory>(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        services.AddSingleton(typeof(Microsoft.Extensions.Logging.ILogger<>), typeof(Microsoft.Extensions.Logging.Abstractions.NullLogger<>));
#else
        services.AddLogging();
#endif
        var environment = new ConsumerEnvironment();
        services.AddSingleton<Microsoft.AspNetCore.Hosting.IHostingEnvironment>(environment);
#if !NETSTANDARD2_0
        services.AddSingleton<Microsoft.AspNetCore.Hosting.IWebHostEnvironment>(environment);
#endif
        services.AddMvcCore().AddApiExplorer();
        services.AddSingleton<IApiDescriptionGroupCollectionProvider>(new Descriptions());
        services.AddScoped<IValidator<Request>, Validator>();
        services.AddSwaggerGen(o => o.SwaggerDoc("v1", new OpenApiInfo { Title = "FV package", Version = "v1" }));
        services.AddSwaggerFluentValidation(o => o.AddModel<Request, Validator>());
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        var document = provider.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
        var operation = document.Paths["/consumer"].Operations[OperationType.Post];
        var request = operation.RequestBody.Content["application/json"].Schema;
        request = document.Components.Schemas[request.Reference.Id];
        var name = request.Properties.Single(x => string.Equals(x.Key, "name", StringComparison.OrdinalIgnoreCase)).Value;
        if (name.MinLength != 3 || name.Nullable) throw new Exception("FluentValidation request constraints missing.");
        var response = document.Components.Schemas[operation.Responses["200"].Content["application/json"].Schema.Reference.Id];
        if (response.Properties.Any(x => x.Value.MinLength.HasValue)) throw new Exception("Response schema was modified.");
        if (typeof(SwaggerFluentValidationOptions).Assembly.GetReferencedAssemblies().Single(x => x.Name == "FluentValidation").Version.Major != 11)
            throw new Exception("Adapter was not compiled against the FV11 baseline.");
    }
    public static Request Action(Request request) => request;
    public class Request { public string Name { get; set; } }
    public class Validator : AbstractValidator<Request>
    { public Validator() { RuleFor(x => x.Name).NotNull().MinimumLength(3); } }
    private sealed class Descriptions : IApiDescriptionGroupCollectionProvider
    {
        public ApiDescriptionGroupCollection ApiDescriptionGroups
        {
            get
            {
                var metadata = new EmptyModelMetadataProvider();
                var api = new ApiDescription { HttpMethod = "POST", RelativePath = "consumer", ActionDescriptor = new ControllerActionDescriptor
                { MethodInfo = typeof(Consumer).GetMethod(nameof(Action)), ControllerTypeInfo = typeof(Consumer).GetTypeInfo(),
                    RouteValues = { ["controller"] = "Consumer" } } };
                api.ParameterDescriptions.Add(new ApiParameterDescription
                { Name = "request", Type = typeof(Request), Source = BindingSource.Body, ModelMetadata = metadata.GetMetadataForType(typeof(Request)),
                  ParameterDescriptor = new ParameterDescriptor { Name = "request", ParameterType = typeof(Request) } });
                api.SupportedRequestFormats.Add(new ApiRequestFormat { MediaType = "application/json" });
                api.SupportedResponseTypes.Add(new ApiResponseType { StatusCode = 200, Type = typeof(Request), ModelMetadata = metadata.GetMetadataForType(typeof(Request)),
                    ApiResponseFormats = { new ApiResponseFormat { MediaType = "application/json" } } });
                return new ApiDescriptionGroupCollection(new[] { new ApiDescriptionGroup("v1", new[] { api }) }, 0);
            }
        }
    }
}
internal sealed class ConsumerEnvironment : Microsoft.AspNetCore.Hosting.IHostingEnvironment
#if !NETSTANDARD2_0
    , Microsoft.AspNetCore.Hosting.IWebHostEnvironment
#endif
{
    public string ApplicationName { get; set; } = typeof(Consumer).Assembly.FullName;
    public string EnvironmentName { get; set; } = "Development";
    public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
    public string WebRootPath { get; set; } = AppContext.BaseDirectory;
    public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
    public Microsoft.Extensions.FileProviders.IFileProvider WebRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
}
