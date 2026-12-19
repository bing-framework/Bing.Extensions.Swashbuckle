using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using System.Xml.XPath;

namespace Bing.Swashbuckle.XmlComments;

internal sealed partial class XmlCommentInheritanceResolver
{
    private readonly Dictionary<XmlCommentMember, XElement> _xpathRoots = new Dictionary<XmlCommentMember, XElement>();

    private XElement GetXPathRoot(XmlCommentMember source)
    {
        // 仅在 Resolve 完成后创建独立根；绝对路径和祖先轴都不能访问同文件的其他成员。
        if (!_xpathRoots.TryGetValue(source, out var root))
            _xpathRoots.Add(source, root = new XElement(source.Element));
        return root;
    }

    private static InheritdocSelector CompileXPath(XmlCommentMember member, XElement inheritdoc, XAttribute attribute)
    {
        var expression = attribute.Value;
        if (string.IsNullOrWhiteSpace(expression) || expression.Length > MaximumSelectorLength)
            throw Diagnostic(member, inheritdoc, "The inheritdoc XPath selector is empty or exceeds the length limit.");
        var unions = 1;
        var predicateDepth = 0;
        var branchStart = true;
        var absolute = true;
        var quote = '\0';
        foreach (var character in expression)
        {
            if (quote != '\0')
            {
                if (character == quote)
                    quote = '\0';
            }
            else if (character == '\'' || character == '"')
                quote = character;
            else if (character == '[')
                predicateDepth++;
            else if (character == ']')
                predicateDepth--;
            else if (character == '|')
            {
                if (++unions > MaximumSelectorTerms)
                    throw Diagnostic(member, inheritdoc, "The inheritdoc XPath selector exceeds the union limit.");
                if (predicateDepth == 0)
                    branchStart = true;
            }
            // 谓词的上下文是已选节点；只有外层并集的每个分支都从根开始，才可省略来源节。
            else if (branchStart && predicateDepth == 0 && !char.IsWhiteSpace(character) && character != '(')
            {
                absolute &= character == '/';
                branchStart = false;
            }
        }

        var namespaces = new XmlNamespaceManager(new NameTable());
        foreach (var declaration in inheritdoc.AncestorsAndSelf().Reverse().Attributes().Where(item => item.IsNamespaceDeclaration))
        {
            if (declaration.Name.Namespace == XNamespace.Xmlns)
                namespaces.AddNamespace(declaration.Name.LocalName, declaration.Value);
        }
        try
        {
            var xpath = XPathExpression.Compile(expression, namespaces);
            if (xpath.ReturnType != XPathResultType.NodeSet)
                throw Diagnostic(member, inheritdoc, "The inheritdoc XPath selector must return a node set.");
            return new InheritdocSelector(xpath, absolute);
        }
        catch (XPathException error)
        {
            throw Diagnostic(member, inheritdoc, "Invalid inheritdoc XPath selector: " + error.Message);
        }
    }

    private List<XNode> SelectXPath(XmlCommentMember destination, XElement inheritdoc, XPathExpression expression,
        XElement context, bool memberLevel)
    {
        var selected = new List<XNode>();
        try
        {
            var iterator = context.CreateNavigator().Select(expression);
            while (iterator.MoveNext())
            {
                var current = iterator.Current;
                if (!(current.UnderlyingObject is XNode node) || node.Parent == null ||
                    memberLevel && !(node is XElement) || current.NodeType == XPathNodeType.Namespace)
                    throw Diagnostic(destination, inheritdoc,
                        "The inheritdoc XPath selector must return documentation elements at member level or content nodes within a section.");
                if (selected.Count >= MaximumExpandedNodes)
                    throw Diagnostic(destination, inheritdoc, "The inheritdoc XPath selector exceeds the node limit.");
                // XPath 把相邻文本与 CDATA 视为一个逻辑文本节点。
                if (node is XText && node.NextNode is XText)
                    node = new XText(current.Value);
                selected.Add(node);
            }
        }
        catch (XPathException error)
        {
            throw Diagnostic(destination, inheritdoc, "Invalid inheritdoc XPath selector: " + error.Message);
        }
        return selected;
    }

    private void ReplaceWithXPath(XmlCommentMember destination, XElement inheritdoc, XPathExpression expression,
        XElement context, string[] sourceParameters, string[] destinationParameters, TypeParameterMapping typeParameters)
    {
        var copies = new List<XNode>();
        foreach (var node in SelectXPath(destination, inheritdoc, expression, context, false))
        {
            if (node is XElement element)
            {
                copies.Add(CloneDocumentationElement(destination, inheritdoc, element, sourceParameters, destinationParameters, typeParameters));
                continue;
            }
            var length = node is XText text ? text.Value.Length : node is XComment comment ? comment.Value.Length :
                ((XProcessingInstruction)node).Target.Length + ((XProcessingInstruction)node).Data.Length;
            if (_remainingExpandedNodes <= 0)
                throw Diagnostic(destination, inheritdoc, $"The inheritdoc expansion exceeds the shared node limit of {MaximumExpandedNodes}.");
            if (length > _remainingExpandedCharacters)
                throw Diagnostic(destination, inheritdoc, $"The inheritdoc expansion exceeds the shared character limit of {MaximumExpandedCharacters}.");
            _remainingExpandedNodes--;
            _remainingExpandedCharacters -= length;
            copies.Add(node is XText value ? new XText(value.Value) : node is XComment c ? new XComment(c) :
                (XNode)new XProcessingInstruction((XProcessingInstruction)node));
        }
        inheritdoc.ReplaceWith(copies);
    }
}
