using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Template;

namespace Bing.Swashbuckle.Internals;

/// <summary>文档授权与 UI 地址共用路由模板及约束。</summary>
internal sealed class SwaggerDocumentRoute
{
    private readonly TemplateMatcher _matcher;
    private readonly List<(string Name, bool Optional, IRouteConstraint Constraint)> _constraints = new();

    public SwaggerDocumentRoute(string template, IInlineConstraintResolver resolver)
    {
        _matcher = new TemplateMatcher(TemplateParser.Parse(template), new RouteValueDictionary());
        foreach (var parameter in _matcher.Template.Parameters)
        {
            if (parameter.DefaultValue != null) _matcher.Defaults[parameter.Name] = parameter.DefaultValue;
            foreach (var inline in parameter.InlineConstraints)
            {
                var constraint = resolver.ResolveConstraint(inline.Constraint)
                    ?? throw new InvalidOperationException("Unknown Swagger route constraint: " + inline.Constraint);
                _constraints.Add((parameter.Name, parameter.IsOptional, constraint));
            }
        }
    }

    public bool Matches(HttpContext context)
    {
        var values = new RouteValueDictionary();
        if (!_matcher.TryMatch(context.Request.Path, values)) return false;
        return _constraints.All(item => item.Optional && !values.ContainsKey(item.Name)
            || item.Constraint.Match(context, null, item.Name, values, RouteDirection.IncomingRequest));
    }

    public string CreateDocumentPath(string documentName)
    {
        foreach (var extension in new[] { "json", "yaml", "yml" })
        {
            var segments = new List<string>();
            foreach (var segment in _matcher.Template.Segments)
            {
                var text = new StringBuilder();
                foreach (var part in segment.Parts)
                {
                    if (!part.IsParameter) { text.Append(part.Text); continue; }
                    var value = part.Name == "documentName" ? documentName
                        : part.Name == "extension" ? extension : part.DefaultValue?.ToString();
                    if (value != null) text.Append(Uri.EscapeDataString(value));
                    else if (!part.IsOptional)
                        throw new InvalidOperationException("Configure SwaggerEndpoint explicitly for route parameter '" + part.Name + "'.");
                    else if (text.Length > 0 && segment.Parts.Any(p => p.IsOptional && p.Name == part.Name)
                        && text[text.Length - 1] == '.') text.Length--;
                }
                if (text.Length > 0) segments.Add(text.ToString());
            }
            var path = string.Join("/", segments);
            var context = new DefaultHttpContext();
            context.Request.Path = "/" + path;
            if (Matches(context)) return path;
        }
        throw new InvalidOperationException("No JSON/YAML URL satisfies the Swagger route template for document '" + documentName + "'. Configure SwaggerEndpoint explicitly.");
    }
}
