using EnumSdkSmoke;

if ((int)AliasedEnum.Negative != -1 || (int)AliasedEnum.First != 10 || (int)AliasedEnum.Zero != 0)
    throw new InvalidOperationException("Generated enum values differ from the OpenAPI contract.");
if (Enum.GetNames<AliasedEnum>().Contains("Alias"))
    throw new InvalidOperationException("Duplicate wire values must use the canonical enum name.");
Console.WriteLine("ENUM_SDK_PASS: generated C# names and values match the contract.");
