using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml;
using System.Xml.Linq;
using System.Xml.XPath;

namespace Bing.Swashbuckle.XmlComments;

internal static class XmlCommentsDocumentBuilder
{
    public static XPathDocument CreateXPathDocument(SwaggerXmlCommentsOptionsSnapshot options)
    {
        var members = new Dictionary<string, XmlCommentMember>(StringComparer.Ordinal);
        var orderedMembers = new List<XmlCommentMember>();

        foreach (var source in GetSources(options))
        {
            if (!File.Exists(source.Path))
            {
                if (options.IgnoreMissingFiles)
                    continue;

                throw new FileNotFoundException(
                    $"Swagger XML comments file '{source.Path}' for {source.Description} was not found.", source.Path);
            }

            XDocument document;
            try
            {
                var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
                using var reader = XmlReader.Create(source.Path, settings);
                document = XDocument.Load(reader, LoadOptions.SetLineInfo);
            }
            catch (Exception exception) when (exception is XmlException || exception is IOException || exception is UnauthorizedAccessException)
            {
                throw new InvalidOperationException($"Failed to read Swagger XML comments file '{source.Path}'.", exception);
            }

            var root = document.Root;
            bool Matches(XElement node, string name) =>
                options.StrictNamespaceMatching ? node.Name == name : node.Name.LocalName == name;
            if (root == null || !Matches(root, "doc"))
                throw new InvalidOperationException($"Swagger XML comments file '{source.Path}' must have a <doc> root element.");

            var memberList = root.Elements().FirstOrDefault(element => Matches(element, "members"));
            if (memberList == null)
                continue;

            foreach (var element in memberList.Elements().Where(element => Matches(element, "member")))
            {
                var name = (string)element.Attribute("name");
                if (string.IsNullOrWhiteSpace(name))
                    throw CreateDiagnostic(source.Path, element, "A <member> entry is missing its name attribute.");

                if (members.ContainsKey(name))
                    continue;

                var member = new XmlCommentMember(name, element, source.Path);
                members.Add(name, member);
                orderedMembers.Add(member);
            }
        }

        if (options.ResolveInheritdoc)
            new XmlCommentInheritanceResolver(members, options).ResolveAll();

        var merged = new XDocument(
            new XElement("doc",
                new XElement("assembly", new XElement("name", "MergedSwaggerXmlComments")),
                new XElement("members", orderedMembers.Select(member => new XElement(member.Element)))));
        using var mergedReader = merged.CreateReader();
        return new XPathDocument(mergedReader);
    }

    private static IEnumerable<XmlCommentSource> GetSources(SwaggerXmlCommentsOptionsSnapshot options)
    {
        var seen = new HashSet<string>(Path.DirectorySeparatorChar == '\\' ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (var path in options.XmlPaths)
        {
            if (seen.Add(path))
                yield return new XmlCommentSource(path, "explicit XML path");
        }

        foreach (var assembly in options.Assemblies)
        {
            string location;
            try
            {
                location = assembly.Location;
            }
            catch (NotSupportedException)
            {
                location = null;
            }

            if (string.IsNullOrWhiteSpace(location))
            {
                if (options.XmlPaths.Length == 0 && !options.IgnoreMissingFiles)
                    throw new InvalidOperationException($"Assembly '{assembly.FullName}' has no file location; provide an explicit XML path or enable IgnoreMissingFiles.");
                continue;
            }

            var path = Path.ChangeExtension(location, ".xml");
            if (seen.Add(path))
                yield return new XmlCommentSource(path, $"assembly '{assembly.FullName}'");
        }
    }

    internal static InvalidOperationException CreateDiagnostic(string path, XElement element, string message)
    {
        var lineInfo = (IXmlLineInfo)element;
        var location = lineInfo.HasLineInfo() ? $" line {lineInfo.LineNumber}, position {lineInfo.LinePosition}" : string.Empty;
        return new InvalidOperationException($"{message} (file '{path}'{location})");
    }

    private sealed class XmlCommentSource
    {
        public XmlCommentSource(string path, string description)
        {
            Path = path;
            Description = description;
        }

        public string Path { get; }
        public string Description { get; }
    }
}

internal sealed class XmlCommentMember
{
    public XmlCommentMember(string name, XElement element, string path)
    {
        Name = name;
        Element = element;
        Path = path;
    }

    public string Name { get; }
    public XElement Element { get; }
    public string Path { get; }
}
