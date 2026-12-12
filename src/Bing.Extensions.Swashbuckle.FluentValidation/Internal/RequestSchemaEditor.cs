using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.OpenApi.Models;

namespace Bing.Swashbuckle.FluentValidation.Internal;

// 按实际写入路径复制容器和引用目标，不经序列化往返，不修改原组件/扩展值。
internal sealed class RequestSchemaEditor
{
    private readonly OpenApiDocument _document;
    private readonly string _identity;
    private readonly IDictionary<string, string> _names;
    private readonly HashSet<OpenApiSchema> _owned = new();
    private readonly Dictionary<string, string> _variants = new(StringComparer.Ordinal);
    internal RequestSchemaEditor(OpenApiDocument document, string identity, IDictionary<string, string> names)
    { _document = document; _identity = identity; _names = names; }

    internal OpenApiSchema Read(OpenApiSchema schema)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        while (schema?.Reference != null)
        {
            if (!string.IsNullOrEmpty(schema.Reference.ExternalResource) || !seen.Add(schema.Reference.Id) ||
                !_document.Components.Schemas.TryGetValue(schema.Reference.Id, out schema))
                throw new InvalidOperationException($"Cannot resolve request schema reference for '{_identity}'.");
        }
        return schema;
    }

    internal SchemaSlot Property(SchemaSlot slot, string name, string path)
    {
        var schema = Read(slot.Get());
        if (schema == null) return null;
        if (schema.Properties.ContainsKey(name))
        {
            var parent = Edit(slot, path);
            return new SchemaSlot(() => parent.Properties[name], value => parent.Properties[name] = value, parent, name);
        }
        var matches = schema.AllOf.Select((child, index) => new { child, index })
            .Where(x => ContainsProperty(x.child, name, new HashSet<OpenApiSchema>())).ToArray();
        if (matches.Length > 1) throw new InvalidOperationException($"Ambiguous allOf property '{name}' for '{_identity}'.");
        if (matches.Length == 0) return null;
        var owner = Edit(slot, path);
        var index = matches[0].index;
        return Property(new SchemaSlot(() => owner.AllOf[index], value => owner.AllOf[index] = value), name, path + ".allOf" + index);
    }

    internal string BindingPropertyName(SchemaSlot slot, string name)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var seen = new HashSet<OpenApiSchema>();
        void Visit(OpenApiSchema schema)
        {
            schema = Read(schema);
            if (schema == null || !seen.Add(schema)) return;
            foreach (var key in schema.Properties.Keys)
                if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase)) names.Add(key);
            foreach (var parent in schema.AllOf) Visit(parent);
        }
        Visit(slot.Get());
        return names.Count == 1 ? names.Single() : null;
    }

    private bool ContainsProperty(OpenApiSchema schema, string name, ISet<OpenApiSchema> seen)
    {
        schema = Read(schema);
        return schema != null && seen.Add(schema) && (schema.Properties.ContainsKey(name) || schema.AllOf.Any(x => ContainsProperty(x, name, seen)));
    }

    internal SchemaSlot Items(SchemaSlot slot, string path)
    {
        if (Read(slot.Get())?.Type != "array" || Read(slot.Get()).Items == null) return null;
        var owner = Edit(slot, path);
        return new SchemaSlot(() => owner.Items, value => owner.Items = value);
    }

    internal OpenApiSchema Edit(SchemaSlot slot, string path)
    {
        var schema = slot.Get();
        if (schema == null) throw new InvalidOperationException($"Missing request schema for '{_identity}'.");
        if (schema.Reference != null)
        {
            var sourceId = schema.Reference.Id;
            // 已经由本编辑器为此位置建立的引用可以直接修改。
            if (_owned.Contains(Read(schema))) return Read(schema);
            var key = path + "|" + sourceId;
            if (!_variants.TryGetValue(key, out var id))
            {
                var identity = _identity + "|" + path + "|" + sourceId;
                id = sourceId + "__Fv_" + Regex.Replace(_identity + "_" + path, "[^a-zA-Z0-9._-]", "_");
                if (_document.Components.Schemas.ContainsKey(id) || _names.ContainsKey(id))
                    throw new InvalidOperationException($"FluentValidation request schema name collision: '{id}' ({identity}). Set distinct operation IDs or schema IDs.");
                var copy = Copy(Read(schema));
                _document.Components.Schemas.Add(id, copy);
                _names.Add(id, identity);
                _owned.Add(copy);
                _variants.Add(key, id);
            }
            var wrapper = Copy(schema);
            wrapper.Reference = new OpenApiReference { Type = ReferenceType.Schema, Id = id };
            slot.Set(wrapper);
            return _document.Components.Schemas[id];
        }
        if (_owned.Contains(schema)) return schema;
        var clone = Copy(schema);
        _owned.Add(clone);
        slot.Set(clone);
        return clone;
    }

    internal static OpenApiSchema Copy(OpenApiSchema source)
    {
        var copy = new OpenApiSchema();
        // 复制 OpenAPI 1.6 的公开字段，数值/自定义扩展保持原始对象；只修改下方独立容器。
        foreach (var property in typeof(OpenApiSchema).GetProperties(BindingFlags.Instance | BindingFlags.Public))
            if (property.CanRead && property.CanWrite && property.GetIndexParameters().Length == 0)
                property.SetValue(copy, property.GetValue(source));
        copy.Properties = source.Properties == null ? new Dictionary<string, OpenApiSchema>() : new Dictionary<string, OpenApiSchema>(source.Properties, StringComparer.Ordinal);
        copy.Required = source.Required == null ? new HashSet<string>() : new HashSet<string>(source.Required, StringComparer.Ordinal);
        copy.AllOf = source.AllOf?.ToList() ?? new List<OpenApiSchema>();
        copy.AnyOf = source.AnyOf?.ToList() ?? new List<OpenApiSchema>();
        copy.OneOf = source.OneOf?.ToList() ?? new List<OpenApiSchema>();
        copy.Enum = source.Enum?.ToList();
        copy.Extensions = source.Extensions == null ? null : new Dictionary<string, Microsoft.OpenApi.Interfaces.IOpenApiExtension>(source.Extensions);
        return copy;
    }

    internal void Apply(SchemaSlot slot, string path, RuleConstraint rule, bool inferRequired, bool allowComposition)
    {
        var schema = Edit(slot, path);
        if (rule.NotNull)
        {
            schema.Nullable = false;
            if (inferRequired && slot.Parent != null) slot.Parent.Required.Add(slot.Name);
        }
        if (rule.MinLength.HasValue || rule.MaxLength.HasValue || rule.Pattern != null || rule.Format != null)
        {
            if (schema.Type != "string" || schema.Format == "binary") throw new InvalidOperationException($"String validation does not match the serialized schema at '{_identity}:{path}'.");
            schema.MinLength = Max(schema.MinLength, rule.MinLength);
            schema.MaxLength = Min(schema.MaxLength, rule.MaxLength);
            if (rule.Pattern != null && schema.Pattern != rule.Pattern)
            {
                if (schema.Pattern == null) schema.Pattern = rule.Pattern;
                else if (allowComposition) schema.AllOf.Add(new OpenApiSchema { Type = "string", Pattern = rule.Pattern });
                else throw new InvalidOperationException($"Multiple patterns on parameter '{_identity}:{path}' require an explicit schema definition.");
            }
            if (rule.Format != null)
            {
                if (schema.Format != null && schema.Format != rule.Format) throw new InvalidOperationException($"Conflicting format at '{_identity}:{path}'.");
                schema.Format = rule.Format;
            }
        }
        if (rule.MinItems.HasValue)
        {
            if (schema.Type != "array") throw new InvalidOperationException($"Collection validation does not match the serialized schema at '{_identity}:{path}'.");
            schema.MinItems = Max(schema.MinItems, rule.MinItems);
        }
        if (rule.Minimum.HasValue || rule.Maximum.HasValue)
        {
            if (schema.Type != "number" && schema.Type != "integer") throw new InvalidOperationException($"Numeric validation does not match the serialized schema at '{_identity}:{path}'.");
            if (rule.Minimum.HasValue && (!schema.Minimum.HasValue || rule.Minimum > schema.Minimum))
            { schema.Minimum = rule.Minimum; schema.ExclusiveMinimum = rule.ExclusiveMinimum; }
            else if (rule.Minimum.HasValue && rule.Minimum == schema.Minimum && rule.ExclusiveMinimum) schema.ExclusiveMinimum = true;
            if (rule.Maximum.HasValue && (!schema.Maximum.HasValue || rule.Maximum < schema.Maximum))
            { schema.Maximum = rule.Maximum; schema.ExclusiveMaximum = rule.ExclusiveMaximum; }
            else if (rule.Maximum.HasValue && rule.Maximum == schema.Maximum && rule.ExclusiveMaximum) schema.ExclusiveMaximum = true;
        }
        if (rule.Description != null && !(schema.Description ?? "").Contains(rule.Description))
            schema.Description = string.IsNullOrEmpty(schema.Description) ? rule.Description : schema.Description + "\n" + rule.Description;
        ValidateIntersection(schema, path);
    }

    private void ValidateIntersection(OpenApiSchema schema, string path)
    {
        var constraints = new List<OpenApiSchema>();
        var seen = new HashSet<OpenApiSchema>();
        void Visit(OpenApiSchema value)
        {
            value = Read(value);
            if (value == null || !seen.Add(value)) return;
            constraints.Add(value);
            foreach (var part in value.AllOf) Visit(part);
        }
        Visit(schema);
        var minimum = constraints.Max(x => x.Minimum);
        var maximum = constraints.Min(x => x.Maximum);
        var exclusiveMinimum = minimum.HasValue && constraints.Any(x => x.Minimum == minimum && x.ExclusiveMinimum == true);
        var exclusiveMaximum = maximum.HasValue && constraints.Any(x => x.Maximum == maximum && x.ExclusiveMaximum == true);
        if (constraints.Max(x => x.MinLength) > constraints.Min(x => x.MaxLength) ||
            constraints.Max(x => x.MinItems) > constraints.Min(x => x.MaxItems) || minimum > maximum ||
            (minimum.HasValue && minimum == maximum && (exclusiveMinimum || exclusiveMaximum)))
            throw new InvalidOperationException($"Unsatisfiable FluentValidation / existing schema intersection at '{_identity}:{path}'.");
        if (schema.Type == "integer" && minimum.HasValue && maximum.HasValue)
        {
            var lower = decimal.Ceiling(minimum.Value);
            var upper = decimal.Floor(maximum.Value);
            // 边界相等且排他已在上方拒绝，因此这里的加减不会越过 decimal 范围。
            if (exclusiveMinimum && lower == minimum) lower += 1;
            if (exclusiveMaximum && upper == maximum) upper -= 1;
            if (lower > upper) throw new InvalidOperationException($"Unsatisfiable integer interval at '{_identity}:{path}'.");
        }
    }
    private static int? Min(int? a, int? b) => a == null ? b : b == null ? a : Math.Min(a.Value, b.Value);
    private static int? Max(int? a, int? b) => a == null ? b : b == null ? a : Math.Max(a.Value, b.Value);
}

internal sealed class SchemaSlot
{
    internal SchemaSlot(Func<OpenApiSchema> get, Action<OpenApiSchema> set, OpenApiSchema parent = null, string name = null)
    { Get = get; Set = set; Parent = parent; Name = name; }
    internal Func<OpenApiSchema> Get { get; }
    internal Action<OpenApiSchema> Set { get; }
    internal OpenApiSchema Parent { get; }
    internal string Name { get; }
}
