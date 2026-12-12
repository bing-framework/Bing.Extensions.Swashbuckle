using System.ComponentModel;
using Bing.Swashbuckle.Examples;
using FluentValidation;

public enum DemoState : ulong
{
    [Description("草稿")]
    Draft = 0,
    [Description("可用")]
    Ready = 1,
    [Description("无符号 64 位最大值")]
    Maximum = ulong.MaxValue
}

public sealed class DemoDto
{
    public string Name { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public decimal Price { get; set; }
    public DemoState State { get; set; }
    public AddressDto? Address { get; set; }
    public List<DemoItemDto>? Items { get; set; }
}

public sealed class AddressDto
{
    public string PostalCode { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
}

public sealed class DemoItemDto
{
    public string Name { get; set; } = string.Empty;
    public int Quantity { get; set; }
}

public sealed class UploadRequest
{
    public string? Note { get; set; }
}

public sealed record UploadResponse(string? FileName, long Length, string? Note);

public sealed class DemoDtoValidator : AbstractValidator<DemoDto>
{
    public DemoDtoValidator(AddressValidator addressValidator, DemoItemValidator itemValidator)
    {
        RuleFor(model => model.Name).NotEmpty().Length(2, 40);
        RuleFor(model => model.Quantity).InclusiveBetween(1, 100);
        RuleFor(model => model.Price).GreaterThan(0m);
        RuleFor(model => model.Address!).SetValidator(addressValidator);
        RuleForEach(model => model.Items!).SetValidator(itemValidator);

        RuleSet("Update", () =>
        {
            RuleFor(model => model.Name).MinimumLength(4);
        });
    }
}

public sealed class AddressValidator : AbstractValidator<AddressDto>
{
    public AddressValidator()
    {
        RuleFor(model => model.PostalCode).NotEmpty().Matches("^[A-Z0-9]{5,10}$");
        RuleFor(model => model.City).NotEmpty().MaximumLength(60);
    }
}

public sealed class DemoItemValidator : AbstractValidator<DemoItemDto>
{
    public DemoItemValidator()
    {
        RuleFor(model => model.Name).NotEmpty().MaximumLength(40);
        RuleFor(model => model.Quantity).GreaterThan(0);
    }
}

public sealed class UploadRequestValidator : AbstractValidator<UploadRequest>
{
    public UploadRequestValidator() => RuleFor(model => model.Note).MaximumLength(100);
}

public sealed class DemoDtoExamples : ISwaggerExamplesProvider<DemoDto>
{
    public IEnumerable<SwaggerExample<DemoDto>> GetExamples()
    {
        yield return new("default", new DemoDto
        {
            Name = "示例商品",
            Quantity = 3,
            Price = 12.50m,
            State = DemoState.Ready,
            Address = new AddressDto { PostalCode = "A12345", City = "杭州" },
            Items = new List<DemoItemDto> { new() { Name = "配件", Quantity = 2 } }
        }, "常规商品");
        yield return new("maximum-enum", new DemoDto
        {
            Name = "最大枚举值",
            Quantity = 1,
            Price = 1m,
            State = DemoState.Maximum
        }, "包含 ulong.MaxValue 的枚举值");
    }
}
