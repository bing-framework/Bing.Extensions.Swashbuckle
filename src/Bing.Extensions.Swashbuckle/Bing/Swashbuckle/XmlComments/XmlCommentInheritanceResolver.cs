using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using System.Xml.XPath;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Bing.Swashbuckle.XmlComments;

internal sealed partial class XmlCommentInheritanceResolver
{
    private const int MaximumInheritanceDepth = 128;
    private const int MaximumExpandedNodes = 100000;
    private const int MaximumExpandedCharacters = 4000000;
    private const int MaximumSelectorLength = 1024;
    private const int MaximumSelectorTerms = 16;
    private static readonly BindingFlags DeclaredMembers = BindingFlags.Public | BindingFlags.NonPublic |
        BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private readonly IDictionary<string, XmlCommentMember> _members;
    private readonly XmlCommentMemberIndex _memberIndex;
    private readonly bool _strictNamespaces;
    private readonly bool _useXPath;
    private int _remainingExpandedNodes = MaximumExpandedNodes;
    private int _remainingExpandedCharacters = MaximumExpandedCharacters;

    public XmlCommentInheritanceResolver(IDictionary<string, XmlCommentMember> members, SwaggerXmlCommentsOptionsSnapshot options)
    {
        _members = members;
        _memberIndex = new XmlCommentMemberIndex(options.Assemblies);
        _strictNamespaces = options.StrictNamespaceMatching;
        _useXPath = options.UseXPathSelectors;
    }

    private bool IsTag(XElement element, string name) =>
        _strictNamespaces ? element.Name == name : element.Name.LocalName == name;

    public void ResolveAll()
    {
        foreach (var member in _members.Values)
            Resolve(member, new List<string>());
    }

    private void Resolve(XmlCommentMember member, IList<string> chain)
    {
        if (chain.Contains(member.Name))
        {
            var cycle = string.Join(" -> ", chain.Concat(new[] { member.Name }));
            throw Diagnostic(member, member.Element, $"Circular inheritdoc reference detected: {cycle}.");
        }
        if (chain.Count >= MaximumInheritanceDepth)
            throw Diagnostic(member, member.Element, $"The inheritdoc depth exceeds the limit of {MaximumInheritanceDepth} members.");

        chain.Add(member.Name);
        try
        {
            var inheritdocNodes = member.Element.Descendants().Where(element => IsTag(element, "inheritdoc")).ToArray();
            var selectors = new Dictionary<XElement, InheritdocSelector>();
            foreach (var inheritdoc in inheritdocNodes)
                selectors.Add(inheritdoc, ValidatePlaceholder(member, inheritdoc));

            // 先展开本地片段，避免成员级合并把尚未解析的本地节当作完整覆盖。
            foreach (var inheritdoc in inheritdocNodes.Where(element => !ReferenceEquals(element.Parent, member.Element)))
            {
                var target = ResolveTarget(member, inheritdoc, (string)inheritdoc.Attribute("cref"));
                Resolve(target, chain);
                ExpandSection(member, target, inheritdoc, selectors[inheritdoc]);
            }

            foreach (var inheritdoc in inheritdocNodes.Where(element => ReferenceEquals(element.Parent, member.Element)))
            {
                var cref = (string)inheritdoc.Attribute("cref");
                var target = ResolveTarget(member, inheritdoc, cref);
                Resolve(target, chain);
                MergeDocumentation(member, target, inheritdoc, selectors[inheritdoc]);
                inheritdoc.Remove();
            }
        }
        finally
        {
            chain.RemoveAt(chain.Count - 1);
        }
    }

    private InheritdocSelector ValidatePlaceholder(XmlCommentMember member, XElement inheritdoc)
    {
        var nested = !ReferenceEquals(inheritdoc.Parent, member.Element);
        if (nested && !_useXPath)
        {
            var parent = inheritdoc.Parent;
            if (parent == null || !ReferenceEquals(parent.Parent, member.Element) ||
                (parent.Name.LocalName != "summary" && parent.Name.LocalName != "param" && parent.Name.LocalName != "returns" &&
                 parent.Name.LocalName != "remarks" && parent.Name.LocalName != "value" && parent.Name.LocalName != "example" &&
                 parent.Name.LocalName != "typeparam"))
                throw Diagnostic(member, inheritdoc,
                    "Nested <inheritdoc> elements are supported only directly within a member's <summary>, <param>, <returns>, <remarks>, <value>, <example>, or <typeparam>.");
        }

        var unsupportedAttribute = inheritdoc.Attributes().FirstOrDefault(attribute =>
            !((_useXPath || _strictNamespaces) && attribute.IsNamespaceDeclaration) &&
            attribute.Name != "cref" && attribute.Name != "path" && attribute.Name != "select");
        if (unsupportedAttribute != null)
            throw Diagnostic(member, inheritdoc, $"The inheritdoc attribute '{unsupportedAttribute.Name}' is not supported; use cref and a supported path or select.");
        if (inheritdoc.Elements().Any() || !string.IsNullOrWhiteSpace(inheritdoc.Value))
            throw Diagnostic(member, inheritdoc, "The content of <inheritdoc> is not supported.");

        var path = inheritdoc.Attribute("path");
        var select = inheritdoc.Attribute("select");
        if (path != null && select != null)
            throw Diagnostic(member, inheritdoc, "The inheritdoc selector 'path' cannot be combined with 'select'.");
        var attribute = path ?? select;
        if (attribute == null)
            return null;
        return _useXPath ? CompileXPath(member, inheritdoc, attribute) : ParseSelector(member, inheritdoc, attribute, nested);
    }

    private static InheritdocSelector ParseSelector(XmlCommentMember member, XElement inheritdoc, XAttribute attribute, bool nested)
    {
        InvalidOperationException InvalidSelector() => Diagnostic(member, inheritdoc,
            $"The inheritdoc selector '{attribute.Name.LocalName}' is invalid or unsupported; use the documented limited selector syntax.");

        var text = attribute.Value;
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaximumSelectorLength)
            throw InvalidSelector();

        var pieces = new List<string>();
        var start = 0;
        var inPredicate = false;
        var quote = '\0';
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (quote != '\0')
            {
                if (character == quote)
                    quote = '\0';
                continue;
            }
            if (character == '\'' || character == '"')
                quote = character;
            else if (character == '[')
            {
                if (inPredicate)
                    throw InvalidSelector();
                inPredicate = true;
            }
            else if (character == ']')
            {
                if (!inPredicate)
                    throw InvalidSelector();
                inPredicate = false;
            }
            else if (character == '|' && !inPredicate)
            {
                pieces.Add(text.Substring(start, index - start));
                if (pieces.Count >= MaximumSelectorTerms)
                    throw InvalidSelector();
                start = index + 1;
            }
        }
        if (quote != '\0' || inPredicate)
            throw InvalidSelector();
        pieces.Add(text.Substring(start));

        var terms = new List<SelectorTerm>();
        foreach (var piece in pieces)
        {
            var termText = piece.Trim();
            if (termText.Length == 0)
                throw InvalidSelector();
            var rooted = termText.StartsWith("/", StringComparison.Ordinal);
            if (rooted)
                termText = termText.Substring(1);
            var content = termText.EndsWith("/node()", StringComparison.Ordinal);
            if (content)
                termText = termText.Substring(0, termText.Length - "/node()".Length).TrimEnd();
            if (termText == "node()")
            {
                terms.Add(new SelectorTerm(null, null, null, rooted, content, true));
                continue;
            }

            var predicateIndex = termText.IndexOf('[');
            var name = (predicateIndex < 0 ? termText : termText.Substring(0, predicateIndex)).Trim();
            if (name != "*" && !IsSelectorName(name))
                throw InvalidSelector();
            string attributeName = null;
            string attributeValue = null;
            if (predicateIndex >= 0)
            {
                if (!termText.EndsWith("]", StringComparison.Ordinal))
                    throw InvalidSelector();
                var predicate = termText.Substring(predicateIndex + 1, termText.Length - predicateIndex - 2).Trim();
                var equalsIndex = predicate.IndexOf('=');
                if (equalsIndex < 0)
                    throw InvalidSelector();
                var left = predicate.Substring(0, equalsIndex).Trim();
                var right = predicate.Substring(equalsIndex + 1).Trim();
                if (!left.StartsWith("@", StringComparison.Ordinal) || !IsSelectorName(left.Substring(1)) ||
                    right.Length < 2 || (right[0] != '\'' && right[0] != '"') || right[right.Length - 1] != right[0] ||
                    right.IndexOf(right[0], 1, right.Length - 2) >= 0)
                    throw InvalidSelector();
                attributeName = left.Substring(1);
                attributeValue = right.Substring(1, right.Length - 2);
            }
            terms.Add(new SelectorTerm(name, attributeName, attributeValue, rooted, content, false));
        }

        if (!nested && terms.Any(term => term.IsNode || term.Content) ||
            nested && terms.Any(term => term.Rooted || term.Content) &&
            (terms.Count != 1 || !terms[0].Rooted || !terms[0].Content || terms[0].IsNode) ||
            nested && terms.Any(term => term.IsNode) && (terms.Count != 1 || terms[0].Rooted || terms[0].Content))
            throw InvalidSelector();

        return new InheritdocSelector(terms.ToArray());
    }

    private static bool IsSelectorName(string name)
    {
        if (string.IsNullOrEmpty(name) || !IsSelectorNameStart(name[0]))
            return false;
        for (var index = 1; index < name.Length; index++)
        {
            var character = name[index];
            if (!IsSelectorNameStart(character) && (character < '0' || character > '9') &&
                character != '-' && character != '.')
                return false;
        }
        return true;
    }

    private static bool IsSelectorNameStart(char character) =>
        character == '_' || character >= 'A' && character <= 'Z' || character >= 'a' && character <= 'z';

    private sealed class SelectorTerm
    {
        public SelectorTerm(string name, string attributeName, string attributeValue, bool rooted, bool content, bool isNode)
        {
            Name = name;
            AttributeName = attributeName;
            AttributeValue = attributeValue;
            Rooted = rooted;
            Content = content;
            IsNode = isNode;
        }

        public string Name { get; }
        public string AttributeName { get; }
        public string AttributeValue { get; }
        public bool Rooted { get; }
        public bool Content { get; }
        public bool IsNode { get; }

        public bool Matches(XElement element)
        {
            if (element.Name.Namespace != XNamespace.None || Name != "*" && element.Name.LocalName != Name)
                return false;
            if (AttributeName == null)
                return true;
            var attribute = element.Attribute(AttributeName);
            return attribute != null && !attribute.IsNamespaceDeclaration &&
                   string.Equals(attribute.Value, AttributeValue, StringComparison.Ordinal);
        }
    }

    private sealed class InheritdocSelector
    {
        private readonly SelectorTerm[] _terms;

        public InheritdocSelector(SelectorTerm[] terms) => _terms = terms;
        public InheritdocSelector(XPathExpression expression, bool absolute)
        {
            Expression = expression;
            IsAbsolute = absolute;
        }
        public bool IsAbsolute { get; }
        public XPathExpression Expression { get; }
        public bool IsRootedContent => _terms.Length == 1 && _terms[0].Rooted && _terms[0].Content;
        public bool IsAllContent => _terms.Length == 1 && _terms[0].IsNode;
        public bool Matches(XElement element) => _terms.Any(term => term.Matches(element));
    }

    private void ExpandSection(XmlCommentMember destination, XmlCommentMember source, XElement inheritdoc, InheritdocSelector selector)
    {
        var section = inheritdoc.Ancestors().First(element => ReferenceEquals(element.Parent, destination.Element));
        var sectionName = section.Name.LocalName;
        var sourceInfo = _memberIndex.GetMemberOrNull(source.Name);
        var destinationInfo = _memberIndex.GetMemberOrNull(destination.Name);
        var sourceParameters = GetParameters(sourceInfo);
        var destinationParameters = GetParameters(destinationInfo);
        var typeParameters = GetTypeParameterMapping(sourceInfo, destinationInfo);

        if (selector != null && selector.Expression == null && selector.IsRootedContent)
        {
            var explicitSections = source.Element.Elements().Where(selector.Matches).Take(2).ToArray();
            if (explicitSections.Length > 1)
                throw Diagnostic(destination, inheritdoc,
                    $"The inheritdoc selector requires a unique source section in '{source.Name}'; found 2 or more.");
            if (explicitSections.Length == 0)
            {
                inheritdoc.Remove();
                return;
            }

            var explicitCopy = CloneDocumentationElement(destination, inheritdoc, explicitSections[0],
                sourceParameters, destinationParameters, typeParameters);
            inheritdoc.ReplaceWith(explicitCopy.Nodes().ToArray());
            return;
        }

        var destinationParameterName = (string)section.Attribute("name");
        var sourceParameterName = destinationParameterName;
        if (IsTag(section, "param") &&
            (sourceInfo is MethodBase && destinationInfo is MethodBase ||
             sourceInfo is PropertyInfo && destinationInfo is PropertyInfo && sourceParameters.Length > 0 && destinationParameters.Length > 0))
        {
            var position = FindPosition(destinationParameterName, destinationParameters);
            sourceParameterName = position >= 0 && position < sourceParameters.Length ? sourceParameters[position] : null;
        }

        var typeParameterNames = IsTag(section, "typeparam")
            ? GetSourceTypeParameterNames(destination, inheritdoc, destinationParameterName, typeParameters)
            : Array.Empty<string>();
        // 带选择器时保持上下文节的完整名称，避免把其他命名空间的同名节当作来源。
        var contextRoot = selector?.Expression != null ? GetXPathRoot(source) : source.Element;
        var matchingSections = contextRoot.Elements().Where(element =>
            (selector == null && !_strictNamespaces ? element.Name.LocalName == sectionName : element.Name == section.Name) &&
            (!_useXPath || GetElementKey(element) == GetElementKey(section)) &&
            (!IsTag(section, "param") || (!string.IsNullOrEmpty(sourceParameterName) &&
                string.Equals((string)element.Attribute("name"), sourceParameterName, StringComparison.Ordinal))) &&
            (!IsTag(section, "typeparam") || typeParameterNames.Contains((string)element.Attribute("name"), StringComparer.Ordinal))).ToArray();
        if (selector?.Expression != null && (matchingSections.Length == 1 || selector.IsAbsolute))
        {
            // 同一并集的相对分支以来源节为上下文，绝对分支由 XPath 引擎回到隔离后的成员根。
            var context = matchingSections.Length == 1 ? matchingSections[0] : contextRoot;
            ReplaceWithXPath(destination, inheritdoc, selector.Expression, context, sourceParameters, destinationParameters, typeParameters);
            return;
        }

        if (matchingSections.Length != 1)
        {
            var parameter = sectionName == "param" || sectionName == "typeparam" ? $" for parameter '{destinationParameterName}'" : string.Empty;
            throw Diagnostic(destination, inheritdoc,
                $"Nested inheritdoc requires exactly one <{sectionName}>{parameter} in target '{source.Name}'; found {matchingSections.Length}.");
        }

        if (selector == null || selector.IsAllContent)
        {
            var copy = CloneDocumentationElement(destination, inheritdoc, matchingSections[0], sourceParameters, destinationParameters, typeParameters);
            inheritdoc.ReplaceWith(copy.Nodes().ToArray());
            return;
        }

        // 保持来源顺序；每个选中节点只复制一次，并在分配前使用原有预算检查。
        var copies = new List<XElement>();
        foreach (var child in matchingSections[0].Elements().Where(selector.Matches))
            copies.Add(CloneDocumentationElement(destination, inheritdoc, child, sourceParameters, destinationParameters, typeParameters));
        inheritdoc.ReplaceWith(copies);
    }

    private XmlCommentMember ResolveTarget(XmlCommentMember member, XElement inheritdoc, string cref)
    {
        if (_memberIndex.IsAmbiguousAlias(member.Name))
            throw Diagnostic(member, inheritdoc,
                $"The {AliasKind(member.Name)} member '{member.Name}' is ambiguous; specify its full compiler-generated member ID.");
        if (!string.IsNullOrWhiteSpace(cref))
        {
            if (_memberIndex.IsAmbiguousAlias(cref))
                throw Diagnostic(member, inheritdoc,
                    $"The {AliasKind(cref)} target '{cref}' is ambiguous; specify its full compiler-generated member ID.");
            if (_members.TryGetValue(cref, out var explicitTarget))
                return explicitTarget;

            throw Diagnostic(member, inheritdoc, $"inheritdoc target '{cref}' was not found in the registered XML documents.");
        }

        if (!_memberIndex.TryGet(member.Name, out var reflectionMember))
            throw Diagnostic(member, inheritdoc,
                "Implicit inheritdoc could not map this XML member to a registered assembly member; specify cref.");

        var explicitSlot = XmlInterfaceDispatch.IsExplicit(reflectionMember);
        var unique = !explicitSlot && XmlCommentMemberIndex.RequiresUniqueInterfaceSource(reflectionMember);
        var candidates = new List<string>();
        foreach (var inherited in XmlCommentMemberIndex.GetInheritedMembers(reflectionMember))
        {
            if ((explicitSlot || reflectionMember.DeclaringType?.IsInterface == false) &&
                inherited.DeclaringType?.IsInterface == true && (inherited is MethodInfo || inherited is PropertyInfo))
            {
                var specific = ResolveDispatchTarget(member, inheritdoc, reflectionMember.DeclaringType, inherited);
                if (specific != null)
                    return specific;
            }

            foreach (var name in _memberIndex.GetDocumentNames(inherited))
            {
                candidates.Add(name);
                if (!unique && _members.TryGetValue(name, out var target))
                    return target;
            }
        }

        if (unique)
        {
            var available = candidates.Distinct(StringComparer.Ordinal).Where(candidate => _members.ContainsKey(candidate))
                .GroupBy(candidate => _memberIndex.GetCanonicalMemberName(candidate), StringComparer.Ordinal)
                .Select(group => group.FirstOrDefault(candidate => string.Equals(candidate, group.Key, StringComparison.Ordinal)) ?? group.First())
                .ToArray();
            if (available.Length > 1)
                throw Diagnostic(member, inheritdoc,
                    $"Implicit inheritdoc target is ambiguous between {string.Join(", ", available)}; specify cref to select a target.");
            if (available.Length == 1)
                return _members[available[0]];
        }

        var attempted = candidates.Count == 0 ? "no base or interface members were found" : string.Join(", ", candidates);
        throw Diagnostic(member, inheritdoc,
            $"Implicit inheritdoc target was not found in the registered XML documents ({attempted}); specify cref to select a target.");
    }

    private XmlCommentMember ResolveDispatchTarget(XmlCommentMember member, XElement inheritdoc, Type owner, MemberInfo slot)
    {
        if (!XmlInterfaceDispatch.TryGetOverrides(owner, slot, out var bodies))
            throw Diagnostic(member, inheritdoc, "Cannot establish the interface dispatch slot from metadata; specify cref.");

        // 沿同一槽选择有文档的最具体声明。不可比较的分支必须由调用方消歧。
        var documented = bodies.Select(body => new
        {
            Owner = body.DeclaringType,
            Name = _memberIndex.GetDocumentNames(body).FirstOrDefault(_members.ContainsKey)
        }).Where(candidate => candidate.Name != null).ToArray();
        var nearest = documented.Where(candidate => !documented.Any(other => other.Owner.GetInterfaces().Contains(candidate.Owner)))
            .Select(candidate => candidate.Name).Distinct(StringComparer.Ordinal).OrderBy(name => name, StringComparer.Ordinal).ToArray();
        if (nearest.Length > 1)
            throw Diagnostic(member, inheritdoc,
                $"Implicit inheritdoc target is ambiguous between {string.Join(", ", nearest)}; specify cref to select a target.");
        return nearest.Length == 1 ? _members[nearest[0]] : null;
    }

    private void MergeDocumentation(XmlCommentMember destination, XmlCommentMember source, XElement inheritdoc, InheritdocSelector selector)
    {
        var destinationInfo = _memberIndex.GetMemberOrNull(destination.Name);
        var sourceInfo = _memberIndex.GetMemberOrNull(source.Name);
        var sourceParameters = GetParameters(sourceInfo);
        var destinationParameters = GetParameters(destinationInfo);
        var typeParameters = GetTypeParameterMapping(sourceInfo, destinationInfo);
        var qualified = _strictNamespaces || selector != null;
        var elements = selector?.Expression != null
            ? SelectXPath(destination, inheritdoc, selector.Expression, GetXPathRoot(source), true).Cast<XElement>().ToArray()
            : source.Element.Elements().Where(element => selector == null || selector.Matches(element)).ToArray();
        foreach (var inheritedElement in elements.Where(element => !IsTag(element, "inheritdoc")))
        {
            var name = inheritedElement.Name.LocalName;
            if (IsTag(inheritedElement, "param") || IsTag(inheritedElement, "typeparam"))
            {
                var qualifiedName = qualified ? inheritedElement.Name : null;
                var inheritedName = (string)inheritedElement.Attribute("name");
                if (name == "typeparam" && typeParameters.IsKnown && FindPosition(inheritedName, typeParameters.SourceNames) >= 0)
                {
                    var mappedTypeName = MapTypeParameterName(destination, inheritdoc, inheritedName, typeParameters, allowUnmapped: true);
                    if (mappedTypeName == null || HasLocalByName(destination.Element, name, mappedTypeName, qualifiedName))
                        continue;
                    var matchingNames = GetSourceTypeParameterNames(destination, inheritdoc, mappedTypeName, typeParameters);
                    var matchingCount = elements.Count(element => IsTag(element, "typeparam") &&
                        (!qualified || element.Name == inheritedElement.Name) &&
                        matchingNames.Contains((string)element.Attribute("name"), StringComparer.Ordinal));
                    if (matchingCount != 1)
                        throw Diagnostic(destination, inheritdoc, $"Cannot merge <typeparam> for '{mappedTypeName}'; found {matchingCount} matching source sections.");

                    destination.Element.Add(CloneDocumentationElement(destination, inheritdoc, inheritedElement,
                        sourceParameters, destinationParameters, typeParameters, mappedTypeName));
                    continue;
                }

                var sourceNames = name == "param" ? sourceParameters : typeParameters.SourceNames;
                var destinationNames = name == "param" ? destinationParameters : typeParameters.DestinationNames;
                var canMapByPosition = HasUsableNames(sourceNames) && HasUsableNames(destinationNames);
                var position = canMapByPosition ? FindPosition(inheritedName, sourceNames) : -1;

                if ((canMapByPosition && position >= 0 && HasLocalByPosition(destination.Element, name, destinationNames, position, qualifiedName)) ||
                    ((!canMapByPosition || position < 0) && HasLocalByName(destination.Element, name, inheritedName, qualifiedName)))
                    continue;

                var mappedName = position >= 0 && position < destinationNames.Length ? destinationNames[position] : null;
                var copy = CloneDocumentationElement(destination, inheritdoc, inheritedElement, sourceParameters, destinationParameters, typeParameters, mappedName);
                destination.Element.Add(copy);
                continue;
            }

            var key = GetElementKey(inheritedElement);
            if (destination.Element.Elements().Any(element =>
                    !IsTag(element, "inheritdoc") && (!qualified || element.Name == inheritedElement.Name) &&
                    string.Equals(GetElementKey(element), key, StringComparison.Ordinal)))
                continue;

            destination.Element.Add(CloneDocumentationElement(destination, inheritdoc, inheritedElement, sourceParameters, destinationParameters, typeParameters));
        }
    }

    private XElement CloneDocumentationElement(XmlCommentMember destination, XElement inheritdoc, XElement element,
        string[] sourceParameters, string[] destinationParameters, TypeParameterMapping typeParameters, string mappedRootName = null)
    {
        ReserveExpansion(destination, inheritdoc, element, sourceParameters, destinationParameters, typeParameters, mappedRootName);
        var copy = new XElement(element);
        if (mappedRootName != null)
            copy.SetAttributeValue("name", mappedRootName);
        // 只改复制片段中的参数引用，保留源 XML、本地片段与其他标记的原文。
        foreach (var parameterReference in copy.DescendantsAndSelf().Where(node => IsTag(node, "paramref") || IsTag(node, "typeparamref")))
        {
            var attribute = parameterReference.Attribute("name");
            if (attribute == null)
                continue;
            var mappedName = parameterReference.Name.LocalName == "typeparamref"
                ? MapTypeParameterReferenceName(destination, inheritdoc, attribute.Value, typeParameters)
                : MapParameterName(attribute.Value, sourceParameters, destinationParameters);
            attribute.Value = mappedName;
        }

        return copy;
    }

    private void ReserveExpansion(XmlCommentMember destination, XElement inheritdoc, XElement element,
        string[] sourceParameters, string[] destinationParameters, TypeParameterMapping typeParameters, string mappedRootName)
    {
        var remainingNodes = _remainingExpandedNodes;
        var remainingCharacters = _remainingExpandedCharacters;

        void ConsumeNode()
        {
            if (remainingNodes == 0)
                throw Diagnostic(destination, inheritdoc, $"The inheritdoc expansion exceeds the shared node limit of {MaximumExpandedNodes}.");
            remainingNodes--;
        }

        void ConsumeCharacters(int count)
        {
            if (count > remainingCharacters)
                throw Diagnostic(destination, inheritdoc, $"The inheritdoc expansion exceeds the shared character limit of {MaximumExpandedCharacters}.");
            remainingCharacters -= count;
        }

        // 在复制前计算预算，避免重复继承先分配出超限的对象树。
        foreach (var node in element.DescendantNodesAndSelf())
        {
            ConsumeNode();
            if (node is XElement child)
            {
                ConsumeCharacters(child.Name.LocalName.Length);
                ConsumeCharacters(child.Name.NamespaceName.Length);
                foreach (var attribute in child.Attributes())
                {
                    ConsumeNode();
                    ConsumeCharacters(attribute.Name.LocalName.Length);
                    ConsumeCharacters(attribute.Name.NamespaceName.Length);
                    var value = attribute.Value;
                    if (attribute.Name == "name")
                    {
                        if (ReferenceEquals(child, element) && mappedRootName != null)
                            value = mappedRootName;
                        else if (IsTag(child, "paramref"))
                            value = MapParameterName(value, sourceParameters, destinationParameters);
                        else if (IsTag(child, "typeparamref"))
                            value = MapTypeParameterReferenceName(destination, inheritdoc, value, typeParameters);
                    }
                    ConsumeCharacters(value.Length);
                }
            }
            else if (node is XText text)
                ConsumeCharacters(text.Value.Length);
            else if (node is XComment comment)
                ConsumeCharacters(comment.Value.Length);
            else if (node is XProcessingInstruction instruction)
            {
                ConsumeCharacters(instruction.Target.Length);
                ConsumeCharacters(instruction.Data.Length);
            }
        }

        _remainingExpandedNodes = remainingNodes;
        _remainingExpandedCharacters = remainingCharacters;
    }

    private static string MapParameterName(string name, string[] sourceNames, string[] destinationNames)
    {
        if (!HasUsableNames(sourceNames) || !HasUsableNames(destinationNames))
            return name;
        var position = FindPosition(name, sourceNames);
        return position >= 0 && position < destinationNames.Length ? destinationNames[position] : name;
    }

    private static string[] GetSourceTypeParameterNames(XmlCommentMember destination, XElement inheritdoc,
        string destinationName, TypeParameterMapping mapping)
    {
        if (string.IsNullOrEmpty(destinationName))
            return Array.Empty<string>();
        if (!mapping.IsKnown)
            return new[] { destinationName };
        var destinationCount = mapping.DestinationNames.Count(name => string.Equals(name, destinationName, StringComparison.Ordinal));
        if (destinationCount == 0)
            return Array.Empty<string>();
        if (destinationCount > 1)
            throw Diagnostic(destination, inheritdoc, $"Cannot map <typeparam> '{destinationName}' because the destination name is ambiguous.");
        if (mapping.HasAmbiguousBinding)
            throw Diagnostic(destination, inheritdoc, $"Cannot map <typeparam> '{destinationName}' because multiple inherited generic bindings exist.");
        var sourceNames = mapping.SourceNames.Where((name, index) =>
            string.Equals(mapping.MappedDestinationNames[index], destinationName, StringComparison.Ordinal)).ToArray();
        if (sourceNames.Any(name => mapping.SourceNames.Count(candidate => string.Equals(candidate, name, StringComparison.Ordinal)) != 1))
            throw Diagnostic(destination, inheritdoc, $"Cannot map <typeparam> '{destinationName}' because a source name is ambiguous.");
        return sourceNames;
    }

    private static string MapTypeParameterName(XmlCommentMember destination, XElement inheritdoc, string name,
        TypeParameterMapping mapping, bool allowUnmapped)
    {
        if (!mapping.IsKnown || string.IsNullOrEmpty(name))
            return name;
        var position = FindPosition(name, mapping.SourceNames);
        if (position < 0)
            return name;
        if (mapping.HasAmbiguousBinding || mapping.SourceNames.Count(candidate => string.Equals(candidate, name, StringComparison.Ordinal)) != 1)
            throw Diagnostic(destination, inheritdoc, $"Cannot map type parameter '{name}' because its source binding is ambiguous.");
        var mappedName = mapping.MappedDestinationNames[position];
        if (mappedName == null)
        {
            if (allowUnmapped)
                return null;
            throw Diagnostic(destination, inheritdoc, $"Cannot map type parameter reference '{name}' to a destination type parameter.");
        }
        if (mapping.DestinationNames.Count(candidate => string.Equals(candidate, mappedName, StringComparison.Ordinal)) != 1)
            throw Diagnostic(destination, inheritdoc, $"Cannot map type parameter '{name}' because destination parameter '{mappedName}' is ambiguous.");
        return mappedName;
    }

    private static string MapTypeParameterReferenceName(XmlCommentMember destination, XElement inheritdoc, string name,
        TypeParameterMapping mapping)
    {
        var owner = mapping.Owner;
        if (owner == null || string.IsNullOrEmpty(name))
            return MapTypeParameterName(destination, inheritdoc, name, mapping, allowUnmapped: false);

        // 方法参数在源码中遮蔽所属类型参数；优先保持其语言作用域。
        if (FindPosition(name, mapping.SourceNames) >= 0)
        {
            if (!mapping.IsKnown)
                throw Diagnostic(destination, inheritdoc, $"Cannot map method type parameter reference '{name}' to the destination member.");
            return MapTypeParameterName(destination, inheritdoc, name, mapping, allowUnmapped: false);
        }

        if (FindPosition(name, owner.SourceNames) < 0)
            return name;

        var mappedName = MapTypeParameterName(destination, inheritdoc, name, owner, allowUnmapped: false);
        if (FindPosition(mappedName, mapping.DestinationNames) >= 0)
            throw Diagnostic(destination, inheritdoc,
                $"Cannot map declaring type parameter reference '{name}' to '{mappedName}' because it is shadowed by a destination method type parameter.");
        return mappedName;
    }

    private static TypeParameterMapping GetTypeParameterMapping(MemberInfo source, MemberInfo destination, bool allowUnrelatedPosition = true,
        MemberInfo sourceOwnerMember = null, MemberInfo destinationOwnerMember = null)
    {
        var sourceNames = GetTypeParameters(source);
        var destinationNames = GetTypeParameters(destination);
        var known = (source is Type || source is MethodInfo) && (destination is Type || destination is MethodInfo);
        var mappedNames = new string[sourceNames.Length];
        var ambiguous = false;

        if (source is Type sourceType && destination is Type destinationType && sourceType.IsGenericType)
        {
            var definition = sourceType.IsGenericTypeDefinition ? sourceType : sourceType.GetGenericTypeDefinition();
            var inheritedTypes = new List<Type>();
            for (var baseType = destinationType.BaseType; baseType != null; baseType = baseType.BaseType)
                inheritedTypes.Add(baseType);
            inheritedTypes.AddRange(destinationType.GetInterfaces());
            var bindings = inheritedTypes.Where(candidate => candidate.IsGenericType &&
                candidate.GetGenericTypeDefinition() == definition).Distinct().ToArray();
            if (bindings.Length > 1)
            {
                var selected = FindUniqueInterfaceBinding(bindings, destinationType, sourceOwnerMember, destinationOwnerMember);
                if (selected == null)
                    ambiguous = true;
                else
                    bindings = new[] { selected };
            }
            if (bindings.Length == 1)
            {
                var destinationArguments = destinationType.IsGenericType ? destinationType.GetGenericArguments() : Type.EmptyTypes;
                var sourceArguments = bindings[0].GetGenericArguments();
                for (var index = 0; index < sourceArguments.Length && index < mappedNames.Length; index++)
                {
                    var argument = sourceArguments[index];
                    if (argument.IsGenericParameter && destinationArguments.Contains(argument))
                        mappedNames[index] = argument.Name;
                }
            }
            else if (bindings.Length == 0 && allowUnrelatedPosition)
                MapByPosition(destinationNames, mappedNames);
            else if (bindings.Length == 0)
                MapByName(sourceNames, destinationNames, mappedNames);
        }
        else if ((source is MethodInfo && destination is MethodInfo) || (source is Type && destination is Type))
            MapByPosition(destinationNames, mappedNames);

        // 成员所属类型和方法自身拥有独立的泛型作用域，不能混合根 <typeparam> 节。
        var owner = source != null && destination != null && !(source is Type) && !(destination is Type) &&
            source.DeclaringType != null && destination.DeclaringType != null
            ? GetTypeParameterMapping(source.DeclaringType, destination.DeclaringType, allowUnrelatedPosition: false,
                sourceOwnerMember: source, destinationOwnerMember: destination)
            : null;
        return new TypeParameterMapping(sourceNames, destinationNames, mappedNames, known, ambiguous, owner);
    }

    private static Type FindUniqueInterfaceBinding(Type[] bindings, Type destinationType, MemberInfo source, MemberInfo destination)
    {
        if (source?.DeclaringType?.IsInterface != true ||
            !((source is MethodInfo && destination is MethodInfo) || (source is PropertyInfo && destination is PropertyInfo)))
            return null;

        if (destinationType.IsInterface && !XmlInterfaceDispatch.IsExplicit(destination))
            return FindUniqueRedeclaredInterfaceBinding(bindings, destinationType, source, destination);

        var destinationSlot = destinationType.IsInterface ? XmlInterfaceDispatch.GetDeclaration(destination) : null;
        if (destinationType.IsInterface && destinationSlot == null)
            return null;

        Type selected = null;
        foreach (var binding in bindings)
        {
            var bound = GetBoundMember(source, binding);
            if (bound == null)
                return null;
            var slot = XmlInterfaceDispatch.IsExplicit(bound) ? XmlInterfaceDispatch.GetDeclaration(bound) : bound;
            if (slot == null)
                return null;
            if (destinationSlot != null)
            {
                if (destinationSlot.DeclaringType != slot.DeclaringType || !destinationSlot.Equals(slot))
                    continue;
                if (selected != null)
                    return null;
                selected = binding;
                continue;
            }

            var accessors = slot is PropertyInfo property ? property.GetAccessors(nonPublic: true) : new[] { (MethodInfo)slot };
            if (accessors.Length == 0)
                return null;
            InterfaceMapping map;
            try
            {
                map = destinationType.GetInterfaceMap(slot.DeclaringType);
            }
            catch (ArgumentException)
            {
                return null;
            }
            catch (NotSupportedException)
            {
                return null;
            }
            catch (InvalidOperationException)
            {
                return null;
            }

            if (map.InterfaceMethods == null || map.TargetMethods == null || map.InterfaceMethods.Length != map.TargetMethods.Length)
                return null;

            var matches = true;
            foreach (var accessor in accessors)
            {
                var matchingIndexes = new List<int>();
                for (var index = 0; index < map.InterfaceMethods.Length; index++)
                {
                    if (!TryMatchMemberDefinition(accessor, map.InterfaceMethods[index], out var sameDefinition))
                        return null;
                    if (sameDefinition)
                        matchingIndexes.Add(index);
                }

                // 无法唯一识别来源定义时不推测；属性的全部访问器都必须对应目标属性。
                if (matchingIndexes.Count != 1)
                    return null;
                var targetMethod = map.TargetMethods[matchingIndexes[0]];
                if (targetMethod == null)
                    return null;
                if (!XmlCommentMemberIndex.MatchesImplementation(destination, targetMethod))
                {
                    matches = false;
                    break;
                }
            }

            if (!matches)
                continue;
            if (selected != null)
                return null;
            selected = binding;
        }

        return selected;
    }

    private static MemberInfo GetBoundMember(MemberInfo source, Type binding)
    {
        IEnumerable<MemberInfo> candidates = source is MethodInfo
            ? binding.GetMethods(DeclaredMembers).Cast<MemberInfo>()
            : binding.GetProperties(DeclaredMembers).Cast<MemberInfo>();
        MemberInfo result = null;
        foreach (var candidate in candidates)
        {
            if (!TryMatchMemberDefinition(source, candidate, out var sameDefinition))
                return null;
            if (!sameDefinition)
                continue;
            if (result != null)
                return null;
            result = candidate;
        }
        return result;
    }

    private static Type FindUniqueRedeclaredInterfaceBinding(Type[] bindings, Type destinationType, MemberInfo source, MemberInfo destination)
    {
        if (destination.DeclaringType != destinationType)
            return null;

        Type selected = null;
        foreach (var binding in bindings)
        {
            var constructedSource = GetBoundMember(source, binding);
            if (constructedSource == null)
                return null;
            var matches = constructedSource is MethodInfo sourceMethod && destination is MethodInfo destinationMethod
                ? SameRedeclaredMethodSignature(sourceMethod, destinationMethod)
                : constructedSource is PropertyInfo sourceProperty && destination is PropertyInfo destinationProperty &&
                  SameRedeclaredPropertySignature(sourceProperty, destinationProperty);
            if (!matches)
                continue;
            if (selected != null)
                return null;
            selected = binding;
        }

        // new 接口成员是独立的声明槽；唯一签名只用于文档泛型映射，并不证明运行时实现关系。
        return selected;
    }

    private static bool SameRedeclaredPropertySignature(PropertyInfo source, PropertyInfo destination)
    {
        if (!string.Equals(source.Name, destination.Name, StringComparison.Ordinal) ||
            !SameConstructedSignatureType(source.PropertyType, destination.PropertyType) ||
            !SameParameterSignatures(source.GetIndexParameters(), destination.GetIndexParameters()))
            return false;

        var sourceGetter = source.GetGetMethod(nonPublic: true);
        var destinationGetter = destination.GetGetMethod(nonPublic: true);
        var sourceSetter = source.GetSetMethod(nonPublic: true);
        var destinationSetter = destination.GetSetMethod(nonPublic: true);
        if ((sourceGetter == null) != (destinationGetter == null) || (sourceSetter == null) != (destinationSetter == null) ||
            (sourceGetter == null && sourceSetter == null))
            return false;

        return (sourceGetter == null || SameRedeclaredMethodSignature(sourceGetter, destinationGetter)) &&
               (sourceSetter == null || SameRedeclaredMethodSignature(sourceSetter, destinationSetter));
    }

    private static bool SameRedeclaredMethodSignature(MethodInfo source, MethodInfo destination)
    {
        if (!source.IsPublic || !source.IsVirtual || source.IsStatic ||
            !destination.IsPublic || !destination.IsVirtual || destination.IsStatic ||
            (destination.Attributes & MethodAttributes.NewSlot) == 0 ||
            !string.Equals(source.Name, destination.Name, StringComparison.Ordinal) ||
            source.CallingConvention != destination.CallingConvention ||
            !SameParameterSignature(source.ReturnParameter, destination.ReturnParameter) ||
            !SameParameterSignatures(source.GetParameters(), destination.GetParameters()) ||
            !XmlNullableSignatureComparer.SameMethod(source, destination))
            return false;

        var sourceArguments = source.GetGenericArguments();
        var destinationArguments = destination.GetGenericArguments();
        if (sourceArguments.Length != destinationArguments.Length)
            return false;
        for (var index = 0; index < sourceArguments.Length; index++)
        {
            if (sourceArguments[index].GenericParameterAttributes != destinationArguments[index].GenericParameterAttributes ||
                HasUnmanagedConstraint(sourceArguments[index]) != HasUnmanagedConstraint(destinationArguments[index]))
                return false;
            var sourceConstraints = sourceArguments[index].GetGenericParameterConstraints();
            var destinationConstraints = destinationArguments[index].GetGenericParameterConstraints();
            if (sourceConstraints.Length != destinationConstraints.Length)
                return false;
            var used = new bool[destinationConstraints.Length];
            for (var sourceConstraintIndex = 0; sourceConstraintIndex < sourceConstraints.Length; sourceConstraintIndex++)
            {
                var constraint = sourceConstraints[sourceConstraintIndex];
                var found = false;
                for (var constraintIndex = 0; constraintIndex < destinationConstraints.Length; constraintIndex++)
                {
                    if (used[constraintIndex] || !SameConstructedSignatureType(constraint, destinationConstraints[constraintIndex], source.DeclaringType) ||
                        !XmlNullableSignatureComparer.SameConstraint(source.DeclaringType, sourceArguments[index], sourceConstraintIndex, constraint,
                            destinationArguments[index], constraintIndex, destinationConstraints[constraintIndex]))
                        continue;
                    used[constraintIndex] = true;
                    found = true;
                    break;
                }
                if (!found)
                    return false;
            }
        }
        return true;
    }

    private static bool HasUnmanagedConstraint(Type genericParameter)
    {
        // unmanaged 与 struct 的 CLR 约束标志相同；编译器使用此元数据区分它们。
        return genericParameter.GetCustomAttributesData().Any(attribute =>
            attribute.AttributeType.FullName == "System.Runtime.CompilerServices.IsUnmanagedAttribute");
    }

    private static bool SameParameterSignatures(ParameterInfo[] source, ParameterInfo[] destination)
    {
        if (source.Length != destination.Length)
            return false;
        for (var index = 0; index < source.Length; index++)
        {
            if (!SameParameterSignature(source[index], destination[index]))
                return false;
        }
        return true;
    }

    private static bool SameParameterSignature(ParameterInfo source, ParameterInfo destination)
    {
        if (source.IsIn != destination.IsIn || source.IsOut != destination.IsOut ||
            !SameConstructedSignatureType(source.ParameterType, destination.ParameterType))
            return false;
        return SameSignatureModifiers(source.GetRequiredCustomModifiers(), destination.GetRequiredCustomModifiers()) &&
               SameSignatureModifiers(source.GetOptionalCustomModifiers(), destination.GetOptionalCustomModifiers());
    }

    private static bool SameSignatureModifiers(Type[] source, Type[] destination)
    {
        if (source.Length != destination.Length)
            return false;
        for (var index = 0; index < source.Length; index++)
        {
            if (!SameConstructedSignatureType(source[index], destination[index]))
                return false;
        }
        return true;
    }

    private static bool SameConstructedSignatureType(Type source, Type destination, Type constructedSourceOwner = null)
    {
        // 反射返回的方法泛型约束可能仍引用接口定义参数，须按当前构造绑定替换。
        if (constructedSourceOwner != null && constructedSourceOwner.IsGenericType && source.IsGenericParameter && source.DeclaringMethod == null)
        {
            var definitionArguments = constructedSourceOwner.GetGenericTypeDefinition().GetGenericArguments();
            var argumentIndex = Array.IndexOf(definitionArguments, source);
            if (argumentIndex >= 0)
                source = constructedSourceOwner.GetGenericArguments()[argumentIndex];
        }

        if (source == destination)
            return true;
        if (source.IsGenericParameter || destination.IsGenericParameter)
            return source.IsGenericParameter && destination.IsGenericParameter && source.DeclaringMethod != null &&
                   destination.DeclaringMethod != null && source.GenericParameterPosition == destination.GenericParameterPosition;
        if (source.IsByRef || destination.IsByRef)
            return source.IsByRef && destination.IsByRef && SameConstructedSignatureType(source.GetElementType(), destination.GetElementType(), constructedSourceOwner);
        if (source.IsPointer || destination.IsPointer)
            return source.IsPointer && destination.IsPointer && SameConstructedSignatureType(source.GetElementType(), destination.GetElementType(), constructedSourceOwner);
        if (source.IsArray || destination.IsArray)
        {
            if (!source.IsArray || !destination.IsArray || source.GetArrayRank() != destination.GetArrayRank())
                return false;
            var sourceElement = source.GetElementType();
            var destinationElement = destination.GetElementType();
            return (source == sourceElement.MakeArrayType()) == (destination == destinationElement.MakeArrayType()) &&
                   SameConstructedSignatureType(sourceElement, destinationElement, constructedSourceOwner);
        }
        if (!source.IsGenericType || !destination.IsGenericType || source.GetGenericTypeDefinition() != destination.GetGenericTypeDefinition())
            return false;
        var sourceArguments = source.GetGenericArguments();
        var destinationArguments = destination.GetGenericArguments();
        if (sourceArguments.Length != destinationArguments.Length)
            return false;
        for (var index = 0; index < sourceArguments.Length; index++)
        {
            if (!SameConstructedSignatureType(sourceArguments[index], destinationArguments[index], constructedSourceOwner))
                return false;
        }
        return true;
    }

    private static bool TryMatchMemberDefinition(MemberInfo left, MemberInfo right, out bool matches)
    {
        matches = false;
        if (left == null || right == null)
            return false;
        try
        {
            matches = left.Module == right.Module && left.MetadataToken == right.MetadataToken;
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        catch (NotSupportedException)
        {
            return false;
        }
    }

    private static void MapByName(string[] sourceNames, string[] destinationNames, string[] mappedNames)
    {
        for (var index = 0; index < sourceNames.Length; index++)
        {
            if (FindPosition(sourceNames[index], destinationNames) >= 0)
                mappedNames[index] = sourceNames[index];
        }
    }

    private static void MapByPosition(string[] destinationNames, string[] mappedNames)
    {
        for (var index = 0; index < mappedNames.Length && index < destinationNames.Length; index++)
            mappedNames[index] = destinationNames[index];
    }

    private sealed class TypeParameterMapping
    {
        public TypeParameterMapping(string[] sourceNames, string[] destinationNames, string[] mappedDestinationNames,
            bool isKnown, bool hasAmbiguousBinding, TypeParameterMapping owner)
        {
            SourceNames = sourceNames;
            DestinationNames = destinationNames;
            MappedDestinationNames = mappedDestinationNames;
            IsKnown = isKnown;
            HasAmbiguousBinding = hasAmbiguousBinding;
            Owner = owner;
        }

        public string[] SourceNames { get; }
        public string[] DestinationNames { get; }
        public string[] MappedDestinationNames { get; }
        public bool IsKnown { get; }
        public bool HasAmbiguousBinding { get; }
        public TypeParameterMapping Owner { get; }
    }

    private static string GetElementKey(XElement element)
    {
        var name = element.Name.LocalName;
        if (name == "response")
            return name + ":" + ((string)element.Attribute("code") ?? string.Empty);
        if (name == "exception" || name == "see" || name == "seealso")
            return name + ":" + ((string)element.Attribute("cref") ?? (string)element.Attribute("href") ?? string.Empty);
        return name;
    }

    private static bool HasLocalByPosition(XElement member, string elementName, string[] parameterNames, int position, XName qualifiedName)
    {
        if (position < 0)
            return false;

        var localElements = member.Elements().Where(element => element.Name.LocalName == elementName &&
            (qualifiedName == null || element.Name == qualifiedName)).ToArray();
        foreach (var element in localElements)
        {
            if (FindPosition((string)element.Attribute("name"), parameterNames) == position)
                return true;
        }

        return false;
    }

    private static bool HasLocalByName(XElement member, string elementName, string parameterName, XName qualifiedName)
    {
        if (string.IsNullOrEmpty(parameterName))
            return false;

        return member.Elements().Any(element => element.Name.LocalName == elementName &&
            (qualifiedName == null || element.Name == qualifiedName) &&
            string.Equals((string)element.Attribute("name"), parameterName, StringComparison.Ordinal));
    }

    private static bool HasUsableNames(string[] parameterNames)
    {
        return parameterNames.Length > 0 && parameterNames.All(name => !string.IsNullOrEmpty(name));
    }

    private static int FindPosition(string name, string[] parameterNames)
    {
        if (!string.IsNullOrEmpty(name))
        {
            for (var index = 0; index < parameterNames.Length; index++)
            {
                if (string.Equals(parameterNames[index], name, StringComparison.Ordinal))
                    return index;
            }
        }

        return -1;
    }

    private static string[] GetParameters(MemberInfo member)
    {
        var parameters = member is MethodBase method ? method.GetParameters() :
            member is PropertyInfo property ? property.GetIndexParameters() : Array.Empty<ParameterInfo>();
        return parameters.Select(parameter => parameter.Name ?? string.Empty).ToArray();
    }

    private static string[] GetTypeParameters(MemberInfo member)
    {
        if (member is MethodInfo method)
            return method.IsGenericMethod ? method.GetGenericArguments().Select(argument => argument.Name).ToArray() : Array.Empty<string>();
        if (member is Type type)
            return type.IsGenericType ? type.GetGenericArguments().Select(argument => argument.Name).ToArray() : Array.Empty<string>();
        return Array.Empty<string>();
    }

    private static InvalidOperationException Diagnostic(XmlCommentMember member, XElement element, string message)
    {
        return XmlCommentsDocumentBuilder.CreateDiagnostic(member.Path, element, $"{message} Member '{member.Name}'.");
    }

    private static string AliasKind(string name) => name.StartsWith("M:", StringComparison.Ordinal) ? "method" : "property or indexer";

    private sealed class XmlCommentMemberIndex
    {
        private readonly Dictionary<string, MemberInfo> _byName = new Dictionary<string, MemberInfo>(StringComparer.Ordinal);
        private readonly HashSet<string> _ambiguousAliases = new HashSet<string>(StringComparer.Ordinal);

        public XmlCommentMemberIndex(IEnumerable<Assembly> assemblies)
        {
            var legacyAliases = new Dictionary<string, List<MemberInfo>>(StringComparer.Ordinal);
            var overloadedAliases = new HashSet<string>(StringComparer.Ordinal);
            // 同一程序集可被重复配置，不能将同一个旧别名计为多个候选。
            foreach (var assembly in assemblies.Distinct())
            {
                foreach (var type in GetLoadableTypes(assembly))
                {
                    Add(XmlCommentsNodeNameHelper.GetMemberNameForType(type), type);
                    var members = type.GetMembers(DeclaredMembers);
                    foreach (var member in members)
                    {
                        if (member is MethodInfo method)
                        {
                            var canonicalName = GetMethodName(method);
                            Add(canonicalName, method);
                            var legacyName = XmlCommentsNodeNameHelper.GetMemberNameForMethod(method);
                            if (!string.Equals(canonicalName, legacyName, StringComparison.Ordinal))
                                AddLegacyAlias(legacyAliases, legacyName, method);
                        }
                        else if (member is PropertyInfo property)
                        {
                            var canonicalName = GetPropertyName(property);
                            Add(canonicalName, property);
                            // 旧名称可能与其他成员的编译器标识相同，必须推迟登记。
                            if (property.GetIndexParameters().Length == 0)
                            {
                                var legacyName = XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(property);
                                if (!string.Equals(canonicalName, legacyName, StringComparison.Ordinal))
                                    AddLegacyAlias(legacyAliases, legacyName, property);
                            }
                        }
                        else if (member is FieldInfo)
                            Add(XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(member), member);
                    }

                    // 无参数的旧索引器名称只在声明类型内没有重载时可安全使用。
                    foreach (var group in members.OfType<PropertyInfo>().GroupBy(
                        property => XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(property), StringComparer.Ordinal))
                    {
                        var properties = group.ToArray();
                        if (properties.Length == 1 && properties[0].GetIndexParameters().Length > 0)
                            AddLegacyAlias(legacyAliases, group.Key, properties[0]);
                        else if (properties.Length > 1 && properties.All(property => property.GetIndexParameters().Length > 0))
                            overloadedAliases.Add(group.Key);
                    }
                }
            }

            // 所有编译器标识优先于旧别名及旧别名的歧义标记。
            foreach (var name in overloadedAliases)
            {
                if (!_byName.ContainsKey(name))
                    _ambiguousAliases.Add(name);
            }
            foreach (var alias in legacyAliases)
            {
                if (_byName.ContainsKey(alias.Key))
                    continue;
                if (alias.Value.Count != 1 || _ambiguousAliases.Contains(alias.Key))
                    _ambiguousAliases.Add(alias.Key);
                else
                    Add(alias.Key, alias.Value[0]);
            }
        }

        private static void AddLegacyAlias(IDictionary<string, List<MemberInfo>> aliases, string name, MemberInfo member)
        {
            if (!aliases.TryGetValue(name, out var members))
                aliases.Add(name, members = new List<MemberInfo>());
            members.Add(member);
        }

        public bool TryGet(string name, out MemberInfo member) => _byName.TryGetValue(name, out member);

        public MemberInfo GetMemberOrNull(string name) => _byName.TryGetValue(name, out var member) ? member : null;

        public bool IsAmbiguousAlias(string name) => _ambiguousAliases.Contains(name);

        public string GetCanonicalMemberName(string name)
        {
            return _byName.TryGetValue(name, out var member) ? GetMemberName(member) ?? name : name;
        }

        public static bool RequiresUniqueInterfaceSource(MemberInfo member)
        {
            var declaringType = member.DeclaringType;
            return declaringType != null && declaringType.IsInterface && (member is MethodInfo || member is PropertyInfo) &&
                declaringType.GetInterfaces().Where(type => type.IsGenericType)
                    .GroupBy(type => type.GetGenericTypeDefinition()).Any(bindings => bindings.Skip(1).Any());
        }

        public IEnumerable<string> GetDocumentNames(MemberInfo inherited)
        {
            var name = GetMemberName(inherited);
            if (!string.IsNullOrEmpty(name))
                yield return name;

            var definition = NormalizeToDocumentationDefinition(inherited);
            if (definition is PropertyInfo || definition is MethodInfo)
            {
                var legacyName = definition is MethodInfo method ? XmlCommentsNodeNameHelper.GetMemberNameForMethod(method) :
                    XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(definition);
                if (!string.Equals(name, legacyName, StringComparison.Ordinal) &&
                    _byName.TryGetValue(legacyName, out var indexed) &&
                    TryMatchMemberDefinition(definition, indexed, out var sameDefinition) && sameDefinition)
                    yield return legacyName;
            }
        }

        private void Add(string name, MemberInfo member)
        {
            if (!string.IsNullOrEmpty(name) && !_byName.ContainsKey(name))
                _byName.Add(name, member);
        }

        private static IEnumerable<Type> GetLoadableTypes(Assembly assembly)
        {
            try
            {
                return assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException exception)
            {
                return exception.Types.Where(type => type != null);
            }
        }

        private static string GetMemberName(MemberInfo member)
        {
            member = NormalizeToDocumentationDefinition(member);
            if (member is Type type)
                return XmlCommentsNodeNameHelper.GetMemberNameForType(type);
            if (member is MethodInfo method)
                return GetMethodName(method);
            if (member is PropertyInfo property)
                return GetPropertyName(property);
            if (member is FieldInfo)
                return XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(member);
            return null;
        }

        private static string GetMethodName(MethodInfo method)
        {
            var owner = XmlCommentsNodeNameHelper.GetMemberNameForType(method.DeclaringType);
            var name = "M:" + owner.Substring(2) + "." + EncodeMemberName(method.Name);
            if (method.IsGenericMethod)
                name += "``" + method.GetGenericArguments().Length;
            name = WithParameters(name, method.GetParameters());
            if (name != null && (method.Name == "op_Implicit" || method.Name == "op_Explicit" || method.Name == "op_CheckedExplicit"))
                return GetXmlParameterTypeName(method.ReturnType) is string result ? name + "~" + result : null;
            return name;
        }

        private static string GetPropertyName(PropertyInfo property)
        {
            var name = XmlCommentsNodeNameHelper.GetMemberNameForFieldOrProperty(property);
            if (property.Name.IndexOf('.') >= 0)
                name = name.Substring(0, name.Length - property.Name.Length) + EncodeMemberName(property.Name);
            return WithParameters(name, property.GetIndexParameters());
        }

        // 显式接口限定名使用 # 和大括号，参数列表仍按类型签名编码。
        private static string EncodeMemberName(string name)
        {
            var aliasEnd = name.IndexOf("::", StringComparison.Ordinal);
            var genericStart = name.IndexOf('<');
            if (aliasEnd > 0 && aliasEnd < name.IndexOf('.') && (genericStart < 0 || aliasEnd < genericStart))
                name = name.Substring(aliasEnd + 2);
            return name.Replace('.', '#').Replace('<', '{').Replace('>', '}');
        }

        private static string WithParameters(string name, ParameterInfo[] parameters)
        {
            if (parameters.Length == 0)
                return name;

            var parameterNames = parameters.Select(parameter => GetXmlParameterTypeName(parameter.ParameterType)).ToArray();
            return parameterNames.Any(parameter => parameter == null) ? null :
                name + "(" + string.Join(",", parameterNames) + ")";
        }

        private static string GetXmlParameterTypeName(Type type)
        {
            if (type.IsByRef || type.IsPointer)
            {
                var element = GetXmlParameterTypeName(type.GetElementType());
                return element == null ? null : element + (type.IsByRef ? "@" : "*");
            }
            if (type.IsArray)
            {
                var elementType = type.GetElementType();
                var element = GetXmlParameterTypeName(elementType);
                if (element == null)
                    return null;
                var rank = type.GetArrayRank();
                return element + (rank == 1 && type == elementType.MakeArrayType()
                    ? "[]" : "[" + string.Join(",", Enumerable.Repeat("0:", rank)) + "]");
            }
            if (type.IsGenericParameter)
                return (type.DeclaringMethod == null ? "`" : "``") + type.GenericParameterPosition;

            var layers = new Stack<Type>();
            for (var current = type; current != null; current = current.DeclaringType)
                layers.Push(current);
            var arguments = type.IsGenericType ? type.GetGenericArguments() : Type.EmptyTypes;
            var argumentIndex = 0;
            var result = new StringBuilder();
            while (layers.Count > 0)
            {
                var layer = layers.Pop();
                if (result.Length == 0)
                {
                    if (!string.IsNullOrEmpty(layer.Namespace))
                        result.Append(layer.Namespace).Append('.');
                }
                else
                    result.Append('.');

                var tick = layer.Name.IndexOf('`');
                var arity = 0;
                if (tick >= 0 && (!int.TryParse(layer.Name.Substring(tick + 1), out arity) || arity <= 0))
                    return null;
                result.Append(tick < 0 ? layer.Name : layer.Name.Substring(0, tick));
                if (arity == 0)
                    continue;
                if (argumentIndex + arity > arguments.Length)
                    return null;
                var formatted = new string[arity];
                for (var index = 0; index < arity; index++)
                {
                    formatted[index] = GetXmlParameterTypeName(arguments[argumentIndex++]);
                    if (formatted[index] == null)
                        return null;
                }
                result.Append('{').Append(string.Join(",", formatted)).Append('}');
            }
            return argumentIndex == arguments.Length ? result.ToString() : null;
        }

        private static MemberInfo NormalizeToDocumentationDefinition(MemberInfo member)
        {
            if (member is Type type)
                return type.IsGenericType && !type.IsGenericTypeDefinition ? type.GetGenericTypeDefinition() : type;

            if (member is MethodInfo method && method.IsGenericMethod && !method.IsGenericMethodDefinition)
                member = method.GetGenericMethodDefinition();

            var declaringType = member.DeclaringType;
            if (declaringType == null || !declaringType.IsGenericType || declaringType.IsGenericTypeDefinition)
                return member;

            var genericDefinition = declaringType.GetGenericTypeDefinition();
            IEnumerable<MemberInfo> candidates;
            if (member is MethodInfo)
                candidates = genericDefinition.GetMethods(DeclaredMembers);
            else if (member is PropertyInfo)
                candidates = genericDefinition.GetProperties(DeclaredMembers);
            else if (member is FieldInfo)
                candidates = genericDefinition.GetFields(DeclaredMembers);
            else if (member is EventInfo)
                candidates = genericDefinition.GetEvents(DeclaredMembers);
            else
                return member;

            try
            {
                return candidates.FirstOrDefault(candidate => candidate.MetadataToken == member.MetadataToken &&
                    candidate.Module == member.Module) ?? member;
            }
            catch (InvalidOperationException)
            {
                return member;
            }
        }

        public static IEnumerable<MemberInfo> GetInheritedMembers(MemberInfo member)
        {
            if (member is Type type)
            {
                if (type.BaseType != null)
                    yield return type.BaseType;
                foreach (var interfaceType in type.GetInterfaces().OrderBy(candidate => candidate.FullName, StringComparer.Ordinal))
                    yield return interfaceType;
                yield break;
            }

            var declaringType = member.DeclaringType;
            if (declaringType == null)
                yield break;

            for (var baseType = declaringType.BaseType; baseType != null; baseType = baseType.BaseType)
            {
                foreach (var inherited in FindMatchingMembers(baseType, member))
                    yield return inherited;
            }

            foreach (var inherited in FindInterfaceMembers(declaringType, member))
                yield return inherited;
        }

        private static IEnumerable<MemberInfo> FindMatchingMembers(Type type, MemberInfo member)
        {
            if (member is MethodInfo method)
                return type.GetMethods(DeclaredMembers).Where(candidate => SameMethodSignature(method, candidate));
            if (member is PropertyInfo property)
                return type.GetProperties(DeclaredMembers).Where(candidate => SamePropertySignature(property, candidate));
            if (member is EventInfo eventInfo)
                return type.GetEvents(DeclaredMembers).Where(candidate => string.Equals(candidate.Name, eventInfo.Name, StringComparison.Ordinal));
            return Enumerable.Empty<MemberInfo>();
        }

        private static IEnumerable<MemberInfo> FindInterfaceMembers(Type declaringType, MemberInfo member)
        {
            if (XmlInterfaceDispatch.IsExplicit(member))
            {
                var slot = XmlInterfaceDispatch.GetDeclaration(member);
                if (slot != null)
                    yield return slot;
                yield break;
            }

            var interfaces = declaringType.GetInterfaces().OrderBy(type => type.FullName, StringComparer.Ordinal);
            var strictInterfaceMatching = RequiresUniqueInterfaceSource(member);
            foreach (var interfaceType in interfaces)
            {
                if (declaringType.IsInterface)
                {
                    foreach (var inherited in FindMatchingMembers(interfaceType, member))
                    {
                        if (!strictInterfaceMatching ||
                            inherited is MethodInfo sourceMethod && member is MethodInfo destinationMethod && SameRedeclaredMethodSignature(sourceMethod, destinationMethod) ||
                            inherited is PropertyInfo sourceProperty && member is PropertyInfo destinationProperty && SameRedeclaredPropertySignature(sourceProperty, destinationProperty))
                            yield return inherited;
                    }
                    continue;
                }

                InterfaceMapping map;
                try
                {
                    map = declaringType.GetInterfaceMap(interfaceType);
                }
                catch (ArgumentException)
                {
                    continue;
                }
                catch (NotSupportedException)
                {
                    continue;
                }

                for (var index = 0; index < map.TargetMethods.Length; index++)
                {
                    var target = map.TargetMethods[index];
                    if (!MatchesImplementation(member, target))
                        continue;

                    var interfaceMethod = map.InterfaceMethods[index];
                    if (interfaceMethod == null)
                        continue;
                    if (member is MethodInfo)
                        yield return interfaceMethod;
                    else if (member is PropertyInfo)
                    {
                        var property = interfaceType.GetProperties().FirstOrDefault(candidate =>
                            candidate.GetMethod == interfaceMethod || candidate.SetMethod == interfaceMethod);
                        if (property != null)
                            yield return property;
                    }
                    else if (member is EventInfo)
                    {
                        var eventInfo = interfaceType.GetEvents().FirstOrDefault(candidate =>
                            candidate.AddMethod == interfaceMethod || candidate.RemoveMethod == interfaceMethod);
                        if (eventInfo != null)
                            yield return eventInfo;
                    }
                }
            }
        }

        public static bool MatchesImplementation(MemberInfo member, MethodInfo target)
        {
            if (target == null)
                return false;
            if (member is MethodInfo method)
                return method.Equals(target) || method.GetBaseDefinition().Equals(target.GetBaseDefinition());
            if (member is PropertyInfo property)
                return property.GetMethod?.Equals(target) == true || property.SetMethod?.Equals(target) == true;
            if (member is EventInfo eventInfo)
                return eventInfo.AddMethod?.Equals(target) == true || eventInfo.RemoveMethod?.Equals(target) == true;
            return false;
        }

        private static bool SameMethodSignature(MethodInfo left, MethodInfo right)
        {
            if (!string.Equals(left.Name, right.Name, StringComparison.Ordinal) ||
                left.GetGenericArguments().Length != right.GetGenericArguments().Length)
                return false;

            var leftParameters = left.GetParameters();
            var rightParameters = right.GetParameters();
            if (leftParameters.Length != rightParameters.Length)
                return false;

            for (var index = 0; index < leftParameters.Length; index++)
            {
                if (!SameParameterType(leftParameters[index].ParameterType, rightParameters[index].ParameterType))
                    return false;
            }

            return true;
        }

        private static bool SamePropertySignature(PropertyInfo left, PropertyInfo right)
        {
            if (!string.Equals(left.Name, right.Name, StringComparison.Ordinal) ||
                !SameParameterType(left.PropertyType, right.PropertyType))
                return false;

            var leftParameters = left.GetIndexParameters();
            var rightParameters = right.GetIndexParameters();
            if (leftParameters.Length != rightParameters.Length)
                return false;
            for (var index = 0; index < leftParameters.Length; index++)
            {
                if (!SameParameterType(leftParameters[index].ParameterType, rightParameters[index].ParameterType))
                    return false;
            }

            return true;
        }

        private static bool SameParameterType(Type left, Type right)
        {
            if (left == right)
                return true;
            if (left.IsByRef || right.IsByRef)
                return left.IsByRef && right.IsByRef && SameParameterType(left.GetElementType(), right.GetElementType());
            if (left.IsPointer || right.IsPointer)
                return left.IsPointer && right.IsPointer && SameParameterType(left.GetElementType(), right.GetElementType());
            if (left.IsArray || right.IsArray)
                return left.IsArray && right.IsArray && left.GetArrayRank() == right.GetArrayRank() &&
                       SameParameterType(left.GetElementType(), right.GetElementType());
            if (left.IsGenericParameter || right.IsGenericParameter)
                return left.IsGenericParameter && right.IsGenericParameter &&
                       left.GenericParameterPosition == right.GenericParameterPosition &&
                       (left.DeclaringMethod == null) == (right.DeclaringMethod == null);
            if (!left.IsGenericType || !right.IsGenericType || left.GetGenericTypeDefinition() != right.GetGenericTypeDefinition())
                return false;
            var leftArguments = left.GetGenericArguments();
            var rightArguments = right.GetGenericArguments();
            if (leftArguments.Length != rightArguments.Length)
                return false;
            for (var index = 0; index < leftArguments.Length; index++)
            {
                if (!SameParameterType(leftArguments[index], rightArguments[index]))
                    return false;
            }
            return true;
        }
    }
}
