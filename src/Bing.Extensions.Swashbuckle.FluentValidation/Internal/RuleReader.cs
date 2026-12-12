using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using FluentValidation;
using FluentValidation.Internal;
using FluentValidation.Validators;

namespace Bing.Swashbuckle.FluentValidation.Internal;

internal static class RuleReader
{
    private const BindingFlags PublicInstance = BindingFlags.Public | BindingFlags.Instance;

    internal static IReadOnlyList<RuleConstraint> Read(IValidator validator, IReadOnlyCollection<string> ruleSets,
        bool includeDefaultRules, bool useEmailFormat, Action<string, string> report, Func<string, string> portablePattern = null)
    {
        if (validator == null) throw new ArgumentNullException(nameof(validator));

        var selectedRuleSets = new HashSet<string>(ruleSets ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        var constraints = new List<RuleConstraint>();

        foreach (var rule in validator.CreateDescriptor().Rules)
        {
            if (!IsSelected(rule.RuleSets, selectedRuleSets, includeDefaultRules)) continue;

            var reportedMember = rule.PropertyName ?? string.Empty;
            if (rule is IIncludeRule)
            {
                report?.Invoke("CHILD_MAPPING_REQUIRED", reportedMember);
                continue;
            }

            if (!TryGetPropertyPath(rule, out var propertyPath, out var propertyInfo))
            {
                report?.Invoke("UNMAPPED_MEMBER", reportedMember);
                continue;
            }

            if (!string.Equals(propertyPath, rule.PropertyName, StringComparison.Ordinal))
            {
                report?.Invoke("UNMAPPED_MEMBER", reportedMember);
                continue;
            }

            if (rule.DependentRules != null && rule.DependentRules.Any())
                report?.Invoke("DEPENDENT_RULE", propertyPath);

            var isCollectionElement = TryGetCollectionRuleInterface(rule.GetType(), out var collectionRuleInterface);
            if (isCollectionElement && HasCollectionFilter(rule, collectionRuleInterface))
            {
                report?.Invoke("COLLECTION_FILTER", propertyPath);
                continue;
            }

            if (rule.HasCondition || rule.HasAsyncCondition)
            {
                report?.Invoke("CONDITIONAL_RULE", propertyPath);
                continue;
            }

            foreach (var component in rule.Components)
            {
                if (component.HasCondition || component.HasAsyncCondition)
                {
                    report?.Invoke("CONDITIONAL_RULE", propertyPath);
                    continue;
                }

                var propertyValidator = component.Validator;
                if (propertyValidator is IChildValidatorAdaptor)
                {
                    report?.Invoke("CHILD_MAPPING_REQUIRED", propertyPath);
                    continue;
                }

                if (propertyValidator is IEmailValidator && !useEmailFormat) continue;

                if (propertyValidator is IRegularExpressionValidator regularExpression)
                {
                    // FV 的公开元数据没有 RegexOptions；只有宿主显式声明且静态表达式相符才投影。
                    var declared = portablePattern?.Invoke(propertyPath);
                    if (declared != null && declared == regularExpression.Expression && IsSimpleAsciiPattern(declared))
                        constraints.Add(Create(propertyPath, typeof(string), isCollectionElement, x => x.Pattern = declared));
                    else report?.Invoke("REGEX_METADATA", propertyPath);
                    continue;
                }

                var propertyType = isCollectionElement ? rule.TypeToValidate : propertyInfo.PropertyType;
                if (TryReadConstraint(propertyValidator, propertyPath, propertyType, isCollectionElement,
                        useEmailFormat, out var constraint, out var diagnostic))
                {
                    if (constraint != null) constraints.Add(constraint);
                }
                else
                {
                    report?.Invoke(diagnostic, propertyPath);
                }
            }
        }

        return constraints;
    }

    internal static bool CanTraverse(IValidator validator, string propertyPath, IReadOnlyCollection<string> ruleSets,
        bool includeDefaultRules, Type expectedValidator = null)
    {
        if (validator == null || propertyPath == null) return false;

        var selectedRuleSets = new HashSet<string>(ruleSets ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        var rules = validator.CreateDescriptor().Rules.Where(x => IsSelected(x.RuleSets, selectedRuleSets, includeDefaultRules)).ToArray();
        if (propertyPath.Length == 0)
        {
            var includeRules = rules.Where(x => x is IIncludeRule).ToArray();
            return includeRules.Length > 0 && includeRules.All(IsUnconditionalRule) &&
                includeRules.SelectMany(x => x.Components).Select(x => x.Validator).OfType<IChildValidatorAdaptor>()
                    .Any(x => IsStaticType(x.ValidatorType, expectedValidator));
        }

        var matchedRule = false;
        var hasChildValidator = false;
        foreach (var rule in rules)
        {
            if (rule is IIncludeRule) continue;
            if (!TryGetPropertyPath(rule, out var path, out _) ||
                !string.Equals(path, propertyPath, StringComparison.Ordinal) ||
                !string.Equals(path, rule.PropertyName, StringComparison.Ordinal)) continue;

            matchedRule = true;
            if (!IsUnconditionalRule(rule)) return false;

            foreach (var child in rule.Components.Select(x => x.Validator).OfType<IChildValidatorAdaptor>())
            {
                if (!IsStaticType(child.ValidatorType, expectedValidator)) return false;
                hasChildValidator = true;
            }

            if (TryGetCollectionRuleInterface(rule.GetType(), out var collectionRuleInterface) &&
                HasCollectionFilter(rule, collectionRuleInterface)) return false;
        }

        return matchedRule && hasChildValidator;
    }

    private static bool IsStaticType(Type type, Type expected) => type != null && !type.IsInterface && !type.IsAbstract &&
        (expected == null || type == expected);

    private static bool IsUnconditionalRule(IValidationRule rule)
    {
        if (rule.HasCondition || rule.HasAsyncCondition ||
            (rule.DependentRules != null && rule.DependentRules.Any())) return false;
        return !rule.Components.Any(x => x.HasCondition || x.HasAsyncCondition);
    }

    private static bool IsSelected(string[] ruleSets, HashSet<string> selectedRuleSets, bool includeDefaultRules)
    {
        var names = ruleSets ?? Array.Empty<string>();
        var isDefault = names.Length == 0 || names.All(string.IsNullOrWhiteSpace);
        if (isDefault && includeDefaultRules) return true;
        return !isDefault && names.Any(selectedRuleSets.Contains);
    }

    private static bool TryGetPropertyPath(IValidationRule rule, out string path, out PropertyInfo lastProperty)
    {
        path = null;
        lastProperty = null;
        var expression = rule.Expression;
        if (expression == null) return false;

        Expression node = expression.Body;
        while (node is UnaryExpression unary && (unary.NodeType == ExpressionType.Convert || unary.NodeType == ExpressionType.ConvertChecked))
            node = unary.Operand;

        var names = new Stack<string>();
        while (node is MemberExpression memberExpression && memberExpression.Member is PropertyInfo property)
        {
            names.Push(property.Name);
            if (lastProperty == null) lastProperty = property;
            node = memberExpression.Expression;
            while (node is UnaryExpression unary && (unary.NodeType == ExpressionType.Convert || unary.NodeType == ExpressionType.ConvertChecked))
                node = unary.Operand;
        }

        if (!(node is ParameterExpression parameter) || parameter != expression.Parameters.FirstOrDefault() || names.Count == 0)
        {
            lastProperty = null;
            return false;
        }

        path = string.Join(".", names);
        return true;
    }

    private static bool TryGetCollectionRuleInterface(Type ruleType, out Type collectionRuleInterface)
    {
        collectionRuleInterface = ruleType.GetInterfaces().FirstOrDefault(x =>
            x.IsGenericType && x.GetGenericTypeDefinition() == typeof(ICollectionRule<,>));
        return collectionRuleInterface != null;
    }

    private static bool HasCollectionFilter(object rule, Type collectionRuleInterface)
    {
        if (HasPublicDelegateProperty(rule, collectionRuleInterface, "Filter")) return true;
        return HasPublicDelegateProperty(rule, rule.GetType(), "AsyncFilter");
    }

    private static bool HasPublicDelegateProperty(object instance, Type interfaceType, string propertyName)
    {
        var property = interfaceType.GetProperty(propertyName, PublicInstance);
        return property != null && property.GetValue(instance) is Delegate;
    }

    private static bool TryReadConstraint(IPropertyValidator validator, string path, Type propertyType,
        bool isCollectionElement, bool useEmailFormat, out RuleConstraint constraint, out string diagnostic)
    {
        constraint = null;
        diagnostic = "UNSUPPORTED_RULE";
        var underlyingType = Nullable.GetUnderlyingType(propertyType) ?? propertyType;

        if (validator is INotNullValidator)
        {
            if (underlyingType.IsValueType && Nullable.GetUnderlyingType(propertyType) == null)
                return true;
            constraint = Create(path, propertyType, isCollectionElement, x => x.NotNull = true);
            return true;
        }

        if (validator is INotEmptyValidator)
        {
            if (underlyingType == typeof(string))
            {
                constraint = Create(path, propertyType, isCollectionElement, x =>
                {
                    x.MinLength = 1;
                    x.NotNull = true;
                    x.Description = RuleConstraint.StringNotEmptyDescription;
                });
                return true;
            }

            if (!isCollectionElement && IsCollectionType(underlyingType))
            {
                constraint = Create(path, propertyType, false, x => { x.MinItems = 1; x.NotNull = true; });
                return true;
            }

            return false;
        }

        if (validator is ILengthValidator lengthValidator)
        {
            if (underlyingType != typeof(string)) return false;
            if (HasPublicDelegateProperty(validator, validator.GetType(), "MinFunc") ||
                HasPublicDelegateProperty(validator, validator.GetType(), "MaxFunc")) return false;
            constraint = Create(path, propertyType, isCollectionElement, x =>
            {
                if (lengthValidator.Min > 0) x.MinLength = lengthValidator.Min;
                if (lengthValidator.Max >= 0 && lengthValidator.Max < int.MaxValue) x.MaxLength = lengthValidator.Max;
            });
            return constraint.MinLength.HasValue || constraint.MaxLength.HasValue;
        }

        if (validator is IComparisonValidator comparisonValidator)
            return TryReadComparison(comparisonValidator, path, propertyType, isCollectionElement, out constraint, out diagnostic);

        if (validator is IBetweenValidator betweenValidator)
            return TryReadBetween(validator, betweenValidator, path, propertyType, isCollectionElement, out constraint, out diagnostic);

        if (useEmailFormat && validator is IEmailValidator)
        {
            constraint = Create(path, propertyType, isCollectionElement, x => x.Format = "email");
            return true;
        }

        return false;
    }

    private static bool TryReadComparison(IComparisonValidator validator, string path, Type propertyType,
        bool isCollectionElement, out RuleConstraint constraint, out string diagnostic)
    {
        constraint = null;
        diagnostic = "UNSUPPORTED_RULE";
        if (!IsNumericType(propertyType) || validator.MemberToCompare != null ||
            (validator.Comparison != Comparison.GreaterThan && validator.Comparison != Comparison.GreaterThanOrEqual &&
             validator.Comparison != Comparison.LessThan && validator.Comparison != Comparison.LessThanOrEqual)) return false;
        if (!TryConvertDecimal(validator.ValueToCompare, out var value))
        {
            diagnostic = "NUMERIC_PRECISION";
            return false;
        }

        switch (validator.Comparison)
        {
            case Comparison.GreaterThan:
                constraint = Create(path, propertyType, isCollectionElement, x => { x.Minimum = value; x.ExclusiveMinimum = true; });
                return true;
            case Comparison.GreaterThanOrEqual:
                constraint = Create(path, propertyType, isCollectionElement, x => x.Minimum = value);
                return true;
            case Comparison.LessThan:
                constraint = Create(path, propertyType, isCollectionElement, x => { x.Maximum = value; x.ExclusiveMaximum = true; });
                return true;
            case Comparison.LessThanOrEqual:
                constraint = Create(path, propertyType, isCollectionElement, x => x.Maximum = value);
                return true;
            default:
                return false;
        }
    }

    private static bool TryReadBetween(IPropertyValidator validator, IBetweenValidator between, string path,
        Type propertyType, bool isCollectionElement, out RuleConstraint constraint, out string diagnostic)
    {
        constraint = null;
        diagnostic = "UNSUPPORTED_RULE";
        if (!IsNumericType(propertyType)) return false;

        var name = validator.GetType().Name;
        var isExclusive = name.IndexOf("ExclusiveBetween", StringComparison.Ordinal) >= 0;
        if (!isExclusive && name.IndexOf("InclusiveBetween", StringComparison.Ordinal) < 0) return false;
        if (!TryConvertDecimal(between.From, out var minimum) || !TryConvertDecimal(between.To, out var maximum))
        {
            diagnostic = "NUMERIC_PRECISION";
            return false;
        }

        constraint = Create(path, propertyType, isCollectionElement, x =>
        {
            x.Minimum = minimum;
            x.Maximum = maximum;
            x.ExclusiveMinimum = isExclusive;
            x.ExclusiveMaximum = isExclusive;
        });
        return true;
    }

    private static RuleConstraint Create(string path, Type propertyType, bool isCollectionElement,
        Action<RuleConstraint> configure)
    {
        var constraint = new RuleConstraint
        {
            PropertyPath = path,
            PropertyType = propertyType,
            IsCollectionElement = isCollectionElement
        };
        configure(constraint);
        return constraint;
    }

    private static bool IsCollectionType(Type type) => type != typeof(string) &&
        typeof(IEnumerable).IsAssignableFrom(type);

    private static bool IsNumericType(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type.IsEnum) return false;
        switch (Type.GetTypeCode(type))
        {
            case TypeCode.Byte:
            case TypeCode.SByte:
            case TypeCode.Int16:
            case TypeCode.UInt16:
            case TypeCode.Int32:
            case TypeCode.UInt32:
            case TypeCode.Int64:
            case TypeCode.UInt64:
            case TypeCode.Single:
            case TypeCode.Double:
            case TypeCode.Decimal:
                return true;
            default:
                return false;
        }
    }

    private static bool TryConvertDecimal(object value, out decimal result)
    {
        result = default;
        if (value == null || !IsNumericType(value.GetType())) return false;
        // Convert.ToDecimal 会缩短浮点有效位；先保留往返文本，再拒绝 decimal 的舍入或下溢。
        if (value is double doubleValue)
            return decimal.TryParse(doubleValue.ToString("R", CultureInfo.InvariantCulture), NumberStyles.Float,
                       CultureInfo.InvariantCulture, out result) &&
                   double.TryParse(result.ToString(CultureInfo.InvariantCulture), NumberStyles.Float,
                       CultureInfo.InvariantCulture, out var doubleRoundtrip) && doubleRoundtrip == doubleValue;
        if (value is float singleValue)
            return decimal.TryParse(singleValue.ToString("R", CultureInfo.InvariantCulture), NumberStyles.Float,
                       CultureInfo.InvariantCulture, out result) &&
                   float.TryParse(result.ToString(CultureInfo.InvariantCulture), NumberStyles.Float,
                       CultureInfo.InvariantCulture, out var singleRoundtrip) && singleRoundtrip == singleValue;
        try
        {
            result = Convert.ToDecimal(value, CultureInfo.InvariantCulture);
            return true;
        }
        catch (Exception exception) when (exception is OverflowException || exception is InvalidCastException || exception is FormatException)
        {
            return false;
        }
    }

    internal static bool IsSimpleAsciiPattern(string pattern)
    {
        if (pattern == null || pattern.Length > 512) return false;

        var groupDepth = 0;
        var characterClass = false;
        for (var i = 0; i < pattern.Length; i++)
        {
            var character = pattern[i];
            if (character < 0x20 || character > 0x7e) return false;
            if (character == '\\')
            {
                if (++i >= pattern.Length) return false;
                var escaped = pattern[i];
                if (escaped < 0x20 || escaped > 0x7e || char.IsDigit(escaped) ||
                    escaped == 'k' || escaped == 'p' || escaped == 'P' || escaped == 'u' || escaped == 'U')
                    return false;
                if (".^$?*+[]{}\\-/".IndexOf(escaped) < 0) return false;
                continue;
            }

            if (character == '(')
            {
                return false;
            }
            else if (character == ')')
            {
                if (--groupDepth < 0) return false;
            }
            else if (character == '[')
            {
                if (characterClass) return false;
                characterClass = true;
            }
            else if (character == ']')
            {
                if (!characterClass) return false;
                characterClass = false;
            }
            else if (!characterClass && (character == '.' || character == '|')) return false;
        }

        return groupDepth == 0 && !characterClass;
    }
}
