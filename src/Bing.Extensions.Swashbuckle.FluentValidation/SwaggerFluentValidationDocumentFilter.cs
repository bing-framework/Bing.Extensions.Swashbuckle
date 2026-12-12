using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Bing.Swashbuckle.FluentValidation.Internal;
using FluentValidation;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Bing.Swashbuckle.FluentValidation;

/// <summary>将显式选择的静态验证规则应用于独立的请求 Schema。</summary>
public sealed class SwaggerFluentValidationDocumentFilter : IDocumentFilter
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly SwaggerFluentValidationOptions _options;
    private readonly ILogger<SwaggerFluentValidationDocumentFilter> _logger;

    /// <summary>创建应用级配置的文档过滤器；每次生成单独解析验证器作用域。</summary>
    public SwaggerFluentValidationDocumentFilter(IServiceScopeFactory scopeFactory, SwaggerFluentValidationOptions options,
        ILogger<SwaggerFluentValidationDocumentFilter> logger)
    { _scopeFactory = scopeFactory; _options = options.Snapshot(); _logger = logger; }

    /// <inheritdoc />
    public void Apply(OpenApiDocument swaggerDoc, DocumentFilterContext context)
    {
        var operations = swaggerDoc.Paths.SelectMany(path => path.Value.Operations.Select(pair => new OperationEntry
        { Path = path.Key, Method = pair.Key, Operation = pair.Value })).ToArray();
        // 在任何可能失败的解析前移除标记，对外文档从不包含内部元数据。
        foreach (var item in operations)
        {
            if (item.Operation.Extensions.TryGetValue(ValidationOperationMarker.Key, out var marker))
            {
                item.Operation.Extensions.Remove(ValidationOperationMarker.Key);
                item.Api = (marker as ValidationOperationMarker)?.Api
                    ?? throw new InvalidOperationException("Invalid FluentValidation operation marker.");
            }
        }
        var scope = _scopeFactory.CreateScope();
        try
        {
            var generation = new Generation(swaggerDoc, scope.ServiceProvider, _options, _logger);
            foreach (var operation in operations.Where(x => x.Api != null)) generation.Apply(operation);
        }
        finally
        {
            try { scope.Dispose(); }
            catch (InvalidOperationException error)
            { throw new InvalidOperationException("[SCOPE_DISPOSAL] FluentValidation documentation dependencies must support synchronous IDisposable. Use synchronously disposable metadata dependencies.", error); }
        }
    }

    private sealed class OperationEntry
    {
        internal string Path;
        internal OperationType Method;
        internal OpenApiOperation Operation;
        internal ApiDescription Api;
        internal string Display => Method.ToString().ToUpperInvariant() + " " + Path;
    }

    private sealed class RequestRoot
    {
        internal Type Type;
        internal string Name;
        internal ApiParameterDescription[] Parameters;
        internal bool Body => Parameters.Any(x => x.Source == BindingSource.Body);
        internal bool StructuredForm => Parameters.Any(x => (x.Source == BindingSource.Form || x.Source == BindingSource.FormFile) && x.Type == Type && x.ModelMetadata?.ContainerType == null);
    }

    private sealed class ProjectedRule
    {
        internal string Path;
        internal Type Validator;
        internal RuleConstraint Constraint;
        internal bool InferRequired;
    }

    private sealed class Generation
    {
        private readonly OpenApiDocument _document;
        private readonly IServiceProvider _services;
        private readonly SwaggerFluentValidationOptions _options;
        private readonly ILogger _logger;
        private readonly ISerializerDataContractResolver _resolver;
        private readonly IModelMetadataProvider _metadata;
        private readonly ValidatorRegistrationCatalog _registrations;
        private readonly Dictionary<(Type, Type), IValidator> _validators = new();
        private readonly Dictionary<string, string> _names = new(StringComparer.Ordinal);
        private readonly HashSet<string> _diagnostics = new(StringComparer.Ordinal);

        internal Generation(OpenApiDocument document, IServiceProvider services, SwaggerFluentValidationOptions options, ILogger logger)
        {
            _document = document; _services = services; _options = options; _logger = logger;
            _resolver = services.GetRequiredService<ISerializerDataContractResolver>();
            _metadata = services.GetService<IModelMetadataProvider>();
            _registrations = services.GetService<ValidatorRegistrationCatalog>();
        }

        internal void Apply(OperationEntry operation)
        {
            foreach (var root in GetRoots(operation.Api))
            {
                var selection = _options.SelectOperation?.Invoke(new SwaggerValidationContext(operation.Api, operation.Operation.OperationId, root.Type, root.Name));
                if (selection == null) _options.Models.TryGetValue(root.Type, out selection);
                if (selection == null || selection.Validators.Count == 0) continue;
                var rules = ReadRules(operation, root.Type, selection, "", new HashSet<(Type, Type)>()).ToArray();
                if (rules.Length == 0) continue;
                var identity = (operation.Operation.OperationId ?? operation.Display) + "_" + root.Name;
                if (root.Body || root.StructuredForm)
                {
                    if (operation.Operation.RequestBody?.Content == null)
                    { Report("UNMAPPED_REQUEST", operation, null, "", "Selected body has no generated request content."); continue; }
                    foreach (var media in operation.Operation.RequestBody.Content)
                    {
                        var editor = new RequestSchemaEditor(_document, identity + "_" + media.Key, _names);
                        var slot = new SchemaSlot(() => media.Value.Schema, value => media.Value.Schema = value);
                        foreach (var rule in rules) ApplyBody(operation, root.Type, editor, slot, rule, root.StructuredForm);
                    }
                }
                else ApplyBound(operation, root, identity, rules);
            }
        }

        private IEnumerable<RequestRoot> GetRoots(ApiDescription api)
        {
            var parameters = api.ParameterDescriptions.Where(x => x.Source != null &&
                (x.Source == BindingSource.Body || x.Source == BindingSource.Query || x.Source == BindingSource.Path ||
                 x.Source == BindingSource.Header || x.Source == BindingSource.Form || x.Source == BindingSource.FormFile)).ToArray();
            return parameters.GroupBy(x => (Type: x.ParameterDescriptor?.ParameterType ?? x.ModelMetadata?.ContainerType ?? x.Type,
                    Name: x.ParameterDescriptor?.Name ?? x.Name))
                .Where(x => x.Key.Type != null)
                .Select(group => new RequestRoot { Type = group.Key.Type, Name = group.Key.Name, Parameters = group.ToArray() });
        }

        private IValidator Resolve(Type model, Type validatorType, OperationEntry operation)
        {
            if (_validators.TryGetValue((model, validatorType), out var cached)) return cached;
            var contract = typeof(IValidator<>).MakeGenericType(model);
            if (!contract.IsAssignableFrom(validatorType))
                throw new InvalidOperationException($"[INVALID_VALIDATOR] {operation.Display}: '{validatorType.FullName}' does not validate '{model.FullName}'.");
            if (!typeof(IDisposable).IsAssignableFrom(validatorType) && validatorType.GetInterfaces().Any(x => x.FullName == "System.IAsyncDisposable"))
                throw new InvalidOperationException($"[SCOPE_DISPOSAL] {operation.Display}: '{validatorType.FullName}' must support synchronous IDisposable for metadata generation.");
            try
            {
                var direct = _services.GetService(validatorType) as IValidator;
                if (direct != null) return _validators[(model, validatorType)] = direct;
                if (_registrations?.LastImplementationType(contract) != validatorType)
                    throw new InvalidOperationException($"[VALIDATOR_REGISTRATION] Register '{validatorType.FullName}' as a concrete service. Interface-only resolution requires the last '{contract.FullName}' registration to declare that exact implementation type or instance; earlier registrations and opaque interface factories cannot be selected safely.");
                var selected = _services.GetService(contract) as IValidator;
                if (selected?.GetType() != validatorType)
                    throw new InvalidOperationException($"[VALIDATOR_REGISTRATION] The container returned an unexpected implementation for '{contract.FullName}'. Register '{validatorType.FullName}' as a concrete service.");
                return _validators[(model, validatorType)] = selected;
            }
            catch (Exception error)
            { throw new InvalidOperationException($"[VALIDATOR_RESOLUTION] {operation.Display}: cannot resolve '{validatorType.FullName}' for '{model.FullName}'.", error); }
        }

        private IEnumerable<ProjectedRule> ReadRules(OperationEntry operation, Type model, SwaggerValidationSelection selection,
            string prefix, ISet<(Type, Type)> stack)
        {
            foreach (var validatorType in selection.Validators)
            {
                var key = (model, validatorType);
                if (!stack.Add(key)) throw new InvalidOperationException($"[COMPOSITION_CYCLE] {operation.Display}: {validatorType.FullName} at '{prefix}'.");
                var validator = Resolve(model, validatorType, operation);
                foreach (var ruleSet in selection.RuleSets)
                    if (!validator.CreateDescriptor().Rules.Any(x => x.RuleSets?.Contains(ruleSet, StringComparer.OrdinalIgnoreCase) == true))
                        Report("UNKNOWN_RULESET", operation, validatorType, prefix, "Selected RuleSet was not found: " + ruleSet);
                var relationships = _options.Relationships.Where(x => x.Model == model && x.ParentValidator == validatorType).ToArray();
                var rules = RuleReader.Read(validator, selection.RuleSets, selection.IncludeDefaultRules, _options.UseEmailFormat, (code, message) =>
                {
                    if (code == "CHILD_MAPPING_REQUIRED" && relationships.Any(x => x.Path == message)) return;
                    Report(code, operation, validatorType, prefix + message, code == "NUMERIC_PRECISION"
                        ? "Numeric boundary cannot be represented as an OpenAPI decimal with floating-point roundtrip precision; rule skipped."
                        : "Rule metadata cannot be projected automatically (" + code + ").");
                }, path => _options.PortablePatterns.TryGetValue((model, validatorType, path), out var pattern) ? pattern : null);
                foreach (var rule in rules)
                {
                    yield return new ProjectedRule
                    {
                        Path = prefix + rule.PropertyPath + (rule.IsCollectionElement ? "[]" : ""),
                        Validator = validatorType, Constraint = rule,
                        InferRequired = !rule.IsCollectionElement && _options.InferRequired(model, rule.PropertyPath)
                    };
                }
                foreach (var child in relationships)
                {
                    var declared = validator.CreateDescriptor().Rules.Where(x => child.Path.Length == 0
                        ? x is global::FluentValidation.Internal.IIncludeRule : x.PropertyName == child.Path).ToArray();
                    if (declared.Length > 0 && !declared.Any(x => (x.RuleSets == null || x.RuleSets.Length == 0)
                        ? selection.IncludeDefaultRules : x.RuleSets.Any(name => selection.RuleSets.Contains(name, StringComparer.OrdinalIgnoreCase)))) continue;
                    if (!RuleReader.CanTraverse(validator, child.Path, selection.RuleSets, selection.IncludeDefaultRules, child.ChildValidator))
                    {
                        Report("UNSAFE_COMPOSITION", operation, validatorType, prefix + child.Path, "Explicit relationship has no unambiguous unconditional public rule metadata in the selected RuleSets.");
                        continue;
                    }
                    var childPrefix = prefix + (child.Path.Length == 0 ? "" : child.Path + (child.Collection ? "[]" : "") + ".");
                    // 同模型 Include 和子规则沿用父规则集；真实请求必须使用相同的选择。
                    var childSelection = CreateSelection(child.ChildValidator, selection);
                    foreach (var rule in ReadRules(operation, child.ChildModel, childSelection, childPrefix, stack)) yield return rule;
                }
                stack.Remove(key);
            }
        }

        private static SwaggerValidationSelection CreateSelection(Type validator, SwaggerValidationSelection parent)
        {
            var method = typeof(SwaggerValidationSelection).GetMethod(nameof(SwaggerValidationSelection.For)).MakeGenericMethod(validator);
            var selection = (SwaggerValidationSelection)method.Invoke(null, new object[] { parent.RuleSets.ToArray() });
            return parent.IncludeDefaultRules ? selection.WithDefaultRules() : selection;
        }

        private void ApplyBody(OperationEntry operation, Type model, RequestSchemaEditor editor, SchemaSlot root, ProjectedRule rule, bool formBinding = false)
        {
            var slot = root;
            var currentType = model;
            var traversed = "root";
            foreach (var segment in rule.Path.Split('.'))
            {
                var element = segment.EndsWith("[]", StringComparison.Ordinal);
                var memberName = element ? segment.Substring(0, segment.Length - 2) : segment;
                var contract = _resolver.GetDataContractForType(Nullable.GetUnderlyingType(currentType) ?? currentType);
                var members = contract.ObjectProperties?.Where(x => x.MemberInfo?.Name == memberName).ToArray();
                if (members == null || members.Length != 1 || members[0].IsReadOnly)
                { Report("UNMAPPED_MEMBER", operation, rule.Validator, rule.Path, "CLR property is ignored, read-only, converted, or ambiguous in the serializer contract."); return; }
                var member = members[0];
                var schemaName = member.Name;
                if (formBinding)
                {
                    var bindingName = _metadata?.GetMetadataForType(currentType).Properties.FirstOrDefault(x => x.PropertyName == memberName)?.BinderModelName ?? memberName;
                    schemaName = editor.BindingPropertyName(slot, bindingName);
                    if (schemaName == null) { Report("UNMAPPED_BINDING", operation, rule.Validator, rule.Path, "Structured form field cannot be associated with its actual binding name."); return; }
                }
                slot = editor.Property(slot, schemaName, traversed);
                if (slot == null) { Report("UNMAPPED_MEMBER", operation, rule.Validator, rule.Path, "Serialized property was not found in the request schema."); return; }
                currentType = member.MemberType;
                traversed += "." + schemaName;
                if (element)
                {
                    slot = editor.Items(slot, traversed);
                    currentType = ElementType(currentType);
                    traversed += "_item";
                    if (slot == null || currentType == null) { Report("UNMAPPED_MEMBER", operation, rule.Validator, rule.Path, "Collection items do not match the request schema."); return; }
                }
            }
            if (!Compatible(editor.Read(slot.Get()), rule.Constraint))
            { Report("SERIALIZATION_SHAPE", operation, rule.Validator, rule.Path, "Rule type differs from the serialized schema type; constraint skipped."); return; }
            try { editor.Apply(slot, traversed, rule.Constraint, rule.InferRequired, true); }
            catch (InvalidOperationException error)
            { throw new InvalidOperationException($"[SCHEMA_CONFLICT] {operation.Display}: {rule.Validator.FullName}.{rule.Path}: {error.Message}", error); }
        }

        private void ApplyBound(OperationEntry operation, RequestRoot root, string identity, ProjectedRule[] rules)
        {
            // 先复制参数容器，防止宿主复用 OpenApiParameter 实例影响其他操作。
            operation.Operation.Parameters = operation.Operation.Parameters.Select(x => new OpenApiParameter(x)).ToList();
            var editors = new Dictionary<string, RequestSchemaEditor>(StringComparer.Ordinal);
            foreach (var rule in rules)
            {
                var path = rule.Path.Replace("[]", "");
                var names = BindingNames(root.Type, path);
                var candidates = root.Parameters.Where(x => x.Name == names || x.Name == root.Name + "." + names).ToArray();
                if (candidates.Length != 1)
                { Report("UNMAPPED_BINDING", operation, rule.Validator, rule.Path, "Cannot uniquely associate the CLR property path with an ApiExplorer binding name."); continue; }
                var binding = candidates[0];
                if (binding.Source == BindingSource.Form || binding.Source == BindingSource.FormFile)
                {
                    if (operation.Operation.RequestBody?.Content == null) continue;
                    foreach (var media in operation.Operation.RequestBody.Content)
                    {
                        if (!editors.TryGetValue(media.Key, out var editor)) editors.Add(media.Key, editor = new RequestSchemaEditor(_document, identity + "_" + media.Key, _names));
                        var slot = editor.Property(new SchemaSlot(() => media.Value.Schema, value => media.Value.Schema = value), binding.Name, "form");
                        if (slot == null) { Report("UNMAPPED_BINDING", operation, rule.Validator, rule.Path, "Form property does not exist in the generated schema."); continue; }
                        if (rule.Path.EndsWith("[]", StringComparison.Ordinal)) slot = editor.Items(slot, "form." + binding.Name);
                        if (slot != null && Compatible(editor.Read(slot.Get()), rule.Constraint)) editor.Apply(slot, "form." + binding.Name, rule.Constraint, rule.InferRequired && AncestorsRequired(root.Type, path, rules), true);
                        else Report("SERIALIZATION_SHAPE", operation, rule.Validator, rule.Path, "Form field type does not support the selected constraint.");
                    }
                    continue;
                }
                var location = binding.Source == BindingSource.Query ? ParameterLocation.Query : binding.Source == BindingSource.Path ? ParameterLocation.Path : ParameterLocation.Header;
                var parameters = operation.Operation.Parameters.Where(x => x.Name == binding.Name && x.In == location).ToArray();
                if (parameters.Length != 1) { Report("UNMAPPED_BINDING", operation, rule.Validator, rule.Path, "Generated parameter is missing or ambiguous."); continue; }
                var parameter = parameters[0];
                var editorKey = location + "_" + binding.Name;
                if (!editors.TryGetValue(editorKey, out var parameterEditor)) editors.Add(editorKey, parameterEditor = new RequestSchemaEditor(_document, identity + "_" + editorKey, _names));
                var parameterSlot = new SchemaSlot(() => parameter.Schema, value => parameter.Schema = value);
                if (rule.Path.EndsWith("[]", StringComparison.Ordinal)) parameterSlot = parameterEditor.Items(parameterSlot, "parameter");
                if (parameterSlot == null || !Compatible(parameterEditor.Read(parameterSlot.Get()), rule.Constraint))
                { Report("SERIALIZATION_SHAPE", operation, rule.Validator, rule.Path, "Parameter type does not support the selected constraint."); continue; }
                parameterEditor.Apply(parameterSlot, "parameter", rule.Constraint, false, false);
                if (rule.Constraint.NotNull && rule.InferRequired && AncestorsRequired(root.Type, path, rules)) parameter.Required = true;
            }
        }

        private string BindingNames(Type model, string path)
        {
            var result = new List<string>();
            foreach (var name in path.Split('.'))
            {
                var metadata = _metadata?.GetMetadataForType(model).Properties.FirstOrDefault(x => x.PropertyName == name);
                var property = model.GetProperty(name);
                if (property == null) return null;
                result.Add(metadata?.BinderModelName ?? name);
                model = property.PropertyType;
            }
            return string.Join(".", result);
        }

        private bool AncestorsRequired(Type model, string path, IEnumerable<ProjectedRule> rules)
        {
            var segments = path.Split('.');
            var prefix = "";
            for (var i = 0; i < segments.Length - 1; i++)
            {
                prefix += (i == 0 ? "" : ".") + segments[i];
                var metadata = _metadata?.GetMetadataForType(model).Properties.FirstOrDefault(x => x.PropertyName == segments[i]);
                if (metadata?.IsRequired != true && !rules.Any(x => x.Path == prefix && x.InferRequired && x.Constraint.NotNull)) return false;
                model = model.GetProperty(segments[i])?.PropertyType;
                if (model == null) return false;
            }
            return true;
        }

        private static Type ElementType(Type type) => type.IsArray ? type.GetElementType() : type.GetInterfaces().Concat(new[] { type })
            .FirstOrDefault(x => x.IsGenericType && x.GetGenericTypeDefinition() == typeof(IEnumerable<>))?.GetGenericArguments()[0];

        private static bool Compatible(OpenApiSchema schema, RuleConstraint rule) => schema != null &&
            (!(rule.MinLength.HasValue || rule.MaxLength.HasValue || rule.Pattern != null || rule.Format != null) || schema.Type == "string" && schema.Format != "binary") &&
            (!rule.MinItems.HasValue || schema.Type == "array") &&
            (!(rule.Minimum.HasValue || rule.Maximum.HasValue) || schema.Type == "number" || schema.Type == "integer");

        private void Report(string code, OperationEntry operation, Type validator, string member, string message)
        {
            var diagnostic = new SwaggerValidationDiagnostic(code, operation.Display, validator, member, message);
            if (!_diagnostics.Add(diagnostic.ToString())) return;
            _options.OnDiagnostic?.Invoke(diagnostic);
            if (_options.Errors.Contains(code)) throw new InvalidOperationException(diagnostic.ToString());
            _logger.LogWarning("{FluentValidationDiagnostic}", diagnostic.ToString());
        }
    }
}
