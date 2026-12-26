using Bing.Swashbuckle;

var preset = args.Length == 3 ? args[2] : "Full";
if (args.Length is < 2 or > 3 || !(preset.Equals("Full", StringComparison.OrdinalIgnoreCase) ||
    preset.Equals("Reading", StringComparison.OrdinalIgnoreCase)))
{
    Console.Error.WriteLine("Usage: OpenApiOffline <file.json|input-directory> <output-directory> [Full|Reading]");
    return 2;
}

try
{
    foreach (var path in SwaggerJsonExport.Export(args[0], args[1], Enum.Parse<SwaggerExportPreset>(preset, true)))
        Console.WriteLine(path);
    return 0;
}
catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}
