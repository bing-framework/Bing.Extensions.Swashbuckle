using Bing.Swashbuckle.Attributes;
using Bing.Swashbuckle.Examples;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

public static class MinimalApiEndpoints
{
    public static IEndpointRouteBuilder MapFluentValidationMinimalApi(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/minimal/create", Create)
            .WithName("CreateMinimalDemo")
            .WithTags("Minimal API")
            .RequireAuthorization()
            .Accepts<DemoDto>("application/json")
            .Produces<DemoDto>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest)
            .WithMetadata(new SwaggerRequestExampleAttribute(typeof(DemoDtoExamples)),
                new SwaggerResponseExampleAttribute(StatusCodes.Status200OK, typeof(DemoDtoExamples)));
        endpoints.MapPut("/api/minimal/update", Update)
            .WithName("UpdateMinimalDemo")
            .WithTags("Minimal API")
            .RequireAuthorization()
            .Accepts<DemoDto>("application/json")
            .Produces<DemoDto>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest)
            .WithMetadata(new SwaggerRequestExampleAttribute(typeof(DemoDtoExamples)),
                new SwaggerResponseExampleAttribute(StatusCodes.Status200OK, typeof(DemoDtoExamples)));

#if NET10_0_OR_GREATER
        endpoints.MapPost("/api/minimal/upload", UploadNet10)
            .WithName("UploadMinimalDemo")
            .WithTags("Minimal API")
            .RequireAuthorization()
            .Accepts<UploadRequest>("multipart/form-data")
            .Produces<UploadResponse>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest)
            .DisableAntiforgery();
#else
        endpoints.MapPost("/api/minimal/upload", UploadNet6)
            .WithName("UploadMinimalDemo")
            .WithTags("Minimal API")
            .RequireAuthorization()
            .Accepts<UploadRequest>("multipart/form-data")
            .Produces<UploadResponse>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest)
            .WithMetadata(new SwaggerUploadAttribute { FieldName = "file", Required = false });
#endif
        return endpoints;
    }

    private static async Task<IResult> Create(
        DemoDto request,
        IValidator<DemoDto> validator,
        CancellationToken cancellationToken)
    {
        var result = await validator.ValidateAsync(request, cancellationToken);
        return result.IsValid
            ? Results.Ok(request)
            : Results.ValidationProblem(DemoController.ToErrors(result));
    }

    private static async Task<IResult> Update(
        DemoDto request,
        IValidator<DemoDto> validator,
        CancellationToken cancellationToken)
    {
        var result = await validator.ValidateAsync(request,
            options => options.IncludeRuleSets("Update"), cancellationToken);
        return result.IsValid
            ? Results.Ok(request)
            : Results.ValidationProblem(DemoController.ToErrors(result));
    }

#if NET10_0_OR_GREATER
    private static async Task<IResult> UploadNet10(
        [FromForm] UploadRequest request,
        IFormFile? file,
        [FromServices] IValidator<UploadRequest> validator,
        CancellationToken cancellationToken)
    {
        var result = await validator.ValidateAsync(request, cancellationToken);
        return result.IsValid
            ? Results.Ok(new UploadResponse(file?.FileName, file?.Length ?? 0, request.Note))
            : Results.ValidationProblem(DemoController.ToErrors(result));
    }
#else
    private static async Task<IResult> UploadNet6(
        HttpRequest httpRequest,
        IValidator<UploadRequest> validator,
        CancellationToken cancellationToken)
    {
        var form = await httpRequest.ReadFormAsync(cancellationToken);
        var request = new UploadRequest { Note = form["note"].ToString() is { Length: > 0 } note ? note : null };
        var file = form.Files.GetFile("file");
        var result = await validator.ValidateAsync(request, cancellationToken);
        return result.IsValid
            ? Results.Ok(new UploadResponse(file?.FileName, file?.Length ?? 0, request.Note))
            : Results.ValidationProblem(DemoController.ToErrors(result));
    }
#endif
}
