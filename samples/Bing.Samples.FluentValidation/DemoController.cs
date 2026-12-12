using Bing.Swashbuckle.Attributes;
using Bing.Swashbuckle.Examples;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

[ApiController]
[Authorize]
[Route("api/demo")]
public sealed class DemoController : ControllerBase
{
    [HttpPost("create", Name = "CreateDemo")]
    [ProducesResponseType(typeof(DemoDto), StatusCodes.Status200OK)]
    [SwaggerRequestExample(typeof(DemoDtoExamples))]
    [SwaggerResponseExample(200, typeof(DemoDtoExamples))]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public Task<ActionResult<DemoDto>> Create(
        [FromBody] DemoDto request,
        [FromServices] IValidator<DemoDto> validator,
        CancellationToken cancellationToken)
        => ValidateAndReturn(request, validator, null, cancellationToken);

    [HttpPut("update", Name = "UpdateDemo")]
    [ProducesResponseType(typeof(DemoDto), StatusCodes.Status200OK)]
    [SwaggerRequestExample(typeof(DemoDtoExamples))]
    [SwaggerResponseExample(200, typeof(DemoDtoExamples))]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public Task<ActionResult<DemoDto>> Update(
        [FromBody] DemoDto request,
        [FromServices] IValidator<DemoDto> validator,
        CancellationToken cancellationToken)
        => ValidateAndReturn(request, validator, "Update", cancellationToken);

    [HttpPost("upload", Name = "UploadDemo")]
    [ProducesResponseType(typeof(UploadResponse), StatusCodes.Status200OK)]
    [Consumes("multipart/form-data")]
    [SwaggerUpload(FieldName = "file", Required = false)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<UploadResponse>> Upload(
        IFormFile? file,
        [FromForm] UploadRequest request,
        [FromServices] IValidator<UploadRequest> validator,
        CancellationToken cancellationToken)
    {
        var result = await validator.ValidateAsync(request, cancellationToken);
        if (!result.IsValid) return BadRequest(new ValidationProblemDetails(ToErrors(result)));
        return Ok(new UploadResponse(file?.FileName, file?.Length ?? 0, request.Note));
    }

    private async Task<ActionResult<DemoDto>> ValidateAndReturn(
        DemoDto request,
        IValidator<DemoDto> validator,
        string? ruleSet,
        CancellationToken cancellationToken)
    {
        var result = ruleSet == null
            ? await validator.ValidateAsync(request, cancellationToken)
            : await validator.ValidateAsync(request, options => options.IncludeRuleSets(ruleSet), cancellationToken);
        if (!result.IsValid) return BadRequest(new ValidationProblemDetails(ToErrors(result)));
        return Ok(request);
    }

    internal static IDictionary<string, string[]> ToErrors(ValidationResult result) => result.Errors
        .GroupBy(error => error.PropertyName, StringComparer.Ordinal)
        .ToDictionary(group => group.Key, group => group.Select(error => error.ErrorMessage).ToArray(), StringComparer.Ordinal);
}
