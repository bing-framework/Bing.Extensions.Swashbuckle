using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using FluentValidation;
using Microsoft.AspNetCore.Mvc.ApiExplorer;

namespace Bing.Swashbuckle.FluentValidation;

/// <summary>静态请求规则投影配置。应在应用启动时完成配置。</summary>
public sealed class SwaggerFluentValidationOptions
{
    internal Dictionary<Type, SwaggerValidationSelection> Models { get; } = new();
    internal Dictionary<Type, HashSet<string>> RequiredMembers { get; } = new();
    internal List<ValidationRelationship> Relationships { get; } = new();
    internal Dictionary<(Type Model, Type Validator, string Path), string> PortablePatterns { get; } = new();

    /// <summary>操作选择优先于模型默认。返回 null 使用默认映射，返回 Skip 跳过该请求根。</summary>
    public Func<SwaggerValidationContext, SwaggerValidationSelection> SelectOperation { get; set; }
    /// <summary>是否将邮箱校验标注为 email 格式；默认关闭，不承诺与运行时完全等价。</summary>
    public bool UseEmailFormat { get; set; }
    /// <summary>需升级为文档生成错误的诊断代码。</summary>
    public ISet<string> Errors { get; } = new HashSet<string>(StringComparer.Ordinal);
    /// <summary>接收每次文档生成中去重的诊断，不包含请求值。</summary>
    public Action<SwaggerValidationDiagnostic> OnDiagnostic { get; set; }

    /// <summary>显式选择模型默认验证器。验证器仍需由宿主注册到 DI。</summary>
    public SwaggerFluentValidationOptions AddModel<TModel, TValidator>() where TValidator : IValidator<TModel>
    {
        var selection = SwaggerValidationSelection.For<TValidator>();
        if (Models.TryGetValue(typeof(TModel), out var existing) && !existing.SameAs(selection))
            throw new InvalidOperationException($"Conflicting FluentValidation mapping for '{typeof(TModel).FullName}'.");
        Models[typeof(TModel)] = selection;
        return this;
    }

    /// <summary>对模型全部可空属性开启字段存在性推导；宿主须确认缺省字段会绑定为 null。</summary>
    public SwaggerFluentValidationOptions InferRequiredFor<TModel>()
    {
        RequiredMembers[typeof(TModel)] = null;
        return this;
    }

    /// <summary>仅对选定 CLR 属性开启字段存在性推导。</summary>
    public SwaggerFluentValidationOptions InferRequiredFor<TModel>(Expression<Func<TModel, object>> member)
    {
        var path = MemberPath(member);
        if (!RequiredMembers.TryGetValue(typeof(TModel), out var members))
            RequiredMembers[typeof(TModel)] = members = new HashSet<string>(StringComparer.Ordinal);
        if (members != null) members.Add(path);
        return this;
    }

    /// <summary>声明运行时 Matches 使用可移植语义的静态正则；宿主须确认 RegexOptions 和 ECMAScript 行为。条件规则仍不投影。</summary>
    public SwaggerFluentValidationOptions UsePortablePatternFor<TModel, TValidator>(Expression<Func<TModel, string>> member, string pattern)
        where TValidator : IValidator<TModel>
    {
        if (!Internal.RuleReader.IsSimpleAsciiPattern(pattern)) throw new ArgumentException("Only the documented portable ASCII pattern subset is supported.", nameof(pattern));
        try { _ = new System.Text.RegularExpressions.Regex(pattern); }
        catch (ArgumentException error) { throw new ArgumentException("Invalid portable pattern.", nameof(pattern), error); }
        var key = (typeof(TModel), typeof(TValidator), MemberPath(member));
        if (PortablePatterns.TryGetValue(key, out var existing) && existing != pattern)
            throw new InvalidOperationException($"Conflicting portable pattern for '{typeof(TModel).FullName}.{key.Item3}'.");
        PortablePatterns[key] = pattern;
        return this;
    }

    /// <summary>声明父验证器实际包含的同模型验证器，规则集选择继承父配置。</summary>
    public SwaggerFluentValidationOptions Include<TModel, TParentValidator, TIncludedValidator>()
        where TParentValidator : IValidator<TModel> where TIncludedValidator : IValidator<TModel>
        => AddRelationship(typeof(TModel), typeof(TParentValidator), "", typeof(TModel), typeof(TIncludedValidator), false);

    /// <summary>显式声明父验证器连接的子属性验证器。仅用于无条件、静态连接。</summary>
    public SwaggerFluentValidationOptions AddChild<TModel, TParentValidator, TChild, TChildValidator>(Expression<Func<TModel, TChild>> member)
        where TParentValidator : IValidator<TModel> where TChildValidator : IValidator<TChild>
        => AddRelationship(typeof(TModel), typeof(TParentValidator), MemberPath(member), typeof(TChild), typeof(TChildValidator), false);

    /// <summary>显式声明集合元素验证器。不会把集合或可选父属性设为必填。</summary>
    public SwaggerFluentValidationOptions AddCollectionChild<TModel, TParentValidator, TChild, TChildValidator>(Expression<Func<TModel, IEnumerable<TChild>>> member)
        where TParentValidator : IValidator<TModel> where TChildValidator : IValidator<TChild>
        => AddRelationship(typeof(TModel), typeof(TParentValidator), MemberPath(member), typeof(TChild), typeof(TChildValidator), true);

    private SwaggerFluentValidationOptions AddRelationship(Type model, Type parent, string path, Type child, Type validator, bool collection)
    {
        var match = Relationships.FirstOrDefault(x => x.Model == model && x.ParentValidator == parent && x.Path == path &&
            (path.Length != 0 || x.ChildValidator == validator));
        if (match != null)
        {
            if (match.ChildModel != child || match.ChildValidator != validator || match.Collection != collection)
                throw new InvalidOperationException($"Conflicting FluentValidation relationship for '{model.FullName}.{path}'.");
        }
        else Relationships.Add(new ValidationRelationship(model, parent, path, child, validator, collection));
        return this;
    }

    internal bool InferRequired(Type model, string path) => RequiredMembers.TryGetValue(model, out var fields) && (fields == null || fields.Contains(path));

    internal SwaggerFluentValidationOptions Snapshot()
    {
        var copy = new SwaggerFluentValidationOptions { SelectOperation = SelectOperation, UseEmailFormat = UseEmailFormat, OnDiagnostic = OnDiagnostic };
        foreach (var pair in Models) copy.Models.Add(pair.Key, pair.Value);
        foreach (var pair in RequiredMembers) copy.RequiredMembers.Add(pair.Key, pair.Value == null ? null : new HashSet<string>(pair.Value, StringComparer.Ordinal));
        copy.Relationships.AddRange(Relationships);
        foreach (var pair in PortablePatterns) copy.PortablePatterns.Add(pair.Key, pair.Value);
        foreach (var code in Errors) copy.Errors.Add(code);
        return copy;
    }

    private static string MemberPath(LambdaExpression expression)
    {
        if (expression == null) throw new ArgumentNullException(nameof(expression));
        Expression node = expression.Body;
        if (node is UnaryExpression unary && unary.NodeType == ExpressionType.Convert) node = unary.Operand;
        var names = new Stack<string>();
        while (node is MemberExpression member && member.Member is PropertyInfo)
        {
            names.Push(member.Member.Name);
            node = member.Expression;
        }
        if (node != expression.Parameters[0] || names.Count == 0)
            throw new ArgumentException("A CLR property path is required.", nameof(expression));
        return string.Join(".", names);
    }
}

/// <summary>一个请求根的操作选择上下文；不包含真实请求数据。</summary>
public sealed class SwaggerValidationContext
{
    internal SwaggerValidationContext(ApiDescription api, string operationId, Type model, string parameterName)
    { ApiDescription = api; OperationId = operationId; ModelType = model; ParameterName = parameterName; }
    /// <summary>接口绑定和端点元数据。</summary>
    public ApiDescription ApiDescription { get; }
    /// <summary>当前 OpenAPI operationId，可能为空。</summary>
    public string OperationId { get; }
    /// <summary>请求根的 CLR 类型。</summary>
    public Type ModelType { get; }
    /// <summary>请求根参数名称。</summary>
    public string ParameterName { get; }
}

/// <summary>不可变的验证器和规则集选择。多个验证器仅通过 And 显式组合。</summary>
public sealed class SwaggerValidationSelection
{
    private SwaggerValidationSelection(Type[] validators, string[] ruleSets, bool includeDefault)
    { Validators = Array.AsReadOnly(validators); RuleSets = Array.AsReadOnly(ruleSets); IncludeDefaultRules = includeDefault; }
    /// <summary>明确跳过当前请求根。</summary>
    public static SwaggerValidationSelection Skip { get; } = new(Array.Empty<Type>(), Array.Empty<string>(), false);
    /// <summary>选中的验证器类型。</summary>
    public IReadOnlyList<Type> Validators { get; }
    /// <summary>显式具名规则集。</summary>
    public IReadOnlyList<string> RuleSets { get; }
    /// <summary>是否同时包含未命名规则。</summary>
    public bool IncludeDefaultRules { get; }
    /// <summary>选择验证器；没有具名规则时使用默认规则，否则仅选择指定规则集。</summary>
    public static SwaggerValidationSelection For<TValidator>(params string[] ruleSets) where TValidator : IValidator
    {
        if (ruleSets == null || ruleSets.Any(string.IsNullOrWhiteSpace) || ruleSets.Any(x => x == "*" || x.Equals("default", StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Use explicit named RuleSets; use WithDefaultRules for unnamed rules.", nameof(ruleSets));
        return new(new[] { typeof(TValidator) }, ruleSets.Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToArray(), ruleSets.Length == 0);
    }
    /// <summary>显式包含默认规则。</summary>
    public SwaggerValidationSelection WithDefaultRules() => new(Validators.ToArray(), RuleSets.ToArray(), true);
    /// <summary>显式追加同请求类型的验证器，约束取交集。</summary>
    public SwaggerValidationSelection And<TValidator>() where TValidator : IValidator
        => new(Validators.Concat(new[] { typeof(TValidator) }).Distinct().ToArray(), RuleSets.ToArray(), IncludeDefaultRules);
    internal bool SameAs(SwaggerValidationSelection other) => IncludeDefaultRules == other.IncludeDefaultRules && Validators.SequenceEqual(other.Validators) && RuleSets.SequenceEqual(other.RuleSets);
}

/// <summary>可定位到接口、验证器和属性的静态投影诊断。</summary>
public sealed class SwaggerValidationDiagnostic
{
    internal SwaggerValidationDiagnostic(string code, string operation, Type validator, string member, string message)
    { Code = code; Operation = operation; ValidatorType = validator; Member = member; Message = message; }
    /// <summary>稳定诊断代码。</summary>
    public string Code { get; }
    /// <summary>HTTP 方法及实际文档路径。</summary>
    public string Operation { get; }
    /// <summary>验证器类型。</summary>
    public Type ValidatorType { get; }
    /// <summary>CLR 属性路径；整体诊断时为空。</summary>
    public string Member { get; }
    /// <summary>诊断说明，不包含请求值。</summary>
    public string Message { get; }
    /// <inheritdoc />
    public override string ToString() => $"[{Code}] {Operation}: {ValidatorType?.FullName} {Member}: {Message}";
}

internal sealed class ValidationRelationship
{
    internal ValidationRelationship(Type model, Type parent, string path, Type child, Type validator, bool collection)
    { Model = model; ParentValidator = parent; Path = path; ChildModel = child; ChildValidator = validator; Collection = collection; }
    internal Type Model { get; }
    internal Type ParentValidator { get; }
    internal string Path { get; }
    internal Type ChildModel { get; }
    internal Type ChildValidator { get; }
    internal bool Collection { get; }
}
