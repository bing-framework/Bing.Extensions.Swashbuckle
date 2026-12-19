using System.IO;
using System.Text;

namespace Bing.Swashbuckle;

/// <summary>两个独立 UI 包共用的静态授权说明。</summary>
internal static class AuthorizationHelp
{
    private static readonly string Template = Read("html");
    internal static string Render(string operation) => Template.Replace("{{operation}}", operation);
    internal static readonly byte[] Css = Encoding.UTF8.GetBytes(Read("css"));
    internal const string Stylesheet = "<link rel=\"stylesheet\" href=\"authorization-help.css\">";

    private static string Read(string extension)
    {
        using var reader = new StreamReader(typeof(AuthorizationHelp).Assembly
            .GetManifestResourceStream("Bing.Swashbuckle.authorization-help." + extension)!);
        return reader.ReadToEnd();
    }
}
