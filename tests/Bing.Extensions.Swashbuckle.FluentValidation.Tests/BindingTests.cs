using Bing.Swashbuckle.FluentValidation;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.Swagger;
using Xunit;
using static Bing.Extensions.Swashbuckle.FluentValidation.Tests.ProjectionTests;

namespace Bing.Extensions.Swashbuckle.FluentValidation.Tests;

public class BindingTests
{
#if NET8_0_OR_GREATER
    /// <summary>
    /// 验证在默认验证器之后注册的带键服务不会影响规则投影。
    /// </summary>
    [Fact]
    public void Keyed_validator_does_not_hide_the_default_registration()
    {
        var services = new ServiceCollection();
        services.AddScoped<IValidator<Search>, SearchValidator>();
        services.AddKeyedScoped<IValidator<Search>, SearchValidator>("other");
        var catalog = new Bing.Swashbuckle.FluentValidation.Internal.ValidatorRegistrationCatalog(services);
        Assert.Equal(typeof(SearchValidator), catalog.LastImplementationType(typeof(IValidator<Search>)));
    }
#endif

    [Fact]
    public async Task Query_and_form_names_follow_binding_metadata_and_optional_ancestors_remain_optional()
    {
        await using var app = await Start(configure: o => o.AddModel<Search, SearchValidator>().InferRequiredFor<Search>()
            .AddModel<Upload, UploadValidator>().InferRequiredFor<Upload>(x => x.Note), services: s =>
        {
            s.AddScoped<IValidator<Search>, SearchValidator>();
            s.AddScoped<IValidator<Upload>, UploadValidator>();
        });
        var doc = app.Services.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
        var query = doc.Paths["/binding/query"].Operations[OperationType.Get];
        var name = Assert.Single(query.Parameters, x => x.Name == "search_name");
        Assert.Equal(2, name.Schema.MinLength);
        Assert.True(name.Required);
        var city = Assert.Single(query.Parameters, x => x.Name == "Address.City");
        Assert.Equal(3, city.Schema.MinLength);
        Assert.False(city.Required);
        var form = Resolve(doc.Paths["/binding/upload"].Operations[OperationType.Post].RequestBody.Content["multipart/form-data"].Schema, doc);
        Assert.Equal(4, form.Properties["note_text"].MinLength);
        Assert.Contains("note_text", form.Required);
        Assert.DoesNotContain("File", form.Required);
        Assert.Equal("binary", form.Properties["File"].Format);
    }

    [Fact]
    public async Task Minimal_accepts_metadata_supplies_the_contract_for_manual_form_binding()
    {
        await using var app = await Start(configure: o => o.AddModel<MinimalUpload, MinimalUploadValidator>(),
            services: s => s.AddScoped<IValidator<MinimalUpload>, MinimalUploadValidator>(), endpoints: app =>
                app.MapPost("/binding/minimal", (HttpRequest _) => Results.Ok()).Accepts<MinimalUpload>("multipart/form-data"));
        var doc = app.Services.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
        var body = Resolve(doc.Paths["/binding/minimal"].Operations[OperationType.Post].RequestBody.Content["multipart/form-data"].Schema, doc);
        Assert.Equal(3, body.Properties["note"].MinLength);
    }

#if NET10_0_OR_GREATER
    [Fact]
    public async Task Minimal_structured_form_allof_is_projected_without_changing_response_components()
    {
        var diagnostics = new List<string>();
        await using var app = await Start(configure: o =>
        {
            o.AddModel<MinimalUpload, MinimalUploadValidator>();
            o.OnDiagnostic = d => diagnostics.Add(d.ToString());
            o.SelectOperation = c =>
            {
                if (c.ApiDescription.RelativePath == "binding/structured") diagnostics.Add(string.Join("; ", c.ApiDescription.ParameterDescriptions.Select(p => $"{p.Name}: {p.Source?.Id}, Type={p.Type}, Container={p.ModelMetadata?.ContainerType}, Descriptor={p.ParameterDescriptor?.ParameterType}")));
                return null;
            };
        },
            services: s => s.AddScoped<IValidator<MinimalUpload>, MinimalUploadValidator>(), endpoints: app =>
                app.MapPost("/binding/structured", ([FromForm] MinimalUpload form, IFormFile file) => form).DisableAntiforgery());
        var doc = app.Services.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
        var op = doc.Paths["/binding/structured"].Operations[OperationType.Post];
        var body = op.RequestBody.Content["multipart/form-data"].Schema;
        Assert.True(body.AllOf.Any(schema => Resolve(schema, doc).Properties.TryGetValue("note", out var note) && note.MinLength == 3), string.Join("\n", diagnostics));
        Assert.Null(Resolve(op.Responses["200"].Content["application/json"].Schema, doc).Properties["note"].MinLength);
    }
#endif

    public class Search
    {
        [FromQuery(Name = "search_name")] public string Name { get; set; }
        public SearchAddress Address { get; set; }
    }
    public class SearchAddress { public string City { get; set; } }
    public class SearchValidator : AbstractValidator<Search>
    {
        public SearchValidator()
        {
            RuleFor(x => x.Name).NotNull().MinimumLength(2);
            RuleFor(x => x.Address.City).NotNull().MinimumLength(3);
        }
    }
    public class Upload
    {
        [FromForm(Name = "note_text")] public string Note { get; set; }
        public IFormFile File { get; set; }
    }
    public class UploadValidator : AbstractValidator<Upload>
    { public UploadValidator() { RuleFor(x => x.Note).NotEmpty().MinimumLength(4); } }
    public class MinimalUpload { public string Note { get; set; } public IFormFile File { get; set; } }
    public class MinimalUploadValidator : AbstractValidator<MinimalUpload>
    { public MinimalUploadValidator() { RuleFor(x => x.Note).MinimumLength(3); } }
}

[ApiController, Route("binding")]
public class BindingController : ControllerBase
{
    [HttpGet("query")]
    public string Query([FromQuery] BindingTests.Search search) => search.Name;
    [HttpPost("upload")]
    public string Upload([FromForm] BindingTests.Upload upload) => upload.Note;
}
